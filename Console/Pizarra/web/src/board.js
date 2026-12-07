// La página de la pizarra de Claupet Canvas: Excalidraw y el puente con la Console.
//
// La Console (CanvasPane) manda {t:"scene", scene, editable, needsPreview} con el contenido de la pizarra, {t:"done"} y
// {t:"flush"}; la página responde {t:"ready"}, {t:"save", scene, png} cuando la persona dibujó, {t:"preview", scene,
// png} si la pizarra no tenía imagen, {t:"editing", on}, {t:"expand"} (verla entera) y {t:"wheel", dy} (la rueda que la
// pizarra no usó, para que el documento se desplace).
//
// Dos modos (cfg.mode): "inline", dentro de un documento, que se ve y con doble clic (o «Dibujar») se dibuja; y "full",
// la pizarra a pantalla completa, siempre para dibujar. La página nunca sale a internet: las fuentes van al lado
// (build.mjs) y la vista bloquea todo lo demás.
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

const cfg = (() => {
  try { return JSON.parse(document.getElementById("cfg")?.textContent ?? "{}"); } catch { return {}; }
})();
const spanish = (cfg.lang ?? "es").startsWith("es");
const full = cfg.mode === "full";
// El fondo de una pizarra nueva: el papel claro de Claupet. En oscuro, Excalidraw lo invierte y queda casi como la Console.
const paper = /^#[0-9a-f]{6}$/i.test(cfg.paper ?? "") ? cfg.paper : "#F8F6F1";
const text = spanish
  ? { draw: "Dibujar", expand: "Pantalla completa", done: "Listo", empty: "Pizarra vacía", start: "Doble clic o «Dibujar» para empezar" }
  : { draw: "Draw", expand: "Full screen", done: "Done", empty: "Empty whiteboard", start: "Double-click or «Draw» to start" };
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
// Para las pruebas (prueba/puente.mjs): si se está dibujando y si se puede.
board.state = () => ({ editing, editable, full });

const sceneOf = (api) => serializeAsJSON(api.getSceneElementsIncludingDeleted(), api.getAppState(), api.getFiles(), "local");

/** La imagen de la pizarra (PNG en un data URI, en claro como el papel), o null si está vacía. */
async function png(api) {
  const elements = api.getSceneElements();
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
  const scene = sceneOf(api);
  if (scene === known) return;
  known = scene;
  setEmptyState(api.getSceneElements().length === 0);
  post({ t: "save", scene, png: await png(api).catch(() => null) });
}

async function load(message) {
  const api = board.api;
  if (!api) return;
  editable = message.editable !== false;
  // Una versión vieja no se dibuja; a pantalla completa se dibuja siempre. Dentro del documento, lo que llega (de un
  // agente) no saca a la persona de lo que está dibujando.
  if (!editable) setEditingState(false);
  else if (full) setEditingState(true);
  if (message.scene === known) return;
  let data;
  try { data = JSON.parse(message.scene); } catch { return; }
  const files = data.files && typeof data.files === "object" ? Object.values(data.files) : [];
  if (files.length > 0) api.addFiles(files);
  const appState = data.appState ?? {};
  api.updateScene({
    elements: restoreElements(Array.isArray(data.elements) ? data.elements : [], null, { repairBindings: true }),
    appState: { viewBackgroundColor: appState.viewBackgroundColor ?? paper, gridSize: appState.gridSize ?? null },
    captureUpdate: CaptureUpdateAction.NEVER,
  });
  const first = known === null;
  known = sceneOf(api);
  const count = api.getSceneElements().length;
  setEmptyState(count === 0);
  if (first && count > 0) api.scrollToContent(undefined, { fitToContent: true, animate: false });
  if (message.needsPreview) {
    await document.fonts.ready;
    const image = await png(api).catch(() => null);
    if (image) post({ t: "preview", scene: message.scene, png: image });
  }
}

const icon = (d) => React.createElement("svg", { viewBox: "0 0 24 24", "aria-hidden": true }, React.createElement("path", { d }));
const pencil = "M4,20 H8 L19,9 L15,5 L4,16 Z M13,7 L17,11";
const expand = "M9,4 H4 V9 M15,4 H20 V9 M9,20 H4 V15 M15,20 H20 V15";

function App() {
  const [isEditing, setEditing] = React.useState(false);
  const [isEmpty, setEmpty] = React.useState(false);
  setEmptyState = setEmpty;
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
  const viewing = !isEditing;
  return React.createElement(
    "div",
    {
      style: { height: "100%" },
      onDoubleClick: () => { if (!editing) setEditingState(true); },
    },
    React.createElement(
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
        onChange: () => {
          if (!editing) return;
          clearTimeout(saveTimer);
          saveTimer = setTimeout(save, 900);
        },
        renderTopRightUI: () => (isEditing && !full
          ? React.createElement("button", { className: "claupet-done", title: "Esc", onClick: () => setEditingState(false) }, text.done)
          : null),
      },
      React.createElement(
        MainMenu,
        null,
        React.createElement(MainMenu.DefaultItems.ClearCanvas),
        React.createElement(MainMenu.DefaultItems.ChangeCanvasBackground),
        React.createElement(MainMenu.DefaultItems.Help),
      ),
    ),
    viewing && !full && editable
      ? React.createElement(
        "div",
        { className: "claupet-tools" },
        React.createElement("button", { className: "claupet-tool", onClick: () => setEditingState(true) }, icon(pencil), text.draw),
        React.createElement("button", { className: "claupet-tool icon", title: text.expand, "aria-label": text.expand, onClick: () => post({ t: "expand" }) }, icon(expand)),
      )
      : null,
    viewing && isEmpty
      ? React.createElement("div", { className: "claupet-empty" },
        React.createElement("div", null, React.createElement("strong", null, text.empty), editable ? text.start : null))
      : null,
  );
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
  if (message.t === "scene") board.ready.then(() => load(message));
  // Un clic en el resto de Canvas: se guarda y se vuelve a ver (a pantalla completa, solo se guarda).
  else if (message.t === "done") { if (full) save(); else setEditingState(false); }
  else if (message.t === "flush") save();
});

createRoot(document.getElementById("root")).render(React.createElement(App));
