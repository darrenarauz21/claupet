using System.Text.Json;

namespace Claupet;

/// <summary>
/// Una pizarra de Claupet Canvas: la escena de Excalidraw en su formato abierto (el de los archivos .excalidraw), guardada
/// como el contenido de la sección. Aquí solo se valida y se cuenta; la dibuja la página de Console/Pizarra.
/// </summary>
static class CanvasBoard
{
    /// <summary>Una pizarra vacía.</summary>
    public const string Empty = """{"type":"excalidraw","version":2,"source":"claupet","elements":[],"appState":{},"files":{}}""";

    /// <summary>
    /// El contenido de una pizarra, listo para guardar: vacío pasa a ser una pizarra vacía, y lo que no es una escena se
    /// rechaza con un mensaje que le sirve a quien la escribió (un modelo, casi siempre).
    /// </summary>
    public static string Normalize(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return Empty;
        try
        {
            using var json = JsonDocument.Parse(content);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw Invalid();
            if (root.TryGetProperty("elements", out var elements) && elements.ValueKind != JsonValueKind.Array) throw Invalid();
            if (root.TryGetProperty("appState", out var state) && state.ValueKind != JsonValueKind.Object) throw Invalid();
            if (root.TryGetProperty("files", out var files) && files.ValueKind != JsonValueKind.Object) throw Invalid();
            return content;
        }
        catch (JsonException) { throw Invalid(); }
    }

    /// <summary>Lo que vale como vista previa: una imagen PNG en un data URI.</summary>
    public const string PreviewPrefix = "data:image/png;base64,";

    public static bool IsPreview(string? value) => value is { Length: > 0 } && value.StartsWith(PreviewPrefix, StringComparison.Ordinal);

    static CanvasException Invalid() =>
        new(L.T("Una pizarra es una escena de Excalidraw en JSON: un objeto con elements (una lista), y appState y files (objetos) si van."));

    /// <summary>Cuántos elementos se ven (sin los borrados); 0 si el contenido no se lee.</summary>
    public static int Count(string content)
    {
        try
        {
            using var json = JsonDocument.Parse(content);
            if (!json.RootElement.TryGetProperty("elements", out var elements) || elements.ValueKind != JsonValueKind.Array) return 0;
            return elements.EnumerateArray().Count(e => e.ValueKind == JsonValueKind.Object
                && !(e.TryGetProperty("isDeleted", out var deleted) && deleted.ValueKind == JsonValueKind.True));
        }
        catch (JsonException) { return 0; }
    }
}
