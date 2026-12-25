using System.Text.Json;

namespace Claupet;

/// <summary>
/// Los ajustes de Canvas (Ajustes › Canvas). Son de la Console, como la letra y el tamaño (ConsoleText): se guardan aparte
/// (console-canvas.json) y su sección la suma la Console a las de la bandeja. Los lee también el servidor MCP de Canvas,
/// que es otro proceso, en cada llamada a las herramientas de la pizarra: el cambio vale sin reiniciar al agente.
/// </summary>
sealed class CanvasOptions
{
    /// <summary>
    /// La pizarra y la mesa de trabajo: el «+», Ctrl+K e «Insertar» las ofrecen, se ven, canvas_create las crea y las
    /// herramientas de la pizarra (BoardTools) dibujan. Apagadas, nada de eso; las que ya existen siguen guardadas y muestran
    /// un aviso con «Encender».
    /// </summary>
    public bool Boards { get; set; } = true;

    /// <summary>La clave de su interruptor: la atiende la Console (no va a la bandeja).</summary>
    public const string BoardsKey = "canvas-pizarra";

    /// <summary>La sección de Ajustes donde va.</summary>
    public const string Page = "canvas";

    static string FilePath => DataFolder.In("console-canvas.json");

    /// <summary>Lo guardado; sin archivo (o roto), lo de siempre: todo encendido. file: otro archivo (las pruebas).</summary>
    public static CanvasOptions Load(string? file = null)
    {
        try
        {
            var path = file ?? FilePath;
            if (File.Exists(path) && JsonSerializer.Deserialize<CanvasOptions>(File.ReadAllText(path)) is { } saved) return saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new CanvasOptions();
    }

    public void Save(string? file = null)
    {
        var path = file ?? FilePath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
    }

    /// <summary>Las secciones de la bandeja con la de Canvas al final (así también la encuentra la búsqueda de Ajustes).</summary>
    public IReadOnlyList<SettingsPage> With(IReadOnlyList<SettingsPage> pages) =>
    [
        .. pages.Where(p => p.Id != Page),
        new SettingsPage(Page, "Canvas", L.T("La pizarra y la mesa de trabajo de Canvas."), null,
        [
            SettingsPages.Switch(L.T("Pizarra y mesa de trabajo"), BoardsKey, Boards) with { Place = RowPlace.Console },
            SettingsPages.Note(L.T("Apagadas, Canvas no las ofrece ni las muestra, y los agentes no pueden crearlas ni dibujar en ellas. Lo que tienen sigue guardado.")) with
            {
                Place = RowPlace.Console,
            },
        ]),
    ];

    /// <summary>Lo que recibe el agente si llama a una herramienta de la pizarra con la pizarra apagada (en inglés: es para el modelo).</summary>
    public const string BoardsOff =
        "The whiteboard is turned off in Claupet (Settings › Canvas › Whiteboard and design board), so board tools can't draw now. " +
        "Tell the user; they can turn it on there. Meanwhile, use other canvas sections (diagram, svg, html) instead.";

    /// <summary>
    /// Lo que recibe el agente si, con la pizarra apagada, pide una pizarra o una mesa (canvas_create) o una sección de
    /// pizarra (canvas_edit, o las secciones de canvas_create).
    /// </summary>
    public const string BoardsOffCreate =
        "Whiteboards and design boards are turned off in Claupet (Settings › Canvas › Whiteboard and design board), so a canvas " +
        "of type board or desk, or a board section, can't be created now. Tell the user; they can turn it on there. Meanwhile, " +
        "use a document with diagram, svg or html sections instead.";
}
