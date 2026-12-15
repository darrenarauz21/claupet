// Lo que completa la página para la 2.8.2, en Edge sin ventana y con un WebView2 falso: Ctrl+Z también deshace lo de la
// IA, Ctrl+J va a la caja, una sola cabecera insertada en un documento, el aviso cuando la IA dibuja fuera de la vista,
// Excalidraw en el idioma de la app y lo que pasa si la Console no pudo guardar. Uso: npm run build && npm test.
import { test } from "node:test";
import assert from "node:assert/strict";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { openEdge } from "./edge.mjs";

const folder = path.join(path.dirname(fileURLToPath(import.meta.url)), "..", "salida");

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
const rect = (id, x, extra = {}) => ({ id, type: "rectangle", x, y: 40, width: 120, height: 80, strokeColor: "#1e1e1e", backgroundColor: "transparent",
  fillStyle: "solid", strokeWidth: 2, roughness: 1, opacity: 100, angle: 0, seed: 1, version: 1, versionNonce: 1, isDeleted: false,
  groupIds: [], boundElements: null, link: null, locked: false, roundness: null, frameId: null, updated: 1, ...extra });
const agent = (id, x, who = "Claude Code") => rect(id, x, { customData: { claupetAuthor: who } });

/** Lo de cada prueba: abrir Edge, esperar algo, lo que mandó la página y mandarle algo como la Console. */
async function edgeFor() {
  const edge = await openEdge({ folder, http: true, initScript });
  const { run } = edge;
  const until = (expr, ms = 5000) => run(`new Promise((res) => { const t0 = Date.now(); (function w() {
    const v = (${expr}); if (v) res(v); else if (Date.now() - t0 > ${ms}) res(null); else setTimeout(w, 50); })(); })`, ms + 3000);
  const sent = (type) => `window.__sent.filter((m) => m.t === ${JSON.stringify(type)})`;
  const host = (message) => run(`window.__host(${JSON.stringify(message)})`);
  // Una tecla con Ctrl, donde la recibe Excalidraw (su contenedor): devuelve si alguien la atendió (preventDefault).
  const ctrl = (key) => run(`(() => {
    const e = new KeyboardEvent("keydown", { key: ${JSON.stringify(key)}, code: "Key" + ${JSON.stringify(key.toUpperCase())}, ctrlKey: true, bubbles: true, cancelable: true });
    (document.querySelector(".excalidraw") ?? document).dispatchEvent(e);
    return e.defaultPrevented;
  })()`);
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  return { ...edge, until, sent, host, ctrl, sleep };
}

test("Ctrl+Z: si lo último fue de la IA, lo deshace ella; si la persona tocó algo después, es el de Excalidraw", async (t) => {
  const { open, run, log, close, until, sent, host, ctrl, sleep } = await edgeFor();
  try {
    await t.test("lo que llega de un agente (agentLast) hace que Ctrl+Z le pida a la Console deshacer lo de la IA", async () => {
      assert.equal((await open("index-full.html")).ready, true);
      await host({ t: "scene", scene: scene(rect("caja", 40)), editable: true, needsPreview: false });
      assert.ok(await until(`board.state().editing === true`));
      assert.equal(await run(`board.state().agentLast`), false);
      await host({ t: "scene", scene: scene(rect("caja", 40), agent("deClaude", 260)), editable: true, needsPreview: false, agentLast: true });
      assert.ok(await until(`board.state().agentLast === true && board.api.getSceneElements().some((e) => e.id === "deClaude" && e.opacity === 100)`, 6000));
      assert.equal(await ctrl("z"), true, "Ctrl+Z no se atendió");
      assert.ok(await until(`${sent("ai-undo")}.length === 1`));
      // Mientras la Console responde, otro Ctrl+Z no lo vuelve a pedir.
      await ctrl("z");
      await sleep(200);
      assert.equal(await run(`${sent("ai-undo")}.length`), 1);
    });

    await t.test("si la Console pregunta, sigue siendo de la IA; hecho, el próximo Ctrl+Z ya no", async () => {
      await host({ t: "undo", state: "confirm", by: "Claude Code", count: 1, conflicts: 1 });
      assert.ok(await until(`!!document.querySelector(".cp-toast")`));
      assert.equal(await run(`board.state().agentLast`), true);
      await host({ t: "undo", state: "done", by: "Claude Code", count: 1 });
      assert.ok(await until(`board.state().agentLast === false`));
    });

    // Como la Console: cada vez, la pizarra entera.
    const s3 = scene(rect("caja", 40), agent("deClaude", 260), agent("deCodex", 480, "Codex"));
    const s4 = scene(rect("caja", 40), agent("deClaude", 260), agent("deCodex", 480, "Codex"), agent("otro", 700));

    await t.test("sin nada de la IA para deshacer, lo dice y el próximo Ctrl+Z es el de Excalidraw", async () => {
      await host({ t: "scene", scene: s3, editable: true, needsPreview: false, agentLast: true });
      assert.ok(await until(`board.state().agentLast === true && board.api.getSceneElements().some((e) => e.id === "deCodex" && e.opacity === 100)`, 6000));
      await ctrl("z");
      assert.ok(await until(`${sent("ai-undo")}.length === 2`));
      await host({ t: "undo", state: "none" });
      assert.ok(await until(`board.state().agentLast === false && document.querySelector(".cp-toast")?.textContent === "No hay nada de la IA para deshacer aquí."`));
    });

    await t.test("si la persona cambia algo después de la IA, Ctrl+Z es el de Excalidraw", async () => {
      await host({ t: "scene", scene: s4, editable: true, needsPreview: false, agentLast: true });
      assert.ok(await until(`board.state().agentLast === true && board.api.getSceneElements().some((e) => e.id === "otro" && e.opacity === 100)`, 6000));
      const before = await run(`${sent("ai-undo")}.length`);
      // La persona dibuja (con el mouse en la pizarra): queda en el historial de Excalidraw.
      await run(`window.dispatchEvent(new PointerEvent("pointerdown", { bubbles: true }))`);
      await run(`board.api.updateScene({ elements: [...board.api.getSceneElementsIncludingDeleted(), ...board.convertToExcalidrawElements([{ type: "ellipse", id: "mio", x: 40, y: 260, width: 90, height: 60 }], { regenerateIds: false })], captureUpdate: "IMMEDIATELY" })`);
      assert.ok(await until(`board.state().agentLast === false`), "no notó el cambio de la persona");
      await ctrl("z");
      await sleep(300);
      assert.equal(await run(`${sent("ai-undo")}.length`), before, "le pidió a la Console lo que era de Excalidraw");
      assert.ok(await until(`!board.api.getSceneElements().some((e) => e.id === "mio")`), "Excalidraw no deshizo lo de la persona");
    });

    await t.test("lo de un agente que llega cuando la persona tiene algo sin mandar no es lo último", async () => {
      await run(`window.dispatchEvent(new PointerEvent("pointerdown", { bubbles: true }))`);
      await run(`board.api.updateScene({ elements: [...board.api.getSceneElementsIncludingDeleted(), ...board.convertToExcalidrawElements([{ type: "ellipse", id: "rapido", x: 40, y: 400, width: 90, height: 60 }], { regenerateIds: false })], captureUpdate: "IMMEDIATELY" })`);
      // Antes de que la página lo mande a guardar (900 ms), llega lo de un agente.
      await host({ t: "scene", scene: scene(rect("caja", 40), agent("deClaude", 260), agent("deCodex", 480, "Codex"), agent("otro", 700), agent("ultimo", 900)),
        editable: true, needsPreview: false, agentLast: true });
      assert.ok(await until(`board.api.getSceneElements().some((e) => e.id === "ultimo")`, 6000));
      assert.equal(await run(`board.state().agentLast`), false);
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await close();
  }
});

test("Ctrl+J: a pantalla completa, a su caja; dentro de un documento, a la Console", async (t) => {
  const { open, run, log, close, until, sent, host, ctrl } = await edgeFor();
  const claude = { id: "s1", name: "Claude Code", initial: "C", color: "#D97757", folder: "pagos" };
  try {
    await t.test("a pantalla completa, Ctrl+J enfoca la caja para pedir", async () => {
      assert.equal((await open("index-full.html")).ready, true);
      await host({ t: "scene", scene: scene(rect("caja", 40)), editable: true, needsPreview: false });
      await host({ t: "ask", visible: true, placeholder: "Pídale algo a Claude Code…", chosen: [claude], all: [{ ...claude, on: true, sub: "pagos" }], sessions: [] });
      assert.ok(await until(`!!document.querySelector(".cp-composer textarea")`));
      assert.equal(await ctrl("j"), true);
      assert.ok(await until(`document.activeElement === document.querySelector(".cp-composer textarea")`));
      assert.equal(await run(`${sent("key")}.length`), 0, "a pantalla completa no hace falta la Console");
    });

    await t.test("dentro de un documento, Ctrl+J va a la Console (que hace lo mismo que con el foco afuera)", async () => {
      assert.equal((await open("index.html")).ready, true);
      await host({ t: "scene", scene: scene(rect("caja", 40)), editable: true, needsPreview: false });
      assert.equal(await ctrl("j"), true);
      assert.ok(await until(`${sent("key")}.at(-1)?.k === "j"`));
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await close();
  }
});

test("insertada en un documento: sin su cabecera; cuenta su explicación y la empieza cuando se la piden", async (t) => {
  const { open, run, log, close, until, sent, host } = await edgeFor();
  const explained = JSON.stringify({ type: "excalidraw", version: 2, source: "claupet", elements: [rect("pago", 40), rect("error", 400)], appState: {}, files: {},
    claupetSteps: { by: "Claude Code", at: 1, steps: [{ text: "La persona paga.", ids: ["pago"] }, { text: "Si falla, el error.", ids: ["error"] }] } });
  try {
    await t.test("no pone su cabecera (la pone Canvas) y se dibuja igual con doble clic", async () => {
      assert.equal((await open("index-insertada.html")).ready, true);
      await run(`localStorage.setItem("claupet.pizarra.voz", "0")`);
      await host({ t: "scene", scene: explained, editable: true, needsPreview: false, title: "Flujo de pago" });
      assert.ok(await until(`board.api.getSceneElements().length === 2`));
      assert.equal(await run(`!!document.querySelector(".cp-head")`), false);
      assert.equal(await run(`document.body.classList.contains("headless")`), true);
      await run(`document.querySelector(".cp-board").dispatchEvent(new MouseEvent("dblclick", { bubbles: true }))`);
      assert.ok(await until(`${sent("editing")}.at(-1)?.on === true`));
      await run(`window.__host({ t: "done" })`);
      assert.ok(await until(`${sent("editing")}.at(-1)?.on === false`));
    });

    await t.test("le dice a la Console qué explicación tiene, y la empieza con {t:\"present\"}", async () => {
      assert.ok(await until(`${sent("steps")}.at(-1)?.count === 2 && ${sent("steps")}.at(-1)?.by === "Claude Code"`));
      await host({ t: "present" });
      assert.ok(await until(`document.querySelector(".cp-caption")?.textContent === "La persona paga."`));
      assert.ok(await until(`${sent("steps")}.at(-1)?.presenting === true`));
      await run(`window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }))`);
      assert.ok(await until(`${sent("steps")}.at(-1)?.presenting === false`));
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await close();
  }
});

test("la IA dibuja fuera de la vista mientras la persona usa la pizarra: un aviso en el borde la lleva allá", async (t) => {
  const { open, run, log, close, until, host } = await edgeFor();
  const away = `document.querySelector(".cp-away")`;
  try {
    await t.test("con la persona tocando la pizarra, la vista no se mueve y aparece «Claude Code dibuja allá»", async () => {
      assert.equal((await open("index-full.html")).ready, true);
      await host({ t: "scene", scene: scene(rect("caja", 40)), editable: true, needsPreview: false });
      assert.ok(await until(`board.state().editing === true && board.api.getSceneElements().length === 1`));
      await new Promise((r) => setTimeout(r, 300)); // que termine de cargar (la primera carga ajusta la vista)
      await run(`board.api.updateScene({ appState: { scrollX: 0, scrollY: 0, zoom: { value: 1 } } })`);
      await run(`window.dispatchEvent(new PointerEvent("pointerdown", { bubbles: true }))`);
      await host({ t: "scene", scene: scene(rect("caja", 40), agent("lejos", 6000)), editable: true, needsPreview: false, agentLast: true,
        colors: { "Claude Code": "#D97757" } });
      assert.ok(await until(`${away}?.textContent === "Claude Code dibuja allá"`, 4000), "no apareció el aviso");
      assert.equal(await run(`board.api.getAppState().scrollX`), 0, "la vista se movió sola");
      // A la derecha (allá está lo que dibuja), dentro de la vista.
      const where = await run(`(() => { const r = ${away}.getBoundingClientRect(); return { x: r.left + r.width / 2, w: innerWidth }; })()`);
      assert.ok(where.x > where.w / 2 && where.x < where.w, `el aviso no está a la derecha: ${JSON.stringify(where)}`);
    });

    await t.test("al tocarlo, la vista va hacia allá y el aviso se va", async () => {
      await run(`${away}.click()`);
      assert.ok(await until(`(() => { const s = board.api.getAppState(); return -s.scrollX + s.width / s.zoom.value > 6000; })()`, 3000), "la vista no fue");
      assert.ok(await until(`!${away}`));
    });

    await t.test("con la persona quieta, la vista va sola y no hay aviso", async () => {
      await run(`board.api.updateScene({ appState: { scrollX: 0, scrollY: 0, zoom: { value: 1 } } })`);
      await new Promise((r) => setTimeout(r, 4200));
      await host({ t: "scene", scene: scene(rect("caja", 40), agent("lejos", 6000), agent("abajo", 40, "Codex")), editable: true, needsPreview: false,
        agentLast: true });
      await host({ t: "scene", scene: scene(rect("caja", 40), agent("lejos", 6000), agent("abajo", 40, "Codex"), { ...agent("muyLejos", 40), y: 9000 }),
        editable: true, needsPreview: false, agentLast: true });
      assert.ok(await until(`board.api.getAppState().scrollY < -5000`, 4000), "la vista no fue sola");
      assert.equal(await run(`!!${away}`), false);
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await close();
  }
});

test("Excalidraw y la voz, en el idioma de la app", async (t) => {
  const { open, run, log, close, until } = await edgeFor();
  try {
    await t.test("en japonés, Excalidraw habla japonés", async () => {
      assert.equal((await open("index-ja.html")).ready, true);
      assert.ok(await until(`document.querySelector(".excalidraw .help-icon")?.title.startsWith("ヘルプ")`, 8000),
        `Excalidraw no está en japonés: ${await run(`document.querySelector(".excalidraw .help-icon")?.title`)}`);
    });

    await t.test("en español, en español", async () => {
      assert.equal((await open("index-full.html")).ready, true);
      assert.ok(await until(`document.querySelector(".excalidraw .help-icon")?.title.startsWith("Ayuda")`, 8000),
        `Excalidraw no está en español: ${await run(`document.querySelector(".excalidraw .help-icon")?.title`)}`);
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await close();
  }
});

test("pasar de 4 MB no pierde trabajo en silencio", async (t) => {
  const { open, run, log, close, until, sent, host, sleep } = await edgeFor();
  const notice = `document.querySelector(".cp-unsaved")`;
  const draw = (id, x) => run(`board.api.updateScene({ elements: [...board.api.getSceneElementsIncludingDeleted(), ...board.convertToExcalidrawElements([{ type: "ellipse", id: ${JSON.stringify(id)}, x: ${x}, y: 260, width: 90, height: 60 }], { regenerateIds: false })], captureUpdate: "IMMEDIATELY" })`);
  try {
    await t.test("si la Console no lo guardó, la página avisa y lo conserva como no guardado", async () => {
      assert.equal((await open("index-full.html")).ready, true);
      await host({ t: "scene", scene: scene(rect("caja", 40)), editable: true, needsPreview: false });
      assert.ok(await until(`board.state().editing === true`));
      await draw("grande", 300);
      const first = await until(`${sent("save")}[0]`, 6000);
      assert.ok(first, "no guardó");
      await host({ t: "saved", ok: false, reason: "size" });
      assert.ok(await until(`${notice}?.textContent === "La pizarra pasa de 4 MB y lo último no se guardó. Quite o achique imágenes."`));
      assert.equal(await run(`board.state().failed`), true);
      assert.ok(await run(`board.api.getSceneElements().some((e) => e.id === "grande")`), "se perdió lo dibujado");
    });

    await t.test("lo de un agente que llega no lo da por guardado: se vuelve a mandar, con lo de la persona", async () => {
      const before = await run(`${sent("save")}.length`);
      await host({ t: "scene", scene: scene(rect("caja", 40), agent("deClaude", 600)), editable: true, needsPreview: false, agentLast: true });
      const again = await until(`${sent("save")}.length > ${before} && ${sent("save")}.at(-1)`, 8000);
      assert.ok(again, "no lo volvió a mandar");
      const ids = JSON.parse(again.scene).elements.map((e) => e.id);
      assert.ok(ids.includes("grande") && ids.includes("deClaude"), `faltan elementos: ${ids}`);
    });

    await t.test("el próximo cambio se vuelve a mandar y, si se guarda, el aviso se va", async () => {
      const before = await run(`${sent("save")}.length`);
      await draw("chico", 500);
      assert.ok(await until(`${sent("save")}.length > ${before}`, 6000), "no lo volvió a mandar");
      await host({ t: "saved", ok: true });
      assert.ok(await until(`!${notice} && board.state().failed === false`));
      // Guardado: lo mismo no se manda otra vez.
      const saves = await run(`${sent("save")}.length`);
      await sleep(1500);
      assert.equal(await run(`${sent("save")}.length`), saves);
    });

    await t.test("con otro error, la página dice cuál", async () => {
      await draw("otro", 700);
      assert.ok(await until(`${sent("save")}.at(-1)?.scene.includes('"otro"')`, 6000));
      await host({ t: "saved", ok: false, reason: "error", message: "No hay un canvas x." });
      assert.ok(await until(`${notice}?.textContent === "Lo último de la pizarra no se guardó: No hay un canvas x."`));
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await close();
  }
});
