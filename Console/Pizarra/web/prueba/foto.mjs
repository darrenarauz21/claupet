// Fotos de la pizarra para mirar el diseño (no es una prueba): a pantalla completa con la barra, señalando y con algo
// seleccionado, y dentro de un documento. Uso: node prueba/foto.mjs <carpeta de salida>.
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { openEdge } from "./edge.mjs";

const folder = path.join(path.dirname(fileURLToPath(import.meta.url)), "..", "salida");
const out = process.argv[2] ?? path.join(folder, "..", "fotos");
fs.mkdirSync(out, { recursive: true });

const initScript = `
  window.__sent = [];
  window.__listeners = [];
  window.chrome = window.chrome || {};
  window.chrome.webview = {
    postMessage: (m) => window.__sent.push(JSON.parse(JSON.stringify(m))),
    addEventListener: (type, f) => { if (type === "message") window.__listeners.push(f); },
  };
  window.__host = (m) => window.__listeners.forEach((f) => f({ data: m }));
`;

const edge = await openEdge({ folder, http: true, initScript });
const { run, send } = edge;
const host = (message) => run(`window.__host(${JSON.stringify(message)})`);
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const photo = async (name, width = 1400, height = 900) => {
  await send("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor: 1, mobile: false });
  await wait(500);
  const { data } = await send("Page.captureScreenshot", { format: "png" });
  fs.writeFileSync(path.join(out, name), Buffer.from(data, "base64"));
  console.log(path.join(out, name));
};

const elements = await (async () => {
  await edge.open("index-full.html");
  return run(`JSON.stringify(board.convertToExcalidrawElements([
    { type: "rectangle", id: "pago", x: 80, y: 60, width: 220, height: 380, roundness: { type: 3 }, backgroundColor: "#f8f6f1", fillStyle: "solid",
      label: { text: "Pago" } },
    { type: "rectangle", id: "error", x: 460, y: 60, width: 220, height: 380, roundness: { type: 3 }, strokeColor: "#e8704f", label: { text: "No se pudo cobrar" } },
    { type: "arrow", id: "flecha", x: 300, y: 300, width: 160, height: -60, start: { id: "pago" }, end: { id: "error" }, label: { text: "si falla" } },
  ], { regenerateIds: false }))`);
})();
const scene = JSON.stringify({ type: "excalidraw", version: 2, source: "claupet", elements: JSON.parse(elements), appState: {}, files: {} });

try {
  await host({ t: "scene", scene, editable: true, needsPreview: false, title: "Flujo de pago" });
  await wait(800);
  const claude = { id: "a1", name: "Claude", initial: "C", color: "#D97757", folder: "pagos" };
  await host({ t: "ask", visible: true, placeholder: "Pídale algo a Claude", chosen: [claude], all: [{ ...claude, on: true, sub: "pagos" }],
    sessions: [{ ...claude, status: "busy", step: "Dibuja: Error de pago" }] });
  await run(`board.api.updateScene({ appState: { selectedElementIds: { pago: true } } })`);
  await photo("completa.png");
  await photo("completa-angosta.png", 900, 700);
  await run(`board.api.updateScene({ appState: { selectedElementIds: {} } })`);

  // Hablando por el micrófono, con la respuesta de otra sesión (y su «Deshacer») y la pregunta de deshacer arriba.
  await host({ t: "ask", visible: true, placeholder: "Pídale algo a Claude", chosen: [claude], all: [{ ...claude, on: true, sub: "pagos" }],
    sessions: [{ ...claude, status: "done", reply: "Listo: dibujé la pantalla de error y la uní con el pago." }] });
  await host({ t: "mic", state: 2, text: "ahora agrega un botón para reintentar" });
  await host({ t: "undo", state: "confirm", by: "Claude", count: 3, conflicts: 1 });
  await photo("voz-y-deshacer.png");
  await host({ t: "mic", state: 0 });
  await run(`[...document.querySelectorAll(".cp-toast button")].find((b) => b.textContent === "Cancelar")?.click()`);
  await run(`document.querySelector('.cp-composer [aria-label^="Señalar"]').click()`);
  await run(`document.querySelector(".cp-pointing").setPointerCapture = () => {}`);
  for (const [type, x, y] of [["pointerdown", 760, 120], ["pointermove", 1000, 300], ["pointerup", 1000, 300]])
    await run(`document.querySelector(".cp-pointing").dispatchEvent(new PointerEvent("${type}", { bubbles: true, clientX: ${x}, clientY: ${y}, pointerId: 1 }))`);
  await photo("senalada.png");

  // Explicando: el segundo paso, con su subtítulo y lo iluminado.
  await run(`localStorage.setItem("claupet.pizarra.voz", "0")`);
  const explained = JSON.stringify({ ...JSON.parse(scene), claupetSteps: { by: "Claude", at: 1, steps: [
    { title: "El pago", text: "La persona revisa su pedido y paga con la tarjeta.", ids: ["pago"] },
    { title: "Si falla: pantalla de error", text: "Si el cobro falla, la persona ve por qué y reintenta sin volver a escribir la tarjeta.", ids: ["error"] },
    { title: "Reintentar", text: "Reintentar usa la tarjeta guardada.", ids: ["error", "flecha"] },
  ] } });
  await host({ t: "scene", scene: explained, editable: true, needsPreview: false, title: "Flujo de pago" });
  await wait(400);
  await photo("con-explicacion.png");
  await run(`board.present(1)`);
  await wait(1200);
  await run(`document.querySelector(".cp-pplay").click()`); // en pausa, para la foto
  await photo("explicando.png");
  await run(`window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }))`);

  // Del tamaño que tiene dentro de un documento desde que se abre (como en la Console).
  await send("Emulation.setDeviceMetricsOverride", { width: 900, height: 520, deviceScaleFactor: 1, mobile: false });
  await edge.open("index.html");
  await send("Emulation.setDeviceMetricsOverride", { width: 900, height: 520, deviceScaleFactor: 1, mobile: false });
  await host({ t: "scene", scene: explained, editable: true, needsPreview: false, title: "Flujo de pago" });
  await photo("documento.png", 900, 520);
  await run(`document.querySelector(".cp-board").dispatchEvent(new MouseEvent("dblclick", { bubbles: true }))`);
  await run(`board.api.updateScene({ appState: { selectedElementIds: { error: true } } })`);
  await photo("documento-dibujando.png", 900, 520);
} finally {
  await edge.close();
}
