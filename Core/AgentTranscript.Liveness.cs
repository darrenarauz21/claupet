using System.Text.Json;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>
/// Las tareas que Claude Code deja corriendo aparte (subagentes, comandos, monitores…), contadas una por una para no pausar
/// una sesión que todavía trabaja (SessionHibernation). Va aparte de AgentTranscript.Tasks.cs, que las muestra en su paso:
/// esta cuenta mira también task_updated y los pasos con run_in_background, y olvida lo que calla demasiado tiempo.
/// background_tasks_changed (BackgroundTasks) solo no alcanzó: una sesión se pausó con dos subagentes en segundo plano
/// trabajando y Claude Code los anotó como detenidos. Una tarea entra con
/// task_started y sale con su task_notification (completed, failed o stopped) o con un task_updated que la deja terminada
/// (completed, failed, killed o stopped). De respaldo, por si falta un evento: un Agent o Task con run_in_background cuenta
/// desde su paso hasta su aviso de fin (el task_notification o el mensaje &lt;task-notification&gt; con su task-id).
/// </summary>
sealed partial class AgentTranscript
{
    /// <summary>
    /// Tras cuánto sin noticias se olvida una tarea cuyo aviso de fin no llegó, si además el turno terminó y
    /// background_tasks_changed no lista ninguna: sin este tope, un aviso perdido dejaría la sesión sin pausarse nunca. Seis
    /// horas: un subagente que trabaja avisa su avance (task_progress) o escribe en su carril mucho antes, y uno que calla
    /// tanto tiempo casi seguro ya no corre. Si vuelve a dar noticias, vuelve a contar.
    /// </summary>
    public static readonly TimeSpan ForgetTasksAfter = TimeSpan.FromHours(6);

    /// <summary>El reloj de las noticias de cada tarea (la Terminal pone el suyo; las pruebas, uno fijo).</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    sealed class TrackedTask
    {
        /// <summary>El task_id de Claude Code (en un subagente, su agentId); null si solo se vio su paso.</summary>
        public string? TaskId;
        /// <summary>El paso que la lanzó (tool_use_id).</summary>
        public string? ToolUseId;
        /// <summary>Corre en segundo plano: no es un subagente que el turno espera.</summary>
        public bool Background;
        /// <summary>La última noticia: cuando empezó, avanzó, cambió o escribió su subagente.</summary>
        public DateTimeOffset News;
        /// <summary>Cuándo se supo de ella por primera vez.</summary>
        public required DateTimeOffset Started;
    }

    readonly List<TrackedTask> _live = [];

    /// <summary>Los estados en que una tarea ya no corre (los de task_notification y task_updated).</summary>
    static bool Final(string? status) => status is "completed" or "failed" or "killed" or "stopped";

    /// <summary>
    /// Cuántas tareas en segundo plano siguen vivas ahora. No cuenta las que llevan ForgetTasksAfter sin noticias si el
    /// turno terminó y background_tasks_changed no lista ninguna.
    /// </summary>
    public int TrackedTasks(DateTimeOffset now) => Tracked(now).Count();

    /// <summary>Desde cuándo corre la más vieja de las que cuenta TrackedTasks; null si no hay ninguna.</summary>
    public DateTimeOffset? TrackedSince(DateTimeOffset now) => Tracked(now).Min(t => (DateTimeOffset?)t.Started);

    IEnumerable<TrackedTask> Tracked(DateTimeOffset now)
    {
        var forget = !Busy && BackgroundTasks == 0;
        return _live.Where(t => t.Background && !(forget && now - t.News >= ForgetTasksAfter));
    }

    /// <summary>Esa tarea en segundo plano sigue viva, según la misma cuenta.</summary>
    public bool Alive(AgentTask task, DateTimeOffset now) => Tracked(now).Any(t => Matches(t, task.Id, task.StepId));

    /// <summary>Los pasos que dejaron algo corriendo aparte y de lo que Claude Code no dijo nada más (BackgroundStep).</summary>
    public IEnumerable<AgentBlock> QuietlyTracked(DateTimeOffset now) => Tracked(now)
        .Where(t => !_tasks.Values.Any(known => Matches(t, known.Id, known.StepId)))
        .Select(t => Step(t.ToolUseId)).OfType<AgentBlock>();

    /// <summary>
    /// El agente arrancó un proceso nuevo (al abrir la pestaña, retomarla o volver de una pausa): lo que corría aparte
    /// murió con el anterior, así que las dos cuentas empiezan de cero.
    /// </summary>
    public void NewProcess()
    {
        _live.Clear();
        BackgroundTasks = 0;
    }

    /// <summary>Las tareas olvidadas de una conversación leída de antes (EndReplay): no corren ahora.</summary>
    void ForgetTasks() => _live.Clear();

    bool Matches(TrackedTask t, string? taskId, string? toolUseId) =>
        (taskId is { Length: > 0 } && t.TaskId == taskId) || (toolUseId is { Length: > 0 } && t.ToolUseId == toolUseId);

    TrackedTask? FindTask(string? taskId, string? toolUseId) => _live.FirstOrDefault(t => Matches(t, taskId, toolUseId));

    void EndTask(string? taskId, string? toolUseId) => _live.RemoveAll(t => Matches(t, taskId, toolUseId));

    /// <summary>Hubo noticias de la tarea de ese paso (su subagente escribió algo): sigue viva.</summary>
    void HeardFrom(string toolUseId)
    {
        if (_live.Count > 0 && FindTask(null, toolUseId) is { } task) task.News = Clock();
    }

    /// <summary>Los eventos system de las tareas: task_started, task_progress, task_updated y task_notification.</summary>
    void LivenessEvent(JsonElement r)
    {
        var taskId = Json.Str(r, "task_id");
        var toolUseId = Json.Str(r, "tool_use_id");
        switch (Json.Str(r, "subtype"))
        {
            case "task_started" when taskId is { Length: > 0 }:
                var task = FindTask(taskId, toolUseId);
                if (task is null) _live.Add(task = new TrackedTask { Started = EventTime() });
                task.TaskId = taskId;
                task.ToolUseId ??= toolUseId;
                // Como cuenta Claude Code las de segundo plano: todas, salvo las que dicen is_backgrounded false.
                if (!(r.TryGetProperty("is_backgrounded", out var background) && background.ValueKind == JsonValueKind.False)) task.Background = true;
                task.News = Clock();
                break;
            case "task_notification":
                // Llega una sola vez, cuando la tarea termina (completed, failed o stopped).
                EndTask(taskId, toolUseId);
                break;
            case "task_updated":
                var patch = r.TryGetProperty("patch", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
                if (patch.ValueKind == JsonValueKind.Object && Final(Json.Str(patch, "status")))
                {
                    EndTask(taskId, toolUseId);
                    break;
                }
                if (FindTask(taskId, toolUseId) is not { } updated) break;
                // Un subagente que el turno esperaba y pasó a segundo plano.
                if (patch.ValueKind == JsonValueKind.Object && patch.TryGetProperty("is_backgrounded", out var moved) && moved.ValueKind == JsonValueKind.True)
                    updated.Background = true;
                updated.News = Clock();
                break;
            case "task_progress" when FindTask(taskId, toolUseId) is { } going:
                going.News = Clock();
                break;
        }
    }

    /// <summary>Si la entrada de un Agent o Task pide correr en segundo plano (run_in_background).</summary>
    static bool RunsInBackground(string? tool, JsonElement input) =>
        tool is "Agent" or "Task" && input.ValueKind == JsonValueKind.Object
        && input.TryGetProperty("run_in_background", out var background) && background.ValueKind == JsonValueKind.True;

    /// <summary>Un subagente que se lanza en segundo plano: cuenta desde su paso, por si su task_started no llega.</summary>
    void BackgroundStep(string toolUseId)
    {
        if (FindTask(null, toolUseId) is { } known)
        {
            known.Background = true;
            return;
        }
        _live.Add(new TrackedTask { ToolUseId = toolUseId, Background = true, News = Clock(), Started = EventTime() });
    }

    /// <summary>
    /// Lo que devolvió el paso que lanzó una tarea: si falló (no se lanzó, o se negó el permiso) o el subagente ya terminó
    /// (status completed: corrió sin segundo plano), deja de contar. Si quedó corriendo, se anota su agentId, que es el
    /// task-id de sus avisos.
    /// </summary>
    void StepResult(string? toolUseId, bool failed, JsonElement r)
    {
        if (_live.Count == 0 || FindTask(null, toolUseId) is not { } task) return;
        var detail = Detail(r) is { ValueKind: JsonValueKind.Object } d ? d : default;
        if (failed || (detail.ValueKind == JsonValueKind.Object && Json.Str(detail, "status") == "completed"))
        {
            _live.Remove(task);
            return;
        }
        if (detail.ValueKind == JsonValueKind.Object && Json.Str(detail, "agentId") is { Length: > 0 } agent) task.TaskId ??= agent;
        task.News = Clock();
    }

    /// <summary>Un aviso de tarea dentro de un mensaje: su task-id, su tool-use-id (cualquiera puede faltar) y lo demás.</summary>
    [GeneratedRegex(@"<task-notification>\s*(?:<task-id>(?<task>[^<]+)</task-id>\s*)?(?:<tool-use-id>(?<tool>[^<]+)</tool-use-id>\s*)?(?<rest>.*?)</task-notification>", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex TaskNotice();

    [GeneratedRegex(@"<status>\s*(?:completed|failed|killed|stopped)\s*</status>", RegexOptions.CultureInvariant)]
    private static partial Regex FinalStatus();

    /// <summary>
    /// El aviso con que Claude Code le cuenta al modelo que una tarea terminó (un mensaje de usuario con
    /// &lt;task-notification&gt;): la tarea de su task-id (o de su paso) deja de contar si su estado es final. Uno sin
    /// estado final (el de un subagente que se retomó, por ejemplo) no la termina.
    /// </summary>
    void TaskNotices(JsonElement m)
    {
        if (_live.Count == 0 || !m.TryGetProperty("content", out var content)) return;
        if (content.ValueKind == JsonValueKind.String) Notices(content.GetString());
        else if (content.ValueKind == JsonValueKind.Array)
            foreach (var part in content.EnumerateArray())
                if (Json.Str(part, "type") == "text") Notices(Json.Str(part, "text"));
    }

    void Notices(string? text)
    {
        if (text is null || !text.Contains("<task-notification>", StringComparison.Ordinal)) return;
        foreach (Match notice in TaskNotice().Matches(text))
        {
            if (!FinalStatus().IsMatch(notice.Groups["rest"].Value)) continue;
            var task = notice.Groups["task"] is { Success: true } t ? t.Value.Trim() : null;
            var tool = notice.Groups["tool"] is { Success: true } u ? u.Value.Trim() : null;
            EndTask(task, tool);
        }
    }
}
