namespace Claupet;

using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

/// <summary>
/// Una pestaña del Navegador de Claupet Console (BrowserPanel): la página que se desarrolla, dentro de Claupet. Arriba, la
/// barra: atrás, adelante, recargar (o detener mientras carga), la dirección con el título de la página, el tamaño de
/// pantalla (BrowserPane.Viewport.cs), los errores de su consola (BrowserPane.Console.cs), las herramientas de desarrollo y
/// abrirla en el navegador del sistema. Debajo, la página o su estado: vacío, error de carga (la razón y Reintentar) o sin
/// motor (qué instalar); y, si se abre, el cajón con la consola. La vista web es la del sistema y se crea con la primera
/// página (BrowserPane.Engine.cs).
/// </summary>
sealed partial class BrowserPane : Border
{
    /// <summary>Lo que se ve debajo de la barra.</summary>
    enum View { Empty, Page, Error, NoEngine }

    readonly TerminalProjects _settings;
    readonly Func<string?> _currentProject;
    Ink _ink = Ink.For(false);
    View _view = View.Empty;

    /// <summary>La barra, el aviso, la línea de carga, la página y el cajón de la consola.</summary>
    readonly Grid _layout = new() { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto") };
    readonly Grid _bar = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(8, 6, 8, 6), MinHeight = 34 };
    readonly TextBox _address = new()
    {
        MinHeight = 0,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(0),
        VerticalContentAlignment = VerticalAlignment.Center,
        FontSize = 13,
        AcceptsReturn = false,
    };
    /// <summary>Sobre la dirección, mientras no se escribe: el título de la página y su dirección corta.</summary>
    readonly TextBlock _display = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    Border _displayHost = new();
    Border _back = new(), _forward = new(), _reload = new(), _devTools = new(), _external = new();
    readonly Border _notice = new() { IsVisible = false };
    readonly Border _progress = new() { Height = 2, IsVisible = false, Margin = new Thickness(12, 0) };
    /// <summary>La página (la vista web) y, encima, su estado cuando no hay página que ver.</summary>
    readonly Grid _content = new() { Margin = new Thickness(6, 0, 6, 6) };
    readonly Border _state = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 440, Padding = new Thickness(24) };

    /// <summary>La página que se ve (la última que cargó) y su título.</summary>
    Uri? _page;
    string _title = "";
    bool _loading;
    /// <summary>El proyecto de la página: ahí se recuerda su dirección. null: sin proyecto.</summary>
    string? _project;
    /// <summary>La última que se pidió (para Reintentar) y por qué no cargó.</summary>
    Uri? _requested;
    BrowserFailure _failure;
    /// <summary>Lo técnico de por qué no hay motor (lo que dijo el sistema), debajo de qué instalar.</summary>
    string? _engineDetail;
    /// <summary>Lo de la fila de aviso: el texto, si es una advertencia, y su acción (abrir la descarga en el navegador del sistema).</summary>
    (string Text, bool Warn, Uri? Open)? _noticeShown;

    /// <summary>Cambió lo que dice su pestaña: el título, la dirección o si carga.</summary>
    public event Action? Changed;
    /// <summary>
    /// La página pidió una ventana nueva (target=_blank, window.open): sin quien la atienda (el panel la abre en otra
    /// pestaña), se abre aquí mismo.
    /// </summary>
    public event Action<Uri>? NewWindow;

    public BrowserPane(TerminalProjects settings, Func<string?> currentProject)
    {
        _settings = settings;
        _currentProject = currentProject;
        ClipToBounds = true;
        Child = _layout;
        _layout.Children.Add(_bar);
        Grid.SetRow(_notice, 1);
        _layout.Children.Add(_notice);
        Grid.SetRow(_progress, 2);
        _layout.Children.Add(_progress);
        Grid.SetRow(_content, 3);
        _layout.Children.Add(_content);
        BuildStage();
        _content.Children.Add(_state);
        Grid.SetRow(_drawer, 4);
        _layout.Children.Add(_drawer);
        StartConsole();

        _address.PlaceholderText = L.T("Escriba una dirección, por ejemplo localhost:5173");
        Ui.AutomationName(_address, L.T("Dirección"));
        _address.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Go(_address.Text);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _address.Text = _page?.ToString() ?? "";
                TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
            }
        };
        _address.TextChanged += (_, _) => { if (_noticeShown is { Warn: true, Open: null }) ShowNotice(null); };
        _address.GotFocus += (_, _) => ShowDisplay();
        _address.LostFocus += (_, _) => ShowDisplay();
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            if (IsVisible) Shown();
            QueueFit();
        };
        // Lo que flota encima (un menú, un aviso, una pregunta) aparece o se va con un acomodo de la ventana.
        LayoutUpdated += (_, _) => QueueFit();
        Build();
    }

    /// <summary>Hay una página abierta (aunque no se vea): la Console la deja viva al cambiar de sección.</summary>
    public bool HasPage => _web is not null && _view == View.Page;

    public void SetInk(Ink ink)
    {
        _ink = ink;
        Build();
    }

    /// <summary>Lo que dice su pestaña: el título de la página, si no su dirección corta, o «Pestaña nueva».</summary>
    public string TabTitle =>
        _view == View.Page && _title.Trim() is { Length: > 0 } title ? title
        : (_page ?? _requested) is { } at ? BrowserAddress.Short(at)
        : L.T("Pestaña nueva");

    /// <summary>La dirección de la página (o la que se pidió), para no abrir dos pestañas con la misma.</summary>
    public Uri? Address => _page ?? _requested;

    public bool Loading => _loading;

    /// <summary>No tiene ni pidió ninguna página: un enlace nuevo la puede usar en vez de abrir otra pestaña.</summary>
    public bool Blank => _page is null && _requested is null;

    /// <summary>Abre esa dirección (un enlace de la Terminal), recordándola en ese proyecto.</summary>
    public void Open(string url, string? project)
    {
        var input = BrowserAddress.Parse(url);
        if (input.Address is not { } address) return;
        _project = project;
        Navigate(address);
    }

    /// <summary>Lo que se escribió en la barra: si no es una dirección, se dice (no se busca en ningún buscador).</summary>
    void Go(string? text)
    {
        var input = BrowserAddress.Parse(text);
        switch (input.Problem)
        {
            case AddressProblem.Empty:
                return;
            case AddressProblem.Scheme:
                ShowNotice((L.T("El Navegador abre direcciones web (http, https) y archivos. Esa no."), true, null));
                return;
            case AddressProblem.NotAnAddress:
                ShowNotice((L.T("«{0}» no parece una dirección. Escriba una como localhost:5173 o https://ejemplo.com.", (text ?? "").Trim()), true, null));
                return;
        }
        _project = _currentProject();
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
        Navigate(input.Address!);
    }

    /// <summary>Al mostrarse: sin página, la dirección de este proyecto queda escrita (Intro la abre) y el estado la ofrece.</summary>
    void Shown()
    {
        if (_view == View.Empty)
        {
            if (!_address.IsFocused && string.IsNullOrEmpty(_address.Text) && Suggestion() is { } last) _address.Text = last.ToString();
            RenderState();
        }
    }

    /// <summary>La última página del proyecto de la Terminal (o la última sin proyecto), para volver a abrirla.</summary>
    Uri? Suggestion() =>
        _settings.PageOf(_currentProject()) is { } saved && BrowserAddress.Parse(saved).Address is { } address ? address : null;

    /// <summary>Las teclas de la pestaña (con el foco en la Console, no en la página).</summary>
    public void HandleKey(KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers == KeyModifiers.Control || e.KeyModifiers == KeyModifiers.Meta;
        if ((ctrl && e.Key == Key.L) || (e.KeyModifiers == KeyModifiers.None && e.Key == Key.F6)) FocusAddress();
        else if ((e.KeyModifiers == KeyModifiers.None && e.Key == Key.F5) || (ctrl && e.Key == Key.R)) Reload();
        else if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Left) Back();
        else if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Right) Forward();
        else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.F12 && CanOpenDevTools) OpenDevTools();
        else return;
        e.Handled = true;
    }

    public void FocusAddress()
    {
        _address.Focus();
        _address.SelectAll();
    }

    // ── La barra ────────────────────────────────────────────────────────────────────────────

    void Build()
    {
        Background = _ink.Surface;
        // El campo y su texto de encima siguen siendo los mismos (no se pierde lo escrito): se sacan de la barra de antes.
        (_address.Parent as Panel)?.Children.Remove(_address);
        (_displayHost.Parent as Panel)?.Children.Remove(_displayHost);
        _displayHost.Child = null;
        _bar.Children.Clear();

        _back = Button(Icons.Back, L.T("Atrás"), Back);
        _forward = Button(Icons.Forward, L.T("Adelante"), Forward);
        _reload = Button(Icons.Refresh, L.T("Recargar"), () => { if (_loading) Stop(); else Reload(); });
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { _back, _forward, _reload } };
        _bar.Children.Add(left);

        // La dirección: al escribir se ve el campo; si no, el título y la dirección corta (un clic lo deja escribir).
        Plain(_address);
        var field = new Grid();
        field.Children.Add(_address);
        _displayHost = Ui.Press(_display, FocusAddress, null, L.T("Dirección"));
        _displayHost.Background = _ink.Pill;
        _displayHost.Cursor = new Cursor(StandardCursorType.Ibeam);
        field.Children.Add(_displayHost);
        var globe = Ui.Icon(Icons.Globe, _ink.Tertiary, 14);
        globe.Margin = new Thickness(0, 0, 8, 0);
        var pill = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { globe } };
        Grid.SetColumn(field, 1);
        pill.Children.Add(field);
        var box = new Border
        {
            Child = pill,
            Background = _ink.Pill,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(12, 0),
            Height = 32,
            Margin = new Thickness(8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(box, 1);
        _bar.Children.Add(box);

        _devTools = Button(Icons.Code, L.T("Herramientas de desarrollo (F12)"), OpenDevTools);
        _external = Button(Icons.External, L.T("Abrir en el navegador del sistema"), OpenOutside);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        // El tamaño de pantalla y los errores de la consola (este, solo si hay alguno): se rehacen solos al cambiar.
        _sizeBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_sizeBar);
        _counter = Ui.Press(new Panel(), ToggleConsole, (b, on) => b.Background = on || _drawerOpen ? _ink.Pill : Brushes.Transparent, L.T("Consola de la página"));
        _counter.Height = 30;
        _counter.CornerRadius = new CornerRadius(9);
        _counter.Padding = new Thickness(8, 0);
        _counter.Margin = new Thickness(2, 0);
        right.Children.Add(_counter);
        // Las herramientas de desarrollo con botón solo en Windows: en macOS y Linux se abren con clic derecho › Inspeccionar.
        if (OperatingSystem.IsWindows()) right.Children.Add(_devTools);
        right.Children.Add(_external);
        Grid.SetColumn(right, 2);
        _bar.Children.Add(right);

        _progress.Background = _ink.Accent;
        _progress.CornerRadius = new CornerRadius(1);
        Pulse(_progress);
        if (_web is { } web) web.Background = _ink.Surface;
        UpdateBar();
        RenderNotice();
        RenderState();
        _sizeShown = null;
        ApplyViewport();
        RenderCounter();
        RenderDrawer();
    }

    Border Button(string icon, string name, Action onClick) =>
        Ui.IconButton(_ink, icon, name, onClick, size: 30, glyph: 16, radius: 9);

    /// <summary>Sin los fondos ni el marco de Fluent (que al enfocar lo pintan de negro y azul en cualquier tema).</summary>
    void Plain(TextBox box)
    {
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" })
            box.Resources[key] = Brushes.Transparent;
        foreach (var key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = Brushes.Transparent;
        box.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        foreach (var key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" })
            box.Resources[key] = _ink.Text;
        foreach (var key in new[] { "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused" })
            box.Resources[key] = _ink.Tertiary;
        box.SelectionBrush = Ui.Translucent(_ink.Accent, 0.35);
        box.FontFamily = Ink.Sans;
    }

    /// <summary>Lo que cambia con la página: qué botones se pueden usar, recargar o detener y el título.</summary>
    void UpdateBar()
    {
        var page = _view == View.Page && _web is not null;
        Enable(_back, page && CanGoBack);
        Enable(_forward, page && CanGoForward);
        Enable(_reload, (page || _view == View.Error) && _requested is not null || _loading);
        _reload.Child = Ui.Icon(_loading ? Icons.Cross : Icons.Refresh, _ink.Secondary, 16);
        var reload = _loading ? L.T("Detener") : L.T("Recargar");
        ToolTip.SetTip(_reload, reload);
        Ui.AutomationName(_reload, reload);
        Enable(_devTools, page && CanOpenDevTools);
        Enable(_external, Outside is not null);
        _progress.IsVisible = _loading;
        ShowDisplay();
        Changed?.Invoke();
    }

    static void Enable(Border button, bool on)
    {
        button.IsHitTestVisible = on;
        button.Focusable = on;
        button.Opacity = on ? 1 : 0.35;
    }

    /// <summary>El título y la dirección corta sobre el campo, mientras no se está escribiendo y hay una página.</summary>
    void ShowDisplay()
    {
        var address = _view switch
        {
            View.Page => _loading ? _requested ?? _page : _page ?? _requested,
            View.Error => _requested,
            _ => null,
        };
        var show = address is not null && !_address.IsFocused;
        _displayHost.IsVisible = show;
        _address.Opacity = show ? 0 : 1;
        if (!show) return;
        var inlines = new InlineCollection();
        var title = _view == View.Page ? _title.Trim() : "";
        if (title.Length > 0)
        {
            inlines.Add(new Run(title) { Foreground = _ink.Text, FontWeight = FontWeight.Medium });
            inlines.Add(new Run("   " + BrowserAddress.Short(address!)) { Foreground = _ink.Tertiary });
        }
        else inlines.Add(new Run(BrowserAddress.Short(address!)) { Foreground = _ink.Text });
        _display.FontFamily = Ink.Sans;
        _display.Inlines = inlines;
        Changed?.Invoke();
        ToolTip.SetTip(_displayHost, title.Length > 0 ? title + "\n" + address : address!.ToString());
        if (!_address.IsFocused) _address.Text = address!.ToString();
    }

    // ── El aviso de arriba (dirección que no es, descarga que no se hizo) ─────────────────

    void ShowNotice((string Text, bool Warn, Uri? Open)? notice)
    {
        _noticeShown = notice;
        RenderNotice();
    }

    void RenderNotice()
    {
        if (_noticeShown is not { } notice)
        {
            _notice.IsVisible = false;
            _notice.Child = null;
            QueueFit();
            return;
        }
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        var icon = Ui.Icon(notice.Warn ? Icons.Warn : Icons.Download, notice.Warn ? _ink.Warn : _ink.Secondary, 15);
        icon.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(icon);
        var text = Ui.Text(notice.Text, 12.5, _ink.Secondary);
        text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.None;
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        if (notice.Open is { } open)
        {
            var label = Ui.Text(L.T("Abrir en el navegador"), 12.5, _ink.Text, FontWeight.Medium);
            var action = Ui.Press(label, () =>
            {
                Shell.Open(open.AbsoluteUri);
                ShowNotice(null);
            }, (b, on) => b.Background = on ? _ink.Track : _ink.Pill, L.T("Abrir en el navegador"));
            action.Background = _ink.Pill;
            action.CornerRadius = new CornerRadius(999);
            action.Padding = new Thickness(12, 4);
            action.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(action, 2);
            row.Children.Add(action);
        }
        var close = Ui.IconButton(_ink, Icons.Cross, L.T("Cerrar el aviso"), () => ShowNotice(null), size: 26, glyph: 13);
        close.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(close, 3);
        row.Children.Add(close);
        _notice.Child = row;
        _notice.Background = _ink.Raised;
        _notice.BorderBrush = _ink.Hairline;
        _notice.BorderThickness = new Thickness(1);
        _notice.CornerRadius = new CornerRadius(10);
        _notice.Padding = new Thickness(12, 6, 6, 6);
        _notice.Margin = new Thickness(10, 0, 10, 6);
        _notice.IsVisible = true;
        QueueFit();
    }

    // ── Los estados: vacío, error de carga y sin motor ─────────────────────────────────────

    void SetView(View view)
    {
        _view = view;
        ApplyVisibility();
        RenderState();
        UpdateBar();
        ApplyViewport();
        RenderDrawer();
        // Al volver a la página se mira otra vez qué flota encima (mientras no se veía, no se miraba).
        QueueFit();
    }

    void RenderState()
    {
        _state.IsVisible = _view != View.Page;
        if (_view == View.Page)
        {
            _state.Child = null;
            return;
        }
        var panel = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        switch (_view)
        {
            case View.Empty:
            {
                panel.Children.Add(Ui.Icon(Icons.Globe, _ink.Tertiary, 30, 1.5));
                panel.Children.Add(Paragraph(L.T("Escriba una dirección arriba o toque un enlace local de la Terminal (localhost, 127.0.0.1)."), _ink.Secondary, 13.5));
                if (Suggestion() is { } last)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    row.Children.Add(Ui.Icon(Icons.History, _ink.Secondary, 14));
                    row.Children.Add(Ui.Text(L.T("Abrir {0}", BrowserAddress.Short(last)), 13, _ink.Text, FontWeight.Medium));
                    var open = Ui.Press(row, () =>
                    {
                        _project = _currentProject();
                        Navigate(last);
                    }, (b, on) => b.Background = on ? _ink.Track : _ink.Pill, L.T("Abrir {0}", BrowserAddress.Short(last)));
                    open.Background = _ink.Pill;
                    open.CornerRadius = new CornerRadius(999);
                    open.Padding = new Thickness(14, 7);
                    open.HorizontalAlignment = HorizontalAlignment.Center;
                    ToolTip.SetTip(open, last.ToString());
                    panel.Children.Add(open);
                }
                break;
            }
            case View.Error:
            {
                panel.Children.Add(Ui.Icon(Icons.Warn, _ink.Warn, 28, 1.6));
                panel.Children.Add(Paragraph(L.T("No se pudo abrir la página"), _ink.Text, 15, FontWeight.SemiBold));
                // Solo el servidor: la dirección entera puede llevar un token (la barra sí la muestra).
                panel.Children.Add(Paragraph(BrowserAddress.Describe(_failure, _requested), _ink.Secondary, 13.5));
                var retry = Ui.Press(Ui.Text(L.T("Reintentar"), 13, Ink.On(_ink.Accent), FontWeight.SemiBold), Retry, (b, on) => b.Opacity = on ? 0.88 : 1, L.T("Reintentar"));
                retry.Background = _ink.Accent;
                retry.CornerRadius = new CornerRadius(999);
                retry.Height = 34;
                retry.Padding = new Thickness(16, 0);
                retry.HorizontalAlignment = HorizontalAlignment.Center;
                retry.Margin = new Thickness(0, 4, 0, 0);
                panel.Children.Add(retry);
                break;
            }
            case View.NoEngine:
            {
                panel.Children.Add(Ui.Icon(Icons.Warn, _ink.Warn, 28, 1.6));
                panel.Children.Add(Paragraph(L.T("Falta el motor del Navegador"), _ink.Text, 15, FontWeight.SemiBold));
                panel.Children.Add(Paragraph(EngineHelp(), _ink.Secondary, 13.5));
                if (_engineDetail is { Length: > 0 } detail) panel.Children.Add(Paragraph(detail, _ink.Tertiary, 12));
                if (OperatingSystem.IsWindows())
                {
                    var get = Ui.Press(Ui.Text(L.T("Descargar WebView2"), 13, Ink.On(_ink.Accent), FontWeight.SemiBold),
                        () => Shell.Open(WebView2Download), (b, on) => b.Opacity = on ? 0.88 : 1, L.T("Descargar WebView2"));
                    get.Background = _ink.Accent;
                    get.CornerRadius = new CornerRadius(999);
                    get.Height = 34;
                    get.Padding = new Thickness(16, 0);
                    get.HorizontalAlignment = HorizontalAlignment.Center;
                    get.Margin = new Thickness(0, 4, 0, 0);
                    panel.Children.Add(get);
                }
                break;
            }
        }
        _state.Child = panel;
    }

    /// <summary>La página de Microsoft para instalar WebView2 (se abre en el navegador del sistema).</summary>
    const string WebView2Download = "https://developer.microsoft.com/microsoft-edge/webview2/";

    /// <summary>Qué instalar en cada sistema para que el Navegador tenga motor.</summary>
    static string EngineHelp() =>
        OperatingSystem.IsWindows() ? L.T("El Navegador usa WebView2 de Microsoft, que no está en este equipo. Instálelo y vuelva a abrir Claupet Console.")
        : OperatingSystem.IsLinux() ? L.T("El Navegador usa WPE WebKit o WebKitGTK 4.1, y no hay ninguno instalado. Instale libwebkit2gtk-4.1-0 (Ubuntu, Debian) o webkit2gtk4.1 (Fedora) y vuelva a abrir Claupet Console.")
        : OperatingSystem.IsMacOS() ? L.T("El Navegador usa el WebKit de macOS y no pudo iniciarlo.")
        : L.T("Este sistema no tiene un motor web que el Navegador pueda usar.");

    TextBlock Paragraph(string text, IBrush brush, double size, FontWeight weight = FontWeight.Normal)
    {
        var block = Ui.Text(text, size, brush, weight);
        block.TextWrapping = TextWrapping.Wrap;
        block.TextTrimming = TextTrimming.None;
        block.TextAlignment = TextAlignment.Center;
        block.HorizontalAlignment = HorizontalAlignment.Center;
        return block;
    }

    /// <summary>La línea de carga: late mientras la página carga (sin animación si la Terminal no anima).</summary>
    static void Pulse(Control line)
    {
        if (!TerminalPane.Animate || line.Tag is "pulse") return;
        line.Tag = "pulse";
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(900),
            IterationCount = IterationCount.Infinite,
            PlaybackDirection = PlaybackDirection.Alternate,
            Easing = new Avalonia.Animation.Easings.SineEaseInOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 0.3) } },
            },
        };
        CancellationTokenSource? stop = null;
        void Run()
        {
            stop?.Cancel();
            if (!line.IsVisible || TopLevel.GetTopLevel(line) is null) return;
            stop = new CancellationTokenSource();
            _ = animation.RunAsync(line, stop.Token);
        }
        line.AttachedToVisualTree += (_, _) => Run();
        line.DetachedFromVisualTree += (_, _) => stop?.Cancel();
        line.PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            if (line.IsVisible) Run();
            else stop?.Cancel();
        };
    }
}
