namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// Ctrl+P: abrir rápido. Una tarjeta arriba, al centro del editor, que busca por nombre con letras salteadas en los
/// archivos del proyecto (FuzzyMatch); sin escribir nada, primero los abiertos y los recientes. «archivo:40» abre en la
/// línea 40. Flechas, Intro y Esc; un clic afuera la cierra.
/// </summary>
sealed partial class EditorPane
{
    const int QuickMax = 12;

    readonly Border _quick = new() { IsVisible = false, ZIndex = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0) };
    readonly StackPanel _quickList = new() { Spacing = 1 };
    TextBox _quickBox = new();
    List<string> _quickShown = [];
    IReadOnlyList<string> _quickIndex = [];
    int _quickSelected;
    int _quickOpened;

    void BuildQuickOpen()
    {
        var (field, box) = Field(L.T("Nombre del archivo · :número va a la línea"), 520);
        _quickBox = box;
        field.Height = 38;
        field.CornerRadius = new CornerRadius(12);
        box.FontSize = 14;
        box.TextChanged += (_, _) =>
        {
            _quickSelected = 0;
            DrawQuick();
        };
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down when _quickShown.Count > 0: _quickSelected = (_quickSelected + 1) % _quickShown.Count; DrawQuick(); break;
                case Key.Up when _quickShown.Count > 0: _quickSelected = (_quickSelected - 1 + _quickShown.Count) % _quickShown.Count; DrawQuick(); break;
                case Key.Enter when _quickShown.Count > 0: PickQuick(_quickShown[_quickSelected]); break;
                case Key.Escape: HideQuick(); break;
                default: return;
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        box.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            // Un clic en la lista no la cierra (el foco vuelve al cuadro); uno afuera, sí. Si el editor ya no está en la
            // ventana (se cerró), nada.
            if (VisualRoot is null) return;
            if (_quick.IsVisible && !_quick.IsKeyboardFocusWithin && !_quick.IsPointerOver) HideQuick();
        });
        var hints = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Margin = new Thickness(10, 8, 10, 2) };
        foreach (var hint in new[] { L.T("↑↓ elegir"), L.T("Intro abrir"), L.T("Esc cerrar") }) hints.Children.Add(Ui.Text(hint, 11.5, _ink.Tertiary));
        var stack = new StackPanel { Spacing = 6, Width = 560 };
        stack.Children.Add(field);
        stack.Children.Add(new ScrollViewer { Content = _quickList, MaxHeight = 380, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        stack.Children.Add(new Border { Height = 1, Background = _ink.Hairline });
        stack.Children.Add(hints);
        var card = Card(stack, 16);
        card.Padding = new Thickness(8);
        _quick.Child = card;
        Grid.SetColumnSpan(_quick, 2);
        if (!_work.Children.Contains(_quick)) _work.Children.Add(_quick);
    }

    public bool QuickOpenVisible => _quick.IsVisible;

    public async void ShowQuickOpen()
    {
        HideBars();
        _quickBox.Text = "";
        _quickSelected = 0;
        _quickIndex = [];
        _quick.IsVisible = true;
        if (_body.Child != _work)
        {
            _editor.IsVisible = _current is { Image: false }; // sin archivos abiertos también se puede
            _body.Child = _work;
        }
        DrawQuick();
        Dispatcher.UIThread.Post(() => _quickBox.Focus(), DispatcherPriority.Loaded);
        var opened = ++_quickOpened;
        var index = await Files.IndexAsync();
        if (opened != _quickOpened || !_quick.IsVisible) return;
        _quickIndex = index;
        DrawQuick();
    }

    void HideQuick()
    {
        if (!_quick.IsVisible) return;
        _quick.IsVisible = false;
        if (_current is null) Show(null);
        else FocusText();
    }

    /// <summary>Lo que se ofrece para lo escrito (rutas completas), con «:línea» aparte.</summary>
    internal List<string> QuickMatches(string text)
    {
        var (query, _) = SplitLine(text);
        var root = Files.Root;
        var open = _docs.Where(d => d.Path is not null).Select(d => d.Path!).Reverse();
        if (query.Length == 0)
        {
            var first = open.Concat(_recents.Where(File.Exists));
            if (root is not null) first = first.Concat(_quickIndex.Select(r => Path.Combine(root, r)));
            return first.Distinct(StringComparer.OrdinalIgnoreCase).Take(QuickMax).ToList();
        }
        var pool = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // ruta completa → relativa
        if (root is not null) foreach (var r in _quickIndex) pool[Path.Combine(root, r.Replace('/', Path.DirectorySeparatorChar))] = r;
        foreach (var p in open.Concat(_recents))
            if (!pool.ContainsKey(p)) pool[p] = root is not null && p.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? ProjectFiles.Relative(root, p) : p.Replace('\\', '/');
        var openSet = new HashSet<string>(open, StringComparer.OrdinalIgnoreCase);
        return pool.Select(kv => (Full: kv.Key, Match: FuzzyMatch.Match(query, kv.Value)))
            .Where(x => x.Match is not null)
            .OrderByDescending(x => x.Match!.Score + (openSet.Contains(x.Full) ? 3 : 0))
            .ThenBy(x => x.Full.Length)
            .Take(QuickMax).Select(x => x.Full).ToList();
    }

    /// <summary>«EditorPane:40» → («EditorPane», 40).</summary>
    internal static (string Query, int? Line) SplitLine(string text)
    {
        text = text.Trim();
        var colon = text.LastIndexOf(':');
        // «C:\…» no es una línea: después de «:» tiene que haber solo números.
        if (colon > 0 && colon < text.Length - 1 && int.TryParse(text[(colon + 1)..], out var line) && line > 0) return (text[..colon], line);
        if (colon == text.Length - 1 && colon > 1) return (text[..colon], null);
        return (text, null);
    }

    void DrawQuick()
    {
        _quickList.Children.Clear();
        var (query, line) = SplitLine(_quickBox.Text ?? "");
        _quickShown = QuickMatches(_quickBox.Text ?? "");
        if (_quickShown.Count == 0)
        {
            var none = Ui.Text(Files.Root is null && query.Length > 0 ? L.T("Nada con ese nombre. Elija la carpeta del proyecto en el panel de archivos para buscar en ella.") : L.T("Nada con ese nombre"), 13, _ink.Tertiary);
            none.Margin = new Thickness(10, 8);
            none.TextWrapping = TextWrapping.Wrap;
            _quickList.Children.Add(none);
            return;
        }
        if (query.Length == 0)
        {
            var caption = Ui.Text(L.T("Abiertos y recientes primero"), 11.5, _ink.Tertiary);
            caption.Margin = new Thickness(10, 2, 10, 4);
            _quickList.Children.Add(caption);
        }
        var root = Files.Root;
        var openSet = new HashSet<string>(_docs.Where(d => d.Path is not null).Select(d => d.Path!), StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < _quickShown.Count; i++)
        {
            var full = _quickShown[i];
            var relative = root is not null && full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? ProjectFiles.Relative(root, full) : full.Replace('\\', '/');
            var name = Path.GetFileName(full);
            var hits = new HashSet<int>(query.Length > 0 && FuzzyMatch.Match(query, relative) is { } m ? m.NameHits : []);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*") };
            grid.Children.Add(FileKinds.Icon(name, false, false, _ink));
            var title = new TextBlock { FontFamily = Ink.Sans, FontSize = 13.5, Foreground = _ink.Text, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            for (var c = 0; c < name.Length; c++)
                title.Inlines!.Add(hits.Contains(c) ? new Run(name[c].ToString()) { Foreground = _ink.Accent, FontWeight = FontWeight.SemiBold } : new Run(name[c].ToString()));
            Grid.SetColumn(title, 1);
            grid.Children.Add(title);
            if (openSet.Contains(full))
            {
                var badge = Ui.Text(L.T("abierto"), 10.5, _ink.Tertiary);
                badge.Margin = new Thickness(8, 0, 0, 0);
                badge.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(badge, 2);
                grid.Children.Add(badge);
            }
            var slash = relative.LastIndexOf('/');
            var where = Ui.Text((slash > 0 ? relative[..slash] : root is null ? "" : Path.GetFileName(root)) + (line is { } l ? " · " + L.T("línea {0}", l) : ""), 12, _ink.Tertiary);
            where.TextTrimming = TextTrimming.CharacterEllipsis;
            where.HorizontalAlignment = HorizontalAlignment.Right;
            where.VerticalAlignment = VerticalAlignment.Center;
            where.Margin = new Thickness(16, 0, 0, 0);
            Grid.SetColumn(where, 3);
            grid.Children.Add(where);
            var chosen = full;
            var row = Ui.Press(grid, () => PickQuick(chosen), (b, on) => b.Background = on || b.Tag is true ? _ink.Pill : Brushes.Transparent, name);
            row.Padding = new Thickness(10, 7);
            row.CornerRadius = new CornerRadius(10);
            row.Focusable = false;
            if (i == _quickSelected)
            {
                row.Tag = true;
                row.Background = _ink.Pill;
            }
            _quickList.Children.Add(row);
        }
    }

    void PickQuick(string path)
    {
        var (_, line) = SplitLine(_quickBox.Text ?? "");
        _quick.IsVisible = false;
        Open(path, line);
        Files.Reveal(path);
    }
}
