<picture>
  <source media="(prefers-color-scheme: dark)" srcset="gorseller/afis-koyu.jpg">
  <img src="gorseller/afis-acik.jpg" alt="Alachemin: oyundaki İngilizce altyazıyı Türkçeye çevirir" width="100%">
</picture>
<p align="center"><a href="../../releases/latest"><b>Son sürümü indir</b></a> · <a href="#kurulum">Kurulum</a> · <a href="../../releases">Bütün sürümler</a></p>

Oyun penceresindeki İngilizce altyazıyı okuyup Türkçesini gösteren Windows programı. Hesapsız ve sunucusuz tam çalışır.

## Ekranlar

<table><tr>
<td width="50%" valign="top"><img src="gorseller/ana-sayfa.jpg" alt="Ana sayfa" width="100%"><br><b>Ana sayfa.</b> Oyunun görüntüsü, son çeviri ve gecikme. Hazırlıkta eksik adım varsa burada görünür.</td>
<td width="50%" valign="top"><img src="gorseller/kaynak.jpg" alt="Görüntü kaynağı" width="100%"><br><b>Görüntü kaynağı.</b> Pencereyi seç, altyazının çıktığı yeri fareyle işaretle.</td>
</tr></table>

<table><tr>
<td width="50%" valign="top"><img src="gorseller/altyazi.jpg" alt="Altyazı" width="100%"><br><b>Altyazı.</b> Yazı tipi, kutu, kontur, konuşmacı adı ve ekranda kalma süresi.</td>
<td width="50%" valign="top"><img src="gorseller/ceviri.jpg" alt="Çeviri" width="100%"><br><b>Çeviri.</b> İnternetsiz model ya da kendi anahtarınla bir servis.</td>
</tr></table>

<sub>Görsellerdeki oyunlar ve sahne örnek çizimdir.</sub>

## Özellikler

| | |
|---|---|
| **Kaynak** | PS5 Remote Play, Xbox uygulaması, OBS önizlemesi ya da başka bir pencere |
| **Nerede görünür** | Oyunun üstünde, OBS'te ve evdeki TV'nin tarayıcısında; istenirse sesli okur (deneysel) |
| **Çeviri motoru** | Çevrimdışı model, yerel Ollama ya da LM Studio, DeepL, Gemini, Claude |
| **Oyuna göre ayar** | Her oyunun kendi görünümü, altyazı alanı ve sözlüğü olur |
| **Gizlilik** | API anahtarları Windows'ta şifreli saklanır; ayarlar, sözlükler ve geçmiş `%LOCALAPPDATA%\Alachemin` klasöründedir |
| **Hesap** | İsteğe bağlıdır; giriş yapılırsa yalnız görünüm ve oyun ayarları hesaba kaydedilir |

## Nasıl çalışır

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="gorseller/sema-koyu.png">
  <img src="gorseller/sema-acik.png" alt="Oyun penceresinden okunan yazı çeviri motorundan geçer, oyunun üstünde, OBS’te ya da TV’de görünür" width="100%">
</picture>

## Kurulum

1. [Son sürümden](../../releases/latest) `Alachemin-Kur-<sürüm>.exe` dosyasını indir, çalıştır. Program Files'a kurulur; Windows bir kez yönetici izni ister. .NET kurmak gerekmez.
2. Görüntü kaynağını seç, altyazı alanını işaretle.
3. Çeviri motorunu ayarla ve **Başlat**'a bas. Çevrimdışı model pakette yoktur, programın içinden indirilir.

**Gerekenler:** Windows 10 2004 ya da sonrası (64 bit). Yazı okuma için Windows'un İngilizce dil paketi, sesli okuma için Türkçe konuşma sesi.

Yeni sürüm bu sayfadan gelir; program üst çubuktaki **Sürüm** düğmesinde gösterir. "İndir ve kur" denmeden kurulmaz. İmzası doğru olmayan ya da daha eski paket kabul edilmez. 1.0.1 ve öncesinden geçerken yeni setup'ı bir kez elle çalıştır; ayarların yerinde kalır.

| Dosya | Ne işe yarar |
|---|---|
| `Alachemin-Kur-<sürüm>.exe` | Program |
| `pc.json`, `Alachemin-PC-<sürüm>.tar` | İmzalı güncelleme bilgisi; kurulu program kendisi kullanır |
| `KURULUM.txt` | Kısa kurulum anlatımı |
| `SHA256SUMS.txt` | İnen dosyaların doğruluğunu denetlemek için |

> Setup Windows yayımcı imzası taşımaz; Windows "tanınmayan yayımcı" uyarısı gösterebilir. İnen dosya `SHA256SUMS.txt` ile denetlenebilir.

Kendi Alachemin sunucusu olan, adresini **Ayarlar → Hesap → Sunucu** alanına yazıp görünümünü bilgisayarları arasında taşıyabilir.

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

<details><summary>Yeni sürüm çıkarma</summary>

1. `Platform/src/Alachemin/Directory.Build.props` içindeki `Version` artırılır; `surum-notlari/<sürüm>.md` yazılır, `KURULUM.txt` güncellenir.
2. `v<sürüm>` biçiminde etiket konur. GitHub Actions testleri çalıştırır, setup'ı ve `SHA256SUMS.txt`'i **taslak** Release'e koyar.
3. İndirilen dosyalar imza anahtarının bulunduğu bilgisayarda imzalanır:
   `powershell -ExecutionPolicy Bypass -File Platform\tools\alachemin-pc-kurulum\imzala.ps1 -Klasor <klasör> -Surum <sürüm> -Notlar surum-notlari\<sürüm>.md`
4. `pc.json`, `Alachemin-PC-<sürüm>.tar` ve yeni `SHA256SUMS.txt` Release'e konur, taslak yayımlanır.

İmzalama anahtarı GitHub'a konmaz. Açık anahtar `Platform/tools/alachemin-pc-kurulum/pc-acik.pem` dosyasıdır; yoksa sürüm üretilmez.

Depoya konmaz: parola, API anahtarı, imzalama anahtarı, oyunlardan kaydedilmiş metin, çeviri geçmişi, indirilen modeller ve veritabanı yedeği.

</details>

## Ailenin öbür programları

[BrickLab](../../../bricklab): stok ve fiyat listesi · [MissingBrick](../../../missingbrick): talimattan parça listesi, eksik takibi · [TabletDeck](../../../tabletdeck): PC kontrol paneli, iPad

## Lisans

GPL-3.0-or-later: [lisans](Platform/src/Alachemin/LICENSE), [üçüncü taraf bileşenler](Platform/src/Alachemin/THIRD-PARTY-NOTICES.md)
