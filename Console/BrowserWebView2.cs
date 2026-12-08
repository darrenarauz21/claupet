namespace Claupet;

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Platform;
using Microsoft.Web.WebView2.Core;

/// <summary>
/// Lo que el Navegador hace con WebView2 en Windows, más allá de lo común a los tres sistemas (NativeWebView): niega los
/// permisos (cámara, micrófono, ubicación, notificaciones…), no descarga nada (avisa y, si es una dirección web, ofrece
/// el navegador del sistema), no abre los protocolos de otras apps, sigue el título, la dirección y el historial de la
/// página, dice por qué no cargó y abre las herramientas de desarrollo. Usa el mismo WebView2 de la vista (su
/// CoreWebView2), no otro.
///
/// CreateFromComICoreWebView2 pide su interfaz (QueryInterface), arma su envoltorio de .NET (que suma su referencia) y
/// suelta la de la consulta: lo único que queda es la referencia del envoltorio, que se suelta cuando el recolector lo
/// libera. Al destruirse la vista se quitan los manejadores (Detach) y no se guarda el envoltorio.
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

    BrowserWebView2(CoreWebView2 core, IntPtr window)
    {
        _core = core;
        Window = window;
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
            return new BrowserWebView2(core, handle.HandleDescriptor == "HWND" ? handle.Handle : IntPtr.Zero);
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
