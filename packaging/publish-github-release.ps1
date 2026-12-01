<#
.SYNOPSIS
  artifacts/release/ içindeki paketleri GitHub Releases'a yayımlar (PC ve telefon güncellemeleri buradan gelir).

.DESCRIPTION
  - Sürüm: depo kökündeki VERSION dosyası (etiket: v<sürüm>).
  - Yüklenenler: CommandCenter-<sürüm>-x64.msi, CommandCenter-<sürüm>.apk, SHA256SUMS.txt
    (PC uygulaması SHA256SUMS.txt olmadan güncelleme kurmaz).
  - Önce: ./packaging/build-release.ps1
  - Gerekli: GitHub CLI (gh auth login) ve depoya yazma izni.

.EXAMPLE
  ./packaging/publish-github-release.ps1 -Notes "QR tarayıcı düzeltmesi, GitHub güncelleme desteği"
#>
param(
    [string]$Repo = "ozgunsero/CommandCenter",
    [string]$Notes = "",
    [switch]$Draft
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$version = (Get-Content (Join-Path $root "VERSION") -Raw).Trim()
$tag = "v$version"
$release = Join-Path $root "artifacts\release"
$files = @("CommandCenter-$version-x64.msi", "CommandCenter-$version.apk") | ForEach-Object { Join-Path $release $_ }

foreach ($f in $files) { if (-not (Test-Path $f)) { throw "Eksik: $f — önce packaging/build-release.ps1 çalıştırın." } }

# Yalnızca bu sürümün dosyalarını içeren SHA256SUMS.txt
$sums = Join-Path $release "SHA256SUMS.txt"
$files | ForEach-Object { "{0}  {1}" -f (Get-FileHash $_ -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $_ -Leaf) } |
    Set-Content $sums -Encoding ascii

if (git -C $root status --porcelain) { Write-Warning "Çalışma ağacında commit edilmemiş değişiklikler var; sürüm etiketi son commit'e konacak." }
$commit = git -C $root rev-parse HEAD

$ghArgs = @("release", "create", $tag, "--repo", $Repo, "--target", $commit, "--title", "CommandCenter $version",
          "--notes", ($(if ($Notes) { $Notes } else { "CommandCenter $version" })))
if ($Draft) { $ghArgs += "--draft" }
$ghArgs += $files + $sums
gh @ghArgs
if ($LASTEXITCODE -ne 0) { throw "gh release create başarısız" }
Write-Host "Yayımlandı: https://github.com/$Repo/releases/tag/$tag" -ForegroundColor Green
