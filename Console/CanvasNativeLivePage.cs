namespace Claupet;

using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

/// <summary>
/// Una página viva de Claupet Canvas con NativeWebView de Avalonia: WKWebView en macOS y WPE WebKit o WebKitGTK en Linux
/// (en Windows, con CLAUPET_CANVAS_ENGINE=native, sobre WebView2, para probarla). Hace lo mismo que CanvasLivePage con lo
/// que da el control: la página se sirve desde el servidor local (CanvasPageServer), no desde file://, con el puente que
/// imita chrome.webview (CanvasBridge) y una clave propia, así lo que manda otra página no se lee. Solo carga su página:
/// un enlace va al navegador del sistema y lo demás se bloquea (CanvasBridge.Navigate). Las que llenan su lugar con un
/// host (la pizarra, la mesa) no salen a internet: su página lleva una política de contenido que solo deja su origen.
/// La página se carga cada vez que el control tiene motor (AdapterCreated): si la vista nativa se rehace, vuelve sola.
/// La vista nativa no se recorta como la de Windows: si lo que flota encima toca solo su franja de abajo (la caja para
/// pedir), se acorta hasta ahí; si toca otra parte (un menú), se esconde mientras tanto.
/// </summary>
sealed class CanvasNativeLivePage : Border, ICanvasLivePage
{
    const double Shortest = 60, Tallest = 2400;

    /// <summary>Lo menos que se deja ver al acortarla por lo que flota abajo; si queda menos, se esconde.</summary>
    const double LeastShown = 80;

    /// <summary>La variable que pide este motor también en Windows (para probarlo allí).</summary>
    public const string EngineVariable = "CLAUPET_CANVAS_ENGINE";

    static (bool Ready, string? Detail)? _probe;

    /// <summary>Las copias de las páginas abiertas en esta Console (las que el barrido no toca) y si ya se barrió.</summary>
    static readonly HashSet<string> InUse = new(StringComparer.OrdinalIgnoreCase);
    static bool _swept;

    readonly string _key = CanvasBridge.NewKey();
    readonly Func<IEnumerable<Control>> _above;
    readonly bool _watchReady, _sameOrigin;
    readonly List<string> _pending = [];
    NativeWebView? _web;
    Uri? _page;
    string? _copy;
    Color _background;
    bool _ready, _adapter, _covered, _fitQueued, _started, _failed;
    double _inset;
    int _loads, _generation;
    Rect _viewport;
    bool _hasViewport;
    bool _growOnly;
    /// <summary>Lo que se le manda a la página va en orden, uno detrás de otro.</summary>
    Task _sending = Task.CompletedTask;

    /// <summary>El radio de sus esquinas de abajo (0: rectas).</summary>
    public double BottomRadius { get; set; }

    /// <summary>La clave de esta página (las pruebas la usan para hablar como ella).</summary>
    internal string Key => _key;

    public event Action<double>? Wheel;
    public event Action? Failed;
    public event Action? PageFailed;
    public event Action<JsonElement>? Message;

    public string Html { get; private set; }
    public Control View => this;
    public string File { get; }
    public bool Fill { get; }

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

    /// <param name="host">Con host (la pizarra, la mesa): la página solo puede pedir a su propio origen.</param>
    public CanvasNativeLivePage(string file, string html, double height, Color background, Func<IEnumerable<Control>> above, bool fill = false,
        string? host = null, bool watchReady = false)
    {
        File = file;
        Html = html;
        Fill = fill;
        _watchReady = fill && watchReady;
        _sameOrigin = host is not null;
        _background = background;
        _above = above;
        if (!fill) Height = Math.Clamp(height, Shortest, Tallest);
        Background = new SolidColorBrush(background);
        EffectiveViewportChanged += (_, e) =>
        {
            _viewport = e.EffectiveViewport;
            _hasViewport = true;
            Refit();
        };
        SizeChanged += (_, _) => Refit();
    }

    // ── Si se puede en este equipo ──────────────────────────────────────────────────────

    /// <summary>Si este motor es el de este equipo: macOS y Linux, o Windows si se pidió con CLAUPET_CANVAS_ENGINE=native.</summary>
    public static bool Chosen => !OperatingSystem.IsWindows()
        || string.Equals(Environment.GetEnvironmentVariable(EngineVariable), "native", StringComparison.OrdinalIgnoreCase);

    /// <summary>Si está el motor web del sistema: WKWebView (macOS), WPE WebKit o WebKitGTK (Linux), WebView2 (Windows).</summary>
    public static bool Available => (_probe ??= Probe()).Ready;

    public static LiveIssue Issue => Available ? LiveIssue.None : LiveIssue.NoEngine;

    public static void Recheck() => _probe = null;

    static (bool Ready, string? Detail) Probe()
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

    // ── La vista ────────────────────────────────────────────────────────────────────────

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_started || _failed) return;
        _started = true;
        Dispatcher.UIThread.Post(Start, DispatcherPriority.Background);
    }

    /// <summary>Crea la vista una vez; la página se carga cuando el control tiene motor (y otra vez si lo rehace).</summary>
    void Start()
    {
        if (TopLevel.GetTopLevel(this) is null)
        {
            _started = false; // se separó antes de arrancar: arranca al volver
            return;
        }
        try
        {
            _page = Write();
            var web = new NativeWebView { Background = new SolidColorBrush(_background) };
            if (OperatingSystem.IsWindows()) web.AdapterPreference = [WebViewAdapterType.WebView2];
            web.EnvironmentRequested += OnEnvironment;
            web.NavigationStarted += OnStarted;
            web.NewWindowRequested += OnNewWindow;
            web.WebMessageReceived += OnMessage;
            web.AdapterCreated += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                _adapter = true;
                Load();
            });
            web.AdapterDestroyed += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                _adapter = false;
                _ready = false;
                _generation++; // lo que esperaba a la página de antes ya no cuenta
            });
            web.PropertyChanged += OnWebProperty;
            web.ProcessTerminated += (_, _) => Dispatcher.UIThread.Post(FailPage);
            _web = web;
            Child = web;
            Refit();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write(ex);
            Fail();
        }
    }

    /// <summary>Carga (o vuelve a cargar) su página; con la pizarra o la mesa, espera su «ready».</summary>
    void Load()
    {
        if (_web is not { } web || _page is not { } page || !_adapter) return;
        _ready = false;
        var generation = ++_generation;
        if (_watchReady) WatchReady(generation);
        try { web.Navigate(page); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write(ex);
            FailPage();
        }
    }

    /// <summary>El control dice que no tiene motor (falta WebKit, o no es compatible): se apagan las páginas vivas.</summary>
    void OnWebProperty(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != NativeWebView.AdapterInfoProperty) return;
        if (_web?.AdapterInfo is not DetailedWebViewAdapterInfo info || (info.IsSupported && info.IsInstalled && info.UnavailableReason is null)) return;
        ErrorLog.Write(new InvalidOperationException("Página viva sin motor: " + (info.UnavailableReason ?? "no compatible")));
        _probe = (false, info.UnavailableReason);
        Dispatcher.UIThread.Post(Fail);
    }

    void Fail()
    {
        if (_failed) return;
        _failed = true;
        Failed?.Invoke();
    }

    /// <summary>
    /// La página con el puente (y, con host, su política de contenido), en una copia propia al lado del archivo de siempre:
    /// la clave es de esta página. Devuelve su dirección en el servidor local, con un número de carga (sin caché).
    /// </summary>
    internal Uri Write()
    {
        var folder = System.IO.Path.GetDirectoryName(File)!;
        var path = _copy ??= System.IO.Path.Combine(folder, System.IO.Path.GetFileNameWithoutExtension(File) + ".cpt-" + _key[..8] + ".html");
        var background = _background.A == 255 ? $"#{_background.R:x2}{_background.G:x2}{_background.B:x2}" : null;
        System.IO.File.WriteAllText(path, CanvasBridge.Inject(Html, _key, background, _sameOrigin), new UTF8Encoding(false));
        lock (InUse) InUse.Add(path);
        Sweep(folder);
        return new Uri(CanvasPageServer.Shared.UrlFor(path) + "?v=" + (++_loads));
    }

    /// <summary>Una vez por Console: las copias de páginas de antes (de hace más de una semana) que nadie usa se borran.</summary>
    static void Sweep(string folder)
    {
        lock (InUse)
        {
            if (_swept) return;
            _swept = true;
        }
        try
        {
            foreach (var old in Directory.EnumerateFiles(folder, "*.cpt-*.html"))
            {
                lock (InUse) if (InUse.Contains(old)) continue;
                if (DateTime.UtcNow - System.IO.File.GetLastWriteTimeUtc(old) > TimeSpan.FromDays(7)) System.IO.File.Delete(old);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Su perfil, aparte del del Navegador, en la carpeta de datos; sin herramientas de desarrollo.</summary>
    void OnEnvironment(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        e.EnableDevTools = false;
        var folder = DataFolder.In("CanvasWeb");
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
        switch (e)
        {
            case WindowsWebView2EnvironmentRequestedEventArgs windows:
                windows.UserDataFolder = folder;
                windows.Language = L.Language;
                break;
            case LinuxWpeWebViewEnvironmentRequestedEventArgs wpe:
                wpe.DataDirectory = System.IO.Path.Combine(folder, "datos");
                wpe.CacheDirectory = System.IO.Path.Combine(folder, "cache");
                break;
            case GtkWebViewEnvironmentRequestedEventArgs gtk:
                gtk.BaseDataDirectory = System.IO.Path.Combine(folder, "datos");
                gtk.BaseCacheDirectory = System.IO.Path.Combine(folder, "cache");
                break;
        }
    }

    /// <summary>Solo su página; un enlace (http, https, mailto) va al programa del sistema y lo demás se bloquea.</summary>
    void OnStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        if (_page is null) return;
        switch (CanvasBridge.Navigate(e.Request?.AbsoluteUri, _page))
        {
            case CanvasBridge.Navigation.Page:
                return;
            case CanvasBridge.Navigation.Outside:
                e.Cancel = true;
                Outside(e.Request!);
                return;
            default:
                e.Cancel = true;
                return;
        }
    }

    void OnNewWindow(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (e.Request is { } url && _page is { } page && CanvasBridge.Navigate(url.AbsoluteUri, page) == CanvasBridge.Navigation.Outside) Outside(url);
    }

    static void Outside(Uri target)
    {
        if (target.Scheme is "http" or "https" or "mailto") Dispatcher.UIThread.Post(() => Shell.Open(target.AbsoluteUri));
    }

    // ── Los mensajes ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Lo que manda la página por el puente, con su clave (lo que llega sin ella no se lee). Solo en Windows, donde este
    /// motor se usa únicamente para probarlo (CLAUPET_CANVAS_ENGINE=native), la página ya tiene chrome.webview de
    /// WebView2 y su mensaje llega tal cual por el canal de esa vista.
    /// </summary>
    void OnMessage(object? sender, WebMessageReceivedEventArgs e)
    {
        var root = CanvasBridge.Read(e.Body, _key) ?? (OperatingSystem.IsWindows() ? Plain(e.Body) : null);
        if (root is not { } message) return;
        Dispatcher.UIThread.Post(() => Take(message));
    }

    /// <summary>Un mensaje sin el sobre del puente (el de WebView2): un objeto JSON, o null.</summary>
    static JsonElement? Plain(string? body)
    {
        if (string.IsNullOrEmpty(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 64 });
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch (JsonException) { return null; }
    }

    internal void Take(JsonElement root)
    {
        if (Fill)
        {
            if (!root.TryGetProperty("t", out var t) || t.ValueKind != JsonValueKind.String) return;
            if (t.GetString() == "ready") Flush();
            Message?.Invoke(root);
            return;
        }
        if (root.TryGetProperty("h", out var h) && h.ValueKind == JsonValueKind.Number && h.GetDouble() is var height && double.IsFinite(height))
        {
            var next = Math.Clamp(Math.Ceiling(height) + 2, Shortest, Tallest);
            if (Math.Abs(next - Height) > 1 && !(GrowOnly && next < Height)) Height = next;
        }
        else if (root.TryGetProperty("w", out var w) && w.ValueKind == JsonValueKind.Number && w.GetDouble() is var dy && double.IsFinite(dy))
            Wheel?.Invoke(Math.Clamp(dy, -4000, 4000));
    }

    /// <summary>Le manda un mensaje a la página por el puente (en los tres sistemas); antes de «ready», espera.</summary>
    public void Post(string json)
    {
        if (!_ready || _web is not { } web)
        {
            _pending.Add(json);
            return;
        }
        if (CanvasBridge.HostCall(json) is not { } call) return;
        _sending = Send(_sending, web, call);
    }

    /// <summary>Después del anterior: el orden se conserva aunque el motor responda a su ritmo.</summary>
    static async Task Send(Task before, NativeWebView web, string script)
    {
        try { await before; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        try { await web.InvokeScript(script); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorLog.Write(ex); }
    }

    void Flush()
    {
        _ready = true;
        var pending = _pending.ToList();
        _pending.Clear();
        foreach (var json in pending) Post(json);
    }

    /// <summary>
    /// La que no avisa que está lista a tiempo (la pizarra entera, la mesa) cuenta como que falló, si sigue siendo la misma
    /// carga y la página sigue en pantalla.
    /// </summary>
    void WatchReady(int generation) => DispatcherTimer.RunOnce(() =>
    {
        if (_ready || generation != _generation || _web is null || TopLevel.GetTopLevel(this) is null) return;
        ErrorLog.Write(new TimeoutException($"La página viva no estuvo lista en {CanvasLivePage.ReadyWait.TotalSeconds:0} s: {_page}"));
        FailPage();
    }, CanvasLivePage.ReadyWait);

    internal void FailPage() => PageFailed?.Invoke();

    // ── Lo demás del contrato ───────────────────────────────────────────────────────────

    public void SetBackground(Color color)
    {
        _background = color;
        Background = new SolidColorBrush(color);
        if (_web is { } web) web.Background = new SolidColorBrush(color);
    }

    /// <summary>Vuelve a cargar su página con html (la vista previa del editor, Canvas en vivo); si no arrancó, la carga así.</summary>
    public void Reload(string html)
    {
        Html = html;
        if (_web is null) return;
        try
        {
            _page = Write();
            Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
    }

    public void FocusPage() => _web?.Focus();

    /// <summary>Después del acomodo: lo que flota encima la acorta (si es su franja de abajo) o la esconde.</summary>
    public void Refit()
    {
        if (_fitQueued) return;
        _fitQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _fitQueued = false;
            Fit();
        }, DispatcherPriority.Background);
    }

    void Fit()
    {
        if (_web is not { } web) return;
        var full = new Rect(Bounds.Size);
        var visible = _hasViewport ? full.Intersect(_viewport) : full;
        var (covered, inset) = visible.Width <= 0 || visible.Height <= 0 ? (true, 0.0) : Covers(visible);
        if (covered != _covered)
        {
            _covered = covered;
            web.IsVisible = !covered;
        }
        if (Math.Abs(inset - _inset) > 0.5)
        {
            _inset = inset;
            web.Margin = new Thickness(0, 0, 0, inset);
        }
    }

    /// <summary>
    /// Qué hacer con lo que flota encima: nada; acortarla (inset) si todo lo que la toca llega a su borde de abajo y deja
    /// ver al menos LeastShown; o esconderla.
    /// </summary>
    (bool Covered, double Inset) Covers(Rect visible)
    {
        double? top = null;
        foreach (var cover in _above())
        {
            if (!cover.IsEffectivelyVisible || cover.GetVisualParent() is not { } parent || parent.TransformToVisual(this) is not { } toHere) continue;
            var area = cover.Bounds.TransformToAABB(toHere).Inflate(2).Intersect(visible);
            if (area.Width <= 0 || area.Height <= 0) continue;
            if (area.Bottom < visible.Bottom - 1) return (true, 0); // toca otra parte: se esconde
            top = Math.Min(top ?? area.Top, area.Top);
        }
        if (top is not { } edge) return (false, 0);
        var inset = Bounds.Height - edge;
        return edge - visible.Top >= LeastShown ? (false, inset) : (true, 0);
    }
}
