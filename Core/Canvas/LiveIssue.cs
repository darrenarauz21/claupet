namespace Claupet;

/// <summary>
/// Por qué no se puede mostrar una página viva de Canvas (la pizarra, la mesa de trabajo, las secciones HTML vivas).
/// None: se puede.
/// </summary>
enum LiveIssue
{
    None,
    /// <summary>macOS o Linux: por ahora la página viva es solo de Windows.</summary>
    OtherSystem,
    /// <summary>Windows sin el runtime de WebView2.</summary>
    NoWebView2,
    /// <summary>macOS o Linux sin el motor web del sistema (WebKitGTK o WPE WebKit en Linux).</summary>
    NoEngine,
    /// <summary>WebView2 no pudo iniciar (no se pudo crear su entorno): se apagan todas las páginas vivas.</summary>
    Failed,
    /// <summary>No se pudieron dejar en la carpeta de datos los archivos de la página.</summary>
    Files,
    /// <summary>Una página sola se cayó o no estuvo lista a tiempo: las demás siguen.</summary>
    PageFailed,
}

static class LiveIssues
{
    /// <summary>
    /// Lo de este equipo (no lo de una Console en particular): lo pone el arranque de la app con la prueba de WebView2
    /// (CanvasLive.Issue: WebView2 en Windows, el motor web del sistema en macOS y Linux). Sin eso, se cuenta que se puede.
    /// </summary>
    public static Func<LiveIssue> Here { get; set; } = () => LiveIssue.None;
}
