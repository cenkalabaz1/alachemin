# Açık kaynak için TEMİZ kopya hazırlar: geçmişsiz, iç notlar olmadan, yeni bir git deposu olarak.
# Bu depo (geçmişiyle) GitHub'a OLDUĞU GİBİ gönderilmemeli: iç geliştirme notları, başka bir uygulamanın davranış
# analizleri ve yerel yollar içerir. Bu betik yalnız HEAD'deki dosyaları alır, aşağıdaki listeyi dışarıda bırakır,
# kalanları yerel yol/sır kalıplarına karşı tarar ve tek commit'lik yeni depo kurar. Hiçbir yere göndermez (push yok).
# Kullanım: powershell -ExecutionPolicy Bypass -File tools\acik-kaynak-hazirla.ps1 [-Hedef ..\Alachemin-acik]
param([string]$Hedef = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Hedef) { $Hedef = Join-Path (Split-Path -Parent $root) 'Alachemin-acik' }
if (Test-Path $Hedef) { throw "Hedef klasör zaten var: $Hedef (sil ya da -Hedef ver)" }

# Dışarıda kalanlar: iç notlar ve başka uygulamanın analizleri.
$haric = @(
    'CLAUDE.md',
    'docs/ILERLEME.md',
    'docs/PLAN.md',
    'docs/SONRA-PATCH.md',
    'docs/CouchSubs-*'
)

$zip = Join-Path $env:TEMP "alachemin-acik-$PID.zip"
git -C $root archive --format=zip -o $zip HEAD
if ($LASTEXITCODE -ne 0) { throw 'git archive başarısız (commit edilmemiş değişiklik olabilir; yalnız HEAD alınır).' }
Expand-Archive $zip $Hedef
Remove-Item $zip
foreach ($kalip in $haric) { Get-ChildItem (Join-Path $Hedef $kalip) -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force }

# Tarama: yerel kullanıcı yolu, anahtar benzeri değer.
# Desenler gerçek değer uzunluğunda: testlerdeki kısa sahte anahtarlar ve belgelerdeki "C:\Users\…" örneği takılmaz.
$supheli = Get-ChildItem $Hedef -Recurse -File |
    Where-Object { $_.Extension -in '.cs', '.md', '.json', '.js', '.html', '.css', '.ps1', '.mjs', '.yml', '.props', '.csproj', '.slnx' -and $_.Name -ne 'acik-kaynak-hazirla.ps1' } |
    Select-String -Pattern 'C:\\Users\\[A-Za-z]', 'AppData\\Local\\Temp\\claude', 'sk-ant-api\d\d-[A-Za-z0-9_-]{40,}', 'AIza[0-9A-Za-z_-]{35}', 'ghp_[0-9A-Za-z]{36}' |
    Select-Object -First 20
if ($supheli) {
    $supheli | ForEach-Object { Write-Warning ("{0}:{1}: {2}" -f $_.Path.Substring($Hedef.Length), $_.LineNumber, $_.Line.Trim()) }
    throw 'Şüpheli içerik bulundu; temizleyip yeniden dene. Hedef klasör incelemen için bırakıldı.'
}

git -C $Hedef init -q -b main
git -C $Hedef add -A
git -C $Hedef commit -q -m 'Alachemin: ilk açık kaynak sürüm'
Write-Host "Hazır: $Hedef"
Write-Host 'GitHub''da boş bir depo açtıktan sonra:'
Write-Host "  git -C `"$Hedef`" remote add origin https://github.com/<sahip>/Alachemin.git"
Write-Host "  git -C `"$Hedef`" push -u origin main"
