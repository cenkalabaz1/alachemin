// Deneme amaçlı sahte "OpenAI uyumlu" sunucu. Gerçek çeviri yapmaz; gelen son satırı "[TR] ..." diye geri döner.
// Kullanım: node tools/sahte-llm.mjs [port=11555]   →  uygulamada sunucu adresi http://127.0.0.1:11555/v1
import http from "node:http";

const port = Number(process.argv[2] ?? 11555);
let count = 0;

http.createServer((req, res) => {
  let body = "";
  req.on("data", (c) => (body += c));
  req.on("end", () => {
    if (req.method !== "POST" || !req.url.endsWith("/chat/completions")) {
      res.writeHead(404).end();
      return;
    }
    const msg = JSON.parse(body).messages.at(-1).content;
    const line = msg.split("\n").at(-1);
    count++;
    console.log(`#${count} ${line}`);
    setTimeout(() => {
      res.writeHead(200, { "content-type": "application/json" });
      res.end(JSON.stringify({ choices: [{ message: { role: "assistant", content: `[TR] ${line}` } }] }));
    }, 150);
  });
}).listen(port, "127.0.0.1", () => console.log(`sahte LLM: http://127.0.0.1:${port}/v1`));
