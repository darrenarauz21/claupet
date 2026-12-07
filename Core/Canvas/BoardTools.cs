using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// Las herramientas de la pizarra en el servidor MCP de Canvas: ver la pizarra (su imagen y sus elementos), dibujar con
/// piezas simples y cambiar lo que hay. Cada cambio parte de lo último guardado y se une elemento por elemento
/// (CanvasStore.UpdateBoard): varios agentes y la persona dibujan a la vez sin pisarse. La Console lo muestra en vivo.
/// </summary>
static class BoardTools
{
    public static readonly string[] Names = ["board_view", "board_draw", "board_edit"];

    public const string Instructions =
        "\nWhiteboards: a board (a canvas of type board, or a board section) is drawn live in Claupet Console while the user " +
        "watches. Use board_view first (its image and every element with its id), then board_draw to add simple pieces " +
        "(rectangle, ellipse, diamond, text, arrow, line, frame; a shape's 'text' is its label; an arrow goes 'from' one " +
        "element id 'to' another) and board_edit to move, resize, recolor, relabel or delete by id. Omit x/y and pieces are " +
        "placed next to 'near' or to the right of the drawing. Several agents may draw on the same board at once: read it " +
        "again before editing, change only what you were asked to, and prefer adding over rewriting.";

    /// <summary>
    /// El pedido que va a una sesión desde la barra de la pizarra: en la primera línea, qué pizarra, lo seleccionado y quiénes
    /// más trabajan en ella a la vez (para que se repartan y no se pisen); después, lo que escribió la persona.
    /// </summary>
    public static string Prompt(CanvasDoc doc, CanvasSection section, IReadOnlyList<string> selected, IReadOnlyList<string> others, string text)
    {
        var head = $"[Claupet Canvas] Pizarra «{doc.Title}» (canvas {doc.Id}, sección {section.Id})";
        if (selected.Count > 0) head += $" · seleccionado: {string.Join(", ", selected.Take(20))}";
        head += ". Mírala con board_view y dibuja con board_draw o cambia con board_edit (claupet-canvas): se ve en vivo.";
        if (others.Count > 0)
            head += $" Trabajan a la vez en esta pizarra: {string.Join(", ", others)}. Repártanse el espacio, no borren ni rehagan lo de otro.";
        return head + "\n" + text.Trim();
    }

    static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };
    static JsonObject Num(string description) => new() { ["type"] = "number", ["description"] = description };

    static JsonObject Target() => new()
    {
        ["canvas"] = Str("Canvas id (a board canvas, or a document with a board section)."),
        ["section"] = Str("Board section id (optional: the first board of the canvas)."),
    };

    public static IEnumerable<JsonObject> Tools(Func<string, string, JsonObject, string[]?, JsonObject> tool)
    {
        yield return tool("board_view",
            "See a whiteboard: its last image (when the user has it open) and one line per element (id, type, box, text, " +
            "arrow ends, who made it). Read it before drawing or editing.", Target(), ["canvas"]);

        var piece = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["type"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. CanvasBoardScene.Types.Select(t => (JsonNode)t)]) },
                ["id"] = Str("Your id for it (optional; letters, digits, - and _), to point arrows at it in the same call."),
                ["x"] = Num("Left, in board units (optional: placed for you)."),
                ["y"] = Num("Top (optional)."),
                ["width"] = Num("Optional."),
                ["height"] = Num("Optional."),
                ["text"] = Str("The text of a text element, the label of a shape or arrow, or a frame's name."),
                ["from"] = Str("Arrow or line: id of the element it starts at."),
                ["to"] = Str("Arrow or line: id of the element it ends at."),
                ["color"] = Str("Stroke: black, red, green, blue, orange, violet, gray or #rrggbb."),
                ["fill"] = Str("Fill: none, red, green, blue, yellow, violet, gray or #rrggbb."),
                ["fontSize"] = Num("Text size (default 20)."),
                ["style"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("solid", "dashed", "dotted") },
                ["device"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("mobile", "tablet", "desktop"), ["description"] = "Frame: a screen of that size." },
            },
            ["required"] = new JsonArray("type"),
        };
        var draw = Target();
        draw["elements"] = new JsonObject { ["type"] = "array", ["minItems"] = 1, ["items"] = piece };
        draw["near"] = Str("Element id to place the new pieces next to (optional).");
        yield return tool("board_draw",
            "Draw on a whiteboard with simple pieces; they appear live for the user. Returns the ids of what was drawn.", draw, ["canvas", "elements"]);

        var change = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["id"] = Str("Element id (from board_view)."),
                ["x"] = Num("New left."), ["y"] = Num("New top."), ["width"] = Num("New width."), ["height"] = Num("New height."),
                ["text"] = Str("New text (a text element, or a shape's label)."),
                ["color"] = Str("New stroke color."), ["fill"] = Str("New fill."),
                ["delete"] = new JsonObject { ["type"] = "boolean", ["description"] = "Delete it (and its label)." },
            },
            ["required"] = new JsonArray("id"),
        };
        var edit = Target();
        edit["changes"] = new JsonObject { ["type"] = "array", ["minItems"] = 1, ["items"] = change };
        yield return tool("board_edit", "Change elements of a whiteboard by id: move, resize, recolor, relabel or delete.", edit, ["canvas", "changes"]);
    }

    static string? Arg(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static double? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.ToString(), _ => null } : null;

    /// <summary>Lo que se pide como arreglo (algunos clientes lo mandan como texto JSON).</summary>
    static List<JsonElement> List(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var v)) throw new CanvasException($"Falta {name}.");
        if (v.ValueKind == JsonValueKind.String) v = JsonDocument.Parse(v.GetString()!).RootElement.Clone();
        if (v.ValueKind != JsonValueKind.Array) throw new CanvasException($"{name} es una lista.");
        return [.. v.EnumerateArray()];
    }

    /// <summary>Hace lo pedido. Devuelve el texto para el agente y, en board_view, la imagen (PNG en base64) si la hay.</summary>
    public static (string Text, string? Png) Run(string tool, JsonElement args, CanvasStore store, string? author, string? model)
    {
        var id = Arg(args, "canvas") ?? Arg(args, "id") ?? throw new CanvasException("Falta canvas (el id del canvas).");
        var section = Arg(args, "section");
        var who = author ?? "Agent";
        switch (tool)
        {
            case "board_view":
            {
                var doc = store.Load(id) ?? throw new CanvasException($"No hay un canvas {id}. Use canvas_list.");
                var board = (section is null ? doc.Sections.FirstOrDefault(s => s.Kind == CanvasKinds.Board) : doc.Section(section))
                    ?? throw new CanvasException(section is null ? $"El canvas {id} no tiene pizarra." : $"No hay una sección {section}.");
                if (board.Kind != CanvasKinds.Board) throw new CanvasException($"La sección {board.Id} no es una pizarra.");
                var image = CanvasBoard.IsPreview(board.Preview) ? board.Preview![CanvasBoard.PreviewPrefix.Length..] : null;
                var text = $"Board {doc.Id}/{board.Id} \"{doc.Title}\" v{doc.Version}, {CanvasBoard.Count(board.Content)} elements" +
                    (image is null ? " (no image yet: the user hasn't opened it since the last change)" : "") + ":\n" + CanvasBoardScene.Describe(board.Content);
                return (text, image);
            }
            case "board_draw":
            {
                var pieces = List(args, "elements").Select(e => new CanvasBoardScene.Piece(
                    Text(e, "type") ?? throw new CanvasException("Cada elemento lleva type."), Text(e, "id"), Number(e, "x"), Number(e, "y"),
                    Number(e, "width"), Number(e, "height"), Text(e, "text"), Text(e, "from"), Text(e, "to"), Text(e, "color"), Text(e, "fill"),
                    Number(e, "fontSize"), Text(e, "style"), Text(e, "device"))).ToList();
                IReadOnlyList<string> ids = [];
                var applied = store.UpdateBoard(id, section, current =>
                {
                    var (content, made) = CanvasBoardScene.Draw(current, pieces, who, Arg(args, "near"));
                    ids = made;
                    return content;
                }, author, model);
                return ($"Drew {ids.Count} element(s): {string.Join(", ", ids)}. Canvas {id} is now version {applied?.Doc.Version}.", null);
            }
            case "board_edit":
            {
                var changes = List(args, "changes").Select(e => new CanvasBoardScene.Change(
                    Text(e, "id") ?? throw new CanvasException("Cada cambio lleva id."), Number(e, "x"), Number(e, "y"), Number(e, "width"),
                    Number(e, "height"), Text(e, "text"), Text(e, "color"), Text(e, "fill"),
                    e.TryGetProperty("delete", out var d) && d.ValueKind == JsonValueKind.True)).ToList();
                IReadOnlyList<string> ids = [];
                var applied = store.UpdateBoard(id, section, current =>
                {
                    var (content, touched) = CanvasBoardScene.Edit(current, changes, who);
                    ids = touched;
                    return content;
                }, author, model);
                return ($"Changed {ids.Count} element(s): {string.Join(", ", ids)}. Canvas {id} is now version {applied?.Doc.Version}.", null);
            }
            default:
                throw new CanvasException($"Unknown tool: {tool}");
        }
    }
}
