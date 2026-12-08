namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// El Navegador en la ventana: como sección propia (todo el ancho) o al lado de la Terminal, con un borde que se arrastra
/// para cambiar su ancho. Es uno solo y nunca cambia de lugar en la ventana (una vista web nativa que se saca de la ventana
/// se pierde, con su página): va a la derecha de la vista y se agranda, se achica o se oculta. Los enlaces locales de la
/// Terminal lo abren al lado.
/// </summary>
sealed partial class ConsoleWindow
{
    readonly BrowserPane _browser;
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
    /// <summary>El Navegador se ve al lado de la Terminal (mientras se mira la Terminal).</summary>
    bool _browserBeside;
    /// <summary>Lo que le queda, como mínimo, a la Terminal al lado del Navegador.</summary>
    const double TerminalBeside = 320;

    BrowserPane CreateBrowser()
    {
        var browser = new BrowserPane(_terminal.ProjectSettings, () => _terminal.CurrentProject) { IsVisible = false };
        browser.BesideRequested += () =>
        {
            _browserBeside = true;
            SetMode(Mode.Terminal);
        };
        browser.ExpandRequested += () => SetMode(Mode.Browser);
        browser.CloseRequested += () =>
        {
            _browserBeside = false;
            PlaceBrowser();
            _terminal.FocusInput();
        };
        // Un enlace local de la Terminal (localhost, 127.0.0.1…): en el Navegador, al lado de la Terminal.
        _terminal.OpenLocal = url =>
        {
            _browser.Open(url, _terminal.CurrentProject);
            if (_mode == Mode.Browser) return;
            _browserBeside = true;
            if (_mode == Mode.Terminal) PlaceBrowser();
            else SetMode(Mode.Terminal);
        };
        return browser;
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
        // Con la ventana más angosta, el Navegador se achica para dejarle lugar a la Terminal.
        _work.SizeChanged += (_, _) => { if (_browserGrip.IsVisible) PlaceBrowser(); };
    }

    /// <summary>Según la sección: el Navegador a todo el ancho, al lado de la Terminal u oculto (su página sigue abierta).</summary>
    void PlaceBrowser()
    {
        var section = _mode == Mode.Browser;
        var beside = _mode == Mode.Terminal && _browserBeside;
        _browser.Placement = section ? BrowserPlacement.Section : BrowserPlacement.Beside;
        _browser.IsVisible = section || beside;
        _main.IsVisible = _sceneBox.IsVisible = !section;
        _browserGrip.IsVisible = beside;
        var columns = _work.ColumnDefinitions;
        columns[0].Width = section ? new GridLength(0) : GridLength.Star;
        columns[2].Width = section ? GridLength.Star : new GridLength(beside ? BesideWidth(_terminal.ProjectSettings.BrowserWidth) : 0);
    }

    /// <summary>
    /// El ancho al lado de la Terminal: el pedido, sin quitarle a la Terminal lo suyo. En una ventana angosta, donde no caben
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
