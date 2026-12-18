namespace Claupet;

using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

/// <summary>
/// Canvas en vivo, lo que llega terminado: el cambio de un agente de la Terminal cuando se aplica, y el de un agente de
/// afuera (que no manda su entrada a pedazos). Lo nuevo queda marcado 1,5 s con el color de quien lo escribió y se apaga en
/// 250 ms; el aviso de abajo lo nombra y ofrece «Deshacer», que también está en «Más» de la sección.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>
    /// Lo que acaba de cambiar en una sección: de quién, si es toda la sección (fondo al 16 %) o tramos (marca al 22 %), hasta
    /// cuándo se ve, si llegó de afuera (con su píldora) y lo tachado que se ve un momento más (150 ms) al terminar un reemplazo.
    /// Phase cambia cuando hay que volver a dibujar la sección (entra en BlockKey).
    /// </summary>
    sealed record Fresh(string Author, Color Color, bool Whole, IReadOnlyList<(int Start, int Length)> Ranges, DateTime Start, DateTime Until,
        bool Outside, IReadOnlyList<(int At, string Text)> Ghosts, DateTime GhostUntil, bool FromWriter)
    {
        public bool Faded { get; set; }
        /// <summary>Dónde quedó el cursor de quien escribía (se va en 150 ms), o null.</summary>
        public int? Caret { get; init; }
        public string Phase => $"{Author}|{Ghosts.Count}";
    }

    readonly Dictionary<string, Fresh> _fresh = [];
    static readonly TimeSpan MarkTime = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// El cambio de un agente que se estaba escribiendo llegó al disco: lo nuevo queda marcado, la sección nueva toma el
    /// fondo al 16 % y el aviso lo dice con «Deshacer».
    /// </summary>
    void Finished(Writer w, CanvasChange change, CanvasDoc before, CanvasDoc after)
    {
        _writers.Remove(w);
        _busy.Remove(w.Name);
        var now = Clock();
        foreach (var id in change.Sections)
        {
            if (after.Section(id) is not { } now_) continue;
            var old = before.Section(id);
            // Ya se veía escribir: no vuelve a entrar. Una imagen no se veía (llega entera): aparece en 160 ms.
            if (now_.Kind == CanvasKinds.Image) _seen.Remove(id);
            else _seen.Add(id);
            // El cursor se va en 150 ms desde donde terminó.
            var caret = TerminalPane.Animate && now_.Kind is CanvasKinds.Markdown or CanvasKinds.Code ? now_.Content.Length : (int?)null;
            if (old is null || w.Draft?.Ops.Any(o => o.Op == "replace" && o.Id == id) == true)
            {
                _fresh[id] = new Fresh(w.Name, w.Color, true, [], now, now + MarkTime, false, [], now, true) { Caret = caret };
                continue;
            }
            var ranges = new List<(int, int)>();
            var ghosts = new List<(int, string)>();
            var from = 0;
            foreach (var op in w.Draft?.Ops.Where(o => o.Id == id) ?? [])
            {
                if (op is { Op: "edit", Find: { } find, Replace: { } replace })
                {
                    var at = now_.Content.IndexOf(replace, from, StringComparison.Ordinal);
                    if (at < 0) continue;
                    if (replace.Length > 0) ranges.Add((at, replace.Length));
                    // Lo tachado se va en 150 ms; sin animaciones, de una vez.
                    if (TerminalPane.Animate) ghosts.Add((at, find));
                    from = at + replace.Length;
                    caret = TerminalPane.Animate ? from : null;
                    if (old.Content.IndexOf(find, StringComparison.Ordinal) is var was and >= 0) _wins.Add((after.Id, id, w.Name, old.Content, was, find.Length));
                }
                else if (op is { Op: "append" } && now_.Content.Length > old.Content.Length)
                    ranges.Add((old.Content.Length, now_.Content.Length - old.Content.Length));
            }
            if (ranges.Count == 0 && Diff(old.Content, now_.Content) is { Length: > 0 } diff) ranges.Add(diff);
            if (caret is null && ranges.Count > 0 && TerminalPane.Animate) caret = ranges[^1].Item1 + ranges[^1].Item2;
            _fresh[id] = new Fresh(w.Name, w.Color, false, ranges, now, now + MarkTime, false, ghosts, now + TimeSpan.FromMilliseconds(150), true) { Caret = caret };
        }
        if (_wins.Count > 40) _wins.RemoveRange(0, 20);
        // Las páginas que se veían construir pasan a su sección guardada (las nuevas, en orden).
        var inserts = w.Draft?.Ops.Select((o, i) => (o, i)).Where(p => p.o.Op == "insert").Select(p => $"live:{w.StepId}:{p.i}").ToList() ?? [];
        var created = change.Sections.Where(id => before.Section(id) is null && after.Section(id) is { Kind: CanvasKinds.Html or CanvasKinds.Svg }).ToList();
        for (var i = 0; i < Math.Min(inserts.Count, created.Count); i++) HandOverPage(inserts[i], created[i]);
        foreach (var id in change.Sections.Where(id => before.Section(id) is not null && after.Section(id) is { Kind: CanvasKinds.Html or CanvasKinds.Svg })) HandOverPage(id, id);
        Announce(w.Name, after, before, change);
        StartWriting();
    }

    /// <summary>
    /// El cambio de un agente de afuera (no se vio escribir): llega entero; lo nuevo aparece y queda marcado 1,5 s, y la
    /// píldora dice «Llegó de {Agente}».
    /// </summary>
    void Arrived(CanvasChange change, CanvasDoc before, CanvasDoc after)
    {
        if (change.Author is not { } author) return;
        var color = (AuthorColor(author) as ISolidColorBrush)?.Color ?? Avalonia.Media.Colors.Gray;
        var now = Clock();
        foreach (var id in change.Sections)
        {
            if (after.Section(id) is not { } fresh) continue;
            var old = before.Section(id);
            if (old is null) _fresh[id] = new Fresh(author, color, true, [], now, now + MarkTime, true, [], now, false);
            else if (Diff(old.Content, fresh.Content) is { Length: > 0 } diff)
                _fresh[id] = new Fresh(author, color, false, [diff], now, now + MarkTime, true, [], now, false);
            else _fresh[id] = new Fresh(author, color, true, [], now, now + MarkTime, true, [], now, false);
        }
        _busy[author] = DateTime.UtcNow;
        Announce(author, after, before, change);
        StartWriting();
    }

    /// <summary>Lo que cambió entre dos textos: desde la primera letra distinta hasta la última (en el texto nuevo).</summary>
    internal static (int Start, int Length) Diff(string before, string after)
    {
        var prefix = 0;
        while (prefix < before.Length && prefix < after.Length && before[prefix] == after[prefix]) prefix++;
        var suffix = 0;
        while (suffix < before.Length - prefix && suffix < after.Length - prefix && before[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
        // Que la marca no empiece ni termine en medio de una palabra ni tome los saltos de línea de los bordes.
        var start = prefix;
        var end = after.Length - suffix;
        while (start > 0 && start < end && !char.IsWhiteSpace(after[start - 1]) && !char.IsWhiteSpace(after[start])) start--;
        while (end < after.Length && end > start && !char.IsWhiteSpace(after[end]) && !char.IsWhiteSpace(after[end - 1])) end++;
        while (start < end && after[start] == '\n') start++;
        while (end > start && after[end - 1] == '\n') end--;
        return (start, Math.Max(0, end - start));
    }

    /// <summary>El texto de una sección con sus marcas de lo recién cambiado (y lo tachado que todavía se ve); null si no tiene.</summary>
    string? FreshText(CanvasSection section)
    {
        var caretShown = _fresh.TryGetValue(section.Id, out var f) && f.Caret is not null && Clock() - f.Start < TimeSpan.FromMilliseconds(150);
        if (f is null || (f.Ranges.Count == 0 && f.Ghosts.Count == 0 && !caretShown)) return null;
        var content = section.Content;
        var inserts = new List<(int At, string Text)>();
        var marks = new List<(int Start, int End)>();
        foreach (var (start, length) in f.Ranges)
            if (start >= 0 && start + length <= content.Length && length > 0) marks.Add((start, start + length));
        var ghosts = Clock() < f.GhostUntil ? f.Ghosts : [];
        var output = new StringBuilder(content.Length + 32);
        var open = false;
        for (var i = 0; i <= content.Length; i++)
        {
            if (open && marks.Any(m => m.End == i))
            {
                output.Append(CanvasLiveMarks.NewOff(0));
                open = false;
            }
            foreach (var (at, text) in ghosts.Where(g => g.At == i))
                output.Append(CanvasLiveMarks.PerLine(text, CanvasLiveMarks.StrikeOn, CanvasLiveMarks.StrikeOff, i == 0 || content[i - 1] == '\n')).Append(' ');
            if (caretShown && f.Caret == i) output.Append(CanvasLiveMarks.Caret(0));
            if (i == content.Length) break;
            var lineStart = i == 0 || content[i - 1] == '\n';
            if (!open && marks.Any(m => m.Start <= i && m.End > i) && content[i] != '\n')
            {
                if (lineStart)
                {
                    var lineEnd = content.IndexOf('\n', i);
                    var prefix = CanvasLiveMarks.BlockPrefix(content[i..(lineEnd < 0 ? content.Length : lineEnd)]);
                    if (prefix > 0)
                    {
                        output.Append(content, i, prefix);
                        i += prefix - 1;
                        continue;
                    }
                }
                output.Append(CanvasLiveMarks.NewOn(0));
                open = true;
            }
            if (content[i] == '\n' && open)
            {
                output.Append(CanvasLiveMarks.NewOff(0));
                open = false;
            }
            output.Append(content[i]);
        }
        if (open) output.Append(CanvasLiveMarks.NewOff(0));
        return output.ToString();
    }

    /// <summary>Pone las marcas de lo recién cambiado en lo dibujado de una sección (después de dibujar su texto con FreshText).</summary>
    void MarkFresh(Control content, CanvasSection section)
    {
        if (!_fresh.TryGetValue(section.Id, out var f)) return;
        var brush = WithAlpha(new SolidColorBrush(f.Color), 0x38);
        CanvasLiveMarks.Decorate(content, _ink.Tertiary, _ => brush, _ => LeavingCaret(f.Color));
        // Lo tachado que todavía se ve: ya empieza a irse.
        FadeGhosts(content, f);
        var layers = content.GetLogicalDescendants().OfType<MarkLayer>().ToList();
        foreach (var layer in layers)
            if (TerminalPane.Animate) layer.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(250), Easing = new CubicEaseOut() }];
        // De afuera: cada bloque nuevo aparece en 160 ms, 40 ms después del anterior, 600 ms en total como máximo.
        if (f.Outside && TerminalPane.Animate && Clock() - f.Start < TimeSpan.FromMilliseconds(200))
            for (var i = 0; i < layers.Count; i++)
                if (layers[i].Parent is Control block) FadeIn(block, 160, Math.Min(i * 40, 600 - 160));
    }

    /// <summary>El fondo, la píldora «Llegó de…» y la píldora que se va de una sección recién cambiada (en Block).</summary>
    void PaintFresh(Grid host, Border body, CanvasSection section)
    {
        if (!_fresh.TryGetValue(section.Id, out var f)) return;
        var now = Clock();
        var color = new SolidColorBrush(f.Color);
        body.Transitions = TerminalPane.Animate ? [new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(250), Easing = new CubicEaseOut() }] : null;
        if (f.Whole && now < f.Until) body.Background = WithAlpha(color, 0x29);
        else if (f.FromWriter && !f.Whole && now - f.Start < TimeSpan.FromMilliseconds(250))
        {
            // Terminó un reemplazo: el fondo suave se va en 250 ms.
            body.Background = WithAlpha(color, 0x14);
            Dispatcher.UIThread.Post(() => body.Background = Brushes.Transparent, DispatcherPriority.Background);
        }
        if (f.Outside && now < f.Until)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(Avatar(f.Author, 22, f.Color));
            var label = Ui.Text(L.T("Llegó de {0}", f.Author), 12.5, _ink.Text, FontWeight.Medium);
            label.MaxWidth = 200;
            row.Children.Add(label);
            var pill = Floating(row, new Thickness(5, 3, 12, 3));
            pill.Height = 34;
            pill.HorizontalAlignment = HorizontalAlignment.Right;
            pill.VerticalAlignment = VerticalAlignment.Top;
            pill.Margin = new Thickness(0, -16, 8, 0);
            pill.ZIndex = 3;
            pill.Tag = "arrived";
            pill.Transitions = TerminalPane.Animate ? [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) }] : null;
            // Codex dentro de la Terminal no manda lo que escribe por partes; uno de afuera, desde otra app.
            var inTerminal = _sessions?.List().Any(s => s.Name == f.Author) == true;
            ToolTip.SetTip(pill, inTerminal ? L.T("{0} no manda lo que escribe por partes; llega entero.", f.Author)
                : L.T("{0} lo escribió desde otra app. Esos cambios llegan terminados: solo se ve en vivo lo que se escribe desde la Terminal de Claupet.", f.Author));
            if (now - f.Start < TimeSpan.FromMilliseconds(200)) PopIn(pill);
            host.Children.Add(pill);
        }
        else if (f.FromWriter && TerminalPane.Animate && now - f.Start < TimeSpan.FromMilliseconds(150))
        {
            // La píldora de quien escribía se va en 150 ms.
            _pillsShown.Add("done:" + section.Id);
            var pill = WriterPill("done:" + section.Id, [new Writer { Agent = null!, Name = f.Author, StepId = "", DocId = "", Color = f.Color }]);
            pill.IsHitTestVisible = false;
            pill.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) }];
            host.Children.Add(pill);
            pill.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => pill.Opacity = 0, DispatcherPriority.Background);
        }
    }

    /// <summary>La nota de «mismo tramo» al pie de la sección (en Block), mientras dura.</summary>
    void PaintNote(Border body, CanvasSection section)
    {
        if (_notes.TryGetValue(section.Id, out var note) && Clock() < note.Until + TimeSpan.FromMilliseconds(200)) body.Child = WithNote(body.Child, note.Winner, note.Loser);
    }

    /// <summary>El cursor de quien escribía, que se va en 150 ms después de terminar.</summary>
    Control LeavingCaret(Color color)
    {
        var bar = new Border { Width = 2, Height = 16, CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(color) };
        Canvas.SetLeft(bar, 1);
        var caret = new Canvas { Width = 3, Height = 16, Children = { bar }, Tag = "leaving" };
        caret.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) }];
        caret.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => caret.Opacity = 0, DispatcherPriority.Background);
        return caret;
    }

    /// <summary>Lo tachado que se va: su letra se apaga en 150 ms (el reloj la baja en cada paso).</summary>
    void FadeGhosts(Control root, Fresh f)
    {
        if (f.Ghosts.Count == 0) return;
        var left = Math.Clamp(1 - (Clock() - f.Start).TotalMilliseconds / 150, 0, 1);
        var brush = Ui.Translucent(_ink.Tertiary, left);
        foreach (var run in root.GetVisualDescendants().Append(root).OfType<TextBlock>().SelectMany(t => t.Inlines ?? []).OfType<Avalonia.Controls.Documents.Run>()
            .Where(r => r.TextDecorations is { Count: > 0 } d && d[0].Location == TextDecorationLocation.Strikethrough))
        {
            run.Foreground = brush;
            run.TextDecorations = [new TextDecoration { Location = TextDecorationLocation.Strikethrough, Stroke = brush, StrokeThickness = 1 }];
        }
    }

    /// <summary>
    /// El reloj de lo recién cambiado: lo tachado se va a los 150 ms; a los 1,5 s las marcas, el fondo y la píldora se
    /// apagan (250 ms y 150 ms); después, la sección queda como cualquier otra (sin volver a dibujarse).
    /// </summary>
    void TickArrivals(DateTime now)
    {
        var redraw = false;
        foreach (var (id, f) in _fresh.ToList())
        {
            if (f.Ghosts.Count > 0 && now >= f.GhostUntil)
            {
                _fresh[id] = f with { Ghosts = [] };
                redraw = true;
                continue;
            }
            if (f.Ghosts.Count > 0 && FindBlock(id) is { } fading) FadeGhosts(fading, f);
            if (!f.Faded && now >= f.Until)
            {
                f.Faded = true;
                if (FindBlock(id) is Grid host)
                {
                    if (host.Children.OfType<Border>().FirstOrDefault() is { } body && f.Whole) body.Background = Brushes.Transparent;
                    foreach (var layer in host.GetVisualDescendants().OfType<MarkLayer>()) layer.Opacity = 0;
                    foreach (var pill in host.Children.OfType<Border>().Where(b => b.Tag is "arrived")) pill.Opacity = 0;
                }
            }
            if (now >= f.Until + TimeSpan.FromMilliseconds(250))
            {
                _fresh.Remove(id);
                // La sección queda como se ve, sin marca: el próximo dibujo la reusa en vez de rehacerla.
                if (_blocks.TryGetValue(id, out var known) && known.Key.Flash) _blocks[id] = (known.Key with { Flash = false, FlashBy = null }, known.Block);
            }
        }
        foreach (var (id, note) in _notes.ToList())
            if (now >= note.Until + TimeSpan.FromMilliseconds(200))
            {
                _notes.Remove(id);
                _blocks.Remove(id); // lo dibujado lleva la nota: se rehace sin ella
                redraw = true;
            }
            else if (now >= note.Until && FindBlock(id)?.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Tag is "note") is { Opacity: > 0 } shown)
            {
                shown.Transitions = TerminalPane.Animate ? [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) }] : null;
                shown.Opacity = 0;
            }
        if (redraw) Render(keepScroll: true);
    }

    // ── La nota de «mismo tramo» ────────────────────────────────────────────────────────

    readonly Dictionary<string, (string Winner, string Loser, DateTime Until)> _notes = [];

    /// <summary>Al pie de la sección, 5 s: quién cambió antes ese texto y a quién se le avisó.</summary>
    void ShowNote(string section, string winner, string loser)
    {
        _notes[section] = (winner, loser, Clock() + TimeSpan.FromSeconds(5));
        Render(keepScroll: true);
        StartWriting();
    }

    Control WithNote(Control? content, string winner, string loser)
    {
        var stack = new StackPanel();
        if (content is not null)
        {
            Detach(content);
            stack.Children.Add(content);
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        // La cara de quien recibe el aviso (el que perdió el tramo), como en la maqueta.
        row.Children.Add(Avatar(loser, 16));
        row.Children.Add(Ui.Text(L.T("{0} cambió este texto antes; se le avisó a {1}.", winner, loser), 12.5, _ink.Secondary));
        stack.Children.Add(new Border { Tag = "note", Background = _ink.Pill, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6), Margin = new Thickness(0, 8, 0, 0), Child = row });
        return stack;
    }

    // ── El aviso de abajo y Deshacer ────────────────────────────────────────────────────

    /// <summary>Lo que dijo el último aviso de un cambio: de quién, en qué canvas, sus versiones y sus secciones, y cuándo.</summary>
    (string Author, string Doc, List<int> Versions, List<string> Sections, bool New, DateTime At)? _announced;
    /// <summary>El aviso que se mostró para eso: solo se junta con él mientras sigue a la vista.</summary>
    Control? _announcedBody;

    /// <summary>
    /// El aviso de un cambio: «Claude Code escribió «Riesgos»» o «… cambió «Fechas»», con «Deshacer» durante 7 s. Varios del
    /// mismo agente dentro de esos 7 s se juntan: «Claude Code cambió 3 secciones», y «Deshacer» los deshace todos.
    /// </summary>
    void Announce(string author, CanvasDoc after, CanvasDoc before, CanvasChange change)
    {
        var now = Clock();
        var sections = change.Sections.Where(id => after.Section(id) is not null).ToList();
        if (sections.Count == 0) return;
        var isNew = sections.All(id => before.Section(id) is null);
        if (_announced is { } last && last.Author == author && last.Doc == after.Id && now - last.At < TimeSpan.FromSeconds(7)
            && _toastTimer.IsEnabled && _toast.Child is { } shown && shown == _announcedBody)
        {
            last.Versions.Add(change.Version);
            foreach (var id in sections.Where(id => !last.Sections.Contains(id))) last.Sections.Add(id);
            _announced = last with { New = last.New && isNew, At = now };
        }
        else _announced = (author, after.Id, [change.Version], sections, isNew, now);
        var a = _announced.Value;
        string text;
        if (a.Sections.Count > 1) text = L.T("{0} cambió {1} secciones", author, a.Sections.Count);
        else if (SectionName(after.Section(a.Sections[0])!) is { } name)
            text = a.New ? L.T("{0} escribió «{1}»", author, name) : L.T("{0} cambió «{1}»", author, name);
        else text = a.New ? L.T("{0} escribió una sección", author) : L.T("{0} cambió una sección", author);
        var versions = a.Versions.ToList();
        var ids = a.Sections.ToList();
        var doc = a.Doc;
        Toast(text, Icons.Check, (L.T("Deshacer"), () => _ = UndoAsync(doc, author, versions, ids)));
        _announcedBody = _toast.Child;
    }

    /// <summary>El nombre de una sección en los avisos: su título; si no tiene, su primer encabezado; si tampoco, null.</summary>
    internal static string? SectionName(CanvasSection section)
    {
        if (section.Title is { Length: > 0 } title) return title.Trim();
        var md = Regex.Match(section.Content, @"^\s{0,3}#{1,6}\s+(.+?)\s*#*\s*$", RegexOptions.Multiline);
        if (section.Kind == CanvasKinds.Markdown && md.Success) return md.Groups[1].Value.Trim();
        if (section.Kind is not (CanvasKinds.Html or CanvasKinds.Svg)) return null;
        // Una página: su primer encabezado o, si no tiene, su <title>.
        foreach (var pattern in new[] { @"<h[1-6][^>]*>(.*?)</h[1-6]>", @"<title>(.*?)</title>" })
            if (Regex.Match(section.Content, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline) is { Success: true } m
                && Regex.Replace(m.Groups[1].Value, "<.*?>", "").Trim() is { Length: > 0 } t)
                return t;
        return null;
    }

    /// <summary>
    /// Lo que un agente cambió en su último pedido en esa sección (para «Deshacer lo de {Agente}» en «Más»): quién y sus
    /// versiones. Null si no hay, o si ya se deshizo (la sección está como antes).
    /// </summary>
    (string Author, List<int> Versions)? AgentWork(CanvasDoc doc, CanvasSection section)
    {
        var touching = doc.Changes.Where(c => c.Sections.Contains(section.Id)).OrderByDescending(c => c.Version).ToList();
        if (touching.FirstOrDefault(c => c.Author is { } a && a != CanvasJson.User) is not { Author: { } who } latest) return null;
        // Un agente de la Terminal: desde su último pedido; uno de afuera, sus cambios seguidos (5 minutos entre uno y otro).
        var asked = LastAsk(who);
        var versions = new List<int>();
        CanvasChange? previous = null;
        foreach (var change in touching.SkipWhile(c => c != latest))
        {
            if (change.Author != who) break; // antes trabajaba otro en esa sección
            if (asked is { } since ? change.Time < since : previous is not null && previous.Time - change.Time > TimeSpan.FromMinutes(5)) break;
            versions.Add(change.Version);
            previous = change;
        }
        if (versions.Count == 0) return null;
        var beforeDoc = _store.LoadVersion(doc.Id, versions.Min() - 1);
        if (beforeDoc?.Section(section.Id) is { } then && then.Content == section.Content && then.Title == section.Title) return null;
        return (who, versions);
    }

    /// <summary>
    /// Deshace lo que un agente hizo en esas versiones, en esas secciones: vuelven a como estaban (una versión nueva de usted).
    /// Si alguien las cambió después, se pregunta antes. El aviso ofrece «Rehacer».
    /// </summary>
    async Task UndoAsync(string docId, string author, IReadOnlyList<int> versions, IReadOnlyList<string> sections)
    {
        if (_doc is not { } doc || doc.Id != docId || _past is not null || versions.Count == 0) return;
        var min = versions.Min();
        var max = versions.Max();
        var before = min > 1 ? _store.LoadVersion(docId, min - 1) : new CanvasDoc { Id = docId };
        if (before is null)
        {
            Toast(L.T("Esa versión ya no está guardada"), Icons.Warn);
            return;
        }
        var later = doc.Changes.Where(c => c.Version > max && c.Sections.Intersect(sections).Any()).LastOrDefault();
        var name = sections.Count == 1 && (doc.Section(sections[0]) ?? before.Section(sections[0])) is { } one ? SectionName(one) : null;
        if (later is not null)
        {
            var title = L.T("¿Deshacer lo de {0}?", author);
            var other = CanvasJson.AuthorLabel(later.Author);
            var text = (later.Author is null or CanvasJson.User, name) switch
            {
                (true, { } n) => L.T("Usted cambió «{0}» después. Deshacer lo de {1} también quita lo que usted cambió.", n, author),
                (true, null) => L.T("Usted cambió una sección después. Deshacer lo de {0} también quita lo que usted cambió.", author),
                (false, { } n) => L.T("{0} cambió «{1}» después. Deshacer lo de {2} también quita lo que {0} cambió.", other, n, author),
                (false, null) => L.T("{0} cambió una sección después. Deshacer lo de {1} también quita lo que {0} cambió.", other, author),
            };
            if (!await ConfirmCard.Ask(this, _ink, title, text, L.T("Deshacer"), L.T("Cancelar"))) return;
            if (_doc is not { } again || again.Id != docId) return;
            doc = again;
        }
        var snapshot = doc;
        var ops = OpsToMatch(doc, before, sections);
        if (ops.Count == 0) return;
        try
        {
            var applied = _store.Apply(docId, ops, CanvasJson.User);
            _doc = applied.Doc;
            Reload();
            Render(keepScroll: true);
            ListChanged?.Invoke();
            var touched = sections.Union(applied.Sections).Distinct().ToList();
            var done = name is null ? L.T("Se deshizo lo de {0}", author) : L.T("Se deshizo lo de {0} en «{1}»", author, name);
            Toast(done, Icons.Undo, (L.T("Rehacer"), () => Redo(docId, snapshot, touched)));
        }
        catch (CanvasException ex) { Toast(ex.Message, Icons.Warn); }
    }

    /// <summary>«Rehacer»: esas secciones vuelven a como estaban antes de deshacer.</summary>
    void Redo(string docId, CanvasDoc snapshot, IReadOnlyList<string> sections)
    {
        if (_doc is not { } doc || doc.Id != docId) return;
        var ops = OpsToMatch(doc, snapshot, sections);
        if (ops.Count > 0 && Apply([.. ops])) Render(keepScroll: true);
    }

    /// <summary>Las operaciones que dejan esas secciones de current como están en target (las que faltan se insertan donde iban).</summary>
    internal static List<CanvasOp> OpsToMatch(CanvasDoc current, CanvasDoc target, IEnumerable<string> ids)
    {
        var ops = new List<CanvasOp>();
        foreach (var id in ids.Distinct())
        {
            var now = current.Section(id);
            var then = target.Section(id);
            if (then is null)
            {
                if (now is not null) ops.Add(new CanvasOp("delete", Id: id));
            }
            else if (now is null)
            {
                var index = target.Sections.IndexOf(then);
                var after = target.Sections.Take(index).Reverse().Select(s => s.Id).FirstOrDefault(s => current.Section(s) is not null) ?? "start";
                ops.Add(new CanvasOp("insert", After: after, Kind: then.Kind, Language: then.Language, Title: then.Title, Content: then.Content));
            }
            else if (now.Content != then.Content || now.Title != then.Title || now.Kind != then.Kind || now.Language != then.Language)
                ops.Add(new CanvasOp("replace", Id: id, Content: then.Content, Title: then.Title, Language: then.Language, Kind: then.Kind));
        }
        return ops;
    }
}
