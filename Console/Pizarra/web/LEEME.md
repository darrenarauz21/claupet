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
- En `salida/` quedan además `index.html`, `index-full.html` (a pantalla completa), `index-insertada.html` (sin su
  cabecera), `index-ja.html` (en japonés) e `index-csp.html`, las páginas de las pruebas.
- `src/claupet.css` le da el aspecto de la Console; los colores los pone Canvas con las variables `--cp-*`.
- Los textos no están en la página: los manda la Console ya traducidos (`CanvasExport.BoardTexts`, con `L.T` y
  `Core/Idiomas`). Las páginas de prueba usan los de español de `prueba/textos.json`; si cambia un texto en
  `BoardTexts`, se cambia también ahí (lo revisa `CanvasBoardPageTests`, en `Claupet.Tests`).
- `build.mjs` cambia dos cosas de Excalidraw: quita su respaldo de fuentes en esm.sh (la página nunca sale a internet) y
  baja los tamaños en que pasa a su interfaz de teléfono (una pizarra dentro de un documento quedaba ahí). Si una versión
  nueva cambia esos textos, el armado se corta.
- Un solo conversor de Mermaid (el 3.6.0) también para el diálogo de Excalidraw, que trae el 2.2.2 con Mermaid adentro.

## Probar

```
npm test                      # el puente con la Console, con un WebView2 falso
npm run spike                 # mediciones con la página como file://
node prueba/spike.mjs --http  # mediciones desde un origen propio, como el host virtual de la app
```

Abren la página en Edge sin ventana (el mismo motor que WebView2) y sin red (`prueba/edge.mjs`). Las mediciones quedan
en `salida-prueba/`: pedidos a internet, fuentes, exportar a SVG y PNG, Mermaid, animar 200 elementos, memoria y la CSP.
