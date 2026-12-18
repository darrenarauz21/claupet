// Mermaid en la pizarra: el cuadro para pegar o escribir un diagrama y verlo antes de ponerlo (como elementos de Excalidraw
// que se pueden editar), y la conversión que usan el cuadro y los diagramas que piden los agentes (board.js). El conversor
// es @excalidraw/mermaid-to-excalidraw, dentro del armado: no sale a internet.
import React from "react";
import { convertToExcalidrawElements, exportToSvg } from "@excalidraw/excalidraw";
import { parseMermaidToExcalidraw } from "@excalidraw/mermaid-to-excalidraw";

const h = React.createElement;

// La primera palabra de un diagrama de Mermaid (su tipo).
const kinds = /^(graph|flowchart|sequenceDiagram|classDiagram(-v2)?|stateDiagram(-v2)?|erDiagram|journey|gantt|pie|gitGraph|mindmap|timeline|quadrantChart|requirementDiagram|C4Context|C4Container|C4Component|C4Dynamic|C4Deployment|zenuml|sankey(-beta)?|xychart(-beta)?|block(-beta)?|packet(-beta)?|architecture(-beta)?|kanban|radar(-beta)?|treemap(-beta)?)\b/;

/** Lo más largo que se acepta como diagrama (lo mismo que CanvasBoardScene.MaxDiagram). */
export const maxDiagram = 20000;

/**
 * Si el texto empieza como un diagrama de Mermaid: su primera línea con algo (sin los comentarios %% ni la cabecera
 * --- … --- de configuración) es un tipo de diagrama.
 */
export function looksLikeMermaid(text) {
  if (typeof text !== "string" || text.length === 0 || text.length > maxDiagram) return false;
  const lines = text.replace(/\r/g, "").split("\n").map((l) => l.trim());
  let i = 0;
  while (i < lines.length && lines[i] === "") i++;
  if (lines[i] === "---") {
    i++;
    while (i < lines.length && lines[i] !== "---") i++;
    i++;
  }
  for (; i < lines.length; i++) {
    const line = lines[i];
    if (line === "" || line.startsWith("%%")) continue;
    return kinds.test(line);
  }
  return false;
}

// Una conversión por vez: Mermaid no está hecho para dos a la vez en la misma página.
let queue = Promise.resolve();

/**
 * El diagrama como elementos de Excalidraw ({elements, files}); los tipos que el conversor no arma con elementos llegan
 * como una imagen (files). Si tiene un error, la promesa falla con el mensaje de Mermaid.
 */
export function mermaidToExcalidraw(code) {
  const run = queue.then(async () => {
    const { elements, files } = await parseMermaidToExcalidraw(code);
    return { elements: convertToExcalidrawElements(elements, { regenerateIds: true }), files: files ?? {} };
  });
  queue = run.catch(() => null);
  return run;
}

/** El mensaje de un error, en una línea y corto. */
export function errorText(error) {
  const raw = (error && typeof error.message === "string" ? error.message : String(error ?? "")).replace(/\s+/g, " ").trim();
  return raw.length > 400 ? `${raw.slice(0, 400)}…` : raw;
}

/** La caja de esos elementos (las flechas y líneas, por sus puntos). */
export function boundsOf(elements) {
  let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
  for (const e of elements) {
    const xs = e.points ? e.points.map((p) => e.x + p[0]) : [e.x, e.x + e.width];
    const ys = e.points ? e.points.map((p) => e.y + p[1]) : [e.y, e.y + e.height];
    minX = Math.min(minX, ...xs); maxX = Math.max(maxX, ...xs);
    minY = Math.min(minY, ...ys); maxY = Math.max(maxY, ...ys);
  }
  return Number.isFinite(minX) ? { minX, minY, maxX, maxY } : null;
}

/**
 * El cuadro: el texto a la izquierda y la vista previa a la derecha (abajo, si es angosto), que se rehace al dejar de
 * escribir. Con un error, lo dice y no deja insertar. pasted: lo abrió pegar un diagrama (ofrece pegarlo como texto).
 * Esc cancela y Ctrl+Enter inserta.
 */
export function MermaidDialog({ text, initial = "", pasted = false, dark = true, onCancel, onInsert, onAsText }) {
  const [code, setCode] = React.useState(initial);
  // empty: sin texto; busy: convirtiendo (queda lo anterior); ok: {result, svg, image}; error: {message}.
  const [state, setState] = React.useState({ status: "empty" });
  const area = React.useRef(null);
  const preview = React.useRef(null);

  React.useEffect(() => {
    area.current?.focus();
    area.current?.setSelectionRange(area.current.value.length, area.current.value.length);
  }, []);

  React.useEffect(() => {
    const source = code.trim();
    if (!source) {
      setState({ status: "empty" });
      return undefined;
    }
    let live = true;
    const timer = setTimeout(async () => {
      try {
        const result = await mermaidToExcalidraw(source);
        if (!live) return;
        if (result.elements.length === 0) {
          setState({ status: "error", message: text.mermaidNothing });
          return;
        }
        const svg = await exportToSvg({
          elements: result.elements, files: result.files, exportPadding: 12, skipInliningFonts: true,
          appState: { exportBackground: false, exportWithDarkMode: dark, viewBackgroundColor: "transparent" },
        });
        if (live) setState({ status: "ok", source, result, svg, image: Object.keys(result.files).length > 0 });
      } catch (e) {
        if (live) setState({ status: "error", message: text.mermaidError.replace("{0}", errorText(e)) });
      }
    }, 300);
    return () => {
      live = false;
      clearTimeout(timer);
    };
  }, [code]);

  React.useLayoutEffect(() => {
    if (preview.current) preview.current.replaceChildren(...(state.status === "ok" ? [state.svg] : []));
  }, [state]);

  // Lo que se inserta es lo de la vista previa, que es lo que se vio: mientras se rehace, espera.
  const ready = state.status === "ok" && state.source === code.trim();
  const insert = () => { if (ready) onInsert(state.result); };
  const onKey = (e) => {
    if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      onCancel();
    } else if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) {
      e.preventDefault();
      e.stopPropagation();
      insert();
    }
  };
  const note = state.status === "error" ? h("div", { className: "cp-mermaid-note error", role: "alert" }, state.message)
    : ready && state.image ? h("div", { className: "cp-mermaid-note" }, text.mermaidImage)
      : pasted ? h("div", { className: "cp-mermaid-note" }, text.mermaidPasted)
        : h("div", { className: "cp-mermaid-note" });
  return h("div", {
    className: "cp-mermaid-back",
    onPointerDown: (e) => { if (e.target === e.currentTarget) onCancel(); },
    onKeyDown: onKey,
    onWheel: (e) => e.stopPropagation(),
  },
  h("div", { className: "cp-mermaid", role: "dialog", "aria-modal": true, "aria-label": text.mermaidTitle },
    h("div", { className: "cp-mermaid-head" }, h("b", null, text.mermaidTitle)),
    h("div", { className: "cp-mermaid-body" },
      h("textarea", {
        ref: area, value: code, spellCheck: false, placeholder: text.mermaidPlaceholder, "aria-label": text.mermaidTitle,
        maxLength: maxDiagram, onChange: (e) => setCode(e.target.value),
      }),
      h("div", { className: "cp-mermaid-preview", "aria-label": text.mermaidPreview },
        h("div", { ref: preview, className: "cp-mermaid-svg" }),
        state.status === "empty" ? h("span", null, text.mermaidPreviewEmpty) : null)),
    h("div", { className: "cp-mermaid-foot" },
      note,
      pasted ? h("button", { onClick: () => onAsText(code) }, text.mermaidAsText) : null,
      h("button", { onClick: onCancel }, text.cancel),
      h("button", { className: "accent", disabled: !ready, title: "Ctrl+Enter", onClick: insert }, text.mermaidInsert))));
}
