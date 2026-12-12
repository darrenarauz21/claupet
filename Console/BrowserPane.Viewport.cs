namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

/// <summary>
/// El tamaño de pantalla de la pestaña: «Ajustar al panel» (la página ocupa el panel, como siempre), Móvil, Tableta,
/// Escritorio u otro escrito a mano, vertical u horizontal. Con uno elegido la vista mide eso, centrada sobre un fondo
/// neutro, y la página ve ese ancho (su viewport CSS). Si no cabe, se achica sin que la página deje de ver el mismo ancho:
/// - Windows: el ZoomFactor de WebView2, calculado con los píxeles que mide la vista y la escala con que dibuja
///   (BrowserViewport.ZoomForPixels): primero con lo que va a medir y, ya acomodada, con lo que mide de verdad
///   (RefineZoom). Hasta el 25 %; más chico no cabe y el área se desplaza, con la vista recortada a lo que se ve y sus
///   barras a la vista (la región de Windows, como lo que flota encima).
/// - macOS (pageZoom de WKWebView) y WebKitGTK (su zoom de página): se achica lo que haga falta, siempre cabe (una vista
///   nativa que se sale del área taparía el resto del panel, y ahí no se puede recortar). Después se mide lo que ve la
///   página (window.innerWidth) y, si no es el ancho elegido (otra escala entre Avalonia y el motor), se corrige.
/// - WPE: Avalonia dibuja la página, así que la achica al dibujarla, hasta el 25 %, y después desplaza.
/// - Si el motor no deja achicar: a tamaño real, recortada a lo que cabe, y la barra dice lo que ve la página.
/// Se vuelve a acomodar al cambiar el panel (al lado, abajo, la ventana aparte, su tamaño, el tamaño del texto).
/// </summary>
sealed partial class BrowserPane
{
    /// <summary>El tamaño elegido; null: ajustada al panel.</summary>
    DeviceSize? _device;
    /// <summary>Cómo quedó acomodado (con tamaño elegido).</summary>
    ViewportFit? _fit;
    /// <summary>Ni achicada al mínimo cabe: el área se desplaza.</summary>
    bool _overflow;
    /// <summary>Lo que se ve en la barra (el botón o la píldora «390 × 844» con girar), rehecho con cada Build.</summary>
    StackPanel _sizeBar = new();
    /// <summary>Lo que dice ahora la barra, para no rehacerla en cada acomodo.</summary>
    string? _sizeShown;
    /// <summary>El área de la página: se desplaza solo si la vista no cabe ni achicada.</summary>
    readonly ScrollViewer _stage = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        // Las barras enteras, siempre: la rueda sobre la página la mueve a ella, no al área.
        AllowAutoHide = false,
    };
    /// <summary>El marco de la vista (su tamaño en el panel) y, dentro, la escala de Avalonia (solo con WPE).</summary>
    readonly Border _frame = new();
    readonly LayoutTransformControl _scaler = new();
    /// <summary>Si el motor deja achicar la página; null: todavía no se sabe (se supone que sí).</summary>
    bool? _canZoom;
    /// <summary>La vista nativa de macOS (WKWebView) o de WebKitGTK, para su zoom.</summary>
    IntPtr _nativeView;
    /// <summary>El zoom que se le pidió al motor (null: el de la persona) y si ya se le pidió alguno.</summary>
    (bool Set, double? Zoom) _engineZoom;
    /// <summary>Se vuelve a mirar el zoom de WebView2 un momento después (su ventana se acomoda después que Avalonia).</summary>
    bool _recheckQueued;
    /// <summary>
    /// macOS y WebKitGTK: por cuánto se multiplica el zoom para que la página vea justo el ancho elegido (1 si Avalonia y el
    /// motor miden igual). Sale de medir la página (MeasureZoom) y sirve para todos los tamaños de la pestaña.
    /// </summary>
    double _calibration = 1;
    /// <summary>El acomodo que se midió por última vez y cuántas correcciones van con él (como mucho MeasureTries).</summary>
    (string State, int Tries) _measured;
    bool _measureQueued;
    const int MeasureTries = 2;

    /// <summary>El margen del fondo neutro alrededor de la vista.</summary>
    const double StageGap = 12;

    /// <summary>El tamaño de pantalla de la pestaña (null: ajustada al panel).</summary>
    public DeviceSize? Device => _device;

    /// <summary>Cómo se ve ahora con un tamaño elegido: su tamaño en el panel y el zoom; null si está ajustada al panel.</summary>
    public ViewportFit? Fitted => _device is null ? null : _fit;

    /// <summary>Elige el tamaño de pantalla (null: ajustar al panel).</summary>
    public void SetDevice(DeviceSize? size)
    {
        if (_device == size) return;
        _device = size;
        ApplyViewport();
        RecheckSoon();
    }

    void BuildStage()
    {
        _frame.Child = _scaler;
        _stage.Content = _frame;
        _content.Children.Add(_stage);
        // Al cambiar el panel (su ancho, el cajón de la consola, la posición) se vuelve a acomodar.
        _stage.SizeChanged += (_, _) => ApplyViewport();
        // Desplazada, la vista recortada cambia de lugar.
        _stage.ScrollChanged += (_, _) => QueueFit();
        // En otra ventana (la aparte o de vuelta) puede cambiar la escala o el tamaño del texto.
        AttachedToVisualTree += (_, _) => { if (_device is not null) ApplyViewport(); };
    }

    /// <summary>Cómo se achica la página: el motor (Engine), Avalonia al dibujarla (WPE) o no se puede (se recorta).</summary>
    enum Shrink { Engine, Drawing, Crop }

    Shrink HowShrink => _offscreen ? Shrink.Drawing : _canZoom == false ? Shrink.Crop : Shrink.Engine;

    /// <summary>
    /// Las escalas de ahora: la de la pantalla (RenderScaling) y la del panel dentro de la ventana (el tamaño del texto de
    /// la Console, que la agranda o la achica entera).
    /// </summary>
    (double Screen, double Panel) Scales()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return (1, 1);
        var panel = _stage.TransformToVisual(top) is { } m ? Math.Sqrt(m.M11 * m.M11 + m.M12 * m.M12) : 1;
        return (top.RenderScaling > 0 ? top.RenderScaling : 1, panel > 0 && double.IsFinite(panel) ? panel : 1);
    }

    /// <summary>Acomoda la vista según el tamaño elegido y el lugar que hay, y le pide al motor el zoom.</summary>
    void ApplyViewport()
    {
        var page = _web is not null && _view == View.Page;
        if (_device is not { } device)
        {
            _fit = null;
            _overflow = false;
            _stage.HorizontalScrollBarVisibility = _stage.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _stage.Background = null;
            _frame.Width = _frame.Height = double.NaN;
            _frame.Margin = default;
            _frame.HorizontalAlignment = HorizontalAlignment.Stretch;
            _frame.VerticalAlignment = VerticalAlignment.Stretch;
            _frame.BoxShadow = default;
            _scaler.LayoutTransform = null;
            if (_web is { } web) web.Width = web.Height = double.NaN;
            EngineZoom(null);
        }
        else
        {
            var width = _stage.Bounds.Width - 2 * StageGap;
            var height = _stage.Bounds.Height - 2 * StageGap;
            var (screen, panel) = Scales();
            var how = HowShrink;
            var fit = how switch
            {
                Shrink.Crop => BrowserViewport.Crop(device, width, height),
                // Una vista nativa que no se puede recortar siempre cabe (macOS y WebKitGTK).
                Shrink.Engine when !OperatingSystem.IsWindows() => BrowserViewport.Fit(device, width, height, screen * panel, minZoom: 0),
                _ => BrowserViewport.Fit(device, width, height, screen * panel),
            };
            _fit = fit;
            _overflow = how != Shrink.Crop && BrowserViewport.Overflows(fit, width, height);
            var scroll = _overflow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            _stage.HorizontalScrollBarVisibility = _stage.VerticalScrollBarVisibility = scroll;
            _stage.Background = page ? _ink.Window : null;
            _frame.Margin = new Thickness(StageGap);
            _frame.HorizontalAlignment = HorizontalAlignment.Center;
            _frame.VerticalAlignment = VerticalAlignment.Center;
            _frame.BoxShadow = page ? new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 12, Color = Color.FromArgb(_ink.Dark ? (byte)0x66 : (byte)0x26, 0, 0, 0) }) : default;
            _frame.Width = fit.Width;
            _frame.Height = fit.Height;
            if (how == Shrink.Drawing)
            {
                // WPE: Avalonia dibuja la página, así que la vista mide el tamaño elegido y se dibuja achicada.
                _scaler.LayoutTransform = fit.Shrunk ? new ScaleTransform(fit.Zoom, fit.Zoom) : null;
                if (_web is { } web)
                {
                    web.Width = device.Width;
                    web.Height = device.Height;
                }
                EngineZoom(null);
            }
            else
            {
                _scaler.LayoutTransform = null;
                if (_web is { } web) web.Width = web.Height = double.NaN;
                if (how == Shrink.Crop) EngineZoom(null);
                else if (OperatingSystem.IsWindows())
                {
                    // Con los píxeles que va a medir su ventana (el panel por el tamaño del texto por la pantalla); ya
                    // acomodada, RefineZoom lo ajusta con los que mide de verdad, y otra vez un momento después.
                    if (_webView2 is { } webView2)
                        EngineZoom(BrowserViewport.ZoomForPixels((int)Math.Round(fit.Width * panel * screen), device.Width, webView2.RasterizationScale ?? screen));
                    RecheckSoon();
                }
                else
                {
                    // macOS y Linux: la vista mide en puntos lo que mide en el panel por el tamaño del texto; la corrección
                    // sale de medir la página (MeasureZoom).
                    EngineZoom(fit.Zoom * panel * _calibration);
                    MeasureSoon();
                }
            }
        }
        RenderSizeBar();
        QueueFit();
    }

    /// <summary>macOS y WebKitGTK: se mide lo que ve la página un momento después de pedir el zoom (el motor lo aplica después).</summary>
    void MeasureSoon()
    {
        if (OperatingSystem.IsWindows() || _measureQueued || _device is null || HowShrink != Shrink.Engine) return;
        _measureQueued = true;
        DispatcherTimer.RunOnce(() =>
        {
            _measureQueued = false;
            MeasureZoom();
        }, TimeSpan.FromMilliseconds(600));
    }

    /// <summary>
    /// Lee el ancho que ve la página (window.innerWidth) y, si no es el elegido, corrige el zoom (BrowserViewport.Calibrate),
    /// como mucho MeasureTries veces por acomodo. Lo que dice la página es solo un número: una página que mienta solo
    /// cambia cómo se ve ella misma, y dentro de un límite.
    /// </summary>
    async void MeasureZoom()
    {
        try
        {
            if (OperatingSystem.IsWindows() || _device is not { } device || _fit is not { } fit || HowShrink != Shrink.Engine
                || _web is not { } web || _view != View.Page || _loading) return;
            var state = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{device}|{fit.Width:0}|{fit.Height:0}");
            if (_measured.State == state && _measured.Tries >= MeasureTries) return;
            var values = BrowserAddress.ScriptValues(await web.InvokeScript("JSON.stringify([window.innerWidth])"));
            if (web != _web || _device != device || _fit != fit) return;
            if (values is not [var text, ..] || !double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seen)) return;
            var next = BrowserViewport.Calibrate(_calibration, seen, device.Width);
            if (next == _calibration)
            {
                _measured = (state, MeasureTries);
                return;
            }
            _measured = (state, _measured.State == state ? _measured.Tries + 1 : 1);
            _calibration = next;
            ApplyViewport();
        }
        // La página todavía no deja leerla (está cargando o cambió): se mide en el próximo acomodo.
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    /// <summary>
    /// Windows, después del acomodo: el zoom de WebView2 para que la página vea el ancho elegido en los píxeles que mide de
    /// verdad su ventana (pixels), con la escala con que dibuja (si no se sabe, la de la pantalla).
    /// </summary>
    void RefineZoom(PixelSize pixels, double screen)
    {
        if (!OperatingSystem.IsWindows() || _device is not { } device || HowShrink != Shrink.Engine || _webView2 is not { } web || pixels.Width <= 0) return;
        EngineZoom(BrowserViewport.ZoomForPixels(pixels.Width, device.Width, web.RasterizationScale ?? screen));
    }

    /// <summary>La ventana de WebView2 se acomoda después que Avalonia: se vuelve a mirar su zoom un momento después.</summary>
    void RecheckSoon()
    {
        if (!OperatingSystem.IsWindows() || _recheckQueued) return;
        _recheckQueued = true;
        DispatcherTimer.RunOnce(() =>
        {
            _recheckQueued = false;
            QueueFit();
        }, TimeSpan.FromMilliseconds(200));
    }

    /// <summary>
    /// Le pide al motor el zoom (null: el 100 % y el de la persona), solo si cambió: en Windows así no se pisa el zoom que
    /// la persona hizo con Ctrl y la rueda en «Ajustar al panel».
    /// </summary>
    void EngineZoom(double? zoom)
    {
        if (_web is null) return;
        if (_engineZoom.Set && (_engineZoom.Zoom is { } was && zoom is { } now ? Math.Abs(was - now) < 1e-4 : _engineZoom.Zoom == zoom)) return;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (_webView2 is null) return;
                _webView2.SetZoom(zoom);
            }
            else if (OperatingSystem.IsMacOS())
            {
                if (_nativeView == IntPtr.Zero) return;
                if (!BrowserNative.Mac.SetZoom(_nativeView, zoom ?? 1)) CannotZoom();
            }
            else if (OperatingSystem.IsLinux())
            {
                if (_nativeView == IntPtr.Zero) return;
                if (!BrowserNative.Gtk.SetZoom(_nativeView, zoom ?? 1)) CannotZoom();
            }
            _engineZoom = (true, zoom);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or System.Runtime.InteropServices.MarshalDirectiveException)
        {
            ErrorLog.Write(ex);
            CannotZoom();
        }
    }

    /// <summary>El motor no dejó cambiar el zoom: de ahora en más, a tamaño real y recortada.</summary>
    void CannotZoom()
    {
        if (_canZoom == false) return;
        _canZoom = false;
        Dispatcher.UIThread.Post(ApplyViewport);
    }

    /// <summary>La vista tiene motor: si deja cambiar el zoom (y su vista nativa, fuera de Windows), y se vuelve a acomodar.</summary>
    void AttachZoom(IPlatformHandle? handle)
    {
        _nativeView = IntPtr.Zero;
        _engineZoom = default;
        try
        {
            if (OperatingSystem.IsWindows()) _canZoom = _webView2 is { CanZoom: true };
            else if (_offscreen) _canZoom = true;
            else if (OperatingSystem.IsMacOS() && handle is IAppleWKWebViewPlatformHandle mac)
            {
                _nativeView = mac.WKWebView;
                _canZoom = BrowserNative.Mac.CanZoom(_nativeView);
            }
            else if (OperatingSystem.IsLinux() && handle is IGtkWebViewPlatformHandle gtk)
            {
                _nativeView = gtk.WebKitWebView;
                _canZoom = BrowserNative.Gtk.CanZoom;
            }
            else _canZoom = false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or System.Runtime.InteropServices.MarshalDirectiveException)
        {
            ErrorLog.Write(ex);
            _canZoom = false;
        }
        _sizeShown = null;
        ApplyViewport();
        RecheckSoon();
    }

    /// <summary>La vista se va: lo de su motor se olvida (el zoom y su corrección viven y mueren con ella).</summary>
    void DetachZoom()
    {
        _nativeView = IntPtr.Zero;
        _canZoom = null;
        _engineZoom = default;
        _calibration = 1;
        _measured = default;
    }

    // ── La barra ────────────────────────────────────────────────────────────────────────────

    /// <summary>Sin tamaño, un botón; con uno, la píldora «390 × 844» (y el porcentaje si se achicó) y el botón de girar.</summary>
    void RenderSizeBar()
    {
        var shown = _device is { } d ? $"{d}|{_fit?.Width:0}|{_fit?.Height:0}|{_fit?.Zoom:0.###}|{_overflow}|{HowShrink}" : "fit";
        if (shown == _sizeShown && _sizeBar.Children.Count > 0) return;
        _sizeShown = shown;
        _sizeBar.Children.Clear();
        if (_device is not { } device)
        {
            Border? button = null;
            button = Button(Icons.Phone, L.T("Tamaño de pantalla"), () => ShowSizes(button!));
            _sizeBar.Children.Add(button);
            return;
        }
        var cropped = _fit is { } f && BrowserViewport.Seen(device, f) != device;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Ui.Icon(IconOf(device), _ink.Secondary, 14));
        row.Children.Add(Ui.Text(device.ToString(), 12.5, _ink.Text, FontWeight.Medium));
        if (_fit is { Shrunk: true } fit) row.Children.Add(Ui.Text(Percent(fit.Zoom), 12, _overflow ? _ink.Warn : _ink.Tertiary));
        else if (cropped) row.Children.Add(Ui.Icon(Icons.Warn, _ink.Warn, 13));
        Border? pill = null;
        pill = Ui.Press(row, () => ShowSizes(pill!), (b, on) => b.Background = on ? _ink.Track : _ink.Pill, L.T("Tamaño de pantalla"));
        pill.Background = _ink.Pill;
        pill.CornerRadius = new CornerRadius(999);
        pill.Padding = new Thickness(10, 0);
        pill.Height = 30;
        ToolTip.SetTip(pill, SizeTip(device));
        _sizeBar.Children.Add(pill);
        _sizeBar.Children.Add(Button(Icons.Rotate, L.T("Girar"), () => SetDevice(device.Rotated())));
    }

    static string Percent(double zoom) => zoom.ToString("P0", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>Qué ve la página y cómo se muestra, para el tooltip de la píldora.</summary>
    string SizeTip(DeviceSize device)
    {
        if (_fit is not { } fit) return L.T("La página ve {0}.", device);
        if (BrowserViewport.Seen(device, fit) is var seen && seen != device)
            return L.T("Este sistema no deja achicar la página: ve {0} en vez de {1}. Agrande el panel para verla entera.", seen, device);
        if (_overflow) return L.T("La página ve {0}. No cabe ni al {1}: desplácese para ver el resto.", device, Percent(fit.Zoom));
        return fit.Shrunk
            ? L.T("La página ve {0}. Se muestra al {1} para que quepa en el panel.", device, Percent(fit.Zoom))
            : L.T("La página ve {0}.", device);
    }

    /// <summary>El ícono del tamaño: el del de la lista o, si es otro, el del que más se le parece.</summary>
    static string IconOf(DeviceSize size) => BrowserViewport.PresetOf(size) switch
    {
        "phone" => Icons.Phone,
        "tablet" => Icons.Tablet,
        "desktop" => Icons.Desktop,
        _ => Math.Min(size.Width, size.Height) < 600 ? Icons.Phone : Math.Min(size.Width, size.Height) < 1000 ? Icons.Tablet : Icons.Desktop,
    };

    static string NameOf(string preset) => preset switch
    {
        "phone" => L.T("Móvil"),
        "tablet" => L.T("Tableta"),
        _ => L.T("Escritorio"),
    };

    /// <summary>El menú de tamaños: ajustar al panel, los de la lista, el que se escribió (si es otro) y «Otro…».</summary>
    void ShowSizes(Control anchor)
    {
        var current = BrowserViewport.PresetOf(_device);
        var entries = new List<DropList.Entry> { new("fit", L.T("Ajustar al panel"), Selected: _device is null) };
        foreach (var (id, size) in BrowserViewport.Presets)
            entries.Add(new DropList.Entry(id, $"{NameOf(id)} · {(current == id && _device is { } now ? now : size)}", Selected: current == id));
        if (_device is { } typed && current is null) entries.Add(new DropList.Entry("typed", typed.ToString(), Selected: true));
        entries.Add(new DropList.Entry("other", L.T("Otro…"), Action: true));
        DropList.Show(anchor, _ink, entries, id =>
        {
            switch (id)
            {
                case null or "typed":
                    return;
                case "fit":
                    SetDevice(null);
                    return;
                case "other":
                    AskSize();
                    return;
                default:
                    // El mismo de antes queda como estaba (con su giro); otro empieza como en la lista.
                    if (id != current)
                        foreach (var (presetId, size) in BrowserViewport.Presets)
                            if (presetId == id) SetDevice(size);
                    return;
            }
        });
    }

    /// <summary>«Otro…»: el ancho y el alto escritos («1280 × 800»).</summary>
    async void AskSize()
    {
        try
        {
            var text = await ConfirmCard.AskText(this, _ink, L.T("Otro tamaño"),
                L.T("Escriba el ancho y el alto en píxeles, por ejemplo 1280 × 800. La página ve ese ancho; si no cabe en el panel, se achica."),
                _device?.ToString() ?? "", L.T("ancho × alto"), L.T("Usar"), L.T("Cancelar"));
            if (text is null || text.Trim().Length == 0) return;
            if (BrowserViewport.Parse(text) is { } size)
            {
                SetDevice(size);
                return;
            }
            ShowNotice((L.T("«{0}» no es un tamaño. Escriba el ancho y el alto, entre {1} y {2} píxeles, por ejemplo 1280 × 800.",
                text.Trim(), BrowserViewport.Min, BrowserViewport.Max), true, null));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorLog.Write(ex); }
    }
}
