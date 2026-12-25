namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// Canvas en vivo: lo que un agente de la Terminal escribe en el canvas abierto se ve mientras lo escribe. La entrada de
/// canvas_edit llega a pedazos (AgentTranscript.CanvasInput) y se lee a medias (CanvasDraft); cada agente tiene su
/// cursor, su color y su píldora con «Detener», y el texto aparece letra a letra a 90 caracteres por segundo. Cuando el
/// cambio se aplica (llega al disco), queda marcado un momento y el aviso ofrece «Deshacer». Los agentes de afuera, que no
/// mandan su entrada a pedazos, llegan terminados y se animan al aplicarse (CanvasPane.Arrivals.cs).
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>Un agente que está escribiendo en un canvas: su paso, lo que lleva llegado y cuánto ya se muestra.</summary>
    sealed class Writer
    {
        public required TerminalAgent Agent { get; init; }
        public required string Name { get; init; }
        public required string StepId { get; init; }
        public required string DocId { get; init; }
        public required Color Color { get; set; }
        public CanvasDraft? Draft { get; set; }
        /// <summary>Cuándo empezó (el orden entre agentes: el primero da el color a la sección compartida).</summary>
        public DateTime Started { get; init; }
        /// <summary>Lo que llegó en total y cuándo (para que lo que se muestra no se atrase más de 400 ms).</summary>
        public List<(DateTime At, int Length)> Arrivals { get; } = [];
        public int Received { get; set; }
        /// <summary>Cuántas letras ya se muestran (de todos sus textos, en orden).</summary>
        public double Typed { get; set; }
        /// <summary>La última vez que creció lo que se muestra (el cursor parpadea tras 600 ms quieto).</summary>
        public DateTime Grew { get; set; }
        /// <summary>La última vez que llegó algo (el aviso «escribe allá» se va 9 s después).</summary>
        public DateTime Wrote { get; set; }
        /// <summary>Hasta cuándo se ve la etiqueta del nombre (2,6 s desde que empieza cada tramo) y en qué tramo va.</summary>
        public DateTime LabelUntil { get; set; }
        public int Tramo { get; set; } = -1;
        /// <summary>Ya llegó la entrada entera: se está aplicando.</summary>
        public bool Complete { get; set; }
        /// <summary>El cursor y la etiqueta del último dibujo (se rehacen con cada dibujo del texto).</summary>
        public Border? Bar { get; set; }
        public Border? Label { get; set; }
        /// <summary>Sin animaciones: la última vez que se mostró un tramo de palabras (a lo más cada 250 ms).</summary>
        public DateTime Chunked { get; set; }
    }

    readonly List<Writer> _writers = [];
    readonly HashSet<AgentTranscript> _listening = [];
    readonly DispatcherTimer _writeTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    DateTime _lastTick;

    /// <summary>La hora (las pruebas la mueven a mano).</summary>
    internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    /// <summary>El ritmo de escritura y el atraso máximo de lo que se muestra.</summary>
    const double TypingRate = 90;
    static readonly TimeSpan MaxLag = TimeSpan.FromMilliseconds(400);

    /// <summary>Escucha a las sesiones de la Terminal (las que se abren después, también).</summary>
    void ListenWriters()
    {
        if (_sessions is null) return;
        foreach (var session in _sessions.List())
        {
            if (!_listening.Add(session.Agent.Transcript)) continue;
            var agent = session.Agent;
            var name = session.Name;
            agent.Transcript.CanvasInput += input => OnCanvasInput(agent, name, input);
        }
    }

    /// <summary>Lo que escribe en Canvas una sesión de la Terminal (las pruebas lo llaman directo).</summary>
    internal void OnCanvasInput(TerminalAgent agent, string name, CanvasStream input)
    {
        var writer = _writers.FirstOrDefault(w => w.StepId == input.StepId);
        switch (input.State)
        {
            case CanvasStreamState.Writing or CanvasStreamState.Complete:
                // canvas_create: el canvas todavía no existe y no hay dónde verlo (llega terminado, con su aviso).
                if (input.Tool != CanvasDraft.Edit || CanvasDraft.Read(input.Tool, input.Input) is not { CanvasId: { } docId } draft) return;
                var now = Clock();
                if (writer is null)
                {
                    writer = new Writer { Agent = agent, Name = name, StepId = input.StepId, DocId = docId, Color = WriterColor(name), Started = now, Grew = now };
                    _writers.Add(writer);
                }
                var shape = DraftShape(writer);
                writer.Draft = draft;
                writer.Wrote = now;
                writer.Received = Texts(draft).Sum(t => t.Text?.Length ?? 0);
                writer.Arrivals.Add((now, writer.Received));
                if (writer.Arrivals.Count > 400) writer.Arrivals.RemoveRange(0, 200);
                if (input.State == CanvasStreamState.Complete) writer.Complete = true;
                if (writer.DocId != _doc?.Id) return;
                _busy[name] = DateTime.UtcNow;
                // Otra sección (una nueva, otro tramo): se acomoda el documento. Lo que crece, lo pone al día el reloj.
                if (DraftShape(writer) != shape) Render(keepScroll: true);
                StartWriting();
                break;
            case CanvasStreamState.Done when writer is not null:
                writer.Complete = true;
                // Si el canvas ya cambió en el disco, se ve ahora (y se reconoce como suyo); si no, lo trae el vigilante.
                if (_doc?.Id == writer.DocId) OnDiskChanged(writer.DocId);
                if (_writers.Contains(writer)) DropWriter(writer, fade: false); // no cambió nada (una edición igual)
                break;
            case CanvasStreamState.Failed when writer is not null:
                Failed(writer);
                break;
            case CanvasStreamState.Cut when writer is not null:
                DropWriter(writer, fade: true);
                break;
        }
    }

    /// <summary>
    /// El color de quien escribe: el suyo (un especialista, el de su ficha); si otro que escribe a la vez ya lo usa, el
    /// primero libre de los especialistas.
    /// </summary>
    Color WriterColor(string name)
    {
        var own = (AuthorColor(name) as ISolidColorBrush)?.Color ?? Colors["Claude Code"];
        var used = _writers.Select(w => w.Color).ToHashSet();
        if (!used.Contains(own)) return own;
        foreach (var hex in Specialist.Colors)
            if (Color.Parse(hex) is var c && !used.Contains(c)) return c;
        return own;
    }

    /// <summary>Lo que cambia la forma del documento: qué secciones toca y cuáles agrega (no el texto que crece).</summary>
    static string DraftShape(Writer w) => w.Draft is not { } draft ? ""
        : string.Join('|', draft.Ops.Select(o => $"{o.Op}:{o.Id}:{o.After}:{o.Kind}:{(o.Op == "edit" ? o.FindDone : false)}"));

    /// <summary>Los textos que se escriben de una edición, en orden: el contenido nuevo, o el reemplazo (cuando ya llegó lo que busca).</summary>
    static IEnumerable<(int Op, string? Text, bool Done)> Texts(CanvasDraft draft)
    {
        for (var i = 0; i < draft.Ops.Count; i++)
        {
            var op = draft.Ops[i];
            switch (op.Op)
            {
                case "insert" or "replace" or "append":
                    yield return (i, op.Content ?? "", op.ContentDone);
                    break;
                case "edit" when op.FindDone:
                    yield return (i, op.Replace ?? "", op.ReplaceDone);
                    break;
            }
        }
    }

    /// <summary>Lo que se muestra de cada operación de un agente: su texto hasta donde va.</summary>
    Dictionary<int, (string Shown, bool Done)> Shown(Writer w)
    {
        var result = new Dictionary<int, (string, bool)>();
        if (w.Draft is not { } draft) return result;
        var budget = (int)Math.Floor(w.Typed);
        foreach (var (op, text, done) in Texts(draft))
        {
            var full = text ?? "";
            var n = Math.Clamp(budget, 0, full.Length);
            if (n > 0 && n < full.Length && char.IsHighSurrogate(full[n - 1])) n--;
            var shown = full[..n];
            // Sin animaciones, por palabras enteras: lo que falta de la palabra que se escribe todavía no se ve.
            if (!TerminalPane.Animate && !(done && n == full.Length) && shown.Length > 0 && !char.IsWhiteSpace(shown[^1]))
            {
                var cut = shown.LastIndexOfAny([' ', '\n', '\t']);
                shown = cut < 0 ? "" : shown[..(cut + 1)];
            }
            result[op] = (shown, done && n == full.Length);
            budget -= full.Length;
        }
        return result;
    }

    void StartWriting()
    {
        if (_writeTimer.IsEnabled) return;
        _lastTick = Clock();
        _writeTimer.Start();
    }

    /// <summary>
    /// Cada 50 ms (el redibujo del Markdown, a lo más): lo que se muestra avanza a 90 caracteres por segundo, y más rápido si
    /// se atrasa más de 400 ms; el cursor parpadea si se quedó quieto; la etiqueta se va; las marcas de lo terminado se apagan.
    /// </summary>
    internal void WriteTick()
    {
        var now = Clock();
        var dt = Math.Clamp((now - _lastTick).TotalSeconds, 0, 0.5);
        _lastTick = now;
        var grew = false;
        foreach (var w in _writers.Where(w => w.DocId == _doc?.Id).ToList())
        {
            var before = Math.Floor(w.Typed);
            if (TerminalPane.Animate)
            {
                // Lo que llegó hace más de 400 ms ya tiene que verse.
                var due = w.Arrivals.LastOrDefault(a => now - a.At >= MaxLag).Length;
                w.Typed = Math.Min(w.Received, Math.Max(w.Typed + TypingRate * dt, due));
            }
            else if (now - w.Chunked >= TimeSpan.FromMilliseconds(250))
            {
                w.Chunked = now;
                w.Typed = w.Received;
            }
            if (Math.Floor(w.Typed) != before)
            {
                w.Grew = now;
                grew = true;
            }
            // Cada tramo (una sección, un párrafo, un punto, un reemplazo) vuelve a mostrar la etiqueta, 2,6 s.
            var tramo = TramoOf(w);
            if (tramo != w.Tramo && tramo >= 0)
            {
                w.Tramo = tramo;
                w.LabelUntil = now + TimeSpan.FromSeconds(2.6);
            }
        }
        if (grew) RefreshLive();
        SettleDrawings(now);
        PaintCarets(now);
        TickArrivals(now);
        PaintAway(now);
        if (_writers.Count == 0 && _fresh.Count == 0 && _notes.Count == 0 && !AwayShown) _writeTimer.Stop();
    }

    /// <summary>En qué tramo va: cada operación y cada renglón nuevo con texto cuentan como uno.</summary>
    int TramoOf(Writer w)
    {
        var shown = Shown(w);
        if (shown.Count == 0) return -1;
        var tramo = 0;
        foreach (var (op, (text, _)) in shown)
        {
            tramo += 1;
            for (var i = 1; i < text.Length; i++)
                if (text[i - 1] == '\n' && text[i] != '\n') tramo++;
            if (text.Length == 0) break;
            _ = op;
        }
        return tramo;
    }

    /// <summary>El cursor parpadea tras 600 ms sin texto nuevo (1 s: 500 visible y 500 no); la etiqueta se va a su hora.</summary>
    void PaintCarets(DateTime now)
    {
        foreach (var w in _writers)
        {
            if (w.Bar is { } bar)
            {
                var idle = now - w.Grew - TimeSpan.FromMilliseconds(600);
                bar.Opacity = !TerminalPane.Animate || idle < TimeSpan.Zero || idle.TotalMilliseconds % 1000 < 500 ? 1 : 0;
            }
            if (w.Label is { } label) label.Opacity = now < w.LabelUntil ? 1 : 0;
        }
    }

    /// <summary>Un agente deja de escribir sin que su cambio se aplique (se cortó, se detuvo, no cambió nada).</summary>
    void DropWriter(Writer w, bool fade)
    {
        if (!_writers.Remove(w)) return;
        _busy.Remove(w.Name);
        if (w.DocId != _doc?.Id) return;
        // Una sección nueva que no llegó a guardarse se va en 150 ms; en una que ya existía, se va su píldora (si era solo suya).
        var leaving = new List<Control>();
        if (fade && TerminalPane.Animate)
        {
            leaving.AddRange(LiveNewHosts(w));
            foreach (var live in _liveHosts.Values.Where(l => !l.IsNew && l.Writers.Count == 1 && l.Writers[0] == w))
                if (live.Body.Parent is Grid host)
                    leaving.AddRange(host.Children.OfType<Border>().Where(b => b.Tag is "writing"));
        }
        if (leaving.Count == 0)
        {
            Render(keepScroll: true);
            return;
        }
        foreach (var control in leaving)
        {
            control.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) }];
            control.Opacity = 0;
        }
        DispatcherTimer.RunOnce(() => Render(keepScroll: true), TimeSpan.FromMilliseconds(150));
    }

    /// <summary>«Detener»: corta el turno de ese agente en su sesión y no se guarda nada de lo que iba escribiendo.</summary>
    void StopWriter(Writer w)
    {
        w.Agent.Interrupt();
        DropWriter(w, fade: true);
        Toast(L.T("Se detuvo a {0}. Lo que iba escribiendo no se guardó.", w.Name), Icons.Stop);
    }

    /// <summary>
    /// El cambio no se aplicó (lo que buscaba ya no estaba, otra versión…). Si otro agente cambió antes ese mismo tramo,
    /// una nota al pie de la sección dice por qué.
    /// </summary>
    void Failed(Writer w)
    {
        var edits = w.Draft?.Ops.Where(o => o is { Op: "edit", Id: not null, Find.Length: > 0 }).ToList() ?? [];
        DropWriter(w, fade: true);
        foreach (var op in edits)
            if (WinOver(w.DocId, op.Id!, op.Find!, w.Name) is { } winner)
            {
                ShowNote(op.Id!, winner, w.Name);
                break;
            }
    }

    /// <summary>
    /// Quién le ganó un tramo a otro agente: el último que cambió esa sección, si lo que el otro buscaba se pisa con lo que
    /// él cambió (los dos medidos en el texto de antes). Null si no se pisan.
    /// </summary>
    string? WinOver(string doc, string section, string find, string loser)
    {
        if (_wins.LastOrDefault(win => win.Doc == doc && win.Section == section) is not { Base: not null } win || win.Author == loser) return null;
        for (var at = win.Base.IndexOf(find, StringComparison.Ordinal); at >= 0; at = win.Base.IndexOf(find, at + 1, StringComparison.Ordinal))
            if (at < win.Start + win.Length && win.Start < at + find.Length) return win.Author;
        return null;
    }

    /// <summary>Los tramos que ganó cada agente: canvas, sección, quién, el texto de antes y lo que cambió en él.</summary>
    readonly List<(string Doc, string Section, string Author, string Base, int Start, int Length)> _wins = [];
}
