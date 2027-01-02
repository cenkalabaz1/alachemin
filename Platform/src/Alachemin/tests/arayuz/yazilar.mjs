// Arayüz kaynaklarındaki yazıları toplar (dil.test.mjs kullanır). Türkçe sayılan: içinde harf olan ekran yazısı.
import { readFileSync, readdirSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const KOK = fileURLToPath(new URL("../../src/", import.meta.url));
export const UI = join(KOK, "Alachemin.App/ui/");
export const oku = (ad) => readFileSync(join(UI, ad), "utf8").replace(/\r\n/g, "\n");
const coz = (s) => s.replaceAll("&amp;", "&").replaceAll("&#10;", "\n").replaceAll("&#8203;", "\u200b").replaceAll("&lt;", "<").replaceAll("&gt;", ">");
const TR = /[çğıöşüÇĞİÖŞÜ]/;

/** HTML: metin düğümleri ve okunan öznitelikler; translate="no", code ve script içi atlanır. */
export function htmlYazilari(html) {
  const l = new Set(), yigin = [];
  html = html.replace(/<!--[^]*?-->/g, "").replace(/<head>[^]*?<\/head>/, "");
  for (const [, kapa, ad, oz, metin] of html.matchAll(/<(\/?)([a-z0-9]+)((?:\s+[\w-]+(?:="[^"]*")?)*)\s*\/?>([^<]*)/g)) {
    const bos = /^(img|input|path|meta|link|br)$/.test(ad);
    if (kapa) yigin.pop();
    else if (!bos) yigin.push(yigin.at(-1) || /translate="no"/.test(oz) || /^(code|script|textarea)$/.test(ad));
    const ustu = bos || kapa ? yigin.at(-1) : yigin.at(-2);
    if (!kapa && !ustu && !/translate="no"/.test(oz)) for (const [, v] of oz.matchAll(/\s(?:aria-label|title|placeholder|alt)="([^"]*)"/g)) l.add(coz(v).trim());
    if (!yigin.at(-1)) l.add(coz(metin).trim());
  }
  return [...l].filter((x) => /\p{L}/u.test(x));
}

/** JS: Türkçe harfli yazılar ve kalıplar; ${…} yerine {} konur, iç içe yazılar ayrıca çıkar. */
export function jsYazilari(js) {
  const l = new Set();
  const gez = (s, i, son) => {
    while (i < s.length) {
      const c = s[i];
      if (son && c === son) return i;
      if (c === "/" && s[i + 1] === "/") { i = s.indexOf("\n", i); if (i < 0) return s.length; continue; }
      if (c === "/" && s[i + 1] === "*") { i = s.indexOf("*/", i) + 2; continue; }
      if (c === "/" && /[(,=:!&|?{;\n]\s*$/.test(s.slice(Math.max(0, i - 3), i))) { const m = /^\/(?:[^\/\\\n[]|\\.|\[(?:[^\]\\]|\\.)*\])+\/[gimsuy]*/.exec(s.slice(i)); if (m) { i += m[0].length; continue; } }
      if (c === "{") { i = gez(s, i + 1, "}") + 1; continue; }
      if (c === '"' || c === "'") { let j = i + 1; while (s[j] !== c) j += s[j] === "\\" ? 2 : 1; l.add(s.slice(i + 1, j)); i = j + 1; continue; }
      if (c === "`") {
        let j = i + 1, y = "";
        while (s[j] !== "`") {
          if (s[j] === "\\") { y += s.slice(j, j + 2); j += 2; }
          else if (s[j] === "$" && s[j + 1] === "{") { j = gez(s, j + 2, "}") + 1; y += "{}"; }
          else y += s[j++];
        }
        l.add(y); i = j + 1; continue;
      }
      i++;
    }
    return i;
  };
  gez(js, 0);
  // Etiketli yazıdan etiketler atılır; Türkçe harfi olmayan ama cümle gibi duranlar da (ör. "Paket kaydedildi.") alınır, sınıf adları atlanır.
  return [...l].flatMap((x) => x.replace(/\\n/g, "\n").replace(/\\(["'`\\])/g, "$1").split(/<[^>]*>/)).map((x) => x.trim())
    .filter((x) => TR.test(x) || (/^[\p{L}{("][\p{L}\d ,.;:()'"{}%…→—·/-]* [\p{L}\d ,.;:()'"{}%…→—·/-]*$/u.test(x) && /\p{L}{4}/u.test(x) && !/\b(small|ghost|secondary|quiet|primary|strict|sans-serif|row|glass|drawing|active|sel|chip|light)\b/.test(x)));
}

/** C#: arayüze gidebilen Türkçe yazılar. Günlük satırları, metin işleme ve yalnız Windows'un gösterdiği yazılar atlanır. */
export function csYazilari() {
  const l = new Map(), atla = /[\\/](bin|obj|Alachemin\.Kur|Dubbing|Packs[\\/]BuiltIn)[\\/]|(Idioms|TurkishPostEdit|TurkishSuffix|PromptBuilder|DemoScript|TextTools|GemmaTranslator\.Prompt|Guards|Log|TrayIcon|OverlayWindow|QuickOverlays|StreamWindow|LocalServer|GameAudioSessions|Frame|GameGuess)\.cs$/;
  const gez = (k) => {
    for (const f of readdirSync(k, { withFileTypes: true })) {
      const p = join(k, f.name);
      if (f.isDirectory()) { if (!atla.test(p + "/")) gez(p); continue; }
      if (!p.endsWith(".cs") || atla.test(p)) continue;
      const ad = f.name;
      for (const satir of readFileSync(p, "utf8").split(/\r?\n/)) {
        if (/^\s*(\/\/|\*)/.test(satir) || /Log\.(Info|Warn|Error)\(|Log\?\.Invoke|Dil\.T\(|ShowBalloonTip|MessageBox/.test(satir)) continue;
        const s = satir.replace(/\s\/\/ .*$/, "");
        for (const m of s.matchAll(/(\$?)"((?:[^"\\]|\\.|(?<=\{[^}]*)"[^"]*"(?=[^{]*\}))*)"/g)) {
          const y = (m[1] ? m[2].replace(/\{(?:[^{}]|\{[^{}]*\})*\}/g, "{}") : m[2]).replace(/\\n/g, "\n").replace(/\\"/g, '"').trim();
          if (TR.test(y)) l.set(y, ad);
        }
      }
    }
  };
  gez(KOK);
  return l;
}
