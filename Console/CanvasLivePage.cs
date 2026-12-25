namespace Claupet;

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Web.WebView2.Core;

/// <summary>
/// Una sección HTML o SVG de Claupet Canvas, viva dentro del panel (solo Windows): el motor de Edge (WebView2) en una
/// ventana nativa hija. La página (CanvasExport.Live) lleva la sección en un iframe aislado, como la exportación: no ve
/// los archivos ni a Claupet, y solo le pasa su alto y la rueda que no usó. Los enlaces se abren en el navegador, y las
/// descargas y los permisos (cámara, micrófono, ubicación…) se niegan.
/// Avalonia no recorta las ventanas nativas: esta se recorta sola a lo visible del canvas y deja ver lo que flota
/// encima (el aviso, la línea de las versiones…), con una región de Windows.
/// </summary>
sealed class CanvasLivePage : NativeControlHost, ICanvasLivePage
{
    /// <summary>El alto de la sección: entre esto y Tallest, según su contenido; más alta, se desplaza por dentro.</summary>
    const double Shortest = 60, Tallest = 2400;

    static Task<CoreWebView2Environment>? _engine;
    static bool? _available;

    readonly Uri _page;
    readonly Func<IEnumerable<Control>> _above;
    Color _background;
    /// <summary>La ventana de Avalonia que sostiene la nativa (la que se recorta) y la nativa, donde va WebView2.</summary>
    IntPtr _holder, _hwnd;
    CoreWebView2Controller? _controller;
    Rect _viewport;
    bool _hasViewport, _fitQueued;

    /// <summary>La rueda que la sección no usó, en píxeles: el canvas se desplaza eso.</summary>
    public event Action<double>? Wheel;
    /// <summary>
    /// El motor no arrancó (no se pudo crear el entorno de WebView2 o la ventana de la página): el canvas apaga todas las
    /// páginas vivas.
    /// </summary>
    public event Action? Failed;

    /// <summary>
    /// Esta página sola se cayó (ProcessFailed) o, si se mira (watchReady), no estuvo lista a tiempo: solo ella vuelve a lo
    /// de sin página viva, con «Reintentar»; las demás siguen.
    /// </summary>
    public event Action? PageFailed;

    /// <summary>Lo que se le da a la pizarra entera y a la mesa para avisar que están listas («ready») desde que arrancan.</summary>
    public static readonly TimeSpan ReadyWait = TimeSpan.FromSeconds(10);

    readonly bool _watchReady;

    /// <summary>La página que muestra: si no cambió, el canvas la reusa al redibujarse (sin volver a cargarla).</summary>
    public string Html { get; private set; }

    /// <summary>El control que va en el panel: ella misma.</summary>
    public Control View => this;

    /// <summary>El archivo que carga (para reescribirlo y recargarla en su lugar: la página anterior queda a la vista).</summary>
    public string File { get; }

    /// <summary>El radio de sus esquinas de abajo (0: rectas).</summary>
    public double BottomRadius { get; set; }

    /// <summary>
    /// Mientras un agente la construye (Canvas en vivo), el marco solo crece, en 200 ms: no se achica con cada parte que llega.
    /// </summary>
    public bool GrowOnly
    {
        get => _growOnly;
        set
        {
            _growOnly = value;
            Transitions = value && TerminalPane.Animate
                ? [new Avalonia.Animation.DoubleTransition { Property = HeightProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new Avalonia.Animation.Easings.SplineEasing(0.16, 1, 0.3, 1) }]
                : null;
        }
    }

    bool _growOnly;

    /// <summary>
    /// Ocupa todo el lugar que le dan (la mesa de diseño, CanvasDesk) en vez de medir su contenido. Entonces sus
    /// mensajes ({t:…}) llegan a Message, y Post le manda otros (los de antes de que esté lista esperan).
    /// </summary>
    public bool Fill { get; }

    /// <summary>Un mensaje de la mesa (Fill): un objeto con «t».</summary>
    public event Action<JsonElement>? Message;

    readonly List<string> _pending = [];
    bool _ready;
    /// <summary>
    /// El host virtual, si la página se sirve desde uno (https://host/…, con los archivos de su carpeta) en vez de file://:
    /// así sus fuentes y su exportación son del mismo origen. Con él, todo pedido que no sea de ese origen se bloquea.
    /// </summary>
    readonly string? _host, _hostFolder;

    /// <param name="file">La página ya escrita (CanvasExport.Live), que se carga desde el disco.</param>
    /// <param name="above">Lo que flota encima en ese momento: esa parte no se tapa.</param>
    /// <param name="host">Si va: el host virtual que sirve la carpeta de file; la página se abre como https://host/archivo.</param>
    /// <param name="watchReady">Con fill: si la página no dice «ready» dentro de ReadyWait, cuenta como que falló.</param>
    public CanvasLivePage(string file, string html, double height, Color background, Func<IEnumerable<Control>> above, bool fill = false, string? host = null,
        bool watchReady = false)
    {
        _watchReady = fill && watchReady;
        if (host is not null)
        {
            _host = host;
            _hostFolder = System.IO.Path.GetDirectoryName(file);
            _page = new Uri($"https://{host}/{Uri.EscapeDataString(System.IO.Path.GetFileName(file))}");
        }
        else _page = new Uri(file);
        File = file;
        Html = html;
        Fill = fill;
        if (!fill) Height = Math.Clamp(height, Shortest, Tallest);
        _background = background;
        _above = above;
        EffectiveViewportChanged += (_, e) =>
        {
            _viewport = e.EffectiveViewport;
            _hasViewport = true;
            Refit();
        };
        SizeChanged += (_, _) => Refit();
    }

    /// <summary>Si se puede: Windows con WebView2 (viene con Windows 11 y con Edge en Windows 10).</summary>
    public static bool Available => OperatingSystem.IsWindows() && (_available ??= Probe());

    /// <summary>Por qué no se puede en este equipo (None si se puede): otro sistema, o Windows sin WebView2.</summary>
    public static LiveIssue Issue => !OperatingSystem.IsWindows() ? LiveIssue.OtherSystem : Available ? LiveIssue.None : LiveIssue.NoWebView2;

    /// <summary>«Reintentar»: la próxima vez se vuelve a mirar si está WebView2 (se pudo instalar con la Console abierta).</summary>
    public static void Recheck() => _available = null;

    static bool Probe()
    {
        try { return CoreWebView2Environment.GetAvailableBrowserVersionString() is { Length: > 0 }; }
        catch (WebView2RuntimeNotFoundException) { return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or COMException or EntryPointNotFoundException)
        {
            ErrorLog.Write(ex);
            return false;
        }
    }

    /// <summary>Un solo motor para todas las secciones, con su perfil en la carpeta de datos (no al lado del .exe, que puede no dejar escribir).</summary>
    static Task<CoreWebView2Environment> Engine()
    {
        if (_engine is { IsFaulted: false, IsCanceled: false } ready) return ready;
        return _engine = CoreWebView2Environment.CreateAsync(null, DataFolder.In("WebView2"), new CoreWebView2EnvironmentOptions { Language = L.Language });
    }

    /// <summary>El color de detrás (el del panel): se ve en las esquinas redondeadas y mientras la página carga.</summary>
    public void SetBackground(Color color)
    {
        _background = color;
        if (_controller is { } controller) controller.DefaultBackgroundColor = Drawing(color);
    }

    /// <summary>Vuelve a medir y a recortar (después del acomodo): lo que flota encima cambió, o la sección se movió.</summary>
    public void Refit()
    {
        if (_fitQueued) return;
        _fitQueued = true;
        Dispatcher.UIThread.Post(() => { _fitQueued = false; Fit(); }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Avalonia crea la ventana nativa al entrar al árbol, en medio del acomodo: si Windows no la deja crear, el error
    /// cortaba el acomodo y la Console quedaba vacía. Aquí se anota y el canvas vuelve al botón del navegador.
    /// </summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        try { base.OnAttachedToVisualTree(e); }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or Win32Exception)
        {
            ErrorLog.Write(ex);
            Dispatcher.UIThread.Post(() => Failed?.Invoke());
        }
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        var handle = base.CreateNativeControlCore(parent);
        if (OperatingSystem.IsWindows() && handle.HandleDescriptor == "HWND")
        {
            _holder = parent.Handle;
            _hwnd = handle.Handle;
            _ = StartAsync(_hwnd);
        }
        return handle;
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Smooth([], 1);
        _hwnd = _holder = IntPtr.Zero;
        _ready = false;
        var controller = _controller;
        _controller = null;
        try { controller?.Close(); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { ErrorLog.Write(ex); }
        base.DestroyNativeControlCore(control);
    }

    async Task StartAsync(IntPtr hwnd)
    {
        if (_watchReady) WatchReady(hwnd);
        try
        {
            var engine = await Engine();
            if (hwnd != _hwnd) return;
            var controller = await engine.CreateCoreWebView2ControllerAsync(hwnd);
            if (hwnd != _hwnd)
            {
                controller.Close();
                return;
            }
            _controller = controller;
            controller.DefaultBackgroundColor = Drawing(_background);
            var web = controller.CoreWebView2;
            var settings = web.Settings;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreDevToolsEnabled = false;
            settings.AreHostObjectsAllowed = false;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.IsZoomControlEnabled = false;
            settings.IsGeneralAutofillEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;
            // Solo carga su página; lo demás (un enlace, una ventana nueva) va al navegador.
            web.NavigationStarting += (_, e) =>
            {
                if (Ours(e.Uri)) return;
                e.Cancel = true;
                Outside(e.Uri);
            };
            web.FrameNavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase) || e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                    || e.Uri.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)) return;
                e.Cancel = true;
                Outside(e.Uri);
            };
            web.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                Outside(e.Uri);
            };
            web.DownloadStarting += (_, e) => e.Cancel = true;
            web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            web.WebMessageReceived += OnMessage;
            // Si el motor o la página se cierran, no queda un rectángulo vacío: el canvas vuelve a lo de sin página viva.
            web.ProcessFailed += (_, e) =>
            {
                if (!Fatal(e.ProcessFailedKind)) return;
                ErrorLog.Write(new InvalidOperationException($"WebView2: {e.ProcessFailedKind} ({e.Reason})"));
                // Sin su proceso, ese motor ya no sirve: el próximo arranque hace otro.
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) _engine = null;
                if (hwnd == _hwnd) Dispatcher.UIThread.Post(FailPage);
            };
            if (_host is { } host && _hostFolder is { } folder)
            {
                web.SetVirtualHostNameToFolderMapping(host, folder, CoreWebView2HostResourceAccessKind.Deny);
                // Nada sale a internet: lo que no es del host virtual (ni data: ni blob:) se responde 403 sin pedirlo.
                web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                web.WebResourceRequested += (_, e) =>
                {
                    if (Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)
                        && (uri.Scheme is "data" or "blob" || (uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase)))) return;
                    e.Response = engine.CreateWebResourceResponse(null, 403, "Forbidden", "");
                };
            }
            Fit();
            web.Navigate(_page.AbsoluteUri);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write(ex);
            if (hwnd == _hwnd) Failed?.Invoke();
        }
    }

    /// <summary>
    /// Si la página quedó sin su proceso (el motor entero o el de la página): los demás (la GPU, un iframe…) se rehacen
    /// solos o no tocan a la página.
    /// </summary>
    internal static bool Fatal(CoreWebView2ProcessFailedKind kind) =>
        kind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited;

    /// <summary>La página que no avisa que está lista a tiempo (la pizarra entera, la mesa) cuenta como que falló.</summary>
    void WatchReady(IntPtr hwnd) => DispatcherTimer.RunOnce(() =>
    {
        if (hwnd != _hwnd || _ready) return;
        ErrorLog.Write(new TimeoutException($"La página viva no estuvo lista en {ReadyWait.TotalSeconds:0} s: {_page}"));
        FailPage();
    }, ReadyWait);

    /// <summary>Esta página se cayó o no estuvo lista a tiempo (las pruebas lo provocan desde aquí).</summary>
    internal void FailPage() => PageFailed?.Invoke();

    bool Ours(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out var other)
        && Uri.Compare(other, _page, UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

    /// <summary>Un enlace de la sección: solo direcciones web y de correo, en el programa del sistema.</summary>
    static void Outside(string uri)
    {
        if (Uri.TryCreate(uri, UriKind.Absolute, out var target) && target.Scheme is "http" or "https" or "mailto")
            Shell.Open(target.AbsoluteUri);
    }

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!Ours(e.Source)) return;
        try
        {
            using var json = JsonDocument.Parse(e.WebMessageAsJson);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            if (Fill)
            {
                if (!root.TryGetProperty("t", out var t) || t.ValueKind != JsonValueKind.String) return;
                if (t.GetString() == "ready") Flush();
                Message?.Invoke(root.Clone());
                return;
            }
            if (root.TryGetProperty("h", out var h) && h.ValueKind == JsonValueKind.Number && h.GetDouble() is var height && double.IsFinite(height))
            {
                // El borde del marco (1 px arriba y abajo) va aparte del alto del contenido.
                var next = Math.Clamp(Math.Ceiling(height) + 2, Shortest, Tallest);
                if (Math.Abs(next - Height) > 1 && !(GrowOnly && next < Height)) Height = next;
            }
            else if (root.TryGetProperty("w", out var w) && w.ValueKind == JsonValueKind.Number && w.GetDouble() is var dy && double.IsFinite(dy))
                Wheel?.Invoke(Math.Clamp(dy, -4000, 4000));
        }
        catch (JsonException) { }
    }

    /// <summary>
    /// Vuelve a cargar su página, que ya se reescribió en el disco con html (la vista previa del editor, al cambiar el
    /// archivo). Si todavía no arrancó, la cargará así de todas formas.
    /// </summary>
    public void Reload(string html)
    {
        Html = html;
        try { _controller?.CoreWebView2.Reload(); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { ErrorLog.Write(ex); }
    }

    /// <summary>Le manda un mensaje (JSON) a la mesa; si todavía no está lista, cuando lo esté.</summary>
    public void Post(string json)
    {
        if (!_ready || _controller is not { } controller)
        {
            _pending.Add(json);
            return;
        }
        try { controller.CoreWebView2.PostWebMessageAsJson(json); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException) { ErrorLog.Write(ex); }
    }

    void Flush()
    {
        _ready = true;
        var pending = _pending.ToList();
        _pending.Clear();
        foreach (var json in pending) Post(json);
    }

    /// <summary>Le pasa el foco del teclado a la página (la mesa, para que lleguen sus teclas).</summary>
    public void FocusPage()
    {
        try { _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { ErrorLog.Write(ex); }
    }

    void Fit()
    {
        if (!OperatingSystem.IsWindows() || _hwnd == IntPtr.Zero) return;
        if (_controller is { } controller && GetClientRect(_hwnd, out var size))
        {
            controller.Bounds = new System.Drawing.Rectangle(0, 0, size.Right - size.Left, size.Bottom - size.Top);
            controller.NotifyParentWindowPositionChanged();
        }
        Cut();
    }

    /// <summary>
    /// Deja ver solo lo que está dentro del canvas (no lo que se desplazó arriba o abajo) y no tapa lo que flota encima.
    /// La región va en la ventana de Avalonia que sostiene la nativa: así tampoco se ve ese marco vacío.
    /// </summary>
    void Cut()
    {
        if (_holder == IntPtr.Zero) return;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var full = new Rect(Bounds.Size);
        var visible = _hasViewport ? full.Intersect(_viewport) : full;
        var holes = new List<OverlayShape>();
        if (visible.Width > 0 && visible.Height > 0)
            holes.AddRange(_above().SelectMany(cover => OverlayShapes.Of(cover, this)).Where(shape => shape.Area.Intersects(visible)));
        if (holes.Count == 0 && visible == full && BottomRadius <= 0)
        {
            Smooth([], scale);
            SetWindowRgn(_holder, IntPtr.Zero, true);
            return;
        }
        Smooth(holes, scale);
        var region = visible.Width > 0 && visible.Height > 0 ? Region(visible, scale) : CreateRectRgn(0, 0, 0, 0);
        if (BottomRadius > 0)
        {
            // Redondeada por debajo: el mismo rectángulo, que empieza un radio más arriba para que las de arriba queden rectas.
            var round = Region(new OverlayShape(new Rect(full.X, full.Y - BottomRadius, full.Width, full.Height + BottomRadius), BottomRadius), scale);
            CombineRgn(region, region, round, RgnAnd);
            DeleteObject(round);
        }
        foreach (var hole in holes)
        {
            var cut = Region(hole, scale);
            CombineRgn(region, region, cut, RgnDiff);
            DeleteObject(cut);
        }
        // Si Windows la acepta, la región pasa a ser suya; si no, se libera acá.
        if (SetWindowRgn(_holder, region, true) == 0) DeleteObject(region);
    }

    readonly List<OverlayRim> _rims = [];
    readonly HashSet<Visual> _painted = [];
    /// <summary>Windows no dejó crear el contorno: quedan las curvas del recorte, sin suavizar.</summary>
    static bool _noRims;

    /// <summary>Si esa superficie lleva su contorno suavizado encima de la página: tiene curvas y un color liso.</summary>
    static bool HasRim(OverlayShape shape, double scale) => !_noRims && shape.Paint is not null && shape.Radius * scale > OverlayRim.Inset;

    /// <summary>Un contorno suave por cada superficie con curvas, al día con su lugar y sus colores.</summary>
    void Smooth(IReadOnlyList<OverlayShape> holes, double scale)
    {
        var smooth = holes.Where(h => HasRim(h, scale)).ToList();
        while (_rims.Count > smooth.Count)
        {
            _rims[^1].Dispose();
            _rims.RemoveAt(_rims.Count - 1);
        }
        for (var i = 0; i < smooth.Count; i++)
        {
            if (i == _rims.Count)
            {
                try { _rims.Add(new OverlayRim(_holder)); }
                catch (Win32Exception ex)
                {
                    ErrorLog.Write(ex);
                    _noRims = true;
                    Smooth([], scale);
                    return;
                }
            }
            var (shape, paint) = (smooth[i], smooth[i].Paint!.Value);
            var line = paint.Thickness > 0 ? Math.Max(1, Math.Round(paint.Thickness * scale)) : 0;
            _rims[i].Show(Pixels(shape.Area, scale), shape.Radius * scale, line, paint.Fill, paint.Line);
        }
        var sources = smooth.Select(s => s.Source!).ToHashSet();
        foreach (var gone in _painted.Except(sources).ToList())
        {
            gone.PropertyChanged -= OnPainted;
            _painted.Remove(gone);
        }
        foreach (var source in sources) if (_painted.Add(source)) source.PropertyChanged += OnPainted;
    }

    /// <summary>La superficie cambió de color (el foco, el tema): su contorno también.</summary>
    void OnPainted(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property.Name is nameof(Border.Background) or nameof(Border.BorderBrush) or nameof(Border.BorderThickness) or nameof(Border.CornerRadius)) Refit();
    }

    static PixelRect Pixels(Rect r, double scale)
    {
        int Px(double value) => (int)Math.Round(value * scale);
        return new PixelRect(new PixelPoint(Px(r.X), Px(r.Y)), new PixelPoint(Px(r.Right), Px(r.Bottom)));
    }

    static IntPtr Region(Rect r, double scale) => CreateRectRgn(
        (int)Math.Floor(r.X * scale), (int)Math.Floor(r.Y * scale), (int)Math.Ceiling(r.Right * scale), (int)Math.Ceiling(r.Bottom * scale));

    /// <summary>
    /// El hueco de una superficie, con sus esquinas. Avalonia la dibuja en píxeles enteros: se redondea al más cercano, sin
    /// margen. CreateRoundRectRgn no cuenta la última fila ni la última columna, y pide el ancho de la esquina (dos radios).
    /// </summary>
    static IntPtr Region(OverlayShape shape, double scale)
    {
        // Con el contorno suavizado aparte, el hueco empieza más adentro: sus dientes quedan debajo de él.
        var inset = HasRim(shape, scale) ? OverlayRim.Inset : 0;
        var (r, corner) = (Pixels(shape.Area, scale), (int)Math.Round(shape.Radius * 2 * scale) - 2 * inset);
        var (left, top, right, bottom) = (r.X + inset, r.Y + inset, r.Right - inset, r.Bottom - inset);
        return corner < 2 ? CreateRectRgn(left, top, right, bottom)
            : CreateRoundRectRgn(left, top, right + 1, bottom + 1, corner, corner);
    }

    static System.Drawing.Color Drawing(Color c) => System.Drawing.Color.FromArgb(255, c.R, c.G, c.B);

    const int RgnAnd = 1, RgnDiff = 4;

    [StructLayout(LayoutKind.Sequential)]
    struct Native32Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Native32Rect rect);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr destination, IntPtr first, IntPtr second, int mode);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
}
