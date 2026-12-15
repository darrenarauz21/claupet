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

    await t.test("la cabecera dice qué es; doble clic dibuja con el riel, «Hecho» termina y «Abrir» la pide entera", async () => {
      await host({ t: "scene", scene: empty, editable: true, needsPreview: false, title: "Flujo de pago" });
      assert.ok(await until(`document.querySelector(".cp-head")?.textContent.includes("Flujo de pago")`));
      assert.equal(await run(`!!document.querySelector(".cp-rail")`), false, "sin dibujar no va el riel");
      await run(`document.querySelector(".cp-board").dispatchEvent(new MouseEvent("dblclick", { bubbles: true }))`);
      assert.ok(await until(`${sent("editing")}.at(-1)?.on === true`));
      assert.ok(await until(`document.body.classList.contains("editing") && !document.querySelector(".claupet-empty") && !!document.querySelector(".cp-rail")`));
      // La barra de arriba de Excalidraw no se ve: el riel la reemplaza.
      assert.equal(await run(`getComputedStyle(document.querySelector(".excalidraw .shapes-section")).display`), "none");
      await run(`[...document.querySelectorAll(".cp-head button")].find((b) => b.textContent === "Hecho").click()`);
      assert.ok(await until(`${sent("editing")}.at(-1)?.on === false`));
      await run(`[...document.querySelectorAll(".cp-head button")].find((b) => b.textContent.includes("Abrir")).click()`);
      assert.ok(await until(`${sent("expand")}.length === 1`));
    });

    await t.test("a pantalla completa se dibuja siempre, sin cabecera y sin pasar la rueda", async () => {
      assert.equal((await edge.open("index-full.html")).ready, true);
      await host({ t: "scene", scene: scene(rect("grande", 40)), editable: true, needsPreview: false });
      assert.ok(await until(`board.state().editing === true`));
      assert.equal(await run(`board.state().full`), true);
      assert.equal(await run(`!!document.querySelector(".cp-head")`), false);
      assert.ok(await until(`!!document.querySelector(".cp-rail")`));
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

test("explicar por pasos", async (t) => {
  const edge = await openEdge({ folder, http: true, initScript });
  const { run, log } = edge;
  const until = (expr, ms = 5000) => run(`new Promise((res) => { const t0 = Date.now(); (function w() {
    const v = (${expr}); if (v) res(v); else if (Date.now() - t0 > ${ms}) res(null); else setTimeout(w, 50); })(); })`, ms + 3000);
  const host = (message) => run(`window.__host(${JSON.stringify(message)})`);
  const key = (k) => run(`window.dispatchEvent(new KeyboardEvent("keydown", { key: ${JSON.stringify(k)}, bubbles: true, cancelable: true }))`);
  const explained = (at, ...steps) => JSON.stringify({ type: "excalidraw", version: 2, source: "claupet", elements: [rect("pago", 40), rect("error", 900)],
    appState: {}, files: {}, claupetSteps: { by: "Claude Code", at, steps } });
  const twoSteps = [{ title: "El pago", text: "La persona paga con su tarjeta.", ids: ["pago"] }, { title: "Si falla", text: "Ve por qué falló.", ids: ["error"] }];
  const caption = `document.querySelector(".cp-caption")?.textContent`;

  try {
    await t.test("con una explicación, «Explicar» la reproduce: subtítulo, lo iluminado y la vista hacia ahí", async () => {
      assert.equal((await edge.open("index-full.html")).ready, true);
      await run(`localStorage.setItem("claupet.pizarra.voz", "0")`);
      await host({ t: "scene", scene: explained(1, ...twoSteps), editable: true, needsPreview: false });
      assert.ok(await until(`!!document.querySelector(".cp-explain")`), "no apareció «Explicar»");
      assert.equal(await run(`board.state().presenting`), null, "la que ya estaba no empieza sola");
      await run(`document.querySelector(".cp-explain").click()`);
      assert.ok(await until(`${caption} === "La persona paga con su tarjeta."`));
      assert.equal(await run(`document.querySelectorAll(".cp-spot").length`), 1);
      assert.ok(await until(`document.querySelector(".cp-pline")?.textContent.includes("1 de 2")`));
      assert.equal(await run(`board.api.getAppState().viewModeEnabled`), true, "mientras se explica, solo se mira");
      // Ni el zoom ni la ayuda de Excalidraw: solo el reproductor.
      assert.ok(await until(`getComputedStyle(document.querySelector(".excalidraw .layer-ui__wrapper__footer-left")).opacity === "0"`));
      assert.ok(await until(`document.body.classList.contains("presenting") && getComputedStyle(document.querySelector(".cp-rail") ?? document.body).display !== "none"`));
    });

    await t.test("→ pasa al siguiente y la vista va hacia lo suyo; Esc sale y se vuelve a dibujar", async () => {
      await key("ArrowRight");
      assert.ok(await until(`${caption} === "Ve por qué falló."`));
      // Al rato, «error» queda en el centro de la vista.
      assert.ok(await until(`(() => {
        const s = board.api.getAppState(); const z = s.zoom.value;
        const cx = (900 + 60 + s.scrollX) * z, cy = (40 + 40 + s.scrollY) * z;
        return Math.abs(cx - s.width / 2) < 4 && Math.abs(cy - s.height / 2) < 4;
      })()`, 3000), "la vista no fue hacia el paso");
      await key("Escape");
      assert.ok(await until(`board.state().presenting === null && !document.querySelector(".cp-player")`));
      assert.ok(await until(`board.api.getAppState().viewModeEnabled === false`));
    });

    await t.test("una explicación nueva empieza sola y avanza sola", async () => {
      await new Promise((r) => setTimeout(r, 4300)); // sin tocar la pizarra
      await host({ t: "scene", scene: explained(2, ...twoSteps), editable: true, needsPreview: false });
      assert.ok(await until(`board.state().presenting === 0`, 3000), "no empezó sola");
      assert.ok(await until(`${caption} === "Ve por qué falló."`, 6000), "no avanzó sola");
      // Al terminar se detiene en el último paso, para verlo de nuevo.
      assert.ok(await until(`document.querySelector(".cp-pplay")?.getAttribute("aria-label") === "Desde el comienzo"`, 6000));
      await key("Escape");
    });

    await t.test("dentro del documento, «Explicar» va en la cabecera", async () => {
      assert.equal((await edge.open("index.html")).ready, true);
      await host({ t: "scene", scene: explained(3, ...twoSteps), editable: true, needsPreview: false, title: "Flujo de pago" });
      assert.ok(await until(`[...document.querySelectorAll(".cp-head button")].some((b) => b.textContent === "Explicar")`));
      await run(`[...document.querySelectorAll(".cp-head button")].find((b) => b.textContent === "Explicar").click()`);
      assert.ok(await until(`${caption} === "La persona paga con su tarjeta."`));
      // Mientras se explica, el doble clic no empieza a dibujar.
      await run(`document.querySelector(".cp-board").dispatchEvent(new MouseEvent("dblclick", { bubbles: true }))`);
      await new Promise((r) => setTimeout(r, 300));
      assert.equal(await run(`board.state().editing`), false);
      await run(`[...document.querySelectorAll(".cp-pexit")][0].click()`);
      assert.ok(await until(`board.state().presenting === null`));
      // Sin explicación (la quitaron), no hay botón.
      await host({ t: "scene", scene: scene(rect("pago", 40)), editable: true, needsPreview: false });
      assert.ok(await until(`![...document.querySelectorAll(".cp-head button")].some((b) => b.textContent === "Explicar")`));
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await edge.close();
  }
});

test("la barra para pedir, señalar, lo seleccionado y las capturas", async (t) => {
  const edge = await openEdge({ folder, http: true, initScript });
  const { run, log } = edge;
  const until = (expr, ms = 5000) => run(`new Promise((res) => { const t0 = Date.now(); (function w() {
    const v = (${expr}); if (v) res(v); else if (Date.now() - t0 > ${ms}) res(null); else setTimeout(w, 50); })(); })`, ms + 3000);
  const sent = (type) => `window.__sent.filter((m) => m.t === ${JSON.stringify(type)})`;
  const host = (message) => run(`window.__host(${JSON.stringify(message)})`);
  const claude = { id: "a1", name: "Claude Code", initial: "C", color: "#D97757", folder: "pagos" };
  const pointer = (type, x, y) => run(`document.querySelector(".cp-pointing").dispatchEvent(new PointerEvent(${JSON.stringify(type)}, { bubbles: true, clientX: ${x}, clientY: ${y}, pointerId: 1 }))`);
  const tool = (label) => `document.querySelector('.cp-rail-tool[aria-label^="${label}"]')`;

  try {
    await t.test("la barra la arma la Console: a quién se le pide y qué hace cada sesión", async () => {
      assert.equal((await edge.open("index-full.html")).ready, true);
      await host({ t: "scene", scene: scene(rect("caja", 40), rect("otra", 260)), editable: true, needsPreview: false });
      assert.ok(await until(`board.state().editing === true`));
      await host({ t: "ask", visible: true, placeholder: "Pídale algo a la IA sobre la pizarra…", chosen: [claude],
        all: [{ ...claude, on: true, sub: "pagos · Flujo" }],
        sessions: [{ ...claude, status: "busy", step: "Dibuja en la pizarra" }] });
      assert.ok(await until(`document.querySelector(".cp-who")?.textContent.includes("Claude Code · pagos")`));
      assert.ok(await until(`document.querySelector(".cp-status")?.textContent.includes("Dibuja en la pizarra")`));
      // Detener le pide a la Console que pare esa sesión.
      await run(`[...document.querySelectorAll(".cp-status button")].find((b) => b.textContent === "Detener").click()`);
      assert.ok(await until(`${sent("ask-stop")}.at(-1)?.id === "a1"`));
      // El menú: elegir otra sesión o abrir una nueva.
      await run(`document.querySelector(".cp-who").click()`);
      assert.ok(await until(`!!document.querySelector(".cp-menu")`));
      await run(`document.querySelector(".cp-menu-item").click()`);
      assert.ok(await until(`${sent("ask-toggle")}.at(-1)?.id === "a1"`));
    });

    await t.test("la barra queda entre el zoom y la ayuda de Excalidraw, sin taparlos", async () => {
      const overlap = await run(`(() => {
        const bar = document.querySelector(".cp-composer").getBoundingClientRect();
        const hits = [".zoom-actions", ".help-icon"].map((s) => document.querySelector(s)?.getBoundingClientRect()).filter(Boolean);
        return hits.length === 2 && !hits.some((r) => r.left < bar.right && r.right > bar.left && r.top < bar.bottom && r.bottom > bar.top);
      })()`);
      assert.equal(overlap, true);
    });

    await t.test("señalar una zona: queda marcada y va con el pedido, en unidades de la pizarra", async () => {
      await run(`board.api.updateScene({ appState: { scrollX: 0, scrollY: 0, zoom: { value: 1 } } })`);
      await run(`document.querySelector('.cp-composer [aria-label^="Señalar"]').click()`);
      assert.ok(await until(`!!document.querySelector(".cp-pointing")`));
      await run(`document.querySelector(".cp-pointing").setPointerCapture = () => {}`);
      await pointer("pointerdown", 300, 200);
      await pointer("pointermove", 500, 320);
      await pointer("pointerup", 500, 320);
      const place = await until(`${sent("place")}.at(-1)`);
      const offset = await run(`(() => { const s = board.api.getAppState(); return [s.offsetLeft, s.offsetTop]; })()`);
      assert.deepEqual([place.x, place.y, place.width, place.height], [300 - offset[0], 200 - offset[1], 200, 120]);
      assert.ok(await until(`!!document.querySelector(".cp-place") && !document.querySelector(".cp-pointing")`));
      assert.ok(await until(`[...document.querySelectorAll(".cp-tag")].some((t) => t.textContent.includes("Zona"))`));
      // La marca se queda en su lugar de la pizarra al mover la vista.
      const before = await run(`document.querySelector(".cp-place").getBoundingClientRect().left`);
      await run(`board.api.updateScene({ appState: { scrollX: 100 } })`);
      assert.ok(await until(`Math.round(document.querySelector(".cp-place").getBoundingClientRect().left) === ${Math.round(before) + 100}`));
    });

    await t.test("Enter manda el pedido con la zona; Shift+Enter es otra línea", async () => {
      await run(`(() => {
        const box = document.querySelector(".cp-composer textarea");
        Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, "value").set.call(box, "Dibuja aquí la pantalla de error");
        box.dispatchEvent(new Event("input", { bubbles: true }));
      })()`);
      await run(`document.querySelector(".cp-composer textarea").dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", shiftKey: true, bubbles: true }))`);
      await new Promise((r) => setTimeout(r, 200));
      assert.equal(await run(`${sent("ask-send")}.length`), 0);
      await run(`document.querySelector(".cp-composer textarea").dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true }))`);
      const ask = await until(`${sent("ask-send")}.at(-1)`);
      assert.equal(ask.text, "Dibuja aquí la pantalla de error");
      assert.equal(ask.place.width, 200);
      assert.ok(await until(`document.querySelector(".cp-composer textarea").value === ""`));
      // Quitar la zona.
      await run(`document.querySelector(".cp-tag-x").click()`);
      assert.ok(await until(`${sent("place")}.at(-1)?.clear === true && !document.querySelector(".cp-place")`));
    });

    await t.test("sobre lo seleccionado: Preguntar, Explicar y Mejorar", async () => {
      await run(`board.api.updateScene({ appState: { scrollX: 0, scrollY: 0, selectedElementIds: { caja: true } } })`);
      assert.ok(await until(`!!document.querySelector(".cp-selbar")`));
      assert.ok(await until(`[...document.querySelectorAll(".cp-tag")].some((t) => t.textContent.includes("1 elemento"))`));
      await run(`[...document.querySelectorAll(".cp-selbar button")].find((b) => b.textContent === "Explicar").click()`);
      assert.ok(await until(`${sent("ask-send")}.at(-1)?.text.startsWith("Explícame")`));
      await run(`board.api.updateScene({ appState: { selectedElementIds: {} } })`);
      assert.ok(await until(`!document.querySelector(".cp-selbar")`));
    });

    await t.test("el riel cambia la herramienta", async () => {
      await run(`${tool("Rectángulo")}.click()`);
      assert.ok(await until(`board.api.getAppState().activeTool.type === "rectangle" && ${tool("Rectángulo")}.classList.contains("on")`));
      await run(`${tool("Seleccionar")}.click()`);
      assert.ok(await until(`board.api.getAppState().activeTool.type === "selection"`));
      // Las propiedades de Excalidraw (color, trazo) se ven solo con «Estilo»: si no, tapan el dibujo.
      await run(`board.api.updateScene({ appState: { selectedElementIds: { caja: true } } })`);
      const panel = `document.querySelector(".excalidraw .App-menu__left")`;
      assert.ok(await until(`!!${panel}`));
      assert.equal(await run(`getComputedStyle(${panel}).display`), "none");
      await run(`${tool("Estilo")}.click()`);
      assert.ok(await until(`getComputedStyle(${panel}).display !== "none"`));
      await run(`${tool("Estilo")}.click()`);
      await run(`board.api.updateScene({ appState: { selectedElementIds: {} } })`);
    });

    await t.test("capturas: lo que se ve, todo, una zona y una zona vacía (sin imagen)", async () => {
      const asks = [["v", "view"], ["t", "all"], ["z", "area", { x: 30, y: 30, width: 100, height: 100 }], ["n", "area", { x: 5000, y: 5000, width: 10, height: 10 }]];
      for (const [id, of, area] of asks) {
        await host({ t: "shot", id, of, area });
        const answer = await until(`window.__sent.find((m) => m.t === "shot" && m.id === ${JSON.stringify(id)})`, 8000);
        assert.ok(answer, `no respondió ${of}`);
        if (id === "n") assert.equal(answer.png, null);
        else assert.match(answer.png, /^data:image\/png;base64,/, of);
      }
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await edge.close();
  }
});
