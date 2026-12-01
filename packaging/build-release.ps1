<#
.SYNOPSIS
  CommandCenter sürüm paketlerini üretir: Windows MSI + Android APK + SHA-256 özetleri.

.DESCRIPTION
  1. .NET testleri
  2. WinUI uygulaması + SensorHost yayımlama (self-contained, win-x64, tek klasör)
  3. WiX ile MSI (installer/)
  4. Android release APK (R8). android/keystore.properties yoksa debug anahtarıyla imzalanır (yalnızca deneme).
  5. artifacts/release/ altına kopyalar ve SHA256SUMS.txt yazar.

.EXAMPLE
  ./packaging/build-release.ps1
  ./packaging/build-release.ps1 -Version 0.4.1 -SkipTests
#>
param(
    [string]$Version = "0.4.0",
    [switch]$SkipTests,
    [switch]$SkipAndroid
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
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
Get-ChildItem $publish -Filter *.pdb | Remove-Item

Step "MSI oluşturuluyor"
dotnet build installer/CommandCenter.Installer.wixproj -c Release -p:ProductVersion=$Version --nologo -v q; Check $LASTEXITCODE "MSI"
$msi = Get-ChildItem (Join-Path $root "artifacts\installer") -Recurse -Filter "CommandCenter-$Version-x64.msi" | Select-Object -First 1

if (-not $SkipAndroid) {
    Step "Android release APK"
    if (-not $env:JAVA_HOME) { $env:JAVA_HOME = "C:\Program Files\Android\Android Studio\jbr" }
    Push-Location android
    try {
        if (-not (Test-Path keystore.properties)) { Write-Warning "android/keystore.properties yok: APK debug anahtarıyla imzalanacak (yalnızca deneme için)." }
        .\gradlew.bat :app:assembleRelease --console=plain -q; Check $LASTEXITCODE "Gradle"
    } finally { Pop-Location }
    $apk = Get-Item "android\app\build\outputs\apk\release\app-release.apk"
}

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
