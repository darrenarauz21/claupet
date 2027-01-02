using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>Qué es cada bloque de una sesión de agente en la Terminal.</summary>
enum AgentBlockKind { Ask, Say, Think, Step, Todo, Permission, Done, Notice }

/// <summary>Cómo va un paso (una herramienta): corriendo, esperando un permiso, listo, con error o rechazado.</summary>
enum StepState { Running, Waiting, Done, Failed, Denied }

/// <summary>Lo que se responde a un permiso desde su bloque.</summary>
enum PermissionAnswer { Allow, AllowAlways, Deny }

sealed record TodoItem(string Text, string Status);

/// <summary>
/// Un bloque de la sesión: un pedido, una respuesta, lo que pensó, un paso (leyó, buscó, editó…), la lista de tareas,
/// un permiso o el cierre del turno. AgentTranscript lo cambia al llegar los eventos; la vista lo vuelve a pintar.
/// </summary>
sealed class AgentBlock
{
    static long _count;

    public required AgentBlockKind Kind { get; init; }
    /// <summary>El de este bloque y de ningún otro mientras la Console siga abierta: con él lo reconocen los teléfonos.</summary>
    public long Number { get; } = Interlocked.Increment(ref _count);
    /// <summary>En un pedido escrito en un teléfono, el id que le puso; null si se escribió aquí.</summary>
    public string? Message { get; set; }
    /// <summary>En un pedido, que se escribió con el agente en un turno, y qué pasó con él; null, nada que decir.</summary>
    public bool Late { get; init; }
    public Delivery? Delivery { get; set; }
    /// <summary>En un pedido de un teléfono con adjuntos, lo que se escribió, sin sus marcas, y cómo se llama cada uno.</summary>
    public string? Typed { get; set; }
    public IReadOnlyList<string>? Attached { get; set; }
    /// <summary>Dónde están esos archivos: se borran si se quita antes de que el agente lo lea.</summary>
    public IReadOnlyList<string>? Files { get; set; }
    /// <summary>En un pedido, cuántas imágenes llevaba.</summary>
    public int Images { get; init; }
    /// <summary>El id del paso (tool_use_id) o de la parte del mensaje («msg_…:2»).</summary>
    public string Id { get; init; } = "";
    /// <summary>El pedido, la respuesta o el aviso; en un paso, sobre qué trabaja (el archivo, el comando); en un permiso, qué pide.</summary>
    public string Text
    {
        get
        {
            if (_growing is { } growing && _text.Length != growing.Length) _text = growing.ToString();
            return _text;
        }
        set
        {
            _text = value;
            _growing = null;
        }
    }

    string _text = "";
    /// <summary>Lo que va llegando (Append): el texto se arma recién cuando alguien lo lee.</summary>
    System.Text.StringBuilder? _growing;

    /// <summary>
    /// Suma un pedazo de la respuesta (o de lo que piensa) sin copiar todo lo anterior: una respuesta larga llega en miles
    /// de pedazos y con «Text += pedazo» cada uno copiaba el texto entero.
    /// </summary>
    public void Append(string piece)
    {
        if (piece.Length == 0) return;
        _growing ??= new System.Text.StringBuilder(_text, Math.Max(256, _text.Length * 2));
        _growing.Append(piece);
    }
    public string? Tool { get; init; }
    /// <summary>En un paso que corre un comando, lo que el agente dice que hace, en palabras; null si no lo dijo.</summary>
    public string? Summary { get; set; }
    /// <summary>
    /// El paso que delegó (Task o Agent) si lo hizo su subagente; null si es de la conversación principal. Lo de un
    /// subagente se ve en su carril, debajo de ese paso, y no mezclado con lo que responde la sesión.
    /// </summary>
    public string? Parent { get; set; }
    public StepState State { get; set; }
    /// <summary>Todavía llega texto (respuesta) o sigue pensando.</summary>
    public bool Open { get; set; }
    /// <summary>Las primeras líneas de lo que devolvió el paso.</summary>
    public string? Output { get; set; }
    /// <summary>Las líneas del cambio, con «+», «-» o « » adelante (solo las primeras).</summary>
    public IReadOnlyList<string> Diff { get; set; } = [];
    public int Added { get; set; }
    public int Removed { get; set; }
    public long Tokens { get; set; }
    public IReadOnlyList<TodoItem> Todos { get; set; } = [];
    /// <summary>Los datos de un paso MCP (McpSteps.Args): sobre qué trabaja, en pares clave y valor.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Args { get; set; } = [];
    /// <summary>Cuándo empezó y cuándo terminó un paso (lo que tardó).</summary>
    public DateTimeOffset? Started { get; set; }
    public DateTimeOffset? Finished { get; set; }

    // Un permiso: a qué pedido responde, a qué paso pertenece y lo que hace falta para contestarlo.
    public string? RequestId { get; init; }
    /// <summary>Con el que lo nombra la bandeja. Nunca se repite: los de RequestId empiezan de nuevo al reabrir Codex.</summary>
    public string Asking => _asking ??= Guid.NewGuid().ToString("N");
    string? _asking;
    public string? StepId { get; init; }
    public JsonNode? Input { get; init; }
    public JsonNode? Suggestions { get; init; }
    public PermissionAnswer? Answer { get; set; }
    /// <summary>Si pide responder preguntas (AskUserQuestion): las preguntas y, ya respondidas, lo elegido en cada una.</summary>
    public IReadOnlyList<AskedQuestion>? Questions { get; init; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? Picks { get; set; }
    /// <summary>Se respondió en la isla, no en el bloque.</summary>
    public bool FromIsland { get; set; }
    /// <summary>Se permitió para toda la sesión, no solo esta vez.</summary>
    public bool InSession { get; set; }
    /// <summary>Por qué se rechazó, si lo escribió la persona.</summary>
    public string? Reason { get; set; }
    /// <summary>El aviso del freno (Workspace): el comando puede llevarse o pisar trabajo de otra sesión; null, ninguno.</summary>
    public string? Warning { get; set; }

    // El cierre del turno.
    public double Cost { get; init; }
    public TimeSpan Duration { get; init; }
    public int Turns { get; init; }
    public bool Failed { get; init; }
}

/// <summary>
/// La sesión de un agente vista como bloques: lee los eventos de Claude Code en modo estructurado (-p con
/// --input-format y --output-format stream-json) y arma con ellos los bloques, sin la pantalla de la TUI. Cada
/// evento es una línea de JSON; Apply devuelve los bloques que cambiaron. No abre procesos: se prueba con líneas.
/// </summary>
sealed partial class AgentTranscript
{
    /// <summary>Cuántas líneas de la salida de un paso y del cambio se guardan para mostrar.</summary>
    const int OutputLines = 6, DiffLines = 40;

    readonly List<AgentBlock> _blocks = [];
    readonly Dictionary<string, int> _parts = [];
    /// <summary>De quién es la línea que se lee: el paso del subagente que la escribió o null (la sesión).</summary>
    string? _parent;
    /// <summary>El mensaje que se transmite ahora, por quién lo transmite (la sesión, "", o el paso de un subagente).</summary>
    readonly Dictionary<string, string> _streamingMessage = [];
    /// <summary>La entrada de cada paso que se está transmitiendo, por su parte del mensaje («quién|msg_…:2»).</summary>
    readonly Dictionary<string, StreamedStep> _streamingSteps = [];
    /// <summary>
    /// Los pasos que se vieron empezar en la transmisión y cuyo mensaje completo todavía no llegó, con quién los
    /// transmite. Si la respuesta se corta (se cae la conexión), Claude Code la pide de nuevo y ese mensaje no llega nunca.
    /// </summary>
    readonly Dictionary<string, string> _unconfirmed = [];

    sealed record StreamedStep(AgentBlock Step, StringBuilder Input);

    /// <summary>Hasta dónde se busca sobre qué trabaja un paso en su entrada parcial (después viene el contenido).</summary>
    const int PartialInputLimit = 8 * 1024;

    public IReadOnlyList<AgentBlock> Blocks => _blocks;
    public string? SessionId { get; private set; }

    /// <summary>La sesión recibió un nombre en el agente (/rename de Claude Code, el del hilo de Codex).</summary>
    public event Action<string>? Titled;

    internal void OnTitled(string? title)
    {
        if (!string.IsNullOrWhiteSpace(title)) Titled?.Invoke(title);
    }

    public string? Model { get; private set; }
    /// <summary>Los modelos que ofrece Claude Code en esta sesión (la respuesta a initialize); null hasta que responde.</summary>
    public IReadOnlyList<ClaudeModel>? Offered { get; private set; }
    /// <summary>Los comandos de barra («/») que anunció el agente en esta sesión; vacío hasta que los diga.</summary>
    public IReadOnlyList<AgentCommand> Commands { get; private set; } = [];
    public string? Cwd { get; private set; }
    public string? PermissionMode { get; private set; }
    /// <summary>El modo con el que abrió la sesión: el configurado en Claude Code si Claupet no le pidió otro.</summary>
    public string? SessionMode { get; private set; }
    /// <summary>Hay un turno en curso: desde que se envía un pedido hasta su resultado.</summary>
    public bool Busy
    {
        get;
        private set
        {
            if (value && !field)
            {
                Turn++;
                _stopped = null;
                _interrupted = false;
            }
            field = value;
        }
    }
    /// <summary>Lo que el agente dejó corriendo aparte (comandos, subagentes): sigue vivo aunque el turno haya terminado.</summary>
    public int BackgroundTasks { get; private set; }
    /// <summary>El uso de la cuenta (0–100), si llegó: la sesión de 5 horas y la semana.</summary>
    public double? FiveHour { get; private set; }
    public double? SevenDay { get; private set; }
    /// <summary>Lo que ocupa la conversación en el contexto (tokens del último mensaje) y cuánto cabe.</summary>
    public long ContextUsed { get; private set; }
    public long ContextWindow { get; private set; }

    /// <summary>El contexto usado, 0–100, si ya se sabe cuánto cabe.</summary>
    public double? ContextPercent => ContextWindow > 0 ? Math.Min(100, ContextUsed * 100.0 / ContextWindow) : null;

    /// <summary>El último turno se cortó por el límite de uso de la cuenta (con o sin hora de reinicio conocida).</summary>
    public bool LimitHit { get; private set; }
    /// <summary>Si el último turno se cortó por el límite de uso: cuándo se reinicia, si se sabe. Null si no.</summary>
    public DateTimeOffset? LimitResetsAt { get; private set; }

    /// <summary>En este turno el agente dijo que la cuenta llegó a su límite (un rate_limit_event «rejected» o un error «rate_limit»).</summary>
    bool _limitRejected;
    /// <summary>La hora de reinicio que dio el aviso de límite de este turno.</summary>
    DateTimeOffset? _limitResets;
    /// <summary>Cuándo se reinicia cada ventana de uso agotada (llegó al 100 % o la rechazaron), por su nombre.</summary>
    readonly Dictionary<string, DateTimeOffset> _exhausted = [];
    /// <summary>El texto del último mensaje que no respondió ningún modelo («&lt;synthetic&gt;»): ahí llega el aviso de límite.</summary>
    string? _syntheticText;

    /// <summary>Un pedido de la persona: su bloque y empieza un turno.</summary>
    /// <summary>Lo pedido en una sesión anterior (al retomarla): se ve igual, sin que el agente se ponga a trabajar.</summary>
    public AgentBlock Past(string text)
    {
        Close(all: true);
        return Add(new AgentBlock { Kind = AgentBlockKind.Ask, Text = text });
    }

    /// <summary>Terminó de leerse una sesión anterior: lo que quedó abierto se cierra y el agente no está trabajando.</summary>
    public void EndReplay(string? sessionId)
    {
        Close(all: true);
        Busy = false;
        SessionId = sessionId ?? SessionId;
        // Lo leído es de antes: un límite de entonces no se sigue ahora, ni corren las tareas que lanzó.
        ForgetLimit();
        ForgetTasks();
    }

    public AgentBlock Ask(string text, int images = 0)
    {
        var block = Add(new AgentBlock { Kind = AgentBlockKind.Ask, Text = text, Images = images, Late = Busy });
        Busy = true;
        LastAsk = Clock();
        // Un pedido nuevo: lo del límite era del turno anterior.
        ForgetLimit();
        return block;
    }

    void ForgetLimit()
    {
        LimitHit = false;
        LimitResetsAt = null;
        _limitRejected = false;
        _limitResets = null;
        _syntheticText = null;
        _stopped = null;
        _claudeError = null;
    }

    /// <summary>Algo entre la persona y Claupet, no el agente (un comando de una extensión): no toca el turno en curso.</summary>
    public AgentBlock Aside(AgentBlockKind kind, string text) => Add(new AgentBlock { Kind = kind, Text = text });

    /// <summary>Un aviso de la app (la sesión terminó, no se encontró Claude Code…).</summary>
    public AgentBlock Notice(string text)
    {
        Close(all: true);
        Busy = false;
        return Add(new AgentBlock { Kind = AgentBlockKind.Notice, Text = text });
    }

    /// <summary>Lee una línea de la salida. Las que no son JSON (o no se conocen) no cambian nada.</summary>
    public IReadOnlyList<AgentBlock> Apply(string line)
    {
        if (line.Length == 0 || line[0] != '{') return [];
        try
        {
            using var doc = JsonDocument.Parse(line);
            var changed = new List<AgentBlock>();
            Apply(doc.RootElement, changed);
            return changed;
        }
        catch (JsonException) { return []; }
    }

    /// <summary>
    /// Una línea del .jsonl de una sesión, ya leída (ClaudeHistory.Replay): igual que Apply, pero el detalle de cada
    /// resultado (el diff) viene como «toolUseResult» y manda sobre «tool_use_result». Así no se vuelve a leer la línea.
    /// </summary>
    internal void ApplyRecorded(JsonElement r)
    {
        _recorded = true;
        try { Apply(r, []); }
        finally { _recorded = false; }
    }

    /// <summary>Se está leyendo una línea del .jsonl (ApplyRecorded), no la salida de Claude Code.</summary>
    bool _recorded;

    /// <summary>
    /// La hora del evento que se lee: la que trae la línea (el historial de Claude Code la guarda) o, si no la trae (lo
    /// que llega en vivo), la de ahora. Así lo que tardó un paso es cierto también al reabrir una sesión.
    /// </summary>
    DateTimeOffset _eventTime;

    DateTimeOffset EventTime() => _eventTime == default ? Clock() : _eventTime;

    void Apply(JsonElement r, List<AgentBlock> changed)
    {
        _eventTime = Json.Str(r, "timestamp") is { } stamp && DateTimeOffset.TryParse(stamp, global::System.Globalization.CultureInfo.InvariantCulture,
            global::System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : default;
        // Lo que escribe un subagente llega con el paso que lo delegó: va a su carril.
        _parent = Json.Str(r, "parent_tool_use_id") is { Length: > 0 } parent ? parent : null;
        // Un subagente en segundo plano que escribe sigue vivo (AgentTranscript.Tasks.cs).
        if (_parent is not null) HeardFrom(_parent);
        try { Route(r, changed); }
        finally { _parent = null; }
    }

    /// <summary>Los bloques de un subagente: los del paso que lo delegó, en orden.</summary>
    public IEnumerable<AgentBlock> Lane(string stepId) => _blocks.Where(b => b.Parent == stepId);

    /// <summary>El paso con ese id (de la sesión o de un subagente); null si no está.</summary>
    public AgentBlock? StepById(string? id) => Step(id);

    void Route(JsonElement r, List<AgentBlock> changed)
    {
        switch (Json.Str(r, "type"))
        {
            case "system":
                System(r, changed);
                break;
            case "stream_event" when r.TryGetProperty("event", out var e):
                if (Json.Str(e, "type") == "message_start") Busy = true; // el modelo empezó a responder (ver abajo)
                Stream(e, Json.Str(r, "parent_tool_use_id") ?? "", changed);
                break;
            case "assistant" when r.TryGetProperty("message", out var m):
                // El modelo que respondió de verdad (en modo plan, Claude Code puede usar otro que el de init). Los mensajes
                // locales, como el de /exit, vienen con «<synthetic>»: no los respondió ningún modelo.
                if (_parent is not null) { } // el modelo, el uso y el límite son los de la sesión, no los de un subagente
                else if (Json.Str(m, "model") is { } used && !used.StartsWith('<'))
                {
                    SaysModel(used);
                    // Un turno que Claude Code empezó solo (al terminar una tarea en segundo plano, por ejemplo) no pasa por
                    // Ask: sin esto, trabajaba con la luz de la pestaña apagada. El resultado del turno la vuelve a apagar.
                    Busy = true;
                }
                else if (Json.Str(m, "model") is { } synthetic && synthetic.StartsWith('<')) _syntheticText = TextOf(m);
                if (_parent is null) _claudeError = Json.Str(r, "error");
                // El mensaje con que Claude Code avisa que la cuenta llegó a su límite viene marcado con este error.
                if (Json.Str(r, "error") == "rate_limit") _limitRejected = true;
                Assistant(m, changed);
                break;
            case "user" when r.TryGetProperty("message", out var m):
                // El aviso de que terminó una tarea en segundo plano llega como un mensaje (AgentTranscript.Tasks.cs).
                TaskNotices(m);
                // Los «isReplay» son ecos de lo que hizo el anfitrión (cambiar el modelo): no son pedidos de la persona.
                if (!(r.TryGetProperty("isReplay", out var replay) && replay.ValueKind == JsonValueKind.True)) Results(r, m, changed);
                break;
            case "control_response" when r.TryGetProperty("response", out var response):
                if (!WithdrawReply(response)) Response(response, changed);
                break;
            case "control_cancel_request" when Json.Str(r, "request_id") is { } withdrawn
                && _blocks.LastOrDefault(b => b.Kind == AgentBlockKind.Permission && b.RequestId == withdrawn) is { Answer: null } permission:
                // Se cortó el turno: ya no espera respuesta.
                permission.Answer = PermissionAnswer.Deny;
                Touch(permission, changed);
                break;
            case "command_lifecycle":
                Lifecycle(r);
                break;
            case "control_request" when r.TryGetProperty("request", out var req) && Json.Str(req, "subtype") == "can_use_tool":
                Permission(r, req, changed);
                break;
            case "rate_limit_event" when r.TryGetProperty("rate_limit_info", out var info) && info.ValueKind == JsonValueKind.Object:
                RateLimit(info);
                break;
            case "result":
                Result(r, changed);
                break;
        }
    }

    void System(JsonElement r, List<AgentBlock> changed)
    {
        switch (Json.Str(r, "subtype"))
        {
            case "init":
                SessionId = Json.Str(r, "session_id") ?? SessionId;
                SaysModel(Json.Str(r, "model"));
                Cwd = Json.Str(r, "cwd") ?? Cwd;
                SaysMode(Json.Str(r, "permissionMode"));
                SessionMode ??= PermissionMode;
                // Los comandos de barra de la sesión (/model, /compact, los del proyecto…): los menús los muestran tal cual.
                if (r.TryGetProperty("slash_commands", out var slash) && AgentCommands.Parse(slash) is { Count: > 0 } commands) Commands = commands;
                break;
            case "session_title_changed":
                OnTitled(Json.Str(r, "title"));
                break;
            case "commands_changed" when r.TryGetProperty("commands", out var updated) && AgentCommands.Parse(updated) is { Count: > 0 } list:
                // A mitad de la sesión (skills o comandos que aparecen al trabajar en una carpeta): la lista nueva reemplaza la de antes.
                Commands = list;
                break;
            case "thinking_tokens":
                // Antes del bloque de lo que pensó (o sin mensajes parciales) llega solo la cuenta de tokens.
                var think = OpenThink() ?? Add(new AgentBlock { Kind = AgentBlockKind.Think, Open = true, Id = "" }, changed);
                think.Tokens = (long)Json.Num(r, "estimated_tokens");
                Touch(think, changed);
                break;
            case "status":
                SaysMode(Json.Str(r, "permissionMode"));
                // Mientras resume la conversación avisa «compacting» (y lo repite); si falla, el aviso que lo cierra lo dice.
                if (Json.Str(r, "status") == "compacting") CompactStarted(changed);
                else if (Compacting && Json.Str(r, "compact_result") == "failed")
                {
                    CompactEnded(0, 0, failed: true, changed);
                    if (Json.Str(r, "compact_error") is { Length: > 0 } why) _compact!.Output = why;
                }
                break;
            case "compact_boundary":
                r.TryGetProperty("compact_metadata", out var compacted);
                CompactEnded((long)Json.Num(compacted, "pre_tokens"), (long)Json.Num(compacted, "post_tokens"), failed: false, changed);
                break;
            case "background_tasks_changed" when r.TryGetProperty("tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array:
                BackgroundTasks = tasks.GetArrayLength();
                TaskEvent("background_tasks_changed", r, changed);
                break;
            case "task_started" or "task_progress" or "task_notification":
                TaskEvent(Json.Str(r, "subtype")!, r, changed);
                // La cuenta para la pausa automática (AgentTranscript.Liveness.cs).
                LivenessEvent(r);
                break;
            case "task_updated":
                LivenessEvent(r);
                break;
            case "permission_denied" when Step(Json.Str(r, "tool_use_id")) is { } step:
                step.State = StepState.Denied;
                Touch(step, changed);
                break;
        }
    }

    /// <summary>
    /// Los eventos parciales (--include-partial-messages): el texto llega a medida que se escribe, y la entrada de un paso
    /// también, así que el paso dice sobre qué trabaja (el archivo, el comando) antes de que llegue su mensaje completo.
    /// by: quién transmite ("" la sesión; si no, el paso del subagente).
    /// </summary>
    void Stream(JsonElement e, string by, List<AgentBlock> changed)
    {
        switch (Json.Str(e, "type"))
        {
            case "message_start" when e.TryGetProperty("message", out var m):
                // Empieza otra respuesta: lo que la anterior dejó a medias ya no va a llegar.
                Cut(by, changed);
                _streamingMessage[by] = Json.Str(m, "id") ?? "";
                if (_parent is null) Usage(m, changed);
                break;
            case "content_block_start" when e.TryGetProperty("content_block", out var block):
                var key = $"{_streamingMessage.GetValueOrDefault(by)}:{(int)Json.Num(e, "index")}";
                switch (Json.Str(block, "type"))
                {
                    case "thinking":
                        // Si ya llegó la cuenta de tokens, ese es su bloque.
                        if (OpenThink() is null) Add(new AgentBlock { Kind = AgentBlockKind.Think, Id = key, Open = true }, changed);
                        break;
                    case "text":
                        Close(changed);
                        Add(new AgentBlock { Kind = AgentBlockKind.Say, Id = key, Open = true }, changed);
                        break;
                    case "tool_use" when Json.Str(block, "id") is { } id:
                        Close(changed);
                        var known = Step(id) is not null;
                        var step = StepFor(id, Json.Str(block, "name"), changed);
                        if (known) break;
                        _unconfirmed[id] = by;
                        _streamingSteps[StreamKey(by, e)] = new StreamedStep(step, new StringBuilder());
                        // Canvas en vivo: la entrada de canvas_create y canvas_edit se junta entera (AgentTranscript.Canvas.cs).
                        CanvasStart(StreamKey(by, e), id, Json.Str(block, "name"));
                        break;
                }
                break;
            case "content_block_delta" when e.TryGetProperty("delta", out var delta):
                switch (Json.Str(delta, "type"))
                {
                    case "text_delta" when Json.Str(delta, "text") is { } piece:
                        if (_blocks.LastOrDefault(b => b.Kind == AgentBlockKind.Say && b.Open && b.Parent == _parent) is { } say)
                        {
                            say.Append(piece);
                            Touch(say, changed);
                        }
                        break;
                    case "input_json_delta" when Json.Str(delta, "partial_json") is { Length: > 0 } json
                        && _streamingSteps.TryGetValue(StreamKey(by, e), out var streamed):
                        PartialInput(streamed, json, changed);
                        CanvasDelta(StreamKey(by, e), json);
                        break;
                }
                break;
        }
    }

    string StreamKey(string by, JsonElement e) =>
        $"{by}|{_streamingMessage.GetValueOrDefault(by)}:{(int)Json.Num(e, "index")}";

    /// <summary>
    /// Un pedazo de la entrada de un paso: en cuanto termina de llegar la ruta, el comando o lo que busca, el paso lo
    /// muestra. Pasado el límite (el contenido de un archivo, por ejemplo) se deja de juntar.
    /// </summary>
    void PartialInput(StreamedStep streamed, string json, List<AgentBlock> changed)
    {
        if (streamed.Step.Text.Length > 0 || streamed.Input.Length > PartialInputLimit) return;
        streamed.Input.Append(json);
        if (AgentSteps.PartialTarget(streamed.Step.Tool, streamed.Input.ToString(), Cwd) is not { Length: > 0 } target) return;
        streamed.Step.Text = target;
        Touch(streamed.Step, changed);
    }

    /// <summary>
    /// Los pasos que empezaron a llegar y cuyo mensaje completo nunca llegó (la respuesta se cortó y Claude Code la pidió de
    /// nuevo, o terminó el turno): no se ejecutaron, así que no quedan girando. by null: los de todos.
    /// </summary>
    void Cut(string? by, List<AgentBlock> changed)
    {
        foreach (var (id, owner) in _unconfirmed.ToList())
        {
            if (by is not null && owner != by) continue;
            _unconfirmed.Remove(id);
            if (Step(id) is not { State: StepState.Running } step) continue;
            step.State = StepState.Failed;
            step.Output = L.T("Se cortó la respuesta antes de terminar este paso: no se ejecutó.");
            Touch(step, changed);
        }
        foreach (var key in _streamingSteps.Keys.Where(k => by is null || k.StartsWith(by + "|", StringComparison.Ordinal)).ToList())
            _streamingSteps.Remove(key);
        CanvasCut(by);
    }

    /// <summary>
    /// Un mensaje completo: llega una parte por evento y en orden, así que la enésima parte de un mensaje es la del
    /// índice n de los eventos parciales. Lo completo reemplaza a lo que se armó por partes.
    /// </summary>
    void Assistant(JsonElement m, List<AgentBlock> changed)
    {
        if (_parent is null) Usage(m, changed);
        var message = Json.Str(m, "id") ?? "";
        if (!m.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return;
        foreach (var part in content.EnumerateArray())
        {
            _parts.TryGetValue(message, out var n);
            _parts[message] = n + 1;
            var key = $"{message}:{n}";
            switch (Json.Str(part, "type"))
            {
                case "text" when Json.Str(part, "text") is { } text:
                    var say = _blocks.LastOrDefault(b => b.Kind == AgentBlockKind.Say && b.Id == key);
                    if (say is null)
                    {
                        Close(changed);
                        say = Add(new AgentBlock { Kind = AgentBlockKind.Say, Id = key }, changed);
                    }
                    say.Text = text;
                    say.Open = false;
                    Touch(say, changed);
                    break;
                case "thinking":
                    var think = _blocks.LastOrDefault(b => b.Kind == AgentBlockKind.Think && (b.Id == key || (b.Open && b.Parent == _parent)))
                        ?? Add(new AgentBlock { Kind = AgentBlockKind.Think, Id = key }, changed);
                    think.Open = false;
                    Touch(think, changed);
                    break;
                case "tool_use" when Json.Str(part, "id") is { } id:
                    Close(changed);
                    _unconfirmed.Remove(id);
                    var name = Json.Str(part, "name");
                    part.TryGetProperty("input", out var input);
                    if (input.ValueKind == JsonValueKind.Object) CanvasComplete(id, input.GetRawText());
                    if (RunsInBackground(name, input)) BackgroundStep(id);
                    TodoStep(id, name, input);
                    if (name == "TodoWrite") Todos(input, changed);
                    else
                    {
                        var step = StepFor(id, name, changed);
                        AgentSteps.Describe(step, name, input, Cwd);
                        Touch(step, changed);
                    }
                    break;
            }
        }
    }

    /// <summary>Los resultados de los pasos (llegan como un mensaje de la persona).</summary>
    void Results(JsonElement r, JsonElement m, List<AgentBlock> changed)
    {
        if (!m.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return;
        foreach (var part in content.EnumerateArray())
        {
            if (Json.Str(part, "type") != "tool_result") continue;
            var failed = part.TryGetProperty("is_error", out var error) && error.ValueKind == JsonValueKind.True;
            // El paso que lanzó una tarea en segundo plano: si quedó corriendo (AgentTranscript.Tasks.cs).
            StepResult(Json.Str(part, "tool_use_id"), failed, r);
            CanvasResult(Json.Str(part, "tool_use_id"), failed, ResultText(part));
            if (Step(Json.Str(part, "tool_use_id")) is not { } step) continue;
            if (step.State != StepState.Denied) step.State = failed ? StepState.Failed : StepState.Done;
            step.Finished ??= EventTime();
            step.Output = FirstLines(ResultText(part));
            if (Detail(r) is { ValueKind: JsonValueKind.Object } detail)
            {
                Changes(step, detail);
                TodoResult(step, failed, detail);
            }
            Touch(step, changed);
        }
    }

    /// <summary>El detalle de los resultados: en el .jsonl, «toolUseResult» (si no es null) manda sobre «tool_use_result».</summary>
    JsonElement? Detail(JsonElement r)
    {
        if (_recorded && r.TryGetProperty("toolUseResult", out var recorded) && recorded.ValueKind != JsonValueKind.Null) return recorded;
        return r.TryGetProperty("tool_use_result", out var detail) ? detail : null;
    }

    void Permission(JsonElement r, JsonElement req, List<AgentBlock> changed)
    {
        var tool = Json.Str(req, "tool_name");
        var stepId = Json.Str(req, "tool_use_id");
        req.TryGetProperty("input", out var input);
        req.TryGetProperty("permission_suggestions", out var suggestions);
        if (Step(stepId) is { } step)
        {
            step.State = StepState.Waiting;
            Touch(step, changed);
        }
        var target = AgentSteps.Target(tool, input, Cwd);
        Add(new AgentBlock
        {
            Kind = AgentBlockKind.Permission,
            Id = Json.Str(r, "request_id") ?? "",
            RequestId = Json.Str(r, "request_id"),
            StepId = stepId,
            Tool = tool,
            Text = target.Length > 0 ? target : Json.Str(req, "description") ?? "",
            Input = Node(input),
            Suggestions = Node(suggestions),
            Questions = tool == "AskUserQuestion" ? Approvals.QuestionsOf(input) : null,
        }, changed);
    }

    /// <summary>La respuesta a lo que pidió el anfitrión: el modelo o el modo nuevos, o el error (que queda como aviso).</summary>
    void Response(JsonElement response, List<AgentBlock> changed)
    {
        if (Json.Str(response, "subtype") == "error")
        {
            if (Json.Str(response, "request_id")?.StartsWith(AgentProtocol.Quiet, StringComparison.Ordinal) == true) return;
            Refused++;
            if (Json.Str(response, "error") is { Length: > 0 } error) Add(new AgentBlock { Kind = AgentBlockKind.Notice, Text = error }, changed);
            return;
        }
        if (!response.TryGetProperty("response", out var body) || body.ValueKind != JsonValueKind.Object) return;
        SaysModel(Json.Str(body, "model"));
        SaysMode(Json.Str(body, "mode"));
        if (body.TryGetProperty("models", out var models) && ClaudeModels.Parse(models) is { Count: > 0 } offered) Offered = offered;
    }

    /// <summary>
    /// El uso de la cuenta que manda Claude Code: el porcentaje de la sesión de 5 horas y de la semana, cuándo se reinicia
    /// cada ventana agotada y si rechazó el pedido por el límite («status»: «rejected», con su «resetsAt» en segundos).
    /// </summary>
    void RateLimit(JsonElement info)
    {
        if (info.TryGetProperty("unifiedWindows", out var windows) && windows.ValueKind == JsonValueKind.Object)
        {
            if (windows.TryGetProperty("five_hour", out var five)) FiveHour = Json.Num(five, "utilization") * 100;
            if (windows.TryGetProperty("seven_day", out var seven)) SevenDay = Json.Num(seven, "utilization") * 100;
            foreach (var window in windows.EnumerateObject())
            {
                if (window.Value.ValueKind != JsonValueKind.Object) continue;
                var rejected = Json.Str(window.Value, "status") == "rejected";
                if ((rejected || Json.Num(window.Value, "utilization") >= 1) && LimitResume.FromEpoch(Json.Num(window.Value, "resetsAt")) is { } at)
                    _exhausted[window.Name] = at;
                else _exhausted.Remove(window.Name);
                if (rejected)
                {
                    _limitRejected = true;
                    if (LimitResume.FromEpoch(Json.Num(window.Value, "resetsAt")) is { } when) _limitResets = Later(_limitResets, when);
                }
            }
        }
        if (Json.Str(info, "status") != "rejected") return;
        _limitRejected = true;
        if (LimitResume.FromEpoch(Json.Num(info, "resetsAt")) is { } resets) _limitResets = Later(_limitResets, resets);
    }

    static DateTimeOffset Later(DateTimeOffset? a, DateTimeOffset b) => a is { } x && x > b ? x : b;

    /// <summary>
    /// Al cerrar un turno: si se cortó por el límite de uso y cuándo se reinicia. Cuenta como límite si el turno falló (o
    /// lo cerró un mensaje sin modelo) con el aviso de límite, o si Claude Code rechazó el pedido por el límite y el turno no
    /// terminó bien: con el uso extra de la cuenta, un rechazo puede no cortar nada. La hora sale del rechazo, del texto
    /// del aviso o, si no, de la ventana agotada que más tarda en reiniciarse.
    /// </summary>
    void NoteLimit(string? result, bool failed)
    {
        var text = failed && LimitResume.IsLimitText(result) ? result : _syntheticText;
        var said = LimitResume.IsLimitText(text);
        LimitHit = said || (_limitRejected && (failed || _syntheticText is not null));
        LimitResetsAt = !LimitHit ? null
            : _limitResets ?? LimitResume.ResetIn(text) ?? (_exhausted.Count > 0 ? _exhausted.Values.Max() : null);
        _limitRejected = false;
        _limitResets = null;
        _syntheticText = null;
    }

    /// <summary>El texto de un mensaje (sus partes de texto, juntas).</summary>
    static string? TextOf(JsonElement m) =>
        m.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array
            ? string.Concat(content.EnumerateArray().Where(p => Json.Str(p, "type") == "text").Select(p => Json.Str(p, "text")))
            : null;

    void Result(JsonElement r, List<AgentBlock> changed)
    {
        Close(changed, all: true);
        Cut(null, changed);
        EndCompact(changed);
        Busy = false;
        if (r.TryGetProperty("modelUsage", out var usage) && usage.ValueKind == JsonValueKind.Object && WindowOf(usage) is var window and > 0)
            ContextWindow = window;
        var failed = r.TryGetProperty("is_error", out var error) && error.ValueKind == JsonValueKind.True;
        NoteLimit(Json.Str(r, "result"), failed);
        EndedWith(ClaudeStop(r, failed));
        Add(new AgentBlock
        {
            Kind = AgentBlockKind.Done,
            Cost = Json.Num(r, "total_cost_usd"),
            Duration = TimeSpan.FromMilliseconds(Json.Num(r, "duration_ms")),
            Turns = (int)Json.Num(r, "num_turns"),
            Failed = failed,
            Text = failed ? Json.Str(r, "result") ?? "" : "",
        }, changed);
    }

    /// <summary>La lista de tareas: una por turno, que se actualiza cada vez que el agente la reescribe.</summary>
    void Todos(JsonElement input, List<AgentBlock> changed)
    {
        var items = input.ValueKind == JsonValueKind.Object && input.TryGetProperty("todos", out var todos) && todos.ValueKind == JsonValueKind.Array
            ? todos.EnumerateArray().Select(t => new TodoItem(Json.Str(t, "content") ?? "", Json.Str(t, "status") ?? "pending")).ToList()
            : [];
        var lastAsk = _blocks.FindLastIndex(b => b.Kind == AgentBlockKind.Ask);
        var block = _blocks.Skip(lastAsk + 1).LastOrDefault(b => b.Kind == AgentBlockKind.Todo && b.Parent == _parent)
            ?? Add(new AgentBlock { Kind = AgentBlockKind.Todo }, changed);
        block.Todos = items;
        Touch(block, changed);
    }

    /// <summary>Lo que cambió un paso que edita: el parche de Edit o el archivo nuevo de Write.</summary>
    void Changes(AgentBlock step, JsonElement detail)
    {
        var lines = new List<string>();
        if (detail.TryGetProperty("structuredPatch", out var patch) && patch.ValueKind == JsonValueKind.Array && patch.GetArrayLength() > 0)
        {
            foreach (var hunk in patch.EnumerateArray())
                if (hunk.TryGetProperty("lines", out var hunkLines) && hunkLines.ValueKind == JsonValueKind.Array)
                    lines.AddRange(hunkLines.EnumerateArray().Select(l => l.GetString() ?? ""));
        }
        else if (Json.Str(detail, "type") == "create" && Json.Str(detail, "content") is { } created)
            lines.AddRange(created.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Select(l => "+" + l));
        if (lines.Count == 0) return;
        step.Added = lines.Count(l => l.StartsWith('+'));
        step.Removed = lines.Count(l => l.StartsWith('-'));
        step.Diff = lines.Take(DiffLines).ToList();
    }

    void Usage(JsonElement message, List<AgentBlock> changed)
    {
        if (!message.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return;
        var used = (long)(Json.Num(u, "input_tokens") + Json.Num(u, "cache_creation_input_tokens") + Json.Num(u, "cache_read_input_tokens"));
        if (used <= 0) return;
        // Claude Code avisa cuando compacta: una caída sin aviso (un /clear) no es un compactado. Solo completa uno que no
        // dijo cuánto quedó.
        if (_compactAwaitsAfter) ContextFrom(used, changed);
        else ContextUsed = used;
    }

    /// <summary>
    /// Cuánto cabe en el contexto del modelo que responde ahora. Antes se tomaba el mayor de todos los usados en la sesión:
    /// al pasar de un modelo de 1 M a uno de 200 k, el porcentaje quedaba cinco veces más bajo que el real.
    /// </summary>
    long WindowOf(JsonElement modelUsage)
    {
        long any = 0;
        foreach (var model in modelUsage.EnumerateObject())
        {
            var window = (long)Json.Num(model.Value, "contextWindow");
            if (window <= 0) continue;
            if (Model is { Length: > 0 } current && model.Name.StartsWith(current, StringComparison.OrdinalIgnoreCase)) return window;
            any = Math.Max(any, window);
        }
        return any;
    }

    static string ResultText(JsonElement part)
    {
        if (!part.TryGetProperty("content", out var c)) return "";
        if (c.ValueKind == JsonValueKind.String) return c.GetString() ?? "";
        if (c.ValueKind != JsonValueKind.Array) return "";
        return string.Join("\n", c.EnumerateArray().Select(p => Json.Str(p, "text")).OfType<string>());
    }

    static string? FirstLines(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Trim('\n').Split('\n');
        if (lines.Length == 1 && lines[0].Length == 0) return null;
        var shown = string.Join("\n", lines.Take(OutputLines).Select(l => l.Length > 200 ? l[..200] + "…" : l));
        return lines.Length > OutputLines ? shown + "\n" + L.T("… {0} líneas más", lines.Length - OutputLines) : shown;
    }

    static JsonNode? Node(JsonElement e) => e.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : JsonNode.Parse(e.GetRawText());

    AgentBlock? OpenThink() => _blocks.LastOrDefault(b => b.Parent == _parent) is { Kind: AgentBlockKind.Think, Open: true } think ? think : null;

    AgentBlock? Step(string? id) =>
        id is null ? null : _blocks.LastOrDefault(b => b.Kind == AgentBlockKind.Step && b.Id == id);

    AgentBlock StepFor(string id, string? tool, List<AgentBlock> changed) =>
        Step(id) ?? Add(new AgentBlock { Kind = AgentBlockKind.Step, Id = id, Tool = tool, State = StepState.Running }, changed);

    /// <summary>
    /// Lo que se estaba escribiendo o pensando ya terminó: lo de quien escribe ahora (la sesión o un subagente, que
    /// trabajan a la vez) o, con all, lo de todos.
    /// </summary>
    void Close(List<AgentBlock>? changed = null, bool all = false)
    {
        foreach (var block in _blocks.Where(b => b.Open && (all || b.Parent == _parent)))
        {
            block.Open = false;
            if (changed is not null) Touch(block, changed);
        }
    }

    AgentBlock Add(AgentBlock block, List<AgentBlock>? changed = null)
    {
        block.Parent ??= _parent;
        if (block.Kind == AgentBlockKind.Step) block.Started ??= EventTime();
        _blocks.Add(block);
        if (changed is not null) Touch(block, changed);
        return block;
    }

    static void Touch(AgentBlock block, List<AgentBlock> changed)
    {
        if (!changed.Contains(block)) changed.Add(block);
    }
}

/// <summary>Cómo se nombra cada paso en su bloque: el verbo («leyó», «buscó») y sobre qué trabajó.</summary>
static class AgentSteps
{
    /// <summary>El verbo de un paso según cómo va: el compactado dice que está compactando mientras gira.</summary>
    public static string Verb(AgentBlock step) =>
        step is { Tool: AgentTranscript.CompactTool, State: StepState.Running } ? L.T("compactando la conversación")
        // Un paso MCP: lo que hace mientras corre (o espera un permiso) y lo que hizo al terminar.
        : McpSteps.Parse(step.Tool) is (string server, string tool)
            ? step.State is StepState.Running or StepState.Waiting ? McpSteps.Label(server, tool).Running : McpSteps.Label(server, tool).Done
        : Verb(step.Tool);

    public static string Verb(string? tool) => tool switch
    {
        "Read" or "NotebookRead" => L.T("leyó"),
        "Edit" or "MultiEdit" or "NotebookEdit" => L.T("editó"),
        "Write" => L.T("creó"),
        "Bash" or "PowerShell" => L.T("ejecutó"),
        "Grep" => L.T("buscó"),
        "Glob" => L.T("buscó archivos"),
        "WebSearch" => L.T("buscó en internet"),
        "WebFetch" => L.T("abrió"),
        "Task" or "Agent" => L.T("delegó"),
        "AskUserQuestion" => L.T("preguntó"),
        AgentTranscript.CompactTool => L.T("compactó la conversación"),
        null => L.T("usó una herramienta"),
        _ when McpSteps.Parse(tool) is (string server, string name) => McpSteps.Label(server, name).Done,
        _ => tool,
    };

    /// <summary>Las claves de la entrada de un paso que dicen sobre qué trabaja (las que lee Target), con su valor ya completo.</summary>
    static readonly (string Key, System.Text.RegularExpressions.Regex Value)[] PartialKeys =
        new[] { "file_path", "notebook_path", "command", "pattern", "query", "url", "description", "path" }
            .Select(key => (key, new System.Text.RegularExpressions.Regex(
                "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", System.Text.RegularExpressions.RegexOptions.CultureInvariant)))
            .ToArray();

    /// <summary>
    /// Sobre qué trabaja un paso según lo que llegó de su entrada (un JSON a medias): solo los valores que ya terminaron
    /// de llegar, leídos igual que en Target. "" si todavía no llegó ninguno.
    /// </summary>
    public static string PartialTarget(string? tool, string partial, string? cwd)
    {
        if (tool == "AskUserQuestion") return "";
        var found = new JsonObject();
        foreach (var (key, value) in PartialKeys)
            if (value.Match(partial) is { Success: true } match && Unescape(match.Groups[1].Value) is { } text)
                found[key] = text;
        if (found.Count == 0) return "";
        using var input = JsonDocument.Parse(found.ToJsonString());
        return Target(tool, input.RootElement, cwd);
    }

    /// <summary>El texto de un valor de JSON tal como venía entre comillas; null si no se puede leer.</summary>
    static string? Unescape(string raw)
    {
        try
        {
            using var value = JsonDocument.Parse("\"" + raw + "\"");
            return value.RootElement.GetString();
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// Sobre qué trabaja un paso, con su entrada completa: el texto de Target y, si es un paso MCP, sus datos (Args), que
    /// también arman el texto cuando la herramienta no trae descripción ni ruta.
    /// </summary>
    public static void Describe(AgentBlock step, string? tool, JsonElement input, string? cwd)
    {
        step.Text = Target(tool, input, cwd);
        if (tool is "Bash" or "PowerShell" && input.ValueKind == JsonValueKind.Object) step.Summary = FirstLine(Json.Str(input, "description"));
        if (McpSteps.Parse(tool) is not (string server, string name)) return;
        step.Args = McpSteps.Args(server, name, input);
        if (step.Text.Length == 0) step.Text = string.Join(" · ", McpSteps.Chips(step.Args));
    }

    /// <summary>Sobre qué trabaja: la ruta (relativa a la carpeta de la sesión), el comando, lo que busca.</summary>
    public static string Target(string? tool, JsonElement input, string? cwd)
    {
        if (input.ValueKind != JsonValueKind.Object) return "";
        if ((Json.Str(input, "file_path") ?? Json.Str(input, "notebook_path")) is { } path) return Relative(path, cwd);
        if (tool == "AskUserQuestion" && input.TryGetProperty("questions", out var questions) && questions.ValueKind == JsonValueKind.Array)
        {
            var question = questions.EnumerateArray().Select(q => Json.Str(q, "question")).FirstOrDefault(q => q is not null) ?? "";
            return questions.GetArrayLength() > 1 && question.Length > 0 ? question + " …" : question;
        }
        var text = tool switch
        {
            "Bash" or "PowerShell" => Json.Str(input, "command"),
            "Grep" or "Glob" => Json.Str(input, "pattern"),
            "WebSearch" => Json.Str(input, "query"),
            "WebFetch" => Json.Str(input, "url"),
            "Task" or "Agent" => Json.Str(input, "description"),
            _ => Json.Str(input, "description") ?? Json.Str(input, "path"),
        } ?? "";
        var first = text.ReplaceLineEndings("\n").Split('\n')[0].Trim();
        return first.Length < text.Trim().Length ? first + " …" : first;
    }

    /// <summary>La primera línea de lo que el agente dice de un paso; null si no dijo nada.</summary>
    public static string? FirstLine(string? said) =>
        said?.Trim().ReplaceLineEndings("\n").Split('\n')[0].TrimEnd() is { Length: > 0 } line ? line : null;

    static string Relative(string path, string? cwd)
    {
        if (string.IsNullOrEmpty(cwd)) return Path.GetFileName(path);
        try
        {
            var relative = Path.GetRelativePath(cwd, path);
            return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative.Replace('\\', '/');
        }
        catch (Exception) { return path; }
    }
}

/// <summary>Los mensajes que la app le escribe a Claude Code por su entrada estándar (una línea de JSON cada uno).</summary>
static class AgentProtocol
{
    public static string Initialize(string id) => Line(new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = id,
        ["request"] = new JsonObject { ["subtype"] = "initialize" },
    });

    /// <summary>Cambia el modelo de la sesión (un alias o el id); sin modelo, vuelve al de la cuenta.</summary>
    public static string SetModel(string id, string? model) => Line(new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = id,
        ["request"] = model is null ? new JsonObject { ["subtype"] = "set_model" } : new JsonObject { ["subtype"] = "set_model", ["model"] = model },
    });

    public static string SetPermissionMode(string id, string mode) => Line(new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = id,
        ["request"] = new JsonObject { ["subtype"] = "set_permission_mode", ["mode"] = mode },
    });

    /// <summary>El esfuerzo no tiene pedido propio: va como ajuste de la sesión (effortLevel), igual que --effort.</summary>
    public static string SetEffort(string id, string effort) => Line(new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = id,
        ["request"] = new JsonObject { ["subtype"] = "apply_flag_settings", ["settings"] = new JsonObject { ["effortLevel"] = effort } },
    });

    public static string Interrupt(string id) => Line(new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = id,
        ["request"] = new JsonObject { ["subtype"] = "interrupt" },
    });

    /// <summary>Con esto empieza el id de lo que se pide sin que la persona espere nada: si falla (un Claude Code viejo no lo conoce), no se le avisa.</summary>
    public const string Quiet = "quiet-";

    /// <summary>Lo mismo que /rename: el nombre queda en la conversación de Claude Code.</summary>
    public static string RenameSession(string id, string title) => Line(new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = id,
        ["request"] = new JsonObject { ["subtype"] = "rename_session", ["title"] = title },
    });

    /// <summary>Corta el turno y sigue con lo que esperaba hasta ese mensaje.</summary>
    public static string InterruptFor(string id, string message) => Line(new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = id,
        ["request"] = new JsonObject { ["subtype"] = "interrupt", ["send_now"] = true, ["message_uuid"] = message },
    });

    /// <summary>Pasa a segundo plano el comando o el subagente de ese paso. Sin decir cuál, alcanza también a lo que corre dentro de él.</summary>
    public static string Background(string id, string step) => Line(new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = id,
        ["request"] = new JsonObject { ["subtype"] = "background_tasks", ["tool_use_id"] = step },
    });

    /// <summary>Quita un mensaje que espera; contesta si llegó a tiempo.</summary>
    public static string CancelMessage(string id, string message) => Line(new JsonObject
    {
        ["type"] = "control_request",
        ["request_id"] = id,
        ["request"] = new JsonObject { ["subtype"] = "cancel_async_message", ["message_uuid"] = message },
    });

    public static string UserMessage(string text, IReadOnlyList<AgentImage>? images = null, string? uuid = null)
    {
        JsonNode content = text;
        if (images is { Count: > 0 })
        {
            // Como Claude Code con una imagen pegada: los bloques de imagen y después el texto.
            var parts = new JsonArray();
            foreach (var image in images)
                parts.Add(new JsonObject
                {
                    ["type"] = "image",
                    ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = image.MediaType, ["data"] = image.Base64 },
                });
            parts.Add(new JsonObject { ["type"] = "text", ["text"] = text });
            content = parts;
        }
        var message = new JsonObject
        {
            ["type"] = "user",
            ["message"] = new JsonObject { ["role"] = "user", ["content"] = content },
        };
        // Con él, Claude Code cuenta cuándo lo lee.
        if (uuid is not null) message["uuid"] = uuid;
        return Line(message);
    }

    /// <summary>La respuesta a un permiso. «Siempre aquí» devuelve las sugerencias que trajo el pedido (las guarda Claude Code).</summary>
    public static string Answer(AgentBlock permission, PermissionAnswer answer)
    {
        var response = answer == PermissionAnswer.Deny
            ? new JsonObject { ["behavior"] = "deny", ["message"] = "The user rejected this action." }
            : new JsonObject { ["behavior"] = "allow", ["updatedInput"] = permission.Input?.DeepClone() ?? new JsonObject() };
        if (answer == PermissionAnswer.AllowAlways && permission.Suggestions is JsonArray suggestions)
            response["updatedPermissions"] = suggestions.DeepClone();
        return Line(new JsonObject
        {
            ["type"] = "control_response",
            ["response"] = new JsonObject { ["subtype"] = "success", ["request_id"] = permission.RequestId, ["response"] = response },
        });
    }

    /// <summary>Las respuestas a las preguntas del bloque: se permite la herramienta con lo elegido en «answers».</summary>
    public static string Answer(AgentBlock permission, IReadOnlyDictionary<string, IReadOnlyList<string>> picks) => Line(new JsonObject
    {
        ["type"] = "control_response",
        ["response"] = new JsonObject
        {
            ["subtype"] = "success",
            ["request_id"] = permission.RequestId,
            ["response"] = new JsonObject { ["behavior"] = "allow", ["updatedInput"] = Approvals.Answered(permission.Input, permission.Questions, picks) },
        },
    });

    /// <summary>El permiso como lo manda el hook PermissionRequest, para que la isla lo muestre igual que los demás.</summary>
    public static string IslandRequest(AgentBlock permission, string? sessionId, string cwd) => Line(new JsonObject
    {
        ["hook_event_name"] = "PermissionRequest",
        ["session_id"] = sessionId ?? "",
        ["cwd"] = cwd,
        ["tool_name"] = permission.Tool,
        ["tool_input"] = permission.Input?.DeepClone() ?? new JsonObject(),
        [Approvals.TerminalField] = true,
        [Approvals.AskingField] = permission.Asking,
    });

    /// <summary>
    /// La respuesta de la isla (la del hook: hookSpecificOutput.decision) como respuesta al permiso. Se pasa tal cual,
    /// con las respuestas de una pregunta en updatedInput; si no trae updatedInput, va el pedido sin cambios.
    /// </summary>
    public static (string Line, PermissionAnswer Answer)? FromIsland(AgentBlock permission, string reply)
    {
        try
        {
            if (JsonNode.Parse(reply)?["hookSpecificOutput"]?["decision"] is not JsonObject decision) return null;
            var allow = (string?)decision["behavior"] == "allow";
            if (!allow && (string?)decision["behavior"] != "deny") return null;
            var response = (JsonObject)decision.DeepClone();
            if (allow && response["updatedInput"]?["answers"] is JsonObject answers)
                permission.Picks = answers.ToDictionary(a => a.Key, a => (IReadOnlyList<string>)(a.Value is JsonArray list
                    ? [.. list.Select(x => (string?)x ?? "")] : [(string?)a.Value ?? ""]));
            if (allow && response["updatedInput"] is null) response["updatedInput"] = permission.Input?.DeepClone() ?? new JsonObject();
            return (Line(new JsonObject
            {
                ["type"] = "control_response",
                ["response"] = new JsonObject { ["subtype"] = "success", ["request_id"] = permission.RequestId, ["response"] = response },
            }), allow ? PermissionAnswer.Allow : PermissionAnswer.Deny);
        }
        catch (Exception) { return null; }
    }

    static string Line(JsonObject o) => o.ToJsonString();
}

/// <summary>Con qué se abre una sesión de la Terminal: el agente (AgentKinds), la carpeta, la cuenta, el modelo, el esfuerzo y el modo de permisos.</summary>
/// <summary>Resume: el id de una sesión para retomarla, con su conversación.</summary>
sealed record AgentOptions(string Folder, string? ConfigDir = null, string? Model = null, string? Effort = null, string? PermissionMode = null, string Kind = AgentKinds.Claude, string? Resume = null, Specialist? Specialist = null)
{
    /// <summary>Solo esa conversación: si el agente no puede retomarla, no abre otra (TerminalAgent.ResumeProblem). Claude Code ya lo hace así.</summary>
    public bool ResumeOnly { get; init; }
}

/// <summary>
/// Una sesión de agente de la Terminal (Claude Code, Codex, Gemini CLI o Copilot CLI): abre el proceso que dice su
/// IAgentDriver, le escribe lo que este arma y le pasa lo que el agente responde. Los permisos se contestan en su bloque
/// y, si la isla está, también en ella; vale lo que se responda primero. Cada línea se aplica con post, en el hilo de la
/// vista: los bloques solo cambian ahí.
/// </summary>
sealed class TerminalAgent : IDisposable
{
    /// <summary>Con qué se abre: el modelo, el esfuerzo y el modo elegidos sin el agente abierto quedan aquí (SetModel…).</summary>
    AgentOptions _options;
    readonly Action<Action> _post;
    readonly IAgentDriver _driver;
    readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();
    int _draining;
    readonly object _write = new();
    /// <summary>Los permisos que esperan también en la isla; al cancelarlos, la isla quita la tarjeta.</summary>
    readonly Dictionary<AgentBlock, CancellationTokenSource> _island = [];
    Process? _process;

    /// <summary>Los permisos también se preguntan en la isla de la app (si está). Una copia de prueba no la usa.</summary>
    public bool AskIsland { get; init; }

    /// <summary>
    /// Se coordina con las otras sesiones de su carpeta (Workspace): se anota, le da las reglas al agente con el primer
    /// pedido y, cuando cambia, quién más trabaja ahí y qué cambios no son suyos; y frena los git que pisarían trabajo ajeno.
    /// </summary>
    public bool Coordinate { get; init; }

    WorkspaceSession? _workspace;
    Task _registered = Task.CompletedTask;
    /// <summary>Los pedidos con su nota salen en orden, uno detrás de otro.</summary>
    Task _sending = Task.CompletedTask;
    bool _ruled;
    string? _noteSent;
    readonly HashSet<AgentBlock> _checked = [];

    /// <summary>Las carpetas de Claude Code donde buscar sus sesiones abiertas fuera de Claupet.</summary>
    IReadOnlyList<string> ClaudeDirs => _options.ConfigDir is { Length: > 0 } dir && !Account.SamePath(dir, Account.DefaultDir)
        ? [dir, Account.DefaultDir] : [Account.DefaultDir];

    public TerminalAgent(AgentOptions options, Action<Action> post)
    {
        _options = options;
        _post = post;
        Effort = options.Effort;
        _driver = AgentKinds.Driver(options.Kind, Transcript);
        Transcript.Titled += Titled;
    }

    // ── El nombre que se le pone a mano ─────────────────────────────────────────────────────

    /// <summary>El nombre que le puso la persona, aquí o en el agente (/rename): vale el último. Null: el automático, su primer pedido.</summary>
    public string? Name { get; private set; }

    /// <summary>El agente todavía no sabe el nombre (o que volvió al automático): se le dice apenas pueda oírlo.</summary>
    public bool NameUntold { get; private set; }

    /// <summary>Los nombres que se le dijeron al agente y todavía no repitió: su eco no es un nombre nuevo.</summary>
    readonly List<string> _namesTold = [];

    /// <summary>Le cambia el nombre. Vacío, vuelve al automático.</summary>
    public void Rename(string? name)
    {
        name = SessionTitles.Given(name);
        if (name == Name) return;
        Name = name;
        NameUntold = true;
        TellName();
        Republish();
    }

    /// <summary>Al volver a abrir la sesión: el nombre que tenía. El que trae su conversación es más nuevo, salvo que este no se le haya dicho (untold).</summary>
    public void RestoreName(string? name, bool untold = false)
    {
        if (!untold && (Name is not null || name is null)) return;
        Name = SessionTitles.Given(name);
        NameUntold = true;
    }

    void Titled(string title)
    {
        if (_namesTold.Remove(title)) return;
        Name = title == Automatic ? null : SessionTitles.Given(title);
        NameUntold = false;
        Republish();
    }

    /// <summary>El primer pedido, corto.</summary>
    string? Automatic => Transcript.Blocks.FirstOrDefault(b => b.Kind == AgentBlockKind.Ask) is { } ask ? Short(ask.Text) : null;

    void TellName()
    {
        // Ninguno acepta un nombre vacío: volver al automático es decirle el primer pedido.
        if (!NameUntold || !Running || (Name ?? Automatic) is not { Length: > 0 } title || _driver.Rename(title) is not { } lines) return;
        NameUntold = false;
        _namesTold.Add(title);
        Write(lines);
    }

    /// <summary>Las otras sesiones la ven con su nombre nuevo.</summary>
    void Republish()
    {
        if (!Coordinate || !Running) return;
        if (Automatic is not null) Publish();
        var title = Name ?? Automatic;
        _sending = _sending.ContinueWith(_ =>
        {
            if (_workspace is { } self) Workspace.Save(_workspace = self with { Title = title });
        }, TaskScheduler.Default);
    }

    /// <summary>Lo que se puede elegir en esta sesión: los modelos, esfuerzos y modos de su agente.</summary>
    public IAgentDriver Driver => _driver;

    public AgentOptions Options => _options;
    public AgentTranscript Transcript { get; } = new();
    public bool Running => _process is { HasExited: false } || (Wire is not null && !Ended);

    /// <summary>En una prueba: recibe lo que se le escribiría al agente, que así no se abre. Lo que respondería entra por Received.</summary>
    internal Action<string>? Wire { get; init; }

    /// <summary>Terminó o no pudo abrir: no va a responder más (distinto de «todavía no arrancó»).</summary>
    public bool Ended { get; internal set; }

    /// <summary>
    /// Volvió al abrir Claupet Console y espera a que la retomen: no arrancó (no gasta un proceso) y se ve como terminada,
    /// con «Retomar la sesión». Resume la arranca.
    /// </summary>
    public bool Paused { get; private set; }

    /// <summary>Por qué no se pudo retomar la conversación; queda en pausa, para intentarlo otra vez o abrir una nueva.</summary>
    public string? ResumeProblem { get; private set; }

    /// <summary>El agente no retomó la conversación: su proceso se cierra y la pestaña vuelve a la pausa, con la sesión que tenía.</summary>
    void ResumeFailed(string why)
    {
        CloseProcess();
        ResumeProblem = why;
        Paused = Ended = true;
        Notice(L.T("No se pudo retomar la conversación de antes: {0}.", why.Trim().TrimEnd('.')));
    }

    /// <summary>La deja en pausa sin abrir el agente (las pestañas que vuelven al abrir la Console).</summary>
    public void Pause()
    {
        if (_process is not null) return;
        Paused = Ended = true;
        // Abre con esto, aunque la conversación de antes haya respondido con otra cosa.
        if (_options.Model is { } model) _pickedModel = Pick(model);
        if (_options.PermissionMode is { } mode) _pickedMode = Pick(mode);
    }

    /// <summary>
    /// Pausa una sesión quieta (Ajustes › Terminal): cierra su proceso y la deja como las que vuelven al abrir la Console,
    /// con su conversación para retomarla (Resume, con --resume), el modelo y el esfuerzo que tenía y su modo de permisos
    /// real (ResumeOptions, ResumeMode). Solo con su conversación guardada; devuelve si la pausó. followsSession: los
    /// permisos de la pestaña siguen a los de la sesión. notice: el aviso que queda en la conversación.
    /// </summary>
    public bool Hibernate(bool followsSession, string notice)
    {
        if (_process is null || !KeepForResume(followsSession)) return false;
        CloseProcess();
        Paused = Ended = true;
        Notice(notice);
        return true;
    }

    /// <summary>Cierra el agente sin que cuente como que la sesión terminó: ReadAsync mira si sigue siendo _process.</summary>
    void CloseProcess()
    {
        foreach (var permission in _island.Keys.ToList()) StopIsland(permission);
        Unregister();
        var process = _process;
        _process = null;
        if (process is not null)
        {
            try { process.StandardInput.Close(); } catch (Exception) { }
            Assistant.Kill(process);
        }
        Transcript.NotRead();
        Delivered();
    }

    /// <summary>Con qué se retoma: su conversación y lo que tenía puesto. False si no se puede.</summary>
    bool KeepForResume(bool followsSession)
    {
        if (Transcript.SessionId is not { } id) return false;
        var claude = _options.Kind == AgentKinds.Claude;
        if (claude ? !Guid.TryParse(id, out _) : !_driver.Resumable) return false;
        _options = ResumeOptions(_options, id, _modelWhileRunning, Effort,
            claude ? ResumeMode(followsSession, PermissionMode, Transcript.SessionMode, _options.PermissionMode) : PermissionMode) with { ResumeOnly = !claude };
        _modelWhileRunning = default;
        return true;
    }

    /// <summary>Una sesión cuyo proceso se cerró queda en pausa, para retomarla en su misma pestaña (Resume), si se puede.</summary>
    public bool PauseEnded(bool followsSession)
    {
        if (!Ended || Paused || !KeepForResume(followsSession)) return false;
        _process = null;
        return Paused = true;
    }

    /// <summary>
    /// El modelo elegido con la sesión abierta, en el menú (SetModel) o con /model en la caja: con él se retoma después de
    /// pausarla sola. No se usa el que dice la transcripción: es el nombre resuelto («claude-opus-…») y perdería un alias
    /// como opusplan o el contexto de [1m], y en modo plan Claude Code responde con otro modelo por un rato.
    /// </summary>
    (string? Model, bool Set) _modelWhileRunning;

    /// <summary>El modelo con que se retoma; null, el de la cuenta.</summary>
    public string? ChosenModel => _modelWhileRunning.Set ? _modelWhileRunning.Model : _options.Model;

    /// <summary>
    /// Con qué opciones se retoma una sesión pausada sola: su conversación (--resume), el modelo elegido con ella abierta
    /// (si no se eligió otro, el de al abrirla), el esfuerzo y el modo de permisos.
    /// </summary>
    internal static AgentOptions ResumeOptions(AgentOptions o, string sessionId, (string? Model, bool Set) chosen, string? effort, string? mode) =>
        o with { Resume = sessionId, Model = chosen.Set ? chosen.Model : o.Model, Effort = effort ?? o.Effort, PermissionMode = mode };

    /// <summary>
    /// El modo de permisos con que se retoma: el que vale en la sesión (PermissionMode: el que se eligió después de lo último
    /// que dijo Claude Code, también con su proceso ya cerrado; si no, lo que dijo), o null para que Claude
    /// Code ponga el de su configuración. Null si la pestaña sigue a la sesión y el modo es el de al abrirla, y también con
    /// un modo que no se elige en Claupet (bypassPermissions, dontAsk): ese lo pone la configuración de Claude Code, que
    /// lo vuelve a poner al retomar sin --permission-mode (Arguments no los pasa). Sin modo conocido, el elegido.
    /// </summary>
    internal static string? ResumeMode(bool followsSession, string? actual, string? sessionMode, string? chosen)
    {
        if (actual is null) return followsSession ? null : chosen;
        if (!Modes.Contains(actual)) return null;
        return followsSession && actual == sessionMode ? null : actual;
    }

    /// <summary>
    /// «/model X» en la caja cambia el modelo de la sesión abierta: (X, true); «/model default», (null, true), el de la
    /// cuenta. Null si el pedido no es eso o el nombre no es válido.
    /// </summary>
    internal static (string? Model, bool Set)? ModelCommand(string text)
    {
        var t = text.Trim();
        if (!t.StartsWith("/model", StringComparison.Ordinal) || (t.Length > 6 && !char.IsWhiteSpace(t[6]))) return null;
        if (t[6..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() is not { } name) return null;
        if (name.Equals("default", StringComparison.OrdinalIgnoreCase)) return (null, true);
        return Launcher.IsValid(name) ? (name, true) : null;
    }

    /// <summary>Arranca la sesión en pausa: Start (si no abre, queda terminada con su aviso) y avisa del cambio.</summary>
    public void Resume()
    {
        if (!Paused) return;
        Paused = Ended = false;
        ResumeProblem = null;
        Start();
        Changed?.Invoke([]);
    }

    /// <summary>
    /// Desde cuándo este proceso pudo dejar otros corriendo: su primer paso que no es solo leer, buscar o editar. Los de
    /// antes (sus servidores MCP) son suyos. null, no hizo ninguno.
    /// </summary>
    public DateTimeOffset? CommandsSince { get; private set; }

    static bool OnlyFiles(string? tool) => tool is "Read" or "Grep" or "Glob" or "Edit" or "Write" or "WebFetch" or "WebSearch";

    /// <summary>El proceso de la sesión (para el panel de procesos), mientras corre.</summary>
    public int? ProcessId => _process is { HasExited: false } process ? process.Id : null;

    /// <summary>Cambiaron esos bloques (o el estado de la sesión). Se avisa en el hilo de post.</summary>
    public event Action<IReadOnlyList<AgentBlock>>? Changed;

    /// <summary>Las opciones de claude para una sesión: nada de lo que escribe la persona va aquí (va por la entrada).</summary>
    public static List<string> Arguments(AgentOptions o)
    {
        var args = new List<string> { "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--include-partial-messages", "--permission-prompts", "host", "--permission-prompt-tool", "stdio" };
        if (Launcher.IsValid(o.Model) && o.Model is { } model) args.AddRange(["--model", model]);
        if (o.Effort is { } effort && Launcher.Efforts.Contains(effort)) args.AddRange(["--effort", effort]);
        if (o.PermissionMode is { } mode && Modes.Contains(mode)) args.AddRange(["--permission-mode", mode]);
        if (o.Resume is { } resume && Guid.TryParse(resume, out _)) args.AddRange(["--resume", resume]);
        return args;
    }

    /// <summary>Los modos de permisos que se pueden elegir para una sesión.</summary>
    public static readonly string[] Modes = ["default", "acceptEdits", "plan", "auto"];

    /// <summary>Abre el agente. Si no está o no abre, queda un aviso en la sesión.</summary>
    public void Start()
    {
        // Lo que el proceso anterior dejó corriendo aparte murió con él: las tareas se cuentan de cero.
        Transcript.NewProcess();
        _stopping = false;
        CommandsSince = null;
        if (Wire is not null) return;
        if (_driver.Start(_options) is not { } start)
        {
            CannotOpen(L.T("No encontré {0}. ¿Está instalado y en el PATH?", _driver.Name));
            return;
        }
        start.WorkingDirectory = _options.Folder;
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        try { process.Start(); }
        catch (Exception ex)
        {
            CannotOpen(L.T("No se pudo abrir {0}: {1}", _driver.Name, ex.Message));
            return;
        }
        _process = process;
        if (Coordinate) _registered = Task.Run(RegisterAsync);
        Write(_driver.Opening(_options));
        _ = Task.Run(() => ReadAsync(process));
    }

    /// <summary>El agente no abrió. Una conversación que se iba a retomar no se pierde: vuelve a la pausa.</summary>
    void CannotOpen(string why)
    {
        Transcript.EndedWith(TurnStop.Failed);
        Notice(why);
        Ended = true;
        if (!_options.ResumeOnly) return;
        ResumeProblem = why;
        Paused = true;
    }

    /// <summary>
    /// Envía un pedido. Si el agente está en un turno, lo encola (Claude Code) o lo toma al terminar. hidden: una nota de
    /// Claupet para el agente (con la etiqueta de Workspace.Tag, para que el historial la quite) que va después del pedido
    /// pero no en su bloque: la persona ve lo que escribió.
    /// </summary>
    public AgentBlock? Send(string text, IReadOnlyList<AgentImage>? images = null, string? hidden = null)
    {
        if (string.IsNullOrWhiteSpace(text) || !Running) return null;
        // /model cambia el modelo de la sesión: con él se retoma si después se pausa sola (Hibernate).
        if (_options.Kind == AgentKinds.Claude && ModelCommand(text) is { } picked) _modelWhileRunning = picked;
        // El bloque se crea aunque nadie escuche (una prueba): Changed solo avisa.
        var ask = Transcript.Ask(text, images?.Count ?? 0);
        Changed?.Invoke([ask]);
        Share([ask]);
        var prompt = hidden is { Length: > 0 } ? text + hidden : text;
        if (!Coordinate)
        {
            Write(_driver.Prompt(prompt, images, ask));
            Delivered();
            return ask;
        }
        var touched = Touched();
        var sessionId = Transcript.SessionId;
        var title = Name ?? Automatic;
        _sending = _sending.ContinueWith(_ => SendWithNoteAsync(ask, title, prompt, images, touched, sessionId), TaskScheduler.Default).Unwrap();
        return ask;
    }

    /// <summary>
    /// Que el agente lea ya un pedido que espera, sin aguardar a que termine el turno. Driver.SendNowCuts dice si con eso se
    /// corta lo que hace. False si ya no esperaba.
    /// </summary>
    public bool SendNow(AgentBlock ask)
    {
        if (!Running || ask.Delivery != Delivery.Waiting) return false;
        Write(_driver.SendNow(ask));
        DropCancelled();
        Delivered();
        return true;
    }

    /// <summary>Quita un pedido que espera: sale de la conversación cuando se sabe que el agente no lo leyó. False si ya no esperaba.</summary>
    public bool Withdraw(AgentBlock ask)
    {
        if (!Running || ask.Delivery != Delivery.Waiting) return false;
        Write(_driver.Withdraw(ask));
        Changed?.Invoke([]);
        return true;
    }

    /// <summary>Avisa de los pedidos que el agente leyó, o que ya no va a leer.</summary>
    void Delivered()
    {
        if (Transcript.TakeDelivered() is { Count: > 0 } asks) Changed?.Invoke(asks);
    }

    // ── La coordinación con las otras sesiones de la carpeta (Workspace) ────────────────────

    /// <summary>Se anota, con los archivos que ya tenían cambios al empezar (esos no son de esta sesión).</summary>
    async Task RegisterAsync()
    {
        IReadOnlyList<string> dirty = [];
        try { dirty = await Workspace.DirtyAsync(Workspace.Root(_options.Folder)).WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (Exception) { }
        _workspace = new WorkspaceSession(Guid.NewGuid().ToString("N"), _driver.Name, _options.Folder, Environment.ProcessId,
            DateTimeOffset.Now, DirtyAtStart: dirty);
        Workspace.Save(_workspace);
    }

    /// <summary>
    /// El pedido con la nota de Claupet al final: las reglas con el primero y, después, solo si cambió quién más trabaja
    /// en la carpeta o qué cambios no son suyos. Si algo falla, el pedido sale igual, sin nota.
    /// </summary>
    async Task SendWithNoteAsync(AgentBlock ask, string? title, string prompt, IReadOnlyList<AgentImage>? images, IReadOnlyList<string> touched, string? sessionId)
    {
        string? note = null;
        try
        {
            await _registered;
            if (_workspace is { } self)
            {
                _workspace = self = self with { Touched = touched, SessionId = sessionId ?? self.SessionId, Title = title };
                Workspace.Save(self);
                var state = await Workspace.ReadAsync(_options.Folder, self, ClaudeDirs).WaitAsync(TimeSpan.FromSeconds(5));
                var print = Workspace.Fingerprint(state);
                var first = !_ruled;
                if (first || (state.Shared && print != _noteSent)) note = Workspace.Note(state, first);
                _ruled = true;
                if (note is not null) _noteSent = print;
            }
        }
        catch (Exception ex) { ErrorLog.Write(ex); }
        // El agente se lleva solo en el hilo de la vista: ahí se aplica lo que responde.
        var sent = new TaskCompletionSource();
        _post(() =>
        {
            try
            {
                Write(_driver.Prompt(note is null ? prompt : prompt + note, images, ask));
                Delivered();
            }
            catch (Exception ex) { ErrorLog.Write(ex); }
            finally { sent.SetResult(); }
        });
        await sent.Task;
    }

    static string Short(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= 80 ? line : line[..79] + "…";
    }

    /// <summary>Los archivos que esta sesión editó (rutas completas): los pasos que escribieron un archivo.</summary>
    IReadOnlyList<string> Touched() => Transcript.Blocks
        .Where(b => b.Kind == AgentBlockKind.Step && b.Text.Length > 0
            && (b.Tool is "Edit" or "MultiEdit" or "Write" or "NotebookEdit" || b.Diff.Count > 0))
        .Select(b => b.Text.TrimEnd(' ', '…'))
        .Select(f => Path.IsPathRooted(f) ? f : Path.Combine(_options.Folder, f))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// El freno: un permiso para un git que puede llevarse o pisar trabajo ajeno (stash, cambiar de rama, reset --hard…)
    /// sale con su aviso si hay otra sesión en la carpeta o cambios que esta no hizo. Para cualquier agente.
    /// </summary>
    void CheckRisky(AgentBlock permission)
    {
        if (!Coordinate || !_checked.Add(permission) || !Workspace.IsRisky(Workspace.CommandOf(permission.Input) ?? permission.Text)) return;
        var self = _workspace is { } w ? w with { Touched = Touched() } : null;
        _ = Task.Run(async () =>
        {
            string? warning = null;
            try { warning = Workspace.Warning(await Workspace.ReadAsync(_options.Folder, self, ClaudeDirs).WaitAsync(TimeSpan.FromSeconds(5))); }
            catch (Exception ex) { ErrorLog.Write(ex); }
            if (warning is null) return;
            _post(() =>
            {
                if (permission.Answer is not null) return;
                permission.Warning = warning;
                Changed?.Invoke([permission]);
            });
        });
    }

    void Unregister()
    {
        if (_workspace is { } self) Workspace.Remove(self.Id);
    }

    /// <summary>
    /// El esfuerzo de la sesión: el elegido al abrirla o el último que se cambió; si no se eligió ninguno, el que anunció
    /// el agente (OpenCode, Gemini o Copilot por ACP), si es uno de los suyos.
    /// </summary>
    public string? Effort
    {
        get => _effort ?? (_driver?.AnnouncedEffort is { } announced && _driver.Efforts.Contains(announced) ? announced : null);
        private set => _effort = value;
    }

    string? _effort;

    /// <summary>Algo elegido aquí, y cuánto había dicho el agente hasta entonces.</summary>
    readonly record struct Picked(string? Value, int ModelTold, int ModeTold, int Refused, int Turn, bool Busy);

    Picked? _pickedModel, _pickedMode;

    Picked Pick(string? value) => new(value, Transcript.ModelTold, Transcript.ModeTold, Transcript.Refused, Transcript.Turn, Transcript.Busy);

    /// <summary>
    /// El modelo que vale: el que se acaba de elegir, hasta que el agente diga otro. Lo que diga en un turno que ya corría
    /// al elegirlo no cuenta: ese sigue con el de antes. Null: el de la cuenta.
    /// </summary>
    public string? Model => _pickedModel is { } p && p.Refused == Transcript.Refused
        && (p.ModelTold == Transcript.ModelTold || p.Busy && Transcript.ModelTurn <= p.Turn) ? p.Value : Transcript.Model ?? _options.Model;

    /// <summary>Lo mismo con los permisos; null, los de la sesión y todavía no los dijo.</summary>
    public string? PermissionMode => _pickedMode is { } p && p.Refused == Transcript.Refused && p.ModeTold == Transcript.ModeTold
        ? p.Value : Transcript.PermissionMode ?? _options.PermissionMode;

    /// <summary>Cuál de los modelos que ofrece es el que vale (ClaudeModels.ChoiceFor); null, el de la cuenta.</summary>
    public string? ModelChoice => Model is { } model ? ClaudeModels.ChoiceFor(model, _driver.Models, _options.Model, Transcript.Offered ?? ClaudeModels.Known) : null;

    /// <summary>
    /// Cambia el modelo para los turnos que siguen (null: el de la cuenta). La respuesta llega por la transcripción. Sin
    /// el agente abierto (en pausa al volver a abrir la Console, o terminado), queda para cuando abra: antes se perdía.
    /// Devuelve si el agente lo toma: uno que no cambia de modelo con la sesión abierta, no.
    /// </summary>
    public bool SetModel(string? model)
    {
        var picked = Pick(model);
        if (!Running) (_options, _modelWhileRunning) = (_options with { Model = model }, default);
        else
        {
            var lines = _driver.SetModel(model).ToList();
            // Codex lo anota y va con el próximo turno.
            if (lines.Count == 0 && Transcript.ModelTold == picked.ModelTold) return false;
            Write(lines);
            _modelWhileRunning = (model, true);
        }
        _pickedModel = picked;
        return true;
    }

    /// <summary>
    /// El modo de permisos; sin el agente abierto, queda para cuando abra, y null es no pedirle ninguno. Devuelve si el
    /// agente lo toma.
    /// </summary>
    public bool SetPermissionMode(string? mode)
    {
        if (mode is null ? Running : !_driver.Modes.Contains(mode)) return false;
        var picked = Pick(mode);
        if (!Running) _options = _options with { PermissionMode = mode };
        else
        {
            var lines = _driver.SetMode(mode!).ToList();
            if (lines.Count == 0) return Transcript.ModeTold != picked.ModeTold;
            Write(lines);
        }
        _pickedMode = picked;
        return true;
    }

    /// <summary>Lo mismo, y espera a que el agente diga que quedó: si no lo dice a tiempo o dice que no, no cambió.</summary>
    public async Task<bool> SetPermissionModeAsync(string? mode, TimeSpan limit)
    {
        var (told, refused, before) = (Transcript.ModeTold, Transcript.Refused, PermissionMode);
        if (!SetPermissionMode(mode)) return false;
        if (!Running) return true;
        var asked = _pickedMode;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Look(IReadOnlyList<AgentBlock> _)
        {
            if (Transcript.ModeTold != told && Transcript.PermissionMode == mode) done.TrySetResult(true);
            else if (Transcript.Refused != refused || !Running) done.TrySetResult(false);
        }
        Changed += Look;
        try
        {
            Look([]);
            if (await done.Task.WaitAsync(limit)) return true;
        }
        catch (TimeoutException) { }
        finally { Changed -= Look; }
        // No contestó, y todavía puede aplicarlo: se le pide el de antes, y el que no confirmó no se da por puesto. Si mientras
        // tanto se eligió otro, ese vale.
        if (Transcript.Refused == refused && _pickedMode == asked && !(Running && BackToMode(before ?? Transcript.SessionMode ?? "default"))) _pickedMode = null;
        return false;
    }

    /// <summary>
    /// Vuelve a un modo sin que quede por debajo el que había: al salir del plan, Claude Code vuelve al modo en que estaba al
    /// entrar (comprobado con la 2.1.358). Si está en plan, sigue en plan y al salir vale ese; si el modo es el plan, al salir
    /// pregunta todo, igual que con uno que no se puede pedir (dontAsk). mode null: el de la sesión, sin el agente abierto.
    /// </summary>
    public bool BackToMode(string? mode)
    {
        const string plan = "plan";
        if (_options.Kind == AgentKinds.Claude && mode is not null && !_driver.Modes.Contains(mode)) mode = "default";
        var planning = _options.Kind == AgentKinds.Claude && (mode == plan || PermissionMode == plan);
        if (!SetPermissionMode(planning && mode is null or plan ? "default" : mode)) return false;
        return !planning || SetPermissionMode(plan);
    }

    /// <summary>El esfuerzo; sin el agente abierto, queda para cuando abra (--effort). Devuelve si el modelo lo admite.</summary>
    public bool SetEffort(string effort)
    {
        if (!_driver.Efforts.Contains(effort)) return false;
        Effort = effort;
        if (Running) Write(_driver.SetEffort(effort));
        else _options = _options with { Effort = effort };
        return true;
    }

    /// <summary>Corta el turno en curso (como Esc en la TUI). La sesión sigue abierta.</summary>
    public void Interrupt()
    {
        if (!Running || !Transcript.Busy) return;
        Transcript.Interrupting();
        Write(_driver.Interrupt());
        DropCancelled();
        Delivered();
    }

    /// <summary>Los permisos que el agente canceló al interrumpir (ACP) se quitan también de la isla.</summary>
    void DropCancelled()
    {
        var cancelled = _island.Keys.Where(p => p.Answer is not null).ToList();
        foreach (var permission in cancelled) StopIsland(permission);
        if (cancelled.Count > 0) Changed?.Invoke(cancelled);
    }

    /// <summary>Lo respondió en el bloque: va al agente y la isla, si también lo mostraba, lo quita.</summary>
    public void Answer(AgentBlock permission, PermissionAnswer answer)
    {
        if (permission.Kind != AgentBlockKind.Permission || permission.Answer is not null || !Running) return;
        Resolve(permission, answer, _driver.Answer(permission, answer));
    }

    /// <summary>Respondió las preguntas del bloque.</summary>
    public void Answer(AgentBlock permission, IReadOnlyDictionary<string, IReadOnlyList<string>> picks)
    {
        if (permission.Questions is null || permission.Answer is not null || !Running) return;
        permission.Picks = picks;
        Resolve(permission, PermissionAnswer.Allow, _driver.Answer(permission, picks));
    }

    void Resolve(AgentBlock permission, PermissionAnswer answer, IEnumerable<string> lines)
    {
        permission.Answer = answer;
        StopIsland(permission);
        var changed = new List<AgentBlock> { permission };
        if (Transcript.Blocks.LastOrDefault(b => b.Kind == AgentBlockKind.Step && b.Id == permission.StepId) is { } step)
        {
            step.State = answer == PermissionAnswer.Deny ? StepState.Denied : StepState.Running;
            changed.Add(step);
        }
        Write(lines);
        Changed?.Invoke(changed);
    }

    /// <summary>Le pasa el permiso a la isla; si lo responde ahí antes que en el bloque, vale esa respuesta.</summary>
    async Task AskIslandAsync(AgentBlock permission)
    {
        var cancel = _island[permission] = new CancellationTokenSource();
        var request = AgentProtocol.IslandRequest(permission, Transcript.SessionId, Transcript.Cwd ?? _options.Folder);
        // Sin límite de tiempo: el bloque sigue esperando, y la tarjeta de la isla con él hasta que se responda en uno de los dos.
        var reply = await Task.Run(() => Approvals.AskAppAsync(request, cancel.Token, wait: Timeout.InfiniteTimeSpan));
        _post(() =>
        {
            if (cancel.IsCancellationRequested || reply is null || permission.Answer is not null || !Running) return;
            if (_driver.FromIsland(permission, reply) is not { } answer) return;
            permission.FromIsland = true;
            (permission.InSession, permission.Reason) = Approvals.Extra(reply);
            Resolve(permission, answer.Answer, answer.Lines);
        });
    }

    void StopIsland(AgentBlock permission)
    {
        if (!_island.Remove(permission, out var cancel)) return;
        cancel.Cancel();
        cancel.Dispose();
    }

    async Task ReadAsync(Process process)
    {
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                Received(line);
            }
        }
        catch (Exception) { }
        await process.WaitForExitAsync();
        var problem = (await stderr).Trim();
        var code = process.ExitCode;
        _post(() =>
        {
            if (ReferenceEquals(_process, process)) Closed(code, problem);
        });
    }

    /// <summary>Su proceso se cerró: la sesión terminó y, si estaba en un turno, se detuvo sola (salvo que la detuviera la persona).</summary>
    internal void Closed(int code, string problem)
    {
        var said = code != 0 && problem.Length > 0;
        if (_options.ResumeOnly && !_driver.InSession)
        {
            ResumeFailed(said ? problem.Split('\n')[0] : L.T("{0} se cerró antes de abrirla", _driver.Name));
            return;
        }
        foreach (var permission in _island.Keys.ToList()) StopIsland(permission);
        if (Transcript.Busy) Transcript.EndedWith(_stopping ? null : said ? TurnStop.Failed : TurnStop.Unknown);
        Ended = true;
        Unregister();
        Transcript.NotRead();
        Delivered();
        Notice(said ? problem.Split('\n')[0].Trim() : L.T("La sesión terminó."));
    }

    /// <summary>
    /// Una línea del agente. Se juntan hasta que la interfaz las toma: con cien fragmentos de texto por segundo se repinta
    /// una vez por vuelta, no una por fragmento.
    /// </summary>
    internal void Received(string line)
    {
        _lines.Enqueue(line);
        if (Interlocked.Exchange(ref _draining, 1) == 0) _post(Drain);
    }

    /// <summary>Aplica las líneas que llegaron y avisa una vez con los bloques que cambiaron (aunque no cambie ninguno:
    /// puede cambiar el modelo, el uso o el contexto).</summary>
    void Drain()
    {
        Volatile.Write(ref _draining, 0);
        var changed = new List<AgentBlock>();
        var replies = new List<string>();
        while (_lines.TryDequeue(out var line))
            foreach (var block in _driver.Apply(line, replies))
                if (!changed.Contains(block)) changed.Add(block);
        foreach (var ask in Transcript.TakeDelivered())
            if (!changed.Contains(ask)) changed.Add(ask);
        Write(replies);
        if (_options.ResumeOnly && !Paused && _driver.CannotResume is { } why)
        {
            ResumeFailed(why);
            return;
        }
        TellName();
        NoteModel();
        // Un margen: el proceso puede arrancar antes de que llegue el aviso. Lo que repite al retomar no cuenta.
        if (CommandsSince is null && Transcript.Busy && changed.Any(b => b.Kind == AgentBlockKind.Step && !OnlyFiles(b.Tool))) CommandsSince = DateTimeOffset.Now.AddSeconds(-2);
        foreach (var permission in changed.Where(b => b.Kind == AgentBlockKind.Permission && b.Answer is null)) CheckRisky(permission);
        if (AskIsland)
            foreach (var permission in changed.Where(b => b.Kind == AgentBlockKind.Permission && b.Answer is null && !_island.ContainsKey(b)))
                _ = AskIslandAsync(permission);
        Changed?.Invoke(changed);
        Share(changed);
        DropCancelled();
    }

    /// <summary>
    /// Al terminar un turno (o empezar uno), su tarjeta para las otras sesiones (SessionShare): de qué trata, sus últimos
    /// pedidos y respuestas y lo que editó. Solo las que se coordinan (las de la Terminal y los especialistas).
    /// </summary>
    void Share(IReadOnlyList<AgentBlock> changed)
    {
        if (Coordinate && changed.Any(b => b.Kind is AgentBlockKind.Ask or AgentBlockKind.Done)) Publish();
    }

    void Publish()
    {
        try { SessionShare.Publish(SessionShare.CardOf(_driver.CanvasKey, _driver.Name, _options, Transcript, Touched(), Name)); }
        catch (Exception ex) { ErrorLog.Write(ex); }
    }

    /// <summary>El último modelo que se le anotó a Claupet Canvas para esta sesión.</summary>
    string? _modelNoted;

    /// <summary>
    /// Si cambió el modelo de la sesión (al abrir, con /model o al elegir otro en el menú), se le anota a Claupet Canvas:
    /// así cada cambio que hace este agente en un canvas lleva el modelo con que lo hizo.
    /// </summary>
    void NoteModel()
    {
        if (Transcript.Model is not { Length: > 0 } model || model == _modelNoted) return;
        _modelNoted = model;
        CanvasAgentModel.Write(_driver.CanvasKey, model);
    }

    bool _stopping;

    /// <summary>Detiene el proceso (y lo que abrió); la pestaña queda, con el aviso de que la sesión terminó.</summary>
    public void Stop()
    {
        _stopping = true;
        if (_process is { } process) Assistant.Kill(process);
    }

    void Notice(string text)
    {
        var notice = Transcript.Notice(text);
        Changed?.Invoke([notice]);
    }

    /// <summary>Un aviso de Claupet en la sesión (se ve aunque el agente todavía no haya abierto, como al preparar su worktree).</summary>
    public void Announce(string text) => Notice(text);

    void Write(IEnumerable<string> lines)
    {
        if (Wire is { } wire)
            foreach (var line in lines) wire(line);
        if (_process is not { } process) return;
        lock (_write)
        {
            try
            {
                foreach (var line in lines) process.StandardInput.Write(line + "\n");
                process.StandardInput.Flush();
            }
            catch (Exception) { }
        }
    }

    public void Dispose()
    {
        Unregister();
        if (_modelNoted is not null) CanvasAgentModel.Forget(_driver.CanvasKey);
        if (Coordinate) SessionShare.Forget(_driver.CanvasKey);
        foreach (var permission in _island.Keys.ToList()) StopIsland(permission);
        var process = _process;
        _process = null;
        if (process is null) return;
        try { process.StandardInput.Close(); } catch (Exception) { }
        Assistant.Kill(process);
        process.Dispose();
    }
}

/// <summary>La rama de una carpeta, leída de .git/HEAD (sin abrir git): también en un worktree, donde .git es un archivo.</summary>
static class GitBranch
{
    public static string? Of(string? folder)
    {
        try
        {
            for (var dir = folder is null ? null : new DirectoryInfo(folder); dir is not null; dir = dir.Parent)
            {
                var git = Path.Combine(dir.FullName, ".git");
                string? head = null;
                if (Directory.Exists(git)) head = Path.Combine(git, "HEAD");
                else if (File.Exists(git) && File.ReadAllText(git).Trim() is var link && link.StartsWith("gitdir:", StringComparison.Ordinal))
                    head = Path.Combine(Path.GetFullPath(link["gitdir:".Length..].Trim(), dir.FullName), "HEAD");
                if (head is null) continue;
                if (!File.Exists(head)) return null;
                var text = File.ReadAllText(head).Trim();
                const string Ref = "ref: refs/heads/";
                return text.StartsWith(Ref, StringComparison.Ordinal) ? text[Ref.Length..] : text.Length >= 7 ? text[..7] : null;
            }
        }
        catch (Exception) { }
        return null;
    }
}
