# Güvenlik

Güvenlik açığı bulduysan lütfen herkese açık bir Issue açma. GitHub'daki **Security → Report a vulnerability**
(özel bildirim) bölümünü kullan.

Kapsam örnekleri: yerel sunucunun (OBS/TV) erişim anahtarını aşmak, paket/yedek/kütüphane dosyasıyla dosya sistemine
yazmak (yol kaçışı), güncelleme doğrulamasını (SHA-256) atlatmak, günlüğe anahtar sızması.

Uygulamanın kendi önlemleri: API anahtarları DPAPI ile şifreli tutulur; paketler imzalı (ECDSA P-256); dışarıdan gelen
kütüphane/paket/yedek dosyalarında yalnız beklenen adlar ve boyut sınırı kabul edilir; güncelleme paketleri yalnız https
ile ve SHA-256 tutarsa kurulur. Telemetri yoktur.
