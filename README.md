<p align="center"><img src="gorseller/ikon.png" width="96" alt="Alachemin simgesi"></p>
<h1 align="center">Alachemin</h1>
<p align="center">Oyundaki İngilizce altyazıyı Türkçeye çeviren Windows programı.<br>Sürüm <b>1.0.3</b> · <a href="../../releases/latest">İndir</a></p>

![Altyazı görünümü ayarları](gorseller/altyazi.jpg)

## Neler yapar

- Seçilen pencereden altyazıyı okur: PS5 Remote Play, Xbox uygulaması, OBS önizlemesi ya da başka bir pencere.
- Çeviriyi oyunun üstünde, OBS'te ve evdeki TV'nin tarayıcısında gösterir. İstenirse sesli okur (deneysel).
- Çeviri motoru seçilir: çevrimdışı model, yerel Ollama ya da LM Studio, DeepL, Gemini, Claude.
- Her oyunun kendi görünümü, altyazı alanı ve sözlüğü olur.
- Hesap isteğe bağlıdır; giriş yapılırsa yalnız görünüm ve oyun ayarları hesaba kaydedilir.

**Ana sayfa**

![Ana sayfa](gorseller/ana-sayfa.jpg)

Görsellerdeki oyunlar örnektir.

API anahtarları Windows'ta şifreli saklanır. Ayarlar, sözlükler ve geçmiş `%LOCALAPPDATA%\Alachemin` klasöründedir.

## Kurulum

Kurulum: `Alachemin-Kur-1.0.3.exe` ([Releases](../../releases/latest)).

1. Dosyayı çalıştır. Yönetici izni istemez, .NET kurmak gerekmez.
2. Görüntü kaynağını seç, altyazı alanını işaretle, çeviri motorunu ayarla ve **Başlat**'a bas.

| Dosya | Ne işe yarar |
|---|---|
| `Alachemin-Kur-1.0.3.exe` | Program |
| `pc.json`, `Alachemin-PC-1.0.3.tar` | İmzalı güncelleme bilgisi; kurulu program kendisi kullanır |
| `KURULUM.txt` | Kısa kurulum anlatımı |
| `SHA256SUMS.txt` | İnen dosyaların doğruluğunu denetlemek için |

Program hesapsız ve sunucusuz tam çalışır. Kendi Alachemin sunucusu olan, adresini **Ayarlar → Hesap → Sunucu** alanına yazıp görünümünü bilgisayarları arasında taşıyabilir.

**Güncelleme:** Program yeni sürümü bu sayfadan kendisi görür, üst çubuktaki **Sürüm** düğmesinde yazar. "İndir ve kur" denmeden kurulmaz; imzası doğru olmayan ya da eski sürüm kabul edilmez.

**1.0.1 ve öncesinden geçiş:** yeni setup'ı bir kez elle çalıştır; ayarların yerinde kalır.

Windows 10 2004 ya da sonrası gerekir. Yazı okuma için Windows'un İngilizce dil paketi, sesli okuma için Türkçe konuşma sesi kurulu olmalıdır. Çevrimdışı model pakette yoktur, programın içinden indirilir.

Kurulum dosyalarında Windows yayımcı imzası yoktur; Windows "tanınmayan yayımcı" uyarısı gösterebilir.

## Kaynak kod

| Klasör | İçerik |
|---|---|
| `Platform/src/Alachemin/src/Alachemin.App` | Program penceresi ve ekranlar |
| `Platform/src/Alachemin/src/Alachemin.Core` | Okuma, çeviri, sözlük ve ayar mantığı |
| `Platform/src/Alachemin/src/Alachemin.Windows` | Pencere yakalama, yazı okuma, ses |
| `Platform/src/Alachemin/src/Alachemin.Kur` | Programın setup'ı |
| `Platform/src/Alachemin/tests` | Testler |
| `Platform/tools/alachemin-pc-kurulum` | Paket ve imzalama |

Derlemek için .NET 10 SDK gerekir: `dotnet build Platform/src/Alachemin/Alachemin.slnx`

Alachemin GPL-3.0-or-later ile lisanslıdır: [lisans](Platform/src/Alachemin/LICENSE), [üçüncü taraf bileşenler](Platform/src/Alachemin/THIRD-PARTY-NOTICES.md).

## Yeni sürüm çıkarma

1. `Platform/src/Alachemin/Directory.Build.props` içindeki `Version` artırılır; `surum-notlari/<sürüm>.md` yazılır, `KURULUM.txt` ve bu sayfa güncellenir.
2. `v1.0.3` biçiminde etiket konur. GitHub Actions testleri çalıştırır, setup'ı ve `SHA256SUMS.txt`'i **taslak** Release'e koyar.
3. İndirilen dosyalar imza anahtarının bulunduğu bilgisayarda imzalanır:
   `powershell -ExecutionPolicy Bypass -File Platform\tools\alachemin-pc-kurulum\imzala.ps1 -Klasor <klasör> -Surum <sürüm> -Notlar surum-notlari\<sürüm>.md`
4. `pc.json`, `Alachemin-PC-<sürüm>.tar` ve yeni `SHA256SUMS.txt` Release'e konur, taslak yayımlanır.

İmzalama anahtarı GitHub'a konmaz. Açık anahtar `Platform/tools/alachemin-pc-kurulum/pc-acik.pem` dosyasıdır; yoksa sürüm üretilmez.

## Buraya konmaz

Parola, API anahtarı, imzalama anahtarı, oyunlardan kaydedilmiş metin, çeviri geçmişi, indirilen modeller ve veritabanı yedeği.
