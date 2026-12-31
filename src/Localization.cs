using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DshPortable
{
    // Turkish is the source language of the manager. English is applied at the output boundary so every
    // status line, warning and dialog follows the selected language, including messages from older call sites.
    internal static class Loc
    {
        private static string language = DefaultLanguage();
        private static string settingsFile;
        private static readonly Dictionary<string, string> Texts = BuildTexts();
        private static readonly List<KeyValuePair<string, string>> EngineRules = BuildEngineRules();

        public static string Language { get { return language; } }
        public static bool IsEnglish { get { return language == "en"; } }

        private static string DefaultLanguage()
        {
            try
            {
                return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
            }
            catch { return "en"; }
        }

        public static void Initialize(string file)
        {
            settingsFile = file;
            try
            {
                if (!File.Exists(file)) return;
                foreach (string raw in File.ReadAllLines(file, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("language=", StringComparison.OrdinalIgnoreCase))
                    {
                        string saved = line.Substring(9).Trim().ToLowerInvariant();
                        if (saved == "en" || saved == "tr") language = saved;
                    }
                }
            }
            catch { }
        }

        public static void SetLanguage(string code, bool save)
        {
            if (string.IsNullOrEmpty(code)) return;
            string normalized = code.Trim().ToLowerInvariant();
            if (normalized != "en" && normalized != "tr") return;
            language = normalized;
            if (!save || string.IsNullOrEmpty(settingsFile)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsFile));
                File.WriteAllText(settingsFile, "language=" + language + "\r\n", new UTF8Encoding(false));
            }
            catch { }
        }

        public static string T(string turkish)
        {
            if (!IsEnglish || turkish == null) return turkish;
            string english;
            return Texts.TryGetValue(turkish, out english) ? english : turkish;
        }

        public static string F(string turkishFormat, params object[] args)
        {
            return string.Format(CultureInfo.InvariantCulture, T(turkishFormat), args);
        }

        public static string Engine(string turkish)
        {
            if (!IsEnglish || string.IsNullOrEmpty(turkish)) return turkish;
            string english;
            if (Texts.TryGetValue(turkish, out english)) return english;
            if (turkish.StartsWith("HATA: ", StringComparison.Ordinal))
                return "ERROR: " + Engine(turkish.Substring(6));
            string result = turkish;
            foreach (KeyValuePair<string, string> rule in EngineRules)
            {
                result = Regex.Replace(result, rule.Key, rule.Value, RegexOptions.Singleline | RegexOptions.CultureInvariant);
            }
            return result;
        }

        public static string SystemMessage(Exception ex)
        {
            if (ex == null) return "";
            if (!IsEnglish) return ex.Message;
            WebException web = ex as WebException;
            if (web != null)
            {
                if (web.Status == WebExceptionStatus.Timeout) return "The operation has timed out";
                if (web.Status == WebExceptionStatus.NameResolutionFailure) return "The remote name could not be resolved";
                if (web.Status == WebExceptionStatus.ConnectFailure) return "Unable to connect to the remote server";
                if (web.Status == WebExceptionStatus.TrustFailure) return "The server certificate could not be validated";
            }
            return ex.Message;
        }

        private static Dictionary<string, string> BuildTexts()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal);
            d["DeepSeek Harness — Taşınabilir Yönetici"] = "DeepSeek Harness — Portable Manager";
            d["Taşınabilir Yönetici"] = "Portable Manager";
            d["Sürüm kontrol ediliyor…"] = "Checking for updates…";
            d["Başlat"] = "Launch";
            d["Geri Al"] = "Rollback";
            d["Kısayol"] = "Shortcut";
            d["Kur"] = "Install";
            d["Kur ({0})"] = "Install ({0})";
            d["Güncelle"] = "Update";
            d["Güncelle ({0})"] = "Update ({0})";
            d["Kuruluyor…"] = "Installing…";
            d["Güncelleniyor…"] = "Updating…";
            d["Geri alınıyor…"] = "Rolling back…";
            d["Kurulum dosyası yalnızca resmî kaynaktan gelir; imza her zaman, SHA-512 özeti kaynak erişilebilirse doğrulanır."] =
                "Installers come only from the official source; the signature is always verified, and SHA-512 is checked when the source is reachable.";
            d["İşlem sürüyor — bitmesini bekleyin."] = "An operation is in progress — please wait.";
            d["DeepSeek Harness kurulu değil"] = "DeepSeek Harness is not installed";
            d["Kurulu sürüm: {0} · Güncelleme kontrol ediliyor…"] = "Installed version: {0} · Checking for updates…";
            d["Bağlantı kuruluyor…"] = "Connecting…";
            d["Çevrimdışı doğrulanmış sürüm: {0} · Resmî güncelleme kaynağı şu an yanıt vermiyor"] = "Offline verified version: {0} · Official update source is not responding";
            d["Resmî kaynaktaki sürüm: {0}"] = "Version on the official source: {0}";
            d["Resmî kaynaktaki sürüm: {0} · Çevrimdışı doğrulanmış paket kullanılacak"] = "Official source version: {0} · Offline verified package will be used";
            d["Sürüm kontrolü yapılamadı — resmî güncelleme sunucusuna ulaşılamıyor"] = "Could not check for updates — the official update server is unreachable";
            d[" · Kurmak için \"Kur\" düğmesine basın"] = " · Press \"Install\" to install";
            d["Yeni sürüm hazır: {0}"] = "New version ready: {0}";
            d["Kurulu sürüm: {0} · Güncellemek için \"Güncelle\" düğmesine basın"] = "Installed version: {0} · Press \"Update\" to upgrade";
            d["Kurulu sürüm: {0} · Güncellemek için \"Güncelle\" düğmesine basın · Çevrimdışı doğrulanmış paket kullanılacak"] = "Installed version: {0} · Press \"Update\" to upgrade · Offline verified package will be used";
            d["Kurulu sürüm: {0} · Güncel"] = "Installed version: {0} · Up to date";
            d["Kurulu sürüm: {0} · Kurulum: {1}"] = "Installed version: {0} · Installed: {1}";
            d[" · Kurulum: "] = " · Installed: ";
            d["Kurulu sürüm: {0}"] = "Installed version: {0}";
            d["Uygulama başlatıldı."] = "Application started.";
            d["DeepSeek Harness {0} hazır.\r\n\r\nŞimdi açılsın mı?"] = "DeepSeek Harness {0} is ready.\r\n\r\nLaunch it now?";
            d["Kaynak kontrol edilsin ve yeni sürüm varsa güncellensin mi? (Verileriniz korunur)"] = "Check the official source and install a newer version if available? (Your data is preserved)";
            d["Kısayol oluşturuldu:\r\n\r\n{0}"] = "Shortcuts created:\r\n\r\n{0}";
            d["HATA: {0}"] = "ERROR: {0}";
            d["Devam edilsin mi?"] = "Continue?";
            d["HATA: --install-file seçeneği için kurulum dosyasının yolu gerekli."] = "ERROR: --install-file requires the path to an installer.";
            d["DeepSeek Harness Yöneticisi bu klasör için zaten açık. Açık olan pencereyi kullanın."] = "The DeepSeek Harness Manager is already open for this folder. Use the existing window.";

            // Engine status lines with no dynamic values.
            d["Başka bir kurulum, güncelleme ya da geri alma işlemi sürüyor. Bitmesini bekleyip yeniden deneyin."] = "Another install, update or rollback is in progress. Wait for it to finish and try again.";
            d["Güncelleme kaynağı beklenmeyen bir yanıt verdi."] = "The update source returned an unexpected response.";
            d["Resmî güncelleme kaynağı kontrol ediliyor..."] = "Checking the official update source...";
            d["Kullandığınız sürüm güncel."] = "Your version is up to date.";
            d["Kullandığınız sürüm güncel. Yeni bir sürüm indirilmedi."] = "Your version is up to date. No new version was downloaded.";
            d["İmza kontrol ediliyor..."] = "Verifying signature...";
            d["Dosyanın imzası geçerli değil ya da DeepSeek tarafından verilmemiş."] = "The file signature is invalid or not issued by DeepSeek.";
            d["Boyut ve SHA-512 özeti kontrol ediliyor..."] = "Verifying size and SHA-512 digest...";
            d["SHA-512 özeti resmî kaynakla uyuşmuyor. Dosya bozuk ya da değiştirilmiş."] = "The SHA-512 digest does not match the official source. The file is corrupt or modified.";
            d["UYARI: Bu dosya resmî güncelleme kaynağında listelenmiyor; yalnızca imza kontrolü yapıldı."] = "WARNING: This file is not listed in the official update source; only the signature was verified.";
            d["Uygulama dosyaları çıkarılıyor..."] = "Extracting application files...";
            d["DeepSeek Harness şu anda çalışıyor. Önce uygulamayı sistem tepsisinden kapatın."] = "DeepSeek Harness is running. Close it from the system tray first.";
            d["DeepSeek Harness çalışıyor. Lütfen sistem tepsisindeki simgeden \"Quit DeepSeek Harness\" ile kapatın."] = "DeepSeek Harness is running. Please close it from the system tray using \"Quit DeepSeek Harness\".";
            d["Kapatılınca işlem devam eder."] = "The operation will continue once it is closed.";
            d["(uygulama dosyaları eksik)"] = "(application files missing)";
            d["bilinmeyen hata"] = "unknown error";
            d["Bu dosya DeepSeek Harness kurulum paketi gibi görünmüyor."] = "This file does not look like a DeepSeek Harness installer.";
            d["UYARI: Resmî güncelleme kaynağına ulaşılamadı; yalnızca imza kontrolü yapılacak."] = "WARNING: The official update source could not be reached; only the signature will be verified.";
            d["İptal edildi."] = "Cancelled.";
            d["(kurulu değil)"] = "(not installed)";
            d["Tools\\dsh-7za.exe bulunamadı."] = "Tools\\dsh-7za.exe was not found.";
            d["Verileriniz yedekleniyor..."] = "Backing up your data...";
            d["Uygulama dosyaları değiştiriliyor..."] = "Replacing application files...";
            d["Geri alınacak önceki sürüm yok (Backup klasöründe uygulama yedeği bulunamadı)."] = "No previous version to roll back to (no application backup was found in the Backup folder).";
            d["Bu sürüme geçerken alınan veri yedeği de geri yüklensin mi? Evet derseniz o günden sonra yapılanlar yedeklenip kenara alınır."] = "Should the data backup taken when switching to this version also be restored? If yes, changes made since then are backed up and set aside.";
            d["Uygulama dosyaları geri alınıyor..."] = "Restoring application files...";
            d["Veri yedeği geri yükleniyor..."] = "Restoring data backup...";
            d["Veriler güncelleme öncesi yedekten geri yüklendi."] = "Your data was restored from the pre-update backup.";
            d["Uygulama henüz kurulu değil. Önce kurun (Kur düğmesi ya da --install)."] = "The application is not installed yet. Install it first (Install button or --install).";
            d["Uygulama dosyaları eksik ya da bozuk. Kur (ya da Güncelle) ile yeniden kurun."] = "Application files are missing or damaged. Reinstall using Install (or Update).";
            d["Windows komut kabuğu (WScript.Shell) bulunamadı."] = "Windows scripting host (WScript.Shell) was not found.";
            d["DeepSeek Harness (Taşınabilir)"] = "DeepSeek Harness (Portable)";
            d["Uygulama henüz kurulu değil. Kısayol yalnızca kurulumdan sonra oluşturulabilir; önce kurun."] = "The application is not installed yet. Shortcuts can only be created after installation; install it first.";
            return d;
        }

        private static List<KeyValuePair<string, string>> BuildEngineRules()
        {
            List<KeyValuePair<string, string>> r = new List<KeyValuePair<string, string>>();
            Add(r, @"\AGüncelleme kaynağı okunamadı \(internet bağlantısı yok ya da sunucuya ulaşılamıyor\)\. İnternet bağlantınızı kontrol edip yeniden deneyin\. \((.*)\)\z",
                "Could not read the update source (no internet connection or the server is unreachable). Check your connection and try again. ($1)");
            Add(r, @"\AResmî kaynaktaki son sürüm: (.*)\z", "Latest version on the official source: $1");
            Add(r, @"\AYeni sürüm var: (.*)\z", "New version available: $1");
            Add(r, @"\AUYARI: Resmî güncelleme kaynağına şu an ulaşılamıyor: (.*)\z", "WARNING: Official update source is currently unreachable: $1");
            Add(r, @"\AResmî güncelleme kaynağına şu an ulaşılamıyor: (.*)\z", "Official update source is currently unreachable: $1");
            Add(r, @"\ADaha önce indirilmiş doğrulanmış paket bulundu: (.*)\z", "Found a previously downloaded verified package: $1");
            Add(r, @"\ADaha önce indirilmiş doğrulanmış paket kullanılacak: (.*)\z", "Using the previously downloaded verified package: $1");
            Add(r, @"\AÖnbellekteki son resmî sürüm bilgisi kullanılacak: (.*)\z", "Using the last official version information from cache: $1");
            Add(r, @"\ASürüm kontrolü yapılamadı: (.*)\z", "Could not check for updates: $1");
            Add(r, @"\AGömülü kaynak bulunamadı: (.*)\z", "Embedded resource not found: $1");
            Add(r, @"\AKlasör silinemedi: (.*)\z", "Could not remove folder: $1");
            Add(r, @"\AHedef zaten var: (.*)\z", "Destination already exists: $1");
            Add(r, @"\AKaynak klasör bulunamadı: (.*)\z", "Source folder not found: $1");
            Add(r, @"\AKlasör kopyalanamadı \(robocopy çıkış kodu (\d+)\): (.*)\z", "Could not copy folder (robocopy exit code $1): $2");
            Add(r, @"\ADosya bulunamadı: (.*)\z", "File not found: $1");
            Add(r, @"\ADosya boyutu resmî kaynakla uyuşmuyor\. (.*)\z", "File size does not match the official source. $1");
            Add(r, @"\ADosyanın sürümü \((.*)\) resmî kaynaktaki sürümle \((.*)\) uyuşmuyor\.\z", "File version ($1) does not match the official source version ($2).");
            Add(r, @"\AKurulum paketi açılamadı\. Ayrıntı: (.*)\z", "Could not extract the installer. Details: $1");
            Add(r, @"\AUygulama dosyaları eksik: (.*)\z", "Application files are missing: $1");
            Add(r, @"\ADosyaların sürümü \((.*)\) beklenen sürümle \((.*)\) uyuşmuyor\.\z", "File version ($1) does not match the expected version ($2).");
            Add(r, @"\AEski yedek siliniyor: (.*)\z", "Removing old backup: $1");
            Add(r, @"\Aİndirme başarısız: (.*)\z", "Download failed: $1");
            Add(r, @"\AKurulu sürüm: \(uygulama dosyaları eksik\)\z", "Installed version: (application files missing)");
            Add(r, @"\AKurulu sürüm: (.*)\z", "Installed version: $1");
            Add(r, @"\AKurulum tarihi: (.*)\z", "Installation date: $1");
            Add(r, @"\AVerilen kurulum paketi: (.*)\z", "Provided installer: $1");
            Add(r, @"\A(.*) sürümünden (.*) sürümüne güncellensin mi\?\z", "Update from version $1 to $2?");
            Add(r, @"\A(.*) sürümü (.*) sürümüyle değiştirilsin mi\? \(Verileriniz korunur\)\z", "Replace version $1 with version $2? (Your data is preserved)");
            Add(r, @"\Aİndiriliyor: (.*)\z", "Downloading: $1");
            Add(r, @"\ADeğişim sırasında hata; önceki sürüm yeniden yerine kondu, verileriniz değişmedi\. (.*)\z", "Error during the swap; the previous version was restored and your data was not changed. $1");
            Add(r, @"\ATamam\. DeepSeek Harness (.*) sürümü kuruldu\.\z", "Done. DeepSeek Harness $1 installed.");
            Add(r, @"\ATamam\. DeepSeek Harness (.*) sürümüne güncellendi; verileriniz yerinde\.\z", "Done. DeepSeek Harness updated to $1; your data is intact.");
            Add(r, @"\AÖnceki sürüm ve güncelleme öncesi veri yedeği: Backup\\(.*) ve Backup\\(.*)\z", "Previous version and pre-update data backup: Backup\\$1 and Backup\\$2");
            Add(r, @"\AYedek bozuk ya da eksik: (.*)\z", "Backup is damaged or incomplete: $1");
            Add(r, @"\AÖnceki sürüm: (.*)\z", "Previous version: $1");
            Add(r, @"\AUygulama (.*) sürümüne geri alınsın mı\?\z", "Roll back the application to version $1?");
            Add(r, @"\AGeri yükleme başarısız; uygulama dosyaları bulunamadı\. (.*)\z", "Restore failed; application files were not found. $1");
            Add(r, @"\AGeri yükleme başarısız; mevcut sürüm yeniden yerine kondu\. (.*)\z", "Restore failed; the current version was put back in place. $1");
            Add(r, @"\ATamam\. Şimdi (.*) sürümü kurulu\.\z", "Done. Version $1 is now installed.");
            Add(r, @"\ADeğiştirdiğiniz sürüm yedek olarak duruyor: Backup\\(.*)\z", "The version you switched from is kept as a backup: Backup\\$1");
            Add(r, @"\AKısayol hedefi anlaşılmadı: (.*) \(desktop ya da startmenu olmalı\)\.\z", "Unknown shortcut target: $1 (must be desktop or startmenu).");
            Add(r, @"\AKısayol oluşturuldu: (.*)\z", "Shortcut created: $1");
            Add(r, @"\AKısayol güncellendi: (.*)\z", "Shortcut updated: $1");
            Add(r, @"\AHATA: (.*)\z", "ERROR: $1");
            return r;
        }

        private static void Add(List<KeyValuePair<string, string>> rules, string pattern, string replacement)
        {
            rules.Add(new KeyValuePair<string, string>(pattern, replacement));
        }
    }
}
