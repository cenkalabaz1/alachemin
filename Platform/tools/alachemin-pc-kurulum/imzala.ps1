# İndirilen ya da üretilen program setup'ını bu bilgisayarda imzalar. Özel anahtar buradan çıkmaz.
#   powershell -ExecutionPolicy Bypass -File tools\alachemin-pc-kurulum\imzala.ps1 -Klasor <paketlerin klasörü> -Surum 1.0.1 -Notlar <surum-notlari\1.0.1.md>
# Klasörde Alachemin-Kur-<sürüm>.exe bulunur; GitHub'ın SHA256SUMS.txt'i varsa önce o denetlenir.
# Çıkan: Alachemin-PC-<sürüm>.tar (hesap sunucusuna yüklenen imzalı paket) ve yenilenmiş SHA256SUMS.txt
param([Parameter(Mandatory)][string]$Klasor, [Parameter(Mandatory)][string]$Surum, [Parameter(Mandatory)][string]$Notlar, [string]$OzelAnahtar = (Join-Path $env:APPDATA 'ALACHEM\Alachemin-Imza\pc-ozel.dpapi'), [string]$AcikAnahtar = '', [string]$Tarih = (Get-Date -Format 'yyyy-MM-dd'))
if (-not $AcikAnahtar) { $AcikAnahtar = Join-Path $PSScriptRoot 'pc-acik.pem' }  # param içinde $PSScriptRoot boş kalabilir
$ErrorActionPreference = 'Stop'
$Klasor = (Resolve-Path -LiteralPath $Klasor).ProviderPath; $toplam = Join-Path $Klasor 'SHA256SUMS.txt'
$pc = "Alachemin-Kur-$Surum.exe"; $tar = "Alachemin-PC-$Surum.tar"
if (-not (Test-Path -LiteralPath (Join-Path $Klasor $pc))) { throw "Eksik: $pc" }
foreach ($y in $OzelAnahtar, $AcikAnahtar, $Notlar) { if (-not (Test-Path -LiteralPath $y)) { throw "Bulunamadı: $y" } }
function Ozet([string]$ad) { (Get-FileHash -LiteralPath (Join-Path $Klasor $ad) -Algorithm SHA256).Hash.ToLowerInvariant() }
if (Test-Path -LiteralPath $toplam) {
  foreach ($s in Get-Content -LiteralPath $toplam) { if ($s -match '^([0-9a-f]{64})  (\S+)$') { $o, $ad = $Matches[1], $Matches[2]; if ((Ozet $ad) -ne $o) { throw "Özet tutmuyor, imzalanmadı: $ad" } } }
}
$arac = Join-Path $PSScriptRoot 'imzala'
dotnet run --project $arac -c Release -v q -- pc (Join-Path $Klasor $pc) $Surum $Tarih $Notlar $OzelAnahtar $AcikAnahtar (Join-Path $Klasor $tar); if ($LASTEXITCODE -ne 0) { throw 'PC paketi imzalanmadı.' }
& $env:SystemRoot\System32\tar.exe -xf (Join-Path $Klasor $tar) -C $Klasor pc.json; if ($LASTEXITCODE -ne 0) { throw 'pc.json çıkarılamadı.' }  # programlar yeni sürümü yayındaki bu dosyadan öğrenir
[IO.File]::WriteAllText($toplam, (($pc, $tar, 'pc.json' | ForEach-Object { "$(Ozet $_)  $_`n" }) -join ''))
Write-Host "İmzalandı: $tar`n$([IO.File]::ReadAllText($toplam))"
