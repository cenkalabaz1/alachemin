// Alachemin OBS sayfası: /events (SSE) akışından gelen altyazıyı ve görünüm ayarını gösterir. Anahtar sayfa adresindeki ?k= değeridir.
"use strict";
const key = new URLSearchParams(location.search).get("k") || "";
const box = document.getElementById("box");
const who = document.getElementById("who");
const line = document.getElementById("line");
const note = document.getElementById("note");
const prev = document.getElementById("prev");

let look = { style: { fontFamily: "Segoe UI", textColor: "#FFFFFF", outline: true, outlineStrength: 4, box: true, boxOpacity: 90, maxLines: 3, showSpeaker: true, speakerColors: false, boxFullWidth: false, bold: false, stackPrevious: false, stackCount: 2 }, scale: 100 };
let last = null;

function outlineShadow(k) {
  const r = (0.012 * k).toFixed(3) + "em";
  const dirs = [[r, "0"], ["-" + r, "0"], ["0", r], ["0", "-" + r], [r, r], ["-" + r, r], [r, "-" + r], ["-" + r, "-" + r]];
  return dirs.map(([x, y]) => `${x} ${y} 0 #000`).concat(`0 0 ${(0.08 * k).toFixed(2)}em #000`).join(", ");
}

function show(s) {
  last = s;
  const st = look.style, k = (look.scale || 100) / 100;
  let text = null;
  if (s.status === "Ready" || s.status === "Translating") text = s.target;
  else if (s.status === "Failed") text = "⚠ " + (s.error || "Çeviri hatası");
  const failed = s.status === "Failed";
  box.classList.toggle("err", failed);
  // Görünüm (hepsi sunucudan gelen ayar; CSS yalnız varsayılandır).
  box.style.fontFamily = `"${st.fontFamily}", "Segoe UI", system-ui, sans-serif`;
  box.style.background = st.box ? `rgba(11, 14, 22, ${st.boxOpacity / 100})` : "transparent";
  line.style.color = failed ? "" : st.textColor;
  line.style.textShadow = st.outline ? outlineShadow(st.outlineStrength) : "none";
  line.style.webkitLineClamp = String(st.maxLines);
  line.style.fontWeight = st.bold ? "800" : "";
  who.style.fontWeight = st.bold ? "800" : "";
  box.classList.toggle("band", !!st.boxFullWidth); // tam bant: kutu tüm genişliği kaplar
  document.documentElement.style.setProperty("--scale", String(k));
  who.textContent = s.speaker && !failed && st.showSpeaker ? s.speaker : "";
  who.style.color = st.speakerColors && s.speakerColor ? s.speakerColor : "";
  who.hidden = !who.textContent;
  line.textContent = text || "";
  // Orijinal altyazının satır yüksekliği biliniyorsa aynı oranda büyüt (yayın çözünürlüğüne göre vh).
  const lh = s.geometry && !failed ? s.geometry.lineHeight : 0;
  line.style.fontSize = lh > 0 ? Math.min(14, Math.max(2, lh * 110 * k)) + "vh" : "";
  who.style.fontSize = lh > 0 ? Math.min(10, Math.max(1.6, lh * 77 * k)) + "vh" : "";
  renderPrevious(s, st, failed, lh, k);
  box.hidden = !text;
  fitLines();
}

// Seçilen satır sayısına sığmayan uzun çeviri kesilmesin: yazı en çok %60'a kadar küçülür (katmanla aynı kural).
function fitLines() {
  if (box.hidden) return;
  const base = parseFloat(getComputedStyle(line).fontSize);
  for (let f = 95; f >= 60 && line.scrollHeight > line.clientHeight + 1; f -= 5) line.style.fontSize = (base * f / 100) + "px";
}
window.addEventListener("resize", () => { if (last) show(last); });

// "Önceki satırları üstte tut": en çok stackCount satır, soluk ve küçük; sunucu zaten sınırlar, burada yalnız çizilir.
function renderPrevious(s, st, failed, lh, k) {
  prev.textContent = "";
  const items = st.stackPrevious && !failed && Array.isArray(s.previous) ? s.previous.slice(-(st.stackCount || 2)) : [];
  items.forEach((p, i) => {
    const d = document.createElement("div");
    d.className = "p";
    d.textContent = p.speaker && st.showSpeaker ? p.speaker + ": " + p.text : p.text;
    d.style.opacity = i === items.length - 1 ? "0.6" : "0.35";
    d.style.color = st.textColor;
    d.style.textShadow = st.outline ? outlineShadow(st.outlineStrength) : "none";
    if (lh > 0) d.style.fontSize = Math.min(14, Math.max(2, lh * 110 * k)) * 0.78 + "vh";
    prev.appendChild(d);
  });
}

if (!key) {
  note.textContent = "Adreste erişim anahtarı yok (?k=). Alachemin → Ayarlar → Çıkış'tan adresi kopyala.";
  note.hidden = false;
} else {
  let es = null, seen = 0, closedAt = 0;
  const alive = () => { seen = Date.now(); };
  // Bağlantı koptu: son satır yayında asılı kalmasın.
  const lost = (message) => { last = null; box.hidden = true; note.textContent = message; note.hidden = false; };
  const connect = () => {
    if (es) es.close();
    alive();
    closedAt = 0;
    es = new EventSource("/events?k=" + encodeURIComponent(key));
    es.onopen = alive;
    es.addEventListener("ping", alive);
    es.addEventListener("subtitle", (e) => { alive(); note.hidden = true; show(JSON.parse(e.data)); });
    es.addEventListener("style", (e) => { alive(); look = JSON.parse(e.data); if (last) show(last); });
    es.onerror = () => {
      // CLOSED: sunucu bağlantıyı reddetti (ör. anahtar yenilendi); tarayıcı bundan sonra kendisi denemez.
      const refused = es.readyState === 2;
      if (refused) closedAt = Date.now();
      lost(refused ? "Alachemin bağlantıyı kabul etmedi. Anahtar yenilendiyse adresi uygulamadan yeniden kopyala." : "Alachemin'e bağlanılamıyor; yeniden deneniyor…");
    };
  };
  connect();
  setInterval(() => {
    const now = Date.now();
    if (closedAt) { if (now - closedAt > 30000) connect(); } // seyrek: hatalı deneme sınırına takılmasın
    else if (es.readyState === 1 && now - seen > 45000) { lost("Alachemin'den ses yok; yeniden bağlanılıyor…"); connect(); } // sunucu 15 sn'de bir "ping" yollar
  }, 5000);
}
