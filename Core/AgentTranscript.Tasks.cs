using System.Text.Json;

namespace Claupet;

/// <summary>
/// Una tarea de Claude Code (un subagente o un comando) que corre aparte: qué es, cómo va y en qué terminó. Las que van
/// en segundo plano siguen después de que su paso respondió («la lancé»): su paso sigue vivo mientras ellas trabajan.
/// </summary>
sealed class AgentTask
{
    public required string Id { get; init; }
    /// <summary>El paso que la lanzó (tool_use_id); null si no se sabe.</summary>
    public string? StepId { get; set; }
    public string Description { get; set; } = "";
    /// <summary>local_agent, local_bash…</summary>
    public string? Type { get; set; }
    public bool Background { get; set; }
    public StepState State { get; set; } = StepState.Running;
    /// <summary>La última herramienta que usó, si lo dijo.</summary>
    public string? LastTool { get; set; }
    /// <summary>Lo último que dijo que hace (el description de task_progress, en el idioma de Claude Code).</summary>
    public string? Doing { get; set; }
    public required DateTimeOffset Started { get; set; }
    public DateTimeOffset? Ended { get; set; }
    public string? Summary { get; set; }
    public int ToolUses { get; set; }
    public long Tokens { get; set; }
    public TimeSpan Duration { get; set; }
}

/// <summary>
/// Las tareas aparte de Claude Code (system task_started, task_progress, task_notification y background_tasks_changed).
/// Antes solo se contaban: no se sabía qué eran ni cómo iban, ni cuándo terminaban.
/// </summary>
sealed partial class AgentTranscript
{
    readonly Dictionary<string, AgentTask> _tasks = [];
    readonly List<AgentTask> _finished = [];

    /// <summary>Las tareas aparte que se vieron, en el orden en que empezaron.</summary>
    public IReadOnlyCollection<AgentTask> Tasks => _tasks.Values;

    /// <summary>La tarea que lanzó ese paso, si la hay.</summary>
    public AgentTask? TaskOf(string stepId) => _tasks.Values.LastOrDefault(t => t.StepId == stepId);

    /// <summary>Las tareas en segundo plano que terminaron desde la última vez que se preguntó (para avisar una vez).</summary>
    public IReadOnlyList<AgentTask> TakeFinished()
    {
        if (_finished.Count == 0) return [];
        var done = _finished.ToList();
        _finished.Clear();
        return done;
    }

    /// <summary>Un aviso de una tarea: lo que cambió se ve en el paso que la lanzó.</summary>
    void TaskEvent(string subtype, JsonElement r, List<AgentBlock> changed)
    {
        switch (subtype)
        {
            case "background_tasks_changed" when r.TryGetProperty("tasks", out var list) && list.ValueKind == JsonValueKind.Array:
                var alive = new HashSet<string>();
                foreach (var item in list.EnumerateArray())
                {
                    if (Json.Str(item, "task_id") is not { } id) continue;
                    alive.Add(id);
                    var task = TaskFor(id, item);
                    task.Background = true;
                    Touch(task, changed);
                }
                // Las que ya no están terminaron (si no llegó su aviso, cuenta como hecha).
                foreach (var gone in _tasks.Values.Where(t => t.Background && t.State == StepState.Running && !alive.Contains(t.Id)).ToList())
                    Finish(gone, StepState.Done, changed);
                break;
            case "task_started" when Json.Str(r, "task_id") is { } id:
            {
                var task = TaskFor(id, r);
                if (r.TryGetProperty("is_backgrounded", out var bg) && bg.ValueKind == JsonValueKind.True) task.Background = true;
                Touch(task, changed);
                break;
            }
            case "task_progress" when Json.Str(r, "task_id") is { } id:
            {
                // Aquí «description» no es qué es la tarea sino lo que hace ahora: antes le cambiaba el nombre.
                var known = _tasks.TryGetValue(id, out var before) ? before.Description : "";
                var task = TaskFor(id, r);
                if (known.Length > 0) (task.Doing, task.Description) = (task.Description, known);
                task.LastTool = Json.Str(r, "last_tool_name") ?? task.LastTool;
                if (Json.Str(r, "summary") is { Length: > 0 } summary) task.Summary = summary;
                Usage(task, r);
                Touch(task, changed);
                break;
            }
            case "task_notification" when Json.Str(r, "task_id") is { } id:
            {
                var task = TaskFor(id, r);
                if (Json.Str(r, "summary") is { Length: > 0 } summary) task.Summary = summary;
                Usage(task, r);
                Finish(task, Json.Str(r, "status") switch
                {
                    "failed" or "error" => StepState.Failed,
                    "stopped" or "killed" or "cancelled" => StepState.Denied,
                    _ => StepState.Done,
                }, changed);
                break;
            }
        }
    }

    AgentTask TaskFor(string id, JsonElement r)
    {
        if (!_tasks.TryGetValue(id, out var task)) _tasks[id] = task = new AgentTask { Id = id, Started = EventTime() };
        if (Json.Num(r, "start_time") is var ms and > 0) task.Started = DateTimeOffset.FromUnixTimeMilliseconds((long)ms);
        task.StepId = Json.Str(r, "tool_use_id") ?? task.StepId;
        if (Json.Str(r, "description") is { Length: > 0 } description) task.Description = description;
        task.Type = Json.Str(r, "task_type") ?? task.Type;
        return task;
    }

    static void Usage(AgentTask task, JsonElement r)
    {
        if (!r.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return;
        if (Json.Num(u, "tool_uses") is var uses and > 0) task.ToolUses = (int)uses;
        if (Json.Num(u, "total_tokens") is var tokens and > 0) task.Tokens = (long)tokens;
        if (Json.Num(u, "duration_ms") is var ms and > 0) task.Duration = TimeSpan.FromMilliseconds(ms);
    }

    void Finish(AgentTask task, StepState state, List<AgentBlock> changed)
    {
        if (task.State != StepState.Running) return;
        task.State = state;
        task.Ended = EventTime();
        if (task.Background)
        {
            _finished.Add(task);
            // Su paso respondió al lanzarla: lo que tardó es hasta aquí.
            if (StepById(task.StepId) is { } step) step.Finished = EventTime();
        }
        Touch(task, changed);
    }

    /// <summary>Lo que cambió en una tarea se ve en su paso: se vuelve a dibujar.</summary>
    void Touch(AgentTask task, List<AgentBlock> changed)
    {
        if (StepById(task.StepId) is { } step) Touch(step, changed);
    }
}
