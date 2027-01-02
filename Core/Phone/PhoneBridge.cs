using System.Text;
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
    /// <summary>
    /// Lo que dejó corriendo aparte (subagentes, comandos) y sigue vivo, aunque su turno haya terminado, y desde cuándo corre
    /// lo más viejo, en segundos desde 1970.
    /// </summary>
    public int Tasks { get; init; }
    public long? TasksSince { get; init; }
    /// <summary>El id que un teléfono le puso al pedido con que la abrió: así sabe cuál es la suya.</summary>
    public string? OpenedBy { get; init; }
    /// <summary>La clave con que se abrió su agente (CanvasAgentModel): con ella se reconocen sus alertas.</summary>
    public string? Canvas { get; init; }
    /// <summary>Su agente no ve imágenes: le llegan como cualquier otro archivo.</summary>
    public bool NoImages { get; init; }
    /// <summary>El modelo, el esfuerzo, los permisos y los especialistas que tiene, para cambiarlos desde el teléfono.</summary>
    public PhoneSetup? Setup { get; init; }
    public PhoneStop? Stopped { get; init; }
}

/// <summary>
/// La sesión se detuvo sola: por qué, con las palabras del protocolo del teléfono, y desde cuándo puede seguir, en segundos
/// desde 1970, si el agente lo dijo. Nunca lo que escribió el agente.
/// </summary>
sealed record PhoneStop(string Reason, long? Until)
{
    public static PhoneStop? Of(AgentTranscript t) => t.Stopped is not { } why ? null : new(why switch
    {
        TurnStop.UsageLimit => "usage_limit",
        TurnStop.SignedOut => "signed_out",
        TurnStop.Failed => "failed",
        _ => "unknown",
    }, why == TurnStop.UsageLimit ? t.LimitResetsAt?.ToUnixTimeSeconds() : null);
}

/// <summary>
/// Lo que tiene puesto una sesión, con los ids de su menú (TerminalPane.PhoneChoices). Model: "" es el de siempre. ModeName se
/// ve también con un modo que el teléfono no puede poner. Fixed: se abrió como ese especialista y no se le cambia.
/// </summary>
sealed record PhoneSetup(string Menu, string Model, string? Effort, string? Mode, string ModeName, IReadOnlyList<string> Specialists, bool Fixed)
{
    // La de un record compararía la lista por referencia, y las sesiones se mandarían siempre.
    public bool Equals(PhoneSetup? other) => other is not null
        && (Menu, Model, Effort, Mode, ModeName, Fixed) == (other.Menu, other.Model, other.Effort, other.Mode, other.ModeName, other.Fixed)
        && Specialists.SequenceEqual(other.Specialists);

    public override int GetHashCode() => HashCode.Combine(Menu, Model, Effort, Mode, ModeName, Specialists.Count, Fixed);
}

/// <summary>
/// Lo que un teléfono le pide a la Console. En una sesión: escribirle (con el id que le puso al mensaje), cambiarle el nombre
/// (Name; vacío, el automático), enviar ya o quitar un mensaje que espera (Waiting), contestar lo que preguntó
/// (Answer), cambiarle algo (Change) o, sin nada, detener su turno. Sin sesión: abrir una (Open), mover una tarea (Move) o comentar un canvas (Comment).
/// Files: lo que va con el mensaje.
/// </summary>
sealed record PhoneOrder(int Token, string Session, string? Message = null, string? Text = null, PhoneOpening? Open = null, PhoneMove? Move = null, PhoneComment? Comment = null,
    string? Name = null, PhoneWaiting? Waiting = null, IReadOnlyList<PhoneFile>? Files = null, PhoneAnswer? Answer = null, PhoneChange? Change = null);

/// <summary>Un mensaje que espera, por el id de su elemento: que se envíe ya (Cut: aunque se corte lo que el agente hace) o que se quite.</summary>
sealed record PhoneWaiting(string Item, bool Remove = false, bool Cut = false);

/// <summary>Con qué se abre una sesión desde el teléfono, con los ids que se le dieron (PhoneStart).</summary>
sealed record PhoneOpening(string Agent, string Project, string? Branch = null, string? Model = null, string? Effort = null);

/// <summary>Una tarea que se mueve en un plan, con los ids que se le dieron y los estados del protocolo: de donde la persona la vio, a donde la quiere.</summary>
sealed record PhoneMove(string Plan, string Task, string From, string To);

/// <summary>Dónde se comenta.</summary>
sealed record PhoneComment(string Canvas, string Section);

/// <summary>Qué pregunta se contesta (AgentBlock.Asking) y lo elegido en cada una, como en el bloque.</summary>
sealed record PhoneAnswer(string Asking, IReadOnlyDictionary<string, IReadOnlyList<string>> Picks);

/// <summary>Lo que se le cambia a una sesión, una sola cosa, y qué teléfono lo pide. Sin especialistas (la lista vacía) es quitarlos.</summary>
sealed record PhoneChange(string Phone)
{
    public string? Model { get; init; }
    public string? Effort { get; init; }
    public string? Mode { get; init; }
    /// <summary>Con Mode: la persona aceptó en el teléfono que deje de preguntar.</summary>
    public bool Confirmed { get; init; }
    public IReadOnlyList<string>? Specialists { get; init; }
}

/// <summary>Cómo va una sesión, con las palabras del protocolo del teléfono.</summary>
static class PhoneStatus
{
    public const string Working = "working", Waiting = "waiting", Ready = "ready", Paused = "paused";
}

/// <summary>Qué pasó con lo que pidió un teléfono, con las palabras del protocolo.</summary>
static class PhoneReply
{
    public const string Done = "done", AlreadyClosed = "already_closed", TooLate = "too_late", TooLong = "too_long", SeeOnComputer = "see_on_computer", NotSupported = "not_supported", Failed = "failed";
}

enum PhoneChoice { AllowOnce, AllowInSession, Deny }

/// <summary>
/// Lo que ve y puede hacer un teléfono vinculado: las sesiones abiertas en Claupet Terminal, y solo esas, los permisos que
/// piden, lo que preguntan, y los planes y los canvas. Aquí no se decide nada nuevo: contestar un permiso es lo mismo que
/// contestarlo en la isla; lo demás (contestar una pregunta, abrir o cerrar una sesión, escribirle, cambiarle el nombre, detener su
/// turno, mover una tarea, comentar un canvas) lo hace Claupet Console, que avisa qué pasó. Corre en el hilo de la interfaz de la bandeja.
/// </summary>
/// <param name="replied">Una pregunta ya tiene respuesta: deja de esperar también en la isla.</param>
sealed class PhoneBridge(Action<PendingApproval, PhoneChoice, string?, string> answer, Action<string> close, Action<PhoneOrder> order, Action<PendingApproval>? replied = null)
{
    /// <summary>Lo que la Console tiene para hacer lo que se le pide y avisar.</summary>
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    readonly Dictionary<string, TaskCompletionSource<string>> _closing = [];
    readonly Dictionary<int, TaskCompletionSource<string>> _ordered = [];
    int _orders;
    IReadOnlyList<OpenSession> _sessions = [];
    IReadOnlyList<PendingApproval> _pending = [];
    JsonObject? _start, _usage, _choices;
    JsonArray? _plans, _canvases;
    IReadOnlyList<AlertEntry>? _alerts;

    /// <summary>
    /// Las sesiones de la Console cambiaron, con qué se puede abrir otra o qué se les puede elegir (TerminalPane.PhoneChoices);
    /// vacía cuando la Console se cierra.
    /// </summary>
    public void SetSessions(IReadOnlyList<OpenSession> sessions, JsonObject? start = null, JsonObject? choices = null) =>
        (_sessions, _start, _choices) = (sessions, start, choices);

    public IReadOnlyList<OpenSession> Sessions => _sessions;

    /// <summary>Los planes y los canvas (PhoneSheet.Brief); null si la Console no los dice.</summary>
    public void SetSheets(JsonArray? plans, JsonArray? canvases) => (_plans, _canvases) = (plans, canvases);

    /// <summary>Las alertas de los agentes, primero las urgentes sin ver y después las más recientes.</summary>
    public void SetAlerts(IReadOnlyList<AlertEntry> alerts) => _alerts = alerts;

    /// <summary>La persona vio una en el teléfono (su id y cuál de sus novedades). Dice si valió.</summary>
    public Func<string, int, Task<bool>>? See { get; init; }

    /// <summary>Lo que atiende los temas (PhoneThemes.Handle); null si esta app no los da.</summary>
    public Func<JsonElement, string>? Themes { get; set; }

    /// <summary>Lo de Uso (PhoneUsage).</summary>
    public void SetUsage(JsonObject usage) => _usage = usage;

    public void SetPending(IReadOnlyList<PendingApproval> pending) => _pending = pending;

    /// <summary>Lo que se le manda a los teléfonos (state.publish).</summary>
    public JsonObject State()
    {
        var permissions = new JsonArray();
        foreach (var item in _pending)
            if (Permits(item) && SessionOf(item) is { } session)
            {
                var permission = new JsonObject { ["id"] = item.Id, ["session"] = session.Key, ["text"] = Text(item.Request), ["expires"] = null };
                if (!Shows(item.Request)) permission["cut"] = true; // claupet-link no deja permitirlo desde el teléfono
                permissions.Add(permission);
            }
        var state = new JsonObject
        {
            ["sessions"] = new JsonArray([.. _sessions.Select(s =>
            {
                var session = new JsonObject
                {
                    ["id"] = s.Key, ["title"] = s.Title, ["status"] = s.Status, ["agent"] = s.Agent, ["agent_name"] = s.AgentName,
                    ["model"] = s.Model, ["effort"] = s.Effort, ["project"] = s.Project, ["branch"] = s.Branch, ["since"] = s.Since,
                };
                if (s.OpenedBy is { } opened) session["opened_by"] = opened;
                if (s.Tasks > 0) (session["tasks"], session["tasks_since"]) = (s.Tasks, s.TasksSince);
                if (s.NoImages) session["no_images"] = true;
                if (s.Setup is { } setup)
                    session["setup"] = new JsonObject
                    {
                        ["menu"] = setup.Menu, ["model"] = setup.Model, ["effort"] = setup.Effort, ["mode"] = setup.Mode, ["mode_name"] = setup.ModeName,
                        ["specialists"] = Strings(setup.Specialists), ["fixed"] = setup.Fixed,
                    };
                if (s.Stopped is { } stopped)
                {
                    var why = new JsonObject { ["reason"] = stopped.Reason };
                    if (stopped.Until is { } until) why["until"] = until;
                    session["stopped"] = why;
                }
                return session;
            })]),
            ["permissions"] = permissions,
            ["attachments"] = PhoneFiles.Limits(),
        };
        if (Questions() is { Count: > 0 } questions) state["questions"] = questions;
        if (_start is not null) state["start"] = _start.DeepClone();
        foreach (var (name, all) in _choices ?? []) state[name] = all?.DeepClone();
        if (_usage is not null) state["usage"] = _usage.DeepClone();
        if (_plans is not null) state["plans"] = _plans.DeepClone();
        if (_canvases is not null) state["canvases"] = _canvases.DeepClone();
        if (_alerts is not null) state["alerts"] = PhoneAlerts.Of(_alerts, _sessions);
        return state;
    }

    JsonArray Questions()
    {
        var questions = new JsonArray();
        foreach (var item in _pending)
            if (Asks(item) && SessionOf(item) is { } session)
            {
                var question = PhoneQuestions.Of(item.Request);
                question["id"] = item.Id;
                question["session"] = session.Key;
                questions.Add(question);
            }
        return questions;
    }

    static JsonArray Strings(IEnumerable<string> all) => new([.. all.Select(s => (JsonNode)s)]);

    /// <summary>
    /// Se puede contestar desde el teléfono: lo que Claupet Terminal todavía espera. Lo que pide una sesión abierta fuera de
    /// Claupet se contesta en el equipo.
    /// </summary>
    static bool Waits(PendingApproval item) => item.Request.FromTerminal && !item.Detached;

    static bool Permits(PendingApproval item) => Waits(item) && !PhoneQuestions.Is(item.Request);

    static bool Asks(PendingApproval item) => Waits(item) && PhoneQuestions.Is(item.Request);

    OpenSession? SessionOf(PendingApproval item) =>
        _sessions.FirstOrDefault(s => string.Equals(s.Session, item.Request.SessionId, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Qué se va a permitir, entero: el comando, el archivo o la dirección, y lo demás que lleve el pedido. Si no cabe en un
    /// mensaje, claupet-link lo corta, lo marca y no deja permitirlo desde el teléfono.
    /// </summary>
    internal static string Text(ApprovalRequest request)
    {
        using var input = JsonDocument.Parse(request.InputJson);
        var root = input.RootElement;
        if (Target(root) is not { } target) return request.Tool + "\n" + root.GetRawText();
        var command = request.Tool == "Bash" && target.Name == "command";
        var text = new StringBuilder(command ? target.Value : request.Tool + "\n" + target.Value);
        foreach (var field in root.EnumerateObject())
        {
            // De un comando, lo que el agente dice que hace y cuánto lo espera no cambian lo que se permite.
            if (field.Name == target.Name || command && field.Name is ("description" or "timeout")) continue;
            var value = field.Value.ValueKind == JsonValueKind.String ? field.Value.GetString()! : field.Value.GetRawText();
            text.Append("\n\n").Append(field.Name).Append(value.Contains('\n') ? ":\n" : ": ").Append(value);
        }
        return text.ToString();
    }

    static readonly string[] Targets = ["command", "file_path", "notebook_path", "url"];

    static (string Name, string Value)? Target(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in Targets)
            if (Json.Str(input, name) is { } value) return (name, value);
        return null;
    }

    /// <summary>El pedido dice sobre qué es. Uno vacío (el agente no lo contó) se mira en el equipo.</summary>
    static bool Shows(ApprovalRequest request)
    {
        using var input = JsonDocument.Parse(request.InputJson);
        var root = input.RootElement;
        return Target(root) is { } target ? !string.IsNullOrWhiteSpace(target.Value)
            : root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Any();
    }

    static string? Word(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object ? Json.Str(e, name) : null;

    /// <summary>Lo que pide un teléfono, con lo que adjuntó. Contesta cuando se sabe qué pasó, no antes.</summary>
    public Task<string> Handle(string phone, JsonElement request, IReadOnlyList<PhoneFile>? files = null) => Word(request, "type") switch
    {
        "close_session" when Json.Str(request, "session") is { } key => CloseAsync(key),
        "send_message" when Json.Str(request, "session") is { } key && Json.Str(request, "message") is { } id && Json.Str(request, "text") is { } text =>
            OrderAsync(new PhoneOrder(++_orders, key, id, text, Files: files)),
        "open_session" when Json.Str(request, "agent") is { } agent && Json.Str(request, "project") is { } project
            && Json.Str(request, "message") is { } id && Json.Str(request, "text") is { } text && _start is not null =>
            OrderAsync(new PhoneOrder(++_orders, "", id, text, new PhoneOpening(agent, project, Json.Str(request, "branch"), Json.Str(request, "model"), Json.Str(request, "effort")), Files: files)),
        "move_task" when Json.Str(request, "plan") is { } plan && Json.Str(request, "task") is { } task
            && Json.Str(request, "from") is { } from && Json.Str(request, "to") is { } to && _plans is not null =>
            OrderAsync(new PhoneOrder(++_orders, "", Move: new PhoneMove(plan, task, from, to))),
        "comment" when Json.Str(request, "canvas") is { } canvas && Json.Str(request, "section") is { } section
            && Json.Str(request, "message") is { } id && Json.Str(request, "text") is { } text && _canvases is not null =>
            OrderAsync(new PhoneOrder(++_orders, "", id, text, Comment: new PhoneComment(canvas, section))),
        "choose_model" when Json.Str(request, "session") is { } key && Json.Str(request, "model") is { } model =>
            ChangeAsync(key, new PhoneChange(phone) { Model = model }),
        "choose_effort" when Json.Str(request, "session") is { } key && Json.Str(request, "effort") is { } effort =>
            ChangeAsync(key, new PhoneChange(phone) { Effort = effort }),
        "choose_mode" when Json.Str(request, "session") is { } key && Json.Str(request, "mode") is { } mode =>
            ChangeAsync(key, new PhoneChange(phone) { Mode = mode, Confirmed = Says(request, "confirmed") }),
        "choose_specialists" when Json.Str(request, "session") is { } key && request.TryGetProperty("specialists", out var all)
            && all.ValueKind == JsonValueKind.Array && all.EnumerateArray().All(s => s.ValueKind == JsonValueKind.String) =>
            ChangeAsync(key, new PhoneChange(phone) { Specialists = [.. all.EnumerateArray().Select(s => s.GetString()!)] }),
        "stop_turn" when Json.Str(request, "session") is { } key => OrderAsync(new PhoneOrder(++_orders, key)),
        "rename_session" when Json.Str(request, "session") is { } key && Json.Str(request, "title") is { } name =>
            OrderAsync(new PhoneOrder(++_orders, key, Name: name)),
        "send_now" when Json.Str(request, "session") is { } key && Json.Str(request, "item") is { } item =>
            OrderAsync(new PhoneOrder(++_orders, key, Waiting: new PhoneWaiting(item, Cut: Says(request, "cut")))),
        "remove_message" when Json.Str(request, "session") is { } key && Json.Str(request, "item") is { } item =>
            OrderAsync(new PhoneOrder(++_orders, key, Waiting: new PhoneWaiting(item, Remove: true))),
        "answer_permission" when Json.Str(request, "permission") is { } id && request.TryGetProperty("choice", out var choice) =>
            Task.FromResult(Answer(phone, id, choice)),
        "see_alert" when Json.Str(request, "alert") is { } id && request.TryGetProperty("news", out var news) && news.ValueKind == JsonValueKind.Number && news.TryGetInt32(out var which) && See is { } see =>
            SeeAsync(see, id, which),
        "answer_question" when Json.Str(request, "question") is { } id && request.TryGetProperty("picked", out var picked) => ReplyAsync(id, picked),
        "create_theme" or "cancel_theme" or "delete_theme" or "rename_theme" when Themes is { } themes => Task.FromResult(themes(request)),
        _ => Task.FromResult(PhoneReply.NotSupported),
    };

    static async Task<string> SeeAsync(Func<string, int, Task<bool>> see, string id, int news)
    {
        try { return await see(id, news) ? PhoneReply.Done : PhoneReply.TooLate; }
        catch (Exception ex) when (ex is CanvasException or IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
            return PhoneReply.Failed;
        }
    }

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

    /// <summary>
    /// La contesta la Console en su bloque, que es donde se sabe si alguien se adelantó: en el bloque, en la isla o en otro
    /// teléfono. Vale la primera.
    /// </summary>
    async Task<string> ReplyAsync(string id, JsonElement picked)
    {
        if (_pending.FirstOrDefault(i => i.Id == id) is not { } item || !Asks(item) || SessionOf(item) is not { } session) return PhoneReply.TooLate;
        if (item.Request.Asking is not { } asking || PhoneQuestions.Answerable(item.Request) is not { } questions) return PhoneReply.SeeOnComputer;
        if (PhoneQuestions.Picks(questions, picked) is not { } picks) return PhoneReply.Failed;
        var reply = await OrderAsync(new PhoneOrder(++_orders, session.Key, Answer: new PhoneAnswer(asking, picks)));
        if (reply is PhoneReply.Done or PhoneReply.TooLate) replied?.Invoke(item);
        return reply;
    }

    static bool Says(JsonElement request, string name) => request.TryGetProperty(name, out var said) && said.ValueKind == JsonValueKind.True;

    Task<string> ChangeAsync(string key, PhoneChange change) => OrderAsync(new PhoneOrder(++_orders, key, Change: change));

    async Task<string> OrderAsync(PhoneOrder asked)
    {
        // Lo que no es de una sesión (abrir otra, un plan, un canvas) pide que haya alguna abierta.
        var inSession = asked is { Open: null, Move: null, Comment: null };
        if (inSession ? _sessions.All(s => s.Key != asked.Session) : _sessions.Count == 0) return PhoneReply.AlreadyClosed;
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
