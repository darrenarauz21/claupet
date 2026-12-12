namespace Claupet;

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

/// <summary>
/// La vista web del Navegador: NativeWebView de Avalonia, con el motor de cada sistema (WebView2 en Windows, WKWebView en
/// macOS, WPE o WebKitGTK en Linux). Se crea con la primera página y sigue viva mientras la Console esté abierta (al
/// cambiar de sección solo se oculta). Su perfil va en la carpeta de datos de Claupet, en «Navegador», aparte del de Canvas.
///
/// Lo que flota encima (menús, avisos, preguntas, la búsqueda): Avalonia no dibuja sobre una ventana nativa. En Windows la
/// vista se recorta con una región y deja ver lo de encima (como Canvas); en macOS y con WebKitGTK se oculta mientras algo
/// la tapa; con WPE Avalonia dibuja la página y no hace falta nada.
/// </summary>
sealed partial class BrowserPane
{
    NativeWebView? _web;
    /// <summary>Lo de WebView2 (Windows): permisos, descargas, título, herramientas de desarrollo.</summary>
    BrowserWebView2? _webView2;
    /// <summary>La ventana nativa de la página (Windows), la que se recorta.</summary>
    IntPtr _window;
    /// <summary>WPE: Avalonia dibuja la página, así que nada la tapa.</summary>
    bool _offscreen;
    /// <summary>macOS y WebKitGTK: algo flota sobre la página y está oculta.</summary>
    bool _covered;
    /// <summary>
    /// La región que está puesta (Windows): sus huecos y lo que se ve (relativos a la página), la escala y el tamaño de la
    /// ventana nativa con que se hizo. Si cambia cualquiera (otro monitor, otra escala de Windows), se vuelve a recortar.
    /// </summary>
    (List<Rect> Holes, Rect? Visible, double Scale, PixelSize Size)? _cut;
    bool _fitQueued;
    /// <summary>
    /// El archivo que pidió la persona (en la barra, en la página recordada, en Reintentar): el único file:// que se abre sin
    /// que la página de antes sea un archivo, y el único que puede ser de otro equipo.
    /// </summary>
    Uri? _askedFile;
    /// <summary>Lo recordado espera un momento antes de guardarse (una app que cambia de ruta seguido no escribe cada vez).</summary>
    DispatcherTimer? _saveSoon;
    /// <summary>Sube con cada página que pide Claupet: lo que llega de una anterior (la prueba del puerto) se descarta.</summary>
    int _ticket;
    /// <summary>Se apretó Detener: la carga que termina sin éxito no es un error.</summary>
    bool _stopped;
    /// <summary>Fuera de Windows (sin eventos de título ni de dirección): la página se relee cada tanto mientras se ve.</summary>
    DispatcherTimer? _poll;
    /// <summary>Si el sistema tiene motor (se mira con la primera página).</summary>
    bool? _engineReady;

    /// <summary>
    /// Cuánto se espera a saber si algo escucha en un puerto local. En Windows, un puerto cerrado de localhost tarda en
    /// rechazar (reintenta), uno abierto responde enseguida.
    /// </summary>
    static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(4);

    bool CanGoBack => _web?.CanGoBack ?? false;
    bool CanGoForward => _web?.CanGoForward ?? false;
    bool CanOpenDevTools => OperatingSystem.IsWindows() && _webView2 is not null;

    /// <summary>
    /// Abre una dirección. Si es local y nada escucha en su puerto, lo dice sin cargarla (así se sabe en los tres sistemas,
    /// también donde el motor no avisa que falló).
    /// </summary>
    async void Navigate(Uri address)
    {
        try
        {
            var ticket = ++_ticket;
            _requested = address;
            if (_noticeShown is { Open: null }) ShowNotice(null);
            if (!_address.IsFocused) _address.Text = address.ToString();
            if (!EngineReady())
            {
                SetLoading(false);
                SetView(View.NoEngine);
                return;
            }
            var target = BrowserAddress.ForLoading(address);
            if (BrowserAddress.IsLocal(target.AbsoluteUri))
            {
                SetLoading(true);
                var listens = await BrowserAddress.ListensAsync(target, ProbeTimeout);
                if (ticket != _ticket) return;
                if (listens == false)
                {
                    ShowError(BrowserFailure.NoServer);
                    return;
                }
            }
            var web = EnsureView();
            _stopped = false;
            _askedFile = target.IsFile ? target : null;
            if (_view != View.Page)
            {
                _title = "";
                SetView(View.Page);
            }
            SetLoading(true);
            web.Navigate(target);
            // Si el motor nunca dice que terminó, la línea de carga no queda para siempre.
            DispatcherTimer.RunOnce(() => { if (ticket == _ticket && _loading) SetLoading(false); }, TimeSpan.FromSeconds(45));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write(ex);
            ShowError(BrowserFailure.Other);
        }
    }

    void SetLoading(bool on)
    {
        _loading = on;
        UpdateBar();
    }

    void ShowError(BrowserFailure failure)
    {
        _failure = failure;
        _loading = false;
        SetView(View.Error);
    }

    void Retry()
    {
        if (_requested is { } again) Navigate(again);
    }

    void Reload()
    {
        if (_view == View.Error)
        {
            Retry();
            return;
        }
        _stopped = false;
        _web?.Refresh();
    }

    void Stop()
    {
        _stopped = true;
        _web?.Stop();
        SetLoading(false);
    }

    void Back() => _web?.GoBack();

    void Forward() => _web?.GoForward();

    /// <summary>
    /// La dirección que se puede llevar al navegador del sistema: solo http y https (un file:// abierto con el sistema
    /// ejecutaría el archivo).
    /// </summary>
    Uri? Outside => (_view == View.Error ? _requested : _page ?? _requested) is { Scheme: "http" or "https" } at ? at : null;

    void OpenOutside()
    {
        if (Outside is { } at) Shell.Open(at.AbsoluteUri);
    }

    void OpenDevTools()
    {
        if (OperatingSystem.IsWindows()) _webView2?.OpenDevTools();
    }

    /// <summary>
    /// Recuerda la página en su proyecto (y como la última sin proyecto): solo las de este equipo, sin ?consulta ni
    /// #fragmento (BrowserAddress.ToRemember). Se guarda un momento después, una vez por tanda.
    /// </summary>
    void Remember(Uri at)
    {
        if (BrowserAddress.ToRemember(at) is not { } address) return;
        var changed = _settings.RememberPage(_project, address);
        if (_project is not null) changed |= _settings.RememberPage(null, address);
        if (!changed) return;
        if (_saveSoon is null)
        {
            _saveSoon = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _saveSoon.Tick += (_, _) =>
            {
                _saveSoon?.Stop();
                _settings.Save();
            };
        }
        _saveSoon.Stop();
        _saveSoon.Start();
    }

    /// <summary>Al cerrar la Console: lo recordado que esperaba se guarda ya, y la vista se suelta (y con ella el motor).</summary>
    public void Shutdown()
    {
        if (_saveSoon is { IsEnabled: true } pending)
        {
            pending.Stop();
            _settings.Save();
        }
        DropView();
    }

    // ── El motor ────────────────────────────────────────────────────────────────────────────

    bool EngineReady()
    {
        if (_engineReady is null) (_engineReady, _engineDetail) = ProbeEngine();
        return _engineReady == true;
    }

    /// <summary>Si hay motor: WebView2 en Windows; WPE WebKit o WebKitGTK en Linux; WKWebView en macOS.</summary>
    static (bool Ready, string? Detail) ProbeEngine()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return Of(WebViewAdapterInfo.GetAdapterInfo(WebViewAdapterType.WebView2));
            if (OperatingSystem.IsMacOS()) return Of(WebViewAdapterInfo.GetAdapterInfo(WebViewAdapterType.WkWebView));
            if (OperatingSystem.IsLinux())
            {
                var wpe = WebViewAdapterInfo.GetAdapterInfo(WebViewAdapterType.WpeWebKit);
                if (wpe.IsInstalled) return (true, null);
                var gtk = WebViewAdapterInfo.GetAdapterInfo(WebViewAdapterType.WebKitGtk);
                return gtk.IsInstalled ? (true, null) : (false, gtk.UnavailableReason ?? wpe.UnavailableReason);
            }
            return (false, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write(ex);
            return (false, ex.Message);
        }

        static (bool, string?) Of(DetailedWebViewAdapterInfo info) => (info.IsInstalled, info.IsInstalled ? null : info.UnavailableReason);
    }

    NativeWebView EnsureView()
    {
        if (_web is { } existing) return existing;
        var web = new NativeWebView { Background = _ink.Surface };
        // En Windows solo WebView2: el de antes (EdgeHTML) ya no se mantiene ni trae herramientas de desarrollo.
        if (OperatingSystem.IsWindows()) web.AdapterPreference = [WebViewAdapterType.WebView2];
        web.EnvironmentRequested += OnEnvironment;
        web.NavigationStarted += OnStarted;
        web.NavigationCompleted += OnCompleted;
        web.NewWindowRequested += OnNewWindow;
        web.ProcessTerminated += OnTerminated;
        web.AdapterCreated += OnAdapterCreated;
        web.AdapterDestroyed += OnAdapterDestroyed;
        web.PropertyChanged += OnWebProperty;
        _web = web;
        // En su marco (BrowserPane.Viewport.cs): ocupa el panel o, con un tamaño de pantalla, mide eso y va centrada.
        _scaler.Child = web;
        ApplyViewport();
        ApplyVisibility();
        if (!OperatingSystem.IsWindows())
        {
            _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _poll.Tick += (_, _) => { if (IsEffectivelyVisible && _view == View.Page && !_loading) ReadPage(); };
            _poll.Start();
        }
        return web;
    }

    /// <summary>
    /// Antes de llevar la pestaña a otra ventana: su vista web no se destruye al salir de la de antes, espera a la nueva y
    /// sigue con su página (BeginReparentingAsync; al soltar lo que devuelve, queda en su lugar nuevo o, si no llegó a
    /// ninguno, se destruye). null si no tiene vista o ya está esperando. Con WPE (Linux), que no lo permite, la vista se
    /// vuelve a crear y abre la última dirección que cargó.
    /// </summary>
    public IAsyncDisposable? HoldPage()
    {
        if (_web is not { } web) return null;
        try { return web.BeginReparentingAsync(); }
        catch (InvalidOperationException) { return null; } // ya estaba cambiando de lugar
    }

    /// <summary>Suelta la vista (sin motor, o el proceso de la página murió): la próxima página crea otra.</summary>
    void DropView()
    {
        _poll?.Stop();
        _poll = null;
        if (_web is not { } web) return;
        web.EnvironmentRequested -= OnEnvironment;
        web.NavigationStarted -= OnStarted;
        web.NavigationCompleted -= OnCompleted;
        web.NewWindowRequested -= OnNewWindow;
        web.ProcessTerminated -= OnTerminated;
        web.AdapterCreated -= OnAdapterCreated;
        web.AdapterDestroyed -= OnAdapterDestroyed;
        web.PropertyChanged -= OnWebProperty;
        _capture.Detach();
        DetachZoom();
        if (OperatingSystem.IsWindows()) _webView2?.Detach();
        _scaler.Child = null;
        _web = null;
        _webView2 = null;
        _window = IntPtr.Zero;
        _cut = null;
        _covered = _offscreen = false;
    }

    /// <summary>
    /// El perfil propio (en la carpeta de datos de Claupet, aparte del de Canvas), en el idioma de Claupet y con las
    /// herramientas de desarrollo encendidas (en macOS y Linux: clic derecho › Inspeccionar elemento).
    /// </summary>
    void OnEnvironment(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        e.EnableDevTools = true;
        var folder = DataFolder.In("Navegador");
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
        switch (e)
        {
            case WindowsWebView2EnvironmentRequestedEventArgs windows:
                windows.UserDataFolder = folder;
                windows.Language = L.Language;
                break;
            case LinuxWpeWebViewEnvironmentRequestedEventArgs wpe:
                wpe.DataDirectory = Path.Combine(folder, "datos");
                wpe.CacheDirectory = Path.Combine(folder, "cache");
                break;
            case GtkWebViewEnvironmentRequestedEventArgs gtk:
                gtk.BaseDataDirectory = Path.Combine(folder, "datos");
                gtk.BaseCacheDirectory = Path.Combine(folder, "cache");
                break;
        }
    }

    /// <summary>
    /// Empieza a cargar una página. Solo web y archivos: otro esquema (mailto:, el de una app) se cancela sin abrir nada
    /// (una página podría abrir el correo una y otra vez). Un archivo, solo si lo pidió la persona o si la página de antes
    /// ya es un archivo de este equipo (MayOpenFile).
    /// </summary>
    void OnStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        if (e.Request is { } url && url.Scheme is not ("http" or "https" or "file" or "about" or "data" or "blob"))
        {
            e.Cancel = true;
            return;
        }
        if (e.Request is { IsFile: true } file)
        {
            if (!MayOpenFile(file))
            {
                e.Cancel = true;
                return;
            }
            _askedFile = null;
        }
        _stopped = false;
        if (e.Request is { Scheme: "http" or "https" or "file" } asked)
        {
            // Otra página: su consola empieza de cero (recargar la misma, solo si no se pidió conservarla).
            _capture.Navigating(_page, asked);
            _requested = asked;
        }
        SetLoading(true);
    }

    /// <summary>Si se puede cargar ese file:// (BrowserAddress.MayOpenFile), con lo que pidió la persona y la página de ahora.</summary>
    bool MayOpenFile(Uri file) => BrowserAddress.MayOpenFile(file, _askedFile, _page);

    /// <summary>Terminó de cargar. Con WebView2 manda lo suyo (BrowserWebView2.Completed), que sabe por qué falló.</summary>
    void OnCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        SetLoading(false);
        if (_webView2 is not null) return;
        var at = e.Request ?? _requested;
        if (!e.IsSuccess && !_stopped)
        {
            Failed(at);
            return;
        }
        Committed(at);
    }

    void Finished(BrowserFailure? failure, Uri? at)
    {
        SetLoading(false);
        if (failure is { } why && !_stopped)
        {
            if (at is { Scheme: "http" or "https" or "file" }) _requested = at;
            ShowError(why);
            return;
        }
        Committed(at ?? _web?.Source);
    }

    /// <summary>La página quedó: se ve, se recuerda en su proyecto y se lee su título.</summary>
    void Committed(Uri? at)
    {
        if (at is not { Scheme: "http" or "https" or "file" })
        {
            UpdateBar();
            return;
        }
        _page = at;
        if (_view != View.Page) SetView(View.Page);
        Remember(at);
        ReadPage();
        UpdateBar();
        // Fuera de Windows, el script de la consola (si no se pudo poner desde el principio, desde ahora) y, con un tamaño
        // de pantalla, se mide lo que ve la página.
        _capture.Loaded();
        MeasureSoon();
    }

    /// <summary>Fuera de Windows no se sabe por qué falló: si era local y nada escucha, eso; si no, que no cargó.</summary>
    async void Failed(Uri? at)
    {
        var ticket = _ticket;
        var failure = BrowserFailure.Other;
        if (at is not null && BrowserAddress.IsLocal(at.AbsoluteUri) && await BrowserAddress.ListensAsync(at, ProbeTimeout) == false)
            failure = BrowserFailure.NoServer;
        if (ticket != _ticket) return;
        if (at is not null) _requested = at;
        ShowError(failure);
    }

    /// <summary>
    /// Una ventana nueva (un enlace con target=_blank, window.open): una dirección web va a otra pestaña (NewWindow) o, sin
    /// panel, aquí mismo. Un archivo, aquí mismo y con la misma regla que al navegar (MayOpenFile); lo demás no se abre.
    /// </summary>
    void OnNewWindow(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (e.Request is not { } url) return;
        if (url.Scheme is "http" or "https" && NewWindow is { } open)
            Dispatcher.UIThread.Post(() => open(url));
        else if (url.Scheme is "http" or "https" || (url.IsFile && MayOpenFile(url)))
            Dispatcher.UIThread.Post(() => _web?.Navigate(url));
    }

    /// <summary>El proceso de la página se cerró: se dice y Reintentar crea otra vista.</summary>
    void OnTerminated(object? sender, WebViewProcessTerminatedEventArgs e)
    {
        _requested = _page ?? _requested;
        Dispatcher.UIThread.Post(() =>
        {
            DropView();
            ShowError(BrowserFailure.Closed);
        });
    }

    /// <summary>
    /// La vista tiene motor: lo de WebView2 (Windows), el zoom para los tamaños de pantalla y la lectura de su consola, que
    /// empieza antes de la primera página.
    /// </summary>
    void OnAdapterCreated(object? sender, WebViewAdapterEventArgs e)
    {
        _offscreen = _web?.AdapterInfo?.Type is WebViewAdapterType.WpeWebKit or WebViewAdapterType.Headless;
        var handle = e.TryGetPlatformHandle();
        if (OperatingSystem.IsWindows()) AttachWebView2(handle);
        AttachZoom(handle);
        if (_web is { } web) _capture.Attach(web, handle, _webView2);
        QueueFit();
        UpdateBar();
        if (_drawerOpen) RenderDrawer();
    }

    /// <summary>La vista se destruye: se sueltan los manejadores de WebView2 (antes de que cierre), su consola y su ventana.</summary>
    void OnAdapterDestroyed(object? sender, WebViewAdapterEventArgs e)
    {
        _capture.Detach();
        DetachZoom();
        if (OperatingSystem.IsWindows()) _webView2?.Detach();
        _webView2 = null;
        _window = IntPtr.Zero;
        _cut = null;
    }

    [SupportedOSPlatform("windows")]
    void AttachWebView2(IPlatformHandle? handle)
    {
        _webView2?.Detach();
        var web = BrowserWebView2.Attach(handle);
        _webView2 = web;
        _window = web?.Window ?? (handle?.HandleDescriptor == "HWND" ? handle.Handle : IntPtr.Zero);
        _cut = null;
        if (web is null) return;
        web.TitleChanged += title =>
        {
            _title = title;
            ShowDisplay();
        };
        // Una ruta nueva de una página de una sola página (React, Vue…) también cambia la dirección.
        web.SourceChanged += source =>
        {
            if (_view != View.Page || source.Scheme is not ("http" or "https" or "file")) return;
            _page = source;
            Remember(source);
            UpdateBar();
        };
        web.HistoryChanged += UpdateBar;
        // Solo una dirección web se ofrece al navegador del sistema (no data: ni blob:, que solo existen dentro de la página).
        web.DownloadBlocked += (from, name) => ShowNotice(from.Scheme is "http" or "https"
            ? (L.T("La página quiso descargar «{0}». El Navegador no descarga archivos: puede bajarlo con su navegador.", name), false, from)
            : (L.T("La página quiso descargar «{0}». El Navegador no descarga archivos.", name), false, null));
        web.Completed += Finished;
    }

    /// <summary>El motor dijo que no puede (no está instalado o no arrancó): se dice qué instalar.</summary>
    void OnWebProperty(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != NativeWebView.AdapterInfoProperty) return;
        if (_web?.AdapterInfo is not DetailedWebViewAdapterInfo info || (info.IsSupported && info.IsInstalled && info.UnavailableReason is null)) return;
        _engineReady = false;
        _engineDetail = info.UnavailableReason;
        Dispatcher.UIThread.Post(() =>
        {
            DropView();
            SetLoading(false);
            SetView(View.NoEngine);
        });
    }

    /// <summary>Lo que se muestra del título de una página, como mucho (una página puede ponerse uno enorme).</summary>
    const int TitleMax = 300;

    /// <summary>
    /// El título que tiene la página ahora. En Windows llega por su evento; en los demás, con un script, que corre dentro de
    /// la página: por eso de él sale solo el título, nunca la dirección (la página podría falsear location). La dirección
    /// es la que dice el motor (Source).
    /// </summary>
    async void ReadPage()
    {
        if (_web is not { } web) return;
        if (OperatingSystem.IsWindows() && _webView2 is { } windows)
        {
            _title = Cut(windows.Title);
            ShowDisplay();
            return;
        }
        try
        {
            var values = BrowserAddress.ScriptValues(await web.InvokeScript("JSON.stringify([document.title])"));
            if (web != _web) return;
            if (values is [var title, ..]) _title = Cut(title);
            if (web.Source is { Scheme: "http" or "https" or "file" } at && at != _page)
            {
                _page = at;
                Remember(at);
            }
            UpdateBar();
        }
        // La página todavía no deja leerla (está cargando o cambió): se lee en la próxima vuelta.
        catch (Exception ex) when (ex is not OutOfMemoryException) { }

        static string Cut(string title) => title.Length > TitleMax ? title[..TitleMax] : title;
    }

    void ApplyVisibility()
    {
        if (_web is { } web) web.IsVisible = _view == View.Page && !_covered;
        _state.IsVisible = _view != View.Page;
    }

    // ── Lo que flota encima ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Después del acomodo: vuelve a mirar qué flota sobre la página (una vez por vuelta, aunque se pida muchas). Con la
    /// página oculta (otra sección, un error) no se mira nada: se vuelve a mirar al mostrarla (SetView, IsVisible).
    /// </summary>
    void QueueFit()
    {
        if (_fitQueued || _web is null || _view != View.Page || !IsEffectivelyVisible) return;
        _fitQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _fitQueued = false;
            Fit();
        }, DispatcherPriority.Background);
    }

    void Fit()
    {
        if (_web is not { } web || TopLevel.GetTopLevel(this) is not { } top) return;
        var shown = _view == View.Page && IsEffectivelyVisible;
        var (holes, visible) = shown ? Covers(top, web) : (new List<Rect>(), (Rect?)null);
        if (OperatingSystem.IsWindows())
        {
            if (_window == IntPtr.Zero) return;
            var scale = top.RenderScaling;
            var size = NativeRegion.SizeOf(_window);
            // Con un tamaño de pantalla, el zoom sale de lo que mide de verdad la ventana de la página.
            if (shown) RefineZoom(size, scale);
            if (_cut is { } last && last.Scale == scale && last.Size == size && last.Visible == visible && last.Holes.SequenceEqual(holes)) return;
            _cut = (holes, visible, scale, size);
            NativeRegion.Cut(_window, visible, holes, scale);
            return;
        }
        if (_offscreen) return;
        var covered = holes.Count > 0;
        if (covered == _covered) return;
        _covered = covered;
        ApplyVisibility();
    }

    /// <summary>
    /// Lo que flota sobre la página, relativo a la vista (que con un tamaño de pantalla es más chica que el área y va
    /// centrada): lo de la capa de arriba de la ventana (las listas, los menús) y lo que se suma a la ventana encima de todo
    /// (una pregunta, la búsqueda, los avisos de Canvas). Se mide donde queda después del acomodo (sin su animación de
    /// entrada), con un margen de 2. Lo vacío no cuenta: la búsqueda cerrada está oculta y los avisos de Canvas sin avisos
    /// no tienen alto (ni hijos). Visible: la parte de la vista que se ve dentro del área cuando no cabe y se desplaza
    /// (null: se ve entera).
    /// </summary>
    (List<Rect> Holes, Rect? Visible) Covers(TopLevel top, Control web)
    {
        var found = new List<Rect>();
        if (web.TransformToVisual(top) is not { } toTop) return (found, null);
        var area = new Rect(web.Bounds.Size).TransformToAABB(toTop);
        Rect? visible = null;
        if (_stage.TransformToVisual(top) is { } stageToTop)
        {
            var seen = new Rect(_stage.Bounds.Size).TransformToAABB(stageToTop);
            if (!seen.Contains(area.Deflate(0.5)))
            {
                var inside = seen.Intersect(area);
                visible = inside.Width > 0 && inside.Height > 0
                    ? new Rect(inside.X - area.X, inside.Y - area.Y, inside.Width, inside.Height)
                    : new Rect(0, 0, 0, 0);
            }
        }
        void Add(Control cover)
        {
            if (!cover.IsEffectivelyVisible || cover.Bounds.Width <= 0 || cover.Bounds.Height <= 0) return;
            if (cover is Panel panel && !panel.Children.Any(c => c.IsVisible)) return;
            if (cover.GetVisualParent() is not { } parent || parent.TransformToVisual(top) is not { } toParent) return;
            var hit = cover.Bounds.TransformToAABB(toParent).Inflate(2).Intersect(area);
            if (hit.Width <= 0 || hit.Height <= 0) return;
            var x = Math.Floor(hit.X - area.X);
            var y = Math.Floor(hit.Y - area.Y);
            found.Add(new Rect(x, y, Math.Ceiling(hit.Right - area.X) - x, Math.Ceiling(hit.Bottom - area.Y) - y));
        }
        if (OverlayLayer.GetOverlayLayer(this) is { } overlay)
            foreach (var child in overlay.Children) Add(child);
        if (Ui.Host(this) is { } host)
            foreach (var child in host.Children)
                if (!child.IsVisualAncestorOf(this)) Add(child);
        // Windows, con la vista que no cabe ni achicada: las barras del área van encima de la página (si no, no se podría
        // desplazar: la rueda sobre la página la mueve a ella).
        if (OperatingSystem.IsWindows() && _overflow)
            foreach (var bar in _stage.GetVisualDescendants().OfType<ScrollBar>()) Add(bar);
        return (found, visible);
    }

    /// <summary>
    /// La región de Windows de la ventana de la página: deja ver lo que flota encima (la ventana nativa no se dibuja ahí) y,
    /// si la vista no cabe y se desplaza, solo deja ver lo que cae dentro del área.
    /// </summary>
    [SupportedOSPlatform("windows")]
    static class NativeRegion
    {
        public static void Cut(IntPtr window, Rect? visible, IReadOnlyList<Rect> holes, double scale)
        {
            if (visible is null && holes.Count == 0)
            {
                SetWindowRgn(window, IntPtr.Zero, true);
                return;
            }
            // Lo que se ve (hacia adentro, para no pasarse ni un píxel) o todo (más grande que cualquier pantalla), menos los huecos.
            var region = visible is { } seen
                ? CreateRectRgn((int)Math.Ceiling(seen.X * scale), (int)Math.Ceiling(seen.Y * scale), (int)Math.Floor(seen.Right * scale), (int)Math.Floor(seen.Bottom * scale))
                : CreateRectRgn(0, 0, 0x7FFF, 0x7FFF);
            foreach (var hole in holes)
            {
                var cut = CreateRectRgn((int)Math.Floor(hole.X * scale), (int)Math.Floor(hole.Y * scale),
                    (int)Math.Ceiling(hole.Right * scale), (int)Math.Ceiling(hole.Bottom * scale));
                CombineRgn(region, region, cut, RgnDiff);
                DeleteObject(cut);
            }
            // Si Windows la acepta, la región pasa a ser suya; si no, se libera aquí.
            if (SetWindowRgn(window, region, true) == 0) DeleteObject(region);
        }

        /// <summary>El tamaño de la ventana nativa, en píxeles (cambia con la escala de Windows o al pasar a otro monitor).</summary>
        public static PixelSize SizeOf(IntPtr window) =>
            GetClientRect(window, out var rect) ? new PixelSize(rect.Right - rect.Left, rect.Bottom - rect.Top) : default;

        const int RgnDiff = 4;

        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out NativeRect rect);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr destination, IntPtr first, IntPtr second, int mode);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
    }
}
