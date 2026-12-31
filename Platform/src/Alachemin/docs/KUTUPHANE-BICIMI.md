# Sözlük kütüphanesi biçimi

Kütüphane, bir oyunun adlarını ve sabit terimlerini taşıyan tek bir JSON dosyasıdır (en çok 1 MB, UTF-8).
Yalnız veri taşır: ayar, anahtar, adres ya da kod içeremez; uygulama bilinmeyen alanları yok sayar.

```json
{
  "id": "gta6",
  "name": "GTA 6 sözlüğü",
  "game": "GTA 6",
  "aliases": ["GTA VI", "Grand Theft Auto VI"],
  "version": "2026.12.1",
  "description": "Adlar çevrilmez; sık terimler sabit Türkçe karşılıkla.",
  "terms": [
    { "source": "Lucia", "target": "" },
    { "source": "Vice City", "target": "" },
    { "source": "Mission Passed", "target": "Görev tamamlandı" }
  ]
}
```

| Alan | Zorunlu | Açıklama |
|---|---|---|
| `game` | evet | Oyunun adı (en çok 80 karakter). Kütüphanedeki oyun profiliyle bu adla eşleşir. |
| `terms` | evet | En az bir terim. `target` boşsa terim **çevrilmeden** kalır (karakter, yer, marka adı). |
| `id` | hayır | Küçük harf, rakam, tire. Yoksa oyun adından üretilir. Aynı kimlikle yeni dosya eskisinin yerine geçer. |
| `name` | hayır | Listede görünen ad. |
| `aliases` | hayır | Oyunun başka yazılışları (pencere adı tanıma ve eşleştirme için, en çok 20). |
| `version` | hayır | Metin ya da sayı. |
| `description` | hayır | En çok 300 karakter. |

Eşleştirme büyük/küçük harf, boşluk ve noktalamaya bakmaz ("gta vi" = "GTA VI").

**Otomatik oyun tanıma:** `target`'ı boş ve en az 4 harfli adlar, altyazıda görülen adlardan oyunu tanımak için de
kullanılır (son 60 satırda 3 farklı ad görülünce). Bu yüzden ana karakter adlarını eklemek tanımayı iyileştirir.

Uygulamanın sözlük dışa aktarımı (`{"version":1,"game":"…","terms":[…]}`) da kütüphane olarak eklenebilir.

## Telif
Yalnız ad ve kısa terim koy. Oyunun diyalog metnini, görev açıklamalarını ya da çevirisini kopyalama.
