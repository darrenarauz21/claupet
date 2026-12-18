namespace Claupet;

using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

/// <summary>
/// Canvas en vivo: las marcas sobre el texto de una sección ya dibujada (su Markdown o su código). El texto llega con
/// letras de uso privado que dicen dónde empieza y termina lo tachado, lo nuevo de cada agente y dónde va su cursor; se
/// dibuja como siempre y después se recorren sus textos: lo tachado pasa a Tertiary con su raya, lo nuevo lleva detrás
/// una marca redonda (MarkLayer) del color del agente y el cursor va dentro del texto, después de la última letra.
/// </summary>
static class CanvasLiveMarks
{
    public const char StrikeOn = '\uE000', StrikeOff = '\uE001';
    /// <summary>Cuántos agentes se distinguen a la vez en una sección.</summary>
    public const int Slots = 32;

    public static char NewOn(int slot) => (char)(0xE010 + slot);
    public static char NewOff(int slot) => (char)(0xE030 + slot);
    public static char Caret(int slot) => (char)(0xE050 + slot);

    public static bool IsMark(char c) => c is >= '\uE000' and < '\uE070';

    /// <summary>
    /// Dónde quedó cada cursor: su texto y su lugar en él. Se mide con el TextLayout del texto (lo que el texto dice de sus
    /// controles de adentro no siempre está al día cuando se parte en renglones).
    /// </summary>
    public static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Tuple<TextBlock, int>> Places = new();

    /// <summary>El texto sin ninguna marca (lo que de verdad dice).</summary>
    public static string Strip(string text) => text.Any(IsMark) ? new string([.. text.Where(c => !IsMark(c))]) : text;

    /// <summary>
    /// Abre y cierra un par de marcas en cada línea de un texto, después de lo que la hace título, punto, número o cita
    /// («## », «- », «1. », «> »): así el Markdown se sigue entendiendo y la viñeta no queda marcada.
    /// </summary>
    public static string PerLine(string text, char on, char off, bool atLineStart)
    {
        if (text.Length == 0) return text;
        var lines = text.Split('\n');
        var output = new StringBuilder(text.Length + lines.Length * 2);
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) output.Append('\n');
            var line = lines[i];
            var cut = i > 0 || atLineStart ? BlockPrefix(line) : 0;
            output.Append(line, 0, cut);
            if (cut < line.Length)
            {
                output.Append(on);
                output.Append(line, cut, line.Length - cut);
                output.Append(off);
            }
        }
        return output.ToString();
    }

    static readonly System.Text.RegularExpressions.Regex Prefix = new(@"^(?:\s{0,3}(?:#{1,6}\s+|[-*+]\s+(?:\[[ xX]\]\s+)?|\d{1,9}[.)]\s+|>\s?))*",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Cuántas letras del comienzo de una línea son del Markdown (título, punto, número, cita).</summary>
    public static int BlockPrefix(string line) => Prefix.Match(line).Length;

    /// <summary>
    /// Recorre lo dibujado y pone las marcas. strike: el color de lo tachado; mark: el de la marca de cada agente; caret: su
    /// cursor (un control nuevo cada vez). Los textos sin marcas no se tocan.
    /// </summary>
    public static void Decorate(Control root, IBrush strike, Func<int, IBrush> mark, Func<int, Control?> caret)
    {
        var state = new State();
        Walk(root, state, strike, mark, caret);
    }

    sealed class State
    {
        public bool Strike;
        public int New = -1;
    }

    static void Walk(Control control, State state, IBrush strike, Func<int, IBrush> mark, Func<int, Control?> caret)
    {
        switch (control)
        {
            case TextBlock text:
                Process(text, state, strike, mark, caret);
                break;
            case Panel panel:
                foreach (var child in panel.Children.ToList()) Walk(child, state, strike, mark, caret);
                break;
            case Decorator { Child: { } child }:
                Walk(child, state, strike, mark, caret);
                break;
            case ContentControl { Content: Control child }:
                Walk(child, state, strike, mark, caret);
                break;
        }
    }

    static void Process(TextBlock block, State state, IBrush strike, Func<int, IBrush> mark, Func<int, Control?> caret)
    {
        var fromText = block.Inlines is not { Count: > 0 };
        List<Inline> source = fromText ? block.Text is { Length: > 0 } t ? [new Run(t)] : [] : [.. block.Inlines!];
        var hasMarks = source.Any(i => i is Run { Text: { } s } && s.Any(IsMark));
        if (!hasMarks && !state.Strike && state.New < 0) return;
        var output = new InlineCollection();
        var ranges = new List<(int Start, int Length, IBrush Brush)>();
        var at = 0;
        foreach (var inline in source)
        {
            if (inline is not Run run)
            {
                output.Add(inline);
                at += inline is LineBreak ? 1 : 0;
                continue;
            }
            var piece = new StringBuilder();
            void Flush()
            {
                if (piece.Length == 0) return;
                var copy = Copy(run, piece.ToString());
                if (state.Strike)
                {
                    copy.Foreground = strike;
                    copy.TextDecorations = Strikethrough(strike);
                }
                output.Add(copy);
                if (state.New >= 0) ranges.Add((at, piece.Length, mark(state.New)));
                at += piece.Length;
                piece.Clear();
            }
            foreach (var c in run.Text ?? "")
            {
                if (!IsMark(c))
                {
                    piece.Append(c);
                    continue;
                }
                Flush();
                switch (c)
                {
                    case StrikeOn: state.Strike = true; break;
                    case StrikeOff: state.Strike = false; break;
                    case >= '\uE010' and < '\uE030': state.New = c - 0xE010; break;
                    case >= '\uE030' and < '\uE050': state.New = -1; break;
                    default:
                        if (caret(c - 0xE050) is { } control)
                        {
                            output.Add(new InlineUIContainer(control) { BaselineAlignment = BaselineAlignment.Baseline });
                            Places.AddOrUpdate(control, Tuple.Create(block, at));
                            at += 1;
                        }
                        break;
                }
            }
            Flush();
        }
        // Las piezas pasan a la colección nueva: la vieja no puede seguir siendo su dueña.
        if (!fromText) block.Inlines!.Clear();
        else block.Text = null;
        block.Inlines = output;
        if (ranges.Count > 0) Wrap(block, new MarkLayer(block, ranges));
    }

    static TextDecorationCollection Strikethrough(IBrush brush) =>
        [new TextDecoration { Location = TextDecorationLocation.Strikethrough, Stroke = brush, StrokeThickness = 1 }];

    static Run Copy(Run run, string text)
    {
        var copy = new Run(text);
        foreach (var property in new AvaloniaProperty[]
        {
            TextElement.FontWeightProperty, TextElement.FontStyleProperty, TextElement.FontFamilyProperty, TextElement.FontSizeProperty,
            TextElement.ForegroundProperty, TextElement.BackgroundProperty, Inline.TextDecorationsProperty, Inline.BaselineAlignmentProperty,
        })
            if (run.IsSet(property)) copy.SetValue(property, run.GetValue(property));
        return copy;
    }

    /// <summary>Pone la capa de las marcas detrás del texto, en su mismo lugar.</summary>
    static void Wrap(TextBlock block, MarkLayer layer)
    {
        var parent = block.Parent;
        var grid = new Grid
        {
            Margin = block.Margin,
            HorizontalAlignment = block.HorizontalAlignment,
            VerticalAlignment = block.VerticalAlignment,
            MaxWidth = block.MaxWidth,
        };
        Grid.SetRow(grid, Grid.GetRow(block));
        Grid.SetColumn(grid, Grid.GetColumn(block));
        Grid.SetRowSpan(grid, Grid.GetRowSpan(block));
        Grid.SetColumnSpan(grid, Grid.GetColumnSpan(block));
        switch (parent)
        {
            case Panel panel:
                var index = panel.Children.IndexOf(block);
                panel.Children.RemoveAt(index);
                panel.Children.Insert(index, grid);
                break;
            case Decorator decorator:
                decorator.Child = grid;
                break;
            case ContentControl content:
                content.Content = grid;
                break;
            case null:
                break;
            default:
                return; // un lugar que no se sabe reemplazar: el texto queda sin marca
        }
        block.Margin = default;
        grid.Children.Add(layer);
        grid.Children.Add(block);
    }
}

/// <summary>
/// Las marcas redondas (radio 3) detrás de lo nuevo de un texto: se dibujan con su TextLayout, así siguen al texto
/// cuando se parte en renglones. Su opacidad se apaga con transición al terminar.
/// </summary>
sealed class MarkLayer : Control
{
    readonly TextBlock _text;
    readonly IReadOnlyList<(int Start, int Length, IBrush Brush)> _ranges;

    public MarkLayer(TextBlock text, IReadOnlyList<(int Start, int Length, IBrush Brush)> ranges)
    {
        _text = text;
        _ranges = ranges;
        IsHitTestVisible = false;
        Tag = "mark";
        text.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty) InvalidateVisual();
        };
    }

    /// <summary>Lo que ocupan las marcas (para las pruebas): los rectángulos de cada una, en coordenadas del texto.</summary>
    internal IReadOnlyList<Rect> Rects() =>
        [.. _ranges.SelectMany(r => _text.TextLayout.HitTestTextRange(r.Start, r.Length))];

    public override void Render(DrawingContext context)
    {
        var offset = new Vector(_text.Padding.Left, _text.Padding.Top);
        foreach (var (start, length, brush) in _ranges)
            foreach (var rect in _text.TextLayout.HitTestTextRange(start, length))
                if (rect.Width > 0) context.DrawRectangle(brush, null, new RoundedRect(rect.Translate(offset), 3));
    }
}
