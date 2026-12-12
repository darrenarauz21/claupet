namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// El Navegador de Claupet Console: un panel que solo se ve cuando se abre (el globo de la barra de arriba, Ctrl+Mayús+B o
/// un enlace local), al lado de la sección, debajo de ella o en su propia ventana (BrowserPlace). Arriba, las pestañas:
/// cada una es una página con su barra (BrowserPane), «+» abre otra, y a la derecha van dónde va (al lado, abajo o en una
/// ventana aparte), ampliar y cerrar el panel; en la ventana aparte, solo «Volver al panel». Al cerrarlo, las pestañas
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
    BrowserPlace _place;
    bool _wide;
    /// <summary>Se reconstruye la tira una vez por vuelta, aunque cambien varias pestañas a la vez.</summary>
    bool _stripQueued;

    /// <summary>Pidió verse a todo el ancho o volver al lado de la sección.</summary>
    public event Action? WideToggled;
    /// <summary>Pidió cerrarse (las pestañas quedan).</summary>
    public event Action? CloseRequested;
    /// <summary>Se eligió otra posición: al lado, abajo o en una ventana aparte.</summary>
    public event Action<BrowserPlace>? PlaceRequested;
    /// <summary>Desde la ventana aparte: «Volver al panel» (a la última posición en la Console).</summary>
    public event Action? DockRequested;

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

    /// <summary>Dónde va (cambia los botones de la derecha: el selector o, en la ventana aparte, «Volver al panel»).</summary>
    public BrowserPlace Place
    {
        get => _place;
        set
        {
            if (_place == value) return;
            _place = value;
            BuildActions();
        }
    }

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
    /// «Pasar a la sesión» de la consola de cada pestaña: pone el texto en la caja de la sesión de la Terminal, sin enviarlo
    /// (false si no hay dónde). Lo conecta la Console.
    /// </summary>
    public Func<string, bool>? ToSession
    {
        get => _toSession;
        set
        {
            _toSession = value;
            foreach (var tab in _tabs) tab.ToSession = value;
        }
    }
    Func<string, bool>? _toSession;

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
        var tab = new BrowserPane(_settings, _currentProject) { IsVisible = false, ToSession = _toSession };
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

    /// <summary>
    /// Lleva el panel a otra ventana (move lo saca de una y lo pone en la otra) sin perder sus páginas: mientras tanto,
    /// cada vista web espera su lugar nuevo en vez de destruirse (BrowserPane.HoldPage).
    /// </summary>
    public async Task MoveAsync(Action move)
    {
        var held = _tabs.Select(t => t.HoldPage()).OfType<IAsyncDisposable>().ToList();
        try { move(); }
        finally
        {
            foreach (var hold in held) await hold.DisposeAsync();
        }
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

    /// <summary>
    /// A la derecha de las pestañas: dónde va, ampliar (a todo el ancho al lado; a todo el alto abajo) y cerrar. En la
    /// ventana aparte, solo «Volver al panel»: la ventana ya se agranda y se cierra con sus botones.
    /// </summary>
    void BuildActions()
    {
        _actions.Children.Clear();
        if (_place == BrowserPlace.Window)
        {
            _actions.Children.Add(Ui.IconButton(_ink, Icons.DockIn, L.T("Volver al panel"), () => DockRequested?.Invoke(), size: 28, glyph: 14, radius: 8));
            return;
        }
        _actions.Children.Add(PlaceSwitch());
        var (expand, back) = _place == BrowserPlace.Below
            ? (L.T("Ver a todo el alto"), L.T("Volver abajo"))
            : (L.T("Ver a todo el ancho"), L.T("Volver al lado"));
        _actions.Children.Add(Ui.IconButton(_ink, _wide ? Icons.Collapse : Icons.Expand, _wide ? back : expand,
            () => WideToggled?.Invoke(), size: 28, glyph: 14, radius: 8));
        _actions.Children.Add(Ui.IconButton(_ink, Icons.Cross, L.T("Cerrar el Navegador") + " · Ctrl+Mayús+B", () => CloseRequested?.Invoke(), size: 28, glyph: 14, radius: 8));
    }

    /// <summary>Las tres posiciones, como íconos en una pastilla; la de ahora, marcada.</summary>
    Control PlaceSwitch()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (place, icon, name) in new[]
        {
            (BrowserPlace.Beside, Icons.DockRight, L.T("Al lado")),
            (BrowserPlace.Below, Icons.DockBottom, L.T("Abajo")),
            (BrowserPlace.Window, Icons.PopOut, L.T("En una ventana aparte")),
        })
        {
            var on = place == _place;
            var button = Ui.Press(Ui.Icon(icon, on ? _ink.Text : _ink.Tertiary, 14), () =>
            {
                if (place != _place) PlaceRequested?.Invoke(place);
            }, on ? null : (b, hover) => b.Background = hover ? Ui.Translucent(_ink.Raised, 0.6) : Brushes.Transparent, name);
            button.Width = 28;
            button.Height = 24;
            button.CornerRadius = new CornerRadius(999);
            button.Background = on ? _ink.Raised : Brushes.Transparent;
            if (on) button.BoxShadow = BoxShadows.Parse("0 1 3 0 #24000000");
            ToolTip.SetTip(button, name);
            row.Children.Add(button);
        }
        return new Border
        {
            Background = _ink.Pill,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(2),
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = row,
        };
    }
}
