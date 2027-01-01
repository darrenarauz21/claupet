using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// Claupet Canvas como servidor MCP (Model Context Protocol) por stdio: «Claupet --canvas-mcp». Así cualquier agente o
/// app con MCP (Claude Code, Codex, Gemini CLI, Copilot CLI, Claude Desktop, Cursor…), con el modelo y el proveedor que
/// sea, crea, lee y edita los canvas que la persona ve en vivo en Claupet Console. Un mensaje JSON-RPC por línea.
/// Los textos de las herramientas van en inglés: son para el modelo, no para la persona.
/// </summary>
static class CanvasMcp
{
    public const string Flag = "--canvas-mcp";
    public const string Name = "claupet-canvas";
    /// <summary>Quién edita (lo pone Claupet al abrir el agente); si no está, el nombre que da el cliente MCP.</summary>
    public const string AuthorVariable = "CLAUPET_CANVAS_AUTHOR";
    public const string FolderVariable = "CLAUPET_CANVAS_FOLDER";
    const string Protocol = "2025-06-18";

    /// <summary>
    /// Las que se usan sin preguntar (no salen del canvas ni de los planes del proyecto). canvas_export escribe archivos: esa se pregunta.
    /// </summary>
    public static readonly string[] SafeTools = ["canvas_list", "canvas_read", "canvas_create", "canvas_edit", "canvas_open", .. BoardTools.Names, .. PlanTools.Names, .. SpecialistTools.Names, .. SessionTools.Names, .. ProgressTools.Names, .. AlertTools.Names];

    const string Instructions =
        "Claupet Canvas is a shared, live document the user sees in Claupet Console while you edit it. Use it when the user " +
        "asks for a canvas, document, artifact, report, page, app, diagram or anything worth keeping and iterating on. " +
        "A canvas is a list of typed sections (markdown, code, html, diagram, svg, data, image, plan, board, embed), each with a short id (s1, s2…). " +
        "A canvas has a type: document (the default), desk (HTML/SVG screens on a design desk) or board (a full-screen whiteboard); " +
        "an 'embed' section shows another canvas inside a document. " +
        "Workflow: canvas_create (or canvas_list + canvas_read), then canvas_edit with small operations instead of rewriting " +
        "everything: 'edit' (find/replace exact text) for changes, 'insert' for new sections, 'replace' only for full rewrites. " +
        "Read the canvas again before editing if the user may have changed it. Answer the user's comments with op 'comment' " +
        "(parent = comment id) and mark them 'resolve' when done. " + BoardTools.Instructions + PlanTools.Instructions + SpecialistTools.Instructions + SessionTools.Instructions + ProgressTools.Instructions + AlertTools.Instructions +
        // Las reglas de la coordinación (Workspace): así las tiene cualquier agente con este servidor, también fuera de Claupet.
        "\nShared folders: " + Workspace.Rules;

    public static int Run()
    {
        var store = CanvasStore.Default;
        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        var server = new Server(store, Environment.GetEnvironmentVariable(AuthorVariable), Environment.GetEnvironmentVariable(FolderVariable) ?? Environment.CurrentDirectory,
            Environment.GetEnvironmentVariable(CanvasAgentModel.Variable));
        while (input.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (server.Handle(line) is { } reply) output.WriteLine(reply);
        }
        return 0;
    }

    /// <summary>La lógica del servidor sin la entrada y la salida (las pruebas le hablan directo).</summary>
    internal sealed class Server(CanvasStore store, string? author, string? folder, string? session = null)
    {
        string? _author = author;

        public string? Author => _author;

        /// <summary>El modelo con que trabaja ahora la sesión que abrió este servidor (lo anota la Console), o null.</summary>
        string? Model => CanvasAgentModel.Read(session);

        /// <summary>
        /// Si la pizarra está encendida (Ajustes › Canvas): se lee en cada llamada, así el cambio vale sin reiniciar al
        /// agente. La pizarra del proyecto (board_read y board_add, de SessionTools) es otra cosa y no depende de esto.
        /// </summary>
        internal Func<bool> BoardsEnabled { get; init; } = () => CanvasOptions.Load().Boards;

        /// <summary>
        /// Con la pizarra apagada, ninguna operación crea una sección de pizarra: ni insertarla ni cambiar otra a ese tipo
        /// (canvas_edit, o las secciones de canvas_create). Las que ya están en un documento no se tocan.
        /// </summary>
        void RefuseNewBoards(IEnumerable<CanvasOp>? ops)
        {
            if (ops?.Any(op => op.Op is "insert" or "replace" && op.Kind == CanvasKinds.Board) == true && !BoardsEnabled())
                throw new CanvasException(CanvasOptions.BoardsOffCreate);
        }

        /// <summary>Atiende una línea; devuelve la respuesta, o null si era una notificación.</summary>
        public string? Handle(string line)
        {
            JsonNode? id = null;
            try
            {
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                if (root.TryGetProperty("id", out var idElement)) id = JsonNode.Parse(idElement.GetRawText());
                var method = root.TryGetProperty("method", out var m) ? m.GetString() ?? "" : "";
                var parameters = root.TryGetProperty("params", out var p) ? p : default;
                if (id is null) return null; // notificaciones: initialized, cancelled… nada que responder
                return Result(id, Dispatch(method, parameters));
            }
            catch (JsonException) { return Error(id, JsonRpcException.ParseError, "Parse error"); }
            catch (JsonRpcException ex) { return Error(id, ex.Code, ex.Message); }
            catch (Exception ex) { return Error(id, JsonRpcException.InternalError, ex.Message); }
        }

        JsonNode Dispatch(string method, JsonElement p) => method switch
        {
            "initialize" => Initialize(p),
            "ping" => new JsonObject(),
            "tools/list" => new JsonObject { ["tools"] = Tools() },
            "tools/call" => Call(p),
            "resources/list" => Resources(),
            "resources/read" => ReadResource(p),
            "resources/templates/list" => new JsonObject { ["resourceTemplates"] = new JsonArray() },
            "prompts/list" => new JsonObject { ["prompts"] = new JsonArray() },
            _ => throw new JsonRpcException(JsonRpcException.MethodNotFound, $"Method not found: {method}"),
        };

        JsonObject Initialize(JsonElement p)
        {
            if (_author is null && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("clientInfo", out var client) && client.TryGetProperty("name", out var name))
                _author = ClientName(name.GetString());
            var version = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("protocolVersion", out var v) && v.GetString() is { Length: > 0 } asked ? asked : Protocol;
            return new JsonObject
            {
                ["protocolVersion"] = version,
                ["capabilities"] = new JsonObject { ["tools"] = new JsonObject(), ["resources"] = new JsonObject() },
                ["serverInfo"] = new JsonObject { ["name"] = Name, ["title"] = "Claupet Canvas", ["version"] = typeof(CanvasMcp).Assembly.GetName().Version?.ToString(3) ?? "1.0.0" },
                ["instructions"] = Instructions,
            };
        }

        /// <summary>El nombre del cliente MCP como se muestra («claude-code» → «Claude Code»).</summary>
        internal static string? ClientName(string? raw) => raw?.ToLowerInvariant() switch
        {
            null or "" => null,
            var n when n.Contains("claude-code") || n == "claude code" => "Claude Code",
            var n when n.Contains("claude") => "Claude",
            var n when n.Contains("codex") => "Codex",
            var n when n.Contains("gemini") => "Gemini CLI",
            var n when n.Contains("copilot") => "Copilot",
            var n when n.Contains("opencode") => "OpenCode",
            var n when n.Contains("cursor") => "Cursor",
            _ => raw,
        };

        // ── Herramientas ────────────────────────────────────────────────────────────────────

        static JsonArray Tools() =>
        [
            Tool("canvas_list", "List the user's canvases (id, title, version, last editor), newest first.", new JsonObject()),
            Tool("canvas_create",
                "Create a new canvas, optionally with its first sections, and show it to the user. Returns the canvas as you would read it.",
                new JsonObject
                {
                    ["title"] = Str("Canvas title."),
                    ["sections"] = new JsonObject { ["type"] = "array", ["description"] = "Initial sections, in order.", ["items"] = SectionSchema() },
                    ["open"] = new JsonObject { ["type"] = "boolean", ["description"] = "Tell the user in Claupet Console it is ready, with a button to open it, when your turn ends (default true)." },
                    ["plan"] = Str("Path of a *.plan.json this canvas is about: links them, so the user can jump to the plan's details (optional)."),
                    ["type"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = new JsonArray([.. CanvasTypes.All.Select(t => (JsonNode)t)]),
                        ["description"] = "document (sections, the default), desk (a design desk of HTML/SVG screens, opened full screen) or board (a full-screen whiteboard: one board section).",
                    },
                }, ["title"]),
            Tool("canvas_read",
                "Read a canvas: every section wrapped in <section id kind language title> tags with its exact content, plus open comments. " +
                "Use the ids and the exact text in canvas_edit.",
                new JsonObject { ["id"] = Str("Canvas id."), ["version"] = new JsonObject { ["type"] = "integer", ["description"] = "An older version (optional)." } }, ["id"]),
            Tool("canvas_edit",
                "Apply operations to a canvas atomically (all or nothing). Ops: " +
                "insert {kind, language?, title?, content, after?: section id | 'start'} · " +
                "edit {id, find, replace, all?} (find must be the exact current text and unique unless all) · " +
                "replace {id, content?, title?, language?, kind?} · append {id, content} · delete {id} · move {id, after} · " +
                "title {title} · comment {section, text, quote?, parent?} · resolve {id: comment id} · " +
                "plan {content: path of the *.plan.json this canvas is about, shown in Claupet's Projects; empty to unlink}. " +
                "Kinds: markdown, code (language), html (full page/app, runs sandboxed), diagram (language: mermaid), svg, data (language: json|csv), image (https URL, file path or data URI), plan (a plan JSON: same format as plan_create; drawn as summary, board and timeline), " +
                "board (a whiteboard the user draws on: an Excalidraw scene JSON {type: 'excalidraw', elements: [...], appState: {}, files: {}}; empty content makes an empty board), " +
                "embed (another canvas shown inside this one, by reference: content is its id, e.g. a desk or a board).",
                new JsonObject
                {
                    ["id"] = Str("Canvas id."),
                    ["ops"] = new JsonObject { ["type"] = "array", ["minItems"] = 1, ["items"] = OpSchema() },
                    ["base_version"] = new JsonObject { ["type"] = "integer", ["description"] = "Version you read; rejects the edit if the canvas changed since (optional)." },
                }, ["id", "ops"]),
            Tool("canvas_export",
                "Export a canvas as markdown, html (standalone page), json, pdf or docx (Word). With an absolute path, writes the file there; without, returns the text (pdf, docx and html with Mermaid diagrams need a path).",
                new JsonObject
                {
                    ["id"] = Str("Canvas id."),
                    ["format"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. CanvasExport.Formats.Select(f => (JsonNode)f)]) },
                    ["path"] = Str("Absolute file path to write (optional)."),
                }, ["id", "format"]),
            Tool("canvas_open", "Tell the user in Claupet Console that a canvas is ready, with a button to open it (shown when your turn ends).", new JsonObject { ["id"] = Str("Canvas id.") }, ["id"]),
            // La pizarra: ver, dibujar y cambiar elementos (Core/Canvas/BoardTools.cs).
            .. BoardTools.Tools(Tool),
            .. PlanTools.Tools(),
            // El avance de los trabajos largos (Core/ProgressTools.cs), en la pestaña Avance.
            .. ProgressTools.Tools(),
            // Las alertas a la persona (Core/AlertTools.cs), en el equipo y en el teléfono.
            .. AlertTools.Tools(),
            // Los especialistas (Core/SpecialistTools.cs) y las otras sesiones con la pizarra del proyecto (Core/SessionTools.cs).
            .. SpecialistTools.Tools().Concat(SessionTools.Tools()).Select(t => (JsonNode)Tool(t.Name, t.Description,
                new JsonObject([.. t.Args.Select(a => new KeyValuePair<string, JsonNode?>(a.Name, Str(a.Description)))]),
                [.. t.Args.Where(a => a.Required).Select(a => a.Name)])),
        ];

        static JsonObject Tool(string name, string description, JsonObject properties, string[]? required = null)
        {
            var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
            if (required is not null) schema["required"] = new JsonArray([.. required.Select(r => (JsonNode)r)]);
            return new JsonObject { ["name"] = name, ["description"] = description, ["inputSchema"] = schema };
        }

        static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };

        static JsonObject KindSchema() => new() { ["type"] = "string", ["enum"] = new JsonArray([.. CanvasKinds.All.Select(k => (JsonNode)k)]) };

        static JsonObject SectionSchema() => new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["kind"] = KindSchema(),
                ["language"] = Str("code: python, csharp…; diagram: mermaid; data: json or csv."),
                ["title"] = Str("Optional section title."),
                ["content"] = Str("The section content."),
            },
            ["required"] = new JsonArray("kind", "content"),
        };

        static JsonObject OpSchema() => new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["op"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. CanvasOp.Names.Select(n => (JsonNode)n)]) },
                ["id"] = Str("Section id (comment id for resolve)."),
                ["after"] = Str("Section id to insert/move after, or 'start'. Omit to add at the end."),
                ["kind"] = KindSchema(),
                ["language"] = Str("Language for code, diagram or data."),
                ["title"] = Str("Section title, or canvas title for op 'title'."),
                ["content"] = Str("Content for insert, replace, append; the plan path for op 'plan'."),
                ["find"] = Str("Exact text to find (op edit)."),
                ["replace"] = Str("Replacement text (op edit)."),
                ["all"] = new JsonObject { ["type"] = "boolean", ["description"] = "Replace every occurrence (op edit)." },
                ["section"] = Str("Section id (op comment)."),
                ["text"] = Str("Comment text."),
                ["quote"] = Str("Exact text the comment is about (optional)."),
                ["parent"] = Str("Comment id this replies to (optional)."),
            },
            ["required"] = new JsonArray("op"),
        };

        JsonObject Call(JsonElement p)
        {
            var name = p.TryGetProperty("name", out var n) ? n.GetString() : null;
            var args = p.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;
            try
            {
                // La pizarra, que en board_view también devuelve su imagen. Apagada en Ajustes › Canvas, se le dice al agente.
                if (BoardTools.Names.Contains(name))
                {
                    if (!BoardsEnabled()) return Text(CanvasOptions.BoardsOff, error: true);
                    var (text, png) = BoardTools.Run(name!, args, store, _author, Model);
                    var result = Text(text, error: false);
                    if (png is not null) ((JsonArray)result["content"]!).Add(new JsonObject { ["type"] = "image", ["data"] = png, ["mimeType"] = "image/png" });
                    return result;
                }
                return Text(Run(name ?? "", args), error: false);
            }
            // Lo que el modelo hizo mal vuelve como resultado con error (para que lo corrija), no como error del protocolo.
            catch (CanvasException ex) { return Text(ex.Message, error: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return Text(ex.Message, error: true); }
        }

        string Run(string tool, JsonElement args)
        {
            switch (tool)
            {
                case "canvas_list":
                {
                    var list = store.List();
                    if (list.Count == 0) return "No canvases yet. Create one with canvas_create.";
                    return string.Join('\n', list.Select(c => $"{c.Id}  {c.Type}  v{c.Version}  {c.Sections} sections  \"{c.Title}\"  updated {c.Updated:yyyy-MM-dd HH:mm}" + (c.LastAuthor is { } la ? $" by {CanvasJson.AuthorLabel(la)}" : "")));
                }
                case "canvas_create":
                {
                    // Una pizarra o una mesa de trabajo, con la pizarra apagada en Ajustes › Canvas: se le dice al agente.
                    if (Arg(args, "type") is CanvasTypes.Board or CanvasTypes.Desk && !BoardsEnabled()) throw new CanvasException(CanvasOptions.BoardsOffCreate);
                    var sections = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("sections", out var s) && s.ValueKind == JsonValueKind.Array
                        ? CanvasOp.ParseAll(s).Select(op => op with { Op = "insert" }).ToList() : null;
                    RefuseNewBoards(sections);
                    var model = Model;
                    var doc = store.Create(Arg(args, "title"), _author, sections, folder, model, Arg(args, "type"));
                    if (Arg(args, "plan") is { } plan) doc = store.Apply(doc.Id, [new CanvasOp("plan", Content: plan)], _author, model: model).Doc;
                    if (!(args.ValueKind == JsonValueKind.Object && args.TryGetProperty("open", out var open) && open.ValueKind == JsonValueKind.False))
                        store.RequestOpen(doc.Id, session, _author);
                    return $"Created canvas {doc.Id} (Claupet Console tells the user it is ready when your turn ends).\n\n" + CanvasExport.ForAgent(doc);
                }
                case "canvas_read":
                {
                    var id = Required(args, "id");
                    var doc = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("version", out var v) && v.TryGetInt32(out var version)
                        ? store.LoadVersion(id, version) ?? throw new CanvasException($"Version {version} of {id} is not available.")
                        : store.Load(id) ?? throw new CanvasException($"No canvas {id}. Use canvas_list.");
                    return CanvasExport.ForAgent(doc);
                }
                case "canvas_edit":
                {
                    var id = Required(args, "id");
                    if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("ops", out var opsElement))
                        throw new CanvasException("Missing ops.");
                    // Algunos clientes mandan el arreglo como texto JSON.
                    using var parsed = opsElement.ValueKind == JsonValueKind.String ? JsonDocument.Parse(opsElement.GetString()!) : null;
                    var ops = CanvasOp.ParseAll(parsed?.RootElement ?? opsElement);
                    RefuseNewBoards(ops);
                    int? baseVersion = args.TryGetProperty("base_version", out var b) && b.TryGetInt32(out var bv) ? bv : null;
                    var applied = store.Apply(id, ops, _author, baseVersion, Model);
                    return $"OK: {applied.Summary}. Canvas {id} is now version {applied.Doc.Version}. Sections: " +
                        string.Join(", ", applied.Doc.Sections.Select(x => $"{x.Id} ({x.Kind}{(x.Title is { } t ? $": {t}" : "")})"));
                }
                case "canvas_export":
                {
                    var id = Required(args, "id");
                    var format = Required(args, "format").ToLowerInvariant();
                    // Con lo que tiene insertado (otras mesas, pizarras o documentos), como se ve.
                    var doc = store.Expanded(store.Load(id) ?? throw new CanvasException($"No canvas {id}."));
                    if (Arg(args, "path") is not { } path)
                        return format == "html" && CanvasExport.CarriesMermaid(doc)
                            ? throw new CanvasException("This HTML page carries the Mermaid library to draw its diagrams (about 6 MB): pass an absolute path to write it to a file.")
                            : CanvasExport.To(format, doc);
                    if (!Path.IsPathFullyQualified(path)) throw new CanvasException("path must be absolute.");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    CanvasExport.Save(format, doc, path);
                    return $"Wrote {path}.";
                }
                case "canvas_open":
                {
                    var id = Required(args, "id");
                    if (store.Load(id) is null) throw new CanvasException($"No canvas {id}.");
                    store.RequestOpen(id, session, _author);
                    return $"Claupet Console tells the user that canvas {id} is ready (when your turn ends); they open it from there.";
                }
                default:
                    // Los planes del proyecto (Core/PlanTools.cs): en la carpeta de la sesión.
                    if (PlanTools.Names.Contains(tool)) return PlanTools.Run(tool, args, folder ?? Environment.CurrentDirectory, _author);
                    // El avance de un trabajo largo, con la clave de esta sesión.
                    if (ProgressTools.Names.Contains(tool)) return ProgressTools.Run(tool, args, session, folder ?? Environment.CurrentDirectory);
                    // Una alerta a la persona, con el nombre de esta sesión y de este agente.
                    if (AlertTools.Names.Contains(tool)) return AlertTools.Run(tool, args, session, folder ?? Environment.CurrentDirectory, _author);
                    // Los especialistas: la corrida va en este proceso, con la carpeta, la clave y la cuenta de esta sesión.
                    var caller = new SpecialistTools.Caller(folder ?? Environment.CurrentDirectory, session, Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"));
                    if (SpecialistTools.Names.Contains(tool)) return SpecialistTools.Run(tool, args, caller);
                    // Las otras sesiones y la pizarra del proyecto.
                    if (SessionTools.Names.Contains(tool)) return SessionTools.Run(tool, args, caller, store, _author);
                    throw new JsonRpcException(JsonRpcException.InvalidParams, $"Unknown tool: {tool}");
            }
        }

        static string? Arg(JsonElement args, string name) =>
            args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

        static string Required(JsonElement args, string name) => Arg(args, name) ?? throw new CanvasException($"Missing {name}.");

        static JsonObject Text(string text, bool error) => new()
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
            ["isError"] = error,
        };

        // ── Recursos: cada canvas, para los clientes que los leen así ──────────────────────────

        JsonObject Resources() => new()
        {
            ["resources"] = new JsonArray([.. store.List().Select(c => (JsonNode)new JsonObject
            {
                ["uri"] = $"canvas://{c.Id}",
                ["name"] = c.Title,
                ["mimeType"] = "text/plain",
                ["description"] = $"Claupet canvas, version {c.Version}, {c.Sections} sections",
            })]),
        };

        JsonObject ReadResource(JsonElement p)
        {
            var uri = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("uri", out var u) ? u.GetString() ?? "" : "";
            if (!uri.StartsWith("canvas://", StringComparison.Ordinal)) throw new JsonRpcException(JsonRpcException.InvalidParams, "Unknown resource");
            var doc = store.Load(uri["canvas://".Length..]) ?? throw new JsonRpcException(JsonRpcException.InvalidParams, "No such canvas");
            return new JsonObject { ["contents"] = new JsonArray(new JsonObject { ["uri"] = uri, ["mimeType"] = "text/plain", ["text"] = CanvasExport.ForAgent(doc) }) };
        }

        static string Result(JsonNode id, JsonNode result) =>
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString();

        static string Error(JsonNode? id, int code, string message) =>
            new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } }.ToJsonString();
    }

    // ── Para los agentes y las apps ─────────────────────────────────────────────────────────

    /// <summary>El ejecutable de Claupet que corre el servidor (el que está abierto ahora).</summary>
    public static string? Command => Environment.ProcessPath is { } path && !Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? path : null;

    /// <summary>
    /// La configuración para Claude Code (--mcp-config), en un archivo junto a los canvas: un JSON en la línea de comandos
    /// no sobrevive a cmd.exe (claude.cmd). Null si no se pudo escribir.
    /// </summary>
    public static string? ClaudeConfigFile(string author, string? folder) => ClaudeConfigFile(author, folder, ExtensionMcp.Servers());

    /// <summary>
    /// extra: los servidores de las extensiones (la ranura «mcp»); sus claves quedan en este archivo, en la carpeta de datos
    /// de la persona. canvas: si va el de Claupet (un especialista puede quitarlo). tag: lo que distingue el archivo de un
    /// especialista del de una sesión común. session: la clave de la sesión (CanvasAgentModel), para que cada cambio lleve
    /// su modelo; con ella el archivo es de esa sesión (los de hace más de una semana se borran). Null si no hay servidores
    /// o no se pudo escribir.
    /// </summary>
    internal static string? ClaudeConfigFile(string author, string? folder, IReadOnlyList<McpServer> extra, bool canvas = true, string? tag = null, string? session = null)
    {
        if (Command is not { } command) return null;
        var servers = new JsonObject();
        if (canvas)
            servers[Name] = new JsonObject
            {
                ["type"] = "stdio",
                ["command"] = command,
                ["args"] = new JsonArray(Flag),
                ["env"] = Env(author, folder, session),
            };
        foreach (var server in extra)
            servers[server.Name] = server.Type == McpServerSpec.Http
                ? new JsonObject { ["type"] = "http", ["url"] = server.Url, ["headers"] = Object(server.Headers) }
                : new JsonObject { ["type"] = "stdio", ["command"] = server.Command, ["args"] = ListOf(server.Args), ["env"] = Object(server.Env) };
        if (servers.Count == 0) return null;
        var config = new JsonObject { ["mcpServers"] = servers };
        try
        {
            var dir = DataFolder.In("Canvas", "mcp");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "claude-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(author + "|" + folder + "|" + tag + "|" + session)))[..10].ToLowerInvariant() + ".json");
            File.WriteAllText(file, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            // Con una clave por sesión, cada sesión deja su archivo: los viejos (Claude Code ya los leyó al abrir) se borran.
            if (session is not null)
                foreach (var old in new DirectoryInfo(dir).EnumerateFiles("claude-*.json").Where(f => DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromDays(7)).ToList())
                    old.Delete();
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); return null; }
    }

    /// <summary>
    /// Lo que se le agrega a Claude Code: los servidores, las herramientas que van sin preguntar (las seguras del canvas y
    /// los servidores que un especialista marcó así) y, con un especialista, sus instrucciones.
    /// </summary>
    public static IEnumerable<string> ClaudeArguments(string? folder, Specialist? specialist = null, string? session = null) =>
        ClaudeArguments(folder, specialist, ExtensionMcp.Servers(), session);

    internal static IEnumerable<string> ClaudeArguments(string? folder, Specialist? specialist, IReadOnlyList<McpServer> all, string? session = null)
    {
        var servers = Specialists.ServersFor(specialist, all);
        var canvas = Specialists.UsesCanvas(specialist);
        var args = new List<string>();
        if (ClaudeConfigFile("Claude Code", folder, servers, canvas, specialist?.Id, session) is { } file)
        {
            args.AddRange(["--mcp-config", file]);
            var allowed = (canvas ? SafeTools.Select(t => $"mcp__{Name}__{t}") : [])
                .Concat(servers.Where(s => specialist is not null && !specialist.AsksFor(s.Name)).Select(s => $"mcp__{s.Name}")).ToList();
            if (allowed.Count > 0) args.AddRange(["--allowedTools", string.Join(',', allowed)]);
        }
        if (specialist is not null && Specialists.PromptFile(specialist) is { } prompt) args.AddRange(["--append-system-prompt-file", prompt]);
        return args;
    }

    /// <summary>
    /// Lo que va antes de «app-server» en Codex: «-c» con la tabla del servidor en TOML. Comillas simples (cadenas
    /// literales de TOML): la ruta de Windows no necesita escapes y no hay comillas dobles que cmd.exe rompa.
    /// </summary>
    public static IEnumerable<string> CodexArguments(string? folder, Specialist? specialist = null, string? session = null) =>
        CodexArguments(folder, Specialists.ServersFor(specialist, ExtensionMcp.Servers()), Specialists.UsesCanvas(specialist), session);

    internal static IEnumerable<string> CodexArguments(string? folder, IReadOnlyList<McpServer> extra, bool canvas = true, string? session = null)
    {
        if (Command is not { } command || command.Contains('\'') || (folder?.Contains('\'') ?? false)) return [];
        var key = "mcp_servers.claupet_canvas";
        // La clave de la sesión es hexadecimal (CanvasAgentModel.NewKey): va tal cual en la cadena literal.
        var env = $"{{{AuthorVariable}='Codex'" + (folder is null ? "" : $",{FolderVariable}='{folder}'")
            + (session is { } s && s.All(char.IsAsciiHexDigit) ? $",{CanvasAgentModel.Variable}='{s}'" : "") + "}";
        List<string> args = canvas ? ["-c", $"{key}.command='{command}'", "-c", $"{key}.args=['{Flag}']", "-c", $"{key}.env={env}"] : [];
        foreach (var server in extra) args.AddRange(CodexServer(server));
        return args;
    }

    /// <summary>
    /// Un servidor de una extensión para Codex, en TOML con cadenas literales. Un valor que no cabe en una cadena
    /// literal o que cmd.exe rompería (comillas, saltos de línea, &amp;, %…) deja ese servidor fuera de Codex; los
    /// demás agentes sí lo reciben.
    /// </summary>
    static IEnumerable<string> CodexServer(McpServer server)
    {
        var values = new[] { server.Command ?? "", server.Url ?? "" }.Concat(server.Args).Concat(server.Env.Values).Concat(server.Headers.Values);
        if (values.Any(v => v.IndexOfAny(['\'', '"', '\r', '\n', '%', '^', '&', '|', '<', '>']) >= 0)) return [];
        static string Table(IReadOnlyDictionary<string, string> map) => "{" + string.Join(",", map.Select(p => $"'{p.Key}'='{p.Value}'")) + "}";
        var key = $"mcp_servers.{server.Name}";
        if (server.Type == McpServerSpec.Http)
            return server.Headers.Count == 0 ? ["-c", $"{key}.url='{server.Url}'"]
                : ["-c", $"{key}.url='{server.Url}'", "-c", $"{key}.http_headers={Table(server.Headers)}"];
        return ["-c", $"{key}.command='{server.Command}'", "-c", $"{key}.args=[{string.Join(",", server.Args.Select(a => $"'{a}'"))}]", "-c", $"{key}.env={Table(server.Env)}"];
    }

    /// <summary>
    /// Los servidores para «session/new» de ACP (Gemini CLI, Copilot CLI…): el de Claupet y los de las extensiones.
    /// http: el agente dijo que acepta servidores por HTTP (mcpCapabilities.http); si no, solo van los stdio.
    /// </summary>
    public static JsonArray AcpServers(string author, string? folder, bool http = false, Specialist? specialist = null, string? session = null) =>
        AcpServers(author, folder, http, Specialists.ServersFor(specialist, ExtensionMcp.Servers()), Specialists.UsesCanvas(specialist), session);

    internal static JsonArray AcpServers(string author, string? folder, bool http, IReadOnlyList<McpServer> extra, bool canvas = true, string? session = null)
    {
        if (Command is not { } command) return [];
        var env = new JsonArray(new JsonObject { ["name"] = AuthorVariable, ["value"] = author });
        if (folder is not null) env.Add(new JsonObject { ["name"] = FolderVariable, ["value"] = folder });
        if (session is not null) env.Add(new JsonObject { ["name"] = CanvasAgentModel.Variable, ["value"] = session });
        var list = canvas ? new JsonArray(new JsonObject { ["name"] = Name, ["command"] = command, ["args"] = new JsonArray(Flag), ["env"] = env }) : [];
        foreach (var server in extra)
            if (server.Type != McpServerSpec.Http)
                list.Add(new JsonObject { ["name"] = server.Name, ["command"] = server.Command, ["args"] = ListOf(server.Args), ["env"] = Pairs(server.Env) });
            else if (http)
                list.Add(new JsonObject { ["type"] = "http", ["name"] = server.Name, ["url"] = server.Url, ["headers"] = Pairs(server.Headers) });
        return list;
    }

    static JsonArray ListOf(IEnumerable<string> items) => [.. items.Select(i => (JsonNode)i)];

    static JsonObject Object(IReadOnlyDictionary<string, string> map) => new(map.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value)));

    static JsonArray Pairs(IReadOnlyDictionary<string, string> map) => [.. map.Select(p => (JsonNode)new JsonObject { ["name"] = p.Key, ["value"] = p.Value })];

    static JsonObject Env(string author, string? folder, string? session = null)
    {
        var env = new JsonObject { [AuthorVariable] = author };
        if (folder is not null) env[FolderVariable] = folder;
        if (session is not null) env[CanvasAgentModel.Variable] = session;
        return env;
    }

    /// <summary>Para otras apps (Claude Desktop, Cursor, VS Code…): el bloque que se pega en su configuración de MCP.</summary>
    public static string ConfigSnippet()
    {
        var server = new JsonObject { ["command"] = Command ?? "Claupet", ["args"] = new JsonArray(Flag) };
        return new JsonObject { ["mcpServers"] = new JsonObject { [Name] = server } }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
