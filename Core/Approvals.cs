using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>Una pregunta de Claude Code (AskUserQuestion) con sus opciones.</summary>
sealed record AskedQuestion(string Question, IReadOnlyList<(string Label, string Description)> Options, bool MultiSelect)
{
    /// <summary>Con qué se guarda su respuesta: el texto de la pregunta o, si otra de antes tiene el mismo, ese texto con un número.</summary>
    public string Key { get => field ?? Question; init; }
    /// <summary>De qué trata, en una o dos palabras; vacío si no lo dice.</summary>
    public string Header { get; init; } = "";
    /// <summary>Lo que adjunta cada opción para compararla (un dibujo con letras, por ejemplo), en el orden de Options; null, nada.</summary>
    public IReadOnlyList<string?> Previews { get; init; } = [];
}

/// <summary>
/// Un pedido de permiso que llegó por el hook PermissionRequest: qué sesión, qué herramienta y sobre
/// qué (el comando, el archivo…). Si la herramienta es AskUserQuestion, trae las preguntas.
/// </summary>
sealed record ApprovalRequest(string SessionId, string Cwd, string Tool, string Target, string InputJson, IReadOnlyList<AskedQuestion>? Questions)
{
    public bool IsQuestion => Questions is { Count: > 0 };

    /// <summary>
    /// Lo pide Claupet Terminal, no el hook: espera sin límite de tiempo (su bloque también espera) y, si cierra el pipe,
    /// es porque se respondió en el bloque.
    /// </summary>
    public bool FromTerminal { get; init; }

    /// <summary>Solo lo pone Claupet Terminal: cuál de sus bloques espera (AgentBlock.Asking), para contestarlo ahí mismo.</summary>
    public string? Asking { get; init; }
}

/// <summary>
/// Permisos y preguntas de Claude Code respondidos desde la isla, como en coucou. El hook
/// PermissionRequest («--hook --permission») le pasa el pedido a la app por un pipe con nombre (solo del
/// usuario) y espera su respuesta hasta 110 s. Si la app está cerrada, no contesta a tiempo o la
/// persona no responde, el hook no escribe nada y Claude Code pregunta en la terminal como siempre:
/// una sesión nunca queda trabada por la app. La respuesta es la documentada
/// (hookSpecificOutput.decision.behavior allow o deny; para las preguntas, allow con updatedInput y
/// sus respuestas: una etiqueta o, si se pueden elegir varias, la lista).
/// </summary>
static class Approvals
{
    /// <summary>Lo que el hook espera a la app; Claude Code le da 120 s (el timeout del hook).</summary>
    public const int DecisionSeconds = 110;

    public static string PipeName => "Claupet-permisos-" + new string(Environment.UserName.Where(char.IsLetterOrDigit).ToArray()) + ConsoleLink.Instance;

    /// <summary>
    /// La variable con la que Claupet Terminal abre sus sesiones. El hook la ve y se aparta: el permiso se pregunta
    /// en el bloque de la sesión, y la Terminal se lo pasa ella misma a la isla, si está.
    /// </summary>
    public const string TerminalVariable = "CLAUPET_TERMINAL";

    // ── El hook ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Lo que corre Claude Code con «--hook --permission»: pregunta a la app y escribe su respuesta, o nada.</summary>
    public static int RunHook()
    {
        try
        {
            if (Environment.GetEnvironmentVariable(TerminalVariable) is { Length: > 0 }) return 0;
            var input = HookInstaller.ReadEvent(Console.OpenStandardInput());
            var line = JsonNode.Parse(input)?.ToJsonString(); // en una sola línea
            if (line is null) return 0;
            var reply = AskAppAsync(line, CancellationToken.None).GetAwaiter().GetResult();
            if (reply is null) return 0;
            // En UTF-8, como lo lee Claude Code (Console.Out usaría la página de códigos del sistema).
            using var output = Console.OpenStandardOutput();
            output.Write(new UTF8Encoding(false).GetBytes(reply));
            output.Flush();
        }
        catch (Exception ex) { ErrorLog.Write(ex); } // otro problema: queda anotado y decide la terminal
        return 0;
    }

    /// <summary>
    /// Le pasa el pedido (el evento del hook, en una línea) a la app y espera su respuesta: null si la app no está, no
    /// tiene la isla, no contesta a tiempo o se canceló. Al cancelar se cierra el pipe y la isla quita la tarjeta.
    /// wait: cuánto espera (DecisionSeconds si no se dice; Timeout.InfiniteTimeSpan, sin límite).
    /// </summary>
    public static async Task<string?> AskAppAsync(string line, CancellationToken cancel, string? pipeName = null, TimeSpan? wait = null)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName ?? PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(300, cancel); // la app cerrada: sigue la terminal
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), cancel);
            await pipe.FlushAsync(cancel);
            using var reader = new StreamReader(pipe, Encoding.UTF8);
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            waiting.CancelAfter(wait ?? TimeSpan.FromSeconds(DecisionSeconds));
            var reply = await reader.ReadLineAsync(waiting.Token);
            if (string.IsNullOrWhiteSpace(reply)) return null;
            using var check = JsonDocument.Parse(reply); // solo JSON válido llega a Claude Code
            return reply;
        }
        catch (TimeoutException) { return null; } // la app no está abierta (o no tiene la isla)
        catch (OperationCanceledException) { return null; }
        catch (IOException) { return null; } // la app se cerró mientras esperaba
    }

    // ── Pedido y respuestas ─────────────────────────────────────────────────────────────────

    /// <summary>Lee el evento del hook. Null si no es un pedido de permiso.</summary>
    public static ApprovalRequest? Parse(string line)
    {
        using var doc = JsonDocument.Parse(line);
        var r = doc.RootElement;
        if (Json.Str(r, "hook_event_name") is { } name && name != "PermissionRequest") return null;
        var tool = Json.Str(r, "tool_name") ?? L.T("herramienta");
        var input = r.TryGetProperty("tool_input", out var i) && i.ValueKind == JsonValueKind.Object ? i : default;
        var inputJson = input.ValueKind == JsonValueKind.Object ? input.GetRawText() : "{}";
        return new ApprovalRequest(Json.Str(r, "session_id") ?? "", Json.Str(r, "cwd") ?? "", tool, TargetOf(tool, input), inputJson,
            tool == "AskUserQuestion" ? QuestionsOf(input) : null)
        {
            FromTerminal = r.TryGetProperty(TerminalField, out var terminal) && terminal.ValueKind == JsonValueKind.True,
            Asking = Json.Str(r, AskingField),
        };
    }

    /// <summary>El campo con que Claupet Terminal marca sus pedidos (el hook de Claude Code no lo trae).</summary>
    public const string TerminalField = "claupet_terminal";

    /// <summary>El campo con ApprovalRequest.Asking.</summary>
    public const string AskingField = "claupet_asking";

    /// <summary>
    /// El pedido de una herramienta resumido en un número, igual venga del hook o del registro de la sesión (cada uno
    /// escapa el JSON a su manera: se compara ya leído). 0 si no se puede leer.
    /// </summary>
    public static int InputKey(string json)
    {
        try { return JsonNode.Parse(json)?.ToJsonString().GetHashCode() ?? 0; }
        catch (JsonException) { return 0; }
    }

    /// <summary>
    /// Este mismo pedido en esta sesión, con todo lo que lleva: lo que se permite desde un teléfono para toda la sesión no
    /// vale para otro contenido en el mismo archivo.
    /// </summary>
    public static string SameKey(ApprovalRequest request)
    {
        var input = JsonNode.Parse(request.InputJson);
        if (request.Tool == "Bash" && input is JsonObject command) command.Remove("description"); // el agente lo cuenta distinto cada vez
        var whole = new JsonArray(request.SessionId, request.Tool, input).ToJsonString();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(whole)));
    }

    /// <summary>
    /// Lo que se permite en la isla «siempre en esta sesión»: con un archivo, esa herramienta en ese archivo, que cambia con
    /// cada edición. Lo demás, solo lo mismo entero: ni lo que el resumen recorta ni otra opción del mismo comando.
    /// </summary>
    public static string AlwaysKey(ApprovalRequest request) =>
        JsonNode.Parse(request.InputJson) is JsonObject input && (input["file_path"] ?? input["notebook_path"]) is JsonValue file && file.TryGetValue<string>(out var path) && path.Length > 0
            ? new JsonArray(request.SessionId, request.Tool, path).ToJsonString()
            : SameKey(request);

    /// <summary>Sobre qué pide permiso: el comando, el archivo, la dirección o lo que traiga.</summary>
    static string TargetOf(string tool, JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object) return tool;
        var target = Json.Str(input, "command") ?? Json.Str(input, "file_path") ?? Json.Str(input, "notebook_path")
            ?? Json.Str(input, "url") ?? Json.Str(input, "pattern") ?? Json.Str(input, "query") ?? Json.Str(input, "description");
        if (target is null)
        {
            target = input.GetRawText();
            if (target.Length > 300) target = target[..300] + "…";
        }
        return target;
    }

    /// <summary>Las preguntas de AskUserQuestion, si se pueden mostrar enteras (con texto y al menos dos opciones, hasta cuatro).</summary>
    public static IReadOnlyList<AskedQuestion>? QuestionsOf(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("questions", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        // Una clave repetida juntaría dos respuestas; una como el texto de otra pregunta, también.
        static string Free(string text, IReadOnlySet<string> texts, List<AskedQuestion> before)
        {
            if (before.All(q => q.Question != text)) return text;
            var n = 2;
            while (texts.Contains($"{text} ({n})") || before.Any(q => q.Key == $"{text} ({n})")) n++;
            return $"{text} ({n})";
        }
        var texts = list.EnumerateArray().Select(q => Json.Str(q, "question")).OfType<string>().ToHashSet();
        var questions = new List<AskedQuestion>();
        foreach (var q in list.EnumerateArray())
        {
            var text = Json.Str(q, "question");
            var options = text is not null && q.TryGetProperty("options", out var o) && o.ValueKind == JsonValueKind.Array
                ? o.EnumerateArray().Where(x => Json.Str(x, "label") is { Length: > 0 }).ToList()
                : [];
            // Una pregunta que no se puede mostrar entera (sin texto o con menos de dos opciones) queda para la terminal.
            if (string.IsNullOrWhiteSpace(text) || options.Count < 2) return null;
            questions.Add(new AskedQuestion(text, [.. options.Select(x => (Json.Str(x, "label")!, Json.Str(x, "description") ?? ""))],
                q.TryGetProperty("multiSelect", out var m) && m.ValueKind == JsonValueKind.True)
            {
                Key = Free(text, texts, questions),
                Header = Json.Str(q, "header") ?? "",
                Previews = [.. options.Select(x => Json.Str(x, "preview"))],
            });
        }
        return questions.Count is > 0 and <= 4 ? questions : null;
    }

    /// <summary>Lo que Claupet Terminal muestra de la respuesta; va fuera de «decision», que es lo único que recibe el agente. Solo en
    /// lo que pide Claupet Terminal: la respuesta a un hook le llega entera a Claude Code.</summary>
    const string ExtraField = "claupet";

    /// <summary>inSession: vale para esto mismo hasta que la sesión se cierre, no solo esta vez.</summary>
    public static string Allow(bool inSession = false) => Decision(new JsonObject { ["behavior"] = "allow" },
        inSession ? new JsonObject { ["inSession"] = true } : null);

    /// <summary>Con un motivo, el agente lo lee y puede buscar otra forma.</summary>
    public static string Deny(string? reason = null) => Decision(new JsonObject
    {
        ["behavior"] = "deny",
        ["message"] = string.IsNullOrWhiteSpace(reason) ? L.T("Denegado desde Claupet.") : reason.Trim(),
    }, string.IsNullOrWhiteSpace(reason) ? null : new JsonObject { ["reason"] = reason.Trim() });

    /// <summary>Lo que agregaron Allow y Deny: si se permitió para toda la sesión y el motivo que escribió la persona.</summary>
    public static (bool InSession, string? Reason) Extra(string reply)
    {
        try
        {
            using var doc = JsonDocument.Parse(reply);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty(ExtraField, out var extra) || extra.ValueKind != JsonValueKind.Object) return default;
            return (extra.TryGetProperty("inSession", out var all) && all.ValueKind == JsonValueKind.True, Json.Str(extra, "reason"));
        }
        catch (JsonException) { return default; }
    }

    /// <summary>Las respuestas a las preguntas: por pregunta, una etiqueta o (si se pueden elegir varias) la lista.</summary>
    public static string Answer(ApprovalRequest request, IReadOnlyDictionary<string, IReadOnlyList<string>> picks) =>
        Decision(new JsonObject { ["behavior"] = "allow", ["updatedInput"] = Answered(JsonNode.Parse(request.InputJson), request.Questions, picks) });

    /// <summary>
    /// El pedido con sus respuestas en «answers»: por pregunta, una etiqueta o (si se pueden elegir varias) la lista.
    /// Claude Code se las pasa así al modelo (probado con 2.1, también por stdio en la Terminal). Las reconoce por el texto de la
    /// pregunta y no deja repetirlo; si llegara repetido, van todas, cada una con su clave (AskedQuestion.Key).
    /// </summary>
    public static JsonObject Answered(JsonNode? input, IReadOnlyList<AskedQuestion>? questions, IReadOnlyDictionary<string, IReadOnlyList<string>> picks)
    {
        var answered = input?.DeepClone() as JsonObject ?? new JsonObject();
        var answers = new JsonObject();
        foreach (var q in questions ?? [])
        {
            if (!picks.TryGetValue(q.Key, out var chosen) || chosen.Count == 0) continue;
            answers[q.Key] = q.MultiSelect ? new JsonArray([.. chosen.Select(c => (JsonNode)JsonValue.Create(c)!)]) : JsonValue.Create(chosen[0]);
        }
        answered["answers"] = answers;
        return answered;
    }

    static string Decision(JsonObject decision, JsonObject? extra = null)
    {
        var reply = new JsonObject { ["hookSpecificOutput"] = new JsonObject { ["hookEventName"] = "PermissionRequest", ["decision"] = decision } };
        if (extra is not null) reply[ExtraField] = extra;
        return reply.ToJsonString();
    }
}

/// <summary>
/// El lado de la app: escucha el pipe y, por cada pedido, pregunta a quien se suscribió (la isla) y le
/// devuelve al hook la respuesta, o nada si no hubo. Los pedidos llegan en el hilo de la interfaz. Si quien
/// preguntó cierra el pipe (la Terminal, porque se respondió en su bloque), se cancela el pedido.
/// </summary>
sealed class ApprovalServer : IDisposable
{
    readonly CancellationTokenSource _stop = new();
    readonly SynchronizationContext _ui;
    readonly Func<ApprovalRequest, CancellationToken, Task<string?>> _ask;
    readonly string _pipeName;

    /// <summary>Cuántas instancias del pipe esperan a la vez: mientras una atiende un pedido, otra sigue libre.</summary>
    const int Listeners = 2;

    public ApprovalServer(Func<ApprovalRequest, CancellationToken, Task<string?>> ask, string? pipeName = null)
    {
        _ui = SynchronizationContext.Current ?? new SynchronizationContext();
        _ask = ask;
        _pipeName = pipeName ?? Approvals.PipeName;
        // Escucha desde ya: las primeras instancias se crean aquí mismo y no en el hilo de cada ciclo, que puede arrancar
        // tarde. Así quien pregunta apenas se abrió la app, o justo después de otro pedido, encuentra el pipe esperando
        // dentro de los 300 ms que espera el hook.
        for (var i = 0; i < Listeners; i++)
        {
            var first = TryCreate();
            _ = Task.Run(() => ListenAsync(first));
        }
    }

    NamedPipeServerStream? TryCreate()
    {
        try
        {
            return new NamedPipeServerStream(_pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        }
        catch (Exception) { return null; } // otro proceso con el mismo nombre, por ejemplo: el ciclo lo vuelve a intentar
    }

    async Task ListenAsync(NamedPipeServerStream? next)
    {
        while (!_stop.IsCancellationRequested)
        {
            var pipe = next ?? TryCreate();
            next = null;
            try
            {
                if (pipe is null)
                {
                    await Task.Delay(1000, _stop.Token);
                    continue;
                }
                await pipe.WaitForConnectionAsync(_stop.Token);
                var connected = pipe;
                pipe = null;
                _ = Task.Run(() => HandleAsync(connected));
            }
            catch (OperationCanceledException) { break; }
            catch (Exception) { await Task.Delay(1000); }
            finally { pipe?.Dispose(); }
        }
        next?.Dispose(); // se cerró antes de que el ciclo empezara
    }

    async Task HandleAsync(NamedPipeServerStream pipe)
    {
        using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                var line = await reader.ReadLineAsync(_stop.Token);
                if (line is null || Approvals.Parse(line) is not { } request) return;
                using var gone = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                _ = WatchAsync(reader, gone);
                var answered = new TaskCompletionSource<string?>();
                _ui.Post(async _ =>
                {
                    try { answered.TrySetResult(await _ask(request, gone.Token)); }
                    catch (Exception) { answered.TrySetResult(null); }
                }, null);
                // La Terminal espera sin límite (cierra el pipe si se responde en su bloque); el hook, lo que le da Claude Code.
                var reply = await answered.Task.WaitAsync(request.FromTerminal ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(Approvals.DecisionSeconds - 3), gone.Token);
                if (reply is null) return;
                var bytes = Encoding.UTF8.GetBytes(reply + "\n");
                await pipe.WriteAsync(bytes, _stop.Token);
                await pipe.FlushAsync(_stop.Token);
            }
            catch (Exception) { } // sin respuesta: decide la terminal
        }
    }

    /// <summary>Quien preguntó no escribe nada más: si el pipe se cierra (o falla), ya no espera la respuesta.</summary>
    static async Task WatchAsync(StreamReader reader, CancellationTokenSource gone)
    {
        try { await reader.ReadLineAsync(gone.Token); }
        catch (Exception) { }
        try { gone.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    public void Dispose() => _stop.Cancel();
}
