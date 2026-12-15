// Edge sin ventana, manejado por CDP, para probar la página de la pizarra sin red. Lo usan spike.mjs y puente.mjs.
import { spawn } from "node:child_process";
import { createServer } from "node:http";
import { mkdtemp, readFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import { pathToFileURL } from "node:url";

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const types = { ".html": "text/html; charset=utf-8", ".js": "text/javascript", ".css": "text/css", ".woff2": "font/woff2", ".json": "application/json" };

/**
 * Abre Edge sin ventana. Con http, sirve la carpeta desde un origen propio (como el host virtual de WebView2) y bloquea
 * todo lo demás; sin él, la abre como file:// y sin red. initScript corre antes que la página (un puente falso, por ejemplo).
 * Devuelve open(archivo), run(expresión), send(método, params), log (lo que pasó) y close().
 */
export async function openEdge({ folder, http = false, initScript } = {}) {
  const edge = process.env.EDGE ?? "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe";
  folder = path.resolve(folder);
  let server, base;
  if (http) {
    server = createServer(async (req, res) => {
      try {
        const file = path.join(folder, decodeURIComponent(new URL(req.url, "http://x").pathname));
        if (!file.startsWith(folder)) throw new Error("fuera");
        const data = await readFile(file);
        res.writeHead(200, { "Content-Type": types[path.extname(file)] ?? "application/octet-stream" });
        res.end(data);
      } catch { res.writeHead(404); res.end(); }
    });
    await new Promise((r) => server.listen(0, "127.0.0.1", r));
    base = `http://127.0.0.1:${server.address().port}/`;
  }
  const port = 9300 + Math.floor(Math.random() * 500);
  const profile = await mkdtemp(path.join(tmpdir(), "pizarra-edge-"));
  const browser = spawn(edge, ["--headless=new", `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, "--no-first-run",
    "--no-default-browser-check", "--disable-extensions", "--window-size=1400,900", "about:blank"], { stdio: "ignore" });

  const close = async () => {
    try { ws?.close(); } catch {}
    server?.close();
    browser.kill();
    await sleep(500);
    await rm(profile, { recursive: true, force: true }).catch(() => {});
  };

  let ws;
  try {
    let targets;
    for (let i = 0; i < 50 && !targets; i++) {
      try { targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json(); } catch { await sleep(200); }
    }
    ws = new WebSocket(targets.find((t) => t.type === "page").webSocketDebuggerUrl);
    await new Promise((r, j) => { ws.onopen = r; ws.onerror = j; });
  } catch (e) {
    await close();
    throw e;
  }

  let seq = 0;
  const pending = new Map();
  const log = { internet: [], failed: [], console: [], exceptions: [], csp: [] };
  ws.onmessage = ({ data }) => {
    const m = JSON.parse(data);
    if (m.id && pending.has(m.id)) {
      const { resolve, reject } = pending.get(m.id);
      pending.delete(m.id);
      m.error ? reject(new Error(m.error.message)) : resolve(m.result);
      return;
    }
    const p = m.params;
    if (m.method === "Network.requestWillBeSent" && /^https?:/.test(p.request.url) && !(base && p.request.url.startsWith(base))) log.internet.push(p.request.url);
    if (m.method === "Network.loadingFailed") log.failed.push(p.errorText + (p.blockedReason ? ` (${p.blockedReason})` : ""));
    if (m.method === "Runtime.consoleAPICalled" && (p.type === "error" || p.type === "warning"))
      log.console.push(`${p.type}: ${p.args.map((a) => a.value ?? a.description ?? "").join(" ").slice(0, 300)}`);
    if (m.method === "Runtime.exceptionThrown") log.exceptions.push((p.exceptionDetails.exception?.description ?? p.exceptionDetails.text).slice(0, 300));
    if (m.method === "Log.entryAdded") {
      const t = p.entry.text.slice(0, 300);
      (/Content Security Policy/i.test(t) ? log.csp : log.console).push(`${p.entry.level}: ${t}`);
    }
  };
  const send = (method, params = {}) => new Promise((resolve, reject) => {
    const id = ++seq;
    pending.set(id, { resolve, reject });
    ws.send(JSON.stringify({ id, method, params }));
  });
  const run = async (expression, timeout = 30000) => {
    const r = await send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true, timeout });
    if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description ?? r.exceptionDetails.text);
    return r.result.value;
  };

  for (const domain of ["Network", "Runtime", "Log", "Page", "Performance"]) await send(`${domain}.enable`);
  if (http) await send("Network.setBlockedURLs", { urls: ["https://*", "*esm.sh*"] });
  else await send("Network.emulateNetworkConditions", { offline: true, latency: 0, downloadThroughput: -1, uploadThroughput: -1 });
  await send("Emulation.setDeviceMetricsOverride", { width: 1400, height: 900, deviceScaleFactor: 1, mobile: false });
  if (initScript) await send("Page.addScriptToEvaluateOnNewDocument", { source: initScript });

  /** Abre un archivo de la carpeta y espera a que Excalidraw esté listo (window.board.ready). */
  const open = async (file) => {
    for (const k of Object.keys(log)) log[k] = [];
    const started = Date.now();
    await send("Page.navigate", { url: http ? base + file : pathToFileURL(path.join(folder, file)).href });
    const ready = await run(`new Promise((res) => { const t0 = Date.now(); (function wait() {
      if (window.board) board.ready.then(() => res(true)); else if (Date.now() - t0 > 20000) res(false); else setTimeout(wait, 50); })(); })`, 25000);
    return { ready, ms: Date.now() - started };
  };

  return { open, run, send, log, close, base };
}
