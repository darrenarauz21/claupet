// Mermaid en la pizarra, en Edge sin ventana y con un WebView2 falso: el conversor (uno simple y uno con error), el cuadro
// para pegar o escribir un diagrama (vista previa, error, insertar, cancelar), pegar un diagrama y los diagramas que piden
// los agentes por la Console. Uso: npm run build && npm test.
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

const empty = JSON.stringify({ type: "excalidraw", version: 2, source: "claupet", elements: [], appState: {}, files: {} });
const simple = "flowchart LR\n  A[Pago] -->|si falla| B[Error]\n  B --> C[Reintentar]";
const broken = "flowchart LR\n  A[Pago --> B(";

test("Mermaid en la pizarra", async (t) => {
  const edge = await openEdge({ folder, http: true, initScript });
  const { run, log } = edge;
  const until = (expr, ms = 8000) => run(`new Promise((res) => { const t0 = Date.now(); (function w() {
    const v = (${expr}); if (v) res(v); else if (Date.now() - t0 > ${ms}) res(null); else setTimeout(w, 50); })(); })`, ms + 3000);
  const sent = (type) => `window.__sent.filter((m) => m.t === ${JSON.stringify(type)})`;
  const host = (message) => run(`window.__host(${JSON.stringify(message)})`);
  // Escribir en el cuadro como lo haría la persona (React mira el evento input).
  const type = (value) => run(`(() => {
    const area = document.querySelector(".cp-mermaid textarea");
    Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, "value").set.call(area, ${JSON.stringify(value)});
    area.dispatchEvent(new Event("input", { bubbles: true }));
  })()`);
  const button = (label) => `[...document.querySelectorAll(".cp-mermaid-foot button")].find((b) => b.textContent === ${JSON.stringify(label)})`;

  try {
    assert.equal((await edge.open("index-full.html")).ready, true);
    await host({ t: "scene", scene: empty, editable: true, needsPreview: false });
    assert.ok(await until(`document.body.classList.contains("editing") && !!document.querySelector(".cp-rail")`));

    await t.test("reconoce un diagrama por su primera línea", async () => {
      assert.deepEqual(await run(`[
        board.looksLikeMermaid("flowchart LR\\nA-->B"),
        board.looksLikeMermaid("\\n%% un comentario\\nsequenceDiagram\\nA->>B: hola"),
        board.looksLikeMermaid("---\\ntitle: Pago\\n---\\ngraph TD\\nA-->B"),
        board.looksLikeMermaid("Hola, este es un texto"),
        board.looksLikeMermaid("graphics y más"),
      ]`), [true, true, true, false, false]);
    });

    await t.test("un diagrama simple se convierte en elementos editables", async () => {
      const r = await run(`board.mermaidToExcalidraw(${JSON.stringify(simple)}).then((r) => ({
        types: [...new Set(r.elements.map((e) => e.type))].sort(),
        texts: r.elements.filter((e) => e.type === "text").map((e) => e.text).sort(),
        files: Object.keys(r.files).length,
      }))`);
      assert.ok(r.types.includes("rectangle") && r.types.includes("arrow") && r.types.includes("text"), JSON.stringify(r.types));
      assert.deepEqual(r.texts.filter((x) => ["Pago", "Error", "Reintentar"].includes(x)), ["Error", "Pago", "Reintentar"]);
      assert.equal(r.files, 0, "no tiene que quedar como imagen");
    });

    await t.test("uno con error falla con el mensaje de Mermaid", async () => {
      const message = await run(`board.mermaidToExcalidraw(${JSON.stringify(broken)}).then(() => null, (e) => String(e?.message ?? e))`);
      assert.ok(message, "un diagrama con error no puede convertirse");
    });

    await t.test("el riel abre el cuadro; Escape lo cierra sin dejar de dibujar", async () => {
      await run(`document.querySelector(".cp-rail-mermaid").click()`);
      assert.ok(await until(`!!document.querySelector(".cp-mermaid textarea")`));
      assert.equal(await run(`document.activeElement === document.querySelector(".cp-mermaid textarea")`), true, "el texto toma el foco");
      assert.ok(await run(`document.querySelector(".cp-mermaid-preview").textContent.includes("La vista previa aparece aquí.")`));
      assert.equal(await run(`${button("Insertar")}.disabled`), true, "vacío no se inserta");
      await run(`document.querySelector(".cp-mermaid textarea").dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }))`);
      assert.ok(await until(`!document.querySelector(".cp-mermaid")`));
      assert.equal(await run(`board.state().editing`), true);
    });

    await t.test("con un error lo dice y no deja insertar", async () => {
      await run(`document.querySelector(".cp-rail-mermaid").click()`);
      assert.ok(await until(`!!document.querySelector(".cp-mermaid textarea")`));
      await type(broken);
      const note = await until(`document.querySelector(".cp-mermaid-note.error")?.textContent`);
      assert.ok(note?.startsWith("El diagrama tiene un error: "), note);
      assert.equal(await run(`${button("Insertar")}.disabled`), true);
      assert.equal(await run(`board.api.getSceneElements().length`), 0, "no puso nada");
    });

    await t.test("con un diagrama válido muestra la vista previa e Insertar lo pone en la pizarra", async () => {
      await type(simple);
      assert.ok(await until(`!!document.querySelector(".cp-mermaid-svg svg") && !${button("Insertar")}.disabled`));
      assert.equal(await run(`!!document.querySelector(".cp-mermaid-note.error")`), false);
      await run(`${button("Insertar")}.click()`);
      assert.ok(await until(`!document.querySelector(".cp-mermaid")`));
      const placed = await run(`board.api.getSceneElements().map((e) => ({ type: e.type, text: e.text ?? null, author: e.customData?.claupetAuthor ?? null }))`);
      assert.ok(placed.some((e) => e.text === "Pago") && placed.some((e) => e.type === "arrow"), JSON.stringify(placed));
      assert.ok(placed.every((e) => e.author === null), "lo que inserta la persona es suyo");
      assert.ok(await run(`Object.keys(board.api.getAppState().selectedElementIds).length > 0`), "queda seleccionado");
      const save = await until(`${sent("save")}.find((m) => JSON.parse(m.scene).elements.some((e) => e.text === "Pago"))`, 8000);
      assert.ok(save, "no se guardó");
    });

    await t.test("Cancelar no pone nada", async () => {
      const before = await run(`board.api.getSceneElements().length`);
      await run(`document.querySelector(".cp-rail-mermaid").click()`);
      assert.ok(await until(`!!document.querySelector(".cp-mermaid textarea")`));
      await type("graph TD\n  X --> Y");
      await run(`${button("Cancelar")}.click()`);
      assert.ok(await until(`!document.querySelector(".cp-mermaid")`));
      await new Promise((r) => setTimeout(r, 500));
      assert.equal(await run(`board.api.getSceneElements().length`), before);
    });

    await t.test("pegar un diagrama abre el cuadro con él, y se puede pegar como texto", async () => {
      const before = await run(`board.api.getSceneElements().length`);
      await run(`(() => {
        const data = new DataTransfer();
        data.setData("text/plain", ${JSON.stringify(simple)});
        document.querySelector(".excalidraw").dispatchEvent(new ClipboardEvent("paste", { clipboardData: data, bubbles: true, cancelable: true }));
      })()`);
      assert.ok(await until(`document.querySelector(".cp-mermaid textarea")?.value === ${JSON.stringify(simple)}`), "no abrió el cuadro con lo pegado");
      assert.ok(await run(`document.querySelector(".cp-mermaid-note").textContent.includes("parece un diagrama Mermaid")`));
      await new Promise((r) => setTimeout(r, 400));
      assert.equal(await run(`board.api.getSceneElements().length`), before, "Excalidraw no tiene que convertirlo por su cuenta");
      await run(`${button("Pegar como texto")}.click()`);
      assert.ok(await until(`!document.querySelector(".cp-mermaid")`));
      assert.ok(await until(`board.api.getSceneElements().some((e) => e.type === "text" && e.text.startsWith("flowchart LR"))`));
    });

    await t.test("pegar un texto común no abre el cuadro", async () => {
      await run(`(() => {
        const data = new DataTransfer();
        data.setData("text/plain", "Una nota cualquiera");
        document.querySelector(".excalidraw").dispatchEvent(new ClipboardEvent("paste", { clipboardData: data, bubbles: true, cancelable: true }));
      })()`);
      await new Promise((r) => setTimeout(r, 400));
      assert.equal(await run(`!!document.querySelector(".cp-mermaid")`), false);
    });

    await t.test("el diagrama de un agente: la página lo convierte y se lo devuelve a la Console", async () => {
      await host({ t: "mermaid", id: "md0001", code: simple, by: "Claude Code" });
      const reply = await until(`${sent("mermaid")}.find((m) => m.id === "md0001")`);
      assert.ok(reply, "no respondió");
      assert.equal(reply.error, undefined);
      const result = JSON.parse(reply.result);
      assert.ok(result.elements.some((e) => e.type === "text" && e.text === "Pago"));
      assert.ok(result.elements.some((e) => e.type === "arrow"));
    });

    await t.test("el de un agente con error: responde el error y se lo avisa a la persona", async () => {
      await host({ t: "mermaid", id: "md0002", code: broken, by: "Codex" });
      const reply = await until(`${sent("mermaid")}.find((m) => m.id === "md0002")`);
      assert.ok(reply?.error, "no respondió el error");
      assert.equal(reply.result, undefined);
      assert.ok(await until(`document.querySelector(".cp-toast")?.textContent.includes("Codex no pudo dibujar su diagrama Mermaid")`));
    });

    await t.test("nunca sale a internet ni falla", () => {
      assert.deepEqual(log.internet, []);
      assert.deepEqual(log.exceptions, []);
    });
  } finally {
    await edge.close();
  }
});
