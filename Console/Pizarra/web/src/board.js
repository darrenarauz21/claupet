// La página de la pizarra de Claupet Canvas: Excalidraw y el puente con la Console.
//
// La Console (CanvasPane) manda {t:"scene", scene, editable, needsPreview, title, agentLast} con el contenido de la
// pizarra (agentLast: lo último lo hizo un agente), {t:"saved", ok, reason, message} (si se guardó lo que mandó la
// página), {t:"done"}, {t:"flush"}, {t:"present"} (empezar la explicación) y {t:"shot", id, of, area} (una captura para
// un agente); la página responde {t:"ready"}, {t:"save", scene, png} cuando la persona dibujó, {t:"preview", scene, png}
// si la pizarra no tenía imagen, {t:"editing", on}, {t:"steps", count, by, fresh, presenting} (su explicación),
// {t:"expand"} (verla entera), {t:"wheel", dy} (la rueda que la pizarra no usó, para que el documento se desplace),
// {t:"key", k:"j"} (Ctrl+J dentro de un documento), {t:"ai-undo"} (deshacer lo último de la IA) y {t:"shot", id, png}.
// La barra para pedir y «Señalar» tienen sus mensajes en ask.js.
//
// Dos modos (cfg.mode): "inline", dentro de un documento, una tarjeta con su cabecera (o sin ella, cfg.head false, si va
// insertada: la cabecera es la de Canvas) que con doble clic se dibuja; y "full", la pizarra a pantalla completa, siempre
// para dibujar, con la barra para pedir. Los textos vienen en cfg.text, ya traducidos. La página nunca sale a internet:
// las fuentes van al lado (build.mjs) y la vista bloquea todo lo demás.
import React from "react";
import { createRoot } from "react-dom/client";
import {
  Excalidraw,
  MainMenu,
  CaptureUpdateAction,
  convertToExcalidrawElements,
  exportToBlob,
  exportToSvg,
  hashElementsVersion,
  restoreElements,
  serializeAsJSON,
} from "@excalidraw/excalidraw";
import { parseMermaidToExcalidraw } from "@excalidraw/mermaid-to-excalidraw";
import "@excalidraw/excalidraw/index.css";
import "./claupet.css";
import { AskLayer, askAbout, askMessage, askNow, onScroll } from "./ask.js";
import { Rail, SelectionBar, selectionBox } from "./rail.js";
import { Player, presentScroll, readSteps, said } from "./present.js";
import { MermaidDialog, boundsOf, errorText, looksLikeMermaid, mermaidToExcalidraw } from "./mermaid.js";

const cfg = (() => {
  try { return JSON.parse(document.getElementById("cfg")?.textContent ?? "{}"); } catch { return {}; }
})();
// El idioma de la app (es, en, pt, fr, de, ja, zh): el de la voz del sistema y, con su código, el de Excalidraw (sus
// traducciones vienen dentro del armado).
const lang = typeof cfg.lang === "string" && cfg.lang ? cfg.lang : "es";
const excalidrawLang = { es: "es-ES", en: "en", pt: "pt-BR", fr: "fr-FR", de: "de-DE", ja: "ja-JP", zh: "zh-CN" }[lang] ?? "en";
const full = cfg.mode === "full";
// Si la página pone su cabecera: dentro de un documento, sí; insertada (cfg.head false), la pone Canvas; a pantalla
// completa no hay.
const head = !full && cfg.head !== false;
// El fondo de una pizarra nueva: el papel claro de Claupet. En oscuro, Excalidraw lo invierte y queda casi como la Console.
const paper = /^#[0-9a-f]{6}$/i.test(cfg.paper ?? "") ? cfg.paper : "#F8F6F1";

/**
 * Los textos de la página: los manda la Console ya traducidos al idioma de la app (CanvasExport.BoardTexts), así hay una
 * sola fuente. Los que llevan {0}, {1}… se completan aquí; «…1» y «…N» son el singular y el plural.
 */
function texts(raw) {
  const t = raw && typeof raw === "object" ? raw : {};
  const s = (key) => (typeof t[key] === "string" ? t[key] : key);
  const fill = (template, ...values) => template.replace(/\{(\d+)\}/g, (hole, i) => (values[+i] === undefined ? hole : String(values[+i])));
  const out = {};
  for (const [key, value] of Object.entries(t)) if (typeof value === "string") out[key] = value;
  const elements = (n) => (n === 1 ? s("elements1") : fill(s("elementsN"), n));
  return {
    ...out,
    tools: t.tools && typeof t.tools === "object" ? t.tools : {},
    explainTip: (by, n) => fill(s(n === 1 ? "explainTip1" : "explainTipN"), by || s("theAiStart"), n),
    of: (i, n) => fill(s("of"), i, n),
    agents: (n) => fill(s("agents"), n),
    elements,
    undone: (by, n) => fill(s("undone"), by, elements(n)),
    undoConflict: (by, n, c) => fill(s(c === 1 ? "undoConflict1" : "undoConflictN"), by, elements(n), c),
    away: (by) => fill(s("away"), by),
    notSaved: (why) => fill(s("notSaved"), why),
    mermaidAgentFailed: (by, why) => fill(s("mermaidAgentFailed"), by, why),
  };
}
const text = texts(cfg.text);
document.body.classList.add(full ? "full" : "inline");
if (!full && !head) document.body.classList.add("headless");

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
  mermaidToExcalidraw,
  looksLikeMermaid,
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
// Para las pruebas (prueba/puente.mjs): si se está dibujando y si se puede, si se explica, si Ctrl+Z deshace lo de la IA y
// si lo último quedó sin guardar.
board.state = () => ({ editing, editable, full, presenting, agentLast, failed, mermaid: mermaidOpen });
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
  // Se da por guardado para no mandarlo dos veces; si la Console responde que no se guardó (onSaved), vuelve a no estarlo.
  known = scene;
  unsaved = false;
  personPending = false;
  setEmptyState(api.getSceneElements().length === 0);
  post({ t: "save", scene, png: await png(api).catch(() => null) });
}

// Si lo último que se mandó no se guardó (pasa de 4 MB, casi siempre por imágenes): se vuelve a intentar con el próximo
// cambio, y mientras tanto la página lo avisa.
let failed = false;
let setNotSavedState = () => {};

/** Lo que responde la Console al guardar: {t:"saved", ok, reason: size|error, message}. */
function onSaved(m) {
  if (m.ok === true) {
    failed = false;
    setNotSavedState(null);
    return;
  }
  failed = true;
  known = null;
  unsaved = true;
  setNotSavedState(m.reason === "size" ? text.tooBig : text.notSaved(typeof m.message === "string" ? m.message : ""));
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
  // Ctrl+Z deshace lo de la IA si lo último lo hizo un agente (lo dice la Console) y la persona no cambió nada que
  // todavía no haya mandado.
  marked(api);
  agentLast = message.agentLast === true && !personPending;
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

// ── Ctrl+Z: lo último de la IA, en un solo paso ──────────────────────────────────────────
//
// Lo de los agentes entra sin pasar por el historial de Excalidraw (CaptureUpdateAction.NEVER): llega por partes, se
// anima y puede tocar lo de la persona. Deshacerlo es de la Console (CanvasPane.Undo): todo el último pedido del agente de
// una vez, y pregunta si alguien tocó algo después. Así que, si lo último fue de la IA, Ctrl+Z se lo pide a ella; si la
// persona cambió algo desde entonces, Ctrl+Z es el de Excalidraw.

// Si lo último que cambió la pizarra lo hizo un agente.
let agentLast = false;
// Las versiones de los elementos como se vieron por última vez: si cambian mientras la persona usa la pizarra, lo último
// ya es suyo.
let ownVersions = 0;
// Si la persona cambió algo que todavía no se mandó a guardar (lo que llegue de un agente no es lo último).
let personPending = false;
// Mientras la Console responde un deshacer de la IA, otro Ctrl+Z no lo vuelve a pedir.
let undoing = false;
// La última vez que la persona usó el mouse o el teclado en la pizarra.
let active = 0;
for (const type of ["pointerdown", "pointerup", "keydown", "keyup"]) window.addEventListener(type, () => (active = Date.now()), { capture: true });

/** Anota las versiones de ahora como las de la página (después de cambiar la escena desde aquí). */
const marked = (api) => { ownVersions = hashElementsVersion(api.getSceneElementsIncludingDeleted()); };

/**
 * Lo que cambió en Excalidraw mientras la persona usa la pizarra: si cambió algún elemento, lo último ya es suyo. (Sin
 * mouse ni teclado no se mira: Excalidraw también sube versiones solo, al acomodar lo que llega.)
 */
function touchedByPerson(elements) {
  const hash = hashElementsVersion(elements);
  if (hash === ownVersions) return;
  ownVersions = hash;
  if (Date.now() - active > 1500) return;
  agentLast = false;
  personPending = true;
}

window.addEventListener("keydown", (e) => {
  if (!(e.ctrlKey || e.metaKey) || e.shiftKey || e.altKey || !(e.code === "KeyZ" || e.key?.toLowerCase() === "z")) return;
  if (!agentLast || !editing || !editable || presenting !== null || !board.api) return;
  if (e.target instanceof HTMLElement && e.target.closest("textarea, input, [contenteditable]")) return;
  const s = board.api.getAppState();
  if (s.editingTextElement || s.newElement || s.multiElement || s.openDialog) return;
  e.preventDefault();
  e.stopPropagation();
  if (undoing) return;
  undoing = true;
  post({ t: "ai-undo" });
}, { capture: true });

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
    const last = units.at(-1);
    if (last && board.api) follow(board.api, author(last), last);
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
    follow(api, item.author, main);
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

/**
 * Lo que dibuja un agente y no se ve: con la persona quieta (4 s sin tocar la pizarra), la vista va hacia allá; si está
 * usando la pizarra, no se le mueve y un aviso en el borde dice dónde dibuja.
 */
function follow(api, name, element) {
  if (visible(api, element)) return;
  if (Date.now() - touched > 4000) api.scrollToContent(element, { animate: !reduced, duration: 450 });
  else away(name, element);
}

// ── «{agente} dibuja allá»: lo que dibuja fuera de la vista, mientras la persona usa la pizarra ──────────

let setAwayState = () => {};
let awayTick = () => {};
let awayTimer = 0;

/** Avisa que ese agente dibuja ese elemento fuera de la vista. El aviso se va solo al rato, o cuando se ve. */
function away(name, element) {
  setAwayState({ name: name || text.theAiStart, color: colors[name] ?? "#D97757", id: element.id });
  clearTimeout(awayTimer);
  awayTimer = setTimeout(() => setAwayState(null), 9000);
}

/**
 * El aviso, en el borde de la vista del lado de lo que dibuja, con una flecha hacia allá: en la línea que va del centro
 * de la vista al centro del elemento, sin tapar el riel ni la barra para pedir. Al tocarlo, la vista va hacia allá.
 */
function Away() {
  const [state, setState] = React.useState(null);
  const [, setTick] = React.useState(0);
  setAwayState = setState;
  awayTick = () => setTick((n) => n + 1);
  const api = board.api;
  const e = state && api ? api.getSceneElements().find((x) => x.id === state.id) : null;
  if (!e || visible(api, e)) return null;
  const s = api.getAppState();
  const z = s.zoom.value;
  const xs = e.points ? e.points.map((p) => e.x + p[0]) : [e.x, e.x + e.width];
  const ys = e.points ? e.points.map((p) => e.y + p[1]) : [e.y, e.y + e.height];
  const tx = ((Math.min(...xs) + Math.max(...xs)) / 2 + s.scrollX) * z;
  const ty = ((Math.min(...ys) + Math.max(...ys)) / 2 + s.scrollY) * z;
  const cx = s.width / 2, cy = s.height / 2;
  const dx = tx - cx, dy = ty - cy;
  // Hasta dónde puede ir el centro del aviso (mide unos 200 × 34).
  const left = Math.min(cx, full ? 170 : 120), right = Math.max(cx, s.width - 120);
  const top = Math.min(cy, full ? 40 : 30), bottom = Math.max(cy, s.height - (full ? 130 : 34));
  const k = Math.min(
    dx > 0 ? (right - cx) / dx : dx < 0 ? (left - cx) / dx : Infinity,
    dy > 0 ? (bottom - cy) / dy : dy < 0 ? (top - cy) / dy : Infinity,
    1,
  );
  const angle = (Math.atan2(dy, dx) * 180) / Math.PI;
  return h("button", {
    className: "cp-away", style: { left: cx + dx * k, top: cy + dy * k, "--cp-away": state.color }, title: text.awayTip,
    onClick: () => {
      api.scrollToContent(e, { animate: true, duration: 450 });
      setState(null);
    },
  },
  h("span", { className: "cp-away-arrow", style: { transform: `rotate(${angle}deg)` } }, icon(arrow)),
  h("span", null, text.away(state.name)));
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
  marked(api);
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
const arrow = "M5,12 H19 M13,6 L19,12 L13,18";
const warn = "M12,4 L21,19.5 H3 Z M12,10 V14 M12,17 H12.01";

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
    railed ? h(Rail, { api: board.api, active: state.tool, full, names: text.tools, styles, onStyles: toggle, onMermaid: () => openMermaid("", false) }) : null,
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
  undoing = false;
  const named = typeof m.by === "string" && m.by ? m.by : null;
  const count = Number(m.count) || 0;
  const conflicts = Number(m.conflicts) || 0;
  // Hecho o sin nada que deshacer: el próximo Ctrl+Z ya es el de Excalidraw. Si pregunta, sigue siendo de la IA.
  if (m.state !== "confirm") agentLast = false;
  if (m.state === "done") showToast({ text: text.undone(named ?? text.theAi, count) });
  else if (m.state === "confirm") {
    showToast({
      text: text.undoConflict(named ?? text.theAiStart, count, conflicts),
      actions: [
        { label: text.undoSafe, disabled: count <= conflicts, run: () => post({ t: "undo-confirm", all: false }) },
        { label: text.undoAll, accent: true, run: () => post({ t: "undo-confirm", all: true }) },
        { label: text.cancel, run: () => post({ t: "undo-confirm", cancel: true }) },
      ],
    });
  } else showToast({ text: text.nothingToUndo });
}

/** El aviso de que lo último no se guardó: se queda hasta que se guarde (onSaved). */
function NotSaved() {
  const [message, setMessage] = React.useState(null);
  setNotSavedState = setMessage;
  React.useLayoutEffect(() => { document.body.classList.toggle("unsaved", !!message); }, [message]);
  return message ? h("div", { className: "cp-unsaved", role: "alert" }, icon(warn), h("span", null, message)) : null;
}

let setTitleState = () => {};

// ── Mermaid: el cuadro para pegar o escribir un diagrama, y los que piden los agentes ──────────────

// Si el cuadro está abierto (Escape y pegar son suyos), y cómo se abre (text: lo que trae; pasted: lo abrió pegar).
let mermaidOpen = false;
let openMermaid = () => {};

/** El centro de lo que se ve, en unidades de la pizarra. */
function viewCenter(api) {
  const s = api.getAppState();
  const z = s.zoom.value;
  return { x: -s.scrollX + s.width / 2 / z, y: -s.scrollY + s.height / 2 / z };
}

/**
 * Pone en la pizarra lo convertido de un diagrama, centrado en la vista y seleccionado, como algo que dibujó la persona
 * (entra en el historial de Excalidraw: Ctrl+Z lo saca). Lo guarda el onChange de siempre.
 */
function insertDiagram(result) {
  const api = board.api;
  const box = api ? boundsOf(result.elements) : null;
  if (!api || !box) return;
  const center = viewCenter(api);
  const dx = center.x - (box.minX + box.maxX) / 2, dy = center.y - (box.minY + box.maxY) / 2;
  const placed = result.elements.map((e) => ({ ...e, x: e.x + dx, y: e.y + dy }));
  const files = Object.values(result.files ?? {});
  if (files.length > 0) api.addFiles(files);
  api.setActiveTool({ type: "selection" });
  api.updateScene({
    elements: [...api.getSceneElementsIncludingDeleted(), ...placed],
    appState: { selectedElementIds: Object.fromEntries(placed.filter((e) => !e.containerId).map((e) => [e.id, true])) },
    captureUpdate: CaptureUpdateAction.IMMEDIATELY,
  });
}

/** Lo pegado, como un texto en el centro de la vista (lo que habría hecho pegar sin el cuadro). */
function insertText(value) {
  const api = board.api;
  if (!api || !value.trim()) return;
  const [element] = convertToExcalidrawElements([{ type: "text", x: 0, y: 0, text: value.replace(/\r/g, "") }], { regenerateIds: true });
  const center = viewCenter(api);
  const placed = { ...element, x: center.x - element.width / 2, y: center.y - element.height / 2 };
  api.setActiveTool({ type: "selection" });
  api.updateScene({
    elements: [...api.getSceneElementsIncludingDeleted(), placed],
    appState: { selectedElementIds: { [placed.id]: true } },
    captureUpdate: CaptureUpdateAction.IMMEDIATELY,
  });
}

/** El cuadro, si está abierto: se abre desde el riel, el menú «…» o al pegar un diagrama. */
function Mermaid() {
  const [open, setOpen] = React.useState(null);
  openMermaid = (initial, pasted) => {
    if (!editing || !editable || presenting !== null) return;
    mermaidOpen = true;
    setOpen({ initial, pasted, key: Date.now() });
  };
  const close = () => {
    mermaidOpen = false;
    setOpen(null);
  };
  // Si se deja de dibujar (un clic en el resto de Canvas), el cuadro se cierra.
  React.useEffect(() => { if (open && !editing) close(); });
  if (!open) return null;
  return h(MermaidDialog, {
    key: open.key, text, initial: open.initial, pasted: open.pasted, dark: cfg.theme !== "light",
    onCancel: close,
    onInsert: (result) => { close(); insertDiagram(result); },
    onAsText: (value) => { close(); insertText(value); },
  });
}

/**
 * Un diagrama que pidió un agente (board_draw con mermaid): la Console lo manda, la página lo convierte y le devuelve
 * los elementos (la Console los pone en la pizarra como un cambio del agente) o el error, que también se le avisa a la
 * persona.
 */
async function convertForAgent(message) {
  try {
    const result = await mermaidToExcalidraw(message.code);
    post({ t: "mermaid", id: message.id, result: JSON.stringify(result) });
  } catch (e) {
    const why = errorText(e);
    post({ t: "mermaid", id: message.id, error: why });
    showToast({ text: text.mermaidAgentFailed(typeof message.by === "string" && message.by ? message.by : text.theAiStart, why) });
  }
}

// Pegar un diagrama mientras se dibuja abre el cuadro con él (en vez de convertirlo sin avisar, como hace Excalidraw):
// se ve antes de ponerlo, un error se dice, y se puede pegar como texto. Se mira antes que Excalidraw.
window.addEventListener("paste", (e) => {
  if (!editing || !editable || presenting !== null || mermaidOpen || !board.api) return;
  if (e.target instanceof HTMLElement && e.target.closest("textarea, input, [contenteditable]")) return;
  if (board.api.getAppState().editingTextElement) return;
  const data = e.clipboardData;
  if (!data || (data.files && data.files.length > 0)) return;
  const pasted = data.getData("text/plain");
  if (!looksLikeMermaid(pasted)) return;
  e.preventDefault();
  e.stopImmediatePropagation();
  openMermaid(pasted, true);
}, { capture: true });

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
    // como guardado es lo que hay al empezar a dibujar (salvo que lo último no se haya podido guardar).
    if (on && board.api && !failed) known = sceneOf(board.api);
    document.body.classList.toggle("editing", on);
    setEditing(on);
    post({ t: "editing", on });
    if (!on) save();
  };
  // Mientras se explica, la pizarra solo se mira.
  const viewing = !isEditing || from !== null;
  const railed = !viewing;
  React.useLayoutEffect(() => { document.body.classList.toggle("railed", railed); }, [railed]);
  // La explicación que tiene, para la cabecera de Canvas (la de la pizarra insertada, que no pone la suya).
  React.useEffect(() => {
    post({ t: "steps", count: info?.list.length ?? 0, by: info?.by ?? "", fresh: !!info?.fresh, presenting: from !== null });
  }, [info, from]);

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
      langCode: excalidrawLang,
      viewModeEnabled: viewing,
      zenModeEnabled: viewing,
      validateEmbeddable: () => false,
      UIOptions: {
        canvasActions: { export: false, loadScene: false, saveAsImage: false, saveToActiveFile: false, toggleTheme: null },
      },
      onChange: (elements, appState) => {
        selection(appState.selectedElementIds);
        updateChrome(appState);
        if (!editing) return;
        touchedByPerson(elements);
        clearTimeout(saveTimer);
        saveTimer = setTimeout(save, 900);
      },
      onScrollChange: () => {
        onScroll();
        presentScroll();
        awayTick();
      },
    },
    h(
      MainMenu,
      null,
      h(MainMenu.Item, { onSelect: () => post({ t: "ai-undo" }) }, text.undoMenu),
      h(MainMenu.Item, { onSelect: () => openMermaid("", false) }, text.mermaidMenu),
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
    from === null ? h(Away) : null,
    h(NotSaved),
    h(Toast),
    h(Mermaid),
    from !== null && info && board.api
      ? h(Player, { api: board.api, steps: info.list, start: from, lang, text, post, onExit: () => setPresentingState(null) })
      : null,
  );
  // A pantalla completa no hay cabecera; insertada en un documento, la pone Canvas.
  if (!head) return area;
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
  if (full || e.key !== "Escape" || !editing || mermaidOpen || !board.api) return;
  const s = board.api.getAppState();
  if (s.editingTextElement || s.newElement || s.multiElement || s.openDialog || s.openMenu || s.openPopup) return;
  if (Object.keys(s.selectedElementIds ?? {}).length > 0) return;
  setEditingState(false);
}, { capture: true });

// Ctrl+J con el foco en la página: a pantalla completa, a su barra para pedir (el único lugar para pedir ahí); dentro de
// un documento, a la Console, que hace lo mismo que con el foco afuera (como la mesa).
window.addEventListener("keydown", (e) => {
  if (!(e.ctrlKey || e.metaKey) || e.shiftKey || e.altKey || !(e.code === "KeyJ" || e.key?.toLowerCase() === "j")) return;
  e.preventDefault();
  e.stopPropagation();
  if (full) askAbout();
  else post({ t: "key", k: "j" });
}, { capture: true });

webview?.addEventListener("message", (e) => {
  const message = e.data;
  if (!message || typeof message !== "object") return;
  if (askMessage(message)) return;
  if (message.t === "scene") board.ready.then(() => load(message));
  else if (message.t === "shot" && typeof message.id === "string") board.ready.then(() => shot(message));
  else if (message.t === "mermaid" && typeof message.id === "string" && typeof message.code === "string") convertForAgent(message);
  else if (message.t === "said" && typeof message.id === "string") said(message);
  else if (message.t === "undo") onUndo(message);
  else if (message.t === "saved") onSaved(message);
  // «Explicar» en la cabecera de Canvas (la pizarra insertada).
  else if (message.t === "present") board.ready.then(() => startPresent(0));
  // Un clic en el resto de Canvas: se guarda y se vuelve a ver (a pantalla completa, solo se guarda).
  else if (message.t === "done") { if (full) save(); else setEditingState(false); }
  else if (message.t === "flush") save();
});

createRoot(document.getElementById("root")).render(React.createElement(App));
