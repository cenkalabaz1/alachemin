// Alachemin arayüzü. C# ile köprü: window.chrome.webview (bkz. UiBridge.cs).
"use strict";

const host = window.chrome?.webview;
let nextId = 1;
const pending = new Map();
const listeners = new Map();

/** C#'a istek gönderir, yanıtı Promise olarak döner. */
function call(type, payload) {
  if (!host) return Promise.reject(new Error("Köprü yok (tarayıcıda açıldı)."));
  const id = nextId++;
  return new Promise((resolve, reject) => {
    pending.set(id, { resolve, reject });
    host.postMessage({ id, type, payload });
  });
}

function on(eventName, handler) { listeners.set(eventName, [...(listeners.get(eventName) || []), handler]); }

host?.addEventListener("message", (e) => {
  const msg = e.data;
  if (msg && msg.event) { for (const h of listeners.get(msg.event) || []) h(msg.data); return; }
  const p = pending.get(msg?.id);
  if (!p) return;
  pending.delete(msg.id);
  msg.ok ? p.resolve(msg.result) : p.reject(new Error(msg.error || "Bilinmeyen hata"));
});

dilYukle(); // ekran gelen yazılar seçilen dile çevrilir (dil.js)

const $ = (s) => document.querySelector(s);
const $$ = (s) => [...document.querySelectorAll(s)];

/** Kullanıcının verisi (oyun, pencere, dosya adı…): arayüz dili değişse de çevrilmez. */
function veri(text) {
  const n = document.createElement("span");
  n.translate = false;
  n.textContent = text;
  return n;
}
const sor = (text) => confirm(cevir(text)); // onay penceresi sayfada değildir, kendiliğinden çevrilmez
const SAYI = DIL === "en" ? "en-GB" : "tr-TR";

/** text: yazı ya da [yazı, veri(ad), …] */
function toast(text, isError = false) {
  const t = $("#toast");
  t.replaceChildren(...[text].flat());
  t.classList.toggle("err", isError);
  t.classList.add("show");
  clearTimeout(toast.timer);
  toast.timer = setTimeout(() => t.classList.remove("show"), isError ? 6000 : 2600);
}


// --- Görünüm: tema sistemi (data-theme / data-accent / data-density) ---
const STREET_ACCENTS = ["sunset", "gold", "neon"];
// [mod, vurgu, ad, açıklama, zemin, vurgu rengi, ikinci renk]
const STREET_THEMES = [
  ["dark", "sunset", "Gün batımı", "Koyu · Pembe-turuncu", "#160f1f", "#ff7a59", "#ff3d8b"],
  ["dark", "gold", "Altın sahil", "Koyu · Altın-yeşil", "#0f1613", "#f5c542", "#4bd18c"],
  ["dark", "neon", "Neon bulvar", "Koyu · Camgöbeği-pembe", "#0b0d1c", "#2de2e6", "#f706cf"],
  ["light", "sunset", "Sahil sabahı", "Açık · Mercan", "#fff4ee", "#c23c20", "#c2185b"],
];
// Hazır temalar; renk değerleri app.css başında.
const DECK_THEMES = [
  ["dark", "mint", "Aurora", "Koyu · Nane", "#101b19", "#b7ecd0"],
  ["dark", "blue", "Gece", "Koyu · Buz", "#101722", "#a5caff"],
  ["dark", "violet", "Nebula", "Koyu · Lavanta", "#191522", "#c4b6f3"],
  ["dark", "amber", "Karbon", "Koyu · Kehribar", "#1c1914", "#f0cf9b"],
  ["dark", "rose", "Gül kuvars", "Koyu · Gül", "#20161b", "#edb8ca"],
  ["light", "mint", "İnci", "Açık · Adaçayı", "#f0f6f2", "#226947"],
  ["light", "blue", "Buzul", "Açık · Mavi", "#f0f4fa", "#285f9e"],
  ["light", "violet", "Leylak", "Açık · Mor", "#f5f1fa", "#6b51a1"],
  ["light", "amber", "Kum", "Açık · Bal", "#faf5ec", "#92611e"],
];
const systemLight = matchMedia("(prefers-color-scheme: light)");

function applyView(v) {
  const r = document.documentElement;
  r.dataset.theme = v.theme === "system" ? (systemLight.matches ? "light" : "dark") : v.theme;
  r.dataset.accent = v.accent;
  r.dataset.density = v.density;
  try { localStorage.setItem("alachemin.view", JSON.stringify(v)); } catch { /* yalnız açılış hızı için */ }
}
function currentView() {
  return { theme: settings?.uiTheme ?? "dark", accent: settings?.uiAccent ?? "sunset", density: settings?.uiDensity ?? "comfortable" };
}
// Açılışta son görünüm hemen uygulanır (ayarlar köprüden gelene kadar renk sıçraması olmasın).
try { applyView({ theme: "dark", accent: "sunset", density: "comfortable", ...JSON.parse(localStorage.getItem("alachemin.view") || "{}") }); }
catch { applyView({ theme: "dark", accent: "sunset", density: "comfortable" }); }
systemLight.addEventListener("change", () => { if (settings?.uiTheme === "system") applyView(currentView()); });

function renderView() {
  const v = currentView();
  applyView(v);
  $("#uiTheme").value = v.theme;
  $("#uiDensity").value = v.density;
  const effective = document.documentElement.dataset.theme;
  const fill = (box, list, street) => {
    box.replaceChildren(...list.map(([mode, accent, name, desc, bg, ac, ac2]) => {
      const b = document.createElement("button");
      b.className = "theme-card";
      b.dataset.mode = mode; b.dataset.accent = accent;
      b.classList.toggle("sel", accent === v.accent && mode === effective);
      const sw = document.createElement("div");
      sw.className = "theme-swatch" + (street ? " street" : "");
      sw.style.setProperty("--preview-bg", bg);
      sw.style.setProperty("--preview-accent", ac);
      sw.style.setProperty("--preview-accent-2", ac2 ?? ac);
      sw.append(document.createElement("i"), document.createElement("i"), document.createElement("i"));
      const t = document.createElement("b"); t.textContent = name;
      const d = document.createElement("small"); d.textContent = desc;
      b.append(sw, t, d);
      return b;
    }));
  };
  fill($("#galleryStreet"), STREET_THEMES, true);
  fill($("#galleryDeck"), DECK_THEMES, false);
}

async function saveView(change) {
  const next = { ...currentView(), ...change };
  applyView(next);
  try { settings = await call("ui.set", next); renderView(); } catch (err) { toast(err.message, true); }
}

// --- Gezinme ---
// Üst menü: Ana sayfa, Kütüphane, Ayarlar. Ayarlar'ın solunda 7 başlık (#setTabs).
let currentPage = "home";
let lastSettingsTab = "source";
function openPage(page) {
  if (page === "settings") page = lastSettingsTab;
  if (!document.querySelector('.page[data-page="' + page + '"]')) return;
  // Üst menü: Ana sayfa · Kütüphane (oyun sayfası dahil) · Ayarlar (sekmeler).
  const top = page === "home" ? "home" : page === "library" || page === "game" ? "library" : "settings";
  if (top === "settings") lastSettingsTab = page;
  document.body.dataset.top = top;
  document.querySelectorAll("#nav button").forEach((b) => b.classList.toggle("active", b.dataset.page === top));
  document.querySelectorAll("#nav button, #setTabs button").forEach((b) => {
    if ((b.dataset.page ?? b.dataset.tab) === (b.dataset.page ? top : page)) b.setAttribute("aria-current", "page"); else b.removeAttribute("aria-current");
  });
  document.getElementById("setTabs").hidden = top !== "settings";
  // Alt başlıklar yalnız kendi grubu açıkken görünür.
  const grup = document.querySelector('#setTabs [data-tab="' + page + '"]')?.dataset.grup;
  document.querySelectorAll("#setTabs button").forEach((b) => {
    b.classList.toggle("active", b.dataset.tab === page);
    b.classList.toggle("acik", b.dataset.grup === grup);
    if (b.classList.contains("alt")) b.hidden = b.dataset.grup !== grup;
  });
  document.querySelectorAll(".page").forEach((p) => p.classList.toggle("active", p.dataset.page === page));
  const prev = currentPage;
  currentPage = page;
  if (page === "source" && prev !== "source") enterSource();
  if (page === "voice" && prev !== "voice") call("dub.info").then(renderDub).catch(() => {});
  if (page === "history" && prev !== "history") loadHistory();
  if (page === "library") loadLibrary();
  if (page === "game") { renderGamePage(); renderGameHistory(); loadGameSource(); }
  if (page === "glossaries") loadGlossaries();
  if (page === "legal") openLegal();
  if (page === "account") { loadAccount(); acctPing(); }
  if (page === "about") refreshUsage();
  if (prev === "source" && page !== "source") leaveSource();
  homePreview();
}
// Sayfa bölümleri: uzun sayfa sekmelere ayrılır, kaymaz.
function showPart(page, part) {
  const p = $(`.page[data-page="${page}"]`);
  p.querySelectorAll("[data-part]").forEach((x) => (x.hidden = x.dataset.part !== part));
  p.querySelectorAll("[data-part-btn]").forEach((b) => b.setAttribute("aria-selected", String(b.dataset.partBtn === part)));
}
document.addEventListener("click", (e) => {
  const b = e.target.closest("[data-part-btn]");
  if (b) showPart(b.closest(".page").dataset.page, b.dataset.partBtn);
});
// Ana sayfadaki canlı ekran: yakalanan gerçek görüntü. Yalnız sayfa açık ve pencere görünürken istenir.
let homeOn = false;
function homePreview() {
  const on = currentPage === "home" && !document.hidden;
  if (on === homeOn) return;
  homeOn = on;
  if (!on) $("#homeView").hidden = true;
  if (currentPage !== "source") call("preview.set", { on }).then((s) => { if (on) renderCapture(s); }).catch(() => {});
}
document.addEventListener("visibilitychange", homePreview);
document.getElementById("nav").addEventListener("click", (e) => {
  const btn = e.target.closest("button[data-page]");
  if (btn) openPage(btn.dataset.page);
});
document.getElementById("setTabs").addEventListener("click", (e) => {
  const btn = e.target.closest("button[data-tab]");
  if (btn) openPage(btn.dataset.tab);
});

// --- Gizlilik ve yasal (alachem-yasal.js; ilk açılışta çizilir) ---
let legalShow = null;
function openLegal(section) {
  const Y = window.ALACHEM_YASAL;
  if (!Y) return;
  if (!legalShow) legalShow = Y.ciz(document.getElementById("legalTabs"), document.getElementById("legalText"), section || "kvkk");
  else if (section) legalShow(section);
}

// --- Görüntü kaynağı ---
const STATE_TEXT = {
  Idle: "Kapalı", Starting: "Başlıyor", Running: "Canlı", Fallback: "Yedek yöntem", Lost: "Kayıp", Failed: "Hata",
};

async function enterSource() {
  await loadWindows();
  try { renderCapture(await call("preview.set", { on: true })); } catch (err) { toast(err.message, true); }
}

function leaveSource() {
  call("preview.set", { on: false }).catch(() => {});
  if (reading) $("#readToggle").click(); // sayfadan çıkınca deneme okuması kapanır
  $("#preview").classList.remove("has");
}

async function loadWindows() {
  const list = $("#winList");
  try {
    const wins = await call("capture.windows");
    list.innerHTML = "";
    if (!wins.length) { list.innerHTML = '<div class="muted">Uygun pencere yok. Oyunu ya da PS Remote Play\'i aç.</div>'; return; }
    for (const w of wins) {
      const b = document.createElement("button");
      b.className = "win";
      b.dataset.handle = w.handle;
      b.innerHTML = '<span class="t"></span><span class="s"></span><span class="p"></span>';
      b.querySelector(".t").textContent = w.title;
      const screen = w.process === "ekran";
      b.querySelector(".t").translate = b.querySelector(".p").translate = screen; // pencere adı çevrilmez
      b.classList.toggle("screen", screen);
      b.querySelector(".p").textContent = screen ? "tüm ekran" : w.process;
      b.querySelector(".s").textContent = w.minimized ? "simge durumunda" : `${w.width}×${w.height}`;
      b.classList.toggle("sel", w.title === settings?.sourceWindowTitle);
      b.addEventListener("click", () => selectWindow(w, b));
      list.appendChild(b);
    }
  } catch (err) { list.innerHTML = ""; toast(err.message, true); }
}

async function selectWindow(w, el) {
  try {
    const r = await call("capture.select", { handle: w.handle });
    settings = r.settings;
    $$(".win").forEach((x) => x.classList.toggle("sel", x === el));
    renderCapture(r.status);
    renderChecks();
    refreshGameBar();
    toast(["Kaynak: ", veri(w.title)]);
  } catch (err) { toast(err.message, true); }
}

function renderCapture(s) {
  if (!s) return;
  const pill = $("#capPill");
  pill.textContent = STATE_TEXT[s.state] ?? s.state;
  pill.classList.toggle("on", s.state === "Running");
  pill.classList.toggle("warn", ["Fallback", "Lost", "Failed"].includes(s.state));
  if (s.width && s.height) pill.textContent += ` · ${s.width}×${s.height}`;
  $("#capMsg").textContent = s.message || "";
  if (s.message) $("#homeWait").textContent = s.message;
  if (s.state === "Idle" || s.state === "Lost") $("#preview").classList.remove("has");
}

on("capture.status", (s) => { renderCapture(s); if (s?.state === "Lost" || s?.state === "Failed") $("#homeView").hidden = true; });
on("preview", (url) => {
  if (homeOn) { $("#homeView").src = url; $("#homeView").hidden = false; return; }
  if (currentPage !== "source") return;
  const img = $("#previewImg");
  const first = !$("#preview").classList.contains("has");
  img.src = url;
  $("#preview").classList.add("has");
  if (first) img.decode().then(() => { drawArea(); refreshLayout(); drawRegionBoxes(); }).catch(() => {});
});
$("#refreshWindows").addEventListener("click", loadWindows);

// --- Altyazı alanı seçimi (önizleme üstünde sürükle) ---
/** Önizlemede görüntünün gerçekten çizildiği kutu (object-fit: contain boşlukları hariç). */
function imageBox() {
  const el = $("#preview"), img = $("#previewImg");
  const W = el.clientWidth, H = el.clientHeight;
  const iw = img.naturalWidth || 16, ih = img.naturalHeight || 9;
  const k = Math.min(W / iw, H / ih);
  const w = iw * k, h = ih * k;
  return { x: (W - w) / 2, y: (H - h) / 2, w, h };
}

function drawArea(a = settings?.subtitleArea) {
  if (!a) return;
  const b = imageBox(), box = $("#areaBox");
  box.style.left = `${b.x + a.left * b.w}px`;
  box.style.top = `${b.y + a.top * b.h}px`;
  box.style.width = `${(a.right - a.left) * b.w}px`;
  box.style.height = `${(a.bottom - a.top) * b.h}px`;
}

// --- Çevirinin çıkacağı yer (katmanla aynı hesap: overlay.layout) ---
let layout = null;
function drawTrans(l = layout) {
  layout = l;
  if (l && settings) { settings.placement = l.placement; settings.overlayScale = l.scale; }
  const t = $("#transBox");
  if (!l) return;
  const b = imageBox(), r = l.band;
  t.style.left = `${b.x + r.left * b.w}px`;
  t.style.top = `${b.y + r.top * b.h}px`;
  t.style.width = `${(r.right - r.left) * b.w}px`;
  t.style.height = `${(r.bottom - r.top) * b.h}px`;
  t.querySelector("b").style.fontSize = `${Math.max(7, l.lineHeight * b.h * 1.1)}px`;
  t.classList.toggle("a-top", l.anchor === "Top");
  t.classList.toggle("a-bottom", l.anchor === "Bottom");
  $("#placeSel").value = l.placement;
  $("#scaleRange").value = l.scale;
  $("#scaleVal").textContent = l.scale + "%";
}
async function refreshLayout() { try { drawTrans(await call("overlay.layout")); } catch { /* önizleme kapalı olabilir */ } }
async function setStyle(p) { try { drawTrans(await call("overlay.style", p)); } catch (err) { toast(err.message, true); } }
$("#placeSel").addEventListener("change", (e) => setStyle({ placement: e.target.value }));
$("#scaleRange").addEventListener("input", (e) => { $("#scaleVal").textContent = e.target.value + "%"; });
$("#scaleRange").addEventListener("change", (e) => setStyle({ scale: Number(e.target.value) }));
let lastGeo = "";
on("subtitle", (s) => {
  // Orijinal altyazı ölçülünce kutuyu gerçek boyuna güncelle (her satırda değil, ölçü değişince).
  const g = s.geometry ? JSON.stringify(s.geometry) : "";
  if (g && g !== lastGeo && currentPage === "source") { lastGeo = g; refreshLayout(); }
});

let dragStart = null;
function toNorm(e) {
  const el = $("#preview"), r = el.getBoundingClientRect(), b = imageBox();
  const z = r.width / el.offsetWidth; // fitScale kökü yakınlaştırır: fare ekran, kutu sayfa pikseliyle ölçülür
  return {
    x: Math.min(1, Math.max(0, ((e.clientX - r.left) / z - el.clientLeft - b.x) / b.w)),
    y: Math.min(1, Math.max(0, ((e.clientY - r.top) / z - el.clientTop - b.y) / b.h)),
  };
}
function dragRect(e) {
  const p = toNorm(e);
  return {
    left: Math.min(dragStart.x, p.x), right: Math.max(dragStart.x, p.x),
    top: Math.min(dragStart.y, p.y), bottom: Math.max(dragStart.y, p.y),
  };
}
$("#preview").addEventListener("mousedown", (e) => {
  if (!$("#preview").classList.contains("has") || e.button !== 0) return;
  dragStart = toNorm(e);
  e.preventDefault();
});
window.addEventListener("mousemove", (e) => { if (dragStart) drawArea(dragRect(e)); });
window.addEventListener("mouseup", async (e) => {
  if (!dragStart) return;
  const r = dragRect(e);
  dragStart = null;
  if (r.right - r.left < 0.02 || r.bottom - r.top < 0.02) { drawArea(); return; } // tıklama, sürükleme değil
  try {
    settings = await call("area.set", r);
    refreshLayout();
    drawArea();
    renderChecks();
    toast("Altyazı alanı kaydedildi.");
  } catch (err) { toast(err.message, true); drawArea(); }
});
// Önizleme kutusu kalan yeri alır; boyu her değişince çizili kutular görüntüyle birlikte taşınır.
new ResizeObserver(() => { drawArea(); drawTrans(); drawRegionBoxes(); }).observe($("#preview"));

// --- Okuma denemesi ---
let reading = false;
$("#readToggle").addEventListener("click", async () => {
  try {
    const r = await call("reader.set", { on: !reading });
    reading = r.running;
    $("#readToggle").textContent = reading ? "Okumayı durdur" : "Okumayı dene";
    if (!reading) { $("#ocrPill").textContent = "—"; }
  } catch (err) { toast(err.message, true); }
});
on("ocr.lines", (d) => {
  $("#ocrPill").textContent = `${d.ms} ms · ${d.reason}`;
  const box = $("#ocrLines");
  box.innerHTML = "";
  if (!d.lines.length) { box.innerHTML = '<div class="muted">Alanda yazı yok.</div>'; return; }
  for (const l of d.lines) {
    const div = document.createElement("div");
    div.className = "l";
    div.translate = false;
    div.textContent = l.text;
    box.appendChild(div);
  }
});

// --- Durum ---
let settings = null;
let secretState = {};

const KEY_LABELS = {
  "deepl.key": "DeepL",
  "openai.key": "OpenAI",
  "gemini.key": "Gemini",
  "claude.key": "Claude",
  "local-llm.key": "Yerel sunucu (isteğe bağlı)",
};

const ENGINE_NEEDS_KEY = {
  DeepL: "deepl.key",
  Gemini: "gemini.key",
  Claude: "claude.key",
};

/** Çevrimdışı motor seçili ama modeli indirilmemiş (model bilgisi gelmeden hüküm verilmez). */
function offlineMissing() {
  return settings?.translator === "Offline" && !!modelInfo && !modelInfo.models.find((m) => m.id === modelInfo.selected)?.installed;
}

function renderChecks() {
  const set = (name, ok) => $(`#checks [data-check="${name}"]`).classList.toggle("ok", !!ok);
  set("source", settings?.sourceWindowTitle);
  set("area", settings?.subtitleArea);
  const need = ENGINE_NEEDS_KEY[settings?.translator];
  set("engine", settings && !offlineMissing() && (!need || secretState[need]));
  const done = document.querySelectorAll("#checks [data-check].ok").length;
  $("#setupSummary").textContent = done === 3 ? "" : (3 - done) + " adım kaldı";
  renderEngineCard();
  renderRegions();
  renderQuick();
}

const PLACE_LABEL = { Above: "Altyazının üstü", Cover: "Altyazının yerine", Top: "Ekranın üstü", Bottom: "Ekranın altı", Custom: "Özel yer" };
// Kurulumla gelen alan (Core NormRect.SubtitleBand); kullanıcı işaretlemiş gibi gösterilmez.
const isDefaultArea = (a) => a.left === 0.12 && a.top === 0.64 && a.right === 0.88 && a.bottom === 0.96;
// Ana sayfa hazırlık kartlarının alt satırları.
function renderQuick() {
  if (!settings) return;
  $("#qSource").textContent = settings.sourceWindowTitle || "Seçilmedi";
  $("#qSource").translate = !settings.sourceWindowTitle;
  $("#homeWait").replaceChildren(...(settings.sourceWindowTitle ? [veri(`"${settings.sourceWindowTitle}"`), " açılınca görüntüsü burada görünür."] : ["Görüntü kaynağını seçince oyunun görüntüsü burada görünür."]));
  $("#qArea").textContent = !settings.subtitleArea ? "İşaretlenmedi" : isDefaultArea(settings.subtitleArea) ? "Varsayılan: ekranın altı" : "İşaretlendi";
  $("#qLook").title = `${PLACE_LABEL[settings.placement] || settings.placement || "—"} · %${settings.overlayScale ?? 100}`;
}

const ENGINE_LABEL = { Offline: "Çevrimdışı model", OpenAiCompatible: "Yerel / OpenAI uyumlu", DeepL: "DeepL", Gemini: "Gemini", Claude: "Claude" };
function renderEngineCard() {
  if (!settings) return;
  const t = settings.translator;
  const offline = t === "Offline" && modelInfo?.models.find((m) => m.id === modelInfo.selected);
  $("#engineName").textContent = offline ? offline.name : ENGINE_LABEL[t] ?? t;
  $("#engineTag").textContent = offlineMissing() ? "model indirilmedi" : t === "Offline" ? "bu bilgisayarda, internetsiz" : t === "OpenAiCompatible" ? "yerel" : "bulut";
}

// Ana sayfadaki kısayol düğmeleri ilgili sayfayı açar.
document.addEventListener("click", (e) => {
  const go = e.target.closest("[data-go]");
  if (!go) return;
  openPage(go.dataset.go);
  if (go.dataset.legal) openLegal(go.dataset.legal);   // onay kutusundaki bağlantı ilgili metnin sekmesini açar
});

function renderTranslate() {
  $$('input[name="engine"]').forEach((r) => (r.checked = r.value === settings.translator));
  $("#llmBaseUrl").value = settings.llmBaseUrl;
  $("#llmModel").value = settings.llmModel;
  $("#extraInstruction").value = settings.extraInstruction;
  $("#gameName").value = settings.gameName ?? "";
  $("#nameless").value = settings.namelessLines || "Auto";
  $("#claudeModel").value = settings.claudeModel ?? "";
  $("#geminiModel").value = settings.geminiModel ?? "";
  $("#offlineThreads").value = String(settings.offlineThreads ?? 4);
  updateExtraCount();
}

function renderKeys() {
  const box = $("#keys");
  box.innerHTML = "";
  for (const [name, label] of Object.entries(KEY_LABELS)) {
    const row = document.createElement("div");
    row.className = "key";
    const isSet = !!secretState[name];
    row.innerHTML = `
      <span></span>
      <input type="password" autocomplete="off" spellcheck="false">
      <span class="state"></span>
      <button class="ghost"></button>`;
    row.children[0].textContent = label;
    const input = row.children[1];
    input.setAttribute("aria-label", `${label} anahtarı`);
    input.placeholder = isSet ? "•••••••• (kayıtlı — değiştirmek için yaz)" : "Anahtarı yapıştır";
    const state = row.children[2];
    state.textContent = isSet ? "Kayıtlı" : "Yok";
    state.classList.toggle("set", isSet);
    const btn = row.children[3];
    btn.textContent = "Kaydet";
    btn.addEventListener("click", async () => {
      try {
        secretState = await call("secrets.set", { name, value: input.value });
        input.value = "";
        toast(secretState[name] ? `${label} anahtarı kaydedildi.` : `${label} anahtarı silindi.`);
        renderKeys();
        renderChecks();
      } catch (err) { toast(err.message, true); }
    });
    box.appendChild(row);
  }
}

function updateExtraCount() {
  $("#extraCount").textContent = `${$("#extraInstruction").value.length} / 1000`;
}
$("#extraInstruction").addEventListener("input", updateExtraCount);

$$("[data-preset=ollama], [data-preset=lmstudio]").forEach((b) =>
  b.addEventListener("click", () => {
    $("#llmBaseUrl").value = b.dataset.preset === "ollama"
      ? "http://127.0.0.1:11434/v1"
      : "http://localhost:1234/v1";
  }));

$("#saveTranslate").addEventListener("click", async () => {
  const engine = $('input[name="engine"]:checked')?.value ?? settings.translator;
  const next = { // yalnız bu formun alanları; öbür ayarların kendi istekleri var
    translator: engine,
    llmBaseUrl: $("#llmBaseUrl").value,
    llmModel: $("#llmModel").value,
    extraInstruction: $("#extraInstruction").value,
    gameName: $("#gameName").value,
    claudeModel: $("#claudeModel").value,
    geminiModel: $("#geminiModel").value,
  };
  try {
    settings = await call("settings.save", next);
    renderTranslate();
    renderLook();
    refreshLayout(); // oyun profili yüklenmiş olabilir (yerleşim/ölçek)
    renderGlossary(await call("glossary.get"));
    renderChecks();
    refreshGameBar();
    toast("Çeviri ayarları kaydedildi.");
  } catch (err) { toast(err.message, true); }
});

// --- Çevrimdışı model ---
$("#offlineOpen").addEventListener("click", () => showPart("translate", "modeller"));
// Birden çok model: OPUS-MT (hızlı, küçük), TranslateGemma 4B/12B (daha doğal, büyük). Biri seçilir, diğerleri durur.
let modelInfo = null;
/** Silme onayı: ad, boyut, kullanılıp kullanılmadığı. Esc, kapatma ve varsayılan düğme vazgeçer. */
function modelSilinsin(x, size) {
  const d = $("#delDialog");
  $("#delName").textContent = x.name;
  $("#delSize").textContent = size;
  $("#delUsed").hidden = !(settings?.translator === "Offline" && x.id === modelInfo.selected);
  d.returnValue = "";
  return new Promise((tamam) => {
    d.addEventListener("close", () => tamam(d.returnValue === "delete"), { once: true });
    d.showModal();
  });
}
function renderModel(m) {
  modelInfo = m;
  $("#informalChk").checked = !!m.informal;
  const sel = m.models.find((x) => x.id === m.selected);
  $("#offlineReady").hidden = !sel?.installed;
  $("#offlineSub").textContent = sel?.installed ? `${sel.name} · internetsiz, ücretsiz` : "Önce bir model indir";
  $("#offlineInfo").textContent = `Diskte ${m.freeGb} GB boş. Çeviri yalnız seçili modelle yapılır; model değiştirmek anında geçerli olur.`;
  $("#offlineErr").textContent = m.error || "";
  const list = $("#modelList");
  list.replaceChildren(...m.models.map((x) => {
    const row = document.createElement("div");
    row.className = "model" + (x.id === m.selected ? " sel" : "");
    const busy = m.downloading === x.id;
    const pct = busy && x.totalMb ? Math.min(100, Math.round((m.doneMb / x.totalMb) * 100)) : 0;
    const size = x.totalMb >= 1024 ? (x.totalMb / 1024).toFixed(1) + " GB" : x.totalMb + " MB";
    row.innerHTML = `
      <div class="m-head"><b></b><span class="pill ${x.installed ? "on" : ""}"></span></div>
      <small class="m-hint"></small>
      <small class="m-lic"></small>
      <div class="bar" ${busy ? "" : "hidden"}><span></span></div>
      <div class="row tight m-act"></div>`;
    row.querySelector(".bar span").style.width = pct + "%"; // CSP: satır içi style yasak, CSSOM serbest
    row.querySelector("b").textContent = x.name;
    row.querySelector(".pill").textContent = x.id === m.selected ? (x.installed ? "Kullanılıyor" : "Seçili, indirilmedi") : x.installed ? "Kurulu" : size;
    row.querySelector(".m-hint").textContent = busy && m.placing ? "Yerine konuyor. Windows yönetici izni isteyecek; büyük modelde birkaç dakika sürebilir." : busy ? `İndiriliyor: ${m.doneMb} / ${x.totalMb} MB (%${pct})` : x.hint;
    row.querySelector(".m-lic").textContent = "Lisans: " + x.license;
    const act = row.querySelector(".m-act");
    const btn = (label, fn, cls = "ghost small") => {
      const b = document.createElement("button");
      b.className = cls; b.textContent = label;
      b.addEventListener("click", async () => { try { renderModel(await fn()); } catch (err) { toast(err.message, true); } });
      act.append(b);
    };
    if (busy && m.placing) { /* yarıda kesilmez */ }
    else if (busy) btn("Durdur", () => call("model.cancel"));
    else if (!x.installed && !m.downloading) btn(x.waiting ? "Yeniden dene" : `İndir (${size})`, () => call("model.download", { id: x.id }));
    if (x.id !== m.selected) btn("Bunu kullan", () => call("model.select", { id: x.id }));
    if (x.installed) btn("Sil", async () => (await modelSilinsin(x, size)) ? call("model.delete", { id: x.id }) : modelInfo);
    return row;
  }));
  renderChecks();
}

on("model", renderModel);

// --- TV ---
function renderTv(t) {
  $("#tvOn").checked = t.on;
  $("#tvPill").textContent = t.running ? `Yayında · ${t.clients} bağlı` : "Kapalı";
  $("#tvPill").classList.toggle("live", t.running);
  $("#tvErr").textContent = t.error || "";
  $("#tvKey").textContent = t.key || "—";
  const ul = $("#tvUrls");
  ul.innerHTML = "";
  if (!t.urls.length) {
    const li = document.createElement("li");
    li.className = "muted";
    li.textContent = t.on ? "Yerel ağ adresi bulunamadı (Wi-Fi/Ethernet bağlı mı?)." : "Önce yayını aç.";
    ul.appendChild(li);
  }
  for (const u of t.urls) {
    const li = document.createElement("li");
    const code = document.createElement("code");
    code.textContent = u;
    li.appendChild(code);
    ul.appendChild(li);
  }
}

$("#tvOn").addEventListener("change", async (e) => {
  try { renderTv(await call("tv.set", { on: e.target.checked })); }
  catch (err) { toast(err.message, true); renderTv(await call("tv.info")); }
});

$("#tvRotate").addEventListener("click", async () => {
  try { renderTv(await call("tv.rotate")); toast("Yeni TV anahtarı üretildi; TV'deki adresi güncelle."); }
  catch (err) { toast(err.message, true); }
});

// --- Dublaj ---
// Ayarlar (ses/hız/perde, ses, cihaz, kuyruk, karakter sesleri) değişince hemen dub.config ile kaydedilir.
let dubOptions = null;
function fillSelect(sel, items, current, firstLabel) {
  sel.innerHTML = "";
  const first = document.createElement("option");
  first.value = "";
  first.textContent = firstLabel;
  sel.appendChild(first);
  for (const it of items) {
    const o = document.createElement("option");
    o.value = it.id;
    o.textContent = it.name;
    sel.appendChild(o);
  }
  sel.value = items.some((i) => i.id === current) ? current : "";
}

function dubShowValues() {
  $("#dubVolVal").textContent = $("#dubVol").value;
  $("#dubRateVal").textContent = Number($("#dubRate").value).toFixed(1);
  $("#dubPitchVal").textContent = Number($("#dubPitch").value).toFixed(1);
  $("#dubDuckVal").textContent = $("#dubDuckPct").value + "%";
}

function renderDub(d) {
  const o = d.options;
  dubOptions = o;
  $("#dubOn").checked = d.on;
  $("#dubOn").disabled = !d.available;
  $("#dubVoice").textContent = d.voice || "yok";
  $("#dubErr").textContent = d.reason || "";
  fillSelect($("#dubVoiceSel"), d.voices, o.voiceId, "İlk Türkçe ses");
  fillSelect($("#dubDevice"), d.devices, o.deviceId, "Sistem varsayılanı");
  $("#dubDevHint").textContent = d.deviceMissing ? "Kayıtlı çıkış cihazı bulunamadı; varsayılan cihaz kullanılıyor." : "";
  $("#dubVol").value = o.volume;
  $("#dubRate").value = o.rate;
  $("#dubPitch").value = o.pitch;
  $("#dubInterrupt").checked = o.interruptOnNew;
  $("#dubAlt").checked = o.autoAlternate;
  $("#dubAlt").disabled = d.turkishVoices < 2;
  $("#dubDuck").checked = !!o.duckGame;
  $("#dubDuckPct").value = o.duckPercent ?? 40;
  dubShowValues();
  const ul = $("#dubVoices");
  ul.innerHTML = "";
  for (const v of d.voices) {
    const li = document.createElement("li");
    li.textContent = v.name;
    ul.appendChild(li);
  }
  const box = $("#dubSpeakers");
  box.innerHTML = "";
  if (!d.speakers.length) box.innerHTML = '<p class="hint">Henüz konuşmacı yok; çeviriler geldikçe burada listelenir.</p>';
  for (const name of d.speakers) {
    const row = document.createElement("div");
    row.className = "row try";
    const label = document.createElement("span");
    label.textContent = name;
    label.translate = false;
    label.style.minWidth = "90px";
    const sel = document.createElement("select");
    sel.dataset.speaker = name;
    fillSelect(sel, d.voices, o.speakerVoices[name], "Varsayılan");
    sel.addEventListener("change", saveDub);
    row.append(label, sel);
    box.appendChild(row);
  }
}

function dubFromForm() {
  const speakerVoices = {};
  for (const sel of document.querySelectorAll("#dubSpeakers select")) if (sel.value) speakerVoices[sel.dataset.speaker] = sel.value;
  return {
    volume: Number($("#dubVol").value),
    rate: Number($("#dubRate").value),
    pitch: Number($("#dubPitch").value),
    voiceId: $("#dubVoiceSel").value,
    deviceId: $("#dubDevice").value,
    interruptOnNew: $("#dubInterrupt").checked,
    autoAlternate: $("#dubAlt").checked,
    duckGame: $("#dubDuck").checked,
    duckPercent: Number($("#dubDuckPct").value),
    speakerVoices,
  };
}

let dubTimer = null;
function saveDub() {
  dubShowValues();
  clearTimeout(dubTimer);
  dubTimer = setTimeout(async () => {
    try {
      const d = await call("dub.config", dubFromForm());
      dubOptions = d.options;
      $("#dubDevHint").textContent = d.deviceMissing ? "Kayıtlı çıkış cihazı bulunamadı; varsayılan cihaz kullanılıyor." : "";
    } catch (err) { toast(err.message, true); }
  }, 150);
}
for (const id of ["dubVoiceSel", "dubDevice", "dubVol", "dubRate", "dubPitch", "dubInterrupt", "dubAlt", "dubDuck", "dubDuckPct"]) {
  $("#" + id).addEventListener("input", saveDub);
  $("#" + id).addEventListener("change", saveDub);
}

$("#dubOn").addEventListener("change", async (e) => {
  try { renderDub(await call("dub.set", { on: e.target.checked })); }
  catch (err) { toast(err.message, true); e.target.checked = false; }
});

$("#dubTest").addEventListener("click", async () => {
  try {
    await call("dub.config", dubFromForm()); // deneme güncel ayarlarla çalsın
    renderDub(await call("dub.test", { text: $("#dubText").value }));
  } catch (err) { toast(err.message, true); }
});

// --- Sözlük ---
function glossaryRow(term = { source: "", target: "" }) {
  const row = document.createElement("div");
  row.className = "g-row";
  const src = document.createElement("input");
  src.placeholder = "İngilizce terim";
  src.maxLength = 80;
  src.spellcheck = false;
  src.value = term.source;
  const dst = document.createElement("input");
  dst.placeholder = "Türkçesi (boş = aynen kalsın)";
  dst.maxLength = 80;
  dst.spellcheck = false;
  dst.value = term.target;
  const del = document.createElement("button");
  del.className = "ghost small";
  del.textContent = "Sil";
  del.addEventListener("click", () => row.remove());
  row.append(src, dst, del);
  return row;
}

let glossaryShown = ""; // son çizilen hâl: formda kaydedilmemiş terim var mı
function renderGlossary(g) {
  $("#glossaryGame").textContent = g.game ? `— ${g.game}` : "— genel (oyun adı yok)";
  $("#glossaryGame").translate = !g.game;
  const box = $("#glossaryRows");
  box.innerHTML = "";
  for (const t of g.terms) box.appendChild(glossaryRow(t));
  if (!g.terms.length) box.appendChild(glossaryRow());
  glossaryShown = JSON.stringify(collectGlossary());
}

/** Sözlük formunu kayıtlı hâle getirir; oyun aynıysa kaydedilmemiş terimlere dokunmaz (force: her durumda). */
async function syncGlossary(force) {
  if (force || JSON.stringify(collectGlossary()) === glossaryShown) renderGlossary(await call("glossary.get"));
}

function collectGlossary() {
  return $$("#glossaryRows .g-row")
    .map((r) => ({ source: r.children[0].value.trim(), target: r.children[1].value.trim() }))
    .filter((t) => t.source);
}

$("#glossaryAdd").addEventListener("click", () => {
  const row = glossaryRow();
  $("#glossaryRows").appendChild(row);
  row.children[0].focus();
});

$("#glossarySave").addEventListener("click", async () => {
  try {
    renderGlossary(await call("glossary.save", { terms: collectGlossary() }));
    toast("Sözlük kaydedildi.");
  } catch (err) { toast(err.message, true); }
});

$("#glossaryExport").addEventListener("click", () => {
  const data = JSON.stringify({ version: 1, game: settings.gameName, terms: collectGlossary() }, null, 2);
  const a = document.createElement("a");
  a.href = URL.createObjectURL(new Blob([data], { type: "application/json" }));
  a.download = "alachemin-sozluk.json";
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
});

$("#glossaryImport").addEventListener("change", async (e) => {
  const file = e.target.files[0];
  e.target.value = "";
  if (!file) return;
  try {
    const data = JSON.parse(await file.text());
    const terms = (Array.isArray(data) ? data : data.terms ?? [])
      .filter((t) => t && typeof t.source === "string")
      .map((t) => ({ source: t.source, target: typeof t.target === "string" ? t.target : "" }));
    const merged = new Map(collectGlossary().map((t) => [t.source.toLowerCase(), t]));
    for (const t of terms) merged.set(t.source.toLowerCase(), t);
    renderGlossary({ game: settings.gameName, terms: [...merged.values()] });
    glossaryShown = "";
    toast(`${terms.length} terim eklendi; kaydetmeyi unutma.`);
  } catch { toast("Dosya okunamadı (JSON bekleniyor).", true); }
});

// --- Paylaşım dosyası (.alpack) ---
const SIG_TEXT = {
  Valid: (known) => known ? "✔ İmza geçerli, tanınan yayıncı." : "✔ İmza geçerli, yeni yayıncı (uygularsan güvenilenlere eklenir).",
  Missing: () => "⚠ İmzasız paket: kimin yaptığı bilinmiyor.",
  Invalid: () => "✖ İmza bozuk: paket değiştirilmiş. Uygulanamaz.",
};

$("#packExport").addEventListener("click", async () => {
  try {
    const r = await call("pack.export");
    if (r.path) toast("Paket kaydedildi.");
  } catch (err) { toast(err.message, true); }
});

$("#packOpen").addEventListener("click", async () => {
  try {
    const p = await call("pack.open");
    if (!p) return;
    $("#packName").textContent = p.name;
    $("#packGame").textContent = p.game;
    $("#packTerms").textContent = p.terms;
    const sig = $("#packSig");
    sig.textContent = SIG_TEXT[p.signature](p.known) + (p.fingerprint ? ` (${p.fingerprint})` : "");
    sig.className = p.signature === "Valid" ? "ok" : "err";
    $("#packArea").checked = false;
    $("#packArea").disabled = !p.hasArea;
    $("#packInstr").checked = false;
    $("#packInstr").disabled = !p.hasInstruction;
    $("#packLook").checked = !!p.hasLook;
    $("#packLook").disabled = !p.hasLook;
    $("#packApply").disabled = p.signature === "Invalid";
    $("#packPreview").hidden = false;
  } catch (err) { toast(err.message, true); }
});

$("#packCancel").addEventListener("click", () => { $("#packPreview").hidden = true; });

$("#packApply").addEventListener("click", async () => {
  try {
    const r = await call("pack.apply", { area: $("#packArea").checked, instruction: $("#packInstr").checked, look: $("#packLook").checked });
    settings = r.settings;
    renderTranslate();
    renderLook();
    refreshLayout();
    renderGlossary(r.glossary);
    renderChecks();
    $("#packPreview").hidden = true;
    toast("Paket uygulandı.");
  } catch (err) { toast(err.message, true); }
});

// --- Dene ---
$("#tryBtn").addEventListener("click", async () => {
  const out = $("#tryOut");
  out.classList.remove("err");
  out.textContent = "Çevriliyor…";
  $("#tryBtn").disabled = true;
  try {
    const r = await call("translate.test", { text: $("#tryText").value });
    out.replaceChildren(veri(`${r.text}  —  ${r.engine}, ${r.ms} ms`), r.terms ? `, sözlükten ${r.terms} terim` : "");
  } catch (err) {
    out.textContent = err.message;
    out.classList.add("err");
  } finally { $("#tryBtn").disabled = false; }
});

// --- Canlı oturum ---
let sessionRunning = false;
/** Canlı satır: kind "text" oyunun metnidir ve çevrilmez; "none", "wait", "busy", "error" arayüz yazısıdır. */
function setHeroLine(kind, text) {
  const line = $("#heroLine");
  line.dataset.kind = kind;
  line.translate = kind !== "text";
  line.textContent = text;
}

function renderSession(running) {
  sessionRunning = running;
  $("#startBtn span").textContent = running ? "Durdur" : "Başlat";
  document.querySelectorAll("#startBtn path, .js-start path").forEach((p) => p.setAttribute("d", running ? "M7 6h10v12H7z" : "m8 4 12 8-12 8z"));
  $("#startBtn").classList.toggle("danger", running);
  $("#heroState").textContent = running ? "Çeviriyor" : "Durdu";
  $("#heroState").classList.toggle("live", running);
  if (!running && $("#heroLine").dataset.kind === "wait") setHeroLine("none", "Henüz çeviri yok.");
  $("#statusDot").classList.toggle("live", running);
  $("#statusText").textContent = running ? "Çeviriyor" : "Kapalı";
  $("#statusBtn").classList.toggle("live", running);
  $("#statusGame").textContent = settings?.gameName || "";
  document.querySelectorAll(".js-start span").forEach((s) => (s.textContent = running ? "Durdur" : s.closest("#lgStart") ? "Devam et" : "Başlat"));
  document.querySelectorAll(".js-start").forEach((b) => b.classList.toggle("danger", running));
  const gs = document.getElementById("gpState"); if (gs) { gs.textContent = running ? "Çalışıyor" : "Durdu"; gs.classList.toggle("live", running); }
  renderLastGame();
}

function renderSubtitle(s) {
  queueMicrotask(() => { const l = document.getElementById("gpLine"); if (l) { l.translate = $("#heroLine").translate; l.textContent = $("#heroLine").textContent; } const m = document.getElementById("gpMeta"); if (m) m.textContent = $("#heroMeta").textContent; });
  if (!s || s.status === "Empty") {
    $("#heroSrc").textContent = "";
    $("#heroMeta").textContent = "";
    if (sessionRunning) setHeroLine("wait", "Altyazı bekleniyor…");
    $("#heroLine").classList.remove("err", "pending");
    return;
  }
  const who = s.speaker ? `${s.speaker}: ` : "";
  $("#heroSrc").textContent = who + s.source;
  const line = $("#heroLine");
  line.classList.toggle("err", s.status === "Failed");
  line.classList.toggle("pending", s.status === "Translating");
  if (s.status === "Failed") setHeroLine("error", s.error);
  else if (s.status === "Translating" && !s.target) setHeroLine("busy", "Çevriliyor…");
  else setHeroLine("text", who + s.target);
  $("#heroMeta").textContent = s.status === "Ready"
    ? `${s.engine} · ${s.fromCache ? "önbellekten" : s.milliseconds + " ms"}`
    : "";
}

on("subtitle", renderSubtitle);

function renderHotkeys(list) {
  const ul = $("#hotkeys");
  if (!ul) return;
  const rows = list ?? [];
  if (settings) settings.shortcuts = Object.fromEntries(rows.map((h) => [h.name, h.display]));
  if (capturing) return; // yakalama sırasında liste yeniden çizilmez
  ul.innerHTML = "";
  for (const h of rows) {
    const li = document.createElement("li");
    const btn = document.createElement("button");
    btn.className = "ghost small kbd-btn";
    btn.textContent = h.display || "Atanmadı";
    btn.title = "Değiştirmek için tıkla, sonra yeni tuşlara bas";
    btn.addEventListener("click", () => startCapture(h.name, btn));
    const s = document.createElement("span");
    s.textContent = h.ok ? h.label : `${h.label} — alınamadı (başka uygulama kullanıyor)`;
    li.classList.toggle("bad", !h.ok);
    li.append(btn, s);
    if (!h.isDefault) {
      const reset = document.createElement("button");
      reset.className = "quiet small";
      reset.textContent = "Varsayılan";
      reset.addEventListener("click", async () => {
        try { renderHotkeys(await call("hotkeys.reset", { action: h.name })); $("#hotkeyErr").textContent = ""; }
        catch (err) { $("#hotkeyErr").textContent = err.message; }
      });
      li.append(reset);
    }
    ul.appendChild(li);
  }
}

// Tuş yakalama: yakalarken C# tüm kısayolları geçici bırakır; basılan birleşim eylemi tetiklemesin.
let capturing = null;

async function startCapture(action, btn) {
  if (capturing) await endCapture();
  $("#hotkeyErr").textContent = "";
  try { await call("hotkeys.suspend", { on: true }); } catch { /* yakalama yine denenir */ }
  capturing = { action, btn };
  btn.textContent = "Tuşa bas… (Esc: vazgeç)";
  btn.classList.add("capturing");
}

async function endCapture() {
  if (!capturing) return;
  capturing = null;
  try { renderHotkeys(await call("hotkeys.suspend", { on: false })); } catch (err) { toast(err.message, true); }
}

/** KeyboardEvent → "Ctrl+Alt+T" tuş adı (fiziksel tuşa göre; yoksa null). */
function keyNameOf(e) {
  let m = /^Key([A-Z])$/.exec(e.code); if (m) return m[1];
  m = /^Digit(\d)$/.exec(e.code); if (m) return m[1];
  m = /^F(\d{1,2})$/.exec(e.code); if (m && Number(m[1]) <= 24) return "F" + m[1];
  const named = { Space: "Space", Enter: "Enter", Tab: "Tab", Backspace: "Backspace", Insert: "Insert", Delete: "Delete", Home: "Home", End: "End",
    PageUp: "PageUp", PageDown: "PageDown", ArrowLeft: "Left", ArrowRight: "Right", ArrowUp: "Up", ArrowDown: "Down" };
  return named[e.code] ?? null;
}

window.addEventListener("keydown", async (e) => {
  if (!capturing) return;
  e.preventDefault();
  e.stopPropagation();
  if (["Control", "Alt", "Shift", "Meta"].includes(e.key)) return; // yalnız değiştirici: birleşim bitmedi
  if (e.key === "Escape" && !e.ctrlKey && !e.altKey && !e.metaKey) { await endCapture(); return; }
  const key = keyNameOf(e);
  const mods = [e.ctrlKey && "Ctrl", e.altKey && "Alt", e.shiftKey && "Shift", e.metaKey && "Win"].filter(Boolean);
  const err = $("#hotkeyErr");
  if (!key) { err.textContent = "Bu tuş kısayol olamaz; harf, rakam, F tuşu ya da ok/Home/End gibi bir tuş seç."; return; }
  if (!mods.some((x) => x !== "Shift")) { err.textContent = "Ctrl, Alt ya da Win ile birlikte bas."; return; }
  const { action } = capturing;
  capturing = null;
  try { renderHotkeys(await call("hotkeys.set", { action, gesture: [...mods, key].join("+") })); err.textContent = ""; }
  catch (ex) { err.textContent = ex.message; renderHotkeys(await call("hotkeys.suspend", { on: false }).catch(() => [])); }
}, true);

$("#hotkeysReset").addEventListener("click", async () => {
  try { renderHotkeys(await call("hotkeys.reset", {})); $("#hotkeyErr").textContent = ""; }
  catch (err) { toast(err.message, true); }
});

let outputs = {}; // son çıkış durumu; düğmeler yazıya değil buna bakar
function renderOutputs(st) {
  outputs = st;
  $("#overlayOn").checked = !!st.overlay;
  $("#clickThroughOn").checked = !!st.clickThrough;
  $("#moveOverlayBtn span").textContent = st.editing ? "Konumlandırmayı bitir" : "Katmanı konumlandır";
  $("#streamOn").checked = !!st.streamWindow;
  $("#streamBg").value = st.streamBackground ?? "green";
  $("#trayOn").checked = !!st.minimizeToTray;
  if (settings) {
    settings.overlayClickThrough = !!st.clickThrough;
    settings.streamWindow = !!st.streamWindow;
    settings.streamBackground = st.streamBackground ?? settings.streamBackground;
    settings.minimizeToTray = !!st.minimizeToTray;
  }
  $("#pauseBtn").disabled = !st.running;
  $("#pauseBtn span").textContent = st.paused ? "Sürdür" : "Duraklat";
  $("#demoBtn").disabled = !!st.running && !st.demo;
  $("#demoBtn span").textContent = st.demo ? "Denemeyi durdur" : "Deneme modu";
  if (st.running && st.paused) $("#heroState").textContent = "Duraklatıldı";
  else if (st.running && st.demo) $("#heroState").textContent = "Deneme modu";
  renderHotkeys(st.hotkeys);
}

const TRANSLATE_FIELDS = ["translator", "llmBaseUrl", "llmModel", "extraInstruction", "gameName", "namelessLines", "claudeModel", "geminiModel", "offlineThreads"];
on("settings.changed", async (s) => {
  const old = settings;
  settings = s;
  refreshLayout();
  // Formlar yeni ayarı gösterir; yalnız yerleşim değiştiyse yazılmakta olan alanlara dokunulmaz.
  if (!old || TRANSLATE_FIELDS.some((k) => old[k] !== s[k])) renderTranslate();
  renderChecks();
  // Oyun değiştiyse eski oyunun terimleri formda kalmasın (Kaydet yeni oyuna yazar).
  try { await syncGlossary(old?.gameName !== s.gameName); } catch { /* bir sonraki açılışta yenilenir */ }
});

on("session", (st) => { renderSession(st.running); renderSubtitle(st.current); renderOutputs(st); });

function renderObs(o) {
  $("#obsOn").checked = o.on;
  $("#obsPort").value = o.port;
  $("#obsUrl").value = o.url;
  $("#obsPill").textContent = o.running ? `Açık · ${o.clients} bağlı` : "Kapalı";
  $("#obsPill").classList.toggle("live", o.running);
  $("#obsErr").textContent = o.error || "";
}

async function saveObs() {
  try { renderObs(await call("obs.set", { on: $("#obsOn").checked, port: Number($("#obsPort").value) })); }
  catch (err) { toast(err.message, true); renderObs(await call("obs.info")); }
}
$("#obsOn").addEventListener("change", saveObs);
$("#obsPort").addEventListener("change", saveObs);
$("#obsCopy").addEventListener("click", async () => {
  try { await navigator.clipboard.writeText($("#obsUrl").value); toast("OBS adresi kopyalandı."); }
  catch { $("#obsUrl").select(); toast("Kopyalanamadı; adresi elle seçip kopyala.", true); }
});
$("#obsRotate").addEventListener("click", async () => {
  try { renderObs(await call("obs.rotate")); toast("Yeni anahtar üretildi; OBS'taki adresi güncelle."); }
  catch (err) { toast(err.message, true); }
});

$("#overlayOn").addEventListener("change", async (e) => {
  try { renderOutputs(await call("overlay.set", { on: e.target.checked })); }
  catch (err) { toast(err.message, true); }
});

async function toggleSession() {
  const btns = [$("#startBtn"), ...document.querySelectorAll(".js-start")];
  btns.forEach((b) => (b.disabled = true));
  try {
    const r = await call(sessionRunning ? "session.stop" : "session.start");
    renderSession(r.running);
    renderSubtitle(r.current);
  } catch (err) { toast(err.message, true); }
  finally { btns.forEach((b) => (b.disabled = false)); }
}
$("#startBtn").addEventListener("click", toggleSession);
document.querySelectorAll(".js-start").forEach((b) => b.addEventListener("click", toggleSession));

$("#resetBtn").addEventListener("click", async () => {
  try { await call("session.reset"); toast("Bağlam ve önbellek sıfırlandı."); }
  catch (err) { toast(err.message, true); }
});

async function boot() {
  try {
    const info = await call("app.info");
    $("#aboutVersion").textContent = info.version;
    $("#dataFolder").textContent = info.dataFolder;
    settings = await call("settings.get");
    if (dilEsitle()) return;
    homePreview();
    renderView();
    renderLook();
    secretState = await call("secrets.status");
    renderTranslate();
    renderSpeed();
    renderKeys();
    renderChecks();
    refreshGameBar();
    refreshStats();
    const st = await call("session.state");
    renderSession(st.running);
    renderSubtitle(st.current);
    renderOutputs(st);
    renderObs(await call("obs.info"));
    renderGlossary(await call("glossary.get"));
    renderDub(await call("dub.info"));
    renderTv(await call("tv.info"));
    renderModel(await call("model.info"));
    $("#packMe").textContent = (await call("pack.me")).fingerprint;
    const sayfa = sessionStorage.getItem("sayfa"); // dil değişmeden önce açık olan sayfa
    sessionStorage.removeItem("sayfa");
    if (sayfa && currentPage === "home") openPage(sayfa);
  } catch (err) {
    toast(err.message, true);
  }
}

// --- Arayüz dili (TR | EN): üst çubukta ve Ayarlar → Uygulama'da. Oyun çevirisinin dili değildir. ---
// Seçim hem burada (localStorage) hem uygulama ayarında durur; tepsi ve katman yazıları da ona uyar.
for (const b of $$("[data-dil]")) {
  b.setAttribute("aria-pressed", String(b.dataset.dil === DIL));
  b.addEventListener("click", async () => {
    if (b.dataset.dil === DIL) return;
    sessionStorage.setItem("sayfa", currentPage); // ayar olayı (dilEsitle) sayfayı bizden önce yenileyebilir
    try {
      if (host) {
        await endCapture(); // yakalama sürüyorsa kısayollar bırakılmış kalmasın
        if (currentPage === "source") leaveSource();
        await call("ui.set", { language: b.dataset.dil });
      }
      dilSec(b.dataset.dil);
    } catch (err) { toast(err.message, true); }
  });
}
/** Uygulama ayarındaki dil (hesaptan da gelebilir) ekrandakinden farklıysa sayfayı o dille açar. */
function dilEsitle() {
  const d = settings?.uiLanguage === "en" ? "en" : "tr";
  if (d === DIL) return false;
  try { localStorage.setItem("dil", d); if (localStorage.getItem("dil") !== d) return false; } catch { return false; }
  location.reload();
  return true;
}
on("settings.changed", dilEsitle);

boot();

// "Sen" hitabı (TranslateGemma)
$("#informalChk").addEventListener("change", async (e) => {
  try { renderModel(await call("model.informal", { on: e.target.checked })); } catch (err) { toast(err.message, true); }
});

// Görünüm sayfası
for (const id of ["galleryStreet", "galleryDeck"]) {
  $("#" + id).addEventListener("click", (e) => {
    const card = e.target.closest(".theme-card");
    if (card) saveView({ theme: card.dataset.mode, accent: card.dataset.accent });
  });
}
$("#uiTheme").addEventListener("change", (e) => saveView({ theme: e.target.value }));
$("#uiDensity").addEventListener("change", (e) => saveView({ density: e.target.value }));

// --- Sağlık kartları (ana sayfa): görüntü sorunu, yeniden bağlanma, beklenmedik kapanma ---
let problemDismissed = ""; // kapatılan sorunun anahtarı; sorun değişince/geçince yeniden gösterilir

function renderHealth(h) {
  const card = $("#problemCard");
  const key = h && h.problem !== "None" ? h.problem : h && h.hint ? "Hint" : "";
  if (!key) { problemDismissed = ""; card.hidden = true; return; }
  if (key === problemDismissed) return;
  const reconnect = key === "Reconnect";
  $("#problemTitle").textContent = key === "Hint" ? "Altyazı görünmüyor" : "Görüntü gelmiyor";
  $("#problemSub").textContent = key === "Hint" ? "Uzun süredir altyazı okunmadı" : `${h.seconds} sn'dir kare alınmadı`;
  $("#problemText").textContent = key === "Hint"
    ? "Oyunda şu an altyazı olmayabilir. Altyazı varsa Ayarlar → Görüntü kaynağı'nda okunan alanı kontrol et."
    : reconnect
      ? "Kaynak pencere kapanmış, küçülmüş ya da yakalama durmuş olabilir. Yeniden bağlanmayı dene."
      : "Pencere kısa süreliğine görüntü vermiyor olabilir; sürerse yeniden bağlanmayı dene.";
  $("#problemReconnect").hidden = key === "Hint";
  card.dataset.key = key;
  card.hidden = false;
}

on("health", renderHealth);
on("source.recovered", (d) => toast(["Kaynak pencere yeniden bulundu: ", veri(d.title)]));

$("#problemClose").addEventListener("click", () => { problemDismissed = $("#problemCard").dataset.key; $("#problemCard").hidden = true; });
$("#problemReconnect").addEventListener("click", async () => {
  try { await call("health.reconnect"); $("#problemCard").hidden = true; toast("Yeniden bağlanıldı"); }
  catch (err) { toast(err.message, true); }
});
$("#crashClose").addEventListener("click", () => { $("#crashCard").hidden = true; });
$("#crashOpenLogs").addEventListener("click", () => call("logs.open").catch((err) => toast(err.message, true)));

(async () => {
  try {
    const st = await call("health.state");
    if (st.crashed) { $("#crashLogPath").textContent = st.logFolder; $("#crashCard").hidden = false; }
    renderHealth(st.health);
  } catch { /* köprü yoksa (tarayıcıda açıldıysa) kartlar gizli kalır */ }
})();

// --- Yazı stili ve görünme süresi (Altyazı ve çıkış) ---
// Değişiklik hemen kaydedilir (look.set yalnız bu iki alanı yazar); katman, OBS ve TV canlı güncellenir.
function lookFromForm() {
  return {
    style: {
      fontFamily: $("#lkFont").value,
      textColor: $("#lkColor").value.toUpperCase(),
      outline: $("#lkOutline").checked,
      outlineStrength: Number($("#lkOutlineK").value),
      box: $("#lkBox").checked,
      boxOpacity: Number($("#lkBoxA").value),
      maxLines: Number($("#lkLines").value),
      showSpeaker: $("#lkWho").checked,
      speakerColors: $("#lkWhoCol").checked,
      speakerInline: $("#lkWhoInline").checked,
      boxFullWidth: $("#lkBand").value === "band",
      frame: $("#lkBand").value === "frame",
      fixedSize: $("#lkFixed").checked,
      bold: $("#lkBold").checked,
      stackPrevious: $("#lkStack").checked,
      stackCount: Number($("#lkStackN").value),
    },
    timing: {
      minSeconds: Number($("#tmMin").value) || 0,
      maxSeconds: Number($("#tmMax").value) || 0,
      charsPerSecond: Number($("#tmCps").value) || 0,
      holdSeconds: Number($("#tmHold").value) || 0,
    },
  };
}

function paintLook(st) {
  const box = $("#lookBox"), line = $("#lookLine"), who = $("#lookWho");
  const k = st.outlineStrength;
  box.style.fontFamily = `"${st.fontFamily}", "Segoe UI", sans-serif`;
  box.style.background = st.box ? `rgba(11, 14, 22, ${st.boxOpacity / 100})` : "transparent";
  line.style.color = st.textColor;
  line.style.webkitLineClamp = String(st.maxLines);
  const r = (0.012 * k).toFixed(3) + "em";
  line.style.textShadow = st.outline
    ? [[r, "0"], ["-" + r, "0"], ["0", r], ["0", "-" + r]].map(([x, y]) => `${x} ${y} 0 #000`).concat(`0 0 ${(0.08 * k).toFixed(2)}em #000`).join(", ")
    : "none";
  who.hidden = !st.showSpeaker;
  line.style.fontWeight = st.bold ? "700" : "";
  box.classList.toggle("band", !!st.boxFullWidth);
  box.classList.toggle("frame", !!st.frame && !st.boxFullWidth);
  $("#lookOld").hidden = !st.stackPrevious;
  who.style.color = st.speakerColors ? "#FFD166" : "#7FD4E6";
  box.classList.toggle("inline-who", st.speakerInline !== false); // önizlemede örnek renk; gerçek renk ada göre seçilir
  $("#lkOutlineVal").textContent = st.outlineStrength;
  $("#lkBoxVal").textContent = st.boxOpacity + "%";
}

function renderLook() {
  if (!settings?.style) return;
  const st = settings.style, tm = settings.timing || {};
  $("#lkFont").value = st.fontFamily;
  $("#lkColor").value = st.textColor.toLowerCase();
  $("#lkOutline").checked = st.outline;
  $("#lkOutlineK").value = st.outlineStrength;
  $("#lkBox").checked = st.box;
  $("#lkBoxA").value = st.boxOpacity;
  $("#lkLines").value = st.maxLines;
  $("#lkWho").checked = st.showSpeaker;
  $("#lkWhoCol").checked = st.speakerColors;
  $("#lkWhoInline").checked = st.speakerInline !== false;
  $("#lkBand").value = st.boxFullWidth ? "band" : st.frame ? "frame" : "text";
  $("#lkFixed").checked = st.fixedSize !== false;
  $("#lkBold").checked = !!st.bold;
  $("#lkStack").checked = !!st.stackPrevious;
  $("#lkStackN").value = String(st.stackCount || 2);
  $("#tmMin").value = tm.minSeconds;
  $("#tmMax").value = tm.maxSeconds;
  $("#tmCps").value = tm.charsPerSecond;
  $("#tmHold").value = tm.holdSeconds;
  paintLook(st);
  $("#lkProfile").replaceChildren(...(settings.gameName
    ? ["Görünüm, yerleşim ve altyazı alanı ", veri(`"${settings.gameName}"`), " oyununun profilinde saklanır; Ayarlar → Çeviri ve sözlük'te oyun adını değiştirince o oyunun profili yüklenir."]
    : ["Oyun adı boş: bu ayarlar genel profildir. Ayarlar → Çeviri ve sözlük'e oyun adı yazarsan görünüm o oyuna özel saklanır."]));
}

let lookTimer = 0;
function saveLook() {
  const v = lookFromForm();
  paintLook(v.style);
  clearTimeout(lookTimer);
  lookTimer = setTimeout(async () => {
    try {
      const r = await call("look.set", v);
      settings.style = r.style;
      settings.timing = r.timing;
      for (const [id, val] of [["#tmMin", r.timing.minSeconds], ["#tmMax", r.timing.maxSeconds], ["#tmCps", r.timing.charsPerSecond], ["#tmHold", r.timing.holdSeconds]]) {
        if (document.activeElement !== $(id)) $(id).value = val; // sunucunun düzelttiği değeri göster
      }
    } catch (err) { toast(err.message, true); }
  }, 150);
}
for (const id of ["lkFont", "lkColor", "lkOutline", "lkOutlineK", "lkBox", "lkBoxA", "lkLines", "lkWho", "lkWhoCol", "lkWhoInline", "lkBand", "lkFixed", "lkBold", "lkStack", "lkStackN", "tmMin", "tmMax", "tmCps", "tmHold"]) {
  $("#" + id).addEventListener("input", saveLook);
  $("#" + id).addEventListener("change", saveLook);
}

// --- Altyazı alanı hazır ayarları (spec §5.2) ---
const AREA_PRESETS = {
  bottom: { left: 0.05, top: 0.70, right: 0.95, bottom: 0.95 },
  top: { left: 0.05, top: 0.03, right: 0.95, bottom: 0.25 },
  full: { left: 0.02, top: 0.02, right: 0.98, bottom: 0.98 },
};
let lastCustomArea = null; // sürükleyerek seçilen son alan ("Özel" düğmesi bunu geri getirir)
try { lastCustomArea = JSON.parse(localStorage.getItem("alachemin.customArea") || "null"); } catch { /* yok say */ }
window.addEventListener("mouseup", () => {
  // Sürükleme bitince (area.set tamamlandığında) ayardaki alan özel alan sayılır; hazır ayarlardan biriyse sayılmaz.
  setTimeout(() => {
    const a = settings?.subtitleArea;
    if (!a || Object.values(AREA_PRESETS).some((p) => Math.abs(p.left - a.left) + Math.abs(p.top - a.top) + Math.abs(p.right - a.right) + Math.abs(p.bottom - a.bottom) < 0.002)) return;
    lastCustomArea = { left: a.left, top: a.top, right: a.right, bottom: a.bottom };
    try { localStorage.setItem("alachemin.customArea", JSON.stringify(lastCustomArea)); } catch { /* önemsiz */ }
  }, 400);
});
$("#areaPresets").addEventListener("click", async (e) => {
  const b = e.target.closest("button[data-preset]");
  if (!b) return;
  const area = b.dataset.preset === "custom" ? lastCustomArea : AREA_PRESETS[b.dataset.preset];
  if (!area) { toast("Önce önizlemede fareyle bir alan sürükle.", true); return; }
  try {
    settings = await call("area.set", area);
    drawArea(); refreshLayout(); renderChecks();
    toast("Altyazı alanı kaydedildi.");
  } catch (err) { toast(err.message, true); }
});

// --- Geçmiş sayfası (spec §5.11) ---
let history = [];
const pad2 = (n) => String(n).padStart(2, "0");
function histTime(iso) { const d = new Date(iso); return `${pad2(d.getHours())}:${pad2(d.getMinutes())}:${pad2(d.getSeconds())}`; }
function renderHistory() {
  const q = $("#histSearch").value.trim().toLocaleLowerCase("tr");
  fillHistSources();
  const src = $("#histSource").value;
  let rows = src ? history.filter((h) => h.origin === src) : history;
  if (q) rows = rows.filter((h) => `${h.speaker || ""} ${h.source} ${h.target}`.toLocaleLowerCase("tr").includes(q));
  const list = $("#histList");
  list.textContent = "";
  rows.forEach((h) => {
    const row = document.createElement("div"); row.className = "hist-row";
    const t = document.createElement("span"); t.className = "hist-time"; t.textContent = histTime(h.time);
    const body = document.createElement("div");
    const tr = document.createElement("div"); tr.className = "hist-tr"; tr.translate = false;
    tr.textContent = (h.speaker ? h.speaker + ": " : "") + h.target;
    const src = document.createElement("div"); src.className = "hist-src"; src.translate = false; src.textContent = h.source;
    const meta = document.createElement("div"); meta.className = "hist-meta";
    for (const text of [h.engine, h.milliseconds ? h.milliseconds + " ms" : ""]) {
      if (!text) continue;
      const tag = document.createElement("span"); tag.className = "tag"; tag.textContent = text; meta.append(tag);
    }
    body.append(tr, src, meta);
    const copy = document.createElement("button"); copy.className = "secondary small"; copy.textContent = "Kopyala";
    copy.addEventListener("click", async () => {
      try { await navigator.clipboard.writeText(h.target); toast("Satır kopyalandı."); } catch { toast("Kopyalanamadı.", true); }
    });
    row.append(t, body, copy);
    list.append(row);
  });
  $("#histCount").textContent = q || src ? `${rows.length} / ${history.length} satır` : `${history.length} satır`;
  $("#histEmpty").hidden = rows.length > 0;
  $("#histEmpty").textContent = history.length ? "Aramayla eşleşen satır yok." : "Henüz gösterilen satır yok.";
}
/** Süzgeç listesi: geçmişte bulunan kaynaklar (kalıp, önbellek, motor adları); seçili olan yoksa "Tümü"ne döner. */
function fillHistSources() {
  const sel = $("#histSource"), cur = sel.value;
  const names = [...new Set(history.map((h) => h.origin))].sort((a, b) => a.localeCompare(b, "tr"));
  if (sel.options.length - 1 === names.length && names.every((n, i) => sel.options[i + 1].value === n)) return;
  sel.replaceChildren(new Option("Tüm kaynaklar", ""), ...names.map((n) => new Option(n, n)));
  sel.value = names.includes(cur) ? cur : "";
}
async function loadHistory() { try { history = await call("history.get"); renderHistory(); } catch (err) { toast(err.message, true); } }
$("#histSearch").addEventListener("input", renderHistory);
$("#histSource").addEventListener("change", renderHistory);
$("#histClear").addEventListener("click", async () => {
  if (!history.length || !sor("Geçmişteki tüm satırlar silinsin mi?")) return;
  try { await call("history.clear"); history = []; renderHistory(); } catch (err) { toast(err.message, true); }
});
$("#histExport").addEventListener("click", async () => {
  try { const r = await call("history.export"); if (r?.path) toast("Geçmiş kaydedildi."); } catch (err) { toast(err.message, true); }
});
on("history.added", (e) => { history = [e, ...history].slice(0, 200); if (currentPage === "history") renderHistory(); if (currentPage === "game") renderGameHistory(); });
function renderGameHistory() {
  const box = document.getElementById("gpHistory");
  if (!box) return;
  box.replaceChildren();
  for (const h of history.slice(0, 8)) {
    const row = document.createElement("div");
    row.className = "gp-hist-row";
    row.translate = false;
    const src = document.createElement("small"); src.className = "muted"; src.textContent = (h.speaker ? h.speaker + ": " : "") + h.source;
    const tr = document.createElement("span"); tr.textContent = h.target;
    row.append(tr, src);
    box.append(row);
  }
  if (!box.children.length) box.textContent = "Henüz çeviri yok.";
}
loadHistory();

// --- Konumlandırma, tıklama geçirgenliği, duraklatma, deneme, yayın penceresi, tepsi ---
$("#clickThroughOn").addEventListener("change", async (e) => {
  try { renderOutputs(await call("overlay.clickthrough", { on: e.target.checked })); }
  catch (err) { toast(err.message, true); }
});

$("#moveOverlayBtn").addEventListener("click", async () => {
  try {
    renderOutputs(await call("overlay.edit", { on: !outputs.editing }));
  } catch (err) { toast(err.message, true); }
});

$("#pauseBtn").addEventListener("click", async () => {
  try { renderOutputs(await call("session.pause", { on: !outputs.paused })); }
  catch (err) { toast(err.message, true); }
});

$("#demoBtn").addEventListener("click", async () => {
  try {
    const st = await call(outputs.demo ? "session.stop" : "demo.start");
    renderSession(st.running);
    renderSubtitle(st.current);
    renderOutputs(st);
  } catch (err) { toast(err.message, true); }
});

async function saveStream() {
  try { renderOutputs(await call("stream.set", { on: $("#streamOn").checked, background: $("#streamBg").value })); }
  catch (err) { toast(err.message, true); }
}
$("#streamOn").addEventListener("change", saveStream);
$("#streamBg").addEventListener("change", saveStream);

$("#trayOn").addEventListener("change", async (e) => {
  try { renderOutputs(await call("tray.set", { on: e.target.checked })); }
  catch (err) { toast(err.message, true); }
});

// --- WP-I: çeviri hızı, çevrimdışı iş parçacığı, sayaçlar, oyun tahmini, günlük, QR, güvenlik duvarı ---

// Çeviri hızı: üç hazır mod ve "Gelişmiş" sürgüler. Mod seçilince sürgüler o modun sayılarını gösterir (sunucu döner);
// sürgü oynatılınca custom=true olur ve sürgü değerleri kullanılır.
const SPEED_DESC = {
  fast: "Hızlı: ilk okumada çevirir, yarım okumada hata riski taşır",
  balanced: "Dengeli: iki okuma, kısa bekleme",
  accurate: "Doğru: cümle bitene kadar yarım saniyeye dek bekler",
};
function renderSpeed() {
  const sp = settings?.speed;
  if (!sp) return;
  $$('input[name="speed"]').forEach((r) => (r.checked = !sp.custom && r.value === sp.mode));
  $("#spReads").value = sp.stableReads;
  $("#spGarbled").value = sp.garbledSeconds;
  $("#spIncomplete").value = sp.incompleteSeconds;
  $("#spJoin").value = sp.joinSeconds;
  $("#speedDesc").textContent = sp.custom ? "Özel sayılar (Gelişmiş)" : SPEED_DESC[sp.mode] ?? "";
  speedShowValues();
  if (sp.custom) $("#speedAdv").open = true;
}
function speedShowValues() {
  $("#spReadsVal").textContent = $("#spReads").value;
  $("#spGarbledVal").textContent = Number($("#spGarbled").value).toFixed(1);
  $("#spIncompleteVal").textContent = Number($("#spIncomplete").value).toFixed(1);
  $("#spJoinVal").textContent = $("#spJoin").value;
}
async function saveSpeed(payload) {
  try { settings.speed = await call("speed.set", payload); renderSpeed(); }
  catch (err) { toast(err.message, true); }
}
$("#speedChoices").addEventListener("change", (e) => {
  if (e.target.name === "speed") saveSpeed({ mode: e.target.value, custom: false });
});
let speedTimer = 0;
for (const id of ["spReads", "spGarbled", "spIncomplete", "spJoin"]) {
  $("#" + id).addEventListener("input", () => {
    speedShowValues();
    clearTimeout(speedTimer);
    speedTimer = setTimeout(() => saveSpeed({
      mode: settings?.speed?.mode ?? "balanced", custom: true,
      stableReads: Number($("#spReads").value), garbledSeconds: Number($("#spGarbled").value),
      incompleteSeconds: Number($("#spIncomplete").value), joinSeconds: Number($("#spJoin").value),
    }), 200);
  });
}

$("#offlineThreads").addEventListener("change", async (e) => {
  try { const r = await call("threads.set", { value: Number(e.target.value) }); settings.offlineThreads = r.value; toast(`CPU iş parçacığı: ${r.value}`); }
  catch (err) { toast(err.message, true); }
});

// Ana sayfa sayaçları: satır çevrilince olayla, ana sayfadayken 3 sn'de bir (satır/dk zamanla düşer).
function renderStats(s) {
  $("#stLpm").textContent = s.lines ? s.linesPerMinute.toLocaleString(SAYI, { maximumFractionDigits: 1 }) : "—";
  $("#stAvg").textContent = s.averageMs ? s.averageMs + " ms" : "—";
  $("#stCache").textContent = s.lines ? (DIL === "en" ? s.cacheHitPercent + "%" : "%" + s.cacheHitPercent) : "—";
}
async function refreshStats() { try { renderStats(await call("stats.get")); } catch { /* köprü yok */ } }
on("stats", renderStats);
setInterval(() => {
  if (currentPage !== "home" || document.hidden) return;
  refreshStats();
  if ($("#homeView").hidden) call("preview.set", { on: true, again: true }).catch(() => {}); // oyun sonradan açıldıysa görüntüsü gelsin
}, 3000);

// Oyun adı tahmini: yalnız öneri; Kaydet'e basılmadıkça hiçbir şey yazılmaz.
let gameHidden = false;
async function refreshGameBar() {
  try {
    const g = await call("game.guess");
    $("#gameGuess").textContent = g.suggestion || "";
    // Otomatik tanıma açıksa soru sorulmaz; oyun kendiliğinden seçilir.
    $("#gameBar").hidden = !g.suggestion || gameHidden || settings?.autoGame !== false
      || (g.suggestion || "").toLowerCase() === (settings?.gameName || "").toLowerCase();
  } catch { $("#gameBar").hidden = true; }
}
$("#gameSave").addEventListener("click", async () => {
  try {
    const r = await call("game.set", { name: $("#gameGuess").textContent });
    settings = r.settings;
    renderTranslate(); renderLook(); refreshLayout(); renderGlossary(r.glossary);
    $("#gameBar").hidden = true;
    toast("Oyun adı kaydedildi.");
  } catch (err) { toast(err.message, true); }
});
$("#gameChange").addEventListener("click", () => {
  $("#gameName").value = $("#gameGuess").textContent;
  openPage("translate");
  showPart("translate", "motor");
  $("#gameName").focus();
});
$("#gameHide").addEventListener("click", () => { gameHidden = true; $("#gameBar").hidden = true; });

// Günlüğü kopyala (Hakkında + çökme kartı)
document.addEventListener("click", async (e) => {
  if (!e.target.closest("[data-copylog]")) return;
  try { const r = await call("log.copy"); toast(`Günlüğün son ${r.lines} satırı kopyalandı (anahtarlar maskeli).`); }
  catch (err) { toast(err.message, true); }
});

// QR: adres anahtar içerir; yalnız "QR göster"e basılınca üretilir, tekrar basınca gizlenir ve içerik silinir.
async function toggleQr(btn, box, getUrl) {
  if (!box.hidden) { hideQr(btn, box); return; }
  const url = getUrl();
  if (!url) { toast("Önce yayını aç; gösterilecek adres yok.", true); return; }
  try {
    const r = await call("qr.make", { text: url });
    box.innerHTML = r.svg; // svg C#'ta yalnız sayılardan üretilir, adres metni içermez
    box.hidden = false;
    btn.textContent = "QR'ı gizle";
  } catch (err) { toast(err.message, true); }
}
function hideQr(btn, box) { box.hidden = true; box.textContent = ""; btn.textContent = "QR göster"; }
$("#tvQrBtn").addEventListener("click", () => toggleQr($("#tvQrBtn"), $("#tvQr"), () => document.querySelector("#tvUrls code")?.textContent));
$("#obsQrBtn").addEventListener("click", () => toggleQr($("#obsQrBtn"), $("#obsQr"), () => $("#obsUrl").value));
// Adres ya da anahtar değişince açık QR eskimesin: gizlenir (yeniden istenir).
$("#tvRotate").addEventListener("click", () => hideQr($("#tvQrBtn"), $("#tvQr")));
$("#tvOn").addEventListener("change", () => hideQr($("#tvQrBtn"), $("#tvQr")));
$("#obsRotate").addEventListener("click", () => hideQr($("#obsQrBtn"), $("#obsQr")));
$("#obsPort").addEventListener("change", () => hideQr($("#obsQrBtn"), $("#obsQr")));
$("#obsOn").addEventListener("change", () => hideQr($("#obsQrBtn"), $("#obsQr")));

// Güvenlik duvarı: yalnız düğmeye basılınca ve onaydan sonra.
$("#fwBtn").addEventListener("click", async () => {
  if (!sor("Windows Güvenlik Duvarı'na, bu uygulamanın portu için yalnız ÖZEL ağda gelen bağlantıya izin veren bir kural eklenecek.\n\nWindows yönetici onayı isteyecek. Devam edilsin mi?")) return;
  $("#fwBtn").disabled = true;
  $("#fwMsg").textContent = "Yönetici onayı bekleniyor…";
  try { const r = await call("firewall.add"); $("#fwMsg").textContent = r.message; toast(r.message, !r.ok); }
  catch (err) { $("#fwMsg").textContent = err.message; toast(err.message, true); }
  finally { $("#fwBtn").disabled = false; }
});

// --- Ek alanlar ve tek seferlik çeviri (WP-H) ---
let regionDraw = -1; // >= 0: önizlemede sürüklenen alan bu ek alanın alanı olur (ana alan değil)
const regionList = () => settings?.extraRegions ?? [];

async function saveRegions(list) {
  try {
    settings = await call("regions.set", { regions: list });
    renderRegions();
  } catch (err) { toast(err.message, true); }
}

function drawRegionBoxes(drag) {
  const prev = $("#preview");
  prev.querySelectorAll(".xarea").forEach((n) => n.remove());
  if (!prev.classList.contains("has")) return;
  const b = imageBox();
  regionList().forEach((r, i) => {
    const a = drag && i === regionDraw ? drag : r.area;
    const d = document.createElement("div");
    d.className = "xarea" + (drag && i === regionDraw ? " drawing" : "");
    d.style.left = `${b.x + a.left * b.w}px`;
    d.style.top = `${b.y + a.top * b.h}px`;
    d.style.width = `${(a.right - a.left) * b.w}px`;
    d.style.height = `${(a.bottom - a.top) * b.h}px`;
    const s = document.createElement("span");
    s.translate = false;
    s.textContent = `${i + 1} · ${r.name}`;
    d.appendChild(s);
    prev.appendChild(d);
  });
}

function renderRegions() {
  const ul = $("#regionList");
  if (!ul) return;
  ul.innerHTML = "";
  const list = regionList();
  if (!list.length) ul.innerHTML = '<li class="empty">Henüz ek alan yok.</li>';
  list.forEach((r, i) => {
    const li = document.createElement("li");
    const num = document.createElement("b");
    num.textContent = `${i + 1}`;
    const name = document.createElement("input");
    name.type = "text"; name.maxLength = 24; name.value = r.name; name.setAttribute("aria-label", "Alan adı");
    name.addEventListener("change", () => { const l = structuredClone(regionList()); l[i].name = name.value; saveRegions(l); });
    const mode = document.createElement("select");
    mode.setAttribute("aria-label", "Okuma biçimi");
    for (const [v, t] of [["Hotkey", "Kısayolla"], ["Continuous", "Sürekli"]]) {
      const o = document.createElement("option");
      o.value = v; o.textContent = t; mode.appendChild(o);
    }
    mode.value = r.mode;
    mode.addEventListener("change", () => { const l = structuredClone(regionList()); l[i].mode = mode.value; saveRegions(l); });
    const draw = document.createElement("button");
    draw.className = "secondary small";
    draw.textContent = regionDraw === i ? "Önizlemede sürükle…" : "Alanı çiz";
    draw.addEventListener("click", () => {
      if (!$("#preview").classList.contains("has")) { toast("Önce soldan bir pencere seç; önizleme açılınca alanı çizebilirsin.", true); return; }
      regionDraw = regionDraw === i ? -1 : i;
      renderRegions();
    });
    const test = document.createElement("button");
    test.className = "ghost small";
    test.textContent = "Şimdi çevir";
    test.addEventListener("click", () => call("quick.area", { index: i }).catch((err) => toast(err.message, true)));
    const del = document.createElement("button");
    del.className = "quiet small";
    del.textContent = "Sil";
    del.addEventListener("click", () => { if (regionDraw >= 0) regionDraw = -1; saveRegions(regionList().filter((_, k) => k !== i)); });
    const note = document.createElement("span");
    note.className = "kbd-note";
    const key = settings?.shortcuts?.[`area${i + 1}`];
    note.textContent = key ? `Kısayol: ${key}` : "";
    li.append(num, name, mode, draw, test, del, note);
    ul.appendChild(li);
  });
  $("#regionAdd").disabled = list.length >= 3;
  drawRegionBoxes();
}

$("#regionAdd").addEventListener("click", async () => {
  const list = structuredClone(regionList());
  if (list.length >= 3) { toast("En çok 3 ek alan olabilir.", true); return; }
  list.push({ name: `Ek alan ${list.length + 1}`, area: { left: 0.60, top: 0.05, right: 0.95, bottom: 0.25 }, mode: "Hotkey" });
  regionDraw = list.length - 1; // hemen önizlemede çizdir
  await saveRegions(list);
  toast("Önizlemede alanı fareyle sürükle.");
});

// Önizlemede sürükleme: ek alan çizim kipindeyse ana alanı değil o alanı yazar (capture aşamasında ana işleyiciden önce çalışır).
$("#preview").addEventListener("mousedown", (e) => {
  if (regionDraw < 0 || !$("#preview").classList.contains("has") || e.button !== 0) return;
  e.stopImmediatePropagation();
  e.preventDefault();
  const start = toNorm(e);
  const rect = (ev) => {
    const p = toNorm(ev);
    return { left: Math.min(start.x, p.x), right: Math.max(start.x, p.x), top: Math.min(start.y, p.y), bottom: Math.max(start.y, p.y) };
  };
  const move = (ev) => drawRegionBoxes(rect(ev));
  const up = async (ev) => {
    window.removeEventListener("mousemove", move);
    window.removeEventListener("mouseup", up, true);
    const r = rect(ev);
    const idx = regionDraw;
    regionDraw = -1;
    if (r.right - r.left < 0.02 || r.bottom - r.top < 0.02) { renderRegions(); return; }
    const l = structuredClone(regionList());
    if (!l[idx]) { renderRegions(); return; }
    l[idx].area = r;
    await saveRegions(l);
    toast("Ek alan kaydedildi.");
  };
  window.addEventListener("mousemove", move);
  window.addEventListener("mouseup", up, true);
}, true);
// Ana alan mouseup işleyicisi, ek alan çizerken tetiklenmesin: dragStart null kaldığı için zaten çıkar.

$("#quickScreen").addEventListener("click", () => call("quick.screen").catch((err) => toast(err.message, true)));
$("#quickFree").addEventListener("click", () => call("quick.free").catch((err) => toast(err.message, true)));
on("quick.error", (msg) => toast(msg, true));
on("settings.changed", () => renderRegions());

// --- Kütüphane: hazır sözlükler + oyun profilleri ---
const PLACEMENT_LABEL = { Above: "üstte", Cover: "üstüne", Bottom: "altta", Top: "en üstte", Custom: "özel yer" };
async function loadLibrary() {
  $("#libAuto").checked = settings?.autoGame !== false;
  try { renderLibrary(await call("library.list")); } catch (err) { toast(err.message, true); }
}
function libCard(title, lines, tagText, tagLive) {
  const card = document.createElement("div");
  card.className = "lib-card" + (tagLive ? " active" : "");
  const head = document.createElement("div");
  head.className = "lib-head";
  const b = document.createElement("b");
  b.textContent = title;
  b.translate = false;
  head.append(b);
  if (tagText) { const t = document.createElement("span"); t.className = "tag" + (tagLive ? " live" : ""); t.textContent = tagText; head.append(t); }
  card.append(head);
  for (const l of lines) { const p = document.createElement("p"); p.className = "muted"; p.append(...[l].flat()); card.append(p); }
  const bar = document.createElement("div");
  bar.className = "toolbar";
  card.append(bar);
  return { card, bar };
}
// Oyun kapağı: adından üretilen renk ve baş harf (gerçek kapak görseli kullanılmaz).
function kapak(name) {
  const k = document.createElement("div");
  k.className = "kapak";
  k.setAttribute("aria-hidden", "true");
  k.dataset.harf = (name.trim()[0] || "?").toLocaleUpperCase("tr");
  k.style.setProperty("--h", [...name].reduce((h, c) => (h * 31 + c.codePointAt(0)) % 360, 7));
  return k;
}
function libButton(bar, text, cls, fn) {
  const x = document.createElement("button");
  x.className = cls + " small";
  x.textContent = text;
  x.addEventListener("click", async () => { x.disabled = true; try { await fn(); } catch (err) { toast(err.message, true); } finally { x.disabled = false; } });
  bar.append(x);
}
async function afterLibrary(r, restored = false) {
  const game = settings?.gameName;
  if (r.settings) { settings = r.settings; renderTranslate(); renderLook(); refreshLayout(); renderChecks(); }
  if (r.glossary) renderGlossary(r.glossary);
  else if (r.settings) await syncGlossary(restored || r.settings.gameName !== game);
  if (r.library) renderLibrary(r.library);
}
let libraryCache = null;
function lookSummary(g) {
  return [PLACEMENT_LABEL[g.placement] || g.placement, `ölçek %${g.scale}`, g.frame ? "sabit çerçeve" : null, g.fixedSize ? "sabit boy" : null, g.regions ? `${g.regions} ek alan` : null].filter(Boolean).join(" · ");
}
// Oyuna geç (gerekirse) — bütün ayarlar etkin oyuna yazıldığı için oyun sayfası etkin oyunu gösterir.
async function useGame(name) {
  if ((settings.gameName || "").toLowerCase() === name.toLowerCase()) return;
  const r = await call("game.set", { name });
  await afterLibrary({ ...r, library: await call("library.list") });
}
function renderLibrary(lib) {
  libraryCache = lib;
  const gs = $("#libGames");
  gs.replaceChildren();
  for (const g of lib.items) {
    const { card, bar } = libCard(g.name, [`Sözlük: ${g.terms} terim`, lookSummary(g)], g.active ? (sessionRunning ? "Çalışıyor" : "Son oyun") : "", g.active);
    card.classList.add("game-card");
    card.prepend(kapak(g.name));
    libButton(bar, g.active && sessionRunning ? "Durdur" : "Başlat", "primary", async () => { await useGame(g.name); await toggleSession(); renderLibrary(await call("library.list")); });
    libButton(bar, "Aç", "secondary", async () => { await useGame(g.name); openPage("game"); });
    libButton(bar, "Sil", "quiet", async () => {
      if (!sor(`"${g.name}" kütüphaneden silinsin mi? Görünüm profili silinir; sözlük dosyası diskte kalır.`)) return;
      await afterLibrary(await call("library.delete", { key: g.key }));
    });
    gs.append(card);
  }
  gs.classList.toggle("bos", !gs.children.length);
  gs.dataset.g = "oyun";
  if (!gs.children.length) gs.textContent = "Henüz oyun yok. Oyun adı yazıp ekle ya da Ayarlar → Çeviri ve sözlük'ten hazır sözlük kur.";
  renderBuiltin(lib.builtin || []);
  renderLastGame();
}
function renderBuiltin(list) {
  const bi = $("#libBuiltin");
  bi.replaceChildren();
  for (const g of list) {
    const full = g.installed >= g.terms;
    const { card, bar } = libCard(g.name, [g.description, [`${g.terms} terim · sürüm ${g.version} · `, "oyun: ", veri(g.game)], "Kaynak: " + (g.origin || "Uygulama")].filter(Boolean), full ? "Kurulu" : g.installed > 0 ? `${g.installed}/${g.terms}` : "Kurulu değil", full);
    libButton(bar, full ? "Bu oyuna geç" : g.installed > 0 ? "Güncelle" : "Kur", "primary", async () => {
      const r = await call("library.install", { id: g.id });
      toast([r.added > 0 ? `${r.added} terim eklendi; oyun: ` : "Sözlük güncel; oyun: ", veri(r.settings.gameName + ".")]);
      await afterLibrary(r);
      if (currentPage === "glossaries") loadGlossaries();
    });
    if (!g.user) card.querySelector("b").translate = true; // uygulamayla gelen sözlüğün adı arayüz yazısıdır
    if (g.user) libButton(bar, "Kaldır", "quiet", async () => {
      if (!sor(`"${g.name}" kütüphanesi kaldırılsın mı? Kurulmuş terimler oyunun sözlüğünde kalır.`)) return;
      const r = await call("library.remove", { id: g.id }); renderBuiltin(r.library.builtin || []);
    });
    bi.append(card);
  }
  if (!bi.children.length) bi.textContent = "Hazır sözlük yok.";
}
// Ana sayfa: son (etkin) oyun kartı.
function renderLastGame() {
  const name = settings?.gameName || "";
  const item = libraryCache?.items?.find((i) => i.active);
  $("#lgName").translate = !name;
  $("#lgName").textContent = name || "Henüz oyun seçilmedi";
  $("#statusGame").textContent = name;
  $("#lgSub").translate = !settings?.sourceWindowTitle;
  $("#lgSub").textContent = "· " + (settings?.sourceWindowTitle || (name ? "Görüntü kaynağı seçilmedi" : "Kütüphaneden bir oyun seç ya da ekle"));
  $("#lgChange").textContent = name ? "Oyunu değiştir" : "Oyun seç";
  $("#lgOpen span").textContent = "Oyunun sözlüğü" + (item ? ` · ${item.terms}` : "");
  $("#lgOpen").hidden = !name;
  $("#lgStart").hidden = !name;
  $("#startBtn").hidden = !!name;
}
// Oyun sayfası: etkin oyunun durumu, ayar özeti ve sözlüğü.
function renderGamePage() {
  const name = settings?.gameName || "";
  $("#gpName").translate = !name;
  $("#gpName").textContent = name || "Genel profil";
  const item = libraryCache?.items?.find((i) => i.active);
  $("#gpLook").textContent = item ? "Görünüm: " + lookSummary(item) + `. Sözlük: ${item.terms} terim.` : "Görünüm ve sözlük bu oyun için saklanır.";
  renderSession(sessionRunning);
  call("library.list").then((l) => { libraryCache = l; const it = l.items.find((i) => i.active); if (it) $("#gpLook").textContent = "Görünüm: " + lookSummary(it) + `. Sözlük: ${it.terms} terim.`; }).catch(() => {});
}
$("#gpBack").addEventListener("click", () => openPage("library"));
$("#lgOpen").addEventListener("click", () => openPage("game"));
// Ayarlar → Sözlükler: hazır sözlükler + tüm oyunların terimleri (salt okunur, aranabilir).
let allGlossaries = [];
async function loadGlossaries() {
  try {
    const [lib, all] = await Promise.all([call("library.list"), call("glossary.all")]);
    libraryCache = lib; allGlossaries = all;
    renderBuiltin(lib.builtin || []);
    renderAllGlossaries();
  } catch (err) { toast(err.message, true); }
}
function renderAllGlossaries() {
  const q = ($("#gaFilter").value || "").toLocaleLowerCase("tr");
  const box = $("#gaList");
  box.replaceChildren();
  let total = 0;
  for (const g of allGlossaries) {
    const terms = q ? g.terms.filter((t) => `${g.game} ${t.source} ${t.target}`.toLocaleLowerCase("tr").includes(q)) : g.terms;
    total += g.terms.length;
    if (!terms.length && q) continue;
    const sec = document.createElement("details");
    sec.className = "ga-game";
    sec.open = !!q || g.active;
    const sum = document.createElement("summary");
    sum.append(veri(g.game), ` — ${g.terms.length} terim` + (g.active ? " (etkin)" : ""));
    sec.append(sum);
    const tbl = document.createElement("div");
    tbl.className = "ga-terms";
    for (const t of terms) {
      const a = document.createElement("span"); a.textContent = t.source; a.translate = false;
      const b = document.createElement("span"); b.textContent = t.target || "(aynen kalır)"; b.translate = !t.target; if (!t.target) b.className = "muted";
      tbl.append(a, b);
    }
    sec.append(tbl);
    box.append(sec);
  }
  $("#gaCount").textContent = `${allGlossaries.length} oyun · ${total} terim`;
  if (!box.children.length) box.textContent = q ? "Eşleşen terim yok." : "Henüz sözlük yok.";
}
$("#gaFilter").addEventListener("input", renderAllGlossaries);
$("#libAdd").addEventListener("click", async () => {
  const name = $("#libNewName").value.trim();
  if (!name) { toast("Oyun adı yaz.", true); return; }
  try { await afterLibrary(await call("library.add", { name })); $("#libNewName").value = ""; toast(["Oyun eklendi: ", veri(name)]); gameAskSource = true; openPage("game"); } catch (err) { toast(err.message, true); }
});

// Otomatik tanı: oyun tanınınca bildir, kütüphane ve sözlük yenilensin.
on("library.auto", async (d) => {
  toast(d.switched ? [`Oyun tanındı (${d.how}): `, veri(d.game), d.added ? ` — sözlüğe ${d.added} terim eklendi.` : "."] : [veri(d.game), ` sözlüğü güncellendi: ${d.added} terim eklendi.`]);
  try { settings = await call("settings.get"); renderTranslate(); renderLook(); refreshLayout(); renderRegions(); renderGlossary(await call("glossary.get")); } catch { /* bir sonraki açılışta yenilenir */ }
  if (currentPage === "library") loadLibrary();
  $("#libAuto").checked = settings.autoGame !== false;
});
$("#libAuto").addEventListener("change", async () => {
  try { settings = await call("settings.save", { autoGame: $("#libAuto").checked }); } catch (err) { toast(err.message, true); }
});

// Açılış: son oyun kartı için kütüphane bilgisi.
setTimeout(() => call("library.list").then((l) => { libraryCache = l; renderLastGame(); }).catch(() => {}), 300);

// Adsız satır ayarı: değişince hemen kaydedilir.
$("#nameless").addEventListener("change", async () => {
  try { settings = await call("settings.save", { namelessLines: $("#nameless").value }); toast("Kaydedildi."); } catch (err) { toast(err.message, true); }
});

// Dışarıdan kütüphane ekleme (dosya / adres).
async function afterImport(r) {
  if (!r) return;
  toast(["Kütüphane eklendi: ", veri(r.added.name), ` (${r.added.terms} terim). Kurmak için "Kur"a bas.`]);
  libraryCache = r.library; renderBuiltin(r.library.builtin || []);
}
$("#libFromFile").addEventListener("click", async () => { try { await afterImport(await call("library.importFile")); } catch (err) { toast(err.message, true); } });
$("#libFromUrl").addEventListener("click", async () => {
  const url = $("#libUrl").value.trim();
  if (!url) { toast("Adres yaz.", true); return; }
  $("#libFromUrl").disabled = true;
  try { await afterImport(await call("library.importUrl", { url })); $("#libUrl").value = ""; } catch (err) { toast(err.message, true); }
  finally { $("#libFromUrl").disabled = false; }
});

// Hata bildir: form → masaüstüne rapor + GitHub sayfasında taslak.
(async () => {
  try {
    const cats = await call("report.categories");
    const sel = $("#rpCategory");
    for (const c of cats) { const o = document.createElement("option"); o.value = c; o.textContent = c; sel.append(o); }
    const sync = () => { $("#rpTextFields").hidden = !/Çeviri|OCR/.test(sel.value); };
    sel.addEventListener("change", sync); sync();
  } catch { /* köprü yoksa form boş kalır */ }
})();
$("#rpSend").addEventListener("click", async () => {
  const form = {
    category: $("#rpCategory").value, title: $("#rpTitle").value, description: $("#rpDesc").value,
    steps: $("#rpSteps").value, expected: $("#rpExpected").value, contact: $("#rpContact").value.trim(),
    wrongText: $("#rpTextFields").hidden ? "" : $("#rpWrong").value, betterText: $("#rpTextFields").hidden ? "" : $("#rpBetter").value,
    includeRecentLines: $("#rpRecent").checked, includeLog: $("#rpLog").checked,
  };
  try {
    const r = await call("report.send", form);
    $("#rpResult").replaceChildren("Rapor kaydedildi: ", veri(r.file), `. Tarayıcıda açılan GitHub taslağını okuyup gönder. Dosyada günlük ve oyun metni vardır; sayfa herkese açık olduğu için kendiliğinden eklenmez.`);
    toast("Rapor hazır; GitHub sayfası açılıyor.");
  } catch (err) { toast(err.message, true); }
});

// Güncelleme (Hakkında): GitHub yayınından denetle → indir (imza ve özet denetlenir) → kur ve yeniden başlat.
function renderUpdate(u) {
  $("#upOnStart").checked = !!u.checkOnStart;
  $("#upCheck").hidden = !u.enabled;
  $("#upDownload").hidden = !u.offered || !!u.ready;
  $("#upApply").hidden = !u.ready;
  // Önizleme: kurulu → yeni ve sürüm notları, İndir/Kur düğmesinden önce.
  const o = u.offered;
  $("#upPreview").hidden = !o;
  if (o) {
    $("#upFrom").textContent = u.version;
    $("#upTo").textContent = o.version;
    $("#upSize").textContent = o.size ? `${(o.size / 1048576).toLocaleString(SAYI, { minimumFractionDigits: 1, maximumFractionDigits: 1, useGrouping: false })} MB` : "";
    $("#upNotes").textContent = o.notes || "Bu sürüm için not yazılmamış.";
  }
  $("#upState").textContent = u.ready ? `Sürüm ${u.ready} indirildi ve doğrulandı. Kurmak için uygulama kapanıp yeniden açılır.` + (u.devBuild ? " (Bu kopya setup'la kurulmamış; güncelleme elle kurulur.)" : "")
    : o ? `Yeni sürüm hazır: indirip kurabilirsin.`
    : u.enabled ? `Sürüm ${u.version}. Güncellemeler GitHub'dan gelir` : `Sürüm ${u.version}. Bu kopyada güncelleme kapalı.`;
}
async function updateCall(name, payload, btn) {
  if (btn) btn.disabled = true;
  try { const u = await call(name, payload); renderUpdate(u); return u; } catch (err) { toast(err.message, true); } finally { if (btn) btn.disabled = false; }
}
call("update.info").then(renderUpdate).catch(() => {});
call("update.failure").then((reason) => { if (reason) toast("Güncelleme kurulamadı, eski sürüm açıldı: " + reason, true); }).catch(() => {});
$("#upOnStart").addEventListener("change", () => updateCall("update.setCheck", { checkOnStart: $("#upOnStart").checked }));
$("#upCheck").addEventListener("click", async () => { const u = await updateCall("update.check", null, $("#upCheck")); if (u && !u.offered) toast("Güncel sürümü kullanıyorsun."); });
$("#upDownload").addEventListener("click", async () => {
  if (!sor("Güncelleme indirilecek; sonra uygulama kapanıp kurulacak ve yeniden açılacak. Devam?")) return;
  const u = await updateCall("update.download", null, $("#upDownload"));
  if (u && u.ready) await updateCall("update.apply", null, $("#upApply"));
});
$("#upApply").addEventListener("click", async () => {
  if (!sor("Uygulama kapanacak, güncelleme kurulacak ve yeniden açılacak. Devam?")) return;
  await updateCall("update.apply", null, $("#upApply"));
});
on("update.progress", (pct) => { $("#upState").textContent = `İndiriliyor… %${pct}`; });
on("update.available", (u) => { toast(`Yeni sürüm var: ${u.version}. Sağ üstteki sürüm düğmesinden kurabilirsin.`); call("update.check").then(renderUpdate).catch(() => {}); });

// Geçiş notu: yeni sürüm ilk açıldığında bir kez "Yenilikler (x → y)"; kapatınca dosya silinir.
call("update.transition").then((t) => {
  if (!t) return;
  $("#wnTitle").textContent = `Yenilikler (${t.from || "?"} → ${t.to})`;
  $("#wnSub").textContent = `Alachemin ${t.to} sürümüne güncellendi.`;
  $("#wnNotes").textContent = t.notes || "Bu sürüm için not yazılmamış.";
  $("#wnDialog").addEventListener("close", () => call("update.transitionSeen").catch(() => {}), { once: true });
  $("#wnDialog").showModal();
}).catch(() => {});

// Tam yedek (Kütüphane → Profiller ve yedek).
$("#bkExport").addEventListener("click", async () => {
  try {
    const r = await call("backup.export");
    if (r) toast(`Yedek kaydedildi: ${r.profiles} profil, ${r.glossaries} sözlük, ${r.libraries} kütüphane.`);
  } catch (err) { toast(err.message, true); }
});
$("#bkOpen").addEventListener("click", async () => {
  try {
    const b = await call("backup.open");
    if (!b) return;
    const when = new Date(b.created).toLocaleString("tr-TR");
    $("#bkSummary").replaceChildren(veri(`${b.file} — ${when}`), `, sürüm ${b.appVersion}. Profiller: `, b.profiles.length ? veri(b.profiles.join(", ")) : "yok", `. ${b.glossaries} sözlük, ${b.libraries} kütüphane. Etkin oyun: `, b.game ? veri(b.game) : "Genel", ".");
    $("#bkPreview").hidden = false;
  } catch (err) { toast(err.message, true); }
});
$("#bkCancel").addEventListener("click", () => { $("#bkPreview").hidden = true; });
$("#bkApply").addEventListener("click", async () => {
  try {
    const r = await call("backup.apply");
    $("#bkPreview").hidden = true;
    await afterLibrary(r, true);
    renderView();
    toast("Yedek geri yüklendi.");
  } catch (err) { toast(err.message, true); }
});

// Ana sayfa: deneme kartı mevcut deneme düğmesini kullanır.

// Pencere boyutuna göre ölçek: 1280×800 temel; büyük ekranda her şey orantılı büyür.
function fitScale() {
  const z = Math.max(0.8, Math.min(1.75, Math.min(innerWidth / 1280, innerHeight / 800)));
  document.documentElement.style.zoom = z.toFixed(3);
}
addEventListener("resize", fitScale);
fitScale();
document.body.dataset.top = "home";

// Ana sayfa sağ üst: güncelleme durumu (açılışta ve 6 saatte bir kendiliğinden denetlenir).
// Tek satır: sürüm ve sakin bir durum; yeni sürüm varsa vurgulu.
function setChip(kind, text, sub, title) {
  const c = $("#upChip");
  c.className = "bar-link update-chip " + kind;
  $("#upChipText").textContent = text;
  $("#upChipSub").textContent = sub; $("#upChipSub").hidden = !sub;
  c.title = title + " — tıklayınca güncelleme bölümü açılır";
}
async function checkUpdateChip() {
  let u;
  try { u = await call("update.info"); } catch { return; }
  const ver = `Sürüm ${u.version}`;
  $("#acctVer").textContent = ver;
  if (!u.enabled) { setChip("off", ver, "", "Bu kopyada güncelleme kapalı"); return; }
  if (!u.checkOnStart && !u.ready) { setChip("off", ver, "", "Kendiliğinden denetleme kapalı"); return; }
  setChip("busy", ver, "", "Denetleniyor");
  try { u = await call("update.check"); }
  catch (err) { setChip("off", ver, "", "Güncelleme denetlenemedi: " + err.message); return; }   // sunucusuz kullanım olağandır
  renderUpdate(u);
  const at = new Date().toLocaleTimeString("tr-TR", { hour: "2-digit", minute: "2-digit" });
  if (u.ready) setChip("new", "Güncelleme", "hazır", `Sürüm ${u.ready} indi, kurulmaya hazır`);
  else if (u.offered) setChip("new", "Güncelleme", "", `Yeni sürüm ${u.offered.version}`);
  else setChip("ok", "Güncel", "", `${ver}, son denetim ${at}`);
}
$("#upChip").addEventListener("click", () => {
  openPage("about");
  const box = $("#upBox");
  box.scrollIntoView({ block: "start", behavior: "smooth" });
  box.classList.remove("flash"); void box.offsetWidth; box.classList.add("flash");
});
setTimeout(checkUpdateChip, 1500);
setInterval(checkUpdateChip, 6 * 60 * 60 * 1000);
on("update.available", () => checkUpdateChip());

// Görüş gönder (Ayarlar → Uygulama): kısa form → GitHub sayfasında taslak (dosya yazılmaz).
$("#fbBtn").addEventListener("click", () => { $("#fbDialog").showModal(); $("#fbText").focus(); });
$("#fbForm").addEventListener("submit", async (e) => {
  if (e.submitter?.value === "cancel") return;
  e.preventDefault();
  const kind = document.querySelector('input[name="fbKind"]:checked')?.value || "Görüş";
  const text = $("#fbText").value.trim();
  if (text.length < 10) { toast("Biraz daha yaz (en az 10 harf).", true); return; }
  const title = `${kind}: ${text.split(/\s+/).slice(0, 8).join(" ")}`;
  try {
    await call("report.send", { category: "Görüş", title, description: text, includeRecentLines: false, includeLog: false, saveFile: false });
    $("#fbDialog").close(); $("#fbText").value = "";
    toast("Teşekkürler! GitHub sayfasında taslak açıldı.");
  } catch (err) { toast(err.message, true); }
});

// Üst çubuk durum hapı: tıklayınca çeviri başlar/durur; oyun adı yanında.
$("#statusBtn").addEventListener("click", toggleSession);
on("settings.changed", (s) => { $("#statusGame").textContent = s?.gameName || ""; });

// Çoklu ekran: ekranları tanı ve çevirinin hangi ekranda görüneceği.
async function loadScreens() {
  try {
    const r = await call("screens.list");
    const sel = $("#overlayScreen");
    sel.length = 1;
    for (const s of r.screens) {
      const o = document.createElement("option");
      o.value = s.number;
      o.textContent = `Ekran ${s.number}${s.primary ? " (ana)" : ""} · ${s.width}×${s.height}`;
      sel.append(o);
    }
    sel.value = String(r.overlay || 0);
    sel.closest("label").hidden = r.screens.length < 2 && !r.overlay;
  } catch { /* köprü yoksa seçenek gizli kalır */ }
}
$("#identifyScreens").addEventListener("click", async () => { try { await call("screens.identify"); } catch (err) { toast(err.message, true); } });
$("#overlayScreen").addEventListener("change", async (e) => {
  try { await call("screens.overlay", { screen: Number(e.target.value) }); settings = await call("settings.get"); toast("Kaydedildi."); } catch (err) { toast(err.message, true); }
});
$("#refreshWindows").addEventListener("click", loadScreens);
loadScreens();

// Oyun sayfası → Kaynak: bu oyunun okunacağı ekran/pencere ve çevirinin çıkacağı ekran (oyuna özel).
let gameAskSource = false;
async function loadGameSource() {
  const sel = $("#gpSource"), scr = $("#gpScreen");
  try {
    const [wins, screens] = await Promise.all([call("capture.windows"), call("screens.list")]);
    const saved = settings?.sourceWindowTitle || "";
    sel.replaceChildren();
    const none = document.createElement("option"); none.value = ""; none.textContent = "— Seç —"; sel.append(none);
    const groups = [["Ekranlar", wins.filter((w) => w.process === "ekran")], ["Pencereler", wins.filter((w) => w.process !== "ekran")]];
    let found = false;
    for (const [label, list] of groups) {
      if (!list.length) continue;
      const g = document.createElement("optgroup"); g.label = cevir(label);
      for (const w of list) {
        const o = document.createElement("option");
        o.value = w.handle;
        o.translate = w.process === "ekran";
        o.textContent = w.process === "ekran" ? `${w.title} · ${w.width}×${w.height}` : `${w.title} (${w.process})`;
        if (w.title === saved) { o.selected = true; found = true; }
        g.append(o);
      }
      sel.append(g);
    }
    if (saved && !found) {
      const o = document.createElement("option"); o.value = ""; o.translate = false; o.textContent = saved + cevir(" (şu an kapalı)"); o.selected = true; sel.insertBefore(o, sel.children[1] || null);
    }
    $("#gpSourceTag").translate = !saved;
    $("#gpSourceTag").textContent = saved || "seçilmedi";
    $("#gpSourceTag").classList.toggle("live", found);
    scr.length = 1;
    for (const s of screens.screens) {
      const o = document.createElement("option"); o.value = s.number;
      o.textContent = `Ekran ${s.number}${s.primary ? " (ana)" : ""}`;
      scr.append(o);
    }
    scr.value = String(screens.overlay || 0);
  } catch (err) { toast(err.message, true); }
  $("#gpAsk").hidden = !gameAskSource;
  $("#gpSourceCard").classList.toggle("ask", gameAskSource);
  if (gameAskSource) $("#gpSourceCard").scrollIntoView({ block: "center" });
}
$("#gpSource").addEventListener("change", async (e) => {
  const handle = Number(e.target.value);
  if (!handle) return;
  try {
    const r = await call("capture.select", { handle, keepGame: true });
    settings = r.settings; gameAskSource = false;
    toast("Bu oyunun kaynağı kaydedildi.");
    loadGameSource();
  } catch (err) { toast(err.message, true); loadGameSource(); }
});
$("#gpScreen").addEventListener("change", async (e) => {
  try { await call("screens.overlay", { screen: Number(e.target.value) }); settings = await call("settings.get"); toast("Kaydedildi."); } catch (err) { toast(err.message, true); }
});
$("#gpIdentify").addEventListener("click", async () => { try { await call("screens.identify"); } catch (err) { toast(err.message, true); } });
$("#gpRefresh").addEventListener("click", loadGameSource);

// Altyazı → hazır stiller: kontrolleri doldurur, kaydetme her zamanki gibi değişiklikten tetiklenir.
const SUB_PRESETS = {
  clear: { lkBox: true, lkBoxA: 85, lkOutline: true, lkOutlineK: 3, lkBold: false, lkBand: "frame", lkColor: "#ffffff" },
  film: { lkBox: false, lkOutline: true, lkOutlineK: 6, lkBold: false, lkBand: "text", lkColor: "#fff6d5" },
  light: { lkBox: true, lkBoxA: 45, lkOutline: false, lkBold: false, lkBand: "text", lkColor: "#ffffff" },
  big: { lkBox: true, lkBoxA: 90, lkOutline: true, lkOutlineK: 5, lkBold: true, lkBand: "band", lkColor: "#ffffff" },
};
document.querySelectorAll("#subPresets [data-preset]").forEach((b) => b.addEventListener("click", () => {
  const p = SUB_PRESETS[b.dataset.preset];
  let last = null;
  for (const [id, v] of Object.entries(p)) {
    const el = document.getElementById(id);
    if (!el) continue;
    if (el.type === "checkbox") el.checked = v; else el.value = String(v);
    last = el;
  }
  last?.dispatchEvent(new Event("change"));
  toast(`Stil uygulandı: ${b.textContent}`);
}));

// Hakkında → bellek: GB iki ondalık (3,41 GB), 5 sn'de bir; yalnız o sayfa açıkken.
const gb = (b) => (b / 1073741824).toLocaleString(SAYI, { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + " GB";
async function refreshUsage() {
  if (currentPage !== "about") return;
  try {
    const u = await call("app.usage");
    $("#usageTotal").textContent = gb(u.totalBytes);
    $("#usageModel").textContent = u.model || "yok";
    $("#usageModelSize").textContent = {
      local: u.modelBytes ? `bu bilgisayarda · dosya ${gb(u.modelBytes)}` : "bu bilgisayarda",
      server: "yerel sunucuda · bellek o programda",
      cloud: "bulutta · bellek kullanmaz",
      none: "çeviri modeli indirilmedi",
    }[u.where] || "";
    $("#usageSplit").textContent = `uygulama + model ${gb(u.appBytes)} · arayüz ${gb(u.uiBytes)}`;
  } catch { $("#usageBar").hidden = true; }
}
setInterval(refreshUsage, 5000);

// --- Hesap (isteğe bağlı; yalnız kişiselleştirme hesaba kaydedilir — bkz. AccountService.cs) ---
let account = null;
// Durum penceresi: ışığın altında açılır, dört uygulamada aynı. veri() satırları, notları ve düğmeleri verir; ciz() açık pencereyi tazeler.
const durumPen = { d: null, veri: null,
  ac(isik, veri) {
    this.d?.close(); const yap = (ad, sinif, ...ic) => { const n = document.createElement(ad); if (sinif) n.className = sinif; n.append(...ic); return n; };
    const d = this.d = yap('dialog', 'durum-pen'), kapat = yap('button', 'durum-kapat'), k = isik.getBoundingClientRect(); this.veri = veri; this.yap = yap;
    kapat.type = 'button'; kapat.setAttribute('aria-label', 'Kapat'); kapat.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M6 6l12 12M18 6L6 18"/></svg>'; kapat.onclick = () => d.close();
    d.setAttribute('aria-label', 'Durum'); d.append(yap('div', 'durum-bas', yap('h2', '', 'Durum'), kapat), this.ic = yap('div'), this.alt = yap('div', 'durum-dugme'));
    d.style.setProperty('--x', Math.max(12, Math.min(k.left, innerWidth - 356)) + 'px'); d.style.setProperty('--y', k.bottom + 8 + 'px');
    d.addEventListener('close', () => { d.remove(); if (this.d === d) this.d = null; }); d.addEventListener('click', e => { if (e.target !== d) return; const r = d.getBoundingClientRect(); if (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom) d.close(); });
    for (const [yazi, is, ana] of veri().dugme) { const b = yap('button', ana ? 'primary' : 'secondary', yazi); b.type = 'button'; b.onclick = async () => { b.disabled = true; try { await is(d); } finally { b.disabled = false; this.ciz(); } }; this.alt.append(b); }
    document.body.append(d); this.ciz(); d.showModal();
  },
  ciz() {
    if (!this.d) return; const { yap } = this, v = this.veri(), dl = yap('dl');
    for (const [ad, deger] of v.satir) dl.append(yap('dt', '', ad), yap('dd', '', deger));
    this.ic.replaceChildren(dl, ...v.not.filter(Boolean).map(y => yap('p', '', y)));
  } };
$("#srvLight").addEventListener("click", (e) => durumPen.ac(e.currentTarget, () => {
  const a = account || {};
  return { satir: [["Sunucu", a.online == null ? "Bağlanıyor" : a.online ? "Ulaşılıyor" : "Ulaşılamıyor"], ["Hesap", a.loggedIn ? veri(a.user.name || a.user.username) : "Giriş yapılmadı"],
      ["Son eşitleme", a.syncing ? "Eşitleniyor…" : fmtWhen(a.lastSync) || "Henüz yok"], ["Bu bilgisayar", veri(a.device || "")]],
    not: a.online === false ? ["Sunucu yanıt vermiyor. Açık ve internete bağlı olduğunu denetle.", "Sunucu yalnız hesap içindir; çeviri sunucusuz da çalışır."] : [],
    dugme: [["Hesap", (d) => { d.close(); openPage("account"); }], ["Yeniden dene", acctPing, true]] };
}));
function fmtWhen(v) {
  if (!v) return "";
  const d = new Date(v);
  return isNaN(d) ? "" : d.toLocaleString("tr-TR", { dateStyle: "medium", timeStyle: "short" });
}
function acctMsg(text, isError = false) {
  const m = $("#acctMsg");
  m.textContent = text || "";
  m.hidden = !text;
  m.classList.toggle("err", !!isError);
}
function renderAccount(a) {
  if (!a) return;
  account = a;
  const inn = !!a.loggedIn;
  $("#acctIn").hidden = !inn;
  $("#acctOut").hidden = inn;
  const chip = $("#acctChip");
  chip.classList.toggle("on", inn);
  chip.title = inn ? `Hesap: ${a.user.name} (${a.user.username})` : "Hesap: giriş yapılmadı";
  $("#acctDot").hidden = !(inn && (a.choicePending || (a.error && a.online !== false))); // sunucunun kapalı olması uyarı değildir
  if (inn) {
    $("#acctAvatar").textContent = (a.user.name || a.user.username || "?").trim().charAt(0).toLocaleUpperCase("tr-TR");
    $("#acctName").textContent = a.user.name || a.user.username;
    $("#acctUser").replaceChildren(veri("@" + a.user.username), a.user.admin ? " · yönetici" : "");
    $("#acctSync").textContent = a.syncing ? "Eşitleniyor…"
      : a.error ? a.error
      : a.lastSync ? `Son eşitleme: ${fmtWhen(a.lastSync)} · ${a.device}`
      : "Henüz eşitlenmedi.";
    $("#acctSync").classList.toggle("err-text", !!a.error && a.online !== false);
    $("#acctChoice").hidden = !a.choicePending;
    $("#acctChoiceSub").textContent = a.accountDevice
      ? `Hesaptaki en son ${a.accountDevice} bilgisayarından${a.accountUpdated ? " (" + fmtWhen(a.accountUpdated) + ")" : ""} kaydedildi.` : "";
  } else {
    if (a.error) acctMsg(a.error, true);
    $("#acctRemember").checked = a.keepSignedIn !== false;   // son seçim (kutu baştan işaretli)
  }
  const list = (el, items) => { el.replaceChildren(...(items || []).map((t) => { const li = document.createElement("li"); li.textContent = t; return li; })); };
  list($("#acctSynced"), a.synced);
  list($("#acctNotSynced"), a.notSynced);
  const light = $("#acctLight");
  light.textContent = a.online == null ? "" : a.online ? "● sunucu açık" : "● yok, uygulama çalışır";
  light.className = "acct-light " + (a.online ? "on" : "off");
  const isik = $("#srvLight"), isikYazi = a.online == null ? "Bağlanıyor" : a.online ? (inn ? "Hesap bağlı" : "Giriş yapılmadı") : "Sunucuya ulaşılamıyor, uygulama çalışır";
  isik.dataset.d = a.online == null ? "sari" : !a.online ? "kirmizi" : inn ? "yesil" : "bos";
  isik.title = isikYazi;
  if (isik.dataset.yazi !== isikYazi) isik.dataset.yazi = isik.lastChild.textContent = isikYazi; // aynı yazı yeniden okunmasın
  durumPen.ciz();
  const srv = $("#acctServer");
  if (document.activeElement !== srv) srv.value = a.customServer ? a.server : "";
}
function loadAccount() { call("account.state").then(renderAccount).catch((e) => acctMsg(e.message, true)); }
on("account", renderAccount);
// Hesaptan alınan kişiselleştirme (elle ya da başka bilgisayardaki değişiklikle) tema ve görünüme hemen yansısın.
on("settings.changed", () => { try { renderView(); renderLook(); } catch { /* sayfa açılınca yenilenir */ } });

// Hesap kartının ekranları: giriş, kayıt, şifremi unuttum (istek) ve kodla yeni şifre. Yazılan kullanıcı adı ekrandan ekrana taşınır.
const acctViews = {
  login: ["#acctLoginForm", "#acctLUser", "Hoş geldin", "Hesabınla giriş yap. İstersen hesapsız da kullanabilirsin."],
  register: ["#acctRegisterForm", "#acctRUser", "Hoş geldin", "Hesabınla giriş yap. İstersen hesapsız da kullanabilirsin."],
  forgot: ["#acctForgotForm", "#acctFUser", "Şifremi unuttum", "Kullanıcı adını yaz. Yöneticin sana 30 dakika geçerli bir kod verecek."],
  code: ["#acctCodeForm", "#acctCUser", "Yeni şifre koy", "Yöneticinin verdiği kodu ve yeni şifreni yaz."],
};
let acctView = "login";
function acctShow(view) {
  const user = $(acctViews[acctView][1]).value;
  for (const [name, [form]] of Object.entries(acctViews)) $(form).hidden = name !== view;
  const [, field, title, lead] = acctViews[view];
  if (view !== "register" && acctView !== "register") $(field).value = user;
  acctView = view;
  $("#acctTitle").textContent = title;
  $("#acctLead").textContent = lead;
  $("#acctTabs").hidden = view === "forgot" || view === "code";
  $("#acctTabLogin").setAttribute("aria-selected", String(view === "login"));
  $("#acctTabRegister").setAttribute("aria-selected", String(view === "register"));
  $("#acctLCodeRow").hidden = true;
  for (const f of ["#acctLCode", "#acctCode", "#acctCPass", "#acctCPass2"]) $(f).value = "";
  acctMsg("");
}
const acctTab = (register) => acctShow(register ? "register" : "login");
$("#acctTabLogin").addEventListener("click", () => acctTab(false));
$("#acctTabRegister").addEventListener("click", () => acctTab(true));
for (const b of document.querySelectorAll("[data-acct]")) b.addEventListener("click", () => { acctShow(b.dataset.acct); $(acctViews[acctView][1]).focus(); });
$("#acctForgotForm").addEventListener("submit", (e) => {
  e.preventDefault();
  acctMsg("");
  acctBusy($("#acctForgotBtn"), async () => {
    await call("account.forgot", { username: $("#acctFUser").value.trim() });
    acctMsg("İsteğin yöneticiye gitti. Sana 8 haneli bir kod verecek.");
  });
});
$("#acctCodeForm").addEventListener("submit", (e) => {
  e.preventDefault();
  acctMsg("");
  if ($("#acctCPass").value !== $("#acctCPass2").value) { acctMsg("Şifreler aynı değil.", true); return; }
  acctBusy($("#acctCodeBtn"), async () => {
    await call("account.reset", { username: $("#acctCUser").value.trim(), code: $("#acctCode").value, password: $("#acctCPass").value });
    acctShow("login");
    acctMsg("Şifren değişti. Yeni şifrenle gir.");
    $("#acctLPass").focus();
  });
});

async function acctBusy(btn, work) {
  btn.disabled = true;
  try { return await work(); }
  catch (e) { acctMsg(e.message, true); }
  finally { btn.disabled = false; }
}
$("#acctLoginForm").addEventListener("submit", (e) => {
  e.preventDefault();
  acctBusy($("#acctLoginBtn"), async () => {
    const st = await call("account.login", { username: $("#acctLUser").value.trim(), password: $("#acctLPass").value, remember: $("#acctRemember").checked, code: $("#acctLCodeRow").hidden ? "" : $("#acctLCode").value });
    if (st.needCode) { $("#acctLCodeRow").hidden = false; $("#acctLCode").focus(); acctMsg(st.message, true); return; }
    $("#acctLCodeRow").hidden = true; $("#acctLCode").value = "";
    $("#acctLPass").value = "";
    acctMsg("");
    renderAccount(st);
    toast("Giriş yapıldı");
  });
});
$("#acctRegisterForm").addEventListener("submit", (e) => {
  e.preventDefault();
  if ($("#acctRPass").value !== $("#acctRPass2").value) { acctMsg("Parolalar aynı değil.", true); return; }
  if (!$("#acctConsent").checked) { acctMsg("Kayıt için kullanım koşullarını ve KVKK aydınlatma metnini onaylamalısın.", true); return; }
  acctBusy($("#acctRegisterBtn"), async () => {
    const r = await call("account.register", {
      username: $("#acctRUser").value.trim(), name: $("#acctRName").value.trim(), email: $("#acctREmail").value.trim(),
      password: $("#acctRPass").value, consent: true,
    });
    $("#acctRPass").value = ""; $("#acctRPass2").value = "";
    if (r.status === "etkin") { acctMsg(""); renderAccount(r.state); toast("Hesap açıldı, giriş yapıldı"); }
    else { acctTab(false); $("#acctLUser").value = $("#acctRUser").value.trim(); acctMsg("Kayıt alındı; şimdi buradan giriş yapabilirsin."); }
  });
});
$("#acctLogout").addEventListener("click", (e) => acctBusy(e.currentTarget, async () => { renderAccount(await call("account.logout")); toast("Çıkış yapıldı"); }));
$("#acctSyncNow").addEventListener("click", (e) => acctBusy(e.currentTarget, async () => { renderAccount(await call("account.push")); toast("Hesaba kaydedildi"); }));
$("#acctPush").addEventListener("click", (e) => acctBusy(e.currentTarget, async () => { renderAccount(await call("account.push")); toast("Bu bilgisayardaki kişiselleştirme hesaba yazıldı"); }));
$("#acctPull").addEventListener("click", (e) => acctBusy(e.currentTarget, async () => {
  renderAccount(await call("account.pull"));
  toast("Hesaptaki kişiselleştirme uygulandı");
}));
$("#acctDelete").addEventListener("click", (e) => {
  if (!sor("Hesabındaki kişiselleştirme silinsin mi? Bu bilgisayardaki ayarlar değişmez.")) return;
  acctBusy(e.currentTarget, async () => { renderAccount(await call("account.delete")); toast("Hesaptaki kişiselleştirme silindi"); });
});
// Açık oturumlar: bölüm açılınca sorulur
function renderSessions(l) {
  $("#acctSessionsClose").hidden = l.length < 2;
  $("#acctSessionList").replaceChildren(...l.map((o) => {
    const satir = document.createElement("div"); satir.className = "acct-ses";
    const t = o.tarayici || "", ad = document.createElement("b"), alt = document.createElement("small"), sag = document.createElement(o.bu ? "small" : "button");
    ad.append(/^Alachemin/.test(t) ? veri(t.match(/; ([^)]+)\)/)?.[1] || "Windows") : cevir("Bilinmeyen cihaz"));
    alt.className = "muted"; alt.append(veri(new Date(o.son_kullanim).toLocaleString() + (o.ip ? " · " + o.ip : "")));
    sag.textContent = o.bu ? "Bu bilgisayar" : "Kapat";
    if (!o.bu) { sag.type = "button"; sag.className = "secondary small"; sag.addEventListener("click", () => acctBusy(sag, async () => renderSessions((await call("account.sessionClose", { id: o.id })).list))); }
    const sol = document.createElement("div"); sol.append(ad, alt); satir.append(sol, sag); return satir;
  }));
}
$("#acctSessions").addEventListener("toggle", (e) => { if (e.target.open) call("account.sessions").then((r) => renderSessions(r.list)).catch((x) => acctMsg(x.message, true)); });
$("#acctSessionsClose").addEventListener("click", (e) => acctBusy(e.currentTarget, async () => { renderSessions((await call("account.sessionClose", { id: "" })).list); toast("Diğer oturumlar kapatıldı"); }));
// İki adımlı giriş: durum sorulur; kapalıysa parola → karekod ve ilk kod → yedek kodlar, açıksa kapatma
let twoStep = "baslat";
const TWO = {
  baslat: [$("#acctTwoText").textContent, "Devam", true, false],
  ac: ["Karekodu doğrulama uygulamanla okut. Okutamıyorsan anahtarı elle yaz. Sonra uygulamadaki 6 haneyi gir.", "Etkinleştir", false, true],
  bitti: ["Yedek kodların: telefonun yanında yoksa bunlarla girersin. Her biri bir kez geçer. Şimdi sakla, bir daha gösterilmez.", "Dosyaya kaydet", false, false],
  kapat: ["İki adımlı giriş açık. Kapatmak için parolanı ve doğrulama kodunu yaz.", "Kapat", true, true],
};
function twoShow(step, key = "", qr = "") {
  twoStep = step;
  const [text, btn, pass, code] = TWO[step];
  $("#acctTwoText").textContent = text; $("#acctTwoBtn").textContent = btn;
  $("#acctTwoPassRow").hidden = !pass; $("#acctTwoCodeRow").hidden = !code; $("#acctTwoPass").required = pass; $("#acctTwoCode").required = code;
  $("#acctTwoPass").value = $("#acctTwoCode").value = "";
  $("#acctTwoKey").hidden = !key; $("#acctTwoKey").replaceChildren(veri(key));
  $("#acctTwoQr").hidden = !qr;
  $("#acctTwoQr").replaceChildren(...(qr ? [document.importNode(new DOMParser().parseFromString(qr, "image/svg+xml").documentElement, true)] : []));
}
$("#acctTwo").addEventListener("toggle", (e) => { if (e.target.open) call("account.twoStep", { action: "" }).then((r) => twoShow(r.kalan === null ? "baslat" : "kapat")).catch((x) => acctMsg(x.message, true)); else twoShow("baslat"); });
$("#acctTwoForm").addEventListener("submit", (e) => {
  e.preventDefault();
  acctBusy($("#acctTwoBtn"), async () => {
    if (twoStep === "bitti") {
      const a = document.createElement("a"); a.href = URL.createObjectURL(new Blob([$("#acctTwoKey").textContent], { type: "text/plain" })); a.download = "alachemin-yedek-kodlar.txt";
      a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 60000); return;
    }
    const r = await call("account.twoStep", { action: twoStep, password: $("#acctTwoPass").value, code: $("#acctTwoCode").value });
    acctMsg("");
    if (twoStep === "baslat") { twoShow("ac", r.secret.match(/.{4}/g).join(" "), r.qr); $("#acctTwoCode").focus(); }
    else if (twoStep === "ac") twoShow("bitti", r.codes.join("\n"));
    else { twoShow("baslat"); toast("İki adımlı giriş kapandı"); }
  });
});
$("#acctPassForm").addEventListener("submit", (e) => {
  e.preventDefault();
  if ($("#acctPNew").value !== $("#acctPNew2").value) { acctMsg("Parolalar aynı değil.", true); return; }
  acctBusy($("#acctPassBtn"), async () => {
    renderAccount(await call("account.password", { current: $("#acctPOld").value, password: $("#acctPNew").value }));
    e.target.reset(); acctMsg(""); toast("Parola değişti; diğer oturumlar kapatıldı");
  });
});
$("#acctExport").addEventListener("click", (e) => acctBusy(e.currentTarget, async () => { if ((await call("account.export")).path) toast("Verilerin kaydedildi"); }));
$("#acctCloseForm").addEventListener("submit", (e) => {
  e.preventDefault();
  if (!sor("Hesabın kapansın ve sunucudaki verin 30 gün sonra silinsin mi?")) return;
  acctBusy($("#acctCloseBtn"), async () => {
    renderAccount(await call("account.close", { password: $("#acctClosePass").value }));
    $("#acctClosePass").value = "";
    toast("Hesap kapandı, 30 gün sonra silinecek");
  });
});
$("#acctServerSave").addEventListener("click", (e) => acctBusy(e.currentTarget, async () => {
  renderAccount(await call("account.server", { server: $("#acctServer").value.trim() }));
  toast("Sunucu adresi kaydedildi");
}));
// Sunucu ışığı: açılıştan 2 sn sonra ve dakikada bir arka planda sorulur, arayüz beklemez. Gizli pencerede yalnız girişliyken
// sorulur (sunucu dönünce hesap kendiliğinden eşitlensin).
let pinging = false;
async function acctPing() {
  if (pinging || (document.hidden && !account?.loggedIn)) return;
  pinging = true;
  try { renderAccount(await call("account.ping")); } catch { /* bir sonrakinde */ } finally { pinging = false; }
}
setTimeout(acctPing, 2000);
setInterval(acctPing, 60000);
// Kayıt formundaki yasal metin bağlantıları sayfa içinde açılır.
$("#acctRegisterForm").addEventListener("click", (e) => { if (e.target.closest("a[data-go]")) e.preventDefault(); });
loadAccount();
