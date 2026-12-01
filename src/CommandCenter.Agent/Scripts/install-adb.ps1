<#
.SYNOPSIS
  Android SDK Platform-Tools (adb) yoksa Google'ın resmi deposundan indirir, doğrular, kurar ve PATH'e ekler.

.DESCRIPTION
  1. Sistemde zaten çalışan bir adb varsa hiçbir şey yapmaz (-Force ile yeniden kurar).
  2. https://dl.google.com/android/repository/repository2-3.xml dosyasından en son
     platform-tools Windows paketinin adını ve SHA-1 özetini okur.
  3. Paketi indirir, SHA-1'i doğrular (uyuşmazsa durur), adb.exe'nin Authenticode imzasını
     (Google LLC) denetler.
  4. <InstallDir> klasörüne açar (varsayılan: bu betiğin yanındaki ..\platform-tools,
     yani C:\Program Files\CommandCenter\platform-tools).
  5. Klasörü PATH'e ekler: yönetici olarak çalışıyorsa Sistem PATH'i, değilse Kullanıcı PATH'i.

  İndirme, Android SDK lisans koşullarına tabidir: https://developer.android.com/studio/terms
  Program Files'a kurmak için yönetici yetkisi gerekir (CommandCenter bu betiği UAC onayıyla çalıştırır).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File install-adb.ps1
  powershell -ExecutionPolicy Bypass -File install-adb.ps1 -InstallDir "$env:LOCALAPPDATA\CommandCenter\platform-tools" -Scope User
#>
param(
    [string]$InstallDir = "",
    [ValidateSet("Auto", "Machine", "User", "None")]
    [string]$Scope = "Auto",
    [switch]$Force,
    [switch]$NoPause
)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 -bor [Net.SecurityProtocolType]::Tls13

function Say($t, $c = "Gray") { Write-Host $t -ForegroundColor $c }
function Finish($code) { if (-not $NoPause) { Say ""; Say "Pencere 5 sn içinde kapanacak."; Start-Sleep 5 }; exit $code }

try {
    if (-not $InstallDir) { $InstallDir = Join-Path (Split-Path -Parent $PSScriptRoot) "platform-tools" }
    $InstallDir = [IO.Path]::GetFullPath($InstallDir)
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if ($Scope -eq "Auto") { $Scope = if ($isAdmin) { "Machine" } else { "User" } }

    Say "CommandCenter · Android Platform-Tools (adb) kurulumu" Cyan
    $existing = Get-Command adb.exe -ErrorAction SilentlyContinue
    if ($existing -and -not $Force) {
        Say "adb zaten mevcut: $($existing.Source) — kurulum gerekmiyor." Green
        Finish 0
    }

    # 1) En son sürümü ve özetini resmi depodan oku
    $repoBase = "https://dl.google.com/android/repository/"
    Say "Resmi depo okunuyor ($repoBase)…"
    [xml]$repo = (Invoke-WebRequest ($repoBase + "repository2-3.xml") -UseBasicParsing).Content
    $pkg = $repo.SelectNodes("//remotePackage") | Where-Object { $_.path -eq "platform-tools" } | Select-Object -First 1
    if (-not $pkg) { throw "Depoda platform-tools bulunamadı" }
    $rev = "{0}.{1}.{2}" -f $pkg.revision.major, $pkg.revision.minor, $pkg.revision.micro
    $archive = $pkg.archives.archive | Where-Object { $_.'host-os' -eq "windows" } | Select-Object -First 1
    $file = $archive.complete.url
    $sha1 = $archive.complete.checksum.'#text'
    if (-not $sha1) { $sha1 = $archive.complete.checksum }
    if ($file -notmatch '^platform-tools_r[\d.]+-win(dows)?\.zip$' -or $sha1 -notmatch '^[0-9a-f]{40}$') { throw "Depo kaydı beklenen biçimde değil ($file)" }
    Say "Sürüm $rev · $file"

    # 2) İndir ve özeti doğrula
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("cc-adb-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory $tmp | Out-Null
    $zip = Join-Path $tmp $file
    Say "İndiriliyor…"
    Invoke-WebRequest ($repoBase + $file) -OutFile $zip -UseBasicParsing
    $actual = (Get-FileHash $zip -Algorithm SHA1).Hash.ToLowerInvariant()
    if ($actual -ne $sha1) { throw "SHA-1 doğrulanamadı (beklenen $sha1, gelen $actual) — dosya kurulmadı" }
    Say "SHA-1 doğrulandı." Green

    # 3) Aç ve imzayı denetle
    Expand-Archive $zip -DestinationPath $tmp -Force
    $src = Join-Path $tmp "platform-tools"
    $sig = Get-AuthenticodeSignature (Join-Path $src "adb.exe")
    if ($sig.Status -ne "Valid" -or $sig.SignerCertificate.Subject -notmatch "O=Google LLC") { throw "adb.exe imzası geçersiz ($($sig.Status))" }
    Say "İmza doğrulandı: Google LLC" Green

    # 4) Kur (çalışan adb sunucusu dosyaları kilitleyebilir)
    Get-Process adb -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$InstallDir*" } | Stop-Process -Force -ErrorAction SilentlyContinue
    if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force }
    New-Item -ItemType Directory -Force (Split-Path -Parent $InstallDir) | Out-Null
    Move-Item $src $InstallDir
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    Say "Kuruldu: $InstallDir" Green

    # 5) PATH
    if ($Scope -ne "None") {
        $target = [EnvironmentVariableTarget]::$Scope
        $current = [Environment]::GetEnvironmentVariable("Path", $target)
        $parts = @($current -split ';' | Where-Object { $_ })
        if ($parts | Where-Object { $_.TrimEnd('\') -ieq $InstallDir.TrimEnd('\') }) {
            Say "PATH zaten içeriyor ($Scope)."
        } else {
            [Environment]::SetEnvironmentVariable("Path", (($parts + $InstallDir) -join ';'), $target)
            Say "PATH'e eklendi ($Scope). Yeni açılan terminallerde 'adb' komutu kullanılabilir." Green
        }
    }

    & (Join-Path $InstallDir "adb.exe") version | Select-Object -First 1 | ForEach-Object { Say $_ }
    Finish 0
}
catch {
    Say "HATA: $($_.Exception.Message)" Red
    Finish 1
}
