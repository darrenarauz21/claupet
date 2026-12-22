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
    public static readonly string[] Names = ["board_view", "board_screenshot", "board_draw", "board_edit", "board_present"];

    public const string Instructions =
        "\nWhiteboards: a board (a canvas of type board, or a board section) is drawn live in Claupet Console while the user " +
        "watches. Use board_view first (its image and every element with its id), then board_draw to add simple pieces " +
        "(rectangle, ellipse, diamond, text, arrow, line, frame; a shape's 'text' is its label; an arrow goes 'from' one " +
        "element id 'to' another; pass the zone the user pointed at as 'area'; for a flowchart, sequence or class diagram, " +
        "pass 'mermaid' instead and it is drawn as editable elements) and board_edit to move, resize, recolor, " +
        "relabel or delete by id. Never change or delete what the user drew (by=user) without asking them first. " +
        "Omit x/y and pieces are placed in 'area', next to 'near' or to the right of the drawing. " +
        "Several agents may draw on the same board at once: read it again before editing, change only what you were asked " +
        "to, and prefer adding over rewriting. board_screenshot takes a picture of the board as the user has it open: what " +
        "they see now (view), all of it, their selection or an area; use it to check your drawing. When asked to explain a " +
        "board (or something you drew), use board_present: a few steps, each lighting up the elements it talks about with " +
        "one or two short sentences, in the order a person would follow them.";

    /// <summary>
    /// El pedido que va a una sesión desde la barra de la pizarra: en la primera línea, qué pizarra, lo seleccionado y quiénes
    /// más trabajan en ella a la vez (para que se repartan y no se pisen); después, lo que escribió la persona. La primera
    /// línea es solo para el modelo (la barra no la muestra): va en inglés, como Instructions y las herramientas, y le pide
    /// responder en el idioma del pedido, que es el de la persona.
    /// </summary>
    public static string Prompt(CanvasDoc doc, CanvasSection section, IReadOnlyList<string> selected, IReadOnlyList<string> others, string text,
        (double X, double Y, double W, double H)? place = null)
    {
        var head = $"[Claupet Canvas] Whiteboard «{doc.Title}» (canvas {doc.Id}, section {section.Id})";
        if (selected.Count > 0) head += $" · selected: {string.Join(", ", selected.Take(20))}";
        // Donde la persona quiere que se dibuje: una zona o un punto (en unidades de la pizarra).
        if (place is { } p)
            head += p.W > 0 || p.H > 0
                ? FormattableString.Invariant($" · pointed zone: x={p.X:0} y={p.Y:0} width={p.W:0} height={p.H:0} (draw there: board_draw with area)")
                : FormattableString.Invariant($" · pointed spot: x={p.X:0} y={p.Y:0} (draw there: board_draw with area)");
        head += ". Look at it with board_view, then draw with board_draw or change it with board_edit (claupet-canvas): the user sees it live.";
        if (others.Count > 0)
            head += $" Also working on this whiteboard: {string.Join(", ", others)}. Share the space; do not delete or redo what others drew.";
        head += " Answer in the language of the request below.";
        return head + "\n" + text.Trim();
    }

    static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };
    static JsonObject Num(string description) => new() { ["type"] = "number", ["description"] = description };

    static JsonObject Area(string description) => new()
    {
        ["type"] = "object",
        ["description"] = description,
        ["properties"] = new JsonObject { ["x"] = Num("Left."), ["y"] = Num("Top."), ["width"] = Num("Width (0 for a point)."), ["height"] = Num("Height (0 for a point).") },
        ["required"] = new JsonArray("x", "y"),
    };

    /// <summary>Una zona que viene en args (x, y, width, height), o null si no vino.</summary>
    static (double X, double Y, double W, double H)? AreaOf(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var a) || a.ValueKind != JsonValueKind.Object) return null;
        if (Number(a, "x") is not { } x || Number(a, "y") is not { } y) throw new CanvasException($"{name} lleva x e y.");
        return (x, y, Math.Max(0, Number(a, "width") ?? 0), Math.Max(0, Number(a, "height") ?? 0));
    }

    static JsonObject Target() => new()
    {
        ["canvas"] = Str("Canvas id (a board canvas, or a document with a board section)."),
        ["section"] = Str("Board section id (optional: the first board of the canvas)."),
    };

    public static IEnumerable<JsonObject> Tools(Func<string, string, JsonObject, string[]?, JsonObject> tool)
    {
        yield return tool("board_view",
            "See a whiteboard: its image (live when the user has it open) and one line per element (id, type, box, text, " +
            "arrow ends, who made it). Read it before drawing or editing.", Target(), ["canvas"]);

        var shot = Target();
        shot["of"] = new JsonObject
        {
            ["type"] = "string", ["enum"] = new JsonArray("view", "all", "selection", "area"),
            ["description"] = "view: what the user sees now (default); all: the whole board; selection: what the user selected; area: the area below.",
        };
        shot["area"] = Area("For of=area: the part of the board to capture.");
        yield return tool("board_screenshot",
            "Take a screenshot of a whiteboard the user has open in Claupet Console, to check what you drew or see what they mean.", shot, ["canvas"]);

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
        draw["elements"] = new JsonObject { ["type"] = "array", ["minItems"] = 1, ["items"] = piece, ["description"] = "The pieces to draw (or send mermaid instead)." };
        draw["mermaid"] = Str("Instead of elements: a Mermaid diagram (flowchart/graph, sequenceDiagram, classDiagram work best; others " +
            "become an image) drawn as editable elements. Claupet Console converts it when the user has this board open; if not, " +
            "it waits and is drawn when they open it.");
        draw["near"] = Str("Element id to place the new pieces next to (optional).");
        draw["area"] = Area("Where to place pieces without x/y: the zone (or the point, width and height 0) the user pointed at.");
        yield return tool("board_draw",
            "Draw on a whiteboard with simple pieces or a Mermaid diagram; they appear live for the user. Returns the ids of what was drawn.", draw, ["canvas"]);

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
                ["confirmed"] = new JsonObject
                {
                    ["type"] = "boolean",
                    ["description"] = "Only after the user agreed in the conversation: lets this change touch an element the user drew " +
                        "(by=user in board_view) or a label they wrote. Never set it on your own.",
                },
            },
            ["required"] = new JsonArray("id"),
        };
        var edit = Target();
        edit["changes"] = new JsonObject { ["type"] = "array", ["minItems"] = 1, ["items"] = change };
        yield return tool("board_edit",
            "Change elements of a whiteboard by id: move, resize, recolor, relabel or delete. What the user drew (by=user in " +
            "board_view) is theirs: ask them in the conversation before changing or deleting it, and only if they agree send " +
            "those changes with confirmed: true. Without it, those changes are refused with an error that lists them, and the " +
            "rest is applied.", edit, ["canvas", "changes"]);

        var step = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["text"] = Str("What this step says: one or two short sentences (shown as a subtitle, and read aloud if the user turns sound on)."),
                ["title"] = Str("A short title for the player, like «If it fails: error screen» (optional)."),
                ["ids"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Element ids to light up (from board_view); the view moves to them." },
            },
            ["required"] = new JsonArray("text"),
        };
        var present = Target();
        present["steps"] = new JsonObject { ["type"] = "array", ["maxItems"] = 40, ["items"] = step, ["description"] = "The steps in order (an empty list removes the explanation)." };
        yield return tool("board_present",
            "Explain a whiteboard step by step, like a short presentation: each step lights up some elements, moves the view to " +
            "them and shows a caption. The user plays it with «Explicar»; if they have the board open, it starts on its own. " +
            "Replaces the board's previous explanation.", present, ["canvas", "steps"]);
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

    /// <summary>Lo que se le dice al agente de los elementos que no tocó por ser de la persona.</summary>
    static string UserDrawn(IReadOnlyList<string> ids) =>
        $"Not changed: {string.Join(", ", ids)}. The user drew these elements (or their labels): never change or delete the " +
        "user's drawing without asking. Ask the user in the conversation first, and only if they agree, send those changes " +
        "again with \"confirmed\": true.";

    /// <summary>
    /// Por qué la Console no puede mostrar pizarras, para decírselo al agente (en inglés, como los demás mensajes de las
    /// herramientas); null si puede.
    /// </summary>
    internal static string? Hidden(LiveIssue issue) => issue switch
    {
        // Una página sola que se cayó no es de toda la Console: las demás pizarras se siguen viendo.
        LiveIssue.None or LiveIssue.PageFailed => null,
        LiveIssue.OtherSystem => "Claupet Console can't show whiteboards on this system yet (only on Windows for now)",
        LiveIssue.NoWebView2 => "Claupet Console can't show whiteboards on this computer: Microsoft WebView2 isn't installed",
        LiveIssue.NoEngine => "Claupet Console can't show whiteboards on this computer: the system web engine (WebKitGTK on Linux) isn't installed",
        LiveIssue.Files => "Claupet Console can't show whiteboards right now: it couldn't prepare the whiteboard files",
        _ => "Claupet Console can't show whiteboards right now: the web view couldn't start (the user can retry)",
    };

    /// <summary>Lo que se suma a lo que dibujó o cambió el agente si la Console no lo puede mostrar.</summary>
    static string Unseen(string? hidden) => hidden is null ? "" : $" Note: {hidden}, so the user won't see this change live; it is saved in the canvas.";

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
                // La imagen en vivo, si la Console la tiene abierta (y la puede mostrar); si no, la última que guardó.
                var hidden = Hidden(store.BoardsOff());
                var image = (hidden is null ? store.Capture(doc.Id, board.Id, "all", null, TimeSpan.FromSeconds(3)) : null)
                    ?? (CanvasBoard.IsPreview(board.Preview) ? board.Preview![CanvasBoard.PreviewPrefix.Length..] : null);
                var note = hidden is null
                    ? image is null ? " (no image yet: the user hasn't opened it since the last change)" : ""
                    : image is null ? $" (no image: {hidden})" : $" (last saved image; {hidden}, so changes won't show live)";
                var text = $"Board {doc.Id}/{board.Id} \"{doc.Title}\" v{doc.Version}, {CanvasBoard.Count(board.Content)} elements{note}:\n" + CanvasBoardScene.Describe(board.Content);
                return (text, image);
            }
            case "board_screenshot":
            {
                var of = Arg(args, "of") ?? "view";
                if (of is not ("view" or "all" or "selection" or "area")) throw new CanvasException("of puede ser view, all, selection o area.");
                var area = AreaOf(args, "area");
                if (of == "area" && area is null) throw new CanvasException("of=area necesita area (x, y, width, height).");
                if (store.Load(id) is null) throw new CanvasException($"No hay un canvas {id}. Use canvas_list.");
                // Donde no se puede mostrar, no se le pide a la Console (no respondería) ni se espera.
                if (Hidden(store.BoardsOff()) is { } hidden) return ($"No screenshot: {hidden}. Use board_view for its elements.", null);
                var image = store.Capture(id, section, of, area, TimeSpan.FromSeconds(8));
                return image is null
                    ? ("No screenshot: the user doesn't have that board open in Claupet Console right now (or nothing is there). Use board_view for its elements.", null)
                    : ($"Screenshot of board {id} ({of}).", image);
            }
            case "board_draw" when Arg(args, "mermaid") is { } mermaid:
            {
                if (args.TryGetProperty("elements", out _)) throw new CanvasException("Send elements or mermaid, not both.");
                return DrawDiagram(id, section, mermaid, Arg(args, "near"), AreaOf(args, "area"), store, author, model);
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
                    var (content, made) = CanvasBoardScene.Draw(current, pieces, who, Arg(args, "near"), AreaOf(args, "area"));
                    ids = made;
                    return content;
                }, author, model);
                return ($"Drew {ids.Count} element(s): {string.Join(", ", ids)}. Canvas {id} is now version {applied?.Doc.Version}.{Unseen(Hidden(store.BoardsOff()))}", null);
            }
            case "board_edit":
            {
                var changes = List(args, "changes").Select(e => new CanvasBoardScene.Change(
                    Text(e, "id") ?? throw new CanvasException("Cada cambio lleva id."), Number(e, "x"), Number(e, "y"), Number(e, "width"),
                    Number(e, "height"), Text(e, "text"), Text(e, "color"), Text(e, "fill"),
                    e.TryGetProperty("delete", out var d) && d.ValueKind == JsonValueKind.True,
                    e.TryGetProperty("confirmed", out var ok) && ok.ValueKind == JsonValueKind.True)).ToList();
                IReadOnlyList<string> ids = [], refused = [];
                var applied = store.UpdateBoard(id, section, current =>
                {
                    var (content, touched, theirs) = CanvasBoardScene.Edit(current, changes, who);
                    (ids, refused) = (touched, theirs);
                    // Si todo era de la persona, no se guarda nada.
                    return touched.Count == 0 ? current : content;
                }, author, model);
                var done = $"Changed {ids.Count} element(s): {string.Join(", ", ids)}. Canvas {id} is now version {applied?.Doc.Version}.{Unseen(Hidden(store.BoardsOff()))}";
                // Lo de la persona que no se tocó vuelve como error, junto con lo que sí se hizo, para que el agente le pregunte.
                if (refused.Count > 0) throw new CanvasException((ids.Count == 0 ? "Nothing was changed." : done) + " " + UserDrawn(refused));
                return (done, null);
            }
            case "board_present":
            {
                var steps = List(args, "steps").Select(e => e.ValueKind != JsonValueKind.Object
                    ? throw new CanvasException("Cada paso es un objeto con text (y title e ids si van).")
                    : new CanvasBoardScene.Step(
                        Text(e, "text") ?? throw new CanvasException("Cada paso lleva text (lo que se dice)."), Text(e, "title"),
                        e.TryGetProperty("ids", out var ids) && ids.ValueKind == JsonValueKind.Array
                            ? [.. ids.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!)]
                            : null)).ToList();
                var applied = store.UpdateBoard(id, section, current => CanvasBoardScene.Present(current, steps, who), author, model);
                var unseen = Unseen(Hidden(store.BoardsOff()));
                return (steps.Count == 0
                    ? $"Removed the explanation. Canvas {id} is now version {applied?.Doc.Version}.{unseen}"
                    : $"Saved an explanation with {steps.Count} step(s). The user plays it with «Explicar» (it starts on its own if they have the board open). Canvas {id} is now version {applied?.Doc.Version}.{unseen}", null);
            }
            default:
                throw new CanvasException($"Unknown tool: {tool}");
        }
    }

    /// <summary>
    /// Cuánto espera board_draw con mermaid a que la Console lo dibuje, si tiene una Console abierta que puede mostrar
    /// pizarras (internal: las pruebas lo acortan).
    /// </summary>
    internal static TimeSpan DiagramWait = TimeSpan.FromSeconds(8);

    /// <summary>
    /// Un diagrama Mermaid: el conversor está en la página de la pizarra, así que el diagrama queda esperando en la escena y
    /// lo dibuja la Console que tiene esa pizarra abierta (CanvasBoard.ApplyDiagram), como un cambio de este agente. Si hay
    /// una Console abierta con esa pizarra abierta (lo que anota, CanvasStore.BoardOpen), se espera un rato su respuesta:
    /// dibujado, se devuelven sus ids; con un error, se quita y se le dice al agente para que lo corrija. Si no la tiene
    /// abierta, se responde al instante que queda esperando y se dibuja al abrirla (también si no responde a tiempo).
    /// </summary>
    static (string Text, string? Png) DrawDiagram(string id, string? section, string code, string? near, (double X, double Y, double W, double H)? area,
        CanvasStore store, string? author, string? model)
    {
        var who = author ?? "Agent";
        var diagram = "";
        var applied = store.UpdateBoard(id, section, current =>
        {
            var (content, made) = CanvasBoardScene.AddDiagram(current, code, who, model, near, area);
            diagram = made;
            return content;
        }, author, model) ?? throw new CanvasException("The Mermaid diagram couldn't be saved.");
        var board = applied.Sections.FirstOrDefault() ?? section;
        var hidden = Hidden(store.BoardsOff());
        CanvasBoardScene.DiagramStatus? status = null;
        // Una Console que no anota sus pizarras abiertas (null: una versión anterior) se espera igual.
        if (board is not null && hidden is null && store.BoardOpen(id, board) != false)
        {
            var until = DateTime.UtcNow + DiagramWait;
            while (true)
            {
                status = store.Load(id)?.Section(board) is { } now ? CanvasBoardScene.StatusOf(now.Content, diagram) : null;
                if (status is not { Pending: true } || DateTime.UtcNow >= until) break;
                Thread.Sleep(150);
            }
        }
        if (status is { Error: { } error })
        {
            // No se dibujó nada: se quita de la pizarra y el agente lo corrige.
            store.UpdateBoard(id, board, current => CanvasBoardScene.DropDiagram(current, diagram), author, model);
            throw new CanvasException($"The Mermaid diagram has an error, so nothing was drawn: {error.TrimEnd('.')}. Fix it and call board_draw again.");
        }
        var version = store.Load(id)?.Version ?? applied.Doc.Version;
        if (status is { Pending: false, Ids.Count: > 0 } drawn)
            return ($"Drew the Mermaid diagram ({drawn.Ids.Count} element(s)): {string.Join(", ", drawn.Ids)}. Canvas {id} is now version {version}.", null);
        var where = hidden is null
            ? "Claupet Console draws it as editable elements when the user opens this board (it isn't open now)"
            : $"{hidden}, so it is drawn as editable elements when the user opens this board in a Claupet Console that can show it";
        return ($"Saved the Mermaid diagram {diagram}: {where}. Its syntax is checked then; board_view tells if it is still waiting or had an error. Canvas {id} is now version {version}.", null);
    }
}
