// La barra para pedir de la pizarra a pantalla completa, dentro de la página (así flota sobre el lienzo de verdad, con
// sus bordes y su sombra), y «Señalar»: un clic marca un punto y arrastrar, una zona, donde la IA tiene que dibujar.
//
// La Console manda {t:"ask", visible, sessions, chosen, all, placeholder} con a quién se le pide y qué hace cada sesión
// (sessions: {id, name, initial, color, status: busy|waiting|done, step, reply}) y {t:"mic", state, text, note} con cómo
// va el micrófono (state: 0 apagado, 1 escuchando, 2 lo que va entendiendo, 3 pasando a texto, 4 lo oído); la página
// responde {t:"ask-send", text, place}, {t:"ask-toggle", id}, {t:"ask-new"}, {t:"ask-reveal", id}, {t:"ask-stop", id},
// {t:"ask-dismiss", id}, {t:"ask-undo", id}, {t:"ask-mic"} y {t:"place", x, y, width, height} (o {t:"place", clear: true}).
import React from "react";

const h = React.createElement;

let setAskState = () => {};
let setPlaceState = () => {};
let setMicState = () => {};
let tick = () => {};
let focusInput = () => {};
let sendText = () => {};

/** La vista se movió (desplazar, acercar): la marca se vuelve a poner en su lugar de la pizarra. */
export const onScroll = () => tick();

/** Lo de la barra que manda la Console. true si era para ella. */
export function askMessage(message) {
  switch (message.t) {
    case "ask": setAskState(message); return true;
    case "ask-focus": focusInput(); return true;
    case "mic": setMicState(message); return true;
    case "place": if (message.clear) setPlaceState(null); return true;
    default: return false;
  }
}

/** Para la barra sobre lo seleccionado: escribir en la barra (Preguntar) o mandar un pedido hecho (Explicar, Mejorar). */
export const askAbout = () => focusInput();
export const askNow = (text) => sendText(text);

const icons = {
  send: "M12,19 V5 M6,11 L12,5 L18,11",
  chevron: "M6,9.5 L12,15.5 L18,9.5",
  close: "M6,6 L18,18 M18,6 L6,18",
  check: "M5,12.5 L10,17.5 L19,7",
  plus: "M12,5 V19 M5,12 H19",
  warn: "M12,4 L21,19.5 H3 Z M12,10 V14 M12,17 H12.01",
  pin: "M12,21 C12,21 5,14.5 5,9.5 A7,7 0 0 1 19,9.5 C19,14.5 12,21 12,21 Z M12,7.5 A2,2 0 1 0 12,11.5 A2,2 0 1 0 12,7.5 Z",
  mic: "M12,3.5 A3,3 0 0 1 15,6.5 V11.5 A3,3 0 0 1 9,11.5 V6.5 A3,3 0 0 1 12,3.5 Z M5.5,11 A6.5,6.5 0 0 0 18.5,11 M12,17.5 V20.5",
  undo: "M9,6.5 L4.5,11 L9,15.5 M4.5,11 H14.5 A5,5 0 0 1 14.5,21 H11",
  select: "M4,8 V5 A1,1 0 0 1 5,4 H8 M16,4 H19 A1,1 0 0 1 20,5 V8 M20,16 V19 A1,1 0 0 1 19,20 H16 M8,20 H5 A1,1 0 0 1 4,19 V16",
};
const icon = (name) => h("svg", { viewBox: "0 0 24 24", "aria-hidden": true }, h("path", { d: icons[name] }));

function Avatar({ s, size }) {
  return h("span", { className: size === "dot" ? "cp-dot" : "cp-avatar", style: { background: s.color } }, size === "dot" ? null : s.initial);
}

/**
 * Qué hace una sesión. Trabajando o esperando su permiso: una píldora corta («Claude dibuja: …», Detener). Al terminar,
 * lo que respondió, con su botón para cerrarlo.
 */
function Status({ s, text, post }) {
  if (s.status === "done")
    return h("div", { className: "cp-reply-card" },
      h("div", { className: "cp-reply-head" }, h(Avatar, { s }), h("b", null, s.name),
        h("button", { className: "cp-undo", title: text.undoTip, onClick: () => post({ t: "ask-undo", id: s.id }) }, icon("undo"), text.undo),
        h("button", { className: "cp-icon small", title: text.close, "aria-label": text.close, onClick: () => post({ t: "ask-dismiss", id: s.id }) }, icon("close"))),
      h("div", { className: "cp-reply" }, s.reply));
  if (s.status === "waiting")
    return h("div", { className: "cp-status warn" },
      icon("warn"), h("b", null, `${s.name}: `), h("span", null, text.permission),
      h("button", { onClick: () => post({ t: "ask-reveal", id: s.id }) }, text.answer));
  return h("div", { className: "cp-status" },
    h("span", { className: "cp-spin", style: { borderTopColor: s.color } }),
    h("b", null, `${s.name}: `), h("span", null, s.step || text.thinking),
    h("span", { className: "cp-status-sep" }, "·"),
    h("button", { onClick: () => post({ t: "ask-stop", id: s.id }) }, text.stop));
}

/** Elegir a quién se le pide: varias sesiones a la vez, o una nueva para esta pizarra. */
function Menu({ all, text, post, close }) {
  const ref = React.useRef(null);
  React.useEffect(() => {
    const away = (e) => { if (ref.current && !ref.current.contains(e.target) && !e.target.closest?.(".cp-who")) close(); };
    const key = (e) => { if (e.key === "Escape") { e.stopPropagation(); close(); } };
    window.addEventListener("pointerdown", away, { capture: true });
    window.addEventListener("keydown", key, { capture: true });
    return () => {
      window.removeEventListener("pointerdown", away, { capture: true });
      window.removeEventListener("keydown", key, { capture: true });
    };
  }, [close]);
  return h("div", { ref, className: "cp-menu", role: "menu" },
    h("div", { className: "cp-menu-title" }, text.who),
    all.map((s) => h("button", { key: s.id, className: "cp-menu-item", role: "menuitemcheckbox", "aria-checked": s.on, onClick: () => post({ t: "ask-toggle", id: s.id }) },
      h(Avatar, { s }),
      h("span", { className: "cp-menu-text" }, h("span", null, s.name), h("small", null, s.sub)),
      h("span", { className: s.on ? "cp-check on" : "cp-check" }, s.on ? icon("check") : null))),
    all.length > 0 ? h("div", { className: "cp-menu-line" }) : null,
    h("button", { className: "cp-menu-item", onClick: () => { post({ t: "ask-new" }); close(); } },
      h("span", { className: "cp-avatar plus" }, icon("plus")), h("span", { className: "cp-menu-text" }, h("span", null, text.newSession))));
}

/**
 * La capa de la pizarra a pantalla completa: la marca de lo señalado, el modo «Señalar» y la barra. view() da la vista
 * de Excalidraw (desplazamiento, acercamiento y dónde empieza el lienzo); selection, cuántos elementos hay elegidos.
 */
export function AskLayer({ text, post, view, selection }) {
  const [ask, setAsk] = React.useState(null);
  const [place, setPlace] = React.useState(null);
  const [pointing, setPointing] = React.useState(false);
  const [, setTick] = React.useState(0);
  const [menu, setMenu] = React.useState(false);
  const [draft, setDraft] = React.useState("");
  const [drag, setDrag] = React.useState(null);
  // El micrófono: si escucha, lo que va entendiendo y un aviso (que se va solo al rato).
  const [mic, setMic] = React.useState({ on: false, heard: "", note: "" });
  const input = React.useRef(null);
  const bar = React.useRef(null);
  const noteTimer = React.useRef(0);
  setAskState = setAsk;
  setPlaceState = setPlace;
  setMicState = (m) => {
    clearTimeout(noteTimer.current);
    if (m.state === 4 && typeof m.text === "string" && m.text.trim()) {
      // Lo oído queda en la caja, para enviarlo con Enter (o cambiarlo antes).
      setDraft((d) => (d.trim() ? `${d.trimEnd()} ${m.text.trim()}` : m.text.trim()));
      setMic({ on: false, heard: "", note: "" });
      setTimeout(() => input.current?.focus(), 0);
      return;
    }
    const on = m.state >= 1 && m.state <= 3;
    setMic((was) => ({ on, heard: m.state === 2 ? (m.text ?? "") : on ? was.heard : "", note: m.note ?? (on ? was.note : "") }));
    if (!on && m.note) noteTimer.current = setTimeout(() => setMic((was) => (was.on ? was : { ...was, note: "" })), 6000);
  };
  tick = () => setTick((n) => n + 1);
  focusInput = () => input.current?.focus();

  const send = (value) => {
    value = (value ?? "").trim();
    if (!value) return false;
    post({ t: "ask-send", text: value, place });
    setMenu(false);
    return true;
  };
  sendText = send;

  // Dónde empieza el lienzo dentro de la capa, y de la vista a la pizarra (y al revés).
  const v = view();
  const z = v?.zoom?.value ?? 1;
  const toScene = (cx, cy) => ({ x: (cx - (v?.offsetLeft ?? 0)) / z - (v?.scrollX ?? 0), y: (cy - (v?.offsetTop ?? 0)) / z - (v?.scrollY ?? 0) });
  const toLayer = (x, y) => ({ x: (x + (v?.scrollX ?? 0)) * z, y: (y + (v?.scrollY ?? 0)) * z });

  // Esc deja de señalar.
  React.useEffect(() => {
    if (!pointing) return undefined;
    const key = (e) => { if (e.key === "Escape") { e.stopPropagation(); setPointing(false); setDrag(null); } };
    window.addEventListener("keydown", key, { capture: true });
    return () => window.removeEventListener("keydown", key, { capture: true });
  }, [pointing]);

  // El alto de la barra: «Volver al contenido» de Excalidraw se pone encima.
  React.useLayoutEffect(() => {
    const visible = !!ask?.visible;
    document.body.classList.toggle("asking", visible);
    if (!visible || !bar.current) return undefined;
    const measure = () => document.body.style.setProperty("--cp-ask-h", `${bar.current?.offsetHeight ?? 60}px`);
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(bar.current);
    return () => observer.disconnect();
  }, [ask?.visible]);

  const layers = [];
  // La marca: una zona (rectángulo punteado) o un punto (que late), en su lugar de la pizarra.
  if (place) {
    const at = toLayer(place.x, place.y);
    layers.push(place.width > 0 || place.height > 0
      ? h("div", { key: "place", className: "cp-place", style: { left: at.x, top: at.y, width: place.width * z, height: place.height * z } }, h("span", null, text.here))
      : h("div", { key: "place", className: "cp-point", style: { left: at.x, top: at.y } }));
  }
  // Señalando: el lienzo no se dibuja; un clic es un punto y arrastrar, una zona.
  if (pointing) {
    const rect = drag && { left: Math.min(drag.x0, drag.x1), top: Math.min(drag.y0, drag.y1), width: Math.abs(drag.x1 - drag.x0), height: Math.abs(drag.y1 - drag.y0) };
    layers.push(h("div", {
      key: "pointing",
      className: "cp-pointing",
      onPointerDown: (e) => { e.currentTarget.setPointerCapture(e.pointerId); setDrag({ x0: e.clientX, y0: e.clientY, x1: e.clientX, y1: e.clientY }); },
      onPointerMove: (e) => { if (drag) setDrag({ ...drag, x1: e.clientX, y1: e.clientY }); },
      onPointerUp: (e) => {
        if (!drag) return;
        const small = Math.abs(e.clientX - drag.x0) < 6 && Math.abs(e.clientY - drag.y0) < 6;
        let next;
        if (small) {
          const p = toScene(e.clientX, e.clientY);
          next = { x: Math.round(p.x), y: Math.round(p.y), width: 0, height: 0 };
        } else {
          const a = toScene(Math.min(drag.x0, e.clientX), Math.min(drag.y0, e.clientY));
          const b = toScene(Math.max(drag.x0, e.clientX), Math.max(drag.y0, e.clientY));
          next = { x: Math.round(a.x), y: Math.round(a.y), width: Math.round(b.x - a.x), height: Math.round(b.y - a.y) };
        }
        setPlace(next);
        post({ t: "place", ...next });
        setDrag(null);
        setPointing(false);
        setTimeout(() => input.current?.focus(), 0);
      },
    },
    h("div", { className: "cp-pointing-hint" }, text.pointHint),
    rect ? h("div", { className: "cp-place drawing", style: rect }) : null));
  }

  if (ask?.visible) {
    const chosen = ask.chosen ?? [];
    const sessions = ask.sessions ?? [];
    const who = chosen.length === 0 ? text.chooseAgents
      : chosen.length === 1 ? (chosen[0].folder ? `${chosen[0].name} · ${chosen[0].folder}` : chosen[0].name)
        : text.agents(chosen.length);
    const replies = sessions.filter((s) => s.status === "done");
    const working = sessions.filter((s) => s.status !== "done");
    layers.push(h("div", { key: "bar", ref: bar, className: "cp-ask" },
      replies.map((s) => h(Status, { key: s.id, s, text, post })),
      working.length > 0 ? h("div", { className: "cp-statuses" }, working.map((s) => h(Status, { key: s.id, s, text, post }))) : null,
      menu ? h(Menu, { all: ask.all ?? [], text, post, close: () => setMenu(false) }) : null,
      mic.on || mic.note
        ? h("div", { className: mic.on ? "cp-note on" : "cp-note", role: "status" }, mic.heard ? `«${mic.heard}»` : mic.note)
        : null,
      h("div", { className: "cp-composer" },
        h("button", { className: "cp-who", "aria-expanded": menu, "aria-haspopup": "menu", title: text.whoTip, onClick: () => setMenu(!menu) },
          chosen.length <= 1
            ? h("span", { className: "cp-dot", style: { background: chosen[0]?.color ?? "var(--cp-ter)" } })
            : h("span", { className: "cp-faces" }, chosen.slice(0, 3).map((s) => h(Avatar, { key: s.id, s }))),
          h("span", { className: "cp-who-name" }, who), icon("chevron")),
        selection > 0 ? h("span", { className: "cp-tag", title: text.selectionTip }, icon("select"), text.elements(selection)) : null,
        place ? h("span", { className: "cp-tag", title: text.placeTip },
          icon("pin"), place.width > 0 || place.height > 0 ? text.zone : text.point,
          h("button", { className: "cp-tag-x", title: text.remove, "aria-label": text.remove, onClick: () => { setPlace(null); post({ t: "place", clear: true }); } }, icon("close"))) : null,
        h("textarea", {
          ref: input, rows: 1, value: draft, placeholder: mic.on ? text.listening : ask.placeholder ?? "",
          onChange: (e) => setDraft(e.target.value),
          onKeyDown: (e) => {
            e.stopPropagation(); // las teclas de la barra no son atajos de Excalidraw
            if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); if (send(draft)) setDraft(""); }
            else if (e.key === "Escape") e.currentTarget.blur();
          },
        }),
        h("button", { className: pointing ? "cp-icon on" : "cp-icon", "aria-pressed": pointing, title: text.pointTip, "aria-label": text.pointTip,
          onClick: () => setPointing(!pointing) }, icon("pin")),
        h("button", { className: mic.on ? "cp-icon cp-mic on" : "cp-icon cp-mic", "aria-pressed": mic.on, title: mic.on ? text.micStop : text.mic,
          "aria-label": mic.on ? text.micStop : text.mic, onClick: () => post({ t: "ask-mic" }) }, icon("mic")),
        h("button", { className: "cp-send", title: text.send, "aria-label": text.send, disabled: !draft.trim(), onClick: () => { if (send(draft)) setDraft(""); } }, icon("send")))));
  }
  return h(React.Fragment, null, layers);
}
