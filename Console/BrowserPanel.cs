namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// El Navegador de Claupet Console: un panel a la derecha de cualquier sección, que solo se ve cuando se abre (el globo de
/// la barra de arriba, Ctrl+Mayús+B o un enlace local). Arriba, las pestañas: cada una es una página con su barra
/// (BrowserPane), «+» abre otra, y a la derecha van ampliar (todo el ancho) y cerrar el panel. Al cerrarlo, las pestañas
/// siguen abiertas para la próxima vez; cada pestaña oculta conserva su página.
/// </summary>
sealed class BrowserPanel : Border
{
    readonly TerminalProjects _settings;
    readonly Func<string?> _currentProject;
    readonly List<BrowserPane> _tabs = [];
    readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    readonly ScrollViewer _stripScroll = new()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
    };
    readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid _pages = new();
    Ink _ink = Ink.For(false);
    BrowserPane? _current;
    bool _wide;
    /// <summary>Se reconstruye la tira una vez por vuelta, aunque cambien varias pestañas a la vez.</summary>
    bool _stripQueued;

    /// <summary>Pidió verse a todo el ancho o volver al lado de la sección.</summary>
    public event Action? WideToggled;
    /// <summary>Pidió cerrarse (las pestañas quedan).</summary>
    public event Action? CloseRequested;

    public BrowserPanel(TerminalProjects settings, Func<string?> currentProject)
    {
        _settings = settings;
        _currentProject = currentProject;
        CornerRadius = new CornerRadius(14);
        BorderThickness = new Thickness(1);
        ClipToBounds = true;
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(6, 6, 6, 0), MinHeight = 32 };
        _stripScroll.Content = _strip;
        head.Children.Add(_stripScroll);
        Grid.SetColumn(_actions, 1);
        head.Children.Add(_actions);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        layout.Children.Add(head);
        Grid.SetRow(_pages, 1);
        layout.Children.Add(_pages);
        Child = layout;
        NewTab(focus: false);
    }

    public IReadOnlyList<BrowserPane> Tabs => _tabs;
    public BrowserPane Current => _current!;
    public int CurrentIndex => _current is null ? -1 : _tabs.IndexOf(_current);

    /// <summary>Se ve a todo el ancho (cambia el botón de ampliar).</summary>
    public bool Wide
    {
        get => _wide;
        set
        {
            if (_wide == value) return;
            _wide = value;
            BuildActions();
        }
    }

    /// <summary>Hay alguna página abierta (aunque el panel esté cerrado).</summary>
    public bool HasPage => _tabs.Any(t => t.HasPage);

    /// <summary>
    /// Los puertos de las páginas locales abiertas en sus pestañas, aunque el panel esté cerrado (siguen abiertas): la sesión
    /// de la Terminal que las sirve no se pausa sola.
    /// </summary>
    public IReadOnlySet<int> LocalPorts() => BrowserAddress.LocalPorts(_tabs.Select(t => t.Address));

    public void SetInk(Ink ink)
    {
        _ink = ink;
        Background = ink.Surface;
        BorderBrush = ink.Hairline;
        foreach (var tab in _tabs) tab.SetInk(ink);
        BuildActions();
        BuildStrip();
    }

    /// <summary>
    /// Abre una dirección (un enlace local de la Terminal o de un agente): en la pestaña que ya la tiene (mismo servidor),
    /// si no en la de ahora si está vacía, y si no en una nueva.
    /// </summary>
    public void Open(string url, string? project)
    {
        if (BrowserAddress.Parse(url).Address is not { } address) return;
        var tab = _tabs.FirstOrDefault(t => t.Address is { } at && SameServer(at, address))
            ?? (_current is { Blank: true } blank ? blank : NewTab(focus: false));
        Select(tab);
        tab.Open(url, project);
    }

    static bool SameServer(Uri a, Uri b) =>
        a.Scheme == b.Scheme && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port;

    /// <summary>Una pestaña nueva, vacía, al final; con focus, lista para escribir la dirección.</summary>
    public BrowserPane NewTab(bool focus = true)
    {
        var tab = new BrowserPane(_settings, _currentProject) { IsVisible = false };
        tab.SetInk(_ink);
        tab.Changed += QueueStrip;
        tab.NewWindow += url =>
        {
            var fresh = NewTab(focus: false);
            fresh.Open(url.ToString(), _currentProject());
        };
        _tabs.Add(tab);
        _pages.Children.Add(tab);
        Select(tab);
        if (focus) Dispatcher.UIThread.Post(tab.FocusAddress);
        return tab;
    }

    public void Select(BrowserPane tab)
    {
        if (!_tabs.Contains(tab)) return;
        _current = tab;
        foreach (var t in _tabs) t.IsVisible = t == tab;
        BuildStrip();
    }

    /// <summary>Cierra una pestaña y suelta su página. La última no se cierra: queda vacía.</summary>
    public void CloseTab(BrowserPane tab)
    {
        var index = _tabs.IndexOf(tab);
        if (index < 0) return;
        if (_tabs.Count == 1 && tab.Blank) return;
        tab.Changed -= QueueStrip;
        tab.Shutdown();
        _tabs.RemoveAt(index);
        _pages.Children.Remove(tab);
        if (_tabs.Count == 0)
        {
            NewTab(focus: false);
            return;
        }
        if (tab == _current) Select(_tabs[Math.Min(index, _tabs.Count - 1)]);
        else BuildStrip();
    }

    /// <summary>La siguiente pestaña (o la anterior), dando la vuelta.</summary>
    public void Cycle(int step)
    {
        if (_tabs.Count < 2 || _current is null) return;
        var index = (_tabs.IndexOf(_current) + step + _tabs.Count) % _tabs.Count;
        Select(_tabs[index]);
    }

    /// <summary>Las teclas del panel con el foco en él (no en la página): pestañas y, lo demás, las de la pestaña.</summary>
    public void HandleKey(KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (ctrl && e.Key == Key.T && !e.KeyModifiers.HasFlag(KeyModifiers.Shift)) NewTab();
        else if (ctrl && e.Key == Key.W && _current is { } open) CloseTab(open);
        else if (ctrl && e.Key == Key.Tab) Cycle(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
        else
        {
            _current?.HandleKey(e);
            return;
        }
        e.Handled = true;
    }

    public void FocusAddress() => _current?.FocusAddress();

    /// <summary>Al cerrar la Console: cada pestaña guarda lo suyo y suelta su página.</summary>
    public void Shutdown()
    {
        foreach (var tab in _tabs) tab.Shutdown();
    }

    // ── La tira de pestañas ─────────────────────────────────────────────────────────────────

    void QueueStrip()
    {
        if (_stripQueued) return;
        _stripQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _stripQueued = false;
            BuildStrip();
        }, DispatcherPriority.Background);
    }

    void BuildStrip()
    {
        _strip.Children.Clear();
        foreach (var tab in _tabs) _strip.Children.Add(TabChip(tab));
        var add = Ui.IconButton(_ink, Icons.Plus, L.T("Pestaña nueva") + " · Ctrl+T", () => NewTab(), size: 28, glyph: 14, radius: 8);
        add.VerticalAlignment = VerticalAlignment.Center;
        _strip.Children.Add(add);
    }

    Control TabChip(BrowserPane tab)
    {
        var on = tab == _current;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var dot = new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = _ink.Accent,
            IsVisible = tab.Loading,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
        };
        row.Children.Add(dot);
        var title = Ui.Text(tab.TabTitle, 12.5, on ? _ink.Text : _ink.Secondary, on ? FontWeight.Medium : FontWeight.Normal);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.VerticalAlignment = VerticalAlignment.Center;
        title.MaxWidth = 170;
        Grid.SetColumn(title, 1);
        row.Children.Add(title);
        var close = Ui.IconButton(_ink, Icons.Cross, L.T("Cerrar la pestaña") + " · Ctrl+W", () => CloseTab(tab), size: 20, glyph: 11, radius: 6);
        close.Margin = new Thickness(6, 0, -4, 0);
        close.VerticalAlignment = VerticalAlignment.Center;
        close.Opacity = on ? 1 : 0;
        Grid.SetColumn(close, 2);
        row.Children.Add(close);
        var chip = Ui.Press(row, () => Select(tab), (b, hover) =>
        {
            b.Background = on ? _ink.Pill : hover ? Ui.Translucent(_ink.Pill, 0.6) : Brushes.Transparent;
            close.Opacity = on || hover ? 1 : 0;
        }, tab.TabTitle);
        chip.Background = on ? _ink.Pill : Brushes.Transparent;
        chip.CornerRadius = new CornerRadius(8);
        chip.Padding = new Thickness(10, 0, 8, 0);
        chip.Height = 28;
        chip.MaxWidth = 220;
        chip.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(chip, tab.Address is { } at ? tab.TabTitle + "\n" + at : tab.TabTitle);
        // El botón del medio cierra, como en los navegadores.
        chip.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Middle) return;
            CloseTab(tab);
            e.Handled = true;
        };
        return chip;
    }

    void BuildActions()
    {
        _actions.Children.Clear();
        _actions.Children.Add(Ui.IconButton(_ink, _wide ? Icons.Collapse : Icons.Expand,
            _wide ? L.T("Volver al lado") : L.T("Ver a todo el ancho"), () => WideToggled?.Invoke(), size: 28, glyph: 14, radius: 8));
        _actions.Children.Add(Ui.IconButton(_ink, Icons.Cross, L.T("Cerrar el Navegador") + " · Ctrl+Mayús+B", () => CloseRequested?.Invoke(), size: 28, glyph: 14, radius: 8));
    }
}
