# Alachemin masaüstü setup'ı: yayin\Alachemin-Kur-<sürüm>.exe. Tek dosya; .NET içindedir. Sunucu, SQL ve Npgsql içermez. Hiçbir şey yayımlamaz, imzalamaz.
#   powershell -ExecutionPolicy Bypass -File tools\alachemin-pc-kurulum\paket.ps1 [-Surum 1.0.2] [-Cikti <klasör>] [-AcikAnahtar <pc-acik.pem>] [-SkipTests]
# -AcikAnahtar programa gömülür; verilmezse yanımızdaki pc-acik.pem. O da yoksa betik durur.
# -Surum       deneme sürümü; verilmezse src\Alachemin\Directory.Build.props'taki.
# -Yayin       hazır program klasörü (yeniden derlenmez; yalnız deneme)
# Sonraki adım: imzala.ps1
# Hesap sunucusu ayrı depodadır (alachemin-sunucu).
param([string]$Surum = '', [string]$Cikti = '', [string]$AcikAnahtar = '', [string]$Yayin = '', [switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot); $kaynak = Join-Path $root 'src\Alachemin'
if (-not $Surum) { $Surum = ([xml](Get-Content -Raw (Join-Path $kaynak 'Directory.Build.props'))).SelectSingleNode('//Version').InnerText }
if ($Surum -cnotmatch '^\d{1,6}\.\d{1,6}\.\d{1,6}$') { throw 'Sürüm 1.0.1 biçiminde olmalı.' }
if (-not $AcikAnahtar) { $AcikAnahtar = Join-Path $PSScriptRoot 'pc-acik.pem' }
if (-not (Test-Path -LiteralPath $AcikAnahtar)) { throw "Açık anahtar yok: $AcikAnahtar" }
if (-not $Cikti) { $Cikti = Join-Path $root 'yayin' }
New-Item -ItemType Directory -Force $Cikti | Out-Null; $Cikti = (Resolve-Path -LiteralPath $Cikti).ProviderPath
if (-not $SkipTests) { dotnet test (Join-Path $kaynak 'Alachemin.slnx') -c Release --nologo -v q; if ($LASTEXITCODE -ne 0) { throw 'Testler geçmedi; setup üretilmedi.' } }
$acik = [string](dotnet run --project (Join-Path $PSScriptRoot 'imzala') -c Release -v q -- acik $AcikAnahtar | Select-Object -Last 1); if ($LASTEXITCODE -ne 0 -or -not $acik) { throw 'Açık anahtar okunamadı.' }
$gecici = Join-Path $Cikti ('gecici-' + [guid]::NewGuid().ToString('N')); $program = Join-Path $gecici 'program'
function Yayinla([string]$proje, [string]$hedef, [string[]]$ek) {
  dotnet publish (Join-Path $kaynak "src\$proje") -c Release -r win-x64 --self-contained true "-p:Version=$Surum" -p:DebugType=none -o $hedef --nologo -v q @ek
  if ($LASTEXITCODE -ne 0) { throw "Yayın derlemesi başarısız: $proje" }
}
function Kurucu([string]$hedef, [string[]]$ek) {
  dotnet build (Join-Path $kaynak 'src\Alachemin.Kur') -c Release -o $hedef "-p:Version=$Surum" --nologo -v q @ek | Out-Host
  if ($LASTEXITCODE -ne 0) { throw 'Kurucu derlenmedi.' }
  Join-Path $hedef 'Alachemin.Kur.exe'
}
try {
  New-Item -ItemType Directory $gecici | Out-Null
  if ($Yayin) { Copy-Item -LiteralPath $Yayin $program -Recurse } else {
    Yayinla 'Alachemin.App' $program @("-p:AlacheminAcikAnahtar=$acik")
    # Kaldırıcı programın yanında durur; Windows'un kendi .NET Framework'ünü kullanır
    Copy-Item (Kurucu (Join-Path $gecici 'kaldirici') @()) $program
    foreach ($x in 'LICENSE', 'THIRD-PARTY-NOTICES.md') { Copy-Item (Join-Path $kaynak $x) $program }
  }
  if ($f = Get-ChildItem $program -Recurse -File | Where-Object { $_.Name -match '\.(sql|env|db|sqlite|log|dump|age|key|bak|pfx|p12|pem|dpapi|pdb|lib)$|^Npgsql|AlacheminHesap|^postgres|pgpass|^appsettings|TEST-HESAP' }) { throw "Setup'ta olmaması gereken dosya: $($f.Name -join ', ')" }
  foreach ($x in 'Alachemin.exe', 'Alachemin.Kur.exe', 'ui\index.html') { if (-not (Test-Path (Join-Path $program $x))) { throw "Programda eksik: $x" } }
  # Sıkıştırılmaz: exe'nin içi açıkça görülsün
  Add-Type -AssemblyName System.IO.Compression.FileSystem; $zip = Join-Path $gecici 'program.zip'
  [IO.Compression.ZipFile]::CreateFromDirectory($program, $zip, [IO.Compression.CompressionLevel]::NoCompression, $false)
  $s = Kurucu (Join-Path $gecici 'setup') @("-p:ProgramYuku=$zip"); if ((Get-Item -LiteralPath $s).Length -lt (Get-Item -LiteralPath $zip).Length) { throw 'Setup eksik üretildi.' }
  $exe = Join-Path $Cikti "Alachemin-Kur-$Surum.exe"; Move-Item -LiteralPath $s $exe -Force
} finally { if (Test-Path -LiteralPath $gecici) { Remove-Item -LiteralPath $gecici -Recurse -Force } }
Write-Host ("Hazır: {0} ({1} MB)`nSHA-256: {2}" -f $exe, [math]::Round((Get-Item -LiteralPath $exe).Length / 1MB, 1), (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant())
