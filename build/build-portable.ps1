# Builds DSH-Portable.exe with the csc.exe that ships with Windows (.NET Framework 4.x).
# No other tooling is needed: the embedded resources are gzip-compressed here, then linked into the exe.
#   powershell -NoProfile -ExecutionPolicy Bypass -File build\build-portable.ps1
# Output: dist\DSH-Portable.exe
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root 'src'
$res = Join-Path $src 'res'
$out = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $out -Force | Out-Null

function Compress-File([string]$From, [string]$To) {
    $in = [IO.File]::OpenRead($From)
    $outStream = [IO.File]::Create($To)
    $gz = New-Object IO.Compression.GZipStream($outStream, [IO.Compression.CompressionLevel]::Optimal)
    try { $in.CopyTo($gz) } finally { $gz.Close(); $outStream.Close(); $in.Close() }
    '{0} -> {1} ({2:N0} bytes)' -f (Split-Path -Leaf $From), (Split-Path -Leaf $To), (Get-Item $To).Length
}
Compress-File (Join-Path $res 'dsh-7za.exe') (Join-Path $res '7za.gz')
Compress-File (Join-Path $res '7zip-installer-COPYING.txt') (Join-Path $res 'copying.gz')
Compress-File (Join-Path $res '7zip-installer-LICENSE.txt') (Join-Path $res 'license.gz')
Compress-File (Join-Path $src 'README.txt') (Join-Path $res 'readme.gz')

$csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw 'csc.exe (Windows .NET Framework 4) bulunamadi.' }
$exe = Join-Path $out 'DSH-Portable.exe'
$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/debug-',
    ('/win32icon:"' + (Join-Path $res 'tray.ico') + '"'),
    ('/win32manifest:"' + (Join-Path $src 'app.manifest') + '"'),
    ('/out:"' + $exe + '"'),
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
    '/r:System.Security.dll', '/r:Microsoft.CSharp.dll',
    ('/resource:"' + (Join-Path $res '7za.gz') + '",res.7za'),
    ('/resource:"' + (Join-Path $res 'copying.gz') + '",res.copying'),
    ('/resource:"' + (Join-Path $res 'license.gz') + '",res.license'),
    ('/resource:"' + (Join-Path $res 'readme.gz') + '",res.readme'),
    ('/resource:"' + (Join-Path $res 'tray.ico') + '",res.icon'),
    ('"' + (Join-Path $src 'Localization.cs') + '"'),
    ('"' + (Join-Path $src 'DshPortable.cs') + '"')
)
$p = Start-Process -FilePath $csc -ArgumentList $cscArgs -NoNewWindow -PassThru -Wait -RedirectStandardOutput (Join-Path $out 'csc.out') -RedirectStandardError (Join-Path $out 'csc.err')
Get-Content (Join-Path $out 'csc.out') -ErrorAction SilentlyContinue
Get-Content (Join-Path $out 'csc.err') -ErrorAction SilentlyContinue
if ($p.ExitCode -ne 0) { throw ('csc basarisiz: ' + $p.ExitCode) }
$info = Get-Item -LiteralPath $exe
'{0}  {1:N0} bytes' -f $info.FullName, $info.Length
(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash + '  ' + $exe
