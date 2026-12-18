namespace Claupet;

using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// Canvas en vivo, una página HTML o SVG mientras se construye: arriba, las vistas (Ver, Ver y código, Código) y el estado
/// con «Detener» (sobre la página viva no puede ir nada de Claupet); «Ver» muestra la última versión completa, que se
/// redibuja cuando cierra una parte entera (a lo más cada 1,2 s); el código lleva números de línea y la línea que llega,
/// marcada con el color del agente.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>Las vistas de una página: «Ver y código» queda siempre para html y svg (decisión C).</summary>
    static readonly string[] PageViews = ["stage", "split", "code"];

    static readonly Regex Tag = new(@"<(/?)([a-zA-Z][\w:-]*)\b[^<>]*?(/?)>", RegexOptions.Compiled);
    static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase) { "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr", "path", "circle", "rect", "line", "polyline", "polygon", "ellipse", "use", "stop" };
    static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase) { "section", "header", "main", "footer", "div", "article", "nav", "aside", "ul", "ol", "table", "form", "p", "h1", "h2", "h3", "h4", "h5", "h6", "figure", "svg", "g", "blockquote", "pre", "details" };

    /// <summary>
    /// Hasta dónde una página a medias se puede mostrar: hasta la última parte que cerró entera (un elemento de bloque del
    /// primer o segundo nivel dentro de body, o un &lt;/style&gt; o &lt;/script&gt;). Null si todavía no cerró ninguna.
    /// </summary>
    internal static string? CompletePrefix(string html)
    {
        var stack = new List<string>();
        var body = -1; // la profundidad de body (sin body, un fragmento: su raíz)
        var cut = -1;
        foreach (Match m in Tag.Matches(html))
        {
            var name = m.Groups[2].Value.ToLowerInvariant();
            var closing = m.Groups[1].Length > 0;
            if (!closing)
            {
                if (m.Groups[3].Length > 0 || VoidTags.Contains(name)) continue;
                stack.Add(name);
                if (name == "body") body = stack.Count;
                continue;
            }
            var at = stack.LastIndexOf(name);
            if (at < 0) continue;
            stack.RemoveRange(at, stack.Count - at);
            if (name is "style" or "script") cut = m.Index + m.Length;
            else if (BlockTags.Contains(name) && stack.Count - Math.Max(body, 0) <= 1) cut = m.Index + m.Length;
            else if (name is "body" or "html") cut = m.Index + m.Length;
        }
        return cut < 0 ? null : html[..cut];
    }

    /// <summary>La página en obra: la fila de arriba y la vista elegida.</summary>
    Control LivePage(LiveHost live, CanvasDoc doc, string text)
    {
        var writers = live.Writers;
        var first = writers.FirstOrDefault();
        var views = PageViews;
        var offline = !LiveOn;
        // Sin páginas vivas se ve el código con lo que llega, con las vistas apagadas.
        var view = offline ? "code" : _views.TryGetValue(live.Key, out var v) && views.Contains(v) ? v : views[0];
        var lines = CanvasLiveMarks.Strip(text).Split('\n').Length;

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 32, Margin = new Thickness(0, 0, 0, 8) };
        var segmented = Segmented(live.Key, views, view);
        segmented.VerticalAlignment = VerticalAlignment.Center;
        if (offline)
        {
            segmented.Opacity = 0.5;
            segmented.IsHitTestVisible = false;
        }
        row.Children.Add(segmented);
        if (first is not null)
        {
            var status = PageStatus(first, live.IsNew, lines);
            Grid.SetColumn(status, 2);
            row.Children.Add(status);
            row.SizeChanged += (_, e) => FitStatus(status, first, live.IsNew, e.NewSize.Width);
        }

        var stack = new StackPanel();
        stack.Children.Add(row);
        Control Code(double max) => LineCode(live, text, first, max);
        if (offline)
        {
            var note = ReadOnlyNote(LiveProblem);
            note.Margin = new Thickness(0, 0, 0, 8);
            stack.Children.Add(note);
            stack.Children.Add(Code(420));
            return stack;
        }
        // «Ver» muestra la última versión completa: lo que cerró entero, a lo más cada 1,2 s.
        var source = live.Whole ? CanvasLiveMarks.Strip(text) : doc.Section(live.Key)?.Content ?? "";
        if (live.Whole && (live.PageHtml is null || Clock() - live.PageAt >= TimeSpan.FromSeconds(1.2)) && CompletePrefix(source) is { } complete && complete != live.PageHtml)
        {
            live.PageHtml = complete;
            live.PageAt = Clock();
        }
        var pageHtml = live.Whole ? live.PageHtml : source;
        Control Page()
        {
            if (pageHtml is not { Length: > 0 } html) return Waiting(first);
            var id = PageKey(live.Key);
            if (Live(doc, new CanvasSection { Id = id, Kind = live.Kind, Content = html }) is not { } view || !_live.TryGetValue(id, out var page))
                return Stage(doc, new CanvasSection { Id = live.Key, Kind = live.Kind, Content = html });
            // Mientras se construye, el marco solo crece (200 ms); al terminar toma su alto final.
            page.GrowOnly = true;
            live.Page = page;
            return view;
        }
        stack.Children.Add(view switch
        {
            "code" => Code(420),
            "split" => Split(Page(), Code),
            _ => Page(),
        });
        return stack;
    }

    /// <summary>Dónde guarda su página viva una sección en obra (una nueva, «live:…», no puede ir así en un nombre de archivo).</summary>
    static string PageKey(string key) => key.Replace(':', '-');

    /// <summary>
    /// Al terminar, la página viva de la sección en obra pasa a la sección guardada (de «live:…» a «s#», o la misma): se
    /// recarga en su lugar con la versión final, sin una vista vacía en medio, y vuelve a tomar su alto final.
    /// </summary>
    void HandOverPage(string from, string to)
    {
        if (!_live.Remove(PageKey(from), out var page)) return;
        page.GrowOnly = false;
        if (_live.TryGetValue(to, out var old) && old != page) Detach(old.View);
        _live[to] = page;
    }

    /// <summary>Antes de la primera vista: alto 240, la cara del agente y qué pasa, en Tertiary 13.</summary>
    Control Waiting(Writer? w)
    {
        var center = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (w is not null)
        {
            var face = Avatar(w.Name, 28, w.Color);
            face.HorizontalAlignment = HorizontalAlignment.Center;
            center.Children.Add(face);
        }
        center.Children.Add(new TextBlock
        {
            Text = L.T("{0} empezó la página. Se verá en cuanto llegue la primera parte.", w?.Name ?? ""), FontSize = 13, Foreground = _ink.Tertiary,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0),
        });
        return new Border { Height = 240, Background = _ink.Surface, BorderBrush = _ink.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = center };
    }

    /// <summary>
    /// Ver y código: la página al 60 % y el código al 40 % (mínimo 260), con 8 de separación y el código de 420 como máximo.
    /// Si la columna mide menos de 640, el código va debajo, con 220 como máximo.
    /// </summary>
    static Control Split(Control page, Func<double, Control> code)
    {
        var host = new Grid();
        void Lay(double width)
        {
            host.Children.Clear();
            host.ColumnDefinitions.Clear();
            host.RowDefinitions.Clear();
            if (width > 0 && width < 640)
            {
                host.RowDefinitions = new RowDefinitions("Auto,8,Auto");
                var below = code(220);
                Grid.SetRow(below, 2);
                host.Children.Add(Detach(page));
                host.Children.Add(below);
                return;
            }
            var codeWidth = Math.Max(260, (width - 8) * 0.4);
            host.ColumnDefinitions = new ColumnDefinitions($"*,8,{(width > 0 ? codeWidth : 260)}");
            var side = code(420);
            Grid.SetColumn(side, 2);
            host.Children.Add(Detach(page));
            host.Children.Add(side);
        }
        Lay(0);
        var known = 0.0;
        host.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 640;
            if (Math.Abs(e.NewSize.Width - known) < 1 || (known > 0 && narrow == known < 640 && narrow)) return;
            known = e.NewSize.Width;
            Dispatcher.UIThread.Post(() => Lay(known));
        };
        return host;
    }

    /// <summary>
    /// El estado de la página que se construye: la cara de 16, «{Agente} construye la página» (o «cambia la página»), cuántas
    /// líneas van (Tertiary, cifras tabulares) y «Detener» de 28.
    /// </summary>
    Control PageStatus(Writer w, bool isNew, int lines)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Avatar(w.Name, 16, w.Color));
        var label = Ui.Text(isNew ? L.T("{0} construye la página", w.Name) : L.T("{0} cambia la página", w.Name), 12.5, _ink.Text, FontWeight.Medium);
        label.Tag = "status";
        row.Children.Add(label);
        var count = Ui.Text(lines == 1 ? L.T("{0} línea", lines) : L.T("{0} líneas", lines), 12.5, _ink.Tertiary);
        count.FontFeatures = FontFeatureCollection.Parse("tnum");
        count.Tag = "count";
        row.Children.Add(count);
        row.Children.Add(Ui.IconButton(_ink, Icons.Stop, L.T("Detener a {0}", w.Name), () => StopWriter(w), size: 28, glyph: 16, fill: true,
            color: _ink.Text, background: _ink.Pill, hover: Blend(_ink.Pill, _ink.Danger, 0.22)));
        return row;
    }

    /// <summary>Si la fila no cabe: primero se quita la cuenta (menos de 520) y después «la página» (menos de 420).</summary>
    static void FitStatus(Control status, Writer w, bool isNew, double width)
    {
        if (status is not StackPanel row) return;
        foreach (var child in row.Children.OfType<TextBlock>())
        {
            if (child.Tag is "count") child.IsVisible = width >= 520;
            if (child.Tag is "status")
                child.Text = width >= 420
                    ? isNew ? L.T("{0} construye la página", w.Name) : L.T("{0} cambia la página", w.Name)
                    : isNew ? L.T("{0} construye", w.Name) : L.T("{0} cambia", w.Name);
        }
    }

    /// <summary>
    /// El código de la página que se construye: el bloque de siempre con números de línea (34 px, a la derecha, en
    /// Tertiary, 10 px antes del código). La línea que llega lleva el color del agente al 12 % y su cursor, sin etiqueta. Las
    /// líneas largas se parten (el cursor nunca queda fuera) y el número va solo en el primer renglón. Baja sola con lo que
    /// llega; si usted sube, deja de bajar hasta que vuelva al final.
    /// </summary>
    Control LineCode(LiveHost live, string text, Writer? writer, double maxHeight)
    {
        var lines = text.TrimEnd('\n').Split('\n');
        var caretLine = Array.FindLastIndex(lines, l => l.Any(c => c is >= '\uE050' and < '\uE070'));
        var list = new StackPanel();
        var active = Active();
        for (var i = 0; i < lines.Length; i++)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("34,10,*") };
            var number = new TextBlock { Text = (i + 1).ToString(), FontFamily = Ink.Mono, FontSize = 12.8, LineHeight = 20, Foreground = _ink.Tertiary, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            row.Children.Add(number);
            var code = new SelectableTextBlock { FontFamily = Ink.Mono, FontSize = 12.8, LineHeight = 20, Foreground = _ink.Text, TextWrapping = TextWrapping.Wrap };
            var inlines = code.Inlines ??= [];
            var source = lines[i];
            var last = 0;
            foreach (Match m in Token.Matches(source))
            {
                if (m.Groups[1].Success && m.Value[0] == '#') continue;
                if (m.Index > last) inlines.Add(new Avalonia.Controls.Documents.Run(source[last..m.Index]));
                var brush = m.Groups[1].Success ? _ink.Tertiary : m.Groups[2].Success ? _ink.String : m.Groups[3].Success ? _ink.Keyword : _ink.Accent;
                inlines.Add(new Avalonia.Controls.Documents.Run(m.Value) { Foreground = brush });
                last = m.Index + m.Length;
            }
            if (last < source.Length) inlines.Add(new Avalonia.Controls.Documents.Run(source[last..]));
            Grid.SetColumn(code, 2);
            row.Children.Add(code);
            var line = new Border { Child = row, CornerRadius = new CornerRadius(4) };
            if (i == caretLine && writer is not null) line.Background = WithAlpha(new SolidColorBrush(writer.Color), 0x1F);
            list.Children.Add(line);
        }
        CanvasLiveMarks.Decorate(list, _ink.Tertiary,
            slot => WithAlpha(new SolidColorBrush(slot < active.Count ? active[slot].Color : Avalonia.Media.Colors.Gray), 0x38),
            slot => slot < active.Count ? Caret(active[slot]) : null);
        var scroll = new ScrollViewer { Content = list, MaxHeight = maxHeight, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        // Hasta que se acomoda y se lleva a su lugar, sus movimientos no son de la persona.
        var placed = false;
        scroll.ScrollChanged += (_, e) =>
        {
            var max = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
            if (!placed)
            {
                if (max <= 0 || e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0) scroll.Offset = new Vector(0, live.CodeFollow ? max : Math.Min(live.CodeOffset, max));
                placed = max > 0 && Math.Abs(scroll.Offset.Y - (live.CodeFollow ? max : Math.Min(live.CodeOffset, max))) < 1;
                return;
            }
            live.CodeFollow = scroll.Offset.Y >= max - 4;
            live.CodeOffset = scroll.Offset.Y;
        };
        return new Border { Background = WithAlpha(_ink.Pill, 0xB0), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11), Child = scroll };
    }
}
