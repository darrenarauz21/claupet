// La página de la pizarra: Excalidraw y lo que la Console le pide. Prueba de concepto (etapa 0).
import React from "react";
import { createRoot } from "react-dom/client";
import { Excalidraw, convertToExcalidrawElements, exportToSvg, exportToBlob } from "@excalidraw/excalidraw";
import { parseMermaidToExcalidraw } from "@excalidraw/mermaid-to-excalidraw";
import "@excalidraw/excalidraw/index.css";

let markReady;
const board = (window.board = {
  api: null,
  ready: new Promise((resolve) => (markReady = resolve)),
  convertToExcalidrawElements,
  exportToSvg,
  exportToBlob,
  parseMermaidToExcalidraw,
});

function App() {
  return React.createElement(Excalidraw, {
    excalidrawAPI: (api) => {
      if (api && !board.api) {
        board.api = api;
        markReady();
      }
    },
    theme: "dark",
    langCode: "es-ES",
  });
}

createRoot(document.getElementById("root")).render(React.createElement(App));
