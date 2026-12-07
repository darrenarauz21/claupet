# Pizarra: la página

La página de la pizarra de Claupet Canvas: Excalidraw 0.18.1 (MIT) con React 19 y el conversor de Mermaid 3.6.0 (MIT),
armada con esbuild en un solo archivo (`pizarra.js`) que nunca pide nada a internet. `src/board.js` es la página y su
puente con la Console (`Console/CanvasPane.Board.cs`).

## Armar

```
npm install --ignore-scripts
npm run build
```

- Deja en `../pagina/` lo que va dentro de Claupet (recursos `canvas/pizarra/…`): `pizarra.js`, `pizarra.css`, las
  fuentes (sin Xiaolai, que pesa 13 MB) y `LICENCIAS.txt`. Esa carpeta se guarda en el repositorio, como Mermaid, para
  que compilar la app no necesite Node: después de cambiar algo aquí, hay que armar y guardar `../pagina/` también.
- En `salida/` quedan además `index.html` e `index-csp.html`, las páginas de las pruebas.
- `build.mjs` quita el respaldo de fuentes de Excalidraw en esm.sh: si una versión nueva cambia ese texto, el armado se
  corta en vez de dejar que la página salga a internet.
- Un solo conversor de Mermaid (el 3.6.0) también para el diálogo de Excalidraw, que trae el 2.2.2 con Mermaid adentro.

## Probar

```
npm test                      # el puente con la Console, con un WebView2 falso
npm run spike                 # mediciones con la página como file://
node prueba/spike.mjs --http  # mediciones desde un origen propio, como el host virtual de la app
```

Abren la página en Edge sin ventana (el mismo motor que WebView2) y sin red (`prueba/edge.mjs`). Las mediciones quedan
en `salida-prueba/`: pedidos a internet, fuentes, exportar a SVG y PNG, Mermaid, animar 200 elementos, memoria y la CSP.
