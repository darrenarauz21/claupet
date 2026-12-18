namespace Claupet;

using System.Text;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;

/// <summary>
/// Canvas en vivo, lo que se ve: la sección en obra (el fondo suave del color del agente, el texto que crece con su cursor
/// y la píldora con «Detener» en el lugar de las herramientas), las secciones nuevas que todavía no existen en el canvas y
/// el aviso «escribe allá» cuando escribe fuera de la vista.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>Una sección que se está escribiendo: su cuerpo, cómo se arma su texto y el último texto dibujado.</summary>
    sealed class LiveHost
    {
        public required Border Body { get; init; }
        public required Func<string> Text { get; init; }
        public required string Kind { get; init; }
        public string? Language { get; init; }
        public string Last { get; set; } = "\0";
        /// <summary>Es la última del documento (la vista la sigue si usted ya estaba al final).</summary>
        public bool AtEnd { get; set; }
        /// <summary>Donde van las etiquetas de los nombres, encima del texto (se acomodan a su cursor después de cada acomodo).</summary>
        public Canvas Labels { get; } = new() { IsHitTestVisible = false, ZIndex = 2 };
        /// <summary>La sección (o la nueva, «live:…»), quiénes escriben en ella y si es nueva.</summary>
        public string Key { get; init; } = "";
        public List<Writer> Writers { get; init; } = [];
        public bool IsNew { get; init; }
        /// <summary>Lo que se escribe es la sección entera (nueva o reescrita), no un tramo: una página se ve con eso.</summary>
        public bool Whole { get; init; }
        /// <summary>Una página: la última versión completa que se mostró y cuándo (a lo más cada 1,2 s).</summary>
        public string? PageHtml { get; set; }
        public DateTime PageAt { get; set; }
        /// <summary>Su código baja solo con lo que llega, salvo que usted haya subido.</summary>
        public bool CodeFollow { get; set; } = true;
        public double CodeOffset { get; set; }
        /// <summary>Un diagrama o un plan: lo último que se pudo leer completo y cuándo se dibujó (a lo más cada 1,2 s).</summary>
        public string? Drawn { get; set; }
        public DateTime DrawnAt { get; set; }
        /// <summary>Donde se ve ese dibujo (el nuevo aparece sobre el anterior).</summary>
        public Grid? DrawnView { get; set; }
        public DateTime DrawnSwap { get; set; }
        /// <summary>La página viva de la página en obra (se recarga en su lugar: la anterior queda a la vista).</summary>
        public ICanvasLivePage? Page { get; set; }
        /// <summary>Una página: el cursor va sin etiqueta (el nombre ya está en su estado).</summary>
        public bool IsPage => Kind is CanvasKinds.Html or CanvasKinds.Svg;
    }

    readonly Dictionary<string, LiveHost> _liveHosts = [];
    /// <summary>Las píldoras de quien escribe que ya se vieron (no vuelven a entrar con transición al redibujar).</summary>
    readonly HashSet<string> _pillsShown = [];

    /// <summary>Los agentes que escriben en el canvas que se ve, del primero que empezó al último (su lugar es su marca).</summary>
    List<Writer> Active() => [.. _writers.Where(w => w.DocId == _doc?.Id && w.Draft is not null && _past is null).OrderBy(w => w.Started)];

    /// <summary>La operación que se está escribiendo ahora de un agente (donde va su cursor).</summary>
    int CurrentOp(Writer w, Dictionary<int, (string Shown, bool Done)> shown)
    {
        if (w.Draft is not { } draft) return -1;
        var texts = Texts(draft).ToList();
        foreach (var (op, text, done) in texts)
            if (!(done && shown.TryGetValue(op, out var s) && s.Done)) return op;
        return texts.Count > 0 ? texts[^1].Op : -1;
    }

    /// <summary>
    /// El texto de una sección que ya existe con lo que le hacen los agentes: lo que buscan, tachado; lo que escriben, al
    /// lado y marcado; su cursor. Null si nadie escribe en ella. writers: los que se ven ahí (el primero da el fondo).
    /// </summary>
    string? LiveText(CanvasSection section, out List<Writer> writers)
    {
        writers = [];
        var active = Active();
        var strikes = new List<(int Start, int End)>();
        var inserts = new List<(int At, string Text)>();
        string? whole = null;
        var content = section.Content;
        for (var slot = 0; slot < active.Count && slot < CanvasLiveMarks.Slots; slot++)
        {
            var w = active[slot];
            var shown = Shown(w);
            var current = CurrentOp(w, shown);
            for (var i = 0; i < w.Draft!.Ops.Count; i++)
            {
                var op = w.Draft.Ops[i];
                if (op.Id != section.Id) continue;
                var (text, _) = shown.GetValueOrDefault(i, ("", false));
                var caret = i == current ? CanvasLiveMarks.Caret(slot).ToString() : "";
                switch (op.Op)
                {
                    case "edit" when op is { FindDone: true, Find.Length: > 0 }:
                        var at = content.IndexOf(op.Find, StringComparison.Ordinal);
                        if (at < 0) continue; // lo que busca no está: no se tacha nada ni se muestra el reemplazo
                        strikes.Add((at, at + op.Find.Length));
                        var lineStart = at + op.Find.Length == 0 || content[at + op.Find.Length - 1] == '\n';
                        inserts.Add((at + op.Find.Length, " " + CanvasLiveMarks.PerLine(text, CanvasLiveMarks.NewOn(slot), CanvasLiveMarks.NewOff(slot), lineStart) + caret));
                        break;
                    case "append":
                        var start = content.Length == 0 || content[^1] == '\n';
                        inserts.Add((content.Length, CanvasLiveMarks.PerLine(text, CanvasLiveMarks.NewOn(slot), CanvasLiveMarks.NewOff(slot), start) + caret));
                        break;
                    case "replace":
                        whole = text + caret;
                        break;
                    default:
                        continue;
                }
                if (!writers.Contains(w)) writers.Add(w);
            }
        }
        if (writers.Count == 0) return null;
        if (whole is not null) return whole;
        return Compose(content, strikes, inserts);
    }

    /// <summary>El texto con lo tachado (por renglón, para que el Markdown se siga entendiendo) y lo que se agrega en su lugar.</summary>
    internal static string Compose(string content, List<(int Start, int End)> strikes, List<(int At, string Text)> inserts)
    {
        var struck = new bool[content.Length];
        foreach (var (start, end) in strikes)
            for (var k = Math.Max(0, start); k < Math.Min(end, content.Length); k++) struck[k] = true;
        var output = new StringBuilder(content.Length + 64);
        var open = false;
        var i = 0;
        while (true)
        {
            // Lo tachado se cierra donde termina, antes de lo que se escribe en su lugar.
            if (open && (i == content.Length || !struck[i]))
            {
                output.Append(CanvasLiveMarks.StrikeOff);
                open = false;
            }
            foreach (var insert in inserts.Where(x => x.At == i)) output.Append(insert.Text);
            if (i >= content.Length) break;
            var c = content[i];
            if (struck[i] && !open && c != '\n')
            {
                // Al comienzo de un renglón, lo tachado empieza después de su viñeta o su «## » (el Markdown se sigue entendiendo).
                if (i == 0 || content[i - 1] == '\n')
                {
                    var lineEnd = content.IndexOf('\n', i);
                    var prefix = CanvasLiveMarks.BlockPrefix(content[i..(lineEnd < 0 ? content.Length : lineEnd)]);
                    var run = 0;
                    while (run < prefix && struck[i + run]) run++;
                    if (run > 0)
                    {
                        output.Append(content, i, run);
                        i += run;
                        continue;
                    }
                }
                output.Append(CanvasLiveMarks.StrikeOn);
                open = true;
            }
            if (c == '\n' && open)
            {
                output.Append(CanvasLiveMarks.StrikeOff);
                open = false;
            }
            output.Append(c);
            i++;
        }
        return output.ToString();
    }

    /// <summary>Las secciones nuevas que los agentes están escribiendo y todavía no existen: después de cuál van y su texto.</summary>
    IEnumerable<(string Key, string? After, string Kind, string? Language, Writer Writer, Func<string> Text)> LiveNew()
    {
        var active = Active();
        for (var slot = 0; slot < active.Count && slot < CanvasLiveMarks.Slots; slot++)
        {
            var w = active[slot];
            var s = slot;
            for (var i = 0; i < w.Draft!.Ops.Count; i++)
            {
                var op = w.Draft.Ops[i];
                if (op.Op != "insert") continue;
                var index = i;
                string Text()
                {
                    var shown = Shown(w);
                    var caret = CurrentOp(w, shown) == index ? CanvasLiveMarks.Caret(s).ToString() : "";
                    return shown.GetValueOrDefault(index, ("", false)).Item1 + caret;
                }
                yield return ($"live:{w.StepId}:{i}", op.After, CanvasKinds.IsValid(op.Kind) ? op.Kind! : CanvasKinds.Markdown, op.Language, w, Text);
            }
        }
    }

    /// <summary>Los cuerpos de las secciones nuevas de un agente (para quitarlas en 150 ms si se detuvo).</summary>
    IEnumerable<Control> LiveNewHosts(Writer w) =>
        (_scroll.Content as Panel)?.Children.OfType<Control>().Where(c => c.Tag is string t && t.StartsWith($"blk:live:{w.StepId}:", StringComparison.Ordinal)) ?? [];

    /// <summary>Una sección en obra: la que ya existía (con su autor) o una nueva (con el del agente).</summary>
    Control LiveBlock(CanvasDoc doc, string key, string kind, string? language, string? author, List<Writer> writers, Func<string> text, bool isNew)
    {
        var host = new Grid { Tag = "blk:" + key };
        var first = writers[0];
        var body = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = BlockPadding,
            Background = WithAlpha(new SolidColorBrush(first.Color), 0x14),
        };
        var whole = isNew || writers.Any(w => w.Draft?.Ops.Any(o => o.Op == "replace" && o.Id == key) == true);
        var live = new LiveHost { Body = body, Text = text, Kind = kind, Language = language, Key = key, Writers = writers, IsNew = isNew, Whole = whole };
        _liveHosts[key] = live;
        Fill(live, doc);
        host.Children.Add(body);
        host.Children.Add(live.Labels);
        host.LayoutUpdated += (_, _) => PlaceLabels(live);

        // A la izquierda, el tipo (sin el asa: mientras escribe, la sección no se mueve ni se edita).
        var gutter = new StackPanel { Spacing = 2, Margin = new Thickness(-42, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        gutter.Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Background = _ink.Pill, Child = Ui.Icon(Icons.Of(kind), _ink.Tertiary, 14) });
        host.Children.Add(gutter);
        Fade(gutter, 0, slide: true);
        host.PointerEntered += (_, _) => Fade(gutter, 1, slide: true);
        host.PointerExited += (_, _) => Fade(gutter, 0, slide: true);

        // Arriba, en el lugar de las herramientas: la píldora de quien escribe con «Detener».
        // Una página no lleva píldora: el nombre y «Detener» van en su fila de arriba (sobre la página viva no puede ir nada).
        if (!live.IsPage) host.Children.Add(WriterPill(key, writers));

        // A la derecha, quién la escribió (al terminar pasa a ser el agente).
        var who = new StackPanel { Spacing = 6, Margin = new Thickness(0, 10, -40, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        who.Children.Add(Avatar(author, 22, isNew ? first.Color : null));
        host.Children.Add(who);
        // Una sección nueva aparece en 160 ms, sin desplazarse.
        if (isNew && _seen.Add(key)) FadeIn(host, 160);
        return host;
    }

    /// <summary>Arma el texto de una sección en obra con sus marcas.</summary>
    void Fill(LiveHost live, CanvasDoc doc)
    {
        var text = live.Text();
        if (text == live.Last) return;
        live.Last = text;
        var active = Active();
        if (live.IsPage)
        {
            live.Body.Child = LivePage(live, doc, text);
            return;
        }
        // Una tabla CSV suma filas a medida que cierran; un diagrama y un plan se dibujan cuando se leen completos.
        if (LiveDrawing(live, text) is { } drawn)
        {
            live.Body.Child = drawn;
            return;
        }
        // Una imagen no se ve hasta que llega entera: ni cursor ni etiqueta sobre la sección vacía.
        if (live.Kind == CanvasKinds.Image)
        {
            live.Body.Child = new Border { Height = 0 };
            return;
        }
        Control content = live.Kind == CanvasKinds.Markdown
            ? Markdown(doc, text)
            : Wrapped(Code(text, live.Language ?? live.Kind));
        CanvasLiveMarks.Decorate(content, _ink.Tertiary,
            slot => WithAlpha(new SolidColorBrush(slot < active.Count ? active[slot].Color : Avalonia.Media.Colors.Gray), 0x38),
            slot => slot < active.Count ? Caret(active[slot]) : null);
        live.Body.Child = content;
    }

    /// <summary>
    /// Un bloque de código (code, data, plan o diagram) mientras llega: sus líneas se parten, así el cursor nunca queda fuera
    /// a lo ancho, y su desplazamiento lo lleva a la vista. Al terminar, el bloque vuelve a ser el de siempre (sin partir).
    /// </summary>
    static Control Wrapped(Control code)
    {
        if (code is not Border { Child: ScrollViewer scroll } || scroll.Content is not TextBlock text) return code;
        text.TextWrapping = TextWrapping.Wrap;
        scroll.HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        text.Tag = "wrapped";
        scroll.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (text.GetVisualDescendants().OfType<Canvas>().FirstOrDefault(c => c.Tag is "caret") is { } caret
                && caret.TranslatePoint(default, text) is { } at)
                scroll.Offset = new Vector(0, Math.Clamp(at.Y + 24 - scroll.Viewport.Height, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
        }, DispatcherPriority.Loaded);
        return code;
    }

    /// <summary>Pone al día el texto de las secciones en obra (y sigue al agente si usted ya estaba al final).</summary>
    void RefreshLive()
    {
        if (_doc is not { } doc || _liveHosts.Count == 0) return;
        var atEnd = _scroll.Extent.Height - _scroll.Offset.Y - _scroll.Viewport.Height <= 48;
        var followed = false;
        foreach (var live in _liveHosts.Values)
        {
            var before = live.Last;
            Fill(live, doc);
            followed |= live.AtEnd && live.Last != before;
        }
        PaintCarets(Clock());
        if (atEnd && followed)
            Dispatcher.UIThread.Post(() => _scroll.Offset = new Vector(_scroll.Offset.X, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height)), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// El cursor de un agente: una barra de 2 × 16 de su color, 1 px después de la última letra, con la etiqueta de su
    /// nombre encima (2 px arriba, alineada a su izquierda). Un control nuevo en cada dibujo del texto.
    /// </summary>
    Control Caret(Writer w)
    {
        var bar = new Border { Width = 2, Height = 16, CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(w.Color) };
        Canvas.SetLeft(bar, 1);
        w.Bar = bar;
        return new Canvas { Width = 3, Height = 16, Children = { bar }, Tag = "caret" };
    }

    /// <summary>
    /// La etiqueta del nombre de un agente: alto 16, relleno 0 × 5, radios 4 4 4 0, letra 11 seminegrita en Ink.On sobre su
    /// color, ancho máximo 160. Una sola por agente (se mueve con su cursor y se apaga con transición de 150 ms).
    /// </summary>
    Border LabelOf(Writer w)
    {
        if (w.Label is { } known) return known;
        var color = new SolidColorBrush(w.Color);
        var name = new TextBlock
        {
            Text = w.Name, FontSize = 11, FontWeight = FontWeight.SemiBold, FontFamily = Ink.Sans, Foreground = Ink.On(color),
            LineHeight = 16, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        };
        var label = new Border
        {
            Height = 16, MaxWidth = 160, Padding = new Thickness(5, 0), CornerRadius = new CornerRadius(4, 4, 4, 0), Background = color, Child = name,
            IsHitTestVisible = false, Opacity = Clock() < w.LabelUntil ? 1 : 0, Tag = "label",
            Transitions = TerminalPane.Animate ? [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) }] : null,
        };
        w.Label = label;
        return label;
    }

    /// <summary>Pone la etiqueta de cada agente encima de su cursor (2 px arriba, alineada a su izquierda), sobre la sección.</summary>
    void PlaceLabels(LiveHost live)
    {
        foreach (var w in Active())
        {
            if (live.IsPage) break;
            var label = LabelOf(w);
            Point? here = null;
            if (w.Bar is { Parent: Control caret } bar && bar.IsAttachedToVisualTree() && live.Body.IsVisualAncestorOf(bar)
                && CanvasLiveMarks.Places.TryGetValue(caret, out var place))
            {
                // El lugar del cursor según el texto: su renglón, y el cursor de 16 centrado en él.
                var text = place.Item1;
                var line = text.TextLayout.HitTestTextPosition(place.Item2);
                var top = line.Y + (line.Height - 16) / 2;
                here = text.TranslatePoint(new Point(line.X + text.Padding.Left, top + text.Padding.Top), live.Labels);
            }
            if (here is { } at)
            {
                if (label.Parent != live.Labels)
                {
                    (label.Parent as Panel)?.Children.Remove(label);
                    live.Labels.Children.Add(label);
                }
                // 2 px arriba del cursor, alineada a su izquierda.
                Canvas.SetLeft(label, at.X);
                Canvas.SetTop(label, at.Y - 18);
            }
            else if (label.Parent == live.Labels) live.Labels.Children.Remove(label);
        }
    }

    /// <summary>
    /// La píldora de quien escribe, en el lugar de las herramientas: su cara, «{Agente} escribe» y «Detener». Con dos en la
    /// misma sección, las dos caras, «2 escriben» y «Detener» pregunta a quién.
    /// </summary>
    Control WriterPill(string key, List<Writer> writers)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(Faces(writers.Select(w => (w.Name, w.Color)).ToList(), 22, -8));
        var single = writers.Count == 1;
        var label = Ui.Text(single ? L.T("{0} escribe", writers[0].Name) : L.T("{0} escriben", writers.Count), 12.5, _ink.Text, FontWeight.Medium);
        label.MaxWidth = 200;
        label.Margin = new Thickness(0, 0, 2, 0);
        row.Children.Add(label);
        Border? stop = null;
        stop = Ui.IconButton(_ink, Icons.Stop, single ? L.T("Detener a {0}", writers[0].Name) : L.T("Detener"), () =>
        {
            if (single) StopWriter(writers[0]);
            else Menu(stop!, [.. writers.Select(w => (Icons.Stop, L.T("Detener a {0}", w.Name), (Action)(() => StopWriter(w)), false))]);
        }, size: 28, glyph: 16, fill: true, color: _ink.Text, background: _ink.Pill, hover: Blend(_ink.Pill, _ink.Danger, 0.22));
        row.Children.Add(stop);
        var pill = Floating(row, new Thickness(5, 3, 3, 3));
        pill.Height = 34;
        pill.HorizontalAlignment = HorizontalAlignment.Right;
        pill.VerticalAlignment = VerticalAlignment.Top;
        pill.Margin = new Thickness(0, -16, 8, 0);
        pill.ZIndex = 3;
        pill.Tag = "writing";
        if (_pillsShown.Add(key)) PopIn(pill);
        return pill;
    }

    /// <summary>
    /// Dos caras juntas, como en la maqueta: la segunda corrida overlap px sobre la separación de su fila (gap) y con un
    /// anillo de 2 px del color de la píldora, que tapa el borde de la primera.
    /// </summary>
    Control Faces(IReadOnlyList<(string Name, Color Color)> who, double size, double overlap, double gap = 6)
    {
        var faces = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (name, color) in who.Take(2))
        {
            Control face = Avatar(name, size, color);
            if (faces.Children.Count > 0) face = Ring(face, size, overlap + gap);
            faces.Children.Add(face);
        }
        return faces;
    }

    /// <summary>Un círculo con un anillo de 2 px en Raised alrededor, corrido shift px respecto del anterior.</summary>
    Control Ring(Control circle, double size, double shift) => new Border
    {
        Width = size + 4, Height = size + 4, CornerRadius = new CornerRadius(size / 2 + 2), Background = _ink.Raised, Child = circle,
        Margin = new Thickness(shift - 2, -2, -2, -2),
    };

    /// <summary>Entra como la píldora: 150 ms de opacidad y 200 ms de escala de 0,94 a 1 (cubic-bezier(.16,1,.3,1)).</summary>
    static void PopIn(Control control)
    {
        if (!TerminalPane.Animate) return;
        control.Opacity = 0;
        control.RenderTransformOrigin = RelativePoint.Center;
        control.RenderTransform = TransformOperations.Parse("scale(0.94)");
        control.Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new SplineEasing(0.16, 1, 0.3, 1) },
        ];
        control.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            control.Opacity = 1;
            control.RenderTransform = TransformOperations.Parse("scale(1)");
        }, DispatcherPriority.Background);
    }

    /// <summary>Aparece en ms de opacidad (ease-out), sin desplazarse, después de delay ms.</summary>
    static void FadeIn(Control control, int ms, int delay = 0)
    {
        if (!TerminalPane.Animate) return;
        control.Opacity = 0;
        control.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(ms), Delay = TimeSpan.FromMilliseconds(delay), Easing = new CubicEaseOut() }];
        control.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => control.Opacity = 1, DispatcherPriority.Background);
    }

    /// <summary>Un color sobre otro (el rojo al 22 % sobre la píldora, al pasar el mouse por «Detener»).</summary>
    static IBrush Blend(IBrush under, IBrush over, double amount)
    {
        var a = (under as ISolidColorBrush)?.Color ?? Avalonia.Media.Colors.Gray;
        var b = (over as ISolidColorBrush)?.Color ?? Avalonia.Media.Colors.Gray;
        byte Mix(byte x, byte y) => (byte)Math.Round(x + (y - x) * amount);
        return new SolidColorBrush(Color.FromRgb(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B)));
    }

    // ── El aviso «escribe allá» ─────────────────────────────────────────────────────────

    readonly Border _awayTop = new() { IsVisible = false }, _awayBottom = new() { IsVisible = false };
    /// <summary>Lo que dice cada aviso ahora (para no rehacerlo si no cambió).</summary>
    string _awayTopKey = "", _awayBottomKey = "";
    /// <summary>Hasta cuándo un aviso tocado no vuelve (la vista ya fue hacia allá).</summary>
    DateTime _awayQuiet;

    bool AwayShown => _awayTop.IsVisible || _awayBottom.IsVisible;

    void InitAway()
    {
        foreach (var away in new[] { _awayTop, _awayBottom })
        {
            Grid.SetRow(away, 1);
            away.HorizontalAlignment = HorizontalAlignment.Center;
            away.ZIndex = 11;
            Children.Add(away);
        }
        _awayTop.VerticalAlignment = VerticalAlignment.Top;
        _awayBottom.VerticalAlignment = VerticalAlignment.Bottom;
    }

    /// <summary>
    /// Si un agente escribe fuera de la vista: el aviso de la pizarra, «{Agente} escribe allá», arriba o abajo, con la flecha.
    /// Se va cuando el cursor entra en la vista, al tocarlo o 9 s después de que deja de escribir.
    /// </summary>
    void PaintAway(DateTime now)
    {
        var above = new List<Writer>();
        var below = new List<Writer>();
        if (now >= _awayQuiet && _scroll.IsVisible)
            foreach (var w in Active().Where(w => now - w.Wrote < TimeSpan.FromSeconds(9)))
            {
                if (WriterY(w) is not { } y) continue;
                if (y < 0) above.Add(w);
                else if (y + 16 > _scroll.Viewport.Height) below.Add(w);
            }
        ShowAway(_awayTop, above, top: true, ref _awayTopKey);
        ShowAway(_awayBottom, below, top: false, ref _awayBottomKey);
    }

    /// <summary>Dónde está el cursor de un agente respecto de lo que se ve (0 = arriba de la vista); null si no se sabe.</summary>
    double? WriterY(Writer w)
    {
        Visual? target = w.Bar is { } bar && bar.IsAttachedToVisualTree() ? bar : null;
        target ??= _liveHosts.Where(p => p.Key.StartsWith($"live:{w.StepId}:", StringComparison.Ordinal) || w.Draft?.Ops.Any(o => o.Id == p.Key) == true)
            .Select(p => p.Value.Body).FirstOrDefault(b => b.IsAttachedToVisualTree());
        return target?.TranslatePoint(default, _scroll)?.Y;
    }

    void ShowAway(Border away, List<Writer> writers, bool top, ref string shownKey)
    {
        var key = string.Join('|', writers.Select(w => w.StepId)) + (writers.Count > 0 ? $"|{_ink.GetHashCode()}" : "");
        if (key == shownKey) return;
        shownKey = key;
        if (writers.Count == 0)
        {
            Leave(away);
            return;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        var circles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var w in writers.Take(2))
        {
            var color = new SolidColorBrush(w.Color);
            Control circle = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = color, Child = Ui.Icon(top ? Icons.Up : Icons.Down, Ink.On(color), 13) };
            // El segundo, 12 px sobre la separación de 7 de la fila, con su anillo de 2 px en Raised.
            if (circles.Children.Count > 0) circle = Ring(circle, 22, -12 + 7);
            circles.Children.Add(circle);
        }
        row.Children.Add(circles);
        var text = writers.Count switch
        {
            1 => L.T("{0} escribe allá", writers[0].Name),
            2 => L.T("{0} y {1} escriben allá", writers[0].Name, writers[1].Name),
            _ => L.T("{0} y {1} más escriben allá", writers[0].Name, writers.Count - 1),
        };
        var label = Ui.Text(text, 12.5, _ink.Text, FontWeight.Medium);
        row.Children.Add(label);
        var pill = Ui.Press(row, () => GoTo(writers[0]), (b, on) => b.Background = on ? _ink.Pill : _ink.Raised, L.T("Llevar la vista allá"));
        pill.Height = 32;
        pill.MaxWidth = 360;
        pill.Padding = new Thickness(6, 0, 13, 0);
        pill.CornerRadius = new CornerRadius(999);
        pill.Background = _ink.Raised;
        pill.BorderBrush = _ink.Hairline;
        pill.BorderThickness = new Thickness(1);
        pill.BoxShadow = BoxShadows.Parse("0 1 2 0 #24000000, 0 10 26 0 #3D000000");
        ToolTip.SetTip(pill, L.T("Llevar la vista allá"));
        away.Child = pill;
        // Centrado en la columna del documento; arriba, 12 px debajo de la barra; abajo, 22 px sobre el borde (74 con
        // «Versiones» abierta) o 8 px encima del aviso de abajo.
        var bottom = _history ? 74 : 22;
        if (_toast.Opacity > 0 && _toast.Child is Control toast) bottom = (int)(_toast.Margin.Bottom + toast.Bounds.Height + 8);
        away.Margin = top ? new Thickness(Gutter, 12, Aside, 0) : new Thickness(Gutter, 0, Aside, bottom);
        Arrive(away);
    }

    /// <summary>Entra como el de la pizarra: 220 ms, escala de 0,92 a 1 (cubic-bezier(.2,.8,.2,1)).</summary>
    void Arrive(Border away)
    {
        var wasOn = away.IsVisible && away.Opacity > 0;
        away.IsVisible = true;
        _overlaysOn.Remove(away);
        _overlaysOn.Add(away);
        RefitPages();
        if (wasOn || !TerminalPane.Animate)
        {
            away.Opacity = 1;
            away.RenderTransform = null;
            return;
        }
        away.Transitions = null;
        away.Opacity = 0;
        away.RenderTransformOrigin = RelativePoint.Center;
        away.RenderTransform = TransformOperations.Parse("scale(0.92)");
        away.Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new SplineEasing(0.2, 0.8, 0.2, 1) },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new SplineEasing(0.2, 0.8, 0.2, 1) },
        ];
        Dispatcher.UIThread.Post(() =>
        {
            away.Opacity = 1;
            away.RenderTransform = TransformOperations.Parse("scale(1)");
        }, DispatcherPriority.Background);
    }

    /// <summary>Se va en 150 ms.</summary>
    void Leave(Border away)
    {
        if (!away.IsVisible) return;
        _overlaysOn.Remove(away);
        if (!TerminalPane.Animate)
        {
            away.IsVisible = false;
            RefitPages();
            return;
        }
        away.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(150) }];
        away.Opacity = 0;
        DispatcherTimer.RunOnce(() =>
        {
            if (away.Opacity == 0) away.IsVisible = false;
            RefitPages();
        }, TimeSpan.FromMilliseconds(150));
    }

    /// <summary>Lleva la vista a donde escribe un agente: su renglón al 40 % del alto, en 250 ms.</summary>
    void GoTo(Writer w)
    {
        _awayQuiet = Clock() + TimeSpan.FromSeconds(1);
        _awayTopKey = _awayBottomKey = "";
        Leave(_awayTop);
        Leave(_awayBottom);
        if (WriterY(w) is not { } y) return;
        var max = Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height);
        var target = Math.Clamp(_scroll.Offset.Y + y - _scroll.Viewport.Height * 0.4, 0, max);
        ScrollTo(target);
    }

    /// <summary>Desplaza la vista hasta ahí en 250 ms (ease-out); sin animaciones, de un salto.</summary>
    void ScrollTo(double target)
    {
        var from = _scroll.Offset.Y;
        if (!TerminalPane.Animate || Math.Abs(target - from) < 1)
        {
            _scroll.Offset = new Vector(_scroll.Offset.X, target);
            return;
        }
        var started = DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) =>
        {
            var t = Math.Min(1, (DateTime.UtcNow - started).TotalMilliseconds / 250);
            var eased = 1 - Math.Pow(1 - t, 3);
            _scroll.Offset = new Vector(_scroll.Offset.X, from + (target - from) * eased);
            if (t >= 1) timer.Stop();
        };
        timer.Start();
    }
}
