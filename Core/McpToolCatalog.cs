using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>Lo que dice un servidor MCP de una herramienta: su title (si lo tiene) y su descripción.</summary>
sealed record McpToolInfo(string? Title, string? Description);

/// <summary>Un servidor MCP de una extensión: su nombre, el de la extensión (en el idioma de la app), su versión y cómo abrirlo.</summary>
sealed record McpSource(string Server, string Extension, string Version, McpServer Spec);

/// <summary>
/// Los nombres de las herramientas de las extensiones, para los pasos de la Terminal. La primera vez que aparece un paso
/// de un servidor de una extensión habilitada, se le pregunta aparte (se abre como lo abre el agente, con el mismo
/// entorno; solo initialize y tools/list, sin llamar ninguna herramienta, y se cierra) y lo que dice se guarda por
/// versión de la extensión e idioma en «mcp-herramientas.json». Al saberlo, Learned avisa para volver a dibujar. Si no
/// contesta, no se guarda nada y se vuelve a intentar a los 10 minutos. Así una extensión nueva se ve con nombres sin
/// tocar Claupet.
/// </summary>
static class McpToolCatalog
{
    sealed class Entry
    {
        public string Version { get; set; } = "";
        public Dictionary<string, McpToolInfo> Tools { get; set; } = [];
    }

    /// <summary>Cuánto se espera para volver a preguntarle a un servidor que no contestó.</summary>
    static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);
    const int MaxPages = 10;

    static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    static readonly object Gate = new();
    static Dictionary<string, Entry>? _known;
    static IReadOnlyList<McpSource>? _sources;
    static DateTime _sourcesRead;
    static bool _refreshing;
    static readonly HashSet<string> Asking = [];
    static readonly Dictionary<string, DateTime> Failed = [];

    /// <summary>Se supo cómo se llaman las herramientas de un servidor (llega fuera del hilo de la interfaz).</summary>
    public static event Action<string>? Learned;

    /// <summary>Los servidores de las extensiones habilitadas (las pruebas ponen otros).</summary>
    internal static Func<IReadOnlyList<McpSource>> Sources { get; set; } = OnDisk;

    /// <summary>Cómo se le pregunta a un servidor (las pruebas ponen uno falso).</summary>
    internal static Func<McpServer, CancellationToken, Task<Dictionary<string, McpToolInfo>?>> Ask { get; set; } = AskAsync;

    /// <summary>Hay alguna pregunta en curso (las pruebas esperan a que termine antes de empezar otra).</summary>
    internal static bool Busy
    {
        get { lock (Gate) return Asking.Count > 0; }
    }

    static string? _file;

    /// <summary>Dónde se guarda lo sabido (las pruebas ponen otro, y con eso empieza de cero).</summary>
    internal static string File
    {
        get => _file ?? DataFolder.In("mcp-herramientas.json");
        set
        {
            lock (Gate)
            {
                _file = value;
                _known = null;
                _sources = null;
                Asking.Clear();
                Failed.Clear();
            }
        }
    }

    /// <summary>El nombre de la extensión que trae ese servidor; null si no es de una extensión.</summary>
    public static string? ServerName(string server) => Source(server)?.Extension;

    /// <summary>
    /// Lo que se sabe de esa herramienta; null si todavía no se sabe. Si el servidor es de una extensión y no se le
    /// preguntó por esta versión, se le pregunta aparte (una vez a la vez).
    /// </summary>
    public static McpToolInfo? Tool(string server, string tool)
    {
        if (Source(server) is not { } source) return null;
        lock (Gate)
        {
            _known ??= Load();
            if (_known.TryGetValue(server, out var entry) && entry.Version == source.Version)
                return entry.Tools.GetValueOrDefault(tool);
            if (Failed.TryGetValue(server, out var when) && DateTime.UtcNow - when < RetryAfter) return null;
            if (!Asking.Add(server)) return null;
        }
        _ = Task.Run(async () =>
        {
            Dictionary<string, McpToolInfo>? tools = null;
            try
            {
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                tools = await Ask(source.Spec, stop.Token);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorLog.Write(ex); }
            finally
            {
                lock (Gate)
                {
                    Asking.Remove(server);
                    // Solo lo que contestó se guarda; si no, se vuelve a intentar más tarde.
                    if (tools is null) Failed[server] = DateTime.UtcNow;
                    else
                    {
                        Failed.Remove(server);
                        _known ??= Load();
                        _known[server] = new Entry { Version = source.Version, Tools = tools };
                        Save(_known);
                    }
                }
            }
            if (tools is { Count: > 0 }) Learned?.Invoke(server);
        });
        return null;
    }

    /// <summary>
    /// El servidor de una extensión por su nombre. La primera vez se lee la lista de extensiones; después se relee aparte
    /// a lo sumo cada 30 s si aparece un servidor que no está (una recién instalada), sin frenar la interfaz.
    /// </summary>
    static McpSource? Source(string server)
    {
        IReadOnlyList<McpSource> sources;
        var refresh = false;
        lock (Gate)
        {
            if (_sources is null)
            {
                _sources = ReadSources();
                _sourcesRead = DateTime.UtcNow;
            }
            sources = _sources;
            if (!_refreshing && DateTime.UtcNow - _sourcesRead > TimeSpan.FromSeconds(30) && sources.All(s => s.Server != server))
                refresh = _refreshing = true;
        }
        if (refresh)
            _ = Task.Run(() =>
            {
                var fresh = ReadSources();
                lock (Gate)
                {
                    _sources = fresh;
                    _sourcesRead = DateTime.UtcNow;
                    _refreshing = false;
                }
            });
        return sources.FirstOrDefault(s => s.Server == server);
    }

    static IReadOnlyList<McpSource> ReadSources()
    {
        try { return Sources(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write(ex);
            return [];
        }
    }

    static IReadOnlyList<McpSource> OnDisk()
    {
        var list = new List<McpSource>();
        foreach (var (ext, value) in ExtensionsOnDisk.Enabled(ExtensionSlots.Mcp))
            foreach (var spec in ext.Manifest.Mcp)
            {
                if (list.Any(s => s.Server == spec.Name)) continue;
                // Por versión y por idioma: el servidor puede nombrar sus herramientas en el de CLAUPET_LANGUAGE.
                try { list.Add(new(spec.Name, ext.Manifest.Name.Text, ext.Id + "@" + ext.Manifest.Version + "/" + L.Language, ExtensionMcp.Resolve(ext, spec, value, ProgramResolver.Find))); }
                catch (ExtensionUnavailableException ex) { ErrorLog.Write(ex); }
            }
        return list;
    }

    static Dictionary<string, Entry> Load()
    {
        try
        {
            if (!System.IO.File.Exists(File)) return [];
            return JsonSerializer.Deserialize<Dictionary<string, Entry>>(System.IO.File.ReadAllText(File), Options) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    static void Save(Dictionary<string, Entry> known)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            var temp = File + "." + Environment.ProcessId + ".tmp";
            System.IO.File.WriteAllText(temp, JsonSerializer.Serialize(known, Options), new UTF8Encoding(false));
            System.IO.File.Move(temp, File, overwrite: true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorLog.Write(ex); }
    }

    /// <summary>Abre un servidor stdio, le pregunta sus herramientas y lo cierra siempre. Null si no es stdio o no contestó.</summary>
    static async Task<Dictionary<string, McpToolInfo>?> AskAsync(McpServer server, CancellationToken cancel)
    {
        if (server.Type != McpServerSpec.Stdio || server.Command is not { Length: > 0 } command) return null;
        var start = new ProcessStartInfo(command)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var arg in server.Args) start.ArgumentList.Add(arg);
        foreach (var (key, value) in server.Env) start.Environment[key] = value;
        using var process = Process.Start(start);
        if (process is null) return null;
        try
        {
            // Lo que escribe en stderr se descarta (que no se llene y lo frene).
            _ = process.StandardError.ReadToEndAsync(cancel).ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            process.StandardInput.NewLine = "\n";
            return await Handshake(process.StandardInput, process.StandardOutput, cancel);
        }
        finally
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }
    }

    /// <summary>
    /// La conversación con el servidor: initialize, notifications/initialized y tools/list (siguiendo nextCursor si
    /// pagina). Las peticiones que haga el servidor (ping, roots/list) se saltan. Null si contestó con error o se cortó.
    /// </summary>
    internal static async Task<Dictionary<string, McpToolInfo>?> Handshake(TextWriter input, TextReader output, CancellationToken cancel)
    {
        await Send(input, Message(1, "initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "Claupet", ["version"] = CptCli.Version },
        }), cancel);
        if (await Reply(output, 1, cancel) is null) return null;
        await Send(input, new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }.ToJsonString(), cancel);
        var tools = new Dictionary<string, McpToolInfo>();
        string? cursor = null;
        for (var page = 0; page < MaxPages; page++)
        {
            var id = 2 + page;
            await Send(input, Message(id, "tools/list", cursor is null ? new JsonObject() : new JsonObject { ["cursor"] = cursor }), cancel);
            if (await Reply(output, id, cancel) is not { } result) return page == 0 ? null : tools;
            foreach (var (name, info) in Tools(result)) tools[name] = info;
            cursor = Json.Str(result, "nextCursor");
            if (cursor is not { Length: > 0 }) break;
        }
        return tools;
    }

    static async Task Send(TextWriter input, string line, CancellationToken cancel)
    {
        await input.WriteLineAsync(line.AsMemory(), cancel);
        await input.FlushAsync(cancel);
    }

    static string Message(int id, string method, JsonObject parameters) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters }.ToJsonString();

    /// <summary>El result de la respuesta con ese id; salta avisos, peticiones del servidor y líneas que no son JSON.</summary>
    static async Task<JsonElement?> Reply(TextReader output, int id, CancellationToken cancel)
    {
        while (await output.ReadLineAsync(cancel) is { } line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("method", out _)) continue;
                if (!root.TryGetProperty("id", out var got) || got.ValueKind != JsonValueKind.Number || !got.TryGetInt32(out var number) || number != id) continue;
                return root.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Object ? result.Clone() : null;
            }
            catch (JsonException) { }
        }
        return null;
    }

    /// <summary>Las herramientas de una respuesta de tools/list: su title (o annotations.title) y su descripción, en una línea.</summary>
    internal static Dictionary<string, McpToolInfo> Tools(JsonElement result)
    {
        var tools = new Dictionary<string, McpToolInfo>();
        if (!result.TryGetProperty("tools", out var list) || list.ValueKind != JsonValueKind.Array) return tools;
        foreach (var tool in list.EnumerateArray())
        {
            if (tool.ValueKind != JsonValueKind.Object || Json.Str(tool, "name") is not { } name) continue;
            var title = Json.Str(tool, "title")
                ?? (tool.TryGetProperty("annotations", out var notes) && notes.ValueKind == JsonValueKind.Object ? Json.Str(notes, "title") : null);
            tools[name] = new McpToolInfo(Line(title, 60), Line(Json.Str(tool, "description"), 400));
        }
        return tools;
    }

    /// <summary>El texto en una línea, sin caracteres de control y recortado; null si queda vacío.</summary>
    static string? Line(string? text, int max)
    {
        if (text is null) return null;
        var clean = new string([.. text.ReplaceLineEndings(" ").Where(c => !char.IsControl(c))]).Trim();
        return clean.Length == 0 ? null : clean.Length <= max ? clean : clean[..max];
    }
}
