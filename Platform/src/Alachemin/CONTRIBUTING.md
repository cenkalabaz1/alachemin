# Katkı rehberi

Alachemin'e katkı verdiğin için teşekkürler. Bu belge kodu, sözlük kütüphanelerini ve hata bildirimlerini kapsar.

## Temel kurallar
- **Temiz oda.** Başka bir uygulamanın (ör. ticari altyazı çevirmenleri) kaynak kodunu, kaynak dosyalarını,
  görsellerini, metinlerini ya da modellerini kopyalama veya çözümleyip aktarma. Davranışı yalnız kendi gözleminle
  ve kendi yazdığın kodla gerçekleştir.
- **Oyun metni depoya girmez.** Oyunlardan kaydedilmiş diyalog, ekran görüntüsü, günlük ya da geçmiş dosyası
  commit'leme. Testlerde kendi uydurduğun kısa örnek cümleleri kullan.
- **Sır yok.** API anahtarı, parola, erişim anahtarı ya da kişisel yol (`C:\Users\…`) commit'leme.
- Lisans: katkın GNU GPL 3.0 ya da sonrası altında yayımlanır (`LICENSE`).

## Geliştirme
Gereken: Windows 10 2004+ / 11, .NET 10 SDK, WebView2 Runtime.
```
dotnet build Alachemin.slnx
dotnet test Alachemin.slnx
powershell -ExecutionPolicy Bypass -File ..\..\tools\alachemin-pc-kurulum\paket.ps1   # setup: Platform\yayin\Alachemin-Kur-<sürüm>.exe
```
- Proje düzeni: `src/Alachemin.Core` (platformdan bağımsız mantık, testli), `src/Alachemin.Windows` (yakalama, OCR,
  Windows API), `src/Alachemin.App` (WPF + WebView2 arayüzü; `ui/` altında HTML/JS/CSS), `src/Alachemin.Kur` (setup).
- Arayüz metinleri Türkçe; kod adları İngilizce, açıklama yorumları Türkçe.
- Yeni mantık `Alachemin.Core`'a ve testiyle birlikte gelir. Gönderilen PR'da `dotnet test` geçmeli.
- Arayüzde satır içi stil yok (CSP); stiller `app.css`'te.

## Sözlük kütüphanesi eklemek
Bir oyun için karakter/yer adı ve sabit terim listesi: biçim `docs/KUTUPHANE-BICIMI.md`'de.
- Uygulamaya gömülecekse `src/Alachemin.Core/Packs/BuiltIn/<id>.json` olarak PR aç.
- Ya da kendi deponda/gist'inde yayımla; kullanıcılar Ayarlar → Sözlükler → "Adresten ekle" ile https adresinden ekler.
- Adlar (çevrilmeyecekler) `"target": ""`, sabit çeviriler dolu `target` ile. Oyunun telifli metnini (diyalog) koyma;
  yalnız ad ve kısa terim.

## Hata bildirmek
- Uygulamadan: Ayarlar → **Hata bildir** (rapor masaüstüne kaydedilir, e-posta taslağı açılır).
- GitHub'da: Issues → "Hata bildir" şablonu. Günlüğü eklemeden önce oyun metni içerip içermediğine bak.

## Sürüm yayımlamak (bakımcılar)
1. `Directory.Build.props` içindeki `<Version>`'u artır, `docs/ILERLEME.md`'ye not düş.
2. `git tag v<sürüm>` ve etiketi gönder. GitHub Actions testleri koşar, setup'ları ve Pi paketini taslak Release'e koyar.
3. Dosyaları indir, `tools\alachemin-pc-kurulum\imzala.ps1` ile imzala, çıkanları Release'e ekle ve yayımla.
   İmzalama anahtarı depoya ve GitHub'a girmez.
4. Yönetici `Alachemin-PC-<sürüm>.tar` dosyasını hesap sunucusuna yükler; kullanıcılar Hakkında → Güncelleme'den alır.
