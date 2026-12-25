namespace Claupet;

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Platform;
using Microsoft.Web.WebView2.Core;

/// <summary>
/// Lo que el Navegador hace con WebView2 en Windows, más allá de lo común a los tres sistemas (NativeWebView): niega los
/// permisos (cámara, micrófono, ubicación, notificaciones…), no descarga nada (avisa y, si es una dirección web, ofrece
/// el navegador del sistema), no abre los protocolos de otras apps, sigue el título, la dirección y el historial de la
/// página, dice por qué no cargó y abre las herramientas de desarrollo. También achica la página para que un tamaño de
/// pantalla quepa en el panel (el ZoomFactor de su controlador) y escucha su consola por el protocolo de las herramientas
/// de desarrollo (ConsoleEvent). Usa el mismo WebView2 de la vista (su CoreWebView2 y su controlador), no otro.
///
/// CreateFromComICoreWebView2 pide su interfaz (QueryInterface), arma su envoltorio de .NET (que suma su referencia) y
/// suelta la de la consulta: lo único que queda es la referencia del envoltorio, que se suelta cuando el recolector lo
/// libera. El controlador (para el zoom) se usa por su tabla de funciones con una referencia propia, que se suelta al
/// destruirse la vista (Detach), junto con los manejadores.
/// </summary>
[SupportedOSPlatform("windows")]
sealed class BrowserWebView2
{
    readonly CoreWebView2 _core;
    readonly EventHandler<CoreWebView2PermissionRequestedEventArgs> _onPermission;
    readonly EventHandler<CoreWebView2DownloadStartingEventArgs> _onDownload;
    readonly EventHandler<CoreWebView2LaunchingExternalUriSchemeEventArgs> _onExternal;
    readonly EventHandler<object> _onTitle, _onHistory;
    readonly EventHandler<CoreWebView2SourceChangedEventArgs> _onSource;
    readonly EventHandler<CoreWebView2NavigationStartingEventArgs> _onStarting;
    readonly EventHandler<CoreWebView2NavigationCompletedEventArgs> _onCompleted;
    /// <summary>Se canceló el protocolo de otra app: WebView2 da esa carga por fallida (ConnectionAborted), y no lo es.</summary>
    bool _externalBlocked;
    /// <summary>El controlador de la vista (el mismo que maneja Avalonia): su zoom y la escala con que dibuja.</summary>
    ControllerPointer? _controller;
    /// <summary>El zoom que pide el Navegador para un tamaño de pantalla; null: el de la persona (Ctrl y la rueda).</summary>
    double? _zoom;
    /// <summary>Los eventos de la consola que se escuchan (Runtime.consoleAPICalled…), para soltarlos al final.</summary>
    readonly List<(CoreWebView2DevToolsProtocolEventReceiver Receiver, EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> Handler)> _devTools = [];
    int _consoleCalls;

    /// <summary>La ventana nativa donde está la página: la que se recorta para que no tape lo que flota encima.</summary>
    public IntPtr Window { get; }

    public event Action<string>? TitleChanged;
    public event Action<Uri>? SourceChanged;
    public event Action? HistoryChanged;
    /// <summary>La página quiso descargar un archivo (la dirección y su nombre): no se descargó.</summary>
    public event Action<Uri, string>? DownloadBlocked;
    /// <summary>
    /// Terminó de cargar: la razón si falló de verdad (no si se detuvo o el servidor respondió con un error) y la dirección
    /// que quedó.
    /// </summary>
    public event Action<BrowserFailure?, Uri?>? Completed;
    /// <summary>Un evento de la consola de la página (su nombre y sus parámetros en JSON), para BrowserConsoleEvents.</summary>
    public event Action<string, string>? ConsoleEvent;

    BrowserWebView2(CoreWebView2 core, IntPtr window, ControllerPointer? controller)
    {
        _core = core;
        Window = window;
        _controller = controller;
        _onPermission = (_, e) =>
        {
            e.State = CoreWebView2PermissionState.Deny;
            e.SavesInProfile = false;
        };
        _onDownload = (_, e) =>
        {
            e.Cancel = true;
            e.Handled = true;
            if (Uri.TryCreate(e.DownloadOperation.Uri, UriKind.Absolute, out var from))
                DownloadBlocked?.Invoke(from, Path.GetFileName(e.ResultFilePath) is { Length: > 0 } name ? name : from.Segments.LastOrDefault() ?? "");
        };
        // mailto:, ms-settings:, el de una app de chat…: una página no abre programas del equipo.
        _onExternal = (_, e) =>
        {
            e.Cancel = true;
            _externalBlocked = true;
        };
        _onTitle = (_, _) => TitleChanged?.Invoke(Title);
        _onSource = (_, _) => { if (Uri.TryCreate(_core.Source, UriKind.Absolute, out var source)) SourceChanged?.Invoke(source); };
        _onHistory = (_, _) => HistoryChanged?.Invoke();
        _onStarting = (_, _) => _externalBlocked = false;
        _onCompleted = (_, e) =>
        {
            var source = Uri.TryCreate(_core.Source, UriKind.Absolute, out var at) ? at : null;
            var local = BrowserAddress.IsLocal(_core.Source);
            var failure = e.IsSuccess || _externalBlocked ? null : Classify(e.WebErrorStatus, e.HttpStatusCode, local);
            _externalBlocked = false;
            // El zoom que pone la app sigue en las páginas que vienen; si algo lo cambió, vuelve al del tamaño de pantalla.
            if (_zoom is { } zoom) ApplyZoom(zoom);
            Completed?.Invoke(failure, source);
        };
        core.PermissionRequested += _onPermission;
        core.DownloadStarting += _onDownload;
        core.LaunchingExternalUriScheme += _onExternal;
        core.DocumentTitleChanged += _onTitle;
        core.SourceChanged += _onSource;
        core.HistoryChanged += _onHistory;
        core.NavigationStarting += _onStarting;
        core.NavigationCompleted += _onCompleted;
    }

    /// <summary>La vista se destruye: se quitan los manejadores (antes de que se cierre) y ya no avisa nada.</summary>
    public void Detach()
    {
        TitleChanged = null;
        SourceChanged = null;
        HistoryChanged = null;
        DownloadBlocked = null;
        Completed = null;
        ConsoleEvent = null;
        _controller?.Dispose();
        _controller = null;
        try
        {
            _core.PermissionRequested -= _onPermission;
            _core.DownloadStarting -= _onDownload;
            _core.LaunchingExternalUriScheme -= _onExternal;
            _core.DocumentTitleChanged -= _onTitle;
            _core.SourceChanged -= _onSource;
            _core.HistoryChanged -= _onHistory;
            _core.NavigationStarting -= _onStarting;
            _core.NavigationCompleted -= _onCompleted;
            foreach (var (receiver, handler) in _devTools) receiver.DevToolsProtocolEventReceived -= handler;
            _devTools.Clear();
        }
        // Ya se había cerrado: no queda nada que quitar.
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { }
    }

    /// <summary>El de la vista que acaba de crearse, si es WebView2; null si no (u otro motor).</summary>
    public static BrowserWebView2? Attach(IPlatformHandle? handle)
    {
        if (handle is not IWindowsWebView2PlatformHandle web || web.CoreWebView2 == IntPtr.Zero) return null;
        try
        {
            var core = CoreWebView2.CreateFromComICoreWebView2(web.CoreWebView2);
            return new BrowserWebView2(core, handle.HandleDescriptor == "HWND" ? handle.Handle : IntPtr.Zero, ControllerPointer.From(web.CoreWebView2Controller));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException or InvalidOperationException)
        {
            ErrorLog.Write(ex);
            return null;
        }
    }

    public string Title
    {
        get
        {
            try { return _core.DocumentTitle ?? ""; }
            catch (Exception ex) when (ex is COMException or InvalidOperationException) { return ""; }
        }
    }

    /// <summary>Las herramientas de desarrollo de Edge, en su ventana.</summary>
    public void OpenDevTools()
    {
        try { _core.OpenDevToolsWindow(); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { ErrorLog.Write(ex); }
    }

    // ── El zoom (tamaños de pantalla) ───────────────────────────────────────────────────────

    /// <summary>Si se puede cambiar el zoom de la página (hay controlador).</summary>
    public bool CanZoom => _controller is not null;

    /// <summary>
    /// La escala con que WebView2 dibuja la página (RasterizationScale): la de la pantalla donde se creó, porque Avalonia
    /// le pide que no la siga (ShouldDetectMonitorScaleChanges). null si no se pudo leer.
    /// </summary>
    public double? RasterizationScale => _controller?.RasterizationScale();

    /// <summary>
    /// El zoom de la página para un tamaño de pantalla: con 0,5 la vista mide la mitad y la página ve el doble de ancho. El
    /// que pone la app queda para las páginas que siguen (no es el de cada sitio) y, mientras hay uno, Ctrl y la rueda no lo
    /// cambian. null: vuelve al 100 % y la persona puede volver a hacer zoom.
    /// </summary>
    public void SetZoom(double? zoom)
    {
        _zoom = zoom;
        try { _core.Settings.IsZoomControlEnabled = zoom is null; }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { ErrorLog.Write(ex); }
        ApplyZoom(zoom ?? 1);
    }

    void ApplyZoom(double zoom)
    {
        if (_controller is not { } controller) return;
        if (controller.ZoomFactor() is { } now && Math.Abs(now - zoom) < 1e-6) return;
        if (!controller.SetZoomFactor(zoom)) ErrorLog.Write(new COMException("ZoomFactor de WebView2"));
    }

    /// <summary>
    /// ICoreWebView2Controller por su tabla de funciones: el núcleo de WebView2 para .NET no arma el controlador a partir
    /// del puntero que da Avalonia, y sus interfaces de COM son solo para uso interno. Se pide la interfaz por su IID
    /// (QueryInterface), así la tabla es la de esa interfaz aunque Avalonia dé otra del mismo objeto, y esa referencia es la
    /// propia (nunca apunta a uno ya liberado) hasta Dispose. El orden de las funciones es fijo (WebView2.h): IUnknown (0 a
    /// 2), IsVisible (3 y 4), Bounds (5 y 6), ZoomFactor (7: leer, 8: poner)… e ICoreWebView2Controller3, que sigue a
    /// Controller (hasta 25) y Controller2 (26 y 27), empieza con RasterizationScale (28: leer).
    /// </summary>
    internal sealed class ControllerPointer : IDisposable
    {
        static readonly Guid Controller = new("4d00c0d1-9434-4eb6-8078-8697a560334f");
        static readonly Guid Controller3 = new("f9614724-5d2b-41dc-aef7-73d62b51543b");
        IntPtr _pointer;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetDouble(IntPtr self, out double value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PutDouble(IntPtr self, double value);

        ControllerPointer(IntPtr pointer) => _pointer = pointer;

        /// <summary>El controlador de ese objeto de COM, con su referencia; null si no hay o no es un controlador de WebView2.</summary>
        public static ControllerPointer? From(IntPtr pointer) =>
            pointer != IntPtr.Zero && Marshal.QueryInterface(pointer, Controller, out var controller) >= 0 && controller != IntPtr.Zero
                ? new ControllerPointer(controller)
                : null;

        static T Slot<T>(IntPtr com, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com), slot * IntPtr.Size));

        public double? ZoomFactor() =>
            _pointer != IntPtr.Zero && Slot<GetDouble>(_pointer, 7)(_pointer, out var zoom) >= 0 ? zoom : null;

        public bool SetZoomFactor(double zoom) =>
            _pointer != IntPtr.Zero && Slot<PutDouble>(_pointer, 8)(_pointer, zoom) >= 0;

        public double? RasterizationScale()
        {
            if (_pointer == IntPtr.Zero || Marshal.QueryInterface(_pointer, Controller3, out var three) < 0 || three == IntPtr.Zero) return null;
            try { return Slot<GetDouble>(three, 28)(three, out var raster) >= 0 && raster > 0 ? raster : null; }
            finally { Marshal.Release(three); }
        }

        public void Dispose()
        {
            if (_pointer == IntPtr.Zero) return;
            Marshal.Release(_pointer);
            _pointer = IntPtr.Zero;
        }
    }

    // ── La consola de la página ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Empieza a escuchar la consola por el protocolo de las herramientas de desarrollo (Runtime y Log): no depende de que
    /// la página coopere, y al encenderse manda también lo que la página ya había dicho. Cada tanto suelta los objetos
    /// que la consola retiene de los console.log (si no, una página que escribe mucho iría ocupando memoria).
    /// </summary>
    public void ListenConsole()
    {
        if (_devTools.Count > 0) return;
        try
        {
            foreach (var name in BrowserConsoleEvents.DevToolsEvents)
            {
                var receiver = _core.GetDevToolsProtocolEventReceiver(name);
                EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> handler = (_, e) => OnDevTools(name, e);
                receiver.DevToolsProtocolEventReceived += handler;
                _devTools.Add((receiver, handler));
            }
            _ = CallAsync("Runtime.enable");
            _ = CallAsync("Log.enable");
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException) { ErrorLog.Write(ex); }
    }

    void OnDevTools(string name, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        string json;
        try { json = e.ParameterObjectAsJson; }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { return; }
        if (name == BrowserConsoleEvents.ConsoleApiCalled && ++_consoleCalls % 100 == 0)
            _ = CallAsync("Runtime.releaseObjectGroup", """{"objectGroup":"console"}""");
        ConsoleEvent?.Invoke(name, json);
    }

    async Task CallAsync(string method, string parameters = "{}")
    {
        try { await _core.CallDevToolsProtocolMethodAsync(method, parameters); }
        // La vista ya se cerró o el método no está en este WebView2: la consola queda sin eso.
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException) { ErrorLog.Write(ex); }
    }

    /// <summary>
    /// Si una carga que no salió bien es un error para mostrar. No lo es si se detuvo o la cambió otra (OperationCanceled), ni
    /// si el servidor respondió aunque sea con un error (404, 500: su página se ve, como la del error de compilación).
    /// </summary>
    internal static BrowserFailure? Classify(CoreWebView2WebErrorStatus status, int httpStatus, bool local) => status switch
    {
        CoreWebView2WebErrorStatus.OperationCanceled => null,
        CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.ConnectionReset
            or CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.ServerUnreachable
            => local ? BrowserFailure.NoServer : BrowserFailure.CannotConnect,
        CoreWebView2WebErrorStatus.HostNameNotResolved => BrowserFailure.NotFound,
        CoreWebView2WebErrorStatus.Timeout => BrowserFailure.Timeout,
        CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect or CoreWebView2WebErrorStatus.CertificateExpired
            or CoreWebView2WebErrorStatus.ClientCertificateContainsErrors or CoreWebView2WebErrorStatus.CertificateRevoked
            or CoreWebView2WebErrorStatus.CertificateIsInvalid => BrowserFailure.Certificate,
        _ when httpStatus > 0 => null,
        CoreWebView2WebErrorStatus.Unknown => null,
        _ => BrowserFailure.Other,
    };
}
