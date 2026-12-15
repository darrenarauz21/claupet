// La página de la pizarra de Claupet Canvas: Excalidraw y el puente con la Console.
//
// La Console (CanvasPane) manda {t:"scene", scene, editable, needsPreview, title} con el contenido de la pizarra,
// {t:"done"}, {t:"flush"} y {t:"shot", id, of, area} (una captura para un agente); la página responde {t:"ready"},
// {t:"save", scene, png} cuando la persona dibujó, {t:"preview", scene, png} si la pizarra no tenía imagen, {t:"editing",
// on}, {t:"expand"} (verla entera), {t:"wheel", dy} (la rueda que la pizarra no usó, para que el documento se desplace)
// y {t:"shot", id, png}. La barra para pedir y «Señalar» tienen sus mensajes en ask.js.
//
// Dos modos (cfg.mode): "inline", dentro de un documento, una tarjeta con su cabecera que con doble clic se dibuja; y
// "full", la pizarra a pantalla completa, siempre para dibujar, con la barra para pedir. La página nunca sale a
// internet: las fuentes van al lado (build.mjs) y la vista bloquea todo lo demás.
import React from "react";
import { createRoot } from "react-dom/client";
import {
  Excalidraw,
  MainMenu,
  CaptureUpdateAction,
  convertToExcalidrawElements,
  exportToBlob,
  exportToSvg,
  restoreElements,
  serializeAsJSON,
} from "@excalidraw/excalidraw";
import { parseMermaidToExcalidraw } from "@excalidraw/mermaid-to-excalidraw";
import "@excalidraw/excalidraw/index.css";
import "./claupet.css";
import { AskLayer, askAbout, askMessage, askNow, onScroll } from "./ask.js";
import { Rail, SelectionBar, selectionBox } from "./rail.js";
import { Player, presentScroll, readSteps, said } from "./present.js";

const cfg = (() => {
  try { return JSON.parse(document.getElementById("cfg")?.textContent ?? "{}"); } catch { return {}; }
})();
const spanish = (cfg.lang ?? "es").startsWith("es");
const full = cfg.mode === "full";
// El fondo de una pizarra nueva: el papel claro de Claupet. En oscuro, Excalidraw lo invierte y queda casi como la Console.
const paper = /^#[0-9a-f]{6}$/i.test(cfg.paper ?? "") ? cfg.paper : "#F8F6F1";
const text = spanish
  ? {
    board: "Pizarra", open: "Abrir", openTip: "Verla a pantalla completa", done: "Listo", empty: "Pizarra vacía", start: "Doble clic para empezar",
    hint: "Doble clic para dibujar",
    tools: {
      selection: "Seleccionar", hand: "Mover la vista", rectangle: "Rectángulo", ellipse: "Elipse", diamond: "Rombo", arrow: "Flecha", line: "Línea",
      freedraw: "Lápiz", text: "Texto", image: "Imagen", frame: "Marco", eraser: "Borrador", laser: "Puntero láser",
      style: "Estilo: color, trazo y texto",
    },
    ask: "Preguntar", explain: "Explicar", improve: "Mejorar",
    explainPrompt: "Explícame lo seleccionado paso a paso en la pizarra (board_present): qué es, cómo se relaciona con lo demás y qué le falta.",
    explainTip: (by, n) => `${by || "La IA"} la explica en ${n === 1 ? "1 paso" : `${n} pasos`}`,
    of: (i, n) => `${i} de ${n}`, prev: "Anterior · ←", next: "Siguiente · →", pause: "Pausa · Espacio", play: "Seguir · Espacio",
    replay: "Desde el comienzo", mute: "Sin voz", unmute: "Con voz", exit: "Salir",
    improvePrompt: "Mejora lo seleccionado: ordénalo, alinéalo y hazlo más claro, sin cambiar lo que dice.",
    who: "Trabajan en esta pizarra", whoTip: "A quién se le pide", chooseAgents: "Elegir agentes", agents: (n) => `${n} agentes`,
    newSession: "Nueva sesión para esta pizarra", permission: "necesita su permiso", answer: "Responder", thinking: "pensando…",
    stop: "Detener", close: "Cerrar", selectionTip: "Va con el pedido: lo que tiene seleccionado",
    elements: (n) => (n === 1 ? "1 elemento" : `${n} elementos`), here: "Aquí", zone: "Zona", point: "Punto",
    placeTip: "Va con el pedido: dónde quiere que dibuje", remove: "Quitar",
    pointTip: "Señalar dónde (clic: un punto; arrastrar: una zona)", pointHint: "Haga clic en un punto o arrastre una zona · Esc para cancelar",
    send: "Enviar · Enter",
    mic: "Hablar", micStop: "Terminar", listening: "Escuchando…",
    undo: "Deshacer", undoTip: "Deshacer lo que hizo en este pedido", undoMenu: "Deshacer lo último de la IA", theAi: "la IA",
    undone: (by, n) => `Se deshizo lo último de ${by}: ${n === 1 ? "1 elemento" : `${n} elementos`}.`,
    nothingToUndo: "No hay nada de la IA para deshacer aquí.",
    undoConflict: (by, n, c) => `${by} cambió ${n === 1 ? "1 elemento" : `${n} elementos`} y ${c === 1 ? "uno se volvió" : `${c} se volvieron`} a tocar después. ¿Qué se deshace?`,
    undoSafe: "Solo lo demás", undoAll: "Todo", cancel: "Cancelar",
  }
  : {
    board: "Whiteboard", open: "Open", openTip: "Full screen", done: "Done", empty: "Empty whiteboard", start: "Double-click to start",
    hint: "Double-click to draw",
    tools: {
      selection: "Select", hand: "Move the view", rectangle: "Rectangle", ellipse: "Ellipse", diamond: "Diamond", arrow: "Arrow", line: "Line",
      freedraw: "Pencil", text: "Text", image: "Image", frame: "Frame", eraser: "Eraser", laser: "Laser pointer",
      style: "Style: color, stroke and text",
    },
    ask: "Ask", explain: "Explain", improve: "Improve",
    explainPrompt: "Explain the selection to me step by step on the whiteboard (board_present): what it is, how it relates to the rest and what it is missing.",
    explainTip: (by, n) => `${by || "The AI"} explains it in ${n === 1 ? "1 step" : `${n} steps`}`,
    of: (i, n) => `${i} of ${n}`, prev: "Previous · ←", next: "Next · →", pause: "Pause · Space", play: "Continue · Space",
    replay: "From the start", mute: "Mute", unmute: "Voice on", exit: "Exit",
    improvePrompt: "Improve the selection: tidy it, align it and make it clearer, without changing what it says.",
    who: "Working on this whiteboard", whoTip: "Who you ask", chooseAgents: "Choose agents", agents: (n) => `${n} agents`,
    newSession: "New session for this whiteboard", permission: "needs your permission", answer: "Answer", thinking: "thinking…",
    stop: "Stop", close: "Close", selectionTip: "Goes with the request: your selection",
    elements: (n) => (n === 1 ? "1 element" : `${n} elements`), here: "Here", zone: "Zone", point: "Point",
    placeTip: "Goes with the request: where you want it drawn", remove: "Remove",
    pointTip: "Point where (click: a point; drag: a zone)", pointHint: "Click a point or drag a zone · Esc to cancel",
    send: "Send · Enter",
    mic: "Speak", micStop: "Finish", listening: "Listening…",
    undo: "Undo", undoTip: "Undo what it did for this request", undoMenu: "Undo the AI's last change", theAi: "the AI",
    undone: (by, n) => `Undid ${by}'s last change: ${n === 1 ? "1 element" : `${n} elements`}.`,
    nothingToUndo: "Nothing from the AI to undo here.",
    undoConflict: (by, n, c) => `${by} changed ${n === 1 ? "1 element" : `${n} elements`} and ${c === 1 ? "one was" : `${c} were`} changed again afterwards. What should be undone?`,
    undoSafe: "Only the rest", undoAll: "All of it", cancel: "Cancel",
  };
document.body.classList.add(full ? "full" : "inline");

const webview = window.chrome?.webview;
const post = (message) => webview?.postMessage(message);

let markReady;
const board = (window.board = {
  api: null,
  ready: new Promise((resolve) => (markReady = resolve)),
  convertToExcalidrawElements,
  exportToSvg,
  exportToBlob,
  parseMermaidToExcalidraw,
});

// Lo último que se sabe guardado: lo que llegó de la Console o lo que se le mandó. Así no se guarda lo mismo otra vez.
let known = null;
let editable = true;
let saveTimer = 0;
let editing = false;
let setEditingState = () => {};
let setEmptyState = () => {};
// La explicación por pasos que tiene la pizarra (board_present), y desde qué paso se reproduce (null: no se reproduce).
let steps = null;
let presenting = null;
let setStepsInfo = () => {};
let setPresentingState = () => {};
/** Reproduce la explicación desde ese paso. */
function startPresent(from = 0) {
  if (!steps || !board.api) return;
  setStepsInfo({ ...steps, fresh: false });
  setPresentingState(from);
}
// Para las pruebas (prueba/puente.mjs): si se está dibujando y si se puede, y si se explica.
board.state = () => ({ editing, editable, full, presenting });
board.present = startPresent;

const sceneOf = (api) => serializeAsJSON(api.getSceneElementsIncludingDeleted(), api.getAppState(), api.getFiles(), "local");

/** La imagen de la pizarra (PNG en un data URI, en claro como el papel), o null si está vacía. */
const png = (api) => pngOf(api, api.getSceneElements());

/** La imagen de esos elementos (PNG en un data URI), o null si no hay ninguno. */
async function pngOf(api, elements) {
  if (elements.length === 0) return null;
  const blob = await exportToBlob({
    elements,
    files: api.getFiles(),
    appState: { ...api.getAppState(), exportBackground: true, exportWithDarkMode: false },
    mimeType: "image/png",
    exportPadding: 16,
    getDimensions: (width, height) => {
      const scale = Math.min(2, 2000 / Math.max(width, height, 1));
      return { width: width * scale, height: height * scale, scale };
    },
  });
  return await new Promise((resolve) => {
    const reader = new FileReader();
    reader.onload = () => resolve(typeof reader.result === "string" ? reader.result : null);
    reader.onerror = () => resolve(null);
    reader.readAsDataURL(blob);
  });
}

async function save() {
  clearTimeout(saveTimer);
  saveTimer = 0;
  const api = board.api;
  if (!api || !editable) return;
  // Con un agente dibujando (elementos a medio mostrar), se guarda al terminar.
  if (drawing()) {
    saveTimer = setTimeout(save, 600);
    return;
  }
  const scene = sceneOf(api);
  if (scene === known) return;
  known = scene;
  unsaved = false;
  setEmptyState(api.getSceneElements().length === 0);
  post({ t: "save", scene, png: await png(api).catch(() => null) });
}

// Lo último que llegó de la Console, tal cual: no se vuelve a cargar lo mismo.
let received = null;
// Si ya se cargó algo: la primera carga no se anima, se ajusta la vista y lo que trae no es nuevo.
let loaded = false;
// Lo que la persona dibujó y todavía no se guardó quedó en la página al unir: lo guardado no lo trae.
let unsaved = false;
const author = (e) => e.customData?.claupetAuthor ?? null;
const newer = (a, b) => a.version > b.version || (a.version === b.version && a.versionNonce < b.versionNonce);

/**
 * Lo que llega de la Console (la pizarra guardada, con lo que dibujaron los agentes) se une a lo que hay en la página,
 * elemento por elemento: de cada uno queda la versión más nueva, y lo que la persona dibujó y todavía no se guardó se
 * conserva. Lo nuevo de un agente se dibuja trazo a trazo, con su cursor.
 */
async function load(message) {
  const api = board.api;
  if (!api) return;
  editable = message.editable !== false;
  // Una versión vieja no se dibuja; a pantalla completa se dibuja siempre. Dentro del documento, lo que llega (de un
  // agente) no saca a la persona de lo que está dibujando.
  if (!editable) setEditingState(false);
  else if (full) setEditingState(true);
  if (message.colors && typeof message.colors === "object") Object.assign(colors, message.colors);
  if (typeof message.title === "string") setTitleState(message.title);
  if (message.scene === received) return;
  received = message.scene;
  let data;
  try { data = JSON.parse(message.scene); } catch { return; }
  // Antes de esperar las fuentes: si llegan dos seguidas, la primera es la que llegó primero. No se mira known: a
  // pantalla completa, empezar a dibujar (arriba) ya lo llenó.
  const first = !loaded;
  loaded = true;
  const files = data.files && typeof data.files === "object" ? Object.values(data.files) : [];
  if (files.length > 0) api.addFiles(files);
  const appState = data.appState ?? {};
  // Con las fuentes ya cargadas, los textos que armó un agente se miden bien (si no, quedan cortados).
  await Promise.all(["20px Excalifont", "20px Nunito"].map((f) => document.fonts.load(f).catch(() => null)));
  const incoming = restoreElements(Array.isArray(data.elements) ? data.elements : [], null, { repairBindings: true, refreshDimensions: true });
  // La explicación: si llegó una nueva (de un agente), a pantalla completa empieza sola cuando termina de dibujarse lo
  // que llegó, salvo que la persona esté usando la pizarra; si no, el botón «Explicar» la anuncia.
  const next = readSteps(data);
  const fresh = !!next && !first && (steps?.at ?? -1) !== next.at;
  steps = next;
  setStepsInfo(next ? { ...next, fresh } : null);
  if (!next && presenting !== null) setPresentingState(null);
  if (fresh && full && Date.now() - touched > 4000) {
    const when = () => { if (drawing()) setTimeout(when, 200); else if (steps === next) startPresent(0); };
    setTimeout(when, 0);
  }
  const local = new Map(api.getSceneElementsIncludingDeleted().map((e) => [e.id, e]));
  const merged = [];
  const arrived = [];
  for (const e of incoming) {
    const mine = local.get(e.id);
    if (mine && !newer(e, mine)) {
      merged.push(mine);
      if (newer(mine, e)) unsaved = true;
    } else {
      merged.push(e);
      if (!first && !e.isDeleted && author(e)) arrived.push(e);
    }
    local.delete(e.id);
  }
  // Lo de la persona que todavía no se guardó.
  for (const mine of local.values()) {
    merged.push(mine);
    unsaved = true;
  }
  const shown = animate(arrived, merged);
  api.updateScene({
    elements: shown,
    appState: { viewBackgroundColor: appState.viewBackgroundColor ?? paper, gridSize: appState.gridSize ?? null },
    captureUpdate: CaptureUpdateAction.NEVER,
  });
  settle(api);
  const count = api.getSceneElements().length;
  setEmptyState(count === 0);
  if (first && count > 0) api.scrollToContent(undefined, { fitToContent: true, animate: false });
  if (message.needsPreview) {
    await document.fonts.ready;
    const image = await png(api).catch(() => null);
    if (image) post({ t: "preview", scene: message.scene, png: image });
  }
}

/**
 * Lo que hay pasa a ser lo guardado, salvo que quede algo de la persona sin guardar: eso se guarda ahora (con lo que
 * trajo la Console, unido).
 */
function settle(api) {
  if (drawing()) return;
  if (!unsaved) known = sceneOf(api);
  else if (editing) {
    clearTimeout(saveTimer);
    saveTimer = setTimeout(save, 300);
  }
}

// ── Lo que dibuja un agente: trazo a trazo, con su cursor ───────────────────────────────

/** El color de cada agente (lo manda la Console: el mismo de sus avatares). */
const colors = {};
const reduced = matchMedia("(prefers-reduced-motion: reduce)").matches;
// La última vez que la persona tocó la pizarra: mientras tanto, la vista no se mueve sola.
let touched = 0;
for (const type of ["pointerdown", "wheel", "keydown"]) window.addEventListener(type, () => (touched = Date.now()), { capture: true });

const queue = [];
let running = false;
// Mientras se anima lo que dibujó un agente no se guarda: hay elementos a medio mostrar.
const drawing = () => running || queue.length > 0;

/**
 * Esconde lo nuevo de los agentes (y lo que va dentro, como sus etiquetas) para mostrarlo dibujándose; devuelve los
 * elementos como deben quedar ahora. Sin movimiento (prefers-reduced-motion), aparece de una vez.
 */
function animate(arrived, merged) {
  const units = arrived.filter((e) => !e.containerId);
  if (reduced || units.length === 0) {
    for (const e of units) point(author(e), e);
    return merged;
  }
  const hidden = new Set();
  for (const e of units) {
    hidden.add(e.id);
    for (const b of e.boundElements ?? []) if (b.type === "text") hidden.add(b.id);
  }
  const byId = new Map(merged.map((e) => [e.id, e]));
  for (const e of units) queue.push({ id: e.id, author: author(e), parts: [e.id, ...(e.boundElements ?? []).filter((b) => b.type === "text").map((b) => b.id)] });
  // Empieza cuando ya están en la escena (load los pone justo después).
  if (!running) {
    running = true;
    setTimeout(run, 0);
  }
  return merged.map((e) => (hidden.has(e.id) && byId.get(e.id) === e ? { ...e, opacity: 0, claupetOpacity: e.opacity } : e));
}

/** El cursor del agente, con su nombre y su color, sobre ese elemento (los cursores de colaboración de Excalidraw). */
const pointers = new Map();
let pointerTimer = 0;
function point(name, element) {
  if (!name || !board.api) return;
  const color = colors[name] ?? "#D97757";
  const [x, y] = [element.x + Math.max(element.width, 0) / 2, element.y + Math.max(element.height, 0) / 2];
  pointers.set(name, { username: name, color: { background: color, stroke: color }, pointer: { x, y, tool: "pointer" }, isCurrentUser: false });
  board.api.updateScene({ collaborators: new Map(pointers), captureUpdate: CaptureUpdateAction.NEVER });
  clearTimeout(pointerTimer);
  // Un rato después de su último trazo, el cursor se va.
  pointerTimer = setTimeout(() => {
    pointers.clear();
    board.api?.updateScene({ collaborators: new Map(), captureUpdate: CaptureUpdateAction.NEVER });
  }, 2600);
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function run() {
  while (queue.length > 0) {
    const item = queue.shift();
    const api = board.api;
    const elements = api.getSceneElementsIncludingDeleted();
    const parts = item.parts.map((id) => elements.find((e) => e.id === id)).filter(Boolean);
    const main = parts[0];
    if (!main) continue;
    point(item.author, main);
    // Si no se ve y la persona no está tocando la pizarra, la vista va hacia él.
    if (Date.now() - touched > 4000 && !visible(api, main)) api.scrollToContent(main, { animate: true, duration: 450 });
    // Con muchos en cola, más rápido.
    const ms = queue.length > 8 ? 140 : 420;
    await draw(api, parts, ms).catch(() => null);
    reveal(api, item.parts);
  }
  running = false;
  if (board.api) settle(board.api);
}

function visible(api, e) {
  const s = api.getAppState();
  const z = s.zoom.value;
  const left = -s.scrollX, top = -s.scrollY, right = left + s.width / z, bottom = top + s.height / z;
  return e.x + e.width > left && e.x < right && e.y + e.height > top && e.y < bottom;
}

/** Muestra esos elementos como estaban (vuelve su opacidad), sin cambiar su versión. */
function reveal(api, ids) {
  const set = new Set(ids);
  api.updateScene({
    elements: api.getSceneElementsIncludingDeleted().map((e) => {
      if (!set.has(e.id) || e.claupetOpacity === undefined) return e;
      const { claupetOpacity, ...rest } = e;
      return { ...rest, opacity: claupetOpacity };
    }),
    captureUpdate: CaptureUpdateAction.NEVER,
  });
}

/** Dibuja el elemento sobre la pizarra, trazo a trazo, en una capa SVG encima del lienzo; luego la capa se va. */
async function draw(api, parts, ms) {
  const s = api.getAppState();
  const shown = parts.map((e) => ({ ...e, opacity: e.claupetOpacity ?? 100 }));
  const svg = await exportToSvg({
    elements: shown,
    appState: { ...s, exportBackground: false, exportWithDarkMode: s.theme === "dark", exportEmbedScene: false },
    files: api.getFiles(),
    exportPadding: 0,
    skipInliningFonts: true,
  });
  // Dónde va: la esquina de arriba a la izquierda de lo que ocupa, en la vista.
  let minX = Infinity, minY = Infinity;
  for (const e of shown) {
    const xs = e.points ? e.points.map((p) => e.x + p[0]) : [e.x, e.x + e.width];
    const ys = e.points ? e.points.map((p) => e.y + p[1]) : [e.y, e.y + e.height];
    minX = Math.min(minX, ...xs);
    minY = Math.min(minY, ...ys);
  }
  const z = s.zoom.value;
  const layer = document.createElement("div");
  layer.className = "claupet-drawing";
  layer.style.left = `${(minX + s.scrollX) * z + s.offsetLeft - (document.getElementById("root").getBoundingClientRect().left)}px`;
  layer.style.top = `${(minY + s.scrollY) * z + s.offsetTop - (document.getElementById("root").getBoundingClientRect().top)}px`;
  layer.style.transform = `scale(${z})`;
  layer.appendChild(svg);
  document.getElementById("root").appendChild(layer);
  const paths = [...svg.querySelectorAll("path, line, polyline, polygon, ellipse, rect, circle")];
  for (const p of paths) {
    const length = typeof p.getTotalLength === "function" ? p.getTotalLength() : 0;
    if (length > 0) {
      p.style.strokeDasharray = `${length}`;
      p.style.strokeDashoffset = `${length}`;
    }
    p.style.fillOpacity = "0";
  }
  for (const t of svg.querySelectorAll("text")) t.style.opacity = "0";
  layer.getBoundingClientRect(); // que el navegador tome el comienzo antes de animar
  for (const p of paths) {
    p.style.transition = `stroke-dashoffset ${ms}ms cubic-bezier(.4,0,.2,1), fill-opacity ${ms / 2}ms ease-out ${ms / 2}ms`;
    p.style.strokeDashoffset = "0";
    p.style.fillOpacity = "";
  }
  for (const t of svg.querySelectorAll("text")) {
    t.style.transition = `opacity ${Math.round(ms * 0.6)}ms ease-out ${Math.round(ms * 0.5)}ms`;
    t.style.opacity = "1";
  }
  await sleep(ms + 80);
  layer.remove();
}

// Lo que la persona tiene seleccionado, para que el pedido a la IA lo lleve: se avisa cuando cambia.
let selected = "";
let selectionTimer = 0;
function selection(ids) {
  const now = Object.keys(ids ?? {}).filter((id) => ids[id]).sort().join(",");
  if (now === selected) return;
  selected = now;
  clearTimeout(selectionTimer);
  selectionTimer = setTimeout(() => post({ t: "selection", ids: selected ? selected.split(",") : [] }), 200);
}

const h = React.createElement;
const icon = (d) => h("svg", { viewBox: "0 0 24 24", "aria-hidden": true }, h("path", { d }));
const expand = "M9,4 H4 V9 M15,4 H20 V9 M9,20 H4 V15 M15,20 H20 V15";

// ── Capturas para los agentes (board_screenshot) ─────────────────────────────────────────

/** Lo que se ve ahora (el lienzo, sin lo de la interfaz), hasta 1600 px de lado: PNG en un data URI. */
function viewPng() {
  const canvas = document.querySelector("canvas.excalidraw__canvas.static");
  if (!canvas || canvas.width === 0 || canvas.height === 0) return null;
  const scale = Math.min(1, 1600 / Math.max(canvas.width, canvas.height));
  if (scale === 1) return canvas.toDataURL("image/png");
  const small = document.createElement("canvas");
  small.width = Math.round(canvas.width * scale);
  small.height = Math.round(canvas.height * scale);
  small.getContext("2d").drawImage(canvas, 0, 0, small.width, small.height);
  return small.toDataURL("image/png");
}

/** Si el elemento toca esa zona (un punto cuenta como una zona de 400 × 300 a su alrededor). */
function touches(e, a) {
  const [x, y, w, hh] = a.width > 0 || a.height > 0 ? [a.x, a.y, a.width, a.height] : [a.x - 200, a.y - 150, 400, 300];
  const xs = e.points ? e.points.map((p) => e.x + p[0]) : [e.x, e.x + e.width];
  const ys = e.points ? e.points.map((p) => e.y + p[1]) : [e.y, e.y + e.height];
  return Math.max(...xs) >= x && Math.min(...xs) <= x + w && Math.max(...ys) >= y && Math.min(...ys) <= y + hh;
}

/** Responde a la Console con la captura pedida (o png null si no hay nada que mostrar). */
async function shot(message) {
  const api = board.api;
  let image = null;
  try {
    if (api && message.of === "view") image = viewPng();
    else if (api) {
      let elements = api.getSceneElements();
      const sel = api.getAppState().selectedElementIds ?? {};
      if (message.of === "selection") elements = elements.filter((e) => sel[e.id] || (e.containerId && sel[e.containerId]));
      else if (message.of === "area" && message.area && Number.isFinite(message.area.x) && Number.isFinite(message.area.y)) {
        const inside = new Set(elements.filter((e) => touches(e, message.area)).map((e) => e.id));
        elements = elements.filter((e) => inside.has(e.id) || (e.containerId && inside.has(e.containerId)));
      }
      image = await pngOf(api, elements);
    }
  } catch { image = null; }
  post({ t: "shot", id: message.id, png: image });
}

// ── Lo que va encima del lienzo: el riel, la barra sobre lo seleccionado y la barra para pedir ──────

let chromeOf = () => {};
/** Lo que cambió en Excalidraw y le importa a lo de encima: se rehace solo si cambió algo de eso. */
let chromeKey = "";
function updateChrome(appState) {
  const box = full ? selectionBox(board.api, appState) : null;
  const count = Object.keys(appState.selectedElementIds ?? {}).length;
  const tool = appState.activeTool?.type ?? "selection";
  const key = `${tool}|${count}|${box ? `${Math.round(box.left)},${Math.round(box.top)},${Math.round(box.right)},${Math.round(box.bottom)}` : ""}`;
  if (key === chromeKey) return;
  chromeKey = key;
  chromeOf({ tool, count, box });
}

const viewState = () => board.api?.getAppState();

function Chrome({ railed }) {
  const [state, setState] = React.useState({ tool: "selection", count: 0, box: null });
  // Las propiedades de Excalidraw (color, trazo, fuente) se ven solo si se piden: si no, tapan el dibujo.
  const [styles, setStyles] = React.useState(false);
  chromeOf = setState;
  React.useLayoutEffect(() => { document.body.classList.toggle("styles", styles); }, [styles]);
  const toggle = () => setStyles((on) => !on);
  return h(React.Fragment, null,
    railed ? h(Rail, { api: board.api, active: state.tool, full, names: text.tools, styles, onStyles: toggle }) : null,
    full ? h(SelectionBar, {
      box: state.box, text, styles,
      onAsk: askAbout, onExplain: () => askNow(text.explainPrompt), onImprove: () => askNow(text.improvePrompt), onStyles: toggle,
    }) : null,
    full ? h(AskLayer, { text, post, view: viewState, selection: state.count }) : null);
}

// ── Avisos: lo que pasó al deshacer lo de la IA (y la pregunta, si alguien tocó algo después) ──────────────

let showToast = () => {};

function Toast() {
  const [toast, setToast] = React.useState(null);
  const timer = React.useRef(0);
  showToast = (next) => {
    clearTimeout(timer.current);
    setToast(next);
    // Lo que pregunta espera la respuesta; lo demás se va solo.
    if (next && !next.actions) timer.current = setTimeout(() => setToast(null), 4500);
  };
  if (!toast) return null;
  return h("div", { className: "cp-toast", role: toast.actions ? "alertdialog" : "status" },
    h("span", null, toast.text),
    toast.actions
      ? h("div", { className: "cp-toast-actions" }, toast.actions.map((a, i) => h("button", {
        key: i, className: a.accent ? "accent" : "", disabled: a.disabled, onClick: () => { setToast(null); a.run(); },
      }, a.label)))
      : null);
}

/** Lo que responde la Console al deshacer: {t:"undo", state: done|none|confirm, by, count, conflicts}. */
function onUndo(m) {
  const by = typeof m.by === "string" && m.by ? m.by : text.theAi;
  const count = Number(m.count) || 0;
  const conflicts = Number(m.conflicts) || 0;
  if (m.state === "done") showToast({ text: text.undone(by, count) });
  else if (m.state === "confirm") {
    showToast({
      text: text.undoConflict(by, count, conflicts),
      actions: [
        { label: text.undoSafe, disabled: count <= conflicts, run: () => post({ t: "undo-confirm", all: false }) },
        { label: text.undoAll, accent: true, run: () => post({ t: "undo-confirm", all: true }) },
        { label: text.cancel, run: () => post({ t: "undo-confirm", cancel: true }) },
      ],
    });
  } else showToast({ text: text.nothingToUndo });
}

let setTitleState = () => {};

const play = "M7,4.5 L19,12 L7,19.5 Z";

function App() {
  const [isEditing, setEditing] = React.useState(false);
  const [isEmpty, setEmpty] = React.useState(false);
  const [title, setTitle] = React.useState("");
  const [info, setInfo] = React.useState(null);
  const [from, setFrom] = React.useState(null);
  setEmptyState = setEmpty;
  setTitleState = setTitle;
  setStepsInfo = setInfo;
  setPresentingState = (value) => {
    presenting = value;
    setFrom(value);
  };
  setEditingState = (on) => {
    on = on && editable;
    if (on === editing) return;
    editing = on;
    // Excalidraw completa la escena al cargarla (índices, versiones): eso no es un cambio de la persona. Lo que vale
    // como guardado es lo que hay al empezar a dibujar.
    if (on && board.api) known = sceneOf(board.api);
    document.body.classList.toggle("editing", on);
    setEditing(on);
    post({ t: "editing", on });
    if (!on) save();
  };
  // Mientras se explica, la pizarra solo se mira.
  const viewing = !isEditing || from !== null;
  const railed = !viewing;
  React.useLayoutEffect(() => { document.body.classList.toggle("railed", railed); }, [railed]);

  // Las propiedades de Excalidraw no cambian entre vueltas: así no se vuelve a dibujar con cada cambio de lo de encima.
  const excalidraw = React.useMemo(() => h(
    Excalidraw,
    {
      excalidrawAPI: (api) => {
        if (api && !board.api) {
          board.api = api;
          markReady();
          post({ t: "ready" });
        }
      },
      theme: cfg.theme === "light" ? "light" : "dark",
      langCode: spanish ? "es-ES" : "en",
      viewModeEnabled: viewing,
      zenModeEnabled: viewing,
      validateEmbeddable: () => false,
      UIOptions: {
        canvasActions: { export: false, loadScene: false, saveAsImage: false, saveToActiveFile: false, toggleTheme: null },
      },
      onChange: (_elements, appState) => {
        selection(appState.selectedElementIds);
        updateChrome(appState);
        if (!editing) return;
        clearTimeout(saveTimer);
        saveTimer = setTimeout(save, 900);
      },
      onScrollChange: () => {
        onScroll();
        presentScroll();
      },
    },
    h(
      MainMenu,
      null,
      h(MainMenu.Item, { onSelect: () => post({ t: "ai-undo" }) }, text.undoMenu),
      h(MainMenu.DefaultItems.ClearCanvas),
      h(MainMenu.DefaultItems.ChangeCanvasBackground),
      h(MainMenu.DefaultItems.Help),
    ),
  ), [viewing]);

  // «Explicar»: la explicación que tiene la pizarra; si es nueva, se nota.
  const explain = (className) => (info && from === null
    ? h("button", { className: `${className}${info.fresh ? " new" : ""}`, title: text.explainTip(info.by, info.list.length), onClick: () => startPresent(0) },
      icon(play), text.explain)
    : null);
  const area = h(
    "div",
    { className: "cp-board", onDoubleClick: () => { if (!editing && presenting === null) setEditingState(true); } },
    excalidraw,
    h(Chrome, { railed }),
    viewing && isEmpty
      ? h("div", { className: "claupet-empty" }, h("div", null, h("strong", null, text.empty), editable ? text.start : null))
      : null,
    viewing && from === null && !isEmpty && editable && !full ? h("div", { className: "cp-hint" }, text.hint) : null,
    full ? explain("cp-explain") : null,
    h(Toast),
    from !== null && info && board.api
      ? h(Player, { api: board.api, steps: info.list, start: from, lang: spanish ? "es" : "en", text, post, onExit: () => setPresentingState(null) })
      : null,
  );
  if (full) return area;
  // Dentro del documento: la cabecera (Pizarra · título; Explicar si la explicaron, Listo mientras se dibuja, Abrir) y
  // la pizarra abajo.
  return h(React.Fragment, null,
    h("div", { className: "cp-head" },
      h("b", null, text.board),
      h("span", { className: "cp-head-title" }, title),
      isEditing ? null : explain("cp-head-explain"),
      isEditing ? h("button", { className: "accent", title: "Esc", onClick: () => setEditingState(false) }, text.done) : null,
      h("button", { title: text.openTip, onClick: () => post({ t: "expand" }) }, icon(expand), text.open)),
    area);
}

// La rueda, sin dibujar, es del documento: se le pasa a la Console (Ctrl + rueda sigue acercando la pizarra).
window.addEventListener("wheel", (e) => {
  if (full || editing || e.ctrlKey) return;
  e.preventDefault();
  e.stopPropagation();
  post({ t: "wheel", dy: e.deltaY });
}, { capture: true, passive: false });

// Escape, sin nada elegido ni a medio hacer, deja de dibujar (el primero lo usa Excalidraw para soltar lo elegido). Se
// mira antes de que Excalidraw lo atienda. No se usa perder el foco: Canvas puede redibujarse mientras se dibuja.
window.addEventListener("keydown", (e) => {
  if (full || e.key !== "Escape" || !editing || !board.api) return;
  const s = board.api.getAppState();
  if (s.editingTextElement || s.newElement || s.multiElement || s.openDialog || s.openMenu || s.openPopup) return;
  if (Object.keys(s.selectedElementIds ?? {}).length > 0) return;
  setEditingState(false);
}, { capture: true });

webview?.addEventListener("message", (e) => {
  const message = e.data;
  if (!message || typeof message !== "object") return;
  if (askMessage(message)) return;
  if (message.t === "scene") board.ready.then(() => load(message));
  else if (message.t === "shot" && typeof message.id === "string") board.ready.then(() => shot(message));
  else if (message.t === "said" && typeof message.id === "string") said(message);
  else if (message.t === "undo") onUndo(message);
  // Un clic en el resto de Canvas: se guarda y se vuelve a ver (a pantalla completa, solo se guarda).
  else if (message.t === "done") { if (full) save(); else setEditingState(false); }
  else if (message.t === "flush") save();
});

createRoot(document.getElementById("root")).render(React.createElement(App));
