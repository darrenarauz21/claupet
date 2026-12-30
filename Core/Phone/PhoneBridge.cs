using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// Una sesión abierta en Claupet Terminal, para el teléfono: la clave de su pestaña, la sesión de Claude Code (con ella se
/// reconocen sus permisos; null antes del primer pedido), su título y cómo va (PhoneStatus).
/// </summary>
sealed record OpenSession(string Key, string? Session, string Title, string Status)
{
    /// <summary>Cuál es (AgentKinds) y cómo se llama.</summary>
    public string Agent { get; init; } = "";
    public string AgentName { get; init; } = "";
    /// <summary>Con las palabras de Claupet Terminal; null si no se sabe o es el de siempre.</summary>
    public string? Model { get; init; }
    public string? Effort { get; init; }
    /// <summary>El nombre de la carpeta, nunca dónde está.</summary>
    public string Project { get; init; } = "";
    public string? Branch { get; init; }
    /// <summary>Desde cuándo está así, en segundos desde 1970.</summary>
    public long Since { get; init; }
}

/// <summary>Lo que un teléfono pide en una sesión: escribirle (con el id que le puso al mensaje) o, sin texto, detener su turno.</summary>
sealed record PhoneOrder(int Token, string Session, string? Message = null, string? Text = null);

/// <summary>Cómo va una sesión, con las palabras del protocolo del teléfono.</summary>
static class PhoneStatus
{
    public const string Working = "working", Waiting = "waiting", Ready = "ready", Paused = "paused";
}

/// <summary>Qué pasó con lo que pidió un teléfono, con las palabras del protocolo.</summary>
static class PhoneReply
{
    public const string Done = "done", AlreadyClosed = "already_closed", TooLate = "too_late", NotSupported = "not_supported", Failed = "failed";
}

enum PhoneChoice { AllowOnce, AllowInSession, Deny }

/// <summary>
/// Lo que ve y puede hacer un teléfono vinculado: las sesiones abiertas en Claupet Terminal, y solo esas, y los permisos
/// que piden. Aquí no se decide nada nuevo: contestar un permiso es lo mismo que contestarlo en la isla; cerrar una sesión,
/// escribirle o detener su turno lo hace Claupet Console, que avisa qué pasó. Corre en el hilo de la interfaz de la bandeja.
/// </summary>
sealed class PhoneBridge(Action<PendingApproval, PhoneChoice, string?, string> answer, Action<string> close, Action<PhoneOrder> order)
{
    /// <summary>Lo que la Console tiene para hacer lo que se le pide y avisar.</summary>
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    readonly Dictionary<string, TaskCompletionSource<string>> _closing = [];
    readonly Dictionary<int, TaskCompletionSource<string>> _ordered = [];
    int _orders;
    IReadOnlyList<OpenSession> _sessions = [];
    IReadOnlyList<PendingApproval> _pending = [];

    /// <summary>Las sesiones de la Console cambiaron; vacía cuando la Console se cierra.</summary>
    public void SetSessions(IReadOnlyList<OpenSession> sessions) => _sessions = sessions;

    public void SetPending(IReadOnlyList<PendingApproval> pending) => _pending = pending;

    /// <summary>Lo que se le manda a los teléfonos (state.publish).</summary>
    public JsonObject State()
    {
        var permissions = new JsonArray();
        foreach (var item in _pending)
            if (Permits(item) && SessionOf(item) is { } session)
                permissions.Add(new JsonObject { ["id"] = item.Id, ["session"] = session.Key, ["text"] = Text(item.Request), ["expires"] = null });
        return new JsonObject
        {
            ["sessions"] = new JsonArray([.. _sessions.Select(s => new JsonObject
            {
                ["id"] = s.Key, ["title"] = s.Title, ["status"] = s.Status, ["agent"] = s.Agent, ["agent_name"] = s.AgentName,
                ["model"] = s.Model, ["effort"] = s.Effort, ["project"] = s.Project, ["branch"] = s.Branch, ["since"] = s.Since,
            })]),
            ["permissions"] = permissions,
        };
    }

    /// <summary>
    /// Se puede contestar desde el teléfono: un permiso que Claupet Terminal todavía espera. Las preguntas y lo que pide una
    /// sesión abierta fuera de Claupet se contestan en el equipo.
    /// </summary>
    static bool Permits(PendingApproval item) => item.Request is { IsQuestion: false, FromTerminal: true } && !item.Detached;

    OpenSession? SessionOf(PendingApproval item) =>
        _sessions.FirstOrDefault(s => string.Equals(s.Session, item.Request.SessionId, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Qué se va a permitir, entero: el comando, el archivo o la dirección; de otra herramienta, todo su pedido. Si no cabe
    /// en un mensaje, claupet-link lo corta, lo marca y no deja permitirlo desde el teléfono.
    /// </summary>
    internal static string Text(ApprovalRequest request)
    {
        using var input = JsonDocument.Parse(request.InputJson);
        var root = input.RootElement;
        var target = root.ValueKind != JsonValueKind.Object ? null
            : Json.Str(root, "command") ?? Json.Str(root, "file_path") ?? Json.Str(root, "notebook_path") ?? Json.Str(root, "url");
        if (target is null) return request.Tool + "\n" + root.GetRawText();
        return Json.Str(root, "command") is not null ? target : request.Tool + "\n" + target;
    }

    static string? Word(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object ? Json.Str(e, name) : null;

    /// <summary>Lo que pide un teléfono. Contesta cuando se sabe qué pasó, no antes.</summary>
    public Task<string> Handle(string phone, JsonElement request) => Word(request, "type") switch
    {
        "close_session" when Json.Str(request, "session") is { } key => CloseAsync(key),
        "send_message" when Json.Str(request, "session") is { } key && Json.Str(request, "message") is { } id && Json.Str(request, "text") is { } text =>
            OrderAsync(new PhoneOrder(++_orders, key, id, text)),
        "stop_turn" when Json.Str(request, "session") is { } key => OrderAsync(new PhoneOrder(++_orders, key)),
        "answer_permission" when Json.Str(request, "permission") is { } id && request.TryGetProperty("choice", out var choice) =>
            Task.FromResult(Answer(phone, id, choice)),
        _ => Task.FromResult(PhoneReply.NotSupported),
    };

    string Answer(string phone, string id, JsonElement choice)
    {
        PhoneChoice? picked = Word(choice, "type") switch
        {
            "allow_once" => PhoneChoice.AllowOnce,
            "allow_in_session" => PhoneChoice.AllowInSession,
            "deny" => PhoneChoice.Deny,
            _ => null,
        };
        if (picked is not { } decided) return PhoneReply.NotSupported;
        if (_pending.FirstOrDefault(i => i.Id == id) is not { } item || !Permits(item) || SessionOf(item) is null) return PhoneReply.TooLate;
        answer(item, decided, decided == PhoneChoice.Deny ? Json.Str(choice, "reason") : null, phone);
        return PhoneReply.Done;
    }

    async Task<string> OrderAsync(PhoneOrder asked)
    {
        if (_sessions.All(s => s.Key != asked.Session)) return PhoneReply.AlreadyClosed;
        var done = _ordered[asked.Token] = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        order(asked);
        try { return await done.Task.WaitAsync(Limit); }
        catch (TimeoutException) { return PhoneReply.Failed; }
        finally { _ordered.Remove(asked.Token); }
    }

    /// <summary>La Console dice qué pasó con lo que se le pidió (PhoneReply).</summary>
    public void Ordered(int token, string reply)
    {
        if (_ordered.TryGetValue(token, out var done)) done.TrySetResult(reply);
    }

    async Task<string> CloseAsync(string key)
    {
        if (_sessions.All(s => s.Key != key)) return PhoneReply.AlreadyClosed;
        // Dos teléfonos a la vez: se le pide una sola vez a la Console y los dos esperan lo mismo.
        if (!_closing.TryGetValue(key, out var closing))
        {
            closing = _closing[key] = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            close(key);
        }
        try { return await closing.Task.WaitAsync(Limit); }
        catch (TimeoutException) { return PhoneReply.Failed; }
        finally { if (_closing.TryGetValue(key, out var current) && current == closing) _closing.Remove(key); }
    }

    /// <summary>La Console cerró esa sesión (o ya no estaba).</summary>
    public void Closed(string key)
    {
        if (_closing.TryGetValue(key, out var closing)) closing.TrySetResult(PhoneReply.Done);
    }
}
