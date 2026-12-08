namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// Buscar en los archivos (Ctrl+Mayús+F), en la misma columna que el árbol: lo escrito con Aa, palabra completa y
/// expresión regular; «Solo en» («Console/*.cs», «docs/») y lo ignorado. Los resultados van por archivo y un clic abre en
/// esa línea. Busca mientras se escribe, en segundo plano; lo de una búsqueda vieja que llega tarde se descarta.
/// </summary>
sealed partial class EditorFiles
{
    /// <summary>Cuántas líneas de resultado se dibujan (se encuentran hasta FileSearch.MaxHits).</summary>
    const int MaxShown = 600;
    const string CollapseResultsIcon = "M7,9 L12,4 L17,9 M7,15 L12,20 L17,15";

    readonly TextBox _query = SearchBox(L.T("Buscar en los archivos"));
    readonly TextBox _include = SearchBox(L.T("Solo en, p. ej. Console/*.cs"));
    bool _matchCase, _wholeWord, _regex, _searchIgnored;
    readonly DispatcherTimer _searchLater = new() { Interval = TimeSpan.FromMilliseconds(220) };
    CancellationTokenSource? _searching;
    (List<FileSearchHit> Hits, bool Truncated, string? Problem)? _results;
    bool _busy;
    readonly HashSet<string> _folded = new(StringComparer.OrdinalIgnoreCase);
    bool _searchWired;

    void WireSearch()
    {
        if (_searchWired) return;
        _searchWired = true;
        _searchLater.Tick += (_, _) =>
        {
            _searchLater.Stop();
            _ = RunSearch();
        };
        _query.TextChanged += (_, _) => SearchSoon();
        _include.TextChanged += (_, _) => SearchSoon();
        _query.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter && _results is { Hits.Count: > 0 } r)
            {
                e.Handled = true;
                OpenRequested?.Invoke(Path.Combine(_root!, r.Hits[0].Path), r.Hits[0].Line);
            }
            else if (e.Key == Avalonia.Input.Key.Down)
            {
                e.Handled = true;
                _rows.Children.OfType<Border>().FirstOrDefault(b => b.Focusable)?.Focus();
            }
        };
    }

    void SearchSoon()
    {
        _searchLater.Stop();
        _searchLater.Start();
    }

    /// <summary>Pasa a buscar, con el cuadro listo para escribir; include llena «Solo en» (desde el menú de una carpeta).</summary>
    public void ShowSearch(string? include = null, string? text = null)
    {
        WireSearch();
        var changed = !_searchMode;
        _searchMode = true;
        if (include is not null) _include.Text = include;
        if (text is { Length: > 0 }) _query.Text = text;
        HeaderChanged?.Invoke();
        if (changed || include is not null) _ = RunSearch();
        else RenderResults();
        Dispatcher.UIThread.Post(() =>
        {
            _query.Focus();
            _query.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    Control SearchFields()
    {
        WireSearch();
        var panel = new StackPanel { Spacing = 6 };
        var (query, options) = Field(_query);
        options.Children.Add(Toggle("Aa", L.T("Mayúsculas y minúsculas"), _matchCase, () => _matchCase = !_matchCase));
        options.Children.Add(Toggle("ab", L.T("Palabra completa"), _wholeWord, () => _wholeWord = !_wholeWord, underline: true));
        options.Children.Add(Toggle(".*", L.T("Expresión regular"), _regex, () => _regex = !_regex));
        panel.Children.Add(query);
        var (include, more) = Field(_include);
        more.Children.Add(Toggle(null, L.T("Buscar también en lo ignorado por .gitignore"), _searchIgnored, () => _searchIgnored = !_searchIgnored));
        panel.Children.Add(include);
        return panel;
    }

    (Border Field, StackPanel Options) Field(TextBox box)
    {
        if (box.Parent is Panel old) old.Children.Remove(box);
        foreach (var key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" }) box.Resources[key] = _ink.Text;
        foreach (var key in new[] { "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused" }) box.Resources[key] = _ink.Tertiary;
        box.CaretBrush = _ink.Accent;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(box);
        var options = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(options, 1);
        grid.Children.Add(options);
        return (new Border { Child = grid, Background = _ink.Pill, CornerRadius = new CornerRadius(10), Height = 32, Padding = new Thickness(10, 0, 4, 0) }, options);
    }

    static TextBox SearchBox(string hint)
    {
        var box = new TextBox
        {
            Watermark = hint,
            FontSize = 13,
            FontFamily = Ink.Sans,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            MinHeight = 0,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = Brushes.Transparent;
        box.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        return box;
    }

    /// <summary>Un botón chico que se prende y se apaga (Aa, ab, .*, el ojo).</summary>
    Border Toggle(string? label, string name, bool on, Action flip, bool underline = false)
    {
        Control content = label is null
            ? Ui.Icon(EyeIcon, on ? _ink.Accent : _ink.Tertiary, 13)
            : new TextBlock
            {
                Text = label,
                FontFamily = Ink.Mono,
                FontSize = 11.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = on ? _ink.Accent : _ink.Tertiary,
                TextDecorations = underline ? TextDecorations.Underline : null,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        var button = Ui.Press(content, () =>
        {
            flip();
            HeaderChanged?.Invoke();
            _ = RunSearch();
        }, (b, hover) => b.Background = hover || on ? _ink.Track : Brushes.Transparent, name);
        button.Width = 24;
        button.Height = 24;
        button.CornerRadius = new CornerRadius(6);
        if (on) button.Background = _ink.Track;
        ToolTip.SetTip(button, name);
        return button;
    }

    async Task RunSearch()
    {
        _searching?.Cancel();
        if (_root is not { } root) return;
        var query = new FileSearchQuery(_query.Text ?? "", _matchCase, _wholeWord, _regex, _include.Text);
        if (query.Text.Length == 0)
        {
            _results = null;
            _busy = false;
            RenderResults();
            return;
        }
        if (FileSearch.Pattern(query, out var problem) is null)
        {
            _results = ([], false, L.T("La expresión regular no sirve: {0}", problem ?? ""));
            RenderResults();
            return;
        }
        var cancel = _searching = new CancellationTokenSource();
        _busy = true;
        RenderResults();
        try
        {
            var files = await IndexAsync(_searchIgnored);
            var (hits, truncated) = await Task.Run(() => FileSearch.Run(root, files, query, cancel.Token), cancel.Token);
            if (cancel.IsCancellationRequested || _root != root) return;
            _results = (hits, truncated, null);
        }
        catch (OperationCanceledException) { return; }
        _busy = false;
        _folded.Clear();
        if (_searchMode) RenderResults();
    }

    void RenderResults()
    {
        _rows.Children.Clear();
        _visible.Clear();
        if (_root is null)
        {
            _rows.Children.Add(Hint(L.T("Elija la carpeta del proyecto arriba para buscar en sus archivos.")));
            return;
        }
        if (_busy && _results is null)
        {
            _rows.Children.Add(Hint(L.T("Buscando…")));
            return;
        }
        if (_results is not { } results)
        {
            _rows.Children.Add(Hint(L.T("Escriba qué buscar. Un clic en un resultado lo abre en esa línea.")));
            return;
        }
        if (results.Problem is { } problem)
        {
            _rows.Children.Add(Hint(problem));
            return;
        }
        if (results.Hits.Count == 0)
        {
            _rows.Children.Add(Hint(string.IsNullOrWhiteSpace(_include.Text) ? L.T("Sin resultados.") : L.T("Sin resultados en «{0}».", _include.Text!.Trim())));
            return;
        }
        var groups = results.Hits.GroupBy(h => h.Path).ToList();
        var summary = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(10, 2, 4, 4) };
        var count = results.Truncated ? L.T("Más de {0} resultados en {1} archivos", results.Hits.Count, groups.Count)
            : L.T("{0} resultados en {1} archivos", results.Hits.Count, groups.Count);
        summary.Children.Add(Ui.Text(_busy ? L.T("Buscando…") : count, 12, _ink.Tertiary));
        var fold = Tool(CollapseResultsIcon, L.T("Plegar o desplegar los resultados"), () =>
        {
            if (_folded.Count > 0) _folded.Clear();
            else foreach (var g in groups) _folded.Add(g.Key);
            RenderResults();
        });
        fold.Width = fold.Height = 24;
        Grid.SetColumn(fold, 1);
        summary.Children.Add(fold);
        _rows.Children.Add(summary);
        var shown = 0;
        foreach (var group in groups)
        {
            _rows.Children.Add(ResultFile(group.Key, group.Count()));
            if (_folded.Contains(group.Key)) continue;
            foreach (var hit in group)
            {
                if (shown++ >= MaxShown) break;
                _rows.Children.Add(ResultLine(hit));
            }
            if (shown >= MaxShown)
            {
                _rows.Children.Add(Hint(L.T("Hay más: escriba algo más preciso o use «Solo en».")));
                break;
            }
        }
    }

    Border ResultFile(string relative, int count)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Height = 26 };
        var icon = FileKinds.Icon(relative[(relative.LastIndexOf('/') + 1)..], false, false, _ink, 14);
        icon.Margin = new Thickness(0, 0, 6, 0);
        grid.Children.Add(icon);
        var slash = relative.LastIndexOf('/');
        var name = Ui.Text(relative[(slash + 1)..], 13, _ink.Text);
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        var folder = Ui.Text(slash > 0 ? relative[..slash] : "", 11.5, _ink.Tertiary);
        folder.Margin = new Thickness(6, 0, 6, 0);
        folder.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(folder, 2);
        grid.Children.Add(folder);
        var badge = new Border { Background = _ink.Pill, CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 1), Child = Ui.Text(count.ToString(), 11, _ink.Secondary), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(badge, 3);
        grid.Children.Add(badge);
        var row = Ui.Press(grid, () =>
        {
            if (!_folded.Remove(relative)) _folded.Add(relative);
            RenderResults();
        }, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, relative);
        row.Padding = new Thickness(8, 0);
        row.CornerRadius = new CornerRadius(7);
        ToolTip.SetTip(row, relative);
        return row;
    }

    Border ResultLine(FileSearchHit hit)
    {
        var text = new TextBlock { FontFamily = Ink.Mono, FontSize = 12, Foreground = _ink.Secondary, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        // Desde un poco antes de la primera coincidencia, sin la sangría: así se ve en una columna angosta.
        var line = hit.Text;
        var from = Math.Max(0, hit.Spans[0].Start - 24);
        while (from < hit.Spans[0].Start && char.IsWhiteSpace(line[from])) from++;
        var inlines = text.Inlines!;
        if (from > 0 && line[..from].Trim().Length > 0) inlines.Add(new Run("…"));
        var at = from;
        foreach (var (start, length) in hit.Spans)
        {
            if (start < at) continue;
            if (start > at) inlines.Add(new Run(line[at..start]));
            inlines.Add(new Run(line.Substring(start, length)) { Foreground = _ink.Text, Background = _ink.Accent is ISolidColorBrush accent ? new SolidColorBrush(accent.Color, 0.32) : _ink.Pill });
            at = start + length;
        }
        if (at < line.Length) inlines.Add(new Run(line[at..]));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Height = 22 };
        var number = Ui.Text(hit.Line.ToString(), 11.5, _ink.Tertiary, FontWeight.Normal, Ink.Mono);
        number.MinWidth = 26;
        number.TextAlignment = TextAlignment.Right;
        number.Margin = new Thickness(0, 0, 8, 0);
        number.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(number);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var row = Ui.Press(grid, () => OpenRequested?.Invoke(Path.Combine(_root!, hit.Path), hit.Line),
            (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, L.T("{0}, línea {1}", hit.Path, hit.Line));
        row.Padding = new Thickness(14, 0, 8, 0);
        row.CornerRadius = new CornerRadius(7);
        ToolTip.SetTip(row, hit.Text.Trim());
        row.KeyDown += (_, e) =>
        {
            if (e.Key is not (Avalonia.Input.Key.Down or Avalonia.Input.Key.Up)) return;
            var list = _rows.Children.OfType<Border>().Where(b => b.Focusable).ToList();
            var i = list.IndexOf(row) + (e.Key == Avalonia.Input.Key.Down ? 1 : -1);
            if (i >= 0 && i < list.Count) list[i].Focus();
            else if (i < 0) _query.Focus();
            e.Handled = true;
        };
        return row;
    }
}
