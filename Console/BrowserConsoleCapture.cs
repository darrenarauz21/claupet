namespace Claupet;

using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

/// <summary>
/// Lee la consola de una vista del Navegador y la deja en su BrowserConsole, aparte de lo que se ve: así la pueden usar
/// también las herramientas del agente. En Windows, por el protocolo de las herramientas de desarrollo de WebView2
/// (BrowserWebView2.ListenConsole), que ve la página desde el principio sin que ella coopere. En macOS y Linux, con un
/// script (BrowserConsoleEvents.CaptureScript) que avisa por el puente de mensajes del control (invokeCSharpAction): se
/// pone al empezar cada página si el motor lo deja (WKWebView, WebKitGTK) y, por las dudas, otra vez al terminar de
/// cargar (con WPE, solo entonces: lo que la página dijo antes no se ve). Lo que llega pasa primero por el freno de la
/// consola (BrowserConsole.Admit) y solo después se lee.
///
/// Cuándo se limpia: en Windows, al empezar a navegar el marco principal (Navigating). En macOS y Linux el motor avisa
/// también las cargas de los iframes, así que ahí se limpia cuando el script dice que empezó otro documento en el marco
/// principal.
/// </summary>
sealed class BrowserConsoleCapture(BrowserConsole console)
{
    NativeWebView? _web;
    BrowserWebView2? _webView2;
    /// <summary>macOS y Linux: la página del último documento que avisó el script (para saber si es otra o se recargó).</summary>
    Uri? _scriptPage;

    public BrowserConsole Console => console;

    /// <summary>Se lee desde que empieza cada página; false: desde que termina de cargar (lo de antes no se ve).</summary>
    public bool FromStart { get; private set; }

    /// <summary>La vista tiene motor (AdapterCreated): empieza a escuchar. handle: el del motor; webView2: lo de Windows.</summary>
    public void Attach(NativeWebView web, IPlatformHandle? handle, BrowserWebView2? webView2)
    {
        Detach();
        _web = web;
        if (OperatingSystem.IsWindows())
        {
            if (webView2 is null) return;
            _webView2 = webView2;
            webView2.ConsoleEvent += OnDevTools;
            webView2.ListenConsole();
            FromStart = true;
            return;
        }
        web.WebMessageReceived += OnMessage;
        try
        {
            if (OperatingSystem.IsMacOS() && handle is IAppleWKWebViewPlatformHandle mac)
                FromStart = BrowserNative.Mac.AddStartScript(mac.WKWebView, BrowserConsoleEvents.CaptureScript);
            else if (OperatingSystem.IsLinux() && handle is IGtkWebViewPlatformHandle gtk)
                FromStart = BrowserNative.Gtk.AddStartScript(gtk.WebKitWebView, BrowserConsoleEvents.CaptureScript);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or System.Runtime.InteropServices.MarshalDirectiveException)
        {
            ErrorLog.Write(ex);
            FromStart = false;
        }
    }

    /// <summary>La vista se destruye o se suelta: deja de escuchar.</summary>
    public void Detach()
    {
        if (_web is { } web) web.WebMessageReceived -= OnMessage;
        if (OperatingSystem.IsWindows() && _webView2 is { } windows) windows.ConsoleEvent -= OnDevTools;
        _web = null;
        _webView2 = null;
        _scriptPage = null;
        FromStart = false;
    }

    /// <summary>
    /// La pestaña empieza a cargar next (estaba en current): en Windows, la consola se limpia (BrowserConsole.Navigating).
    /// Fuera de Windows lo dice el script (OnMessage): este aviso llega también por los iframes.
    /// </summary>
    public void Navigating(Uri? current, Uri? next)
    {
        if (OperatingSystem.IsWindows()) console.Navigating(current, next);
    }

    /// <summary>
    /// La página terminó de cargar: fuera de Windows se pone el script (si ya estaba desde el principio, no hace nada). Si
    /// la página no deja (cambió en el medio), se intenta con la próxima.
    /// </summary>
    public async void Loaded()
    {
        if (OperatingSystem.IsWindows() || _web is not { } web) return;
        try { await web.InvokeScript(BrowserConsoleEvents.CaptureScript); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    void OnDevTools(string name, string json)
    {
        // Un console.log no es un error: ni se lee ni gasta el cupo.
        if (BrowserConsoleEvents.IsNoise(name, json)) return;
        if (Dispatcher.UIThread.CheckAccess()) Take();
        else Dispatcher.UIThread.Post(Take);

        void Take()
        {
            if (_webView2 is null || !console.Admit()) return;
            if (BrowserConsoleEvents.FromDevTools(name, json, console.Now) is { } entry) console.Add(entry);
        }
    }

    void OnMessage(object? sender, WebMessageReceivedEventArgs e)
    {
        var body = e.Body;
        if (Dispatcher.UIThread.CheckAccess()) Take();
        else Dispatcher.UIThread.Post(Take);

        void Take()
        {
            // El aviso de otro documento pasa aunque la página mande demasiados (BrowserConsoleEvents.MaybePage).
            if (sender != _web || (!BrowserConsoleEvents.MaybePage(body) && !console.Admit())) return;
            var (entry, dropped, page) = BrowserConsoleEvents.FromScript(body, console.Now);
            if (page is not null)
            {
                console.Navigating(_scriptPage, page);
                _scriptPage = page;
            }
            else if (entry is not null) console.Add(entry);
            else console.AddDropped(dropped);
        }
    }
}
