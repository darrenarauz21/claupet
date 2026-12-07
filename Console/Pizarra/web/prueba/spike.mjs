// Prueba de concepto de la pizarra (etapa 0): abre la página en Edge sin ventana, SIN RED, y mide lo que importa.
// Uso: npm run build && npm run spike (como file://) o node prueba/spike.mjs --http (desde un origen propio, como el host
// virtual de WebView2). Deja los resultados en salida-prueba/.
import { mkdir, writeFile, stat } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { openEdge } from "./edge.mjs";

const here = path.dirname(fileURLToPath(import.meta.url));
const web = path.join(here, "..");
const out = path.join(web, "salida");
const report = path.join(web, "salida-prueba");
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const viaHttp = process.argv.includes("--http");

await mkdir(report, { recursive: true });
const edge = await openEdge({ folder: out, http: viaHttp });
const { open, run, send, log } = edge;
const resetLog = () => { for (const k of Object.keys(log)) log[k] = []; };
const snapshotLog = () => JSON.parse(JSON.stringify(log));
const results = { when: new Date().toISOString() };
try {
  // 1. Carga sin internet, con las fuentes de la carpeta.
  const load = await open("index.html");
  await run(`(async () => {
    const els = board.convertToExcalidrawElements([
      { type: "rectangle", x: 80, y: 80, width: 260, height: 120, label: { text: "Pantalla de pago" } },
      { type: "ellipse", x: 420, y: 90, width: 160, height: 100 },
      { type: "arrow", x: 340, y: 140, width: 80, height: 0 },
      { type: "text", x: 80, y: 260, text: "Hola, pizarra: \u00e1\u00e9\u00ed\u00f3\u00fa \u00f1 \u00bf?", fontSize: 28 },
      { type: "text", x: 80, y: 320, text: "Nunito", fontSize: 24, fontFamily: 6 },
      { type: "text", x: 80, y: 360, text: "Cascadia", fontSize: 24, fontFamily: 3 },
    ]);
    board.api.updateScene({ elements: els });
    await new Promise((r) => setTimeout(r, 1500));
    await document.fonts.ready;
  })()`);
  const fonts = await run(`[...document.fonts].filter((f) => f.status !== "unloaded").map((f) => f.family + ": " + f.status)`);
  const shot = await send("Page.captureScreenshot", { format: "png" });
  await writeFile(path.join(report, viaHttp ? "origen-propio.png" : "sin-internet.png"), Buffer.from(shot.data, "base64"));
  results.load = { ...load, fonts: [...new Set(fonts)], log: snapshotLog() };

  // 2. Exportar: SVG (con las fuentes adentro) y PNG, sin internet. Es lo que verá el agente.
  resetLog();
  results.export = await run(`(async () => {
    const elements = board.api.getSceneElements(), appState = board.api.getAppState(), files = board.api.getFiles();
    let t = performance.now();
    const svg = await board.exportToSvg({ elements, appState: { ...appState, exportEmbedScene: false }, files });
    const svgMs = performance.now() - t, svgText = svg.outerHTML;
    t = performance.now();
    const png = await board.exportToBlob({ elements, appState, files, mimeType: "image/png" });
    return { svgKB: Math.round(svgText.length / 1024), svgMs: Math.round(svgMs), svgEmbedsFont: svgText.includes("@font-face"),
      pngKB: Math.round(png.size / 1024), pngMs: Math.round(performance.now() - t) };
  })()`, 60000);
  results.export.log = snapshotLog();

  // 3. Mermaid a Excalidraw sin internet: qué tipos quedan como elementos y cuáles como imagen.
  resetLog();
  results.mermaid = await run(`(async () => {
    const samples = {
      flujo: "flowchart LR\\n A[Pago] -->|si falla| B[Error] --> C[Reintentar]",
      secuencia: "sequenceDiagram\\n Persona->>App: Pagar\\n App->>Banco: Cobrar\\n Banco-->>App: Rechazado",
      clases: "classDiagram\\n class Pedido { +total }\\n Pedido --> Pago",
      estados: "stateDiagram-v2\\n [*] --> Pendiente\\n Pendiente --> Pagado",
      er: "erDiagram\\n PEDIDO ||--o{ PAGO : tiene",
      gantt: "gantt\\n title Plan\\n section A\\n Tarea :a1, 2026-12-08, 3d",
      torta: "pie\\n \\"A\\" : 40\\n \\"B\\" : 60",
    };
    const out = {};
    for (const [name, code] of Object.entries(samples)) {
      try {
        const t = performance.now();
        const r = await board.parseMermaidToExcalidraw(code);
        const kinds = [...new Set(r.elements.map((e) => e.type))];
        out[name] = { elements: r.elements.length, kinds, image: Object.keys(r.files ?? {}).length > 0, ms: Math.round(performance.now() - t) };
      } catch (e) { out[name] = { error: String(e).slice(0, 200) }; }
    }
    return out;
  })()`, 60000);
  results.mermaid.log = snapshotLog();

  // 4. Animar 200 elementos durante 3 s: con updateScene (Excalidraw redibuja) y con una capa SVG encima.
  results.animation = await run(`(async () => {
    const base = board.convertToExcalidrawElements(Array.from({ length: 200 }, (_, i) => ({
      type: i % 3 ? "rectangle" : "ellipse", x: (i % 20) * 60, y: Math.floor(i / 20) * 60, width: 44, height: 44 })));
    board.api.updateScene({ elements: base });
    await new Promise((r) => setTimeout(r, 500));
    const measure = (step) => new Promise((resolve) => {
      const times = []; let last = 0, frame = 0; const t0 = performance.now();
      function tick(now) {
        if (last) times.push(now - last); last = now; step(frame++);
        if (now - t0 < 3000) requestAnimationFrame(tick);
        else { times.sort((a, b) => a - b); const avg = times.reduce((a, b) => a + b, 0) / times.length;
          resolve({ frames: times.length, fps: Math.round(1000 / avg), p95ms: Math.round(times[Math.floor(times.length * 0.95)] * 10) / 10 }); }
      }
      requestAnimationFrame(tick);
    });
    const scene = await measure((f) => {
      board.api.updateScene({ elements: base.map((e, i) => ({ ...e, x: e.x + Math.sin((f + i) / 10) * 20, version: e.version + f + 1, versionNonce: (f * 7919 + i) | 0 })) });
    });
    board.api.updateScene({ elements: base });
    const layer = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    layer.setAttribute("style", "position:fixed;inset:0;width:100%;height:100%;pointer-events:none");
    const rects = Array.from({ length: 200 }, (_, i) => { const r = document.createElementNS(layer.namespaceURI, "rect");
      r.setAttribute("width", 44); r.setAttribute("height", 44); r.setAttribute("fill", "none"); r.setAttribute("stroke", "#D97757"); layer.appendChild(r); return r; });
    document.body.appendChild(layer);
    const overlay = await measure((f) => rects.forEach((r, i) =>
      r.setAttribute("transform", "translate(" + ((i % 20) * 60 + Math.sin((f + i) / 10) * 20) + "," + (Math.floor(i / 20) * 60 + 100) + ")")));
    layer.remove();
    return { updateScene: scene, svgLayer: overlay };
  })()`, 30000);
  const metrics = await send("Performance.getMetrics");
  const pick = (n) => Math.round((metrics.metrics.find((m) => m.name === n)?.value ?? 0) / 1024 / 1024);
  results.memory = { jsHeapUsedMB: pick("JSHeapUsedSize"), jsHeapTotalMB: pick("JSHeapTotalSize") };

  // 5. La misma página con una CSP estricta.
  const csp = await open("index-csp.html");
  await sleep(1000);
  results.csp = { ...csp, log: snapshotLog() };

  // Tamaños.
  const size = async (f) => Math.round((await stat(path.join(out, f))).size / 1024);
  results.sizeKB = { js: await size("pizarra.js"), css: await size("pizarra.css") };

  results.origin = viaHttp ? "http (origen propio)" : "file://";
  await writeFile(path.join(report, viaHttp ? "resultados-http.json" : "resultados.json"), JSON.stringify(results, null, 2));
  console.log(JSON.stringify(results, null, 2));
} finally {
  await edge.close();
}
