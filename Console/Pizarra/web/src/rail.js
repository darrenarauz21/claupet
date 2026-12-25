// El riel de herramientas a la izquierda (en lugar de la barra de arriba de Excalidraw) y la barra corta sobre lo
// seleccionado (Preguntar, Explicar, Mejorar), como en el diseño de la pizarra de Claupet.
import React from "react";

const h = React.createElement;

const paths = {
  selection: "M6,4 L6,18.5 L9.8,15 L12.6,20.6 L15,19.5 L12.3,14 L17.5,14 Z",
  hand: "M8.5,12.5 V6 a1.4,1.4 0 0 1 2.8,0 V11 M11.3,10.5 V4.8 a1.4,1.4 0 0 1 2.8,0 V11 M14.1,10.5 V6.2 a1.4,1.4 0 0 1 2.8,0 V14 c0,3.8 -2.4,6.5 -5.8,6.5 c-2.4,0 -3.8,-1 -5.2,-2.9 L4.3,14.3 a1.4,1.4 0 0 1 2.3,-1.6 L8.5,15",
  rectangle: "M6,5.5 H18 A2,2 0 0 1 20,7.5 V16.5 A2,2 0 0 1 18,18.5 H6 A2,2 0 0 1 4,16.5 V7.5 A2,2 0 0 1 6,5.5 Z",
  ellipse: "M4,12 A8,6.8 0 1 0 20,12 A8,6.8 0 1 0 4,12 Z",
  diamond: "M12,3.5 L20.5,12 L12,20.5 L3.5,12 Z",
  arrow: "M5,19 L19,5 M11,5 H19 V13",
  line: "M5,19 L19,5",
  freedraw: "M4,20 H8 L19,9 L15,5 L4,16 Z M13,7 L17,11",
  text: "M5.5,7 V4.5 H18.5 V7 M12,4.5 V19.5 M9,19.5 H15",
  image: "M5,4.5 H19 A0.5,0.5 0 0 1 19.5,5 V19 A0.5,0.5 0 0 1 19,19.5 H5 A0.5,0.5 0 0 1 4.5,19 V5 A0.5,0.5 0 0 1 5,4.5 Z M4.5,16 L9.5,11 L15,16.5 M13,14.5 L15.5,12 L19.5,16 M15,8.5 h0.01",
  frame: "M8,4 V20 M16,4 V20 M4,8 H20 M4,16 H20",
  eraser: "M9,19.5 H19.5 M4.6,14.4 L13.4,5.6 a1.8,1.8 0 0 1 2.6,0 L18.4,8 a1.8,1.8 0 0 1 0,2.6 L9.5,19.5 H7.6 L4.6,16.5 a1.5,1.5 0 0 1 0,-2.1 Z M8.6,10.4 L13.6,15.4",
  laser: "M9,12 A3,3 0 1 0 15,12 A3,3 0 1 0 9,12 Z M12,3.5 V6 M12,18 V20.5 M3.5,12 H6 M18,12 H20.5",
  ask: "M12,3 L13.8,8.6 L19.5,10.5 L13.8,12.4 L12,18 L10.2,12.4 L4.5,10.5 L10.2,8.6 Z",
  style: "M12,3.5 A8.5,8.5 0 1 0 12,20.5 C13.3,20.5 13.8,19.6 13.3,18.5 C12.6,17 13.6,15.5 15.2,15.5 H17 A3.5,3.5 0 0 0 20.5,12 C20.5,7.3 16.7,3.5 12,3.5 Z M7.5,12 h0.01 M9.5,8 h0.01 M14.5,8 h0.01",
  more: "M6,12 h0.01 M12,12 h0.01 M18,12 h0.01",
  mermaid: "M4,4.5 H10.5 V10 H4 Z M13.5,14 H20 V19.5 H13.5 Z M7.25,10 V16.75 H13.5",
};
export const glyph = (name) => h("svg", { viewBox: "0 0 24 24", "aria-hidden": true }, h("path", { d: paths[name] }));

// Las herramientas, en grupos (un separador entre cada uno). Dentro de un documento, las de siempre: el riel cabe.
const fullTools = [["selection", "hand"], ["rectangle", "ellipse", "diamond", "arrow", "line", "freedraw", "text"], ["image", "frame", "eraser", "laser"]];
const inlineTools = [["selection", "hand"], ["rectangle", "ellipse", "diamond", "arrow", "freedraw", "text"], ["image", "eraser"]];
const keys = { selection: "V", hand: "H", rectangle: "R", ellipse: "O", diamond: "D", arrow: "A", line: "L", freedraw: "P", text: "T", image: "9", frame: "F", eraser: "E", laser: "K" };

/**
 * El riel: una herramienta por botón; la activa, del color del acento. Abajo, «Diagrama Mermaid» abre el cuadro para
 * pegar o escribir uno (onMermaid) y «Estilo» muestra u oculta las propiedades de Excalidraw (color, trazo, fuente), que
 * si no tapan el dibujo.
 */
export function Rail({ api, active, full, names, styles, onStyles, onMermaid }) {
  const groups = full ? fullTools : inlineTools;
  return h("div", { className: "cp-rail", role: "toolbar", "aria-orientation": "vertical" },
    groups.map((group, i) => h(React.Fragment, { key: i },
      i > 0 ? h("div", { className: "cp-rail-line" }) : null,
      group.map((type) => {
        const label = `${names[type] ?? type} · ${keys[type]}`;
        return h("button", {
          key: type, className: active === type ? "cp-rail-tool on" : "cp-rail-tool", title: label, "aria-label": label, "aria-pressed": active === type,
          onClick: () => api?.setActiveTool({ type }),
        }, glyph(type));
      }))),
    h("div", { className: "cp-rail-line" }),
    onMermaid ? h("button", {
      className: "cp-rail-tool cp-rail-mermaid", title: names.mermaid, "aria-label": names.mermaid, onClick: onMermaid,
    }, glyph("mermaid")) : null,
    h("button", {
      className: styles ? "cp-rail-tool on" : "cp-rail-tool", title: names.style, "aria-label": names.style, "aria-pressed": styles, onClick: onStyles,
    }, glyph("style")));
}

/** Dónde se ve lo seleccionado (en la página): su caja, o null si no hay nada o se está moviendo. */
export function selectionBox(api, appState) {
  if (!api || !appState) return null;
  const selected = appState.selectedElementIds ?? {};
  if (Object.keys(selected).length === 0) return null;
  if (appState.cursorButton === "down" || appState.newElement || appState.editingTextElement || appState.isResizing || appState.isRotating
    || appState.selectionElement || appState.selectedElementsAreBeingDragged || appState.activeTool?.type !== "selection") return null;
  let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
  for (const e of api.getSceneElements()) {
    if (!selected[e.id]) continue;
    const xs = e.points ? e.points.map((p) => e.x + p[0]) : [e.x, e.x + e.width];
    const ys = e.points ? e.points.map((p) => e.y + p[1]) : [e.y, e.y + e.height];
    minX = Math.min(minX, ...xs); maxX = Math.max(maxX, ...xs);
    minY = Math.min(minY, ...ys); maxY = Math.max(maxY, ...ys);
  }
  if (!Number.isFinite(minX)) return null;
  const z = appState.zoom.value;
  return {
    left: (minX + appState.scrollX) * z, right: (maxX + appState.scrollX) * z,
    top: (minY + appState.scrollY) * z, bottom: (maxY + appState.scrollY) * z,
  };
}

/** La barra corta sobre lo seleccionado: arriba de su caja (o abajo, si no cabe), centrada. */
export function SelectionBar({ box, text, styles, onAsk, onExplain, onImprove, onStyles }) {
  if (!box) return null;
  const above = box.top - 52 > 64;
  const style = {
    left: Math.min(Math.max((box.left + box.right) / 2, 190), window.innerWidth - 190),
    top: above ? box.top - 50 : box.bottom + 14,
  };
  return h("div", { className: "cp-selbar", style, onPointerDown: (e) => e.stopPropagation() },
    h("button", { className: "cp-selbar-ask", onClick: onAsk }, glyph("ask"), text.ask),
    h("button", { onClick: onExplain }, text.explain),
    h("button", { onClick: onImprove }, text.improve),
    h("button", { className: styles ? "cp-selbar-more on" : "cp-selbar-more", title: text.tools.style, "aria-label": text.tools.style, "aria-pressed": styles, onClick: onStyles }, glyph("more")));
}
