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

    /// <summary>
    /// Si el último cambio de esa sección lo hizo un agente (y no la persona): entonces, en la página, Ctrl+Z deshace lo de
    /// la IA en vez de lo último de la persona. Los cambios de un agente que no tocaron el dibujo (Unseen) no cuentan.
    /// </summary>
    public static bool LastByAgent(CanvasDoc doc, string sectionId) =>
        doc.Changes.Where(c => c.Sections.Contains(sectionId) && c.Unseen != true).MaxBy(c => c.Version)?.Author is { } author && author != CanvasJson.User;

    /// <summary>
    /// Cómo fue guardar lo que dibujó la persona: lo aplicado (null si no cambió nada o si no se guardó), si se guardó y,
    /// si no, si fue por el tamaño (TooBig) o por otra cosa (Error, el mensaje).
    /// </summary>
    public sealed record Saved(CanvasApplied? Applied, bool Ok, bool TooBig, string? Error)
    {
        /// <summary>Lo que la Console le responde a la página: {t:"saved", ok, reason: size|error, message}.</summary>
        public string Reply => JsonSerializer.Serialize(new { t = "saved", ok = Ok, reason = Ok ? null : TooBig ? "size" : "error", message = Ok || TooBig ? null : Error });
    }

    /// <summary>
    /// Guarda lo que dibujó la persona como un cambio suyo, unido elemento por elemento con lo guardado (lo que un agente
    /// dibujó mientras tanto no se pierde). La imagen vale si la unión no trajo nada nuevo. Si no se puede guardar (pasa del
    /// máximo de una sección, casi siempre por imágenes grandes), no cambia nada y lo dice: la página no da lo suyo por
    /// guardado y avisa.
    /// </summary>
    public static Saved SaveDrawn(CanvasStore store, string id, string sectionId, string scene, string png)
    {
        var size = 0;
        try
        {
            var applied = store.UpdateBoard(id, sectionId, current =>
            {
                var merged = CanvasBoardScene.Merge(current, scene);
                size = merged.Length;
                return merged;
            }, CanvasJson.User, preview: merged => CanvasBoardScene.SameElements(merged, scene) ? png : null);
            return new Saved(applied, true, false, null);
        }
        catch (CanvasException ex) { return new Saved(null, false, size > CanvasEngine.MaxContent, ex.Message); }
    }

    /// <summary>
    /// Lo que respondió la página de un diagrama Mermaid que esperaba (CanvasBoardScene.AddDiagram): lo convertido (result)
    /// se pone en la pizarra, o el error queda anotado para el agente. Es un cambio del agente que lo pidió (su autor y su
    /// modelo), no de la persona. Null si ese diagrama ya no espera (lo puso otra página) o si no hubo nada que cambiar.
    /// </summary>
    public static CanvasApplied? ApplyDiagram(CanvasStore store, string id, string sectionId, string diagram, string? result, string? error)
    {
        if (store.Load(id)?.Section(sectionId) is not { Kind: CanvasKinds.Board } section
            || CanvasBoardScene.Diagrams(section.Content).FirstOrDefault(d => d.Id == diagram) is not { Error: null } waiting) return null;
        try
        {
            return store.UpdateBoard(id, sectionId, current => result is not null && error is null
                ? CanvasBoardScene.PlaceDiagram(current, diagram, result)
                : CanvasBoardScene.FailDiagram(current, diagram, error ?? "no result"), waiting.By, waiting.Model);
        }
        catch (CanvasException ex)
        {
            // Lo convertido no sirve o no cabe (pasa del máximo de una sección): queda como error, para que el agente lo sepa.
            return store.UpdateBoard(id, sectionId, current => CanvasBoardScene.FailDiagram(current, diagram, ex.Message), waiting.By, waiting.Model);
        }
    }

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
