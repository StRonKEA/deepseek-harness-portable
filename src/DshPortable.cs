// DeepSeek Harness - portable manager (single executable).
// Installs, updates, rolls back and starts the untouched official DeepSeek Harness for Windows inside the folder
// that holds this executable. All persistent data stays in Data beside it. Uses only official sources: the
// official update feed, installers signed by "Hangzhou DeepSeek Artificial Intelligence Co., Ltd.", and the
// 7-Zip extractor shipped inside the official installer (embedded here as a compressed resource).
//
//   DSH-Portable.exe                      window with status and buttons
//   DSH-Portable.exe --install|--update   install from nothing, or update to the latest official version
//   DSH-Portable.exe --install-file X     install/update from a separately downloaded official installer
//   DSH-Portable.exe --check              only report the versions
//   DSH-Portable.exe --rollback           back to the previous version (--restore-data / --no-data)
//   DSH-Portable.exe --launch             start the application without opening the manager window
//   DSH-Portable.exe --shortcut [desktop|startmenu]
//   -y / --yes                            answer yes to confirmation questions
// Language: C# 5 (compiled with the csc.exe that ships with Windows, .NET Framework 4.x).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DshPortable
{
    internal sealed class ToolException : Exception
    {
        public ToolException(string message) : base(Loc.Engine(message)) { }
    }

    internal sealed class Feed
    {
        public string Version;
        public string Url;
        public string Sha512;
        public string Size;
    }

    internal sealed class CheckResult
    {
        public string Installed;
        public string FeedVersion;
        public string Error;
        public bool FeedOk;
        public bool Offline;
        public bool FromCache;
        public bool CacheFresh;
        public DateTime? CheckedAtUtc;
    }

    internal sealed class BackupPoint
    {
        public string Stamp;
        public string AppDir;
        public string AppVersion;
        public string DataDir;
        public bool DataIsPostRollback;
    }

    internal static class Native
    {
        [DllImport("kernel32.dll")]
        public static extern bool AttachConsole(int processId);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", PreserveSig = true, SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId, ref WINTRUST_DATA data);
    }

    internal sealed class Engine
    {
        public const string ManagerVersion = "1.3.5";
        private const int FeedCacheFreshMinutes = 15;
        private const string Publisher = "Hangzhou DeepSeek Artificial Intelligence Co., Ltd.";
        private const string AppExeName = "DeepSeek Harness.exe";
        private const string AppProcessName = "DeepSeek Harness";
        private const string NativeFolder = "win32-x64";

        public readonly string ExePath;
        public readonly string Root;
        public readonly string AppDir;
        public readonly string StagingDir;
        public readonly string BackupDir;
        public readonly string UpdatesDir;
        public readonly string DataDir;
        public readonly string ToolsDir;
        public readonly string Extractor;
        public readonly string StateFile;
        public readonly string ReadmeFile;

        public Action<string> Log;
        public Action<int> Progress;          // -1 = indeterminate, 0..100 = progress
        public Func<string, bool> ConfirmHandler;   // GUI answer; null in console mode
        public bool CliMode;
        private bool consoleAttached;
        private readonly object logLock = new object();

        public Engine()
        {
            ExePath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
            Root = Path.GetDirectoryName(ExePath);
            AppDir = Path.Combine(Root, "App");
            StagingDir = Path.Combine(Root, "App.new");
            BackupDir = Path.Combine(Root, "Backup");
            UpdatesDir = Path.Combine(Root, "Updates");
            DataDir = Path.Combine(Root, "Data");
            ToolsDir = Path.Combine(Root, "Tools");
            Extractor = Path.Combine(ToolsDir, "dsh-7za.exe");
            StateFile = Path.Combine(ToolsDir, "portable-state.json");
            ReadmeFile = Path.Combine(Root, "README.txt");
        }

        // Stable name for the locks that belong to this folder (one manager window, one change at a time).
        public static string RootKey(string root)
        {
            try
            {
                using (SHA1 sha = SHA1.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(root.TrimEnd('\\').ToLowerInvariant()));
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < 10; i++) sb.Append(hash[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return "folder"; }
        }

        private Mutex operationLock;

        private void EnterOperation()
        {
            try
            {
                operationLock = new Mutex(false, "Local\\DSHPortableOp_" + RootKey(Root));
                bool acquired = false;
                try { acquired = operationLock.WaitOne(1500); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired)
                {
                    try { operationLock.Dispose(); } catch { }
                    operationLock = null;
                    throw new ToolException("Başka bir kurulum, güncelleme ya da geri alma işlemi sürüyor. Bitmesini bekleyip yeniden deneyin.");
                }
            }
            catch (ToolException) { throw; }
            catch { operationLock = null; }
        }

        private void LeaveOperation()
        {
            if (operationLock == null) return;
            try { operationLock.ReleaseMutex(); } catch { }
            try { operationLock.Dispose(); } catch { }
            operationLock = null;
        }

        // Installed means the application executable, its archive and a readable version are present.
        public bool IsInstalled()
        {
            return File.Exists(Path.Combine(AppDir, AppExeName))
                && File.Exists(Path.Combine(AppDir, @"resources\app.asar"))
                && !string.IsNullOrEmpty(GetAppVersion(AppDir));
        }

        // ---------------------------------------------------------------- output

        public void AttachConsole()
        {
            try { consoleAttached = Native.AttachConsole(-1); } catch { consoleAttached = false; }
            if (consoleAttached) { try { Console.OutputEncoding = new UTF8Encoding(false); } catch { } }
        }

        public void Say(string text)
        {
            if (text == null) return;
            text = Loc.Engine(text);
            if (Log != null) { try { Log(text); } catch { } }
            if (CliMode && consoleAttached) { try { Console.WriteLine(text); } catch { } }
            try
            {
                lock (logLock)
                {
                    Directory.CreateDirectory(DataDir);
                    File.AppendAllText(Path.Combine(DataDir, "manager.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + "\r\n", new UTF8Encoding(false));
                }
            }
            catch { }
        }

        private void ReportProgress(int percent)
        {
            if (Progress != null) { try { Progress(percent); } catch { } }
        }

        private bool Confirm(string question, bool autoYes)
        {
            if (autoYes) return true;
            question = Loc.Engine(question);
            if (ConfirmHandler != null) { try { return ConfirmHandler(question); } catch { return false; } }
            if (CliMode && consoleAttached)
            {
                try
                {
                    Console.Write(question + (Loc.IsEnglish ? " (Y/N): " : " (E/H): "));
                    string answer = Console.ReadLine();
                    return answer != null && Regex.IsMatch(answer.Trim(), "^(E|e|Y|y)$");
                }
                catch { return false; }
            }
            return false;
        }

        // ---------------------------------------------------------------- small helpers

        private static string Json(string value)
        {
            if (value == null) return "null";
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static string JsonUnescape(string value)
        {
            return Regex.Replace(value, @"\\(.)", delegate (Match m)
            {
                char c = m.Groups[1].Value[0];
                if (c == 'n') return "\n";
                if (c == 'r') return "\r";
                if (c == 't') return "\t";
                return c.ToString();
            });
        }

        private static bool SamePath(string a, string b)
        {
            return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsUnder(string path, string dir)
        {
            return path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private static string QuoteArg(string value)
        {
            if (value.IndexOf(' ') < 0 && value.IndexOf('"') < 0) return value;
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        // ---------------------------------------------------------------- versions

        // The complete version lives in the runtime manifest; the executable's numeric ProductVersion drops suffixes.
        public static string GetAppVersion(string dir)
        {
            string manifest = Path.Combine(dir, @"resources\runtime\primary-runtime\runtime.json");
            if (File.Exists(manifest))
            {
                try
                {
                    string text = File.ReadAllText(manifest, Encoding.UTF8);
                    Match m = Regex.Match(text, "\"desktopVersion\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) return m.Groups[1].Value;
                }
                catch { }
            }
            string exe = Path.Combine(dir, AppExeName);
            if (!File.Exists(exe)) return null;
            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(exe);
                if (!string.IsNullOrEmpty(info.FileVersion)) return info.FileVersion;
                return info.ProductVersion;
            }
            catch { return null; }
        }

        public static string GetInstallerVersion(string path)
        {
            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
                if (!string.IsNullOrEmpty(info.FileVersion)) return info.FileVersion;
                return info.ProductVersion;
            }
            catch { return null; }
        }

        // Semantic ordering including prerelease suffixes: 1.2.3-alpha.1 < 1.2.3-alpha.2 < 1.2.3 < 1.2.3.1 < 1.2.4
        public static bool VersionNewer(string candidate, string installed)
        {
            if (string.IsNullOrEmpty(candidate)) return false;
            if (string.IsNullOrEmpty(installed)) return true;
            string aCore = candidate, aPre = null, bCore = installed, bPre = null;
            int dash = candidate.IndexOf('-');
            if (dash >= 0) { aCore = candidate.Substring(0, dash); aPre = candidate.Substring(dash + 1); }
            dash = installed.IndexOf('-');
            if (dash >= 0) { bCore = installed.Substring(0, dash); bPre = installed.Substring(dash + 1); }
            int[] aNumbers = NumericParts(aCore), bNumbers = NumericParts(bCore);
            int count = Math.Max(aNumbers.Length, bNumbers.Length);
            for (int i = 0; i < count; i++)
            {
                int x = i < aNumbers.Length ? aNumbers[i] : 0;
                int y = i < bNumbers.Length ? bNumbers[i] : 0;
                if (x != y) return x > y;
            }
            if (aPre == bPre) return false;
            if (string.IsNullOrEmpty(aPre)) return true;
            if (string.IsNullOrEmpty(bPre)) return false;
            string[] aIds = aPre.Split('.'), bIds = bPre.Split('.');
            for (int i = 0; i < Math.Max(aIds.Length, bIds.Length); i++)
            {
                if (i >= aIds.Length) return false;
                if (i >= bIds.Length) return true;
                string x = aIds[i], y = bIds[i];
                bool xNum = Regex.IsMatch(x, @"^\d+$"), yNum = Regex.IsMatch(y, @"^\d+$");
                if (xNum && yNum)
                {
                    int xi = ParseInt(x), yi = ParseInt(y);
                    if (xi != yi) return xi > yi;
                }
                else if (xNum) return false;
                else if (yNum) return true;
                else if (x != y) return string.CompareOrdinal(x, y) > 0;
            }
            return false;
        }

        private static int[] NumericParts(string core)
        {
            string[] parts = core.Split('.');
            int[] numbers = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++) numbers[i] = ParseInt(parts[i]);
            return numbers;
        }

        private static int ParseInt(string text)
        {
            int value = 0;
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
            return value;
        }

        // ---------------------------------------------------------------- feed

        public string GetFeedUrl()
        {
            string url = "https://download.deepseek.com/dsh-desk/feeds/win-x64/";
            string channel = "stable";
            string updateConfig = Path.Combine(AppDir, @"resources\app-update.yml");
            if (File.Exists(updateConfig))
            {
                try
                {
                    string text = File.ReadAllText(updateConfig, Encoding.UTF8);
                    Match m = Regex.Match(text, @"(?m)^url:\s*(\S+)");
                    if (m.Success) url = m.Groups[1].Value;
                    m = Regex.Match(text, @"(?m)^channel:\s*(\S+)");
                    if (m.Success) channel = m.Groups[1].Value;
                }
                catch { }
            }
            // The application's own Settings dialog stores the chosen channel here.
            string settings = Path.Combine(DataDir, @"electron-userdata\desktop\settings.json");
            if (File.Exists(settings))
            {
                try
                {
                    string text = File.ReadAllText(settings, Encoding.UTF8);
                    Match m = Regex.Match(text, "\"channel\"\\s*:\\s*\"(stable|develop)\"");
                    if (m.Success) channel = m.Groups[1].Value;
                }
                catch { }
            }
            return url.TrimEnd('/') + "/" + channel + ".yml";
        }

        private string FetchFeedTextOnce(string url)
        {
            try
            {
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "GET";
                request.UserAgent = "DSH-Portable/" + ManagerVersion;
                request.Timeout = 10000;
                request.ReadWriteTimeout = 10000;
                request.AllowAutoRedirect = true;
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
            catch (Exception ex)
            {
                throw new ToolException("Güncelleme kaynağı okunamadı (internet bağlantısı yok ya da sunucuya ulaşılamıyor). İnternet bağlantınızı kontrol edip yeniden deneyin. (" + Loc.SystemMessage(ex) + ")");
            }
        }

        public Feed ReadFeed(string url)
        {
            // The official CDN intermittently routes a request to an edge that returns 522 after
            // ~10 seconds while another edge answers 200 in under a second. Race five independent
            // requests to the same official URL and use the first valid feed; a single flaky edge
            // must not turn a normal update check into "cannot verify". All failures still surface.
            const int attempts = 5;
            try
            {
                if (ServicePointManager.DefaultConnectionLimit < attempts)
                    ServicePointManager.DefaultConnectionLimit = attempts;
            }
            catch { }
            object gate = new object();
            // Do not dispose the event when the winner returns: the remaining attempts are
            // background threads and still signal it when they finish.
            ManualResetEvent finished = new ManualResetEvent(false);
            {
                string winningText = null;
                Feed winningFeed = null;
                Exception lastError = null;
                int remaining = attempts;
                for (int i = 0; i < attempts; i++)
                {
                    Thread worker = new Thread(delegate ()
                    {
                        string text = null;
                        Feed feed = null;
                        Exception error = null;
                        try
                        {
                            text = FetchFeedTextOnce(url);
                            feed = ParseFeed(text);
                        }
                        catch (Exception ex) { error = ex; }
                        lock (gate)
                        {
                            if (winningText == null && feed != null)
                            {
                                winningText = text;
                                winningFeed = feed;
                                finished.Set();
                            }
                            else if (winningText == null && error != null)
                            {
                                lastError = error;
                            }
                            remaining--;
                            if (remaining == 0) finished.Set();
                        }
                    });
                    worker.IsBackground = true;
                    worker.Start();
                }
                finished.WaitOne();
                if (winningFeed == null)
                    throw lastError ?? new ToolException("Güncelleme kaynağı okunamadı.");
                SaveFeedCache(url, winningText);
                return winningFeed;
            }
        }

        private Feed ParseFeed(string text)
        {
            // Folded scalars ("url: >-" with the value on the next line) are joined before matching.
            string flat = Regex.Replace(text, @":\s*>-?\s*\r?\n\s+", ": ");
            Feed feed = new Feed();
            feed.Version = Match(flat, @"(?m)^version:\s*(\S+)");
            feed.Url = Match(flat, @"(?m)^path:\s*(\S+)");
            feed.Sha512 = Match(flat, @"(?m)^sha512:\s*(\S+)");
            feed.Size = Match(flat, @"(?m)^\s+size:\s*(\d+)");
            if (string.IsNullOrEmpty(feed.Version) || string.IsNullOrEmpty(feed.Url) || string.IsNullOrEmpty(feed.Sha512))
                throw new ToolException("Güncelleme kaynağı beklenmeyen bir yanıt verdi.");
            return feed;
        }

        private string FeedCachePath(string url)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(url));
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2"));
                return Path.Combine(ToolsDir, "feed-" + sb.ToString() + ".yml");
            }
        }

        private void SaveFeedCache(string url, string text)
        {
            try
            {
                Directory.CreateDirectory(ToolsDir);
                File.WriteAllText(FeedCachePath(url), text, new UTF8Encoding(false));
            }
            catch { }
        }

        private Feed ReadCachedFeed(string url)
        {
            DateTime? ignored;
            return ReadCachedFeed(url, out ignored);
        }

        private Feed ReadCachedFeed(string url, out DateTime? savedUtc)
        {
            savedUtc = null;
            try
            {
                string path = FeedCachePath(url);
                if (!File.Exists(path)) return null;
                FileInfo info = new FileInfo(path);
                Feed feed = ParseFeed(File.ReadAllText(path, Encoding.UTF8));
                savedUtc = info.LastWriteTimeUtc;
                return feed;
            }
            catch { return null; }
        }

        // A previously downloaded installer is only a fallback when it is newer than what is installed
        // and still carries a valid DeepSeek Authenticode signature.
        private string FindLatestLocalInstaller(string installed)
        {
            if (!Directory.Exists(UpdatesDir)) return null;
            string bestPath = null;
            string bestVersion = null;
            foreach (string path in Directory.GetFiles(UpdatesDir, "deepseek-harness-*-win-x64.exe"))
            {
                try
                {
                    string version = GetInstallerVersion(path);
                    if (string.IsNullOrEmpty(version)) continue;
                    if (installed != null && !VersionNewer(version, installed)) continue;
                    if (bestVersion != null && !VersionNewer(version, bestVersion)) continue;
                    if (!IsOfficialSignedInstaller(path)) continue;
                    bestPath = path;
                    bestVersion = version;
                }
                catch { }
            }
            return bestPath;
        }

        private static string Match(string text, string pattern)
        {
            Match m = Regex.Match(text, pattern);
            return m.Success ? m.Groups[1].Value : "";
        }

        public CheckResult Check(bool log)
        {
            CheckResult result = new CheckResult();
            result.Installed = IsInstalled() ? GetAppVersion(AppDir) : null;
            try
            {
                if (log) Say("Resmî güncelleme kaynağı kontrol ediliyor...");
                Feed feed = ReadFeed(GetFeedUrl());
                result.FeedVersion = feed.Version;
                result.FeedOk = true;
                result.CheckedAtUtc = DateTime.UtcNow;
                if (log) Say("Resmî kaynaktaki son sürüm: " + feed.Version);
                if (log && result.Installed != null)
                {
                    if (VersionNewer(feed.Version, result.Installed)) Say("Yeni sürüm var: " + feed.Version);
                    else Say("Kullandığınız sürüm güncel.");
                }
            }
            catch (Exception ex)
            {
                string failure = ex.Message;
                string local = FindLatestLocalInstaller(result.Installed);
                if (local != null)
                {
                    string version = GetInstallerVersion(local);
                    result.FeedVersion = version;
                    result.FeedOk = true;
                    result.Offline = true;
                    if (log)
                    {
                        Say("Resmî güncelleme kaynağına şu an ulaşılamıyor: " + failure);
                        Say("Daha önce indirilmiş doğrulanmış paket bulundu: " + Path.GetFileName(local) + " (" + version + ")");
                    }
                }
                else
                {
                    DateTime? savedUtc;
                    Feed cached = ReadCachedFeed(GetFeedUrl(), out savedUtc);
                    if (cached != null)
                    {
                        bool newer = result.Installed == null || VersionNewer(cached.Version, result.Installed);
                        result.FeedVersion = cached.Version;
                        result.FeedOk = newer;
                        result.Offline = false;
                        result.FromCache = true;
                        result.CheckedAtUtc = savedUtc;
                        result.Error = failure;
                        if (log)
                        {
                            Say("Resmî güncelleme kaynağına şu an ulaşılamıyor: " + failure);
                            if (newer) Say("Önbellekteki son resmî sürüm bilgisi kullanılacak: " + cached.Version);
                            else Say("Son başarılı kontrol: " + FormatCacheTime(savedUtc) + " · Son bilinen resmî sürüm: " + cached.Version);
                        }
                    }
                    else
                    {
                        result.Error = failure;
                        result.FeedOk = false;
                        if (log) Say("Sürüm kontrolü yapılamadı: " + failure);
                    }
                }
            }
            return result;
        }

        // Reopen within a short window shows the last successful official result immediately; the
        // explicit Check button still forces a live request. A missing or stale cache returns null.
        public CheckResult CheckFromFreshCache()
        {
            CheckResult result = new CheckResult();
            result.Installed = IsInstalled() ? GetAppVersion(AppDir) : null;
            DateTime? savedUtc;
            Feed cached = ReadCachedFeed(GetFeedUrl(), out savedUtc);
            if (cached == null || !savedUtc.HasValue) return null;
            double ageMinutes = (DateTime.UtcNow - savedUtc.Value).TotalMinutes;
            if (ageMinutes < -1 || ageMinutes > FeedCacheFreshMinutes) return null;
            result.FeedVersion = cached.Version;
            result.FeedOk = true;
            result.FromCache = true;
            result.CacheFresh = true;
            result.CheckedAtUtc = savedUtc;
            return result;
        }

        private static string FormatCacheTime(DateTime? utc)
        {
            return utc.HasValue ? utc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "-";
        }

        // ---------------------------------------------------------------- tool files & resources

        private void WriteResource(string name, string target, int expectedSize)
        {
            if (expectedSize > 0 && File.Exists(target))
            {
                try { if (new FileInfo(target).Length == expectedSize) return; } catch { }
            }
            using (Stream raw = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (raw == null) throw new ToolException("Gömülü kaynak bulunamadı: " + name);
                using (GZipStream gz = new GZipStream(raw, CompressionMode.Decompress))
                using (FileStream output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[65536];
                    int n;
                    while ((n = gz.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, n);
                }
            }
        }

        public void EnsureTools()
        {
            Directory.CreateDirectory(ToolsDir);
            WriteResource("res.7za", Extractor, 860656);
            WriteResource("res.copying", Path.Combine(ToolsDir, "7zip-installer-COPYING.txt"), -1);
            WriteResource("res.license", Path.Combine(ToolsDir, "7zip-installer-LICENSE.txt"), -1);
            if (!File.Exists(ReadmeFile)) WriteResource("res.readme", ReadmeFile, -1);
        }

        // ---------------------------------------------------------------- process helpers

        private int RunProcess(string file, string arguments, string logFile)
        {
            ProcessStartInfo info = new ProcessStartInfo(file, arguments);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            if (logFile == null)
            {
                using (Process p = Process.Start(info)) { p.WaitForExit(); return p.ExitCode; }
            }
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            using (Process p = Process.Start(info))
            {
                Thread outThread = new Thread(delegate ()
                {
                    try { string s = p.StandardOutput.ReadToEnd(); lock (logLock) File.AppendAllText(logFile, s, Encoding.UTF8); } catch { }
                });
                Thread errThread = new Thread(delegate ()
                {
                    try { string s = p.StandardError.ReadToEnd(); lock (logLock) File.AppendAllText(logFile + ".err", s, Encoding.UTF8); } catch { }
                });
                outThread.IsBackground = true; errThread.IsBackground = true;
                outThread.Start(); errThread.Start();
                p.WaitForExit();
                outThread.Join(); errThread.Join();
                return p.ExitCode;
            }
        }

        // robocopy removes deep trees that the .NET Framework file APIs cannot handle because of long paths.
        public void RemoveTree(string path)
        {
            if (!Directory.Exists(path) && !File.Exists(path)) return;
            string empty = Path.Combine(Path.GetTempPath(), "dsh-empty-" + Guid.NewGuid().ToString("N"));
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.CreateDirectory(empty);
                    try { RunProcess("robocopy.exe", "\"" + empty + "\" \"" + path + "\" /MIR /R:1 /W:1 /NFL /NDL /NJH /NJS /NP", null); } catch { }
                    try { Directory.Delete(empty, true); } catch { }
                }
            }
            catch { }
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, true);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch { }
            if (Directory.Exists(path) || File.Exists(path)) throw new ToolException("Klasör silinemedi: " + path);
        }

        public void MoveDirectory(string from, string to)
        {
            if (!Directory.Exists(from)) throw new ToolException("Kaynak klasör bulunamadı: " + from);
            if (Directory.Exists(to)) throw new ToolException("Hedef zaten var: " + to);
            Directory.Move(from, to);
        }

        private void CopyDirectory(string source, string destination, HashSet<string> excludedDirs)
        {
            if (!Directory.Exists(source)) throw new ToolException("Kaynak klasör bulunamadı: " + source);
            Directory.CreateDirectory(destination);
            StringBuilder args = new StringBuilder();
            args.Append("\"").Append(source.TrimEnd('\\')).Append("\" \"").Append(destination.TrimEnd('\\')).Append("\"");
            args.Append(" /E /COPY:DAT /DCOPY:T /R:2 /W:1 /XJ /NFL /NDL /NJH /NJS /NP");
            if (excludedDirs != null)
            {
                foreach (string name in excludedDirs)
                {
                    if (!string.IsNullOrEmpty(name)) args.Append(" /XD \"").Append(name).Append("\"");
                }
            }
            // Robocopy understands extended-length paths; the .NET Framework copy APIs stop at 260 characters.
            int code = RunProcess("robocopy.exe", args.ToString(), null);
            if (code < 0 || code >= 8) throw new ToolException("Klasör kopyalanamadı (robocopy çıkış kodu " + code + "): " + source);
        }

        // ---------------------------------------------------------------- installer verification

        private static bool WinVerifyTrustFile(string path)
        {
            Guid action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            Native.WINTRUST_FILE_INFO fileInfo = new Native.WINTRUST_FILE_INFO();
            fileInfo.cbStruct = (uint)Marshal.SizeOf(typeof(Native.WINTRUST_FILE_INFO));
            fileInfo.pcwszFilePath = path;
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Native.WINTRUST_FILE_INFO)));
            Marshal.StructureToPtr(fileInfo, pFile, false);
            Native.WINTRUST_DATA data = new Native.WINTRUST_DATA();
            data.cbStruct = (uint)Marshal.SizeOf(typeof(Native.WINTRUST_DATA));
            data.dwUIChoice = 2;            // WTD_UI_NONE
            data.fdwRevocationChecks = 0;   // WTD_REVOKE_NONE
            data.dwUnionChoice = 1;         // WTD_CHOICE_FILE
            data.pFile = pFile;
            data.dwStateAction = 1;         // WTD_STATEACTION_VERIFY
            data.dwProvFlags = 0x1000;      // WTD_CACHE_ONLY_URL_RETRIEVAL
            int result = Native.WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            data.dwStateAction = 2;         // WTD_STATEACTION_CLOSE
            Native.WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            Marshal.FreeHGlobal(pFile);
            return result == 0;
        }

        private static bool IsOfficialSignedInstaller(string path)
        {
            try
            {
                if (!WinVerifyTrustFile(path)) return false;
                string subject = new X509Certificate2(X509Certificate.CreateFromSignedFile(path)).Subject ?? "";
                return subject.IndexOf(Publisher, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        public string VerifyInstaller(string path, Feed feed)
        {
            if (!File.Exists(path)) throw new ToolException("Dosya bulunamadı: " + path);
            Say("İmza kontrol ediliyor...");
            if (!IsOfficialSignedInstaller(path))
                throw new ToolException("Dosyanın imzası geçerli değil ya da DeepSeek tarafından verilmemiş.");
            FileInfo info = new FileInfo(path);
            string version = GetInstallerVersion(path);
            if (feed != null)
            {
                Say("Boyut ve SHA-512 özeti kontrol ediliyor...");
                long expected;
                if (!string.IsNullOrEmpty(feed.Size) && long.TryParse(feed.Size, out expected) && info.Length != expected)
                    throw new ToolException("Dosya boyutu resmî kaynakla uyuşmuyor. " + info.Length + " / " + feed.Size);
                byte[] hash;
                using (SHA512 sha = SHA512.Create())
                using (FileStream stream = File.OpenRead(path)) { hash = sha.ComputeHash(stream); }
                if (Convert.ToBase64String(hash) != feed.Sha512)
                    throw new ToolException("SHA-512 özeti resmî kaynakla uyuşmuyor. Dosya bozuk ya da değiştirilmiş.");
                if (!string.IsNullOrEmpty(feed.Version) && version != feed.Version)
                    throw new ToolException("Dosyanın sürümü (" + version + ") resmî kaynaktaki sürümle (" + feed.Version + ") uyuşmuyor.");
            }
            else
            {
                Say("UYARI: Bu dosya resmî güncelleme kaynağında listelenmiyor; yalnızca imza kontrolü yapıldı.");
            }
            return version;
        }

        public void ExpandInstaller(string installer, string destination)
        {
            RemoveTree(destination);
            Directory.CreateDirectory(destination);
            Say("Uygulama dosyaları çıkarılıyor...");
            Directory.CreateDirectory(UpdatesDir);
            string log = Path.Combine(UpdatesDir, "extract.log");
            try { File.Delete(log); } catch { }
            try { File.Delete(log + ".err"); } catch { }
            int code = RunProcess(Extractor, "x -y -bd -o\"" + destination + "\" \"" + installer + "\"", log);
            if (code != 0) throw new ToolException("Kurulum paketi açılamadı. Ayrıntı: " + log);
        }

        public string AssertAppTree(string dir, string expectedVersion)
        {
            // What the application needs to start: the shell, its archive, the runtime manifest and the native modules.
            string[] required = new string[]
            {
                AppExeName,
                @"resources\app.asar",
                @"resources\runtime\primary-runtime\runtime.json",
                @"resources\app.asar.unpacked\dsh",
                @"resources\app.asar.unpacked\lib\native\" + NativeFolder + @"\frame-forwarding.node"
            };
            foreach (string relative in required)
            {
                string full = Path.Combine(dir, relative);
                if (!File.Exists(full) && !Directory.Exists(full)) throw new ToolException("Uygulama dosyaları eksik: " + relative);
            }
            string version = GetAppVersion(dir);
            if (!string.IsNullOrEmpty(expectedVersion) && version != expectedVersion)
                throw new ToolException("Dosyaların sürümü (" + version + ") beklenen sürümle (" + expectedVersion + ") uyuşmuyor.");
            return version;
        }

        // ---------------------------------------------------------------- data backup & restore

        private const string BackupHomeExclude = "cache|dsh-runtimes";

        // Copies the user data (not rebuildable caches) so a rollback can undo data changes of a new version.
        private void BackupData(string name)
        {
            string source = Path.Combine(DataDir, "dsh-home");
            if (!Directory.Exists(source)) return;
            string destination = Path.Combine(BackupDir, name);
            try
            {
                Directory.CreateDirectory(Path.Combine(destination, "electron-userdata"));
                HashSet<string> excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                excluded.Add("cache");
                excluded.Add("dsh-runtimes");
                CopyDirectory(source, Path.Combine(destination, "dsh-home"), excluded);
                string[] items = new string[] { "desktop", "keybindings.json" };
                foreach (string item in items)
                {
                    string from = Path.Combine(DataDir, Path.Combine("electron-userdata", item));
                    string to = Path.Combine(destination, Path.Combine("electron-userdata", item));
                    if (Directory.Exists(from)) { if (Directory.Exists(to)) RemoveTree(to); CopyDirectory(from, to, null); }
                    else if (File.Exists(from)) { Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(from, to, true); }
                }
            }
            catch
            {
                // Never leave a half-written backup that could later look like a valid rollback point.
                try { if (Directory.Exists(destination)) RemoveTree(destination); } catch { }
                throw;
            }
        }

        // Puts the current data aside (nothing is deleted) and copies a data backup back into place.
        private void RestoreData(string backup, string keptName)
        {
            string source = Path.Combine(backup, "dsh-home");
            if (!Directory.Exists(source)) return;
            string kept = Path.Combine(BackupDir, keptName);
            Directory.CreateDirectory(Path.Combine(kept, "electron-userdata"));
            string currentHome = Path.Combine(DataDir, "dsh-home");
            if (Directory.Exists(currentHome)) MoveDirectory(currentHome, Path.Combine(kept, "dsh-home"));
            CopyDirectory(source, currentHome, null);
            string[] items = new string[] { "desktop", "keybindings.json" };
            foreach (string item in items)
            {
                string saved = Path.Combine(backup, Path.Combine("electron-userdata", item));
                bool savedIsDir = Directory.Exists(saved);
                bool savedIsFile = File.Exists(saved);
                if (!savedIsDir && !savedIsFile) continue;
                string current = Path.Combine(DataDir, Path.Combine("electron-userdata", item));
                string keptItem = Path.Combine(kept, Path.Combine("electron-userdata", item));
                if (Directory.Exists(current)) MoveDirectory(current, keptItem);
                else if (File.Exists(current)) File.Move(current, keptItem);
                if (savedIsDir) CopyDirectory(saved, current, null);
                else { Directory.CreateDirectory(Path.Combine(DataDir, "electron-userdata")); File.Copy(saved, current, true); }
            }
        }

        // ---------------------------------------------------------------- state & backups

        public void WriteState(string version, string previous, string source)
        {
            Directory.CreateDirectory(ToolsDir);
            StringBuilder sb = new StringBuilder();
            sb.Append("{\r\n");
            sb.Append("  \"version\": ").Append(Json(version)).Append(",\r\n");
            sb.Append("  \"previousVersion\": ").Append(previous == null ? "null" : Json(previous)).Append(",\r\n");
            sb.Append("  \"source\": ").Append(Json(source)).Append(",\r\n");
            sb.Append("  \"installedAt\": ").Append(Json(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))).Append("\r\n");
            sb.Append("}\r\n");
            File.WriteAllText(StateFile, sb.ToString(), new UTF8Encoding(false));
        }

        public string GetStateValue(string key)
        {
            if (!File.Exists(StateFile)) return null;
            try
            {
                string text = File.ReadAllText(StateFile, Encoding.UTF8);
                Match m = Regex.Match(text, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }

        // Backup names end in a date-time stamp; the newest stamp comes first.
        public List<string> GetBackups(string pattern)
        {
            List<string> list = new List<string>();
            if (!Directory.Exists(BackupDir)) return list;
            foreach (string dir in Directory.GetDirectories(BackupDir, pattern)) list.Add(dir);
            list.Sort(delegate (string a, string b) { return string.CompareOrdinal(StampOf(b), StampOf(a)); });
            return list;
        }

        private static string StampOf(string dir)
        {
            string name = Path.GetFileName(dir);
            string[] parts = name.Split('-');
            if (parts.Length < 2) return name;
            return parts[parts.Length - 2] + "-" + parts[parts.Length - 1];
        }

        public bool HasAppBackup()
        {
            return GetBackups("App-*").Count > 0;
        }

        public bool HasBackupPoints()
        {
            return GetBackupPoints().Count > 0;
        }

        // A point is one timestamp. It may contain an application copy, a data copy (Data-before or
        // Data-after), or both, so the restore dialog can offer application and data independently.
        public List<BackupPoint> GetBackupPoints()
        {
            Dictionary<string, BackupPoint> map = new Dictionary<string, BackupPoint>(StringComparer.Ordinal);
            if (Directory.Exists(BackupDir))
            {
                foreach (string dir in Directory.GetDirectories(BackupDir))
                {
                    string name = Path.GetFileName(dir);
                    bool isApp = name.StartsWith("App-", StringComparison.OrdinalIgnoreCase);
                    bool isBefore = name.StartsWith("Data-before-", StringComparison.OrdinalIgnoreCase);
                    bool isAfter = name.StartsWith("Data-after-", StringComparison.OrdinalIgnoreCase);
                    // Backup\ may also contain folders copied there by hand; never list or touch those.
                    if (!isApp && !isBefore && !isAfter) continue;
                    string stamp = StampOf(dir);
                    BackupPoint point;
                    if (!map.TryGetValue(stamp, out point))
                    {
                        point = new BackupPoint();
                        point.Stamp = stamp;
                        map.Add(stamp, point);
                    }
                    if (isApp)
                    {
                        string version = null;
                        try { version = AssertAppTree(dir, null); } catch { }
                        if (point.AppDir == null || (version != null && point.AppVersion == null))
                        {
                            point.AppDir = dir;
                            point.AppVersion = version;
                        }
                    }
                    else if (isBefore)
                    {
                        if (point.DataDir == null) { point.DataDir = dir; point.DataIsPostRollback = false; }
                    }
                    else if (isAfter)
                    {
                        if (point.DataDir == null) { point.DataDir = dir; point.DataIsPostRollback = true; }
                    }
                }
            }
            List<BackupPoint> points = new List<BackupPoint>(map.Values);
            points.Sort(delegate (BackupPoint a, BackupPoint b) { return string.CompareOrdinal(b.Stamp, a.Stamp); });
            return points;
        }

        public static string FormatBackupStamp(string stamp)
        {
            DateTime when;
            if (DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out when))
                return when.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            return stamp;
        }

        // Two operations in the same second must not share a backup folder.
        private string NextBackupStamp()
        {
            DateTime start = DateTime.Now;
            for (int i = 0; i < 300; i++)
            {
                string stamp = start.AddSeconds(i).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                bool used = Directory.Exists(Path.Combine(BackupDir, "Data-after-" + stamp));
                if (!used && Directory.Exists(BackupDir))
                {
                    foreach (string dir in Directory.GetDirectories(BackupDir))
                    {
                        string name = Path.GetFileName(dir);
                        if ((name.StartsWith("App-", StringComparison.OrdinalIgnoreCase) ||
                             name.StartsWith("Data-before-", StringComparison.OrdinalIgnoreCase)) &&
                            string.Equals(StampOf(dir), stamp, StringComparison.Ordinal)) { used = true; break; }
                    }
                }
                if (!used) return stamp;
            }
            return start.AddSeconds(300).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        }

        // Read-only support summary: it inspects files and prints where things are, but changes nothing.
        public string BuildHealthReport()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(Loc.T("DeepSeek Harness — Sağlık Raporu"));
            sb.AppendLine(Loc.F("Rapor zamanı: {0}", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
            sb.AppendLine(Loc.F("Yönetici sürümü: {0}", ManagerVersion));
            string appStatus;
            try
            {
                if (!IsInstalled()) appStatus = Loc.T("Kurulu değil");
                else
                {
                    string version = GetAppVersion(AppDir);
                    AssertAppTree(AppDir, version);
                    appStatus = Loc.F("Sağlıklı — sürüm {0}, dosyalar doğrulandı", version);
                }
            }
            catch (Exception ex) { appStatus = Loc.T("Bozuk ya da eksik: ") + Loc.SystemMessage(ex); }
            sb.AppendLine(Loc.F("Uygulama: {0}", appStatus));
            sb.AppendLine(Loc.F("Kök klasör: {0}", Root));
            string installedAt = GetStateValue("installedAt");
            sb.AppendLine(Loc.F("Kurulum tarihi: {0}", string.IsNullOrEmpty(installedAt) ? "-" : installedAt));
            sb.AppendLine(Loc.F("Güncelleme kaynağı: {0}", GetFeedUrl()));
            DateTime? savedUtc;
            Feed cached = ReadCachedFeed(GetFeedUrl(), out savedUtc);
            string cacheStatus = cached == null
                ? Loc.T("Henüz başarılı bir kontrol yok")
                : Loc.F("Son başarılı kontrol: {0} · Son bilinen resmî sürüm: {1}", FormatCacheTime(savedUtc), cached.Version);
            sb.AppendLine(Loc.F("Sürüm önbelleği: {0}", cacheStatus));
            int points = GetBackupPoints().Count;
            sb.AppendLine(Loc.F("Yedek noktaları: {0} / en fazla {1} otomatik nokta", points, MaxBackupPoints));
            try
            {
                string root = Path.GetPathRoot(Root);
                DriveInfo drive = new DriveInfo(root);
                double gb = drive.AvailableFreeSpace / 1073741824d;
                sb.AppendLine(Loc.F("Boş disk alanı: {0} GB", gb.ToString("0.0", CultureInfo.InvariantCulture)));
            }
            catch { sb.AppendLine(Loc.T("Boş disk alanı: okunamadı")); }
            sb.AppendLine(Loc.F("Dil: {0}", Loc.IsEnglish ? "English" : "Türkçe"));
            return sb.ToString();
        }

        private const int MaxBackupPoints = 5;

        // One backup point is a timestamp: its App copy plus the matching Data-before/Data-after copy.
        // Keep the five newest points (and always the one just produced) so Backup cannot grow without limit.
        private void PruneBackups(string[] keep)
        {
            if (!Directory.Exists(BackupDir)) return;
            HashSet<string> pinned = new HashSet<string>(StringComparer.Ordinal);
            if (keep != null)
            {
                foreach (string name in keep)
                {
                    if (!string.IsNullOrEmpty(name)) pinned.Add(StampOf(name));
                }
            }
            Dictionary<string, List<string>> groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string path in Directory.GetDirectories(BackupDir))
            {
                string dir = path;
                string name = Path.GetFileName(dir);
                // Backup\ may also contain folders the user copied there by hand; never touch those.
                if (!name.StartsWith("App-", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("Data-before-", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("Data-after-", StringComparison.OrdinalIgnoreCase)) continue;
                string stamp = StampOf(dir);
                List<string> group;
                if (!groups.TryGetValue(stamp, out group)) { group = new List<string>(); groups.Add(stamp, group); }
                group.Add(dir);
            }
            List<string> stamps = new List<string>(groups.Keys);
            stamps.Sort(delegate (string a, string b) { return string.CompareOrdinal(b, a); });
            int kept = 0;
            foreach (string stamp in stamps)
            {
                if (pinned.Contains(stamp) || kept < MaxBackupPoints)
                {
                    kept++;
                    continue;
                }
                foreach (string dir in groups[stamp])
                {
                    string name = Path.GetFileName(dir);
                    Say("Eski yedek siliniyor: " + name);
                    RemoveTree(dir);
                }
            }
        }

        // ---------------------------------------------------------------- running application

        public bool AppRunning()
        {
            string prefix = AppDir.TrimEnd('\\') + "\\";
            Process[] processes = Process.GetProcessesByName(AppProcessName);
            foreach (Process p in processes)
            {
                try
                {
                    string path = p.MainModule.FileName;
                    if (path != null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            return false;
        }

        private void WaitForAppClose(bool autoYes)
        {
            if (!AppRunning()) return;
            if (autoYes) throw new ToolException("DeepSeek Harness şu anda çalışıyor. Önce uygulamayı sistem tepsisinden kapatın.");
            Say("DeepSeek Harness çalışıyor. Lütfen sistem tepsisindeki simgeden \"Quit DeepSeek Harness\" ile kapatın.");
            Say("Kapatılınca işlem devam eder.");
            while (AppRunning()) Thread.Sleep(2000);
            Thread.Sleep(2000);
        }

        // ---------------------------------------------------------------- download

        private void DownloadFile(string url, string target, Feed feed)
        {
            string partial = target + ".partial";
            try { if (File.Exists(target)) File.Delete(target); } catch { }
            Exception last = null;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    try { if (File.Exists(partial)) File.Delete(partial); } catch { }
                    HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
                    request.Method = "GET";
                    request.UserAgent = "DSH-Portable/" + ManagerVersion;
                    request.Timeout = 60000;
                    request.ReadWriteTimeout = 120000;
                    request.AllowAutoRedirect = true;
                    ReportProgress(0);
                    using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                    {
                        long total = response.ContentLength;
                        if (total <= 0 && feed != null && !string.IsNullOrEmpty(feed.Size))
                        {
                            long declared;
                            if (long.TryParse(feed.Size, out declared)) total = declared;
                        }
                        using (Stream input = response.GetResponseStream())
                        using (FileStream output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            byte[] buffer = new byte[65536];
                            long done = 0;
                            int lastPercent = -1;
                            int n;
                            while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                output.Write(buffer, 0, n);
                                done += n;
                                if (total > 0)
                                {
                                    int percent = (int)Math.Min(100, done * 100 / total);
                                    if (percent != lastPercent) { lastPercent = percent; ReportProgress(percent); }
                                }
                            }
                        }
                    }
                    try { if (File.Exists(target)) File.Delete(target); } catch { }
                    File.Move(partial, target);
                    ReportProgress(100);
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    try { if (File.Exists(partial)) File.Delete(partial); } catch { }
                    if (attempt < 3) Thread.Sleep(2000);
                }
            }
            throw new ToolException("İndirme başarısız: " + (last != null ? Loc.SystemMessage(last) : Loc.T("bilinmeyen hata")));
        }

        // ---------------------------------------------------------------- install / update

        public void Update(string installerFile, bool checkOnly, bool autoYes)
        {
            EnterOperation();
            try { UpdateCore(installerFile, checkOnly, autoYes); }
            finally { LeaveOperation(); }
        }

        private void UpdateCore(string installerFile, bool checkOnly, bool autoYes)
        {
            string installed = IsInstalled() ? GetAppVersion(AppDir) : null;
            Say("Kurulu sürüm: " + (installed ?? "(uygulama dosyaları eksik)"));
            string installedAt = GetStateValue("installedAt");
            if (!string.IsNullOrEmpty(installedAt)) Say("Kurulum tarihi: " + installedAt);

            Feed feed = null, feedEntry = null;
            string installer = null;
            string version = null;
            if (!string.IsNullOrEmpty(installerFile))
            {
                if (!File.Exists(installerFile)) throw new ToolException("Dosya bulunamadı: " + installerFile);
                installer = Path.GetFullPath(installerFile);
                version = GetInstallerVersion(installer);
                if (string.IsNullOrEmpty(version)) throw new ToolException("Bu dosya DeepSeek Harness kurulum paketi gibi görünmüyor.");
                Say("Verilen kurulum paketi: " + version);
                try
                {
                    feed = ReadFeed(GetFeedUrl());
                    FileInfo same = new FileInfo(installer);
                    if (feed.Version == version && same.Length.ToString(CultureInfo.InvariantCulture) == feed.Size) feedEntry = feed;
                }
                catch (Exception) { Say("UYARI: Resmî güncelleme kaynağına ulaşılamadı; yalnızca imza kontrolü yapılacak."); }
            }
            else
            {
                Say("Resmî güncelleme kaynağı kontrol ediliyor...");
                try
                {
                    feed = ReadFeed(GetFeedUrl());
                }
                catch (Exception ex)
                {
                    string failure = ex.Message;
                    string local = FindLatestLocalInstaller(installed);
                    if (local != null)
                    {
                        installer = local;
                        version = GetInstallerVersion(local);
                        Say("UYARI: Resmî güncelleme kaynağına şu an ulaşılamıyor: " + failure);
                        Say("Daha önce indirilmiş doğrulanmış paket kullanılacak: " + Path.GetFileName(local) + " (" + version + ")");
                        if (checkOnly)
                        {
                            Say("Yeni sürüm var: " + version + ".");
                            return;
                        }
                        WaitForAppClose(autoYes);
                        if (installed != null && !Confirm(installed + " sürümünden " + version + " sürümüne güncellensin mi?", autoYes))
                        {
                            Say("İptal edildi.");
                            return;
                        }
                    }
                    else
                    {
                        Feed cached = ReadCachedFeed(GetFeedUrl());
                        if (cached == null || (installed != null && !VersionNewer(cached.Version, installed))) throw;
                        feed = cached;
                        Say("UYARI: Resmî güncelleme kaynağına şu an ulaşılamıyor: " + failure);
                        Say("Önbellekteki son resmî sürüm bilgisi kullanılacak: " + feed.Version);
                    }
                }
                if (feed != null)
                {
                    Say("Resmî kaynaktaki son sürüm: " + feed.Version);
                    if (installed != null && !VersionNewer(feed.Version, installed))
                    {
                        Say("Kullandığınız sürüm güncel. Yeni bir sürüm indirilmedi.");
                        return;
                    }
                    if (checkOnly)
                    {
                        Say("Yeni sürüm var: " + feed.Version + ".");
                        return;
                    }
                    WaitForAppClose(autoYes);
                    if (installed != null && !Confirm(installed + " sürümünden " + feed.Version + " sürümüne güncellensin mi?", autoYes))
                    {
                        Say("İptal edildi.");
                        return;
                    }
                    feedEntry = feed;
                    Directory.CreateDirectory(UpdatesDir);
                    installer = Path.Combine(UpdatesDir, Path.GetFileName(new Uri(feed.Url).AbsolutePath));
                    Say("İndiriliyor: " + feed.Url);
                    DownloadFile(feed.Url, installer, feed);
                    ReportProgress(-1);
                }
            }

            version = VerifyInstaller(installer, feedEntry);
            if (!string.IsNullOrEmpty(installerFile) && checkOnly) return;
            WaitForAppClose(autoYes);
            if (!string.IsNullOrEmpty(installerFile) && !Confirm((installed ?? "(kurulu değil)") + " sürümü " + version + " sürümüyle değiştirilsin mi? (Verileriniz korunur)", autoYes))
            {
                Say("İptal edildi.");
                return;
            }

            WaitForAppClose(autoYes);
            EnsureTools();
            if (!File.Exists(Extractor)) throw new ToolException("Tools\\dsh-7za.exe bulunamadı.");
            Directory.CreateDirectory(BackupDir);
            Directory.CreateDirectory(UpdatesDir);
            string stamp = NextBackupStamp();
            string backupData = "Data-before-" + version + "-" + stamp;

            Say("Verileriniz yedekleniyor...");
            BackupData(backupData);
            ExpandInstaller(installer, StagingDir);
            AssertAppTree(StagingDir, version);

            Say("Uygulama dosyaları değiştiriliyor...");
            bool moved = false;
            string backupApp = null;
            if (Directory.Exists(AppDir))
            {
                backupApp = "App-" + (installed ?? "bilinmiyor") + "-" + stamp;
                MoveDirectory(AppDir, Path.Combine(BackupDir, backupApp));
                moved = true;
            }
            try
            {
                MoveDirectory(StagingDir, AppDir);
                AssertAppTree(AppDir, version);
            }
            catch (Exception ex)
            {
                try { if (Directory.Exists(AppDir)) RemoveTree(AppDir); } catch { }
                if (moved) { try { MoveDirectory(Path.Combine(BackupDir, backupApp), AppDir); } catch { } }
                throw new ToolException("Değişim sırasında hata; önceki sürüm yeniden yerine kondu, verileriniz değişmedi. " + ex.Message);
            }
            if (moved && installed == null)
            {
                // The folder that was there is not a working copy; it must not be offered as a rollback target.
                try { RemoveTree(Path.Combine(BackupDir, backupApp)); } catch { }
                backupApp = null;
            }
            WriteState(version, installed, feedEntry != null ? feedEntry.Url : installer);
            // Only a file this tool downloaded itself is removed; a user-provided installer stays where it is.
            if (IsUnder(installer, UpdatesDir)) { try { File.Delete(installer); } catch { } }
            try { PruneBackups(new string[] { backupApp, backupData }); } catch { }
            Say("");
            if (installed == null) Say("Tamam. DeepSeek Harness " + version + " sürümü kuruldu.");
            else Say("Tamam. DeepSeek Harness " + version + " sürümüne güncellendi; verileriniz yerinde.");
            if (backupApp != null) Say("Önceki sürüm ve güncelleme öncesi veri yedeği: Backup\\" + backupApp + " ve Backup\\" + backupData);
        }

        // ---------------------------------------------------------------- rollback

        public void Rollback(bool restoreDataFlag, bool autoYes, bool noData)
        {
            EnterOperation();
            try { RollbackCore(restoreDataFlag, autoYes, noData); }
            finally { LeaveOperation(); }
        }

        private void RollbackCore(bool restoreDataFlag, bool autoYes, bool noData)
        {
            List<string> backups = GetBackups("App-*");
            if (backups.Count == 0) throw new ToolException("Geri alınacak önceki sürüm yok (Backup klasöründe uygulama yedeği bulunamadı).");
            string target = backups[0];
            string targetVersion = GetAppVersion(target);
            if (string.IsNullOrEmpty(targetVersion)) throw new ToolException("Yedek bozuk ya da eksik: " + Path.GetFileName(target));
            // A damaged backup is refused here, before the working copy is touched.
            AssertAppTree(target, targetVersion);
            string current = IsInstalled() ? GetAppVersion(AppDir) : null;
            string stampOfTarget = StampOf(target);
            string dataBackup = null;
            List<string> dataBackups = GetBackups("Data-before-*-" + stampOfTarget);
            if (dataBackups.Count > 0) dataBackup = dataBackups[0];

            Say("Kurulu sürüm: " + (current ?? "(uygulama dosyaları eksik)"));
            Say("Önceki sürüm: " + targetVersion);
            WaitForAppClose(autoYes);
            if (!Confirm("Uygulama " + targetVersion + " sürümüne geri alınsın mı?", autoYes)) { Say("İptal edildi."); return; }
            bool restore = false;
            if (!noData && dataBackup != null && Directory.Exists(Path.Combine(dataBackup, "dsh-home")))
            {
                if (restoreDataFlag) restore = true;
                else if (Confirm("Bu sürüme geçerken alınan veri yedeği de geri yüklensin mi? Evet derseniz o günden sonra yapılanlar yedeklenip kenara alınır.", autoYes)) restore = true;
            }

            WaitForAppClose(autoYes);
            string stamp = NextBackupStamp();
            string stateVersion = GetStateValue("version");
            Say("Uygulama dosyaları geri alınıyor...");
            string keptApp = null;
            if (Directory.Exists(AppDir))
            {
                keptApp = "App-" + (current ?? "bilinmiyor") + "-" + stamp;
                MoveDirectory(AppDir, Path.Combine(BackupDir, keptApp));
            }
            try
            {
                MoveDirectory(target, AppDir);
                AssertAppTree(AppDir, null);
            }
            catch (Exception ex)
            {
                string reason = ex.Message;
                // The copy that failed the check must leave the App folder before the previous one returns.
                try { if (Directory.Exists(AppDir)) RemoveTree(AppDir); } catch { }
                if (keptApp == null) throw new ToolException("Geri yükleme başarısız; uygulama dosyaları bulunamadı. " + reason);
                MoveDirectory(Path.Combine(BackupDir, keptApp), AppDir);
                throw new ToolException("Geri yükleme başarısız; mevcut sürüm yeniden yerine kondu. " + reason);
            }
            if (restore)
            {
                Say("Veri yedeği geri yükleniyor...");
                RestoreData(dataBackup, "Data-after-" + stamp);
            }
            WriteState(targetVersion, stateVersion ?? current, "rollback");
            try { PruneBackups(new string[] { keptApp, restore ? "Data-after-" + stamp : null }); } catch { }
            Say("");
            Say("Tamam. Şimdi " + targetVersion + " sürümü kurulu.");
            if (restore) Say("Veriler güncelleme öncesi yedekten geri yüklendi.");
            if (keptApp != null) Say("Değiştirdiğiniz sürüm yedek olarak duruyor: Backup\\" + keptApp);
        }

        public void RestoreBackup(string stamp, bool restoreAppFlag, bool restoreDataFlag, bool autoYes)
        {
            EnterOperation();
            try { RestoreBackupCore(stamp, restoreAppFlag, restoreDataFlag, autoYes); }
            finally { LeaveOperation(); }
        }

        private void RestoreBackupCore(string stamp, bool restoreAppFlag, bool restoreDataFlag, bool autoYes)
        {
            BackupPoint point = null;
            foreach (BackupPoint candidate in GetBackupPoints())
            {
                if (string.Equals(candidate.Stamp, stamp, StringComparison.Ordinal)) { point = candidate; break; }
            }
            if (point == null) throw new ToolException("Seçilen yedek noktası bulunamadı: " + stamp);
            if (!restoreAppFlag && !restoreDataFlag) throw new ToolException("Geri yüklenecek uygulama ya da veri seçilmedi.");

            string when = FormatBackupStamp(point.Stamp);
            string targetVersion = null;
            if (restoreAppFlag)
            {
                if (point.AppDir == null) throw new ToolException("Seçilen yedekte uygulama kopyası yok: " + when);
                targetVersion = GetAppVersion(point.AppDir);
                if (string.IsNullOrEmpty(targetVersion)) throw new ToolException("Yedek bozuk ya da eksik: " + Path.GetFileName(point.AppDir));
                // Validate the selected copy before the working application is touched.
                AssertAppTree(point.AppDir, targetVersion);
            }
            if (restoreDataFlag &&
                (point.DataDir == null || !Directory.Exists(Path.Combine(point.DataDir, "dsh-home"))))
                throw new ToolException("Seçilen yedekte veri kopyası yok: " + when);

            string current = IsInstalled() ? GetAppVersion(AppDir) : null;
            if (current != null) Say("Kurulu sürüm: " + current);
            Say("Seçilen yedek noktası: " + when);
            if (restoreAppFlag) Say("Geri yüklenecek sürüm: " + targetVersion);
            if (restoreDataFlag) Say("Geri yüklenecek veri: Backup\\" + Path.GetFileName(point.DataDir));
            WaitForAppClose(autoYes);

            string question;
            if (restoreAppFlag && restoreDataFlag)
                question = "DeepSeek Harness " + targetVersion + " sürümüne geri alınsın ve " + when + " tarihli veri yedeği geri yüklensin mi? O tarihten sonra yapılan verileriniz yedeklenip kenara alınır.";
            else if (restoreAppFlag)
                question = "Uygulama " + targetVersion + " sürümüne geri alınsın mı? Verileriniz değişmeyecek.";
            else
                question = when + " tarihli veri yedeği geri yüklensin mi? Uygulama sürümü değişmeyecek; mevcut verileriniz yedeklenip kenara alınacak.";
            if (!Confirm(question, autoYes)) { Say("İptal edildi."); return; }

            WaitForAppClose(autoYes);
            string newStamp = NextBackupStamp();
            string stateVersion = GetStateValue("version");
            string keptApp = null;
            if (restoreAppFlag)
            {
                Say("Uygulama dosyaları geri alınıyor...");
                if (Directory.Exists(AppDir))
                {
                    keptApp = "App-" + (current ?? "bilinmiyor") + "-" + newStamp;
                    MoveDirectory(AppDir, Path.Combine(BackupDir, keptApp));
                }
                try
                {
                    MoveDirectory(point.AppDir, AppDir);
                    AssertAppTree(AppDir, null);
                }
                catch (Exception ex)
                {
                    string reason = ex.Message;
                    try { if (Directory.Exists(AppDir)) RemoveTree(AppDir); } catch { }
                    if (keptApp == null) throw new ToolException("Geri yükleme başarısız; uygulama dosyaları bulunamadı. " + reason);
                    MoveDirectory(Path.Combine(BackupDir, keptApp), AppDir);
                    throw new ToolException("Geri yükleme başarısız; mevcut sürüm yeniden yerine kondu. " + reason);
                }
            }
            if (restoreDataFlag)
            {
                Say("Veri yedeği geri yükleniyor...");
                RestoreData(point.DataDir, "Data-after-" + newStamp);
            }
            if (restoreAppFlag) WriteState(targetVersion, stateVersion ?? current, "restore-backup");
            try { PruneBackups(new string[] { keptApp, restoreDataFlag ? "Data-after-" + newStamp : null }); } catch { }
            Say("");
            if (restoreAppFlag && restoreDataFlag)
                Say("Tamam. " + targetVersion + " sürümü ve seçilen veri yedeği geri yüklendi.");
            else if (restoreAppFlag)
                Say("Tamam. Şimdi " + targetVersion + " sürümü kurulu; verileriniz değiştirilmedi.");
            else
                Say("Tamam. Veri yedeği geri yüklendi; uygulama sürümü değiştirilmedi.");
            if (keptApp != null) Say("Değiştirdiğiniz sürüm yedek olarak duruyor: Backup\\" + keptApp);
            if (restoreDataFlag) Say("Geri yükleme öncesi verileriniz yedek olarak duruyor: Backup\\Data-after-" + newStamp);
        }

        // ---------------------------------------------------------------- launch

        // The bundled package manager records two absolute paths after installing a plugin. Once this folder
        // has moved to another drive or folder those paths are stale and every later plugin operation fails.
        // Re-point them here, before the application starts; this only touches files inside Data.
        private void RepairModulesYaml(string dshHome, string storeDir)
        {
            string profileDir = Path.Combine(dshHome, @"profiles\desktop");
            string file = Path.Combine(profileDir, @"node_modules\.modules.yaml");
            if (!File.Exists(file)) return;
            string text;
            try { text = File.ReadAllText(file, Encoding.UTF8); } catch { return; }
            bool changed = false;
            string pattern = "\"{0}\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"";
            Match store = Regex.Match(text, string.Format(CultureInfo.InvariantCulture, pattern, "storeDir"));
            if (store.Success)
            {
                string current = JsonUnescape(store.Groups[1].Value);
                string leaf = Path.GetFileName(current.TrimEnd('\\'));
                if (Regex.IsMatch(leaf, @"^v\d+$"))
                {
                    string expected = Path.Combine(storeDir, leaf);
                    if (!SamePath(current, expected)) { text = text.Replace(store.Value, "\"storeDir\": " + Json(expected)); changed = true; }
                }
            }
            Match virtualStore = Regex.Match(text, string.Format(CultureInfo.InvariantCulture, pattern, "virtualStoreDir"));
            if (virtualStore.Success)
            {
                string current = JsonUnescape(virtualStore.Groups[1].Value);
                string expected = Path.Combine(profileDir, @"node_modules\.pnpm");
                if (!SamePath(current, expected)) { text = text.Replace(virtualStore.Value, "\"virtualStoreDir\": " + Json(expected)); changed = true; }
            }
            if (changed)
            {
                string temp = file + ".portable-tmp";
                try
                {
                    File.WriteAllText(temp, text, new UTF8Encoding(false));
                    File.Copy(temp, file, true);
                    File.Delete(temp);
                }
                catch { }
            }
        }

        // The default workspace is an ordinary folder in Documents (official behaviour). After a Windows
        // reinstall it is gone while the session list still names it, so recreate it empty when needed.
        private void EnsureDefaultWorkspace(string dshHome)
        {
            string registry = Path.Combine(dshHome, @"storages\workspace.json");
            if (!File.Exists(registry)) return;
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(documents)) return;
            string defaultWorkspace = Path.Combine(Path.Combine(documents, "deepseek-harness"), "default-workspace");
            if (Directory.Exists(defaultWorkspace)) return;
            try
            {
                string text = File.ReadAllText(registry, Encoding.UTF8);
                if (text.IndexOf(defaultWorkspace.Replace("\\", "\\\\"), StringComparison.OrdinalIgnoreCase) >= 0) Directory.CreateDirectory(defaultWorkspace);
            }
            catch { }
        }

        private void SetProtocolHandler()
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\dsh"))
            {
                if (key == null) return;
                key.SetValue("", "URL:dsh");
                key.SetValue("URL Protocol", "");
            }
            using (RegistryKey command = Registry.CurrentUser.CreateSubKey(@"Software\Classes\dsh\shell\open\command"))
            {
                if (command == null) return;
                command.SetValue("", "\"" + ExePath + "\" \"%1\"");
            }
        }

        // The application registers dsh:// to its own exe on every launch (sometimes several seconds into
        // start-up); keep pointing the link back at this manager for a while so such links stay inside the
        // portable folder. Returns the worker so a console-mode launch can stay alive until it has finished.
        private Thread StartProtocolWatcher()
        {
            Thread watcher = new Thread(delegate ()
            {
                for (int i = 0; i < 20; i++)
                {
                    Thread.Sleep(2000);
                    try { SetProtocolHandler(); } catch { }
                }
            });
            // In console mode the process ends when Main returns, so the host thread must be foreground.
            watcher.IsBackground = !CliMode;
            watcher.Start();
            return watcher;
        }

        public Process Launch(string[] extraArgs)
        {
            string exe = Path.Combine(AppDir, AppExeName);
            if (!File.Exists(exe)) throw new ToolException("Uygulama henüz kurulu değil. Önce kurun (Kur düğmesi ya da --install).");
            if (!IsInstalled()) throw new ToolException("Uygulama dosyaları eksik ya da bozuk. Kur (ya da Güncelle) ile yeniden kurun.");
            string dshHome = Path.Combine(DataDir, "dsh-home");
            string userData = Path.Combine(DataDir, "electron-userdata");
            string storeDir = Path.Combine(DataDir, "pnpm-store");
            Directory.CreateDirectory(dshHome);
            Directory.CreateDirectory(userData);
            Directory.CreateDirectory(storeDir);
            RepairModulesYaml(dshHome, storeDir);
            EnsureDefaultWorkspace(dshHome);
            RefreshStaleShortcuts();

            ProcessStartInfo info = new ProcessStartInfo();
            info.FileName = exe;
            info.WorkingDirectory = AppDir;
            info.UseShellExecute = false;
            info.EnvironmentVariables["DSH_HOME"] = dshHome;
            info.EnvironmentVariables["DSH_SESSIONS_DIR"] = Path.Combine(dshHome, "sessions");
            info.EnvironmentVariables["MNEMON_DATA_DIR"] = Path.Combine(dshHome, ".mnemon");
            info.EnvironmentVariables["BILI_CONFIG_FILE"] = Path.Combine(dshHome, "billion-context", "billion-context.json");
            info.EnvironmentVariables["BILI_SESSIONS_DIR"] = Path.Combine(dshHome, "billion-context", "sessions");
            info.EnvironmentVariables["MNEMON_CLI_PATH"] = Path.Combine(dshHome, "mnemon-cli", "bin", "mnemon.js");
            info.EnvironmentVariables["AGENT_COMPARE_HOME"] = Path.Combine(dshHome, "agent-compare");
            info.EnvironmentVariables["CRAFT_ANYTHING_ROOT"] = Path.Combine(dshHome, "craft-anything");
            Directory.CreateDirectory(Path.Combine(dshHome, "craft-anything"));
            Directory.CreateDirectory(Path.Combine(dshHome, "sessions"));
            Directory.CreateDirectory(Path.Combine(dshHome, ".mnemon"));
            Directory.CreateDirectory(Path.Combine(dshHome, "billion-context", "sessions"));
            Directory.CreateDirectory(Path.Combine(dshHome, "agent-compare"));
            info.EnvironmentVariables["PNPM_CONFIG_STORE_DIR"] = storeDir;
            info.EnvironmentVariables["PNPM_CONFIG_CACHE_DIR"] = Path.Combine(DataDir, "pnpm-cache");
            info.EnvironmentVariables["PNPM_CONFIG_STATE_DIR"] = Path.Combine(DataDir, "pnpm-state");
            StringBuilder args = new StringBuilder();
            args.Append("--user-data-dir=\"").Append(userData).Append("\"");
            if (extraArgs != null)
            {
                foreach (string arg in extraArgs) args.Append(' ').Append(QuoteArg(arg));
            }
            info.Arguments = args.ToString();
            Process process = Process.Start(info);
            Thread watcher = StartProtocolWatcher();
            if (CliMode) watcher.Join();
            return process;
        }

        // ---------------------------------------------------------------- shortcut

        private void WriteShortcut(string lnkPath)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new ToolException("Windows komut kabuğu (WScript.Shell) bulunamadı.");
            dynamic shell = Activator.CreateInstance(shellType);
            dynamic link = shell.CreateShortcut(lnkPath);
            link.TargetPath = ExePath;
            link.Arguments = "--launch";
            link.WorkingDirectory = Root;
            link.IconLocation = ExePath + ",0";
            link.Description = Loc.T("DeepSeek Harness (Taşınabilir)");
            link.Save();
            try { Marshal.FinalReleaseComObject(link); Marshal.FinalReleaseComObject(shell); } catch { }
        }

        // mode: null/"all" = desktop + Start menu, "desktop", "startmenu"
        public List<string> CreateShortcuts(string mode)
        {
            string m = string.IsNullOrEmpty(mode) ? "all" : mode.Trim().ToLowerInvariant();
            bool desktop = m == "all" || m == "desktop";
            bool startMenu = m == "all" || m == "startmenu";
            if (!desktop && !startMenu) throw new ToolException("Kısayol hedefi anlaşılmadı: " + mode + " (desktop ya da startmenu olmalı).");
            if (!IsInstalled()) throw new ToolException("Uygulama henüz kurulu değil. Kısayol yalnızca kurulumdan sonra oluşturulabilir; önce kurun.");
            List<string> created = new List<string>();
            if (desktop)
            {
                string dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrEmpty(dir))
                {
                    string path = Path.Combine(dir, "DeepSeek Harness.lnk");
                    WriteShortcut(path);
                    created.Add(path);
                }
            }
            if (startMenu)
            {
                string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                if (!string.IsNullOrEmpty(programs))
                {
                    string dir = Path.Combine(programs, "DeepSeek Harness");
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, "DeepSeek Harness.lnk");
                    WriteShortcut(path);
                    created.Add(path);
                }
            }
            foreach (string path in created) Say("Kısayol oluşturuldu: " + path);
            return created;
        }

        // A shortcut created before the folder was moved still names the old place. When its target is gone,
        // point the shortcut at this manager again.
        public void RefreshStaleShortcuts()
        {
            try
            {
                List<string> candidates = new List<string>();
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrEmpty(desktop)) candidates.Add(Path.Combine(desktop, "DeepSeek Harness.lnk"));
                string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                if (!string.IsNullOrEmpty(programs)) candidates.Add(Path.Combine(Path.Combine(programs, "DeepSeek Harness"), "DeepSeek Harness.lnk"));
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                dynamic shell = Activator.CreateInstance(shellType);
                foreach (string lnk in candidates)
                {
                    if (!File.Exists(lnk)) continue;
                    string target = null;
                    try { dynamic existing = shell.CreateShortcut(lnk); target = existing.TargetPath; try { Marshal.FinalReleaseComObject(existing); } catch { } }
                    catch { continue; }
                    if (string.IsNullOrEmpty(target)) continue;
                    if (!string.Equals(Path.GetFileName(target), "DSH-Portable.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (SamePath(target, ExePath)) continue;
                    if (File.Exists(target)) continue;
                    WriteShortcut(lnk);
                    Say("Kısayol güncellendi: " + lnk);
                }
                try { Marshal.FinalReleaseComObject(shell); } catch { }
            }
            catch { }
        }
    }

    // -------------------------------------------------------------------- window

    internal static class Theme
    {
        public static readonly Color WindowBg = Color.FromArgb(24, 25, 28);
        public static readonly Color TitleText = Color.FromArgb(242, 244, 247);
        public static readonly Color Muted = Color.FromArgb(139, 144, 153);
        public static readonly Color Muted2 = Color.FromArgb(112, 118, 127);
        public static readonly Color StatusText = Color.FromArgb(237, 239, 242);
        public static readonly Color CardBg = Color.FromArgb(30, 32, 36);
        public static readonly Color CardBorder = Color.FromArgb(46, 49, 55);
        public static readonly Color Accent = Color.FromArgb(77, 107, 254);
        public static readonly Color AccentHot = Color.FromArgb(96, 123, 255);
        public static readonly Color AccentDown = Color.FromArgb(66, 92, 224);
        public static readonly Color Ok = Color.FromArgb(63, 185, 80);
        public static readonly Color Warn = Color.FromArgb(227, 160, 8);
        public static readonly Color Neutral = Color.FromArgb(107, 114, 128);

        public static GraphicsPath Round(Rectangle r, int diameter)
        {
            GraphicsPath path = new GraphicsPath();
            int d = Math.Max(1, Math.Min(diameter, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    // A button is still the standard Windows button control (keyboard and accessibility behave normally);
    // only its painting is replaced so it follows the dark look.
    internal sealed class FlatButton : Button
    {
        private bool primary;
        private bool hot;
        private bool down;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            TabStop = true;
        }

        public bool Primary
        {
            get { return primary; }
            set { if (primary != value) { primary = value; Invalidate(); } }
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { hot = false; down = false; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color parentBg = Parent != null ? Parent.BackColor : Theme.WindowBg;
            g.Clear(parentBg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            int radius = 9;
            Color bg, border, text;
            if (primary)
            {
                if (!Enabled) { bg = Color.FromArgb(37, 44, 78); border = Color.FromArgb(46, 54, 92); text = Color.FromArgb(118, 128, 168); }
                else
                {
                    bg = down ? Theme.AccentDown : (hot ? Theme.AccentHot : Theme.Accent);
                    border = bg;
                    text = Color.White;
                }
            }
            else
            {
                if (!Enabled) { bg = Color.FromArgb(29, 31, 35); border = Color.FromArgb(40, 43, 48); text = Color.FromArgb(92, 97, 105); }
                else
                {
                    bg = down ? Color.FromArgb(30, 33, 37) : (hot ? Color.FromArgb(48, 52, 59) : Color.FromArgb(38, 41, 46));
                    border = Color.FromArgb(58, 62, 70);
                    text = Color.FromArgb(230, 232, 236);
                }
            }
            using (GraphicsPath path = Theme.Round(r, radius))
            {
                using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, path);
                using (Pen p = new Pen(border)) g.DrawPath(p, path);
                if (Focused && ShowFocusCues)
                {
                    Rectangle fr = Rectangle.Inflate(r, -4, -4);
                    using (GraphicsPath fp = Theme.Round(fr, Math.Max(4, radius - 3)))
                    using (Pen dot = new Pen(Color.FromArgb(170, text))) { dot.DashStyle = DashStyle.Dot; g.DrawPath(dot, fp); }
                }
            }
            TextRenderer.DrawText(g, Text, Font, r, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    internal sealed class DotControl : Control
    {
        private Color dotColor = Theme.Neutral;

        public DotControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
        }

        public Color DotColor
        {
            get { return dotColor; }
            set { dotColor = value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.WindowBg);
            using (SolidBrush b = new SolidBrush(dotColor)) e.Graphics.FillEllipse(b, 0, 0, Width - 1, Height - 1);
        }
    }

    internal sealed class ProgressBarEx : Control
    {
        private int value;
        private bool marquee;
        private int marqueePos;
        private System.Windows.Forms.Timer timer;

        public ProgressBarEx()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Height = 6;
        }

        public int Value
        {
            get { return value; }
            set { int v = Math.Max(0, Math.Min(100, value)); if (v != this.value) { this.value = v; Invalidate(); } }
        }

        public bool Marquee
        {
            get { return marquee; }
            set
            {
                if (marquee == value) return;
                marquee = value;
                if (marquee)
                {
                    if (timer == null) { timer = new System.Windows.Forms.Timer(); timer.Interval = 30; timer.Tick += delegate { marqueePos = (marqueePos + 3) % 160; Invalidate(); }; }
                    marqueePos = 0;
                    timer.Start();
                }
                else if (timer != null) timer.Stop();
                Invalidate();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null) { timer.Stop(); timer.Dispose(); timer = null; }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.WindowBg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int h = Math.Max(4, Height);
            Rectangle track = new Rectangle(0, 0, Width - 1, h - 1);
            int radius = h;
            using (GraphicsPath tp = Theme.Round(track, radius))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(40, 43, 49))) g.FillPath(tb, tp);
            Rectangle fill;
            if (marquee)
            {
                int seg = Math.Max(Width / 4, 28);
                int x = marqueePos * (Width + seg) / 160 - seg;
                int left = Math.Max(0, x);
                int right = Math.Min(Width - 1, x + seg);
                if (right - left < 4) return;
                fill = new Rectangle(left, 0, right - left, h - 1);
            }
            else
            {
                int w = (int)((long)(Width - 1) * value / 100);
                if (w < 3) return;
                fill = new Rectangle(0, 0, Math.Max(w, radius), h - 1);
                if (fill.Width > Width - 1) fill.Width = Width - 1;
            }
            using (GraphicsPath fp = Theme.Round(fill, radius))
            using (SolidBrush fb = new SolidBrush(Theme.Accent)) g.FillPath(fb, fp);
        }
    }

    internal sealed class MainForm : Form
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private readonly Engine engine;
        private readonly float scale;
        private PictureBox iconBox;
        private Label titleLabel, subtitleLabel, statusLabel, detailLabel, footerLabel;
        private DotControl dot;
        private ProgressBarEx progress;
        private Panel logPanel;
        private TextBox logBox;
        private FlatButton btnMain, btnLaunch, btnRollback, btnShortcut, btnLanguage, btnCheck;
        private bool busy;
        private bool checking;
        private int checkSequence;
        private CheckResult lastResult;
        private string installedVersion;
        private string feedVersion;
        private bool feedOk;
        private string checkError;

        public MainForm(Engine engine)
        {
            this.engine = engine;
            scale = 1f;
            try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = Math.Max(1f, g.DpiX / 96f); } catch { }
            engine.Log = delegate (string text) { AppendLog(text); };
            engine.Progress = delegate (int percent) { SetProgress(percent); };
            engine.ConfirmHandler = delegate (string question)
            {
                return MessageBox.Show(this, question + "\r\n\r\n" + Loc.T("Devam edilsin mi?"), "DeepSeek Harness", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            };
            BuildUi();
            Shown += delegate { try { engine.RefreshStaleShortcuts(); } catch { } StartCheck(false); };
        }

        private int S(int value) { return (int)Math.Round(value * scale); }

        private Label MakeLabel(string text, float size, FontStyle style, Color color, int x, int y, bool autoSize)
        {
            Label label = new Label();
            label.Text = text;
            label.Font = new Font("Segoe UI", size, style);
            label.ForeColor = color;
            label.BackColor = Theme.WindowBg;
            label.AutoSize = autoSize;
            label.Location = new Point(S(x), S(y));
            label.UseMnemonic = false;
            return label;
        }

        private void BuildUi()
        {
            Text = Loc.T("DeepSeek Harness — Taşınabilir Yönetici");
            Font = new Font("Segoe UI", 9F);
            BackColor = Theme.WindowBg;
            ForeColor = Theme.StatusText;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(S(600), S(452));
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            KeyPreview = true;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            iconBox = new PictureBox();
            iconBox.Location = new Point(S(22), S(18));
            iconBox.Size = new Size(S(48), S(48));
            iconBox.SizeMode = PictureBoxSizeMode.Zoom;
            iconBox.BackColor = Theme.WindowBg;
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("res.icon"))
                {
                    if (s != null)
                    {
                        byte[] ico = new byte[s.Length];
                        int read = 0;
                        while (read < ico.Length) { int n = s.Read(ico, read, ico.Length - read); if (n <= 0) break; read += n; }
                        Bitmap logo = IconBitmap(ico, S(48));
                        if (logo != null) iconBox.Image = logo;
                    }
                }
            }
            catch { }
            Controls.Add(iconBox);

            titleLabel = MakeLabel("DeepSeek Harness", 15F, FontStyle.Bold, Theme.TitleText, 84, 14, true);
            Controls.Add(titleLabel);
            subtitleLabel = MakeLabel(Loc.T("Taşınabilir Yönetici"), 9F, FontStyle.Regular, Theme.Muted, 86, 44, true);
            Controls.Add(subtitleLabel);

            btnLanguage = new FlatButton();
            btnLanguage.Location = new Point(S(526), S(16));
            btnLanguage.Size = new Size(S(52), S(28));
            btnLanguage.Click += delegate { ToggleLanguage(); };
            Controls.Add(btnLanguage);

            btnCheck = new FlatButton();
            btnCheck.Location = new Point(S(432), S(16));
            btnCheck.Size = new Size(S(82), S(28));
            btnCheck.Text = Loc.T("Kontrol Et");
            btnCheck.Click += delegate { StartCheck(true); };
            Controls.Add(btnCheck);

            dot = new DotControl();
            dot.Location = new Point(S(22), S(98));
            dot.Size = new Size(S(10), S(10));
            Controls.Add(dot);
            statusLabel = MakeLabel(Loc.T("Sürüm kontrol ediliyor…"), 10.5F, FontStyle.Bold, Theme.StatusText, 40, 89, true);
            Controls.Add(statusLabel);
            detailLabel = MakeLabel("", 8.75F, FontStyle.Regular, Theme.Muted, 40, 113, false);
            detailLabel.Size = new Size(S(538), S(20));
            detailLabel.AutoEllipsis = true;
            Controls.Add(detailLabel);

            progress = new ProgressBarEx();
            progress.Location = new Point(S(22), S(142));
            progress.Size = new Size(S(556), S(6));
            Controls.Add(progress);

            btnMain = new FlatButton();
            btnMain.Location = new Point(S(22), S(162));
            btnMain.Size = new Size(S(172), S(36));
            btnMain.Click += delegate { OnMain(); };
            Controls.Add(btnMain);

            btnLaunch = new FlatButton();
            btnLaunch.Location = new Point(S(202), S(162));
            btnLaunch.Size = new Size(S(126), S(36));
            btnLaunch.Text = Loc.T("Başlat");
            btnLaunch.Click += delegate { OnLaunch(); };
            Controls.Add(btnLaunch);

            btnRollback = new FlatButton();
            btnRollback.Location = new Point(S(336), S(162));
            btnRollback.Size = new Size(S(112), S(36));
            btnRollback.Text = Loc.T("Yedekten Yükle");
            btnRollback.Click += delegate { OnRollback(); };
            Controls.Add(btnRollback);

            btnShortcut = new FlatButton();
            btnShortcut.Location = new Point(S(456), S(162));
            btnShortcut.Size = new Size(S(122), S(36));
            btnShortcut.Text = Loc.T("Kısayol");
            btnShortcut.Click += delegate { OnShortcut(); };
            Controls.Add(btnShortcut);

            logPanel = new Panel();
            logPanel.Location = new Point(S(22), S(212));
            logPanel.Size = new Size(S(556), S(204));
            logPanel.BackColor = Theme.WindowBg;
            logPanel.Paint += delegate (object sender, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, logPanel.Width - 1, logPanel.Height - 1);
                using (GraphicsPath path = Theme.Round(r, 12))
                {
                    using (SolidBrush b = new SolidBrush(Theme.CardBg)) e.Graphics.FillPath(b, path);
                    using (Pen p = new Pen(Theme.CardBorder)) e.Graphics.DrawPath(p, path);
                }
            };
            logBox = new TextBox();
            logBox.Multiline = true;
            logBox.ReadOnly = true;
            logBox.BorderStyle = BorderStyle.None;
            logBox.BackColor = Theme.CardBg;
            logBox.ForeColor = Color.FromArgb(203, 208, 216);
            logBox.Font = new Font("Consolas", 9F);
            logBox.ScrollBars = ScrollBars.Vertical;
            logBox.TabStop = false;
            logBox.HandleCreated += delegate { try { SetWindowTheme(logBox.Handle, "DarkMode_Explorer", null); } catch { } };
            logBox.Location = new Point(S(14), S(12));
            logBox.Size = new Size(logPanel.Width - S(26), logPanel.Height - S(24));
            logPanel.Controls.Add(logBox);
            Controls.Add(logPanel);

            footerLabel = MakeLabel(Loc.T("Kurulum dosyası yalnızca resmî kaynaktan gelir; imza her zaman, SHA-512 özeti kaynak erişilebilirse doğrulanır."), 8F, FontStyle.Regular, Theme.Muted2, 22, 426, true);
            Controls.Add(footerLabel);

            btnLanguage.Text = Loc.IsEnglish ? "TR" : "EN";
            UpdateButtons();
        }

        private void ApplyLanguage()
        {
            Text = Loc.T("DeepSeek Harness — Taşınabilir Yönetici");
            subtitleLabel.Text = Loc.T("Taşınabilir Yönetici");
            btnLaunch.Text = Loc.T("Başlat");
            btnRollback.Text = Loc.T("Yedekten Yükle");
            btnShortcut.Text = Loc.T("Kısayol");
            btnCheck.Text = Loc.T("Kontrol Et");
            footerLabel.Text = Loc.T("Kurulum dosyası yalnızca resmî kaynaktan gelir; imza her zaman, SHA-512 özeti kaynak erişilebilirse doğrulanır.");
            btnLanguage.Text = Loc.IsEnglish ? "TR" : "EN";
            if (!checking && lastResult == null)
            {
                statusLabel.Text = Loc.T("Sürüm kontrol ediliyor…");
                detailLabel.Text = "";
            }
        }

        private void ToggleLanguage()
        {
            if (busy) return;
            Loc.SetLanguage(Loc.IsEnglish ? "tr" : "en", true);
            ApplyLanguage();
            if (checking) { ApplyCheckingStatus(); UpdateButtons(); return; }
            if (lastResult != null) RenderResult(lastResult);
            else UpdateButtons();
        }

        private void ApplyCheckingStatus()
        {
            string installedNow = installedVersion ?? (IsInstalledSafe() ? Engine.GetAppVersion(engine.AppDir) : null);
            statusLabel.Text = installedNow != null ? Loc.F("Kurulu sürüm: {0} · Güncelleme kontrol ediliyor…", installedNow) : Loc.T("Sürüm kontrol ediliyor…");
            detailLabel.Text = Loc.T("Bağlantı kuruluyor…");
        }

        private bool IsInstalledSafe()
        {
            try { return engine.IsInstalled(); } catch { return false; }
        }

        // The icon frames are PNG-compressed, which Icon.ToBitmap cannot convert; read the frame directly.
        private static Bitmap IconBitmap(byte[] ico, int size)
        {
            if (ico == null || ico.Length < 6) return null;
            int count = BitConverter.ToInt16(ico, 4);
            int bestOffset = -1, bestSize = 0, bestDiff = int.MaxValue;
            for (int i = 0; i < count; i++)
            {
                int o = 6 + i * 16;
                if (o + 16 > ico.Length) break;
                int w = ico[o] == 0 ? 256 : ico[o];
                int len = BitConverter.ToInt32(ico, o + 8);
                int off = BitConverter.ToInt32(ico, o + 12);
                if (off < 0 || len <= 0 || off + len > ico.Length) continue;
                int diff = Math.Abs(w - size);
                if (diff < bestDiff) { bestDiff = diff; bestOffset = off; bestSize = len; }
            }
            if (bestOffset < 0) return null;
            using (MemoryStream ms = new MemoryStream(ico, bestOffset, bestSize))
            using (Image img = Image.FromStream(ms))
            {
                return new Bitmap(img);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int on = 1;
                DwmSetWindowAttribute(Handle, 20, ref on, 4);
                DwmSetWindowAttribute(Handle, 19, ref on, 4);
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Closing in the middle of an install/update/rollback would stop the file swap half way.
            if (busy)
            {
                e.Cancel = true;
                try { detailLabel.Text = Loc.T("İşlem sürüyor — bitmesini bekleyin."); } catch { }
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && !busy) { Close(); e.Handled = true; return; }
            base.OnKeyDown(e);
        }

        private void AppendLog(string text)
        {
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { AppendLog(text); })); } catch { }
                return;
            }
            if (logBox == null) return;
            if (text.Length == 0) { if (logBox.TextLength > 0) logBox.AppendText("\r\n"); return; }
            logBox.AppendText(text + "\r\n");
            logBox.SelectionStart = logBox.TextLength;
            logBox.ScrollToCaret();
        }

        private void SetProgress(int percent)
        {
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(delegate { SetProgress(percent); })); } catch { }
                return;
            }
            if (progress == null) return;
            if (percent < 0) { progress.Marquee = true; }
            else { progress.Marquee = false; progress.Value = percent; }
        }

        private void StartCheck(bool forceLive)
        {
            if (busy || checking) return;
            installedVersion = IsInstalledSafe() ? Engine.GetAppVersion(engine.AppDir) : null;
            if (!forceLive)
            {
                CheckResult cached = null;
                try { cached = engine.CheckFromFreshCache(); } catch { }
                if (cached != null)
                {
                    OnChecked(cached);
                    return;
                }
            }
            checking = true;
            int sequence = ++checkSequence;
            ApplyCheckingStatus();
            dot.DotColor = Theme.Neutral;
            UpdateButtons();
            Thread thread = new Thread(delegate ()
            {
                CheckResult result = engine.Check(false);
                try { BeginInvoke(new Action(delegate { if (sequence == checkSequence && !busy) OnChecked(result); })); } catch { }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        private void OnChecked(CheckResult result)
        {
            checking = false;
            RenderResult(result);
        }

        private void RenderResult(CheckResult result)
        {
            lastResult = result;
            installedVersion = result.Installed;
            feedVersion = result.FeedVersion;
            feedOk = result.FeedOk;
            checkError = result.Error;
            string installedAt = engine.GetStateValue("installedAt");
            string cacheNote = result.CheckedAtUtc.HasValue ? result.CheckedAtUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "-";
            string feedText;
            if (result.CacheFresh && feedOk)
                feedText = Loc.F("Önbellekten · Son başarılı kontrol: {0}", cacheNote);
            else if (result.FromCache && feedOk)
                feedText = Loc.F("Önbellekteki son sürüm: {0} · Son başarılı kontrol: {1}", feedVersion, cacheNote);
            else if (result.FromCache)
                feedText = Loc.F("Güncellik doğrulanamadı · Son başarılı kontrol: {0} · Son bilinen resmî sürüm: {1}", cacheNote, feedVersion);
            else if (feedOk)
                feedText = result.Offline ? Loc.F("Çevrimdışı doğrulanmış sürüm: {0} · Resmî güncelleme kaynağı şu an yanıt vermiyor", feedVersion) : Loc.F("Resmî kaynaktaki sürüm: {0}", feedVersion);
            else
                feedText = Loc.T("Sürüm kontrolü yapılamadı — resmî güncelleme sunucusuna ulaşılamıyor");
            if (installedVersion == null)
            {
                dot.DotColor = feedOk ? Theme.Neutral : Theme.Warn;
                statusLabel.Text = Loc.T("DeepSeek Harness kurulu değil");
                detailLabel.Text = feedOk ? (feedText + Loc.T(" · Kurmak için \"Kur\" düğmesine basın")) : feedText;
            }
            else if (feedOk && Engine.VersionNewer(feedVersion, installedVersion))
            {
                dot.DotColor = Theme.Warn;
                statusLabel.Text = Loc.F("Yeni sürüm hazır: {0}", feedVersion);
                detailLabel.Text = result.FromCache
                    ? Loc.F("Kurulu sürüm: {0} · Önbellekteki son sürüm: {1} (son başarılı kontrol: {2}) · Güncellemek için \"Güncelle\" düğmesine basın", installedVersion, feedVersion, cacheNote)
                    : result.Offline
                    ? Loc.F("Kurulu sürüm: {0} · Güncellemek için \"Güncelle\" düğmesine basın · Çevrimdışı doğrulanmış paket kullanılacak", installedVersion)
                    : Loc.F("Kurulu sürüm: {0} · Güncellemek için \"Güncelle\" düğmesine basın", installedVersion);
            }
            else if (feedOk)
            {
                dot.DotColor = Theme.Ok;
                statusLabel.Text = Loc.F("Kurulu sürüm: {0} · Güncel", installedVersion);
                detailLabel.Text = feedText + (string.IsNullOrEmpty(installedAt) ? "" : Loc.T(" · Kurulum: ") + installedAt);
            }
            else
            {
                dot.DotColor = Theme.Warn;
                statusLabel.Text = Loc.F("Kurulu sürüm: {0}", installedVersion);
                detailLabel.Text = feedText;
            }
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool installed = installedVersion != null;
            bool newer = installed && feedOk && Engine.VersionNewer(feedVersion, installedVersion);
            btnLaunch.Enabled = !busy && installed;
            btnMain.Enabled = !busy && !checking && (!installed || newer || !feedOk);
            if (!installed) btnMain.Text = (feedOk && feedVersion != null) ? Loc.F("Kur ({0})", feedVersion) : Loc.T("Kur");
            else if (newer) btnMain.Text = Loc.F("Güncelle ({0})", feedVersion);
            else btnMain.Text = Loc.T("Güncelle");
            // The recommended next step is the highlighted one.
            bool launchIsPrimary = installed && !newer;
            btnMain.Primary = !launchIsPrimary;
            btnLaunch.Primary = launchIsPrimary;
            btnRollback.Enabled = !busy && !checking && engine.HasBackupPoints();
            btnShortcut.Enabled = !busy && !checking && installed;
            btnLanguage.Enabled = !busy;
            btnCheck.Enabled = !busy && !checking;
        }

        private void RunOperation(string kind, Action work)
        {
            if (busy || checking) return;
            busy = true;
            checking = false;
            checkSequence++;
            lastResult = null;
            UpdateButtons();
            if (kind == "install") statusLabel.Text = Loc.T("Kuruluyor…");
            else if (kind == "update") statusLabel.Text = Loc.T("Güncelleniyor…");
            else if (kind == "rollback") statusLabel.Text = Loc.T("Geri alınıyor…");
            else if (kind == "restore") statusLabel.Text = Loc.T("Yedekten geri yükleniyor…");
            dot.DotColor = Theme.Neutral;
            progress.Marquee = true;
            Thread thread = new Thread(delegate ()
            {
                string error = null;
                try { work(); }
                catch (Exception ex) { error = ex.Message; }
                try { BeginInvoke(new Action(delegate { OnDone(kind, error); })); } catch { }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        private void OnDone(string kind, string error)
        {
            busy = false;
            progress.Marquee = false;
            progress.Value = 0;
            if (error != null)
            {
                AppendLog(Loc.F("HATA: {0}", error));
                MessageBox.Show(this, error, "DeepSeek Harness", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            else if (kind == "install" || kind == "update")
            {
                string installed = Engine.GetAppVersion(engine.AppDir);
                if (installed != null && MessageBox.Show(this, Loc.F("DeepSeek Harness {0} hazır.\r\n\r\nŞimdi açılsın mı?", installed), "DeepSeek Harness", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    try { engine.Launch(null); AppendLog(Loc.T("Uygulama başlatıldı.")); }
                    catch (Exception ex) { AppendLog(Loc.F("HATA: {0}", Loc.SystemMessage(ex))); }
                }
            }
            StartCheck(false);
        }

        private void OnLaunch()
        {
            try { engine.Launch(null); AppendLog(Loc.T("Uygulama başlatıldı.")); }
            catch (Exception ex)
            {
                string message = Loc.SystemMessage(ex);
                AppendLog(Loc.F("HATA: {0}", message));
                MessageBox.Show(this, message, "DeepSeek Harness", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnMain()
        {
            if (installedVersion == null)
            {
                RunOperation("install", delegate { engine.Update(null, false, true); });
                return;
            }
            string question = Loc.T("Kaynak kontrol edilsin ve yeni sürüm varsa güncellensin mi? (Verileriniz korunur)");
            if (MessageBox.Show(this, question, "DeepSeek Harness", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            RunOperation("update", delegate { engine.Update(null, false, true); });
        }

        private void OnRollback()
        {
            List<BackupPoint> points;
            try { points = engine.GetBackupPoints(); }
            catch (Exception ex)
            {
                string message = Loc.SystemMessage(ex);
                AppendLog(Loc.F("HATA: {0}", message));
                MessageBox.Show(this, message, "DeepSeek Harness", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (points.Count == 0)
            {
                MessageBox.Show(this, Loc.T("Uygun yedek noktası bulunamadı."), "DeepSeek Harness", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            BackupPoint chosen = null;
            bool restoreApp = false, restoreData = false;
            using (Form dlg = new Form())
            {
                dlg.Text = Loc.T("Yedekten geri yükle");
                dlg.ClientSize = new Size(S(620), S(440));
                dlg.BackColor = Theme.WindowBg;
                dlg.ForeColor = Theme.StatusText;
                dlg.Font = new Font("Segoe UI", 9F);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.ShowInTaskbar = false;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.AutoScaleMode = AutoScaleMode.None;

                Label intro = MakeLabel(Loc.T("Geri dönmek istediğiniz yedek noktasını seçin."), 9.5F, FontStyle.Regular, Theme.StatusText, 22, 18, true);
                dlg.Controls.Add(intro);
                ListBox list = new ListBox();
                list.Location = new Point(S(22), S(46));
                list.Size = new Size(S(576), S(190));
                list.BackColor = Theme.CardBg;
                list.ForeColor = Theme.StatusText;
                list.Font = new Font("Segoe UI", 9.5F);
                list.BorderStyle = BorderStyle.FixedSingle;
                list.IntegralHeight = false;
                foreach (BackupPoint point in points)
                {
                    string app = point.AppVersion != null ? point.AppVersion : (point.AppDir != null ? Loc.T("(bozuk ya da eksik)") : Loc.T("(uygulama yok)"));
                    string data = point.DataDir == null ? Loc.T("yok") : (point.DataIsPostRollback ? Loc.T("geri alma sonrası") : Loc.T("güncelleme öncesi"));
                    list.Items.Add(Loc.F("{0} · Uygulama: {1} · Veri: {2}", Engine.FormatBackupStamp(point.Stamp), app, data));
                }
                dlg.Controls.Add(list);

                CheckBox chkApp = new CheckBox();
                chkApp.Location = new Point(S(22), S(250));
                chkApp.AutoSize = true;
                chkApp.BackColor = Theme.WindowBg;
                chkApp.ForeColor = Theme.StatusText;
                chkApp.Text = Loc.T("Uygulama dosyalarını seçilen sürüme geri al");
                dlg.Controls.Add(chkApp);
                CheckBox chkData = new CheckBox();
                chkData.Location = new Point(S(22), S(282));
                chkData.AutoSize = true;
                chkData.BackColor = Theme.WindowBg;
                chkData.ForeColor = Theme.StatusText;
                chkData.Text = Loc.T("Bu noktadaki veri yedeğini de geri yükle");
                dlg.Controls.Add(chkData);
                Label note = MakeLabel(Loc.T("Uygulama kapatılır; mevcut sürüm ve geri yüklenecekse mevcut veriler önce yedeklenir."), 8.5F, FontStyle.Regular, Theme.Muted, 22, 324, false);
                note.Size = new Size(S(576), S(38));
                dlg.Controls.Add(note);

                FlatButton ok = new FlatButton();
                ok.Location = new Point(S(350), S(382));
                ok.Size = new Size(S(120), S(36));
                ok.Text = Loc.T("Geri Yükle");
                ok.Primary = true;
                dlg.Controls.Add(ok);
                FlatButton cancel = new FlatButton();
                cancel.Location = new Point(S(478), S(382));
                cancel.Size = new Size(S(120), S(36));
                cancel.Text = Loc.T("Vazgeç");
                dlg.Controls.Add(cancel);
                dlg.AcceptButton = ok;
                dlg.CancelButton = cancel;

                list.SelectedIndexChanged += delegate
                {
                    if (list.SelectedIndex < 0) { ok.Enabled = false; return; }
                    BackupPoint point = points[list.SelectedIndex];
                    bool canApp = point.AppDir != null && !string.IsNullOrEmpty(point.AppVersion);
                    bool canData = point.DataDir != null && Directory.Exists(Path.Combine(point.DataDir, "dsh-home"));
                    chkApp.Enabled = canApp;
                    chkApp.Checked = canApp;
                    chkData.Enabled = canData;
                    chkData.Checked = canData;
                    ok.Enabled = canApp || canData;
                };
                ok.Click += delegate
                {
                    if (list.SelectedIndex < 0) return;
                    bool app = chkApp.Enabled && chkApp.Checked;
                    bool data = chkData.Enabled && chkData.Checked;
                    if (!app && !data) return;
                    chosen = points[list.SelectedIndex];
                    restoreApp = app;
                    restoreData = data;
                    dlg.DialogResult = DialogResult.OK;
                    dlg.Close();
                };
                cancel.Click += delegate { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };
                if (list.Items.Count > 0) list.SelectedIndex = 0;
                dlg.ShowDialog(this);
            }
            if (chosen == null) return;
            BackupPoint selected = chosen;
            bool selectedApp = restoreApp, selectedData = restoreData;
            RunOperation("restore", delegate { engine.RestoreBackup(selected.Stamp, selectedApp, selectedData, false); });
        }

        private void OnShortcut()
        {
            try
            {
                System.Collections.Generic.List<string> created = engine.CreateShortcuts("all");
                MessageBox.Show(this, Loc.F("Kısayol oluşturuldu:\r\n\r\n{0}", string.Join("\r\n", created.ToArray())), "DeepSeek Harness", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                string message = Loc.SystemMessage(ex);
                AppendLog(Loc.F("HATA: {0}", message));
                MessageBox.Show(this, message, "DeepSeek Harness", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    // -------------------------------------------------------------------- entry point

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768;
            }
            catch { }
            Loc.Initialize(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Tools", "portable-settings.ini"));

            string mode = null;
            string installFile = null;
            bool missingValue = false;
            string shortcutTarget = null;
            bool autoYes = false, checkOnly = false, restoreData = false, noData = false;
            List<string> extra = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                string low = arg.ToLowerInvariant();
                if (low.StartsWith("dsh:")) { extra.Add(arg); if (mode == null) mode = "launch"; continue; }
                switch (low)
                {
                    case "--install":
                    case "--update": if (mode == null) mode = "update"; break;
                    case "--install-file":
                        if (mode == null) mode = "update";
                        if (i + 1 < args.Length) installFile = args[++i];
                        else missingValue = true;
                        break;
                    case "--check": if (mode == null) mode = "update"; checkOnly = true; break;
                    case "--rollback": if (mode == null) mode = "rollback"; break;
                    case "--diagnose": if (mode == null) mode = "diagnose"; break;
                    case "--restore-data": restoreData = true; break;
                    case "--no-data": noData = true; break;
                    case "--lang":
                        if (i + 1 < args.Length) Loc.SetLanguage(args[++i], false);
                        break;
                    case "--launch": if (mode == null) mode = "launch"; break;
                    case "--shortcut":
                        if (mode == null) mode = "shortcut";
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("-")) shortcutTarget = args[++i];
                        break;
                    case "-y":
                    case "--yes": autoYes = true; break;
                    default: break;
                }
            }

            Engine engine = new Engine();
            if (missingValue)
            {
                engine.CliMode = true;
                engine.AttachConsole();
                engine.Say("HATA: --install-file seçeneği için kurulum dosyasının yolu gerekli.");
                return 2;
            }
            if (mode != null)
            {
                engine.CliMode = true;
                engine.AttachConsole();
                try
                {
                    if (mode == "update") engine.Update(installFile, checkOnly, autoYes);
                    else if (mode == "rollback") engine.Rollback(restoreData, autoYes, noData);
                    else if (mode == "diagnose") { Console.Write(engine.BuildHealthReport()); return 0; }
                    else if (mode == "launch") engine.Launch(extra.ToArray());
                    else if (mode == "shortcut") engine.CreateShortcuts(shortcutTarget);
                    return 0;
                }
                catch (Exception ex)
                {
                    engine.Say("HATA: " + Loc.SystemMessage(ex));
                    return 1;
                }
            }

            // One manager window per folder; the window itself never changes files while idle.
            Mutex guiLock = null;
            bool createdNew = true;
            try { guiLock = new Mutex(true, "Local\\DSHPortableGui_" + Engine.RootKey(engine.Root), out createdNew); }
            catch { guiLock = null; createdNew = true; }
            if (!createdNew)
            {
                try { MessageBox.Show(Loc.T("DeepSeek Harness Yöneticisi bu klasör için zaten açık. Açık olan pencereyi kullanın."), "DeepSeek Harness", MessageBoxButtons.OK, MessageBoxIcon.Information); } catch { }
                return 0;
            }
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm(engine));
            }
            finally
            {
                if (guiLock != null) { try { guiLock.ReleaseMutex(); } catch { } try { guiLock.Dispose(); } catch { } }
            }
            return 0;
        }
    }
}
