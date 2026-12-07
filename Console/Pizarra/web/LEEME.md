# Pizarra: la página

La página de la pizarra de Claupet Canvas: Excalidraw 0.18.1 (MIT) con React 19 y el conversor de Mermaid 3.6.0 (MIT),
armada con esbuild en un solo archivo (`pizarra.js`) que nunca pide nada a internet.

Por ahora es la prueba de concepto (etapa 0 de `planes/pizarra.plan.json`).

## Armar

```
npm install --ignore-scripts
npm run build
```

Deja en `salida/`: `pizarra.js`, `pizarra.css`, las fuentes (sin Xiaolai, que pesa 13 MB), `index.html` e
`index-csp.html` (la misma página con una CSP estricta).

- `build.mjs` quita el respaldo de fuentes de Excalidraw en esm.sh: si una versión nueva cambia ese texto, el armado se
  corta en vez de dejar que la página salga a internet.
- Un solo conversor de Mermaid (el 3.6.0) también para el diálogo de Excalidraw, que trae el 2.2.2 con Mermaid adentro.

## Probar

```
npm run spike                 # la página como file://
node prueba/spike.mjs --http  # la página desde un origen propio, como un host virtual
```

Abre la página en Edge sin ventana (el mismo motor que WebView2) y sin red, y deja en `salida-prueba/` los resultados y
una captura: pedidos a internet, fuentes, exportar a SVG y PNG, Mermaid, animar 200 elementos, memoria y la CSP.
