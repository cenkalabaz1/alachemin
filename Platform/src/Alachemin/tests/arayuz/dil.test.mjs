// Arayüz dili (TR | EN). Çalıştır: node --test tests/arayuz/dil.test.mjs
import test from "node:test";
import assert from "node:assert/strict";
import { oku, htmlYazilari, jsYazilari, csYazilari } from "./yazilar.mjs";

// en.js bir modüldür; paket kökünde package.json olmadığı için veri adresinden alınır
const en = (await import("data:text/javascript;base64," + Buffer.from(oku("en.js")).toString("base64"))).default;
/** dil.js düz betiktir: tarayıcı nesneleri verilerek açılır. tam: cümle içi parça çevirisi kapalı (sözlükte gerçekten var mı). */
function motor(dil, tam = false) {
  const m = new Function("localStorage", "location", oku("dil.js") + "\n;return {DIL,cevir,sozlukKur,dilSec,tam(){parca=/(?!)/g;}};")({ getItem: () => dil, setItem() {} }, { reload() {} });
  if (dil === "en") m.sozlukKur(en);
  if (tam) m.tam();
  return m;
}
const TR = /[çğıöşüÇĞİÖŞÜ]/;

test("Sözlükte tekrar ve boş karşılık yok, yer tutucular tutuyor", () => {
  assert.deepEqual(en.map((x) => x[0]).filter((t, i, l) => l.indexOf(t) !== i), []);
  for (const [t, e] of en) {
    assert.ok(t && e.trim(), t);
    assert.equal((t.match(/\{\}/g) || []).length, (e.match(/\{\}/g) || []).length, t);
    if (!/Alachemin Yayın|ALACHEM Biyoteknoloji/.test(e)) assert.doesNotMatch(e, TR, t);
  }
});

test("Türkçede dokunulmaz; İngilizcede tam yazı, kalıp ve birleşik yazı çevrilir, oyun adı kalır", () => {
  assert.equal(motor("tr").DIL, "tr");
  assert.equal(motor("bozuk").DIL, "tr");
  assert.equal(motor("tr").cevir("Ayarlar"), "Ayarlar");
  const c = motor("en").cevir;
  assert.equal(c(" Ayarlar "), " Settings ");
  assert.equal(c("12 satır"), "12 lines");
  assert.equal(c("Canlı · 1920×1080"), "Live · 1920×1080");
  assert.equal(c("Ekran 2 (ana) · 1920×1080"), "Screen 2 (main) · 1920×1080");
  assert.equal(c("üstüne · ölçek %100 · sabit çerçeve · 2 ek alan"), "on top · scale 100% · fixed frame · 2 extra areas");
  assert.equal(c("Sürüm 1.0.7, son denetim 12:30 — tıklayınca güncelleme bölümü açılır"), "Version 1.0.7, last checked 12:30 — click to open the update section");
  assert.equal(c("Gemini: anahtar geçersiz ya da yetkisiz (HTTP 401). {}"), "Gemini: key invalid or not authorised (HTTP 401). {}");
  assert.equal(c("Güncelleme denetlenemedi: GitHub'a ulaşılamadı. İnternet bağlantını denetle."), "Could not check for updates: Could not reach GitHub. Check your internet connection.");
  assert.equal(c("Franklin and Lamar"), "Franklin and Lamar");
});

// İki dilde aynı yazılanlar ve ekrana çıkmayanlar
const AYNI = new Set(["Alachemin", "TV", "DeepL", "Gemini", "Claude", "Ollama", "LM Studio", "Film", "Port", "Model", "XXXX-XXXX"]);
const EKRANDA_DEGIL = new Set(["rgba(11, 14, 22, {})", "Ek alan {}" /* kullanıcının değiştirdiği alan adı */]);
// Kodda parça parça yazılan, ekranda tek yazı olanlar: bütün hâli denenir
const BIRLESIK = {
  "Görünüm:": "Görünüm: altta. Sözlük: 7 terim.",
  ". Sözlük: {} terim.": "Görünüm: altta. Sözlük: 7 terim.",
  "(Bu kopya setup'la kurulmamış; güncelleme elle kurulur.)": "Sürüm 7 indirildi ve doğrulandı. Kurmak için uygulama kapanıp yeniden açılır. (Bu kopya setup'la kurulmamış; güncelleme elle kurulur.)",
  "Güncelleme kurulamadı, eski sürüm açıldı:": "Güncelleme kurulamadı, eski sürüm açıldı: 7",
  "— tıklayınca güncelleme bölümü açılır": "Denetleniyor — tıklayınca güncelleme bölümü açılır",
  "Güncelleme denetlenemedi:": "Güncelleme denetlenemedi: 7",
  "Hesaptaki en son {} bilgisayarından{} kaydedildi.": "Hesaptaki en son 7 bilgisayarından (7) kaydedildi.",
  "Ekran {}{}": "Ekran 7 (ana)",
};

test("index.html ve app.js içindeki her yazının karşılığı var", () => {
  const c = motor("en", true).cevir, eksik = [];
  for (const y of [...htmlYazilari(oku("index.html")), ...jsYazilari(oku("app.js"))]) {
    if (AYNI.has(y) || EKRANDA_DEGIL.has(y)) continue;
    const d = BIRLESIK[y] ?? y.replaceAll("{}", "7");
    if (c(d) === d || TR.test(c(d).replace(/Alachemin Yayın|ALACHEM.*Şti\./g, ""))) eksik.push(y);
  }
  assert.deepEqual(eksik, []);
});

test("Programdan (C#) arayüze gelen iletilerin karşılığı var", () => {
  const c = motor("en", true).cevir, eksik = [];
  // Arayüze çıkmayanlar: GitHub'a giden rapor metni, dosyaya yazılan adlar, günlük, yalnız içeride kullanılan sözcükler
  const atla = /^(Başlık|İletişim|Açıklama|Nasıl oldu \(adımlar\)|Doğrusu|Sürüm: |— |Adımlar:|Yanlış:|Alachemin kullanıcısı|Merhaba, ben|zamanlayıcı|geçmiş$|Türkçe$|çevirisi|karşılığı|sözlüğü$|Geçmiş (yazılamadı|dosyası)|OCR isteği|ses çalınamadı|Dublaj: kayıtlı|Çeviri penceresini kapat|Alachemin'in arayüzü|https:|Bağlantı koptu|Gemini: çeviri dönmedi\{|Kütüphane okunamadı)/;
  for (const [y, dosya] of csYazilari()) {
    if (atla.test(y)) continue;
    const d = y.replaceAll("{}", "7");
    if (c(d) === d && c(d + " 7") === d + " 7") eksik.push(dosya + ": " + y);
  }
  assert.deepEqual(eksik, []);
});

test("Kod arayüz yazısına bakarak karar vermez; kullanıcı verisi translate=\"no\" taşır", () => {
  const js = oku("app.js"), html = oku("index.html");
  assert.doesNotMatch(js, /textContent(?:\.startsWith\(| ?[!=]==? ?)["'`]/);
  assert.doesNotMatch(js, /(?<!=> )confirm\(/);
  for (const id of ["heroSrc", "gameGuess", "statusGame", "lookPrev", "legalText", "upNotes", "wnNotes", "dubVoices", "packName"])
    assert.match(html, new RegExp(`id="${id}"[^>]*translate="no"`), id);
  assert.equal(html.match(/<div class="dil" role="group" aria-label="Dil" translate="no">/g).length, 2);
  assert.ok(html.indexOf("dil.js") < html.indexOf("app.js"));
});

test("Model silme onayı: ad, boyut, yeniden indirme ve kullanım yazar; varsayılan Vazgeç", () => {
  const js = oku("app.js"), d = oku("index.html").match(/<dialog id="delDialog"[^]*?<\/dialog>/)[0], c = motor("en", true).cevir;
  for (const id of ["delName", "delSize", "delUsed"]) assert.ok(d.includes(`id="${id}"`) && js.includes(`$("#${id}")`), id);
  assert.match(d, /value="cancel" autofocus>Vazgeç</);
  assert.equal(d.match(/value="delete"/g).length, 1);
  assert.match(js, /\(await modelSilinsin\(x, size\)\) \? call\("model\.delete"/);
  assert.equal(js.match(/"model\.delete"/g).length, 1);
  assert.match(js, /settings\?\.translator === "Offline" && x\.id === modelInfo\.selected/);
  for (const [, y] of d.matchAll(/>([^<>]*\p{L}[^<>]*)</gu)) assert.notEqual(c(y), y, y);
});
