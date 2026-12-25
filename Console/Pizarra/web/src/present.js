// El modo explicar: la pizarra contada por pasos (los arma un agente con board_present). Cada paso ilumina sus elementos,
// lleva la vista hacia ellos y muestra su subtítulo arriba; abajo, el reproductor (anterior, siguiente, pausa, voz y
// Salir). La voz es la de Claupet (la elegida en Ajustes): la página le pide a la Console {t:"say", id, text} y espera
// {t:"said", id, ok}; con ok false (sin la bandeja) usa la voz del sistema, solo si es local (no sale a internet).
import React from "react";

/** Lo que espera que la Console termine de decir, por id. */
const waiting = new Map();
let saying = 0;
/** La Console terminó de decirlo (ok) o no tiene la voz de Claupet (ok false). */
export function said(message) {
  const done = waiting.get(message.id);
  if (!done) return;
  waiting.delete(message.id);
  done(message.ok === true);
}

const h = React.createElement;

/** La explicación guardada en la escena (claupetSteps), o null. Lo que no tiene forma se descarta. */
export function readSteps(data) {
  const raw = data?.claupetSteps;
  if (!raw || typeof raw !== "object" || !Array.isArray(raw.steps)) return null;
  const list = raw.steps
    .filter((s) => s && typeof s.text === "string" && s.text.trim())
    .slice(0, 40)
    .map((s) => ({
      text: s.text.trim().slice(0, 600),
      title: typeof s.title === "string" ? s.title.trim().slice(0, 80) : "",
      ids: Array.isArray(s.ids) ? s.ids.filter((i) => typeof i === "string").slice(0, 30) : [],
    }));
  if (list.length === 0) return null;
  return { by: typeof raw.by === "string" ? raw.by : "", at: Number.isFinite(raw.at) ? raw.at : 0, list };
}

let tick = () => {};
/** La vista se movió: los elementos iluminados se vuelven a poner en su lugar. */
export const presentScroll = () => tick();

const reduced = matchMedia("(prefers-reduced-motion: reduce)").matches;
const icons = {
  prev: "M15,5 L8,12 L15,19",
  next: "M9,5 L16,12 L9,19",
  pause: "M8,5 V19 M16,5 V19",
  play: "M7,4.5 L19,12 L7,19.5 Z",
  replay: "M4.5,12 A7.5,7.5 0 1 0 7,6.4 M4.5,4.5 V9 H9",
  sound: "M4,9.5 H7.5 L12,5.5 V18.5 L7.5,14.5 H4 Z M15.5,9 A4,4 0 0 1 15.5,15 M18,6.5 A7.5,7.5 0 0 1 18,17.5",
  mute: "M4,9.5 H7.5 L12,5.5 V18.5 L7.5,14.5 H4 Z M16,9.5 L21,14.5 M21,9.5 L16,14.5",
};
const icon = (name) => h("svg", { viewBox: "0 0 24 24", "aria-hidden": true }, h("path", { d: icons[name] }));

/** La caja de un elemento en la pizarra (las flechas y líneas, por sus puntos). */
function boxOf(e) {
  const xs = e.points ? e.points.map((p) => e.x + p[0]) : [e.x, e.x + e.width];
  const ys = e.points ? e.points.map((p) => e.y + p[1]) : [e.y, e.y + e.height];
  return { minX: Math.min(...xs), minY: Math.min(...ys), maxX: Math.max(...xs), maxY: Math.max(...ys) };
}

/** Las cajas de esos elementos (los que ya no están se saltan). */
function boxes(api, ids) {
  const byId = new Map(api.getSceneElements().map((e) => [e.id, e]));
  return ids.map((id) => byId.get(id)).filter(Boolean).map(boxOf);
}

function union(list) {
  if (list.length === 0) return null;
  return list.reduce((a, b) => ({ minX: Math.min(a.minX, b.minX), minY: Math.min(a.minY, b.minY), maxX: Math.max(a.maxX, b.maxX), maxY: Math.max(a.maxY, b.maxY) }));
}

/** Mueve la vista de a poco hasta ese centro y ese acercamiento (sin movimiento, de una vez). */
function glide(api, to, ms = 650) {
  const s = api.getAppState();
  const from = { z: s.zoom.value, cx: s.width / 2 / s.zoom.value - s.scrollX, cy: s.height / 2 / s.zoom.value - s.scrollY };
  const place = (z, cx, cy) => api.updateScene({
    appState: { zoom: { value: z }, scrollX: s.width / 2 / z - cx, scrollY: s.height / 2 / z - cy },
    captureUpdate: "NEVER",
  });
  if (reduced || ms <= 0) {
    place(to.z, to.cx, to.cy);
    return () => {};
  }
  const t0 = performance.now();
  let frame = 0;
  const step = (now) => {
    const t = Math.min(1, (now - t0) / ms);
    const k = t < 0.5 ? 4 * t * t * t : 1 - (-2 * t + 2) ** 3 / 2; // ease-in-out
    place(from.z + (to.z - from.z) * k, from.cx + (to.cx - from.cx) * k, from.cy + (to.cy - from.cy) * k);
    if (t < 1) frame = requestAnimationFrame(step);
  };
  frame = requestAnimationFrame(step);
  return () => cancelAnimationFrame(frame);
}

/** Hacia los elementos del paso (o hacia toda la pizarra), dejando aire para el subtítulo y el reproductor. */
function cameraFor(api, ids) {
  const s = api.getAppState();
  const b = union(boxes(api, ids)) ?? union(api.getSceneElements().map(boxOf));
  if (!b) return null;
  const w = Math.max(b.maxX - b.minX, 40) + 80;
  const hh = Math.max(b.maxY - b.minY, 40) + 80;
  const z = Math.min(1.5, Math.max(0.2, Math.min((s.width * 0.8) / w, Math.max(120, s.height - 240) / hh)));
  return { z, cx: (b.minX + b.maxX) / 2, cy: (b.minY + b.maxY) / 2 };
}

/** La voz del sistema para el idioma de la app, solo si es local (no sale a internet); null si no hay. */
function voiceFor(lang) {
  if (!("speechSynthesis" in window)) return null;
  return speechSynthesis.getVoices().find((v) => v.localService && v.lang.toLowerCase().startsWith(lang)) ?? null;
}

const soundKey = "claupet.pizarra.voz";
const soundPref = () => { try { return localStorage.getItem(soundKey) !== "0"; } catch { return true; } };
const saveSound = (on) => { try { localStorage.setItem(soundKey, on ? "1" : "0"); } catch { /* sin almacenamiento */ } };

/** Lo que tarda un paso sin voz: lo que se tarda en leerlo, entre 3 y 12 segundos. */
const lengthOf = (text) => Math.min(12000, Math.max(3000, 1200 + text.length * 55));

/**
 * El reproductor. steps: la explicación; start: desde qué paso; lang: el idioma de la app (es, en, pt, fr, de, ja, zh),
 * el de la voz del sistema si hace falta; onExit: al salir (la vista vuelve a como estaba).
 */
export function Player({ api, steps, start, lang, text, post, onExit }) {
  // Con la Console al otro lado se puede pedir la voz de Claupet; si no, la del sistema (si hay una local).
  const bridge = !!window.chrome?.webview;
  const [index, setIndex] = React.useState(Math.min(start ?? 0, steps.length - 1));
  const [playing, setPlaying] = React.useState(true);
  const [ended, setEnded] = React.useState(false);
  const [sound, setSound] = React.useState(soundPref);
  const [voice, setVoice] = React.useState(() => voiceFor(lang));
  const [, setTick] = React.useState(0);
  const fill = React.useRef(null);
  const progress = React.useRef(0);
  const before = React.useRef(null);
  tick = () => setTick((n) => n + 1);
  const step = steps[index];

  // Al entrar se guarda la vista; al salir vuelve a ella.
  React.useEffect(() => {
    const s = api.getAppState();
    before.current = { z: s.zoom.value, cx: s.width / 2 / s.zoom.value - s.scrollX, cy: s.height / 2 / s.zoom.value - s.scrollY };
    document.body.classList.add("presenting");
    return () => {
      document.body.classList.remove("presenting");
      if ("speechSynthesis" in window) speechSynthesis.cancel();
      if (before.current) glide(api, before.current, 450);
    };
  }, [api]);

  // Las voces del sistema llegan un rato después de abrir la página.
  React.useEffect(() => {
    if (!("speechSynthesis" in window)) return undefined;
    const update = () => setVoice(voiceFor(lang));
    speechSynthesis.addEventListener("voiceschanged", update);
    return () => speechSynthesis.removeEventListener("voiceschanged", update);
  }, [lang]);

  // Cada paso lleva la vista hacia lo suyo.
  React.useEffect(() => {
    const to = cameraFor(api, step.ids);
    return to ? glide(api, to) : undefined;
  }, [api, index]);

  const go = React.useCallback((next) => {
    if (next < 0 || next >= steps.length) return;
    progress.current = 0;
    setEnded(false);
    setIndex(next);
  }, [steps.length]);

  // El tiempo del paso: con voz, hasta que termina de decirlo; sin voz, lo que se tarda en leerlo. Al final, se detiene.
  React.useEffect(() => {
    if (!playing) return undefined;
    const total = lengthOf(step.text);
    const t0 = performance.now() - progress.current * total;
    // Cómo se cuenta: con la voz de Claupet, con la del sistema o solo por tiempo. (Las voces del sistema que llegan
    // después no rehacen el paso: se miran al empezarlo.)
    let mode = !sound ? "time" : bridge ? "app" : voiceFor(lang) ? "local" : "time";
    let spoken = false;
    let stopped = false;
    let id = null;
    const local = () => {
      const v = voiceFor(lang);
      if (!v) {
        mode = "time";
        return;
      }
      mode = "local";
      const utterance = new SpeechSynthesisUtterance(step.text);
      utterance.voice = v;
      utterance.lang = v.lang;
      utterance.onend = utterance.onerror = () => { spoken = true; };
      speechSynthesis.cancel();
      speechSynthesis.speak(utterance);
    };
    if (mode === "app") {
      id = `paso-${++saying}`;
      waiting.set(id, (ok) => {
        if (stopped) return;
        if (ok) spoken = true;
        else local();
      });
      post({ t: "say", id, text: step.text });
    } else if (mode === "local") local();
    // Si la voz nunca avisa que terminó, el paso no se queda para siempre.
    const limit = total * 3 + 5000;
    let frame = 0;
    const run = (now) => {
      const p = (now - t0) / total;
      const done = mode === "time" ? p >= 1 : (spoken && now - t0 > 1200) || now - t0 > limit;
      if (done) {
        progress.current = 0;
        if (index < steps.length - 1) setIndex(index + 1);
        else {
          if (fill.current) fill.current.style.width = "100%";
          setPlaying(false);
          setEnded(true);
        }
        return;
      }
      progress.current = Math.min(p, mode === "time" ? 1 : 0.97);
      if (fill.current) fill.current.style.width = `${progress.current * 100}%`;
      frame = requestAnimationFrame(run);
    };
    frame = requestAnimationFrame(run);
    return () => {
      stopped = true;
      cancelAnimationFrame(frame);
      if (id) {
        waiting.delete(id);
        if (!spoken) post({ t: "say-stop" });
      }
      if (mode === "local" && "speechSynthesis" in window) speechSynthesis.cancel();
    };
  }, [playing, index, sound]);

  const toggle = React.useCallback(() => {
    if (ended) {
      progress.current = 0;
      setEnded(false);
      setIndex(0);
      setPlaying(true);
    } else setPlaying((on) => !on);
  }, [ended]);

  // Las teclas del reproductor, antes que las de Excalidraw.
  React.useEffect(() => {
    const key = (e) => {
      if (e.target instanceof HTMLElement && e.target.closest("textarea, input")) return;
      const action = { Escape: onExit, ArrowRight: () => go(index + 1), ArrowLeft: () => go(index - 1), " ": toggle }[e.key];
      if (!action) return;
      e.preventDefault();
      e.stopPropagation();
      action();
    };
    window.addEventListener("keydown", key, { capture: true });
    return () => window.removeEventListener("keydown", key, { capture: true });
  }, [index, go, toggle, onExit]);

  // Lo que se ilumina: cada elemento del paso, con aire alrededor, en su lugar de la vista.
  const s = api.getAppState();
  const z = s.zoom.value;
  const lit = boxes(api, step.ids).map((b) => ({
    left: (b.minX + s.scrollX) * z - 10, top: (b.minY + s.scrollY) * z - 10,
    width: (b.maxX - b.minX) * z + 20, height: (b.maxY - b.minY) * z + 20,
  }));

  return h("div", { className: "cp-present" },
    lit.length > 0
      ? h("svg", { className: "cp-dim", "aria-hidden": true },
        h("defs", null, h("mask", { id: "cp-holes" },
          h("rect", { width: "100%", height: "100%", fill: "white" }),
          lit.map((r, i) => h("rect", { key: i, x: r.left, y: r.top, width: r.width, height: r.height, rx: 12, fill: "black" })))),
        h("rect", { width: "100%", height: "100%", mask: "url(#cp-holes)" }))
      : null,
    lit.map((r, i) => h("div", { key: `${index}-${i}`, className: "cp-spot", style: r })),
    h("div", { key: `caption-${index}`, className: "cp-caption", role: "status", "aria-live": "polite" }, step.text),
    h("div", { className: "cp-player", role: "toolbar", "aria-label": text.explain },
      h("button", { className: "cp-pbtn", title: text.prev, "aria-label": text.prev, disabled: index === 0, onClick: () => go(index - 1) }, icon("prev")),
      h("div", { className: "cp-pinfo" },
        h("div", { className: "cp-pline" }, h("small", null, text.of(index + 1, steps.length)), step.title ? h("b", null, step.title) : null),
        h("div", { className: "cp-segs" }, steps.map((_, i) => h("span", { key: i, className: "cp-seg" },
          h("span", { ref: i === index ? fill : null, style: { width: i < index || (ended && i === index) ? "100%" : i === index ? `${progress.current * 100}%` : "0%" } }))))),
      h("button", { className: "cp-pbtn", title: text.next, "aria-label": text.next, disabled: index === steps.length - 1, onClick: () => go(index + 1) }, icon("next")),
      h("button", { className: "cp-pplay", title: ended ? text.replay : playing ? text.pause : text.play, "aria-label": ended ? text.replay : playing ? text.pause : text.play, onClick: toggle },
        icon(ended ? "replay" : playing ? "pause" : "play")),
      bridge || voice ? h("button", {
        className: sound ? "cp-pbtn" : "cp-pbtn off", title: sound ? text.mute : text.unmute, "aria-label": sound ? text.mute : text.unmute, "aria-pressed": sound,
        onClick: () => { saveSound(!sound); setSound(!sound); },
      }, icon(sound ? "sound" : "mute")) : null,
      h("button", { className: "cp-pexit", title: "Esc", onClick: onExit }, text.exit, h("kbd", null, "Esc"))));
}
