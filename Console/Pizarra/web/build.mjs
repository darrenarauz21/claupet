// Arma la página de la pizarra en salida/: pizarra.js, pizarra.css, las fuentes y dos páginas de prueba.
import { build } from "esbuild";
import { cp, mkdir, readdir, readFile, rm, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const out = path.join(here, "salida");
const fonts = path.join(here, "node_modules", "@excalidraw", "excalidraw", "dist", "prod", "fonts");
// Xiaolai (chino, japonés y coreano) pesa 13 MB: queda fuera; esos textos usan las fuentes del sistema.
const skipFonts = new Set(["Xiaolai"]);

await rm(out, { recursive: true, force: true });
await mkdir(out, { recursive: true });

// Dos cambios a Excalidraw al armarlo. Si una versión nueva cambia esos textos, el armado se corta en vez de seguir sin ellos.
// - Pone su CDN (esm.sh) como respaldo de cada fuente, y el navegador llega a pedirlo. La pizarra nunca sale a internet:
//   el respaldo pasa a ser la misma carpeta local.
// - Pasa a su interfaz de teléfono por debajo de 730 px de ancho, o de 500 de alto con menos de 1000 de ancho: una pizarra
//   dentro de un documento queda ahí. Con 480 y 360 sigue la de escritorio, que es la de una app con mouse.
const fallback = "`https://esm.sh/${";
const phone = /([A-Za-z_$][\w$]*)=730,([A-Za-z_$][\w$]*)=1e3,([A-Za-z_$][\w$]*)=500,/;
const patches = {
  name: "claupet",
  setup(b) {
    const found = { fallback: 0, phone: 0 };
    b.onLoad({ filter: /[\\/]@excalidraw[\\/]excalidraw[\\/]dist[\\/]prod[\\/][^\\/]+\.js$/ }, async (args) => {
      let code = await readFile(args.path, "utf8");
      const before = code;
      if (code.includes(fallback)) {
        found.fallback++;
        code = code.replace(fallback, "`${window.EXCALIDRAW_ASSET_PATH}#${");
      }
      if (phone.test(code)) {
        found.phone++;
        code = code.replace(phone, "$1=480,$2=1e3,$3=360,");
      }
      return code === before ? undefined : { contents: code, loader: "js" };
    });
    b.onEnd(() => {
      if (found.fallback !== 1) throw new Error(`No se encontró el respaldo de fuentes de Excalidraw (${found.fallback}): revisar build.mjs.`);
      if (found.phone !== 1) throw new Error(`No se encontraron los tamaños de la interfaz de teléfono de Excalidraw (${found.phone}): revisar build.mjs.`);
    });
  },
};

const result = await build({
  entryPoints: [path.join(here, "src", "board.js")],
  bundle: true,
  minify: true,
  format: "iife",
  target: ["chrome120", "safari16"],
  outfile: path.join(out, "pizarra.js"),
  define: { "process.env.NODE_ENV": '"production"', "import.meta.env": "{}" },
  loader: { ".woff2": "file", ".ttf": "file", ".png": "dataurl", ".svg": "dataurl" },
  legalComments: "external",
  metafile: true,
  conditions: ["production"],
  // Una sola versión del conversor de Mermaid (la 3, sin Mermaid adentro), también para el diálogo de Excalidraw.
  alias: { "@excalidraw/mermaid-to-excalidraw": path.join(here, "node_modules", "@excalidraw", "mermaid-to-excalidraw") },
  plugins: [patches],
  logLevel: "warning",
});
await writeFile(path.join(out, "meta.json"), JSON.stringify(result.metafile));

for (const name of await readdir(fonts)) {
  if (!skipFonts.has(name)) await cp(path.join(fonts, name), path.join(out, "fonts", name), { recursive: true });
}

// La ruta de las fuentes tiene que ser completa: con file:// el origen es "null" y Excalidraw no resuelve "./".
// Las páginas de prueba: como la de la app (CanvasExport.LiveBoard), con los colores de la hoja por defecto y los textos en
// español que manda la Console (prueba/textos.json; una prueba de Claupet.Tests revisa que sean los mismos).
const textos = JSON.parse(await readFile(path.join(here, "prueba", "textos.json"), "utf8"));
const head = (csp, { mode = "inline", lang = "es", head: withHead = true } = {}) =>
  `<!doctype html><html><head><meta charset="utf-8">${csp ? `<meta http-equiv="Content-Security-Policy" content="${csp}">` : ""}` +
  `<link rel="stylesheet" href="pizarra.css"><script type="application/json" id="cfg">` +
  JSON.stringify({ lang, theme: "dark", mode, head: withHead, text: textos }).replace(/</g, "\\u003c") + `</script>` +
  `<script>window.EXCALIDRAW_ASSET_PATH = new URL("./", location.href).href;</script></head>`;
const body = `<body><div id="root"></div><script src="pizarra.js"></script></body></html>`;
await writeFile(path.join(out, "index.html"), head(null) + body);
await writeFile(path.join(out, "index-full.html"), head(null, { mode: "full" }) + body);
// Insertada en un documento (sin su cabecera) y en japonés (Excalidraw en su idioma).
await writeFile(path.join(out, "index-insertada.html"), head(null, { head: false }) + body);
await writeFile(path.join(out, "index-ja.html"), head(null, { mode: "full", lang: "ja" }) + body);
const csp = "default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; font-src 'self' data:; img-src 'self' data: blob:; connect-src 'self' data: blob:; worker-src 'self' blob:";
await writeFile(path.join(out, "index-csp.html"), head(csp) + body);

// Lo que va dentro de Claupet (recursos canvas/pizarra/…): la página armada, sin las páginas de prueba. Se guarda en el
// repositorio, como Mermaid, para que compilar la app no necesite Node.
const app = path.join(here, "..", "pagina");
await rm(app, { recursive: true, force: true });
await mkdir(app, { recursive: true });
for (const name of await readdir(out)) {
  if (name === "meta.json" || name.endsWith(".html")) continue;
  await cp(path.join(out, name), path.join(app, name === "pizarra.js.LEGAL.txt" ? "LICENCIAS.txt" : name), { recursive: true });
}
console.log("Listo:", out, "y", app);
