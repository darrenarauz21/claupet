namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// El Navegador en la ventana, oculto hasta que se abre (el globo de la barra de arriba, Ctrl+Mayús+B o un enlace local de
/// la Terminal), en una de tres posiciones que se eligen en su panel (se recuerda la última): al lado de la sección, antes
/// de su panel de la derecha si lo tiene ([Terminal] [Navegador] [Ramas, Cambios…]; ISidePanelSection); debajo de ella, a
/// todo su ancho; o en su propia ventana (BrowserWindow). Al lado y abajo, un borde que se arrastra cambia su ancho o su
/// alto, y puede verse en grande y volver. Dentro de la Console nunca cambia de padre (solo de celda en la misma rejilla:
/// sus páginas siguen como estaban); a la ventana aparte y de vuelta se lleva sin perderlas (BrowserPanel.MoveAsync).
/// Cerrado, sus pestañas siguen abiertas.
/// </summary>
sealed partial class ConsoleWindow
{
    readonly BrowserPanel _browser;
    /// <summary>
    /// Fila 0: la vista de la sección (columna 0), el borde del Navegador al lado (1), el Navegador al lado (2) y el panel de
    /// la derecha de la sección (3). Abajo, a todo el ancho: el borde (fila 1) y el Navegador (fila 2).
    /// </summary>
    readonly Grid _work = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), RowDefinitions = new RowDefinitions("*,Auto,Auto") };
    readonly Border _browserGrip = new()
    {
        Width = 10,
        Background = Brushes.Transparent,
        Cursor = new Cursor(StandardCursorType.SizeWestEast),
        IsVisible = false,
        Child = new Border { Width = 2, CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0 },
    };
    /// <summary>El borde de arriba del Navegador abajo: se arrastra para cambiar su alto.</summary>
    readonly Border _browserGripBelow = new()
    {
        Height = 10,
        Background = Brushes.Transparent,
        Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
        IsVisible = false,
        Child = new Border { Height = 2, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Center, Opacity = 0 },
    };
    /// <summary>El panel de la derecha de la sección, después del Navegador al lado: en una tarjeta como la de la sección.</summary>
    readonly Border _sideHost = new() { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), ClipToBounds = true, Margin = new Thickness(10, 0, 0, 0), IsVisible = false };
    /// <summary>La sección que dio su panel de la derecha (va después del Navegador al lado); null si ninguna.</summary>
    ISidePanelSection? _sideSection;
    /// <summary>La ventana aparte, mientras el panel está en ella (oculta con el Navegador cerrado).</summary>
    BrowserWindow? _browserWindow;
    /// <summary>Dónde va el Navegador (se lee de lo guardado al armar la ventana).</summary>
    BrowserPlace _browserPlace;
    /// <summary>Se está llevando a la ventana aparte o de vuelta: hasta que termine, no se pide otro cambio.</summary>
    bool _browserMoving;
    /// <summary>El panel está abierto (en la ventana aparte: la ventana se ve).</summary>
    bool _browserOpen;
    /// <summary>Abierto en grande, al lado o abajo (la sección queda detrás).</summary>
    bool _browserWide;

    /// <summary>Para las pruebas: si el panel se ve y si está a todo el ancho.</summary>
    internal (bool Open, bool Wide) BrowserState => (_browserOpen, _browserWide);
    internal BrowserPanel Browser => _browser;

    BrowserPanel CreateBrowser()
    {
        var browser = new BrowserPanel(_terminal.ProjectSettings, () => _terminal.CurrentProject) { IsVisible = false };
        browser.WideToggled += () =>
        {
            _browserWide = !_browserWide;
            PlaceBrowser();
        };
        browser.CloseRequested += () => ShowBrowser(false);
        browser.ToSession = PassToTerminal;
        // Un enlace local de la Terminal (localhost, 127.0.0.1…): en una pestaña del Navegador, sin dejar la sección.
        _terminal.OpenLocal = url =>
        {
            _browser.Open(url, _terminal.CurrentProject);
            ShowBrowser(true, focus: false);
        };
        // La Terminal no pausa la sesión que sirve una página local abierta aquí: solo necesita sus puertos.
        _terminal.OpenLocalPorts = browser.LocalPorts;
        return browser;
    }

    /// <summary>
    /// «Pasar a la sesión» de la consola de una página: el texto queda en la caja de la sesión elegida de la Terminal, sin
    /// enviarlo, y se muestra la Terminal (el Navegador, si estaba en grande, vuelve a su lado; en la ventana aparte, la
    /// Console pasa al frente) con el foco en la caja, para que la persona lo revise. false si no hay sesión de agente.
    /// </summary>
    bool PassToTerminal(string text)
    {
        if (!_terminal.PutInBox(text)) return false;
        if (_mode != Mode.Terminal) SetMode(Mode.Terminal);
        else if (_browserWide)
        {
            _browserWide = false;
            PlaceBrowser();
        }
        if (_browserWindow is not null) BringToFront();
        _terminal.FocusInput();
        return true;
    }

    /// <summary>Abre o cierra el panel. Al abrirlo sin ninguna página, queda listo para escribir la dirección.</summary>
    internal void ShowBrowser(bool open, bool focus = true)
    {
        if (_browserPlace == BrowserPlace.Window)
        {
            Run(ShowBrowserWindowAsync(open, focus));
            return;
        }
        if (_browserOpen == open) return;
        _browserOpen = open;
        if (!open) _browserWide = false;
        PlaceBrowser();
        _header.Child = Header();
        if (open && focus && !_browser.HasPage) _browser.FocusAddress();
        if (!open) FocusSection();
    }

    void ToggleBrowser() => ShowBrowser(!_browserOpen);

    /// <summary>Las teclas van al Navegador: está en la Console, abierto, y en grande o con el foco en su panel.</summary>
    bool BrowserTakesKeys => _browserOpen && _browserWindow is null && _browserPlace != BrowserPlace.Window
        && (_browserWide || _browser.IsKeyboardFocusWithin);

    /// <summary>Lo que se hace sin esperar (llevar el panel de una ventana a otra): un error queda en el registro.</summary>
    static async void Run(Task work)
    {
        try { await work; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorLog.Write(ex); }
    }

    /// <summary>El foco vuelve a la sección (al cerrar el Navegador).</summary>
    void FocusSection()
    {
        if (_mode == Mode.Terminal) _terminal.FocusInput();
        else if (_mode == Mode.Editor) _editor.FocusText();
        else if (_mode == Mode.Chat) _chat.FocusInput();
    }

    /// <summary>
    /// La vista, los bordes, el Navegador y el panel de la derecha de la sección, en la columna de la derecha de la ventana.
    /// Dónde va el Navegador se lee de lo guardado; la ventana aparte se crea recién cuando se abre el Navegador.
    /// </summary>
    void LayoutWork()
    {
        _work.Children.Add(_sceneBox);
        _work.Children.Add(_main);
        Grid.SetColumn(_browserGrip, 1);
        _work.Children.Add(_browserGrip);
        Grid.SetColumn(_browser, 2);
        _work.Children.Add(_browser);
        Grid.SetColumn(_sideHost, 3);
        _work.Children.Add(_sideHost);
        Grid.SetRow(_browserGripBelow, 1);
        Grid.SetColumnSpan(_browserGripBelow, 4);
        _work.Children.Add(_browserGripBelow);
        Grid.SetColumn(_work, 2);
        _body.Children.Add(_work);
        BrowserGrip(_browserGrip, below: false);
        BrowserGrip(_browserGripBelow, below: true);
        _browserPlace = BrowserLayout.Parse(_terminal.ProjectSettings.BrowserAt);
        _browser.PlaceRequested += SetBrowserPlace;
        _browser.DockRequested += () => SetBrowserPlace(BrowserLayout.Docked(_terminal.ProjectSettings.BrowserDock));
        // Con la ventana más angosta (o más baja), el Navegador se achica para dejarle lugar a la sección.
        _work.SizeChanged += (_, _) => { if (_browserGrip.IsVisible || _browserGripBelow.IsVisible) PlaceBrowser(); };
        // La ventana aparte se cierra con la Console (y antes de que se suelten las páginas).
        Closed += (_, _) => CloseBrowserWindow();
    }

    /// <summary>
    /// Pone el Navegador donde va: al lado (antes del panel de la derecha de la sección, si lo tiene), abajo, en grande o
    /// cerrado (su página sigue abierta). Solo cambia de celda en la rejilla, nunca de padre. Con la ventana aparte, la
    /// sección queda entera.
    /// </summary>
    void PlaceBrowser()
    {
        var inside = _browserPlace != BrowserPlace.Window && _browserWindow is null;
        var open = _browserOpen && inside;
        var wide = open && _browserWide;
        var beside = open && !wide && _browserPlace == BrowserPlace.Beside;
        var below = open && !wide && _browserPlace == BrowserPlace.Below;
        // El panel de la derecha de la sección va después del Navegador solo con el Navegador al lado.
        UseSide(beside ? SectionView() as ISidePanelSection : null);
        _browser.Place = _browserPlace;
        _browser.Wide = wide;
        if (inside)
        {
            _browser.IsVisible = open;
            Grid.SetRow(_browser, below ? 2 : 0);
            Grid.SetRowSpan(_browser, wide ? 3 : 1);
            Grid.SetColumn(_browser, beside ? 2 : 0);
            Grid.SetColumnSpan(_browser, beside ? 1 : 4);
        }
        _main.IsVisible = _sceneBox.IsVisible = !wide;
        _browserGrip.IsVisible = beside;
        _browserGripBelow.IsVisible = below;
        _sideHost.IsVisible = beside && _sideHost.Child is not null;
        var settings = _terminal.ProjectSettings;
        _work.ColumnDefinitions[2].Width = new GridLength(beside ? BesideWidth(settings.BrowserWidth) : 0);
        _work.RowDefinitions[2].Height = new GridLength(below ? BelowHeight(settings.BrowserHeight) : 0);
        _browserWindow?.Zoom(_text.Scale);
    }

    /// <summary>La vista de la sección que se ve: la que puede tener un panel a su derecha (ISidePanelSection).</summary>
    Control? SectionView() => _mode switch
    {
        Mode.Terminal => _terminal,
        Mode.Editor => _editor,
        Mode.Canvas => _canvas,
        Mode.Projects => _projects,
        Mode.Specialists => _specialists,
        Mode.Chat => _chat,
        _ => null,
    };

    /// <summary>
    /// Qué sección pone su panel de la derecha después del Navegador (null: ninguna). El de la que lo tenía vuelve adentro.
    /// </summary>
    void UseSide(ISidePanelSection? section)
    {
        if (_sideSection == section) return;
        if (_sideSection is { } before)
        {
            before.SideChanged -= HostSide;
            _sideHost.Child = null; // primero se suelta: la sección lo vuelve a poner adentro
            before.SideOutside = false;
        }
        _sideSection = section;
        if (section is not null)
        {
            section.SideChanged += HostSide;
            section.SideOutside = true;
        }
        HostSide();
    }

    /// <summary>El panel de afuera de la sección en su tarjeta, o nada (lo cerró, o lo que se ve no lleva panel).</summary>
    void HostSide()
    {
        var side = _sideSection?.OutsideSide;
        if (_sideHost.Child != side) _sideHost.Child = side;
        var shown = side is not null && _browserGrip.IsVisible;
        if (_sideHost.IsVisible == shown) return;
        _sideHost.IsVisible = shown;
        // Con o sin el panel, el Navegador se vuelve a medir para dejarle a la sección lo suyo.
        if (_browserGrip.IsVisible) _work.ColumnDefinitions[2].Width = new GridLength(BesideWidth(_terminal.ProjectSettings.BrowserWidth));
    }

    /// <summary>El ancho al lado de la sección (BrowserLayout.BesideWidth), sin lo que ocupa el panel de la derecha de la sección.</summary>
    double BesideWidth(double wanted) => BrowserLayout.BesideWidth(wanted, _work.Bounds.Width - _browserGrip.Width - SideWidth());

    /// <summary>El alto debajo de la sección (BrowserLayout.BelowHeight).</summary>
    double BelowHeight(double wanted) => BrowserLayout.BelowHeight(wanted, _work.Bounds.Height - _browserGripBelow.Height);

    /// <summary>Lo que ocupa afuera el panel de la derecha de la sección, con su separación; 0 si no se ve.</summary>
    double SideWidth()
    {
        if (!_sideHost.IsVisible || _sideHost.Child is not { } side) return 0;
        var width = double.IsNaN(side.Width) ? side.Bounds.Width : side.Width;
        return width + _sideHost.Margin.Left + _sideHost.BorderThickness.Left + _sideHost.BorderThickness.Right;
    }

    /// <summary>Arrastrar un borde cambia el ancho del Navegador al lado (o su alto abajo); al soltar, se guarda.</summary>
    void BrowserGrip(Border grip, bool below)
    {
        double? from = null;
        double size = 0;
        var line = (Border)grip.Child!;
        grip.PointerEntered += (_, _) => line.Opacity = 0.6;
        grip.PointerExited += (_, _) => { if (from is null) line.Opacity = 0; };
        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
            var at = e.GetPosition(_work);
            from = below ? at.Y : at.X;
            size = below ? _browser.Bounds.Height : _browser.Bounds.Width;
            e.Pointer.Capture(grip);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (from is not { } start) return;
            var at = e.GetPosition(_work);
            // Hacia la izquierda (o hacia arriba) se agranda.
            if (below) _work.RowDefinitions[2].Height = new GridLength(BelowHeight(size - (at.Y - start)));
            else _work.ColumnDefinitions[2].Width = new GridLength(BesideWidth(size - (at.X - start)));
        };
        grip.PointerReleased += (_, e) =>
        {
            if (from is null) return;
            from = null;
            e.Pointer.Capture(null);
            line.Opacity = 0;
            var settings = _terminal.ProjectSettings;
            if (below) settings.BrowserHeight = Math.Clamp(_work.RowDefinitions[2].Height.Value, TerminalProjects.BrowserMinHeight, TerminalProjects.BrowserMaxHeight);
            else settings.BrowserWidth = Math.Clamp(_work.ColumnDefinitions[2].Width.Value, TerminalProjects.BrowserMin, TerminalProjects.BrowserMax);
            settings.Save();
        };
    }

    /// <summary>Con otro tema: el panel, los bordes, la tarjeta del panel de la sección y la ventana aparte.</summary>
    void PaintBrowser()
    {
        _browser.SetInk(_ink);
        ((Border)_browserGrip.Child!).Background = _ink.Accent;
        ((Border)_browserGripBelow.Child!).Background = _ink.Accent;
        _sideHost.Background = _ink.Surface;
        _sideHost.BorderBrush = _ink.Hairline;
        _browserWindow?.SetInk(_ink);
    }

    // ── La ventana aparte ───────────────────────────────────────────────────────────────────

    /// <summary>Otra posición, elegida en el panel. Se recuerda; si es dentro de la Console, también para «Volver al panel».</summary>
    void SetBrowserPlace(BrowserPlace place)
    {
        if (_browserMoving || place == _browserPlace) return;
        var settings = _terminal.ProjectSettings;
        settings.BrowserAt = BrowserLayout.Name(place);
        if (place != BrowserPlace.Window) settings.BrowserDock = settings.BrowserAt;
        settings.Save();
        _browserWide = false;
        if (place == BrowserPlace.Window)
        {
            _browserPlace = place;
            Run(ShowBrowserWindowAsync(true, focus: false));
        }
        else if (_browserWindow is not null) Run(DockAsync(place));
        else
        {
            _browserPlace = place;
            PlaceBrowser();
        }
    }

    /// <summary>
    /// En la ventana aparte: abrir la trae al frente (la primera vez, lleva el panel a ella) y cerrar la esconde con sus
    /// páginas. Un enlace local de la Terminal también la trae al frente, aunque ya estuviera abierta.
    /// </summary>
    async Task ShowBrowserWindowAsync(bool open, bool focus)
    {
        if (_browserMoving) return;
        if (!open)
        {
            if (!_browserOpen) return;
            _browserOpen = false;
            if (_browserWindow is { } shown)
            {
                RememberBrowserWindow(shown);
                shown.Hide();
            }
            _header.Child = Header();
            return;
        }
        var window = _browserWindow ?? await PopOutAsync();
        var opened = !_browserOpen;
        _browserOpen = true;
        window.Present();
        if (opened) _header.Child = Header();
        if (focus && !_browser.HasPage) _browser.FocusAddress();
    }

    /// <summary>Lleva el panel a una ventana nueva (donde quedó la última vez) sin perder sus páginas.</summary>
    async Task<BrowserWindow> PopOutAsync()
    {
        var window = new BrowserWindow(_ink, _text.Scale);
        window.HideRequested += () => ShowBrowser(false);
        PlaceBrowserWindow(window);
        _browserWindow = window;
        _browserMoving = true;
        try
        {
            window.Show();
            await _browser.MoveAsync(() =>
            {
                _work.Children.Remove(_browser);
                _browser.IsVisible = true;
                window.Hold(_browser);
                PlaceBrowser(); // la sección queda entera
            });
        }
        finally { _browserMoving = false; }
        return window;
    }

    /// <summary>«Volver al panel»: de la ventana aparte a esa posición en la Console, sin perder sus páginas. La ventana se cierra.</summary>
    async Task DockAsync(BrowserPlace place)
    {
        if (_browserWindow is not { } window) return;
        RememberBrowserWindow(window);
        _browserMoving = true;
        try
        {
            await _browser.MoveAsync(() =>
            {
                window.Release();
                _browserWindow = null;
                _browserPlace = place;
                _browserOpen = true;
                _work.Children.Add(_browser);
                PlaceBrowser();
            });
        }
        finally { _browserMoving = false; }
        window.CloseForGood();
        _header.Child = Header();
        BringToFront();
    }

    /// <summary>
    /// Dónde abre la ventana aparte: donde quedó la última vez si eso se ve en alguna pantalla (si no, centrada en la de la
    /// Console, BrowserLayout.OnScreen); la primera vez, centrada en la pantalla de la Console.
    /// </summary>
    void PlaceBrowserWindow(BrowserWindow window)
    {
        var here = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var areas = Screens.All.OrderBy(s => s.Bounds == here?.Bounds ? 0 : 1).Select(s => s.WorkingArea).ToList();
        PixelRect at;
        var maximized = false;
        if (_terminal.ProjectSettings.BrowserWindow is { } saved)
        {
            at = BrowserLayout.OnScreen(new PixelRect(saved.X, saved.Y, saved.Width, saved.Height), areas);
            maximized = saved.Maximized;
        }
        else
        {
            var area = areas.Count > 0 ? areas[0] : new PixelRect(0, 0, 1280, 800);
            var scaling = here?.Scaling ?? 1;
            var width = Math.Min((int)(960 * scaling), area.Width);
            var height = Math.Min((int)(720 * scaling), area.Height);
            at = new PixelRect(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
        }
        var scale = Screens.ScreenFromPoint(at.Center)?.Scaling ?? here?.Scaling ?? 1;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = at.Position;
        window.Width = at.Width / scale;
        window.Height = at.Height / scale;
        if (maximized) window.WindowState = WindowState.Maximized;
    }

    /// <summary>Guarda dónde quedó la ventana aparte y su tamaño (sin maximizar), y si quedó maximizada.</summary>
    void RememberBrowserWindow(BrowserWindow window)
    {
        if (window.NormalBounds is not { } at) return;
        var settings = _terminal.ProjectSettings;
        settings.BrowserWindow = new BrowserWindowBounds
        {
            X = at.X,
            Y = at.Y,
            Width = at.Width,
            Height = at.Height,
            Maximized = window.WindowState == WindowState.Maximized,
        };
        settings.Save();
    }

    /// <summary>Al cerrar la Console: la ventana aparte se cierra con ella (recordando dónde quedó).</summary>
    void CloseBrowserWindow()
    {
        if (_browserWindow is not { } window) return;
        RememberBrowserWindow(window);
        window.Release();
        _browserWindow = null;
        window.CloseForGood();
    }
}
