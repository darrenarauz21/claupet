namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// El Navegador en la ventana: un panel a la derecha de cualquier sección, oculto hasta que se abre (el globo de la barra
/// de arriba, Ctrl+Mayús+B o un enlace local de la Terminal). Un borde que se arrastra cambia su ancho, y puede verse a
/// todo el ancho y volver. Es uno solo y nunca cambia de lugar en la ventana (una vista web nativa que se saca de la
/// ventana se pierde, con su página): se agranda, se achica o se oculta. Cerrado, sus pestañas siguen abiertas.
/// </summary>
sealed partial class ConsoleWindow
{
    readonly BrowserPanel _browser;
    /// <summary>La vista de la sección (columna 0), el borde del Navegador (1) y el Navegador (2).</summary>
    readonly Grid _work = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
    readonly Border _browserGrip = new()
    {
        Width = 10,
        Background = Brushes.Transparent,
        Cursor = new Cursor(StandardCursorType.SizeWestEast),
        IsVisible = false,
        Child = new Border { Width = 2, CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0 },
    };
    /// <summary>El panel está abierto.</summary>
    bool _browserOpen;
    /// <summary>Abierto a todo el ancho (la sección queda detrás).</summary>
    bool _browserWide;
    /// <summary>Lo que le queda, como mínimo, a la sección al lado del Navegador.</summary>
    const double TerminalBeside = 320;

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

    /// <summary>Abre o cierra el panel. Al abrirlo sin ninguna página, queda listo para escribir la dirección.</summary>
    internal void ShowBrowser(bool open, bool focus = true)
    {
        if (_browserOpen == open) return;
        _browserOpen = open;
        if (!open) _browserWide = false;
        PlaceBrowser();
        _header.Child = Header();
        if (open && focus && !_browser.HasPage) _browser.FocusAddress();
        if (!open) FocusSection();
    }

    void ToggleBrowser() => ShowBrowser(!_browserOpen);

    /// <summary>El foco vuelve a la sección (al cerrar el Navegador).</summary>
    void FocusSection()
    {
        if (_mode == Mode.Terminal) _terminal.FocusInput();
        else if (_mode == Mode.Editor) _editor.FocusText();
        else if (_mode == Mode.Chat) _chat.FocusInput();
    }

    /// <summary>La vista, el borde y el Navegador, en la columna de la derecha de la ventana.</summary>
    void LayoutWork()
    {
        _work.Children.Add(_sceneBox);
        _work.Children.Add(_main);
        Grid.SetColumn(_browserGrip, 1);
        _work.Children.Add(_browserGrip);
        Grid.SetColumn(_browser, 2);
        _work.Children.Add(_browser);
        Grid.SetColumn(_work, 2);
        _body.Children.Add(_work);
        BrowserGrip();
        // Con la ventana más angosta, el Navegador se achica para dejarle lugar a la sección.
        _work.SizeChanged += (_, _) => { if (_browserGrip.IsVisible) PlaceBrowser(); };
    }

    /// <summary>El Navegador cerrado (su página sigue abierta), al lado de la sección o a todo el ancho.</summary>
    void PlaceBrowser()
    {
        var wide = _browserOpen && _browserWide;
        var beside = _browserOpen && !_browserWide;
        _browser.Wide = wide;
        _browser.IsVisible = _browserOpen;
        _main.IsVisible = _sceneBox.IsVisible = !wide;
        _browserGrip.IsVisible = beside;
        var columns = _work.ColumnDefinitions;
        columns[0].Width = wide ? new GridLength(0) : GridLength.Star;
        columns[2].Width = wide ? GridLength.Star : new GridLength(beside ? BesideWidth(_terminal.ProjectSettings.BrowserWidth) : 0);
    }

    /// <summary>
    /// El ancho al lado de la sección: el pedido, sin quitarle a la sección lo suyo. En una ventana angosta, donde no caben
    /// los mínimos de los dos, se reparten el espacio a la mitad (ninguno queda sin ancho).
    /// </summary>
    double BesideWidth(double wanted) => BesideWidth(wanted, _work.Bounds.Width - _browserGrip.Width);

    internal static double BesideWidth(double wanted, double available)
    {
        if (available <= 0) return Math.Clamp(wanted, TerminalProjects.BrowserMin, TerminalProjects.BrowserMax); // todavía sin acomodar
        var least = Math.Min(TerminalProjects.BrowserMin, available / 2);
        var most = Math.Max(least, Math.Min(TerminalProjects.BrowserMax, available - TerminalBeside));
        return Math.Clamp(wanted, least, most);
    }

    /// <summary>Arrastrar el borde cambia el ancho del Navegador; al soltar, se guarda.</summary>
    void BrowserGrip()
    {
        double? from = null;
        double width = 0;
        var line = (Border)_browserGrip.Child!;
        _browserGrip.PointerEntered += (_, _) => line.Opacity = 0.6;
        _browserGrip.PointerExited += (_, _) => { if (from is null) line.Opacity = 0; };
        _browserGrip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_browserGrip).Properties.IsLeftButtonPressed) return;
            from = e.GetPosition(_work).X;
            width = _browser.Bounds.Width;
            e.Pointer.Capture(_browserGrip);
            e.Handled = true;
        };
        _browserGrip.PointerMoved += (_, e) =>
        {
            if (from is not { } start) return;
            // Hacia la izquierda se ensancha.
            _work.ColumnDefinitions[2].Width = new GridLength(BesideWidth(width - (e.GetPosition(_work).X - start)));
        };
        _browserGrip.PointerReleased += (_, e) =>
        {
            if (from is null) return;
            from = null;
            e.Pointer.Capture(null);
            line.Opacity = 0;
            var settings = _terminal.ProjectSettings;
            settings.BrowserWidth = Math.Clamp(_work.ColumnDefinitions[2].Width.Value, TerminalProjects.BrowserMin, TerminalProjects.BrowserMax);
            settings.Save();
        };
    }
}
