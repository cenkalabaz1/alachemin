# Alachemin

Oyun ekranındaki İngilizce altyazıyı okuyup Türkçeye çeviren Windows uygulaması.
PS5 Remote Play, Xbox uygulaması, OBS önizlemesi ya da herhangi bir pencereden okur; çeviriyi
oyunun üstünde, OBS'te ve evdeki TV'nin tarayıcısında gösterir, istenirse sesli okur.

## Gereksinimler
- Windows 10 2004 (19041) ya da sonrası; Windows 11 önerilir.
- Microsoft Edge WebView2 Runtime (Windows 11'de hazır gelir).
- OCR için İngilizce dil paketi (Ayarlar → Saat ve dil → Dil). Dublaj için Türkçe konuşma sesi.

## Kurulum
- Releases sayfasından `Alachemin-Kur-<sürüm>.exe` dosyasını indir, çalıştır. `%ProgramFiles%\Alachemin`'e kurar (Windows yönetici izni ister),
  masaüstü ve Başlat menüsü kısayolu açar. Windows Ayarlar → Uygulamalar'dan kaldırılır; ayarların ve çeviri modelleri, işaretlemezsen kalır.
- **Hesap sunucusu isteğe bağlıdır** ve ayrı kurulur (`Alachemin-Sunucu-Kur-<sürüm>.exe` ya da Raspberry Pi paketi).
  Adresi Ayarlar → Hesap → **Sunucu** alanına yazılır; sunucu bu bilgisayardaysa boş bırakılır.

## Kullanım
1. **Kütüphane**: oyununu ekle ya da "Oyunu otomatik tanı"yı açık bırak. Her oyunun kendi görünümü, alanı ve sözlüğü olur.
2. **Görüntü kaynağı**: oyunun penceresini seç, önizlemede altyazı alanını sürükleyerek işaretle.
3. **Çeviri**: motoru seç (çevrimdışı model, yerel Ollama/LM Studio, DeepL, Gemini, Claude), gerekiyorsa anahtarını gir, "Dene" ile sına.
4. **Ana sayfa** → **Başlat** (ya da Ctrl+Alt+B).
5. **Çıkış ekranları**: ekran katmanı, OBS tarayıcı kaynağı adresi. **TV**: yerel ağa açıp TV tarayıcısında adresi aç.

Kısayollar: Ctrl+Alt+B başlat/durdur · Ctrl+Alt+H katmanı gizle/göster · Ctrl+Alt+R bağlamı sıfırla.

### Sözlük kütüphaneleri
Oyunlara özel ad/terim listeleri: Ayarlar → Sözlükler. Uygulamayla gelenler (ör. GTA 6) ya da dosyadan / https adresinden
eklenenler. Biçim: [`docs/KUTUPHANE-BICIMI.md`](docs/KUTUPHANE-BICIMI.md).

### Profil paylaşma ve yedek
- **Oyun paketi** (`.alpack`, oyun sayfası): oyunun sözlüğü, görünüm profili, altyazı alanı ve ek talimatı; imzalı.
- **Tam yedek** (`.alyedek`, Kütüphane → Profiller ve yedek): tüm profiller, sözlükler, kütüphaneler ve ayarlar.
  API anahtarları, modeller ve çeviri geçmişi yedeğe girmez.

### Güncelleme ve hata bildirme
- Ayarlar → Hakkında → **Güncelleme**: yeni sürüm hesap sunucusundan gelir. Yalnız doğru imzalı ve daha yeni sürüm kurulur;
  uygulama kapanıp yeni sürümle açılır. Açılışta denetim yalnız haber verir. Sunucu yoksa yeni setup elle çalıştırılır.
- Sunucuya yeni sürümü yönetici koyar: Hakkında → "Yeni sürümü sunucuya yükle" → `Alachemin-PC-<sürüm>.tar`.
- Ayarlar → **Hata bildir**: rapor masaüstüne kaydedilir ve posta programında e-posta taslağı açılır. GitHub Issues da kullanılabilir.

## Gizlilik ve güvenlik
- API anahtarları Windows DPAPI ile şifrelenip yalnız bu kullanıcı hesabında saklanır, arayüze geri gönderilmez.
- Yerel sunucu (OBS/TV) erişim anahtarı ister; varsayılan yalnız bu bilgisayardan erişilir.
- Telemetri yok. Veriler `%LOCALAPPDATA%\Alachemin` altında, indirilen çeviri modelleri programın `motor` klasöründe.

## Geliştirme
```
dotnet build Alachemin.slnx
dotnet test Alachemin.slnx
powershell -ExecutionPolicy Bypass -File ..\..\tools\alachemin-pc-kurulum\paket.ps1   # setup: Platform\yayin\Alachemin-Kur-<sürüm>.exe
```
Katkı kuralları: [`CONTRIBUTING.md`](CONTRIBUTING.md) · Güvenlik bildirimi: [`SECURITY.md`](SECURITY.md).
Sürüm: `v<sürüm>` etiketi gönderilince GitHub Actions kurulum dosyalarını üretir; güncelleme paketi yerelde imzalanır.

## Lisans
Copyright (C) 2026 Alachem.

Bu program özgür yazılımdır: Free Software Foundation'ın yayımladığı GNU Genel Kamu Lisansı'nın
3. sürümü ya da (seçiminize bağlı olarak) daha sonraki bir sürümü altında dağıtabilir ve/veya
değiştirebilirsiniz. Program yararlı olacağı umuduyla, ancak HİÇBİR GARANTİ OLMADAN dağıtılmaktadır.
Lisansın tam metni `LICENSE` dosyasındadır. Üçüncü taraf bileşenler: `THIRD-PARTY-NOTICES.md`.
