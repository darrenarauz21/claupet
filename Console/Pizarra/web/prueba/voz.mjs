// La voz y deshacer en la pizarra, con un WebView2 falso: el micrófono de la barra (lo hace la bandeja; aquí se le
// contesta como ella), la voz de Claupet en el modo explicar y los avisos de deshacer lo de la IA.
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

const rect = (id, x) => ({ id, type: "rectangle", x, y: 40, width: 120, height: 80, strokeColor: "#1e1e1e", backgroundColor: "transparent",
  fillStyle: "solid", strokeWidth: 2, roughness: 1, opacity: 100, angle: 0, seed: 1, version: 1, versionNonce: 1, isDeleted: false,
  groupIds: [], boundElements: null, link: null, locked: false, roundness: null, frameId: null, updated: 1 });
const scene = (extra = {}) => JSON.stringify({ type: "excalidraw", version: 2, source: "claupet", elements: [rect("pago", 40), rect("error", 400)], appState: {}, files: {}, ...extra });

test("el micrófono, la voz de Claupet y deshacer lo de la IA", async (t) => {
  const edge = await openEdge({ folder, http: true, initScript });
  const { run, log } = edge;
  const until = (expr, ms = 5000) => run(`new Promise((res) => { const t0 = Date.now(); (function w() {
    const v = (${expr}); if (v) res(v); else if (Date.now() - t0 > ${ms}) res(null); else setTimeout(w, 50); })(); })`, ms + 3000);
  const sent = (type) => `window.__sent.filter((m) => m.t === ${JSON.stringify(type)})`;
  const host = (message) => run(`window.__host(${JSON.stringify(message)})`);
  const claude = { id: "s1", name: "Claude Code", initial: "C", color: "#D97757", folder: "pagos" };
  const textarea = `document.querySelector(".cp-composer textarea")`;
  const micButton = `document.querySelector(".cp-mic")`;

  try {
    await t.test("el micrófono: escucha, muestra lo que entiende y deja lo oído en la caja", async () => {
      assert.equal((await edge.open("index-full.html")).ready, true);
      await host({ t: "scene", scene: scene(), editable: true, needsPreview: false });
      await host({ t: "ask", visible: true, placeholder: "Pídale algo a Claude Code…", chosen: [claude], all: [{ ...claude, on: true, sub: "pagos" }], sessions: [] });
      assert.ok(await until(`!!${micButton}`));
      await run(`${micButton}.click()`);
      assert.ok(await until(`${sent("ask-mic")}.length === 1`), "no le pidió el micrófono a la Console");
      await host({ t: "mic", state: 1, note: "Escuchando…" });
      assert.ok(await until(`${micButton}.classList.contains("on") && document.querySelector(".cp-note")?.textContent === "Escuchando…"`));
      await host({ t: "mic", state: 2, text: "dibuja el" });
      assert.ok(await until(`document.querySelector(".cp-note")?.textContent === "«dibuja el»"`));
      await host({ t: "mic", state: 4, text: "dibuja el error" });
      assert.ok(await until(`${textarea}.value === "dibuja el error" && !${micButton}.classList.contains("on")`));
      // Sin la bandeja (o sin micrófono): el aviso, que se va solo.
      await host({ t: "mic", state: 0, note: "Encienda el micrófono en Ajustes › Asistente." });
      assert.ok(await until(`document.querySelector(".cp-note")?.textContent.startsWith("Encienda")`));
    });

    await t.test("deshacer lo de una sesión, desde su respuesta", async () => {
      await host({ t: "ask", visible: true, chosen: [claude], all: [{ ...claude, on: true, sub: "pagos" }],
        sessions: [{ ...claude, status: "done", reply: "Listo: dibujé la pantalla de error." }] });
      assert.ok(await until(`!!document.querySelector(".cp-undo")`));
      await run(`document.querySelector(".cp-undo").click()`);
      assert.ok(await until(`${sent("ask-undo")}.at(-1)?.id === "s1"`));
    });

    await t.test("si alguien tocó algo después, pregunta; al terminar, avisa", async () => {
      await host({ t: "undo", state: "confirm", by: "Claude Code", count: 3, conflicts: 1 });
      assert.ok(await until(`document.querySelector(".cp-toast")?.textContent.includes("Claude Code cambió 3 elementos y uno se volvió a tocar después")`));
      assert.equal(await run(`document.querySelectorAll(".cp-toast button").length`), 3);
      await run(`[...document.querySelectorAll(".cp-toast button")].find((b) => b.textContent === "Todo").click()`);
      assert.ok(await until(`${sent("undo-confirm")}.at(-1)?.all === true && !document.querySelector(".cp-toast")`));
      await host({ t: "undo", state: "done", by: "Claude Code", count: 2 });
      assert.ok(await until(`document.querySelector(".cp-toast")?.textContent === "Se deshizo lo último de Claude Code: 2 elementos."`));
      // Si todo lo que hizo se volvió a tocar, «Solo lo demás» no tiene nada que hacer.
      await host({ t: "undo", state: "confirm", by: "Codex", count: 1, conflicts: 1 });
      assert.ok(await until(`[...document.querySelectorAll(".cp-toast button")].find((b) => b.textContent === "Solo lo demás")?.disabled === true`));
      await run(`[...document.querySelectorAll(".cp-toast button")].find((b) => b.textContent === "Cancelar").click()`);
      assert.ok(await until(`${sent("undo-confirm")}.at(-1)?.cancel === true`));
    });

    await t.test("en el menú, «Deshacer lo último de la IA»", async () => {
      await run(`document.querySelector('[data-testid="main-menu-trigger"]').click()`);
      const item = `[...document.querySelectorAll(".dropdown-menu-item")].find((b) => b.textContent.includes("Deshacer lo último de la IA"))`;
      assert.ok(await until(`!!${item}`), "no está en el menú");
      await run(`${item}.click()`);
      assert.ok(await until(`${sent("ai-undo")}.length === 1`));
    });

    await t.test("explicando con voz: pide la voz de Claupet y pasa al siguiente cuando terminó de decirlo", async () => {
      await run(`localStorage.setItem("claupet.pizarra.voz", "1")`);
      const steps = [{ text: "Primero, el pago.", ids: ["pago"] }, { text: "Si falla, el error.", ids: ["error"] }];
      // Llega nueva y nadie tocó la pizarra: empieza sola.
      await host({ t: "scene", scene: scene({ claupetSteps: { by: "Claude Code", at: 9, steps } }), editable: true, needsPreview: false });
      assert.ok(await until(`board.state().presenting === 0`));
      const say = await until(`${sent("say")}.at(-1)`);
      assert.equal(say?.text, "Primero, el pago.");
      // Sin terminar de decirlo no pasa (aunque el paso sea corto).
      await new Promise((r) => setTimeout(r, 1500));
      assert.ok(await run(`document.querySelector(".cp-caption").textContent === "Primero, el pago."`));
      await host({ t: "said", id: say.id, ok: true });
      assert.ok(await until(`document.querySelector(".cp-caption")?.textContent === "Si falla, el error."`, 3000));
      const second = await until(`${sent("say")}.find((m) => m.text === "Si falla, el error.")`);
      assert.ok(second, "no pidió decir el segundo paso");
      // Al salir a mitad, se corta lo que se decía.
      await run(`window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }))`);
      assert.ok(await until(`${sent("say-stop")}.length >= 1 && board.state().presenting === null`));
    });

    await t.test("sin la bandeja, la voz del sistema o el tiempo de lectura", async () => {
      await run(`board.present(0)`);
      const say = await until(`${sent("say")}.filter((m) => m.text === "Primero, el pago.").at(-1)`);
      await host({ t: "said", id: say.id, ok: false });
      // Con voz del sistema o sin ella, igual avanza.
      assert.ok(await until(`document.querySelector(".cp-caption")?.textContent === "Si falla, el error."`, 12000));
      await run(`window.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }))`);
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await edge.close();
  }
});
