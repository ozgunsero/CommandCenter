<#
.SYNOPSIS
  CommandCenter sürüm paketlerini üretir: Windows MSI + Android APK + SHA-256 özetleri.

.DESCRIPTION
  1. .NET testleri
  2. WinUI uygulaması + SensorHost + LogonService yayımlama (self-contained, win-x64, tek klasör) ve kilit ekranı bileşeni (C++)
  3. Android release APK (R8), android/keystore.properties'teki sürüm anahtarıyla imzalı. Anahtar yoksa ya da APK
     debug anahtarıyla imzalanmışsa betik durur (yalnızca deneme için -AllowDebugSigning).
     APK, "Uygulamayı telefona kur" QR'ı için publish klasörüne android/CommandCenter.apk olarak da kopyalanır.
  4. WiX ile MSI (installer/)
  5. artifacts/release/ altına kopyalar ve SHA256SUMS.txt yazar.

.EXAMPLE
  ./packaging/build-release.ps1
  ./packaging/build-release.ps1 -SkipTests   # sürüm VERSION dosyasından
#>
param(
    [string]$Version = "",
    [switch]$SkipTests,
    [switch]$SkipAndroid,
    # Yalnızca deneme: sürüm anahtarı olmadan debug imzalı APK üretmeye izin verir. Yayımlanacak paketlerde kullanmayın.
    [switch]$AllowDebugSigning
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (-not $Version) { $Version = (Get-Content (Join-Path $root "VERSION") -Raw).Trim() }
$publish = Join-Path $root "artifacts\publish\app"
$release = Join-Path $root "artifacts\release"

function Step($text) { Write-Host "`n==> $text" -ForegroundColor Cyan }
function Check($code, $what) { if ($code -ne 0) { throw "$what başarısız (çıkış $code)" } }

if (-not $SkipTests) {
    Step ".NET testleri"
    dotnet test tests/CommandCenter.Tests --nologo -v q; Check $LASTEXITCODE "dotnet test"
}

Step "Windows uygulaması yayımlanıyor"
Remove-Item $publish -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish src/CommandCenter.Agent -c Release -p:Platform=x64 -r win-x64 --self-contained -p:Version=$Version -o $publish --nologo -v q; Check $LASTEXITCODE "Agent publish"
dotnet publish src/CommandCenter.SensorHost -c Release -r win-x64 --self-contained -p:Version=$Version -o $publish --nologo -v q; Check $LASTEXITCODE "SensorHost publish"
dotnet publish src/CommandCenter.LogonService -c Release -r win-x64 --self-contained -p:Version=$Version -o $publish --nologo -v q; Check $LASTEXITCODE "LogonService publish"
Get-ChildItem $publish -Filter *.pdb | Remove-Item

Step "Ekran yansıtma: scrcpy sunucusu (SHA-256 doğrulaması)"
# Dosyayı PhoneMirror projesi resmî sürümden indirir ve doğrular; burada pakete giren kopya bir kez daha denetlenir.
$mirror = ([xml](Get-Content src/CommandCenter.PhoneMirror/CommandCenter.PhoneMirror.csproj -Raw)).SelectSingleNode("//ScrcpyServerSha256").InnerText
$server = Join-Path $publish "scrcpy\scrcpy-server"
if (-not (Test-Path $server) -or (Get-FileHash $server -Algorithm SHA256).Hash.ToLowerInvariant() -ne $mirror) { throw "scrcpy-server pakette yok ya da özeti beklenenle uyuşmuyor" }
if (-not (Test-Path (Join-Path $publish "scrcpy\LICENSE.txt"))) { throw "scrcpy lisans metni pakette yok" }

Step "Kilit ekranı bileşeni (C++ credential provider)"
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -find "MSBuild\**\Bin\amd64\MSBuild.exe" | Select-Object -First 1
if (-not $msbuild) { throw "C++ derleme araçları (MSVC) bulunamadı" }
& $msbuild src/CommandCenter.CredentialProvider/CommandCenter.CredentialProvider.vcxproj -p:Configuration=Release -p:Platform=x64 -nologo -v:m; Check $LASTEXITCODE "Credential provider"
Copy-Item "artifacts\credprov\Release\CommandCenter.CredentialProvider.dll" $publish

Step "PawnIO kurulum dosyası (resmi sürüm, SHA-256 ve imza doğrulamalı)"
$pawn = Join-Path $root "installer\thirdparty\PawnIO_setup.exe"
$pawnSha = "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032"
if (-not (Test-Path $pawn) -or (Get-FileHash $pawn -Algorithm SHA256).Hash.ToLowerInvariant() -ne $pawnSha) {
    Invoke-WebRequest "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe" -OutFile $pawn -UseBasicParsing
}
if ((Get-FileHash $pawn -Algorithm SHA256).Hash.ToLowerInvariant() -ne $pawnSha) { Remove-Item $pawn; throw "PawnIO_setup.exe özeti beklenenle uyuşmuyor" }
$sig = Get-AuthenticodeSignature $pawn
if ($sig.Status -ne "Valid" -or $sig.SignerCertificate.Subject -notmatch "CN=namazso\.eu") { throw "PawnIO_setup.exe imzası geçersiz" }

if (-not $SkipAndroid) {
    Step "Android release APK"
    if (-not $env:JAVA_HOME) { $env:JAVA_HOME = "C:\Program Files\Android\Android Studio\jbr" }
    Push-Location android
    try {
        if (-not (Test-Path keystore.properties) -and -not $env:CC_STORE_FILE) {
            if (-not $AllowDebugSigning) { throw "android/keystore.properties yok: sürüm anahtarı olmadan APK paketlenmez (deneme için -AllowDebugSigning)" }
            Write-Warning "android/keystore.properties yok: APK debug anahtarıyla imzalanacak (yalnızca deneme için)."
        }
        .\gradlew.bat :app:assembleRelease --console=plain -q; Check $LASTEXITCODE "Gradle"
    } finally { Pop-Location }
    $apk = Get-Item "android\app\build\outputs\apk\release\app-release.apk"

    # İmzayı doğrula: debug anahtarıyla imzalı bir APK yanlışlıkla yayımlanmasın.
    $sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { Join-Path $env:LOCALAPPDATA "Android\Sdk" }
    $apksigner = Get-ChildItem (Join-Path $sdk "build-tools") -Directory | Sort-Object { [version]($_.Name -replace '[^0-9.].*$', '') } | Select-Object -Last 1 |
        ForEach-Object { Join-Path $_.FullName "apksigner.bat" }
    # apksigner stderr'e Java uyarıları yazar; Windows PowerShell "Stop" altında bunu hata sayar, o yüzden geçici olarak Continue.
    $prevPref = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $certs = (& $apksigner verify --print-certs $apk.FullName 2>&1 | Where-Object { $_ -is [string] }) -join "`n"
        $signCode = $LASTEXITCODE
    } finally { $ErrorActionPreference = $prevPref }
    Check $signCode "APK imza doğrulaması"
    if (-not $certs) { throw "APK imzası okunamadı" }
    $signer = ($certs -split "`n" | Where-Object { $_ -match "certificate DN:" } | Select-Object -First 1) -replace '^.*DN:\s*', ''
    $digest = ($certs -split "`n" | Where-Object { $_ -match "certificate SHA-256 digest:" } | Select-Object -First 1) -replace '^.*digest:\s*', ''
    Write-Host "APK imzası: $signer (SHA-256 $digest)"
    if ($signer -match "CN=Android Debug" -and -not $AllowDebugSigning) { throw "APK debug anahtarıyla imzalanmış; yayımlanmaz" }
    # "Uygulamayı telefona kur" QR'ı için APK kurulumla birlikte gelir (PC bunu yerel ağdan sunar).
    $apkDir = Join-Path $publish "android"
    New-Item -ItemType Directory -Force $apkDir | Out-Null
    Copy-Item $apk.FullName (Join-Path $apkDir "CommandCenter.apk")
}

Step "MSI oluşturuluyor"
dotnet build installer/CommandCenter.Installer.wixproj -c Release -p:ProductVersion=$Version --nologo -v q; Check $LASTEXITCODE "MSI"
$msi = Get-ChildItem (Join-Path $root "artifacts\installer") -Recurse -Filter "CommandCenter-$Version-x64.msi" | Select-Object -First 1

Step "Paketler toplanıyor"
New-Item -ItemType Directory -Force $release | Out-Null
Get-ChildItem $release | Remove-Item -Force
Copy-Item $msi.FullName (Join-Path $release "CommandCenter-$Version-x64.msi")
if ($apk) { Copy-Item $apk.FullName (Join-Path $release "CommandCenter-$Version.apk") }
Get-ChildItem $release -File | Where-Object Name -ne "SHA256SUMS.txt" | ForEach-Object {
    "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
} | Set-Content (Join-Path $release "SHA256SUMS.txt") -Encoding ascii

Get-ChildItem $release | Format-Table Name, @{ n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) } } -AutoSize
Write-Host "Tamam: $release" -ForegroundColor Green
