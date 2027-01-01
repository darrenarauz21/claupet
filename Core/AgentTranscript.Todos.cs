using System.Text.Json;

namespace Claupet;

/// <summary>
/// La lista de tareas del agente, la escriba como la escriba: entera cada vez (TodoWrite, el plan de Codex y de ACP, que son
/// bloques) o de a una, como Claude Code ahora (TaskCreate y TaskUpdate, que son pasos). Con estas últimas se arma aquí.
/// </summary>
sealed partial class AgentTranscript
{
    sealed class Todo
    {
        public required string Id;
        public required string Text;
        public string Status = "pending";
    }

    readonly List<Todo> _todo = [];
    /// <summary>Lo que pide cada TaskUpdate que todavía no responde, por su paso: el resultado no repite el texto nuevo.</summary>
    readonly Dictionary<string, (string? Text, string? Status)> _todoAsked = [];
    DateTimeOffset _todoChanged;

    /// <summary>La de ahora; vacía si no hay o si ya estaba toda hecha cuando la persona pidió otra cosa.</summary>
    public IReadOnlyList<TodoItem> TodoList
    {
        get
        {
            if (_todo.Count > 0) return Over(_todo.All(t => t.Status == "completed"), _todoChanged >= LastAsk) ? [] : [.. _todo.Select(t => new TodoItem(t.Text, t.Status))];
            var at = _blocks.FindLastIndex(b => b is { Kind: AgentBlockKind.Todo, Parent: null });
            if (at < 0) return [];
            var written = _blocks[at].Todos;
            return Over(written.All(t => t.Status == "completed"), at > _blocks.FindLastIndex(b => b.Kind == AgentBlockKind.Ask)) ? [] : written;
        }
    }

    static bool Over(bool done, bool sinceAsked) => done && !sinceAsked;

    /// <summary>La sesión escribe en su lista; lo que haga un subagente es cosa suya.</summary>
    void TodoStep(string id, string? tool, JsonElement input)
    {
        if (_parent is null && tool == "TaskUpdate" && input.ValueKind == JsonValueKind.Object) _todoAsked[id] = (Json.Str(input, "subject"), Json.Str(input, "status"));
    }

    void TodoResult(AgentBlock step, bool failed, JsonElement detail)
    {
        _todoAsked.Remove(step.Id, out var asked);
        if (failed || step.Parent is not null) return;
        if (step.Tool == "TaskCreate" && detail.TryGetProperty("task", out var made) && made.ValueKind == JsonValueKind.Object && Json.Str(made, "id") is { } id)
        {
            // Empieza otra cosa: la lista de antes, ya hecha, se queda atrás.
            if (TodoList.Count == 0) _todo.Clear();
            _todo.RemoveAll(t => t.Id == id);
            _todo.Add(new Todo { Id = id, Text = Json.Str(made, "subject") ?? "" });
        }
        else if (step.Tool == "TaskUpdate" && _todo.Find(t => t.Id == Json.Str(detail, "taskId")) is { } todo
            && !(detail.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.False))
        {
            todo.Text = asked.Text ?? todo.Text;
            todo.Status = asked.Status ?? todo.Status;
            if (todo.Status == "deleted") _todo.Remove(todo);
        }
        else return;
        _todoChanged = EventTime();
    }
}
