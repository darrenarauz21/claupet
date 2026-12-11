namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;

/// <summary>
/// El Navegador en su propia ventana («En una ventana aparte»), con sus pestañas: se mueve y se agranda libre, por ejemplo
/// a otro monitor. Arriba, una barra como la de la Console (el globo, «Navegador» y los botones de la ventana). Cerrarla
/// (su botón, Alt+F4 o Ctrl+Mayús+B) oculta el Navegador como cerrar el panel: la ventana se esconde con sus páginas y
/// vuelve igual. Solo se cierra de verdad con la Console (CloseForGood). Lleva la cuenta de dónde quedó sin maximizar
/// (NormalBounds), para abrir ahí la próxima vez.
/// </summary>
sealed class BrowserWindow : Window
{
    readonly LayoutTransformControl _zoom = new();
    readonly Grid _root = new() { RowDefinitions = new RowDefinitions("48,*") };
    readonly Border _header = new();
    /// <summary>Donde va el panel del Navegador (BrowserPanel), con el mismo margen que las vistas de la Console.</summary>
    readonly Border _slot = new() { Margin = new Thickness(10, 0, 10, 10) };
    Ink _ink;
    double _scale = 1;
    /// <summary>Se cierra de verdad (con la Console): no se esconde.</summary>
    bool _closing;

    /// <summary>Pidió ocultar el Navegador: su botón de cerrar, Alt+F4 o Ctrl+Mayús+B.</summary>
    public event Action? HideRequested;

    /// <summary>Dónde quedó y su tamaño sin maximizar, en píxeles de la pantalla; null hasta que se acomoda.</summary>
    public PixelRect? NormalBounds { get; private set; }

    public BrowserWindow(Ink ink, double scale)
    {
        _ink = ink;
        Title = L.T("Navegador") + " · Claupet Console";
        Icon = Ui.LogoIcon();
        MinWidth = 420;
        MinHeight = 320;
        // Como la Console: la barra es la propia; los bordes y las esquinas, los del sistema.
        ExtendClientAreaToDecorationsHint = true;
        WindowDrawnDecorations.SetTitleBarDecorations(this, TitleBarDecorations.None);
        ExtendClientAreaTitleBarHeightHint = -1;
        _root.Children.Add(_header);
        Grid.SetRow(_slot, 1);
        _root.Children.Add(_slot);
        _zoom.Child = _root;
        Content = _zoom;
        SetInk(ink);
        Zoom(scale);

        Opened += (_, _) => Track();
        PositionChanged += (_, _) => Track();
        SizeChanged += (_, _) => Track();
        PropertyChanged += (_, e) =>
        {
            // Maximizada, Windows deja una parte fuera de la pantalla: se compensa para que no se corte (como la Console).
            if (e.Property == WindowStateProperty) _zoom.Margin = WindowState == WindowState.Maximized ? OffScreenMargin : default;
        };
        // Ctrl+Mayús+B la oculta, como en la Console; antes que nadie (la barra de direcciones no se lo queda).
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.B || e.KeyModifiers != (KeyModifiers.Control | KeyModifiers.Shift)) return;
            e.Handled = true;
            HideRequested?.Invoke();
        }, RoutingStrategies.Tunnel);
        // Las teclas del panel (pestañas, recargar, la dirección): aquí todo es el Navegador.
        KeyDown += (_, e) => { if (_slot.Child is BrowserPanel panel) panel.HandleKey(e); };
        Closing += (_, e) =>
        {
            if (_closing || e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown) return;
            e.Cancel = true;
            HideRequested?.Invoke();
        };
    }

    public void SetInk(Ink ink)
    {
        _ink = ink;
        Background = ink.Window;
        Themes.Paint(Resources, ink);
        _header.Child = Header();
    }

    /// <summary>El tamaño del texto de la Console (Ajustes › Apariencia), también aquí.</summary>
    public void Zoom(double scale)
    {
        if (_scale == scale && _zoom.LayoutTransform is not null) return;
        _scale = scale;
        _zoom.LayoutTransform = new ScaleTransform(scale, scale);
    }

    /// <summary>Pone el panel del Navegador en la ventana.</summary>
    public void Hold(BrowserPanel panel) => _slot.Child = panel;

    /// <summary>Saca el panel (vuelve a la Console).</summary>
    public void Release() => _slot.Child = null;

    /// <summary>Se cierra de verdad (con la Console o al volver al panel).</summary>
    public void CloseForGood()
    {
        _closing = true;
        Close();
    }

    /// <summary>Se muestra al frente (si estaba minimizada, vuelve como estaba).</summary>
    public void Present()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        Activate();
    }

    void Track()
    {
        if (WindowState != WindowState.Normal || !IsVisible) return;
        NormalBounds = new PixelRect(Position, PixelSize.FromSize(ClientSize, DesktopScaling));
    }

    void ToggleMaximized() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    Control Header()
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Background = Brushes.Transparent };
        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 9,
            Margin = new Thickness(18, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Ui.Icon(Icons.Globe, _ink.Secondary, 16), Ui.Text(L.T("Navegador"), 13.5, _ink.Text, FontWeight.SemiBold) },
        };
        bar.Children.Add(title);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(Ui.Caption(_ink, Ui.MinimizeGlyph, L.T("Minimizar"), () => WindowState = WindowState.Minimized));
        buttons.Children.Add(Ui.Caption(_ink, Ui.MaximizeGlyph, L.T("Maximizar"), ToggleMaximized));
        buttons.Children.Add(Ui.Caption(_ink, Ui.CloseGlyph, L.T("Cerrar el Navegador"), () => HideRequested?.Invoke(), danger: true));
        Grid.SetColumn(buttons, 2);
        bar.Children.Add(buttons);
        bar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) ToggleMaximized();
            else BeginMoveDrag(e);
        };
        return bar;
    }
}
