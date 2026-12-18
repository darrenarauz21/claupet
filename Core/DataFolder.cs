namespace Claupet;

/// <summary>
/// La carpeta de datos de la app: %APPDATA%\Claupet (en Linux y macOS, ~/.config/Claupet). Antes se
/// llamaba ClaudeUsageTray: mientras no se haya movido, se sigue usando esa. Las rutas se arman en cada
/// uso (no se guardan), para que después de Migrate todas apunten a la nueva.
/// </summary>
static class DataFolder
{
    static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string Current => Path.Combine(AppData, "Claupet");
    static string Before => Path.Combine(AppData, "ClaudeUsageTray");

    /// <summary>En las pruebas, otra carpeta: así nunca tocan los proyectos, los ajustes ni las conversaciones de verdad.</summary>
    internal static string? RootForTests { get; set; }

    public static string Root => RootForTests ?? (Directory.Exists(Current) || !Directory.Exists(Before) ? Current : Before);

    public static string In(params string[] parts) => Path.Combine([Root, .. parts]);

    /// <summary>
    /// Mueve la carpeta de antes, entera (ajustes, historial, sonidos, modelos), a la de Claupet. Lo hace
    /// solo la app al abrirse, no los hooks ni las herramientas de línea de comandos. Si no se puede (la
    /// tiene abierta la versión anterior), sigue con la de antes y lo intenta la próxima vez.
    /// </summary>
    public static void Migrate()
    {
        if (RootForTests is not null || Directory.Exists(Current) || !Directory.Exists(Before)) return;
        try { Directory.Move(Before, Current); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
