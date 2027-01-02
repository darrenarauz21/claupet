using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>Por qué un agente no respondió: lo que decide si vale la pena probar otro modelo u otro agente.</summary>
enum AskProblem
{
    None,
    /// <summary>No está instalado.</summary>
    Missing,
    /// <summary>No tiene la sesión iniciada, o venció.</summary>
    SignIn,
    /// <summary>La cuenta no puede usar ese agente (su plan o la política de su organización).</summary>
    Denied,
    /// <summary>La cuenta no puede usar ese modelo.</summary>
    Model,
    /// <summary>Lo demás: el límite de uso, la conexión, una respuesta vacía. Otro modelo no lo arregla.</summary>
    Other,
}

/// <summary>Un modelo que ofrece un agente: lo que se le pasa, su nombre y los esfuerzos que admite (vacío: no lo dice).</summary>
sealed record AgentModel(string Id, string Label, IReadOnlyList<string>? Efforts = null);

/// <summary>
/// Con qué se pregunta: el modelo (null: el que tiene elegido el agente), el esfuerzo y, en Copilot con su modelo
/// automático, qué prefiere al elegirlo (Tier).
/// </summary>
sealed record AgentPick(string? Model = null, string? Effort = null, string? Tier = null);

/// <summary>Lo que respondió un agente, o por qué no (Error, para mostrar).</summary>
sealed record AgentReply(string Text, string? Error = null, AskProblem Problem = AskProblem.None)
{
    public bool Failed => Error is not null;
}

/// <summary>
/// Un pedido de una sola respuesta a cualquiera de los agentes instalados, por su forma no interactiva. El pedido va por la
/// entrada estándar (nada de la persona pasa por la línea de comandos), corre en una carpeta vacía y sin herramientas: solo
/// se usa el texto que responde, que nunca se ejecuta. Cada agente las quita a su manera:
/// Claude Code, --tools "" con --safe-mode; Codex, sin las funciones que las traen, con el sandbox de solo lectura y sin
/// aprobaciones; Copilot CLI, --available-tools con una que no existe (vacío no quita ninguna); Gemini CLI, una política que las
/// niega todas; OpenCode, un agente propio con todo denegado. Comprobado con un modelo falso que anota las que recibe (ninguna)
/// y pide escribir un archivo, en Codex 0.180, Copilot 1.0.129, Gemini CLI 0.74 y OpenCode 2.6.7. Una imagen o un PDF los
/// adjunta el agente al mensaje; Gemini CLI no puede, y entonces se le deja leer solo la carpeta con las copias.
/// </summary>
static class AgentAsk
{
    /// <summary>Cuánto se espera una respuesta: un modelo capaz piensa varios minutos antes de escribir.</summary>
    static readonly TimeSpan Limit = TimeSpan.FromMinutes(6);

    /// <summary>Cuánto se espera lo que el agente contesta sin modelo (qué modelos y qué funciones tiene).</summary>
    static readonly TimeSpan Quick = TimeSpan.FromSeconds(20);

    /// <summary>Cuánto vale lo que dijo el agente (sus modelos, si está instalado) antes de volver a mirar.</summary>
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);

    /// <summary>La carpeta vacía donde corren: ni código, ni instrucciones de un proyecto.</summary>
    static string WorkDir => DataFolder.In("respuestas");

    // Las pruebas cambian estas tres.
    internal static Func<string, string?> Find { get; set; } = FindProgram;
    internal static Func<ProcessStartInfo, string, TimeSpan, CancellationToken, Task<ProcessRun.Result?>> Run { get; set; } = ProcessRun.RunAsync;
    internal static Func<IReadOnlyList<string>> Installed { get; set; } = () => Remember("instalados", AgentKinds.Available, TimeSpan.FromSeconds(30));

    static string? FindProgram(string kind) => kind switch
    {
        AgentKinds.Claude => Assistant.FindClaude(),
        AgentKinds.Codex => CodexDriver.Find(),
        _ => AcpDriver.Find(kind),
    };

    /// <summary>Con qué se inicia la sesión de cada uno, para decírselo a la persona.</summary>
    public static string LoginCommand(string kind) => kind switch
    {
        AgentKinds.Codex => "codex login",
        AgentKinds.Copilot => "copilot login",
        AgentKinds.OpenCode => "opencode auth login",
        AgentKinds.Gemini => "gemini",
        _ => "claude",
    };

    /// <summary>
    /// Los agentes instalados, primero el que usa la persona: Claude Code si está (Claupet nació para él), y los demás, del
    /// que trabajó hace menos al que hace más.
    /// </summary>
    public static IReadOnlyList<string> Order(AppSettings settings, Func<AgentAccount, DateTimeOffset?>? lastWrite = null)
    {
        DateTimeOffset Last(string kind) =>
            settings.Agents.FirstOrDefault(a => a.Kind == kind) is { } account ? (lastWrite ?? Agents.LastWrite)(account) ?? default : default;
        return [.. Installed().OrderByDescending(k => k == AgentKinds.Claude).ThenByDescending(Last)];
    }

    // ── Modelos ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Los modelos que ofrece, leídos del agente (se recuerdan un rato): en Codex, del más capaz al menos; vacío si no los
    /// dice o no se pudo preguntar. Los de Gemini CLI son sus alias, que apuntan al último de cada familia.
    /// </summary>
    public static async Task<IReadOnlyList<AgentModel>> ModelsAsync(string kind, CancellationToken cancel = default)
    {
        if (kind == AgentKinds.Claude)
            return [.. ClaudeModels.Featured(ClaudeModels.Known).Select(m => new AgentModel(m, ClaudeModels.Label(m) ?? m, Launcher.Efforts))];
        if (kind == AgentKinds.Gemini) return [new("pro", "Pro"), new("flash", "Flash"), new("flash-lite", "Flash-Lite")];
        if (Recall<IReadOnlyList<AgentModel>>("modelos:" + kind) is { } known) return known;
        string[] args = kind switch { AgentKinds.Codex => ["debug", "models"], AgentKinds.Copilot => ["help", "config"], _ => ["models"] };
        if (await QuickAsync(kind, args, cancel).ConfigureAwait(false) is not { } output) return [];
        IReadOnlyList<AgentModel> models = kind switch
        {
            AgentKinds.Codex => CodexModels(output),
            AgentKinds.Copilot => CopilotModels(output),
            _ => OpenCodeModels(output),
        };
        return models.Count == 0 ? models : Keep("modelos:" + kind, models, Fresh);
    }

    /// <summary>«codex debug models»: el catálogo en JSON. Solo los que se pueden elegir, por su prioridad.</summary>
    internal static IReadOnlyList<AgentModel> CodexModels(string output)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array) return [];
            return [.. models.EnumerateArray()
                .Where(m => Json.Str(m, "visibility") is null or "list" && ValidModel(Json.Str(m, "slug")))
                .OrderBy(m => m.TryGetProperty("priority", out var p) && p.TryGetDouble(out var n) ? n : double.MaxValue)
                .Select(m => new AgentModel(Json.Str(m, "slug")!, Json.Str(m, "display_name") ?? Json.Str(m, "slug")!,
                    m.TryGetProperty("supported_reasoning_levels", out var levels) && levels.ValueKind == JsonValueKind.Array
                        ? [.. levels.EnumerateArray().Select(l => Json.Str(l, "effort")).OfType<string>()] : null))];
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return []; }
    }

    /// <summary>«copilot help config»: la lista que va debajo de la opción «model», una por línea y entre comillas.</summary>
    internal static IReadOnlyList<AgentModel> CopilotModels(string output)
    {
        var lines = output.Split('\n');
        var at = Array.FindIndex(lines, l => l.TrimStart().StartsWith("`model`", StringComparison.Ordinal));
        if (at < 0) return [];
        return [.. lines.Skip(at + 1).Select(l => Regex.Match(l, @"^\s*-\s*""([^""]+)""\s*$")).TakeWhile(m => m.Success)
            .Select(m => m.Groups[1].Value).Where(ValidModel).Select(m => new AgentModel(m, m))];
    }

    /// <summary>«opencode models»: uno por línea, proveedor/modelo.</summary>
    internal static IReadOnlyList<AgentModel> OpenCodeModels(string output) =>
        [.. output.Split('\n').Select(l => l.Trim()).Where(l => l.Contains('/') && ValidModel(l)).Distinct().Select(m => new AgentModel(m, m))];

    /// <summary>Un nombre de modelo va como argumento: solo letras, cifras y los signos que usan, y nunca empieza con un guion.</summary>
    public static bool ValidModel(string? model) => model is not null && Regex.IsMatch(model, @"^[A-Za-z0-9][A-Za-z0-9._:/@#\-\[\]]{0,127}\z");

    /// <summary>
    /// Con qué pregunta cada agente según cuánto se le pide (0: que responda pronto; 1: un término medio; 2: lo mejor que
    /// tenga), de lo preferido a lo que sigue si la cuenta no tiene ese modelo. Sin nombres quemados: Codex ordena su
    /// catálogo y admite el esfuerzo; Copilot elige solo, según lo que se prefiera; Gemini CLI tiene alias por familia, y
    /// OpenCode usa el que la persona tenga elegido ahí. Claude Code no pasa por aquí: sus calidades ya tienen sus alias.
    /// </summary>
    public static async Task<IReadOnlyList<AgentPick>> PicksAsync(string kind, int level, CancellationToken cancel = default)
    {
        switch (kind)
        {
            case AgentKinds.Codex:
                var effort = level switch { 0 => "low", 1 => "medium", _ => "high" };
                var models = await ModelsAsync(kind, cancel).ConfigureAwait(false);
                return models.Count == 0 ? [new(Effort: effort)] : [.. models.Take(3).Select(m => new AgentPick(m.Id, Supported(m, effort)))];
            case AgentKinds.Copilot:
                return [new("auto", Tier: level switch { 0 => "efficiency", 1 => "balance", _ => "intelligence" })];
            case AgentKinds.Gemini:
                return level == 0 ? [new("flash")] : [new("pro"), new("flash")];
            default:
                return [new()];
        }
    }

    static string? Supported(AgentModel model, string effort) => model.Efforts is { Count: > 0 } efforts && !efforts.Contains(effort) ? null : effort;

    // ── Preguntar ────────────────────────────────────────────────────────────────────────────

    /// <summary>Pregunta y espera la respuesta entera. configDir: la cuenta de Claude Code.
    /// files: imágenes y PDF que van con el pedido (AgentFiles.Attaches; con Claude Code no se usa: lee con sus herramientas). Al cancelar, cierra el proceso y lanza OperationCanceledException.</summary>
    public static async Task<AgentReply> AskAsync(string kind, string prompt, AgentPick? pick = null, string? configDir = null, IReadOnlyList<string>? files = null, CancellationToken cancel = default)
    {
        pick ??= new AgentPick();
        var name = AgentKinds.Label(kind);
        if (pick.Model is { } model && !ValidModel(model)) return new("", L.T("Modelo inválido: «{0}».", model), AskProblem.Other);
        if (kind == AgentKinds.Claude)
        {
            var (text, problem) = await Assistant.AskPlainAsync(prompt, pick.Model, configDir, cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            return text is not null ? new(text) : Failed(kind, problem ?? L.T("{0} no respondió.", name));
        }
        if (Find(kind) is not { } path) return new("", L.T("No encontré {0}. ¿Está instalado y en el PATH?", name), AskProblem.Missing);
        var start = Prepare(kind, path);
        var once = new List<string>();
        try { return await AskAsync(kind, name, prompt, pick, files ?? [], start, once, cancel).ConfigureAwait(false); }
        finally { foreach (var file in once) Delete(file); }
    }

    /// <param name="once">Aquí quedan los archivos de un solo uso que se escribieron para él, para borrarlos al terminar.</param>
    static async Task<AgentReply> AskAsync(string kind, string name, string prompt, AgentPick pick, IReadOnlyList<string> files, ProcessStartInfo start, List<string> once, CancellationToken cancel)
    {
        try
        {
            var copies = Copy(files, once);
            // Gemini CLI no adjunta: lee, y solo de la carpeta donde corre, que es la de las copias (GeminiReadOnly).
            if (kind == AgentKinds.Gemini && copies.Count > 0)
            {
                start.WorkingDirectory = Path.GetDirectoryName(copies[0])!;
                prompt += "\n\n" + L.T("Los adjuntos están en tu carpeta; ábrelos con read_file antes de responder: {0}", string.Join(", ", copies.Select(Path.GetFileName)));
            }
            if (!await ArgumentsAsync(kind, pick, copies, start, once, cancel).ConfigureAwait(false))
                return new("", L.T("No se pudo comprobar que {0} responda sin herramientas. Actualícelo o elija otro agente.", name), AskProblem.Other);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new("", L.T("No se pudo abrir {0}.", name), AskProblem.Other); }
        var result = await Run(start, prompt, Limit, cancel).ConfigureAwait(false);
        if (result is null) return new("", L.T("No se pudo abrir {0}.", name), AskProblem.Missing);
        if (result.TimedOut) return new("", L.T("{0} no respondió a tiempo.", name), AskProblem.Other);
        var (answer, error) = Read(kind, result);
        return answer is { Length: > 0 } ? new(answer) : Failed(kind, error ?? L.T("{0} no respondió.", name));
    }

    static ProcessStartInfo Prepare(string kind, string path)
    {
        Directory.CreateDirectory(WorkDir);
        var start = ProcessRun.Piped(WorkDir);
        AcpDriver.Launch(start, path);
        SystemProxy.AddTo(start.Environment, node: kind is AgentKinds.Gemini or AgentKinds.Copilot);
        return start;
    }

    /// <summary>Las opciones de cada uno. false: no se le pueden quitar las herramientas, y así no se le pregunta.</summary>
    static async Task<bool> ArgumentsAsync(string kind, AgentPick pick, IReadOnlyList<string> copies, ProcessStartInfo start, List<string> once, CancellationToken cancel)
    {
        void Add(params string[] args)
        {
            foreach (var arg in args) start.ArgumentList.Add(arg);
        }
        switch (kind)
        {
            case AgentKinds.Codex:
                // Sin los ajustes de la persona (sus servidores MCP y sus hooks); la sesión iniciada sigue siendo la suya.
                Add("exec", "--ephemeral", "--ignore-user-config", "--ignore-rules", "--skip-git-repo-check", "--sandbox", "read-only",
                    "--color", "never", "--json", "-c", "approval_policy=never", "-c", "web_search=disabled", "-c", "project_doc_max_bytes=0");
                // Una función que esa versión no conoce es un error: se apagan solo las que dice tener.
                var has = await CodexFeaturesAsync(cancel).ConfigureAwait(false);
                if (!has.Contains(CodexTools[0])) return false;
                foreach (var tool in CodexTools.Where(has.Contains)) Add("--disable", tool);
                if (pick.Model is { } codexModel) Add("-m", codexModel);
                if (pick.Effort is { } effort && ValidModel(effort)) Add("-c", "model_reasoning_effort=" + effort);
                Add([.. copies.Select(c => "--image=" + c)]);
                Add("-");
                break;
            case AgentKinds.Copilot:
                Add("--silent", "--available-tools=" + CopilotNoTool, "--disable-builtin-mcps", "--no-custom-instructions", "--no-ask-user", "--no-auto-update", "--no-color");
                start.Environment.Remove("COPILOT_ALLOW_ALL"); // permite todo sin preguntar
                if (pick.Model is { } copilotModel) Add("--model", copilotModel);
                if (pick.Tier is { } tier && ValidModel(tier)) Add("--auto-tier", tier);
                foreach (var copy in copies) Add("--attachment", copy);
                break;
            case AgentKinds.Gemini:
                // La carpeta es la vacía de Claupet: sin --skip-trust no responde en una que la persona no marcó como de confianza.
                Add("--output-format", "json", "--approval-mode", "default", "-e", "none", "--allowed-mcp-server-names", "claupet-ninguno", "--skip-trust");
                if (pick.Model is { } geminiModel) Add("--model", geminiModel);
                // Una herramienta negada ni se le ofrece al modelo. Como política de administrador manda sobre las de la persona;
                // si la empresa tiene las suyas, Gemini CLI no mira esa y queda la otra.
                var policy = await WriteAsync("gemini", copies.Count > 0 ? GeminiReadOnly + GeminiNoTools : GeminiNoTools, ".toml", once, cancel).ConfigureAwait(false);
                Add("--policy", policy, "--admin-policy", policy);
                break;
            case AgentKinds.OpenCode:
                // Con su propio servidor: el que ya corre en segundo plano no leería este agente. Archivada: no queda entre sus sesiones.
                Add("run", "--standalone", "--archived", "--format", "json", "--agent", OpenCodeAgent);
                if (pick.Model is { } openCodeModel) Add("--model", openCodeModel);
                foreach (var copy in copies) Add("--file", copy);
                start.Environment["OPENCODE_CONFIG"] = await WriteAsync("opencode", OpenCodeNoTools, ".json", once, cancel).ConfigureAwait(false);
                break;
        }
        return true;
    }

    /// <summary>La única herramienta que se le deja a Copilot, que no existe. Con --available-tools vacío las ofrece todas.</summary>
    const string CopilotNoTool = "claupet-ninguna";

    /// <summary>Las funciones de Codex que dan herramientas al modelo. La primera es la que ejecuta: sin poder apagarla, no se le pregunta.</summary>
    static readonly string[] CodexTools = ["shell_tool", "unified_exec", "apps", "plugins", "hooks", "browser_use", "browser_use_external",
        "computer_use", "in_app_browser", "image_generation", "view_image", "goals", "multi_agent", "sleep_tool", "tool_suggest"];

    static async Task<IReadOnlySet<string>> CodexFeaturesAsync(CancellationToken cancel)
    {
        if (Recall<IReadOnlySet<string>>("funciones") is { } known) return known;
        var output = await QuickAsync(AgentKinds.Codex, ["features", "list"], cancel).ConfigureAwait(false) ?? "";
        IReadOnlySet<string> has = output.Split('\n').Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()).OfType<string>().ToHashSet();
        return has.Count == 0 ? has : Keep("funciones", has, Fresh);
    }

    const string GeminiNoTools = """
        [[rule]]
        toolName = "*"
        decision = "deny"
        priority = 998

        [[rule]]
        toolName = "*"
        mcpName = "*"
        decision = "deny"
        priority = 998
        """;

    /// <summary>
    /// Con adjuntos, lo único que puede hacer: leer. Gemini CLI no deja leer fuera de la carpeta donde corre. (Nombrarlos con @
    /// en el pedido no sirve: la 0.74 descarta las imágenes y los PDF.)
    /// </summary>
    const string GeminiReadOnly = """
        [[rule]]
        toolName = "read_file"
        decision = "allow"
        priority = 999


        """;

    const string OpenCodeAgent = "claupet-respuesta";

    const string OpenCodeNoTools = $$$"""{ "agents": { "{{{OpenCodeAgent}}}": { "mode": "primary", "system": "Responda solo con lo que se le pide, en texto.", "permissions": [{ "action": "*", "resource": "*", "effect": "deny" }] } } }""";

    /// <summary>
    /// Los ajustes de un solo uso de un agente, fuera de la carpeta donde corre (que queda vacía) y uno por pregunta. Borra
    /// los que dejó un cierre a medias.
    /// </summary>
    static async Task<string> WriteAsync(string name, string content, string extension, List<string> once, CancellationToken cancel)
    {
        var folder = Directory.CreateDirectory(Assistant.WorkDir);
        foreach (var old in folder.EnumerateFiles(name + "*").Where(f => f.Extension is ".json" or ".toml").Where(f => DateTime.UtcNow - f.LastWriteTimeUtc > 2 * Limit)) Delete(old.FullName);
        var path = Path.Combine(folder.FullName, $"{name}-{Guid.NewGuid():N}{extension}");
        once.Add(path);
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(false), cancel).ConfigureAwait(false);
        return path;
    }

    /// <summary>
    /// Copias de lo que se adjunta, solas en una carpeta de un solo uso y con nombres fijos: el agente no ve la carpeta de la
    /// persona y ningún nombre de archivo llega a la línea de comandos.
    /// </summary>
    static IReadOnlyList<string> Copy(IReadOnlyList<string> files, List<string> once)
    {
        if (files.Count == 0) return [];
        var root = Directory.CreateDirectory(Assistant.WorkDir);
        foreach (var old in root.EnumerateDirectories("adjuntos-*").Where(d => DateTime.UtcNow - d.CreationTimeUtc > 2 * Limit)) Delete(old.FullName);
        var folder = root.CreateSubdirectory($"adjuntos-{Guid.NewGuid():N}").FullName;
        once.Add(folder);
        var copies = new List<string>();
        foreach (var file in files)
        {
            var copy = Path.Combine(folder, $"adjunto-{copies.Count + 1}{Path.GetExtension(file).ToLowerInvariant()}");
            File.Copy(file, copy);
            File.SetAttributes(copy, FileAttributes.Normal); // de solo lectura no se podría borrar
            copies.Add(copy);
        }
        return copies;
    }

    static void Delete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            else File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ── Leer ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>La respuesta (o el error) de lo que escribió cada agente.</summary>
    internal static (string? Text, string? Error) Read(string kind, ProcessRun.Result result) => kind switch
    {
        AgentKinds.Codex => ReadCodex(result),
        AgentKinds.OpenCode => ReadOpenCode(result),
        AgentKinds.Gemini => ReadGemini(result),
        // Copilot con --silent: la respuesta tal cual por la salida, y los errores por el error.
        _ => result.Ok && result.Output.Trim() is { Length: > 0 } text ? (text, null) : (null, FirstLine(result.Error) ?? FirstLine(result.Output)),
    };

    /// <summary>codex exec --json: los mensajes del agente van en item.completed; un fallo, en turn.failed (o error).</summary>
    static (string?, string?) ReadCodex(ProcessRun.Result result)
    {
        string? text = null, error = null;
        foreach (var line in Lines(result.Output))
            switch (Json.Str(line, "type"))
            {
                case "item.completed" when line.TryGetProperty("item", out var item) && Json.Str(item, "type") == "agent_message":
                    text = Json.Str(item, "text") ?? text; // el último es la respuesta: antes puede contar lo que va a hacer
                    break;
                case "turn.failed" when line.TryGetProperty("error", out var failed):
                    error = Json.Str(failed, "message") ?? error;
                    break;
                case "error":
                    error ??= Json.Str(line, "message");
                    break;
                case "turn.completed":
                    error = null; // un aviso a mitad del turno no lo hace fallar
                    break;
            }
        return error is null && text is not null ? (text.Trim(), null) : (null, error ?? FirstLine(result.Error));
    }

    /// <summary>opencode run --format json: el texto llega en partes (type text); un fallo, en error.message.</summary>
    static (string?, string?) ReadOpenCode(ProcessRun.Result result)
    {
        var text = new StringBuilder();
        string? error = null;
        foreach (var line in Lines(result.Output))
            switch (Json.Str(line, "type"))
            {
                case "text" when line.TryGetProperty("part", out var part):
                    text.Append(Json.Str(part, "text"));
                    break;
                case "error" when line.TryGetProperty("error", out var failed):
                    error = failed.ValueKind == JsonValueKind.String ? failed.GetString()
                        : Json.Str(failed, "message") ?? (failed.TryGetProperty("data", out var data) ? Json.Str(data, "message") : null);
                    break;
            }
        return error is null && text.Length > 0 ? (text.ToString().Trim(), null) : (null, error ?? FirstLine(result.Error));
    }

    /// <summary>gemini --output-format json: un objeto con response, o con error.message. Antes puede escribir avisos.</summary>
    static (string?, string?) ReadGemini(ProcessRun.Result result)
    {
        foreach (var output in new[] { result.Output, result.Error })
        {
            var at = output.StartsWith('{') ? 0 : output.IndexOf("\n{", StringComparison.Ordinal) + 1;
            if (at == 0 && !output.StartsWith('{')) continue;
            try
            {
                var bytes = Encoding.UTF8.GetBytes(output[at..]);
                var reader = new Utf8JsonReader(bytes);
                using var doc = JsonDocument.ParseValue(ref reader);
                if (doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object) return (null, Json.Str(error, "message"));
                if (Json.Str(doc.RootElement, "response") is { Length: > 0 } text) return (text.Trim(), null);
            }
            catch (JsonException) { }
        }
        return (null, FirstLine(result.Error) ?? FirstLine(result.Output));
    }

    static IEnumerable<JsonElement> Lines(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            if (line.Length == 0 || line[0] != '{') continue;
            JsonElement element;
            try
            {
                using var doc = JsonDocument.Parse(line);
                element = doc.RootElement.Clone();
            }
            catch (JsonException) { continue; }
            yield return element;
        }
    }

    static string? FirstLine(string text) => text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);

    /// <summary>Qué clase de fallo es, por lo que dicen los agentes (en inglés). El límite de uso va primero: también nombra al modelo.</summary>
    internal static AskProblem Classify(string? error)
    {
        if (string.IsNullOrEmpty(error)) return AskProblem.Other;
        bool Says(params string[] words) => words.Any(w => error.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (Says("limit", "quota")) return AskProblem.Other;
        if (Says("sign in", "signed in", "log in", "login", "logged in", "authenticat", "unauthorized", "auth method", "api key", "refresh token")) return AskProblem.SignIn;
        if (Says("access denied", "policy", "subscription")) return AskProblem.Denied;
        return Says("model") ? AskProblem.Model : AskProblem.Other;
    }

    static AgentReply Failed(string kind, string error)
    {
        var name = AgentKinds.Label(kind);
        var problem = Classify(error);
        error = error.StartsWith("Error: ", StringComparison.Ordinal) ? error["Error: ".Length..] : error;
        if (error.Length > 200) error = error[..200] + "…";
        return new("", problem switch
        {
            AskProblem.SignIn => L.T("{0} necesita iniciar sesión: ejecute «{1}» en una terminal y vuelva a intentarlo.", name, LoginCommand(kind)),
            _ => kind == AgentKinds.Claude ? error : $"{name}: {error}",
        }, problem);
    }

    // ── Lo que se recuerda un rato ───────────────────────────────────────────────────────────

    static readonly Dictionary<string, (long Until, object Value)> Memory = [];

    /// <summary>Corre al agente para algo que contesta sin modelo; null si falló.</summary>
    static async Task<string?> QuickAsync(string kind, string[] args, CancellationToken cancel)
    {
        if (Find(kind) is not { } path) return null;
        var start = Prepare(kind, path);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return await Run(start, "", Quick, cancel).ConfigureAwait(false) is { Ok: true } result ? result.Output : null;
    }

    static T? Recall<T>(string key) where T : class
    {
        lock (Memory) return Memory.TryGetValue(key, out var kept) && kept.Until > Environment.TickCount64 ? kept.Value as T : null;
    }

    static T Keep<T>(string key, T value, TimeSpan time) where T : class
    {
        lock (Memory) Memory[key] = (Environment.TickCount64 + (long)time.TotalMilliseconds, value);
        return value;
    }

    static T Remember<T>(string key, Func<T> read, TimeSpan time) where T : class => Recall<T>(key) ?? Keep(key, read(), time);

    /// <summary>Olvida lo que dijeron los agentes (las pruebas, entre una y otra).</summary>
    internal static void Forget()
    {
        lock (Memory) Memory.Clear();
    }
}
