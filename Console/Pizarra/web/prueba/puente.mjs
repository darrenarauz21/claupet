// El puente de la pizarra con la Console, en Edge sin ventana y sin red, con un WebView2 falso: lo que la página manda y
// lo que hace con lo que le llega. Uso: npm run build && npm test.
import { test } from "node:test";
import assert from "node:assert/strict";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { openEdge } from "./edge.mjs";

const folder = path.join(path.dirname(fileURLToPath(import.meta.url)), "..", "salida");

// window.chrome.webview falso: lo que la página manda queda en __sent y __host(m) le manda algo como la Console.
const initScript = `
  window.__sent = [];
  window.__listeners = [];
  window.chrome = window.chrome || {};
  window.chrome.webview = {
    postMessage: (m) => window.__sent.push(JSON.parse(JSON.stringify(m))),
    addEventListener: (type, f) => { if (type === "message") window.__listeners.push(f); },
  };
  window.__host = (m) => window.__listeners.forEach((f) => f({ data: m }));
`;

const scene = (...elements) => JSON.stringify({ type: "excalidraw", version: 2, source: "claupet", elements, appState: {}, files: {} });
const rect = (id, x) => ({ id, type: "rectangle", x, y: 40, width: 120, height: 80, strokeColor: "#1e1e1e", backgroundColor: "transparent",
  fillStyle: "solid", strokeWidth: 2, roughness: 1, opacity: 100, angle: 0, seed: 1, version: 1, versionNonce: 1, isDeleted: false,
  groupIds: [], boundElements: null, link: null, locked: false, roundness: null, frameId: null, updated: 1 });

test("el puente con la Console", async (t) => {
  const edge = await openEdge({ folder, http: true, initScript });
  const { run, log } = edge;
  const until = (expr, ms = 5000) => run(`new Promise((res) => { const t0 = Date.now(); (function w() {
    const v = (${expr}); if (v) res(v); else if (Date.now() - t0 > ${ms}) res(null); else setTimeout(w, 50); })(); })`, ms + 3000);
  const sent = (type) => `window.__sent.filter((m) => m.t === ${JSON.stringify(type)})`;
  const host = (message) => run(`window.__host(${JSON.stringify(message)})`);
  const dblclick = () => run(`document.querySelector(".excalidraw canvas.interactive").dispatchEvent(new MouseEvent("dblclick", { bubbles: true }))`);
  const editing = (on) => until(`${sent("editing")}.at(-1)?.on === ${on}`);

  try {
    const first = scene(rect("caja", 40));

    await t.test("avisa que está lista", async () => {
      assert.equal((await edge.open("index.html")).ready, true);
      assert.ok(await until(`${sent("ready")}.length === 1`));
    });

    await t.test("dibuja lo que le llega y devuelve su imagen si no tenía", async () => {
      await host({ t: "scene", scene: first, editable: true, needsPreview: true });
      const preview = await until(`${sent("preview")}[0]`, 10000);
      assert.ok(preview, "no mandó la imagen");
      assert.equal(preview.scene, first, "la imagen tiene que decir de qué contenido es, tal cual llegó");
      assert.match(preview.png, /^data:image\/png;base64,/);
      assert.deepEqual(await run(`board.api.getSceneElements().map((e) => e.id)`), ["caja"]);
    });

    await t.test("sin dibujar, la rueda es del documento", async () => {
      const before = await run(`board.api.getAppState().scrollY`);
      await run(`document.querySelector(".excalidraw canvas.interactive").dispatchEvent(new WheelEvent("wheel", { deltaY: 100, bubbles: true, cancelable: true }))`);
      assert.ok(await until(`${sent("wheel")}.at(-1)?.dy === 100`));
      assert.equal(await run(`board.api.getAppState().scrollY`), before);
    });

    await t.test("doble clic para dibujar, y lo dibujado se guarda una vez con su imagen", async () => {
      await dblclick();
      assert.ok(await editing(true));
      assert.equal(await run(`board.api.getAppState().viewModeEnabled`), false);
      await run(`board.api.updateScene({ elements: [...board.api.getSceneElements(), ...board.convertToExcalidrawElements([{ type: "ellipse", id: "nuevo", x: 300, y: 60, width: 90, height: 60 }], { regenerateIds: false })], captureUpdate: "IMMEDIATELY" })`);
      const save = await until(`${sent("save")}[0]`, 6000);
      assert.ok(save, "no guardó");
      assert.ok(JSON.parse(save.scene).elements.some((e) => e.id === "nuevo"));
      assert.match(save.png, /^data:image\/png;base64,/);
      await new Promise((r) => setTimeout(r, 1500));
      assert.equal(await run(`${sent("save")}.length`), 1, "guardó lo mismo dos veces");
    });

    await t.test("Escape sin nada elegido deja de dibujar", async () => {
      await run(`board.api.updateScene({ appState: { selectedElementIds: {} } })`);
      await run(`window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }))`);
      assert.ok(await editing(false));
      assert.equal(await run(`board.api.getAppState().viewModeEnabled`), true);
    });

    await t.test("un clic en el resto de Canvas deja de dibujar", async () => {
      await dblclick();
      assert.ok(await editing(true));
      await host({ t: "done" });
      assert.ok(await editing(false));
    });

    await t.test("lo que cambia un agente llega sin recargar", async () => {
      const saves = await run(`${sent("save")}.length`);
      await host({ t: "scene", scene: scene(rect("caja", 40), rect("agente", 260)), editable: true, needsPreview: false });
      assert.ok(await until(`board.api.getSceneElements().some((e) => e.id === "agente")`));
      assert.equal(await run(`${sent("ready")}.length`), 1, "la página se recargó");
      assert.equal(await run(`${sent("save")}.length`), saves, "devolvió como suyo lo que llegó");
    });

    await t.test("una versión vieja no se dibuja", async () => {
      await host({ t: "scene", scene: scene(rect("vieja", 40)), editable: false, needsPreview: false });
      assert.ok(await until(`board.api.getSceneElements().some((e) => e.id === "vieja")`));
      const before = await run(`${sent("editing")}.length`);
      await dblclick();
      await new Promise((r) => setTimeout(r, 600));
      assert.equal(await run(`${sent("editing")}.length`), before);
      assert.equal(await run(`board.api.getAppState().viewModeEnabled`), true);
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await edge.close();
  }
});

test("los botones, la pizarra vacía y la pantalla completa", async (t) => {
  const edge = await openEdge({ folder, http: true, initScript });
  const { run, log } = edge;
  const until = (expr, ms = 5000) => run(`new Promise((res) => { const t0 = Date.now(); (function w() {
    const v = (${expr}); if (v) res(v); else if (Date.now() - t0 > ${ms}) res(null); else setTimeout(w, 50); })(); })`, ms + 3000);
  const sent = (type) => `window.__sent.filter((m) => m.t === ${JSON.stringify(type)})`;
  const host = (message) => run(`window.__host(${JSON.stringify(message)})`);
  const empty = scene();

  try {
    await t.test("vacía, dice qué es y cómo se empieza", async () => {
      assert.equal((await edge.open("index.html")).ready, true);
      await host({ t: "scene", scene: empty, editable: true, needsPreview: false });
      assert.ok(await until(`document.querySelector(".claupet-empty")?.textContent.includes("Pizarra vacía")`));
    });

    await t.test("«Dibujar» empieza y «Pantalla completa» la pide entera", async () => {
      await run(`[...document.querySelectorAll(".claupet-tool")].find((b) => b.textContent.includes("Dibujar")).click()`);
      assert.ok(await until(`${sent("editing")}.at(-1)?.on === true`));
      assert.ok(await until(`document.body.classList.contains("editing") && !document.querySelector(".claupet-empty")`));
      await run(`document.querySelector(".claupet-done").click()`);
      assert.ok(await until(`${sent("editing")}.at(-1)?.on === false`));
      await run(`document.querySelector(".claupet-tool.icon").click()`);
      assert.ok(await until(`${sent("expand")}.length === 1`));
    });

    await t.test("a pantalla completa se dibuja siempre, sin «Listo» y sin pasar la rueda", async () => {
      assert.equal((await edge.open("index-full.html")).ready, true);
      await host({ t: "scene", scene: scene(rect("grande", 40)), editable: true, needsPreview: false });
      assert.ok(await until(`board.state().editing === true`));
      assert.equal(await run(`board.state().full`), true);
      assert.equal(await run(`!!document.querySelector(".claupet-done") || !!document.querySelector(".claupet-tools")`), false);
      await run(`document.querySelector(".excalidraw canvas.interactive").dispatchEvent(new WheelEvent("wheel", { deltaY: 100, bubbles: true, cancelable: true }))`);
      await new Promise((r) => setTimeout(r, 300));
      assert.equal(await run(`${sent("wheel")}.length`), 0);
      // Un clic en el resto de Canvas solo guarda: sigue dibujando.
      await host({ t: "done" });
      await new Promise((r) => setTimeout(r, 300));
      assert.equal(await run(`board.state().editing`), true);
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await edge.close();
  }
});

test("varios a la vez: lo de un agente llega dibujándose y lo de la persona no se pierde", async (t) => {
  const edge = await openEdge({ folder, http: true, initScript });
  const { run, log } = edge;
  const until = (expr, ms = 5000) => run(`new Promise((res) => { const t0 = Date.now(); (function w() {
    const v = (${expr}); if (v) res(v); else if (Date.now() - t0 > ${ms}) res(null); else setTimeout(w, 50); })(); })`, ms + 3000);
  const sent = (type) => `window.__sent.filter((m) => m.t === ${JSON.stringify(type)})`;
  const host = (message) => run(`window.__host(${JSON.stringify(message)})`);
  const agent = (id, x, who) => ({ ...rect(id, x), customData: { claupetAuthor: who } });

  try {
    await t.test("lo de un agente se dibuja con su cursor y queda", async () => {
      assert.equal((await edge.open("index-full.html")).ready, true);
      await host({ t: "scene", scene: scene(rect("caja", 40)), editable: true, needsPreview: false });
      assert.ok(await until(`board.state().editing === true`));
      // La persona dibuja algo que todavía no se guardó…
      await run(`board.api.updateScene({ elements: [...board.api.getSceneElements(), ...board.convertToExcalidrawElements([{ type: "ellipse", id: "mio", x: 40, y: 220, width: 90, height: 60 }], { regenerateIds: false })], captureUpdate: "IMMEDIATELY" })`);
      // …y llegan, a la vez, lo de dos agentes.
      await host({ t: "scene", scene: scene(rect("caja", 40), agent("deClaude", 260, "Claude Code"), agent("deCodex", 480, "Codex")),
        editable: true, needsPreview: false, colors: { "Claude Code": "#D97757", Codex: "#5BA3E0" } });
      assert.ok(await until(`document.querySelector(".claupet-drawing") !== null`, 3000), "no se vio el trazo");
      assert.ok(await until(`[...board.api.getAppState().collaborators.values()].some((c) => c.username === "Claude Code" || c.username === "Codex")`, 3000), "no se vio el cursor");
      assert.ok(await until(`!document.querySelector(".claupet-drawing") && board.api.getSceneElements().filter((e) => ["deClaude", "deCodex", "mio", "caja"].includes(e.id) && e.opacity === 100).length === 4`, 6000));
    });

    await t.test("al guardar van las dos cosas: lo de la persona y lo de los agentes", async () => {
      const save = await until(`${sent("save")}.at(-1)`, 6000);
      assert.ok(save, "no guardó");
      const ids = JSON.parse(save.scene).elements.map((e) => e.id);
      for (const id of ["caja", "mio", "deClaude", "deCodex"]) assert.ok(ids.includes(id), `falta ${id}`);
      assert.ok(!save.scene.includes("claupetOpacity"), "se guardó la marca de la animación");
    });

    await t.test("lo seleccionado se avisa", async () => {
      await run(`board.api.updateScene({ appState: { selectedElementIds: { caja: true } } })`);
      assert.ok(await until(`${sent("selection")}.at(-1)?.ids?.[0] === "caja"`));
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await edge.close();
  }
});
