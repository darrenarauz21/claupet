namespace Claupet;

using Avalonia.Controls;
using Avalonia.Media;

/// <summary>
/// De dónde salen las páginas vivas de Canvas (ICanvasLivePage) y si este equipo puede mostrarlas: en Windows,
/// CanvasLivePage (WebView2); en macOS y Linux, CanvasNativeLivePage (NativeWebView, con el motor web del sistema).
/// </summary>
static class CanvasLive
{
    /// <summary>Si este equipo puede mostrar páginas vivas.</summary>
    public static bool Available => CanvasNativeLivePage.Chosen ? CanvasNativeLivePage.Available : CanvasLivePage.Available;

    /// <summary>Por qué no se puede en este equipo (None si se puede).</summary>
    public static LiveIssue Issue => CanvasNativeLivePage.Chosen ? CanvasNativeLivePage.Issue : CanvasLivePage.Issue;

    /// <summary>«Reintentar»: la próxima vez se vuelve a mirar si el motor está.</summary>
    public static void Recheck()
    {
        CanvasLivePage.Recheck();
        CanvasNativeLivePage.Recheck();
    }

    /// <summary>Una página viva nueva, con el motor de este equipo.</summary>
    /// <param name="file">La página ya escrita, que se carga desde el disco.</param>
    /// <param name="above">Lo que flota encima en ese momento: esa parte no se tapa.</param>
    /// <param name="host">Si va: el host virtual que sirve la carpeta de file.</param>
    /// <param name="watchReady">Con fill: si la página no dice «ready» a tiempo, cuenta como que falló.</param>
    public static ICanvasLivePage Create(string file, string html, double height, Color background, Func<IEnumerable<Control>> above,
        bool fill = false, string? host = null, bool watchReady = false) => CanvasNativeLivePage.Chosen
        ? new CanvasNativeLivePage(file, html, height, background, above, fill, host, watchReady)
        : new CanvasLivePage(file, html, height, background, above, fill, host, watchReady);

    /// <summary>Al cerrar la Console: se apaga lo que las páginas vivas dejaron andando (el servidor local de páginas).</summary>
    public static void Shutdown() => CanvasPageServer.StopShared();
}
