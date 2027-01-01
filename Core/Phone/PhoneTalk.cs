using System.Globalization;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// Lo último que se dijo y se hizo en una sesión, con las palabras del protocolo del teléfono: lo mismo que muestra
/// Claupet Terminal, sin lo que piensa el agente. Un permiso o una pregunta entra cuando ya tiene respuesta: mientras
/// espera, el teléfono lo sabe por el estado (PhoneBridge.State). Lo que corre aparte (subagentes, comandos) y la lista de
/// tareas del agente van al lado: cambian sin que cambie lo dicho.
/// </summary>
static class PhoneTalk
{
    /// <summary>Cuántos elementos van; los de antes se ven en el equipo.</summary>
    internal const int Shown = 120;

    /// <summary>De un texto más largo solo va el principio: claupet-link lo corta a menos que esto y lo marca con puntos suspensivos.</summary>
    internal const int Longest = 20_000;

    /// <summary>Lo que corre aparte y la lista de tareas que van, a lo más; claupet-link puede mandar menos si no caben.</summary>
    internal const int Aside = 30, Todos = 60;

    /// <summary>El id de su elemento: el mismo mientras la Console siga abierta.</summary>
    public static string IdOf(AgentBlock block) => block.Number.ToString(CultureInfo.InvariantCulture);

    /// <summary>open: el agente está abierto. Cerrado (o en pausa), no corre nada aparte. cuts: enviar ya un mensaje que espera cortaría lo que hace.</summary>
    public static JsonObject Of(AgentTranscript transcript, bool open, DateTimeOffset now, bool cuts = false)
    {
        var talk = Of(transcript.Blocks, transcript, cuts);
        talk["tasks"] = new JsonArray([.. Tasks(transcript, open, now)]);
        talk["todos"] = new JsonArray([.. transcript.TodoList.Take(Todos).Select(t => new JsonObject
        {
            ["text"] = t.Text,
            ["state"] = t.Status switch { "in_progress" => "doing", "completed" => "done", _ => "pending" },
        })]);
        return talk;
    }

    /// <summary>
    /// Los subagentes del turno y lo que va en segundo plano: primero lo que corre, lo más viejo arriba; después lo que
    /// terminó desde el último pedido, lo último arriba.
    /// </summary>
    static IEnumerable<JsonObject> Tasks(AgentTranscript t, bool open, DateTimeOffset now)
    {
        var all = new List<(StepState State, DateTimeOffset Started, DateTimeOffset? Ended, JsonObject Task)>();
        var steps = new HashSet<string>();
        foreach (var task in t.Tasks.Where(x => x.Background || t.Alive(x, now)))
        {
            if (task.StepId is { } id) steps.Add(id);
            Put(t.StepById(task.StepId), task, task.State, task.Started, task.Ended, true);
        }
        foreach (var step in t.QuietlyTracked(now).ToList().Where(s => steps.Add(s.Id))) Put(step, null, StepState.Running, step.Started ?? now, null, true);
        foreach (var step in t.Blocks.Where(b => b is { Kind: AgentBlockKind.Step, Parent: null, Tool: "Task" or "Agent" } && !steps.Contains(b.Id)))
            if (step.State is not (StepState.Running or StepState.Waiting) || t.Busy) Put(step, null, step.State, step.Started ?? now, step.Finished, false);

        return all.OrderBy(a => a.Ended is not null).ThenBy(a => a.Ended is { } ended ? -ended.ToUnixTimeMilliseconds() : a.Started.ToUnixTimeMilliseconds())
            .Take(Aside).Select(a => a.Task);

        void Put(AgentBlock? step, AgentTask? task, StepState state, DateTimeOffset started, DateTimeOffset? ended, bool background)
        {
            var running = state is StepState.Running or StepState.Waiting;
            if (running ? !open || (task is not null && !t.Alive(task, now)) : t.LastAsk is not { } asked || ended is null || ended < asked) return;
            var lane = step is null ? [] : t.Lane(step.Id).ToList();
            var agent = task?.Type == "local_agent" || step?.Tool is "Task" or "Agent";
            all.Add((state, started, running ? null : ended, new JsonObject
            {
                ["id"] = task?.Id ?? step!.Id,
                ["name"] = task is { Description.Length: > 0 } ? task.Description : step?.Summary ?? step?.Text ?? "",
                ["kind"] = agent ? "agent" : step?.Tool is "Bash" or "PowerShell" || task?.Type == "local_bash" ? "command" : "other",
                ["progress"] = Progress(state),
                ["now"] = running ? Doing(lane, task) : "",
                ["steps"] = Math.Max(lane.Count(b => b.Kind == AgentBlockKind.Step), task?.ToolUses ?? 0),
                ["since"] = started.ToUnixTimeSeconds(),
                ["background"] = background,
                ["item"] = step is { Parent: null } ? IdOf(step) : null,
            }));
        }
    }

    /// <summary>Qué hace ahora un subagente, como en su carril de Claupet Terminal; si no se ve, lo último que dijo de él Claude Code.</summary>
    static string Doing(List<AgentBlock> lane, AgentTask? task) => lane.LastOrDefault() switch
    {
        { Kind: AgentBlockKind.Think, Open: true } => L.T("pensando…"),
        { Kind: AgentBlockKind.Say, Open: true } => L.T("escribiendo…"),
        _ when lane.LastOrDefault(b => b.Kind == AgentBlockKind.Step) is { } step => step.Summary ?? $"{AgentSteps.Verb(step)} {step.Text}".Trim(),
        _ => task?.Doing ?? "",
    };

    internal static JsonObject Of(IReadOnlyList<AgentBlock> blocks, AgentTranscript? transcript = null, bool cuts = false)
    {
        var items = new List<JsonNode>();
        var earlier = false;
        for (var i = blocks.Count - 1; i >= 0 && !earlier; i--)
        {
            if (What(blocks[i], transcript) is not { } what) continue;
            if (blocks[i].Delivery is { } delivery)
                what["delivery"] = new JsonObject { ["state"] = delivery.ToString().ToLowerInvariant(), ["interrupts"] = cuts && delivery == Delivery.Waiting };
            if (items.Count == Shown) earlier = true;
            else items.Add(new JsonObject { ["id"] = IdOf(blocks[i]), ["what"] = what });
        }
        items.Reverse();
        return new JsonObject { ["items"] = new JsonArray([.. items]), ["earlier"] = earlier };
    }

    static JsonObject? What(AgentBlock block, AgentTranscript? transcript) => block switch
    {
        { Parent: not null } => null,
        { Kind: AgentBlockKind.Ask, Attached: { } names } => new()
        {
            ["type"] = "asked",
            ["text"] = Start(block.Typed ?? block.Text),
            ["attachments"] = names.Count,
            ["names"] = new JsonArray([.. names.Select(n => (JsonNode)n)]),
            ["message"] = block.Message,
        },
        { Kind: AgentBlockKind.Ask } => new() { ["type"] = "asked", ["text"] = Start(block.Text), ["attachments"] = block.Images, ["message"] = block.Message },
        { Kind: AgentBlockKind.Say, Text.Length: > 0 } => new() { ["type"] = "said", ["text"] = Start(block.Text) },
        { Kind: AgentBlockKind.Notice, Text.Length: > 0 } => new() { ["type"] = "note", ["text"] = Start(block.Text) },
        { Kind: AgentBlockKind.Step } => new()
        {
            ["type"] = "step",
            ["kind"] = Kind(block.Tool),
            ["verb"] = AgentSteps.Verb(block),
            ["target"] = Start(block.Text),
            ["summary"] = block.Summary ?? "",
            ["millis"] = Took(block, transcript),
            ["progress"] = Progress(block.State),
            ["added"] = block.Added,
            ["removed"] = block.Removed,
            ["diff"] = block.Diff.Count > 0 ? Start(string.Join('\n', block.Diff)) : null,
            ["output"] = block.Output is { Length: > 0 } output ? Start(output) : null,
        },
        { Kind: AgentBlockKind.Permission, Answer: { } answer } => new()
        {
            ["type"] = "answered",
            ["answer"] = answer switch
            {
                PermissionAnswer.Deny => "denied",
                _ when block.Questions is not null => "replied",
                PermissionAnswer.AllowAlways => "allowed_always",
                _ => block.InSession ? "allowed_in_session" : "allowed_once",
            },
            ["text"] = Start(block.Text),
            ["choice"] = answer == PermissionAnswer.Deny ? block.Reason : Picked(block),
        },
        { Kind: AgentBlockKind.Done } => new()
        {
            ["type"] = "ended",
            ["seconds"] = (long)Math.Max(0, block.Duration.TotalSeconds),
            ["turns"] = Math.Max(0, block.Turns),
            // En millonésimas de dólar; 0 es que el agente no lo dice.
            ["cost"] = block.Cost > 0 ? (long)Math.Round(block.Cost * 1_000_000) : null,
            ["failed"] = block.Failed,
        },
        _ => null,
    };

    /// <summary>Cuánto tardó; null si no se sabe o si dejó algo corriendo aparte, que todavía no termina.</summary>
    static long? Took(AgentBlock step, AgentTranscript? transcript) =>
        step is not { Started: { } started, Finished: { } finished, State: StepState.Done or StepState.Failed } || finished < started
        || transcript?.TaskOf(step.Id) is { Background: true, State: StepState.Running } ? null
        : (long)(finished - started).TotalMilliseconds;

    static string Progress(StepState state) => state switch
    {
        StepState.Running => "running",
        StepState.Waiting => "waiting",
        StepState.Failed => "failed",
        StepState.Denied => "denied",
        _ => "done",
    };

    static string Kind(string? tool) => tool switch
    {
        "Read" or "NotebookRead" => "read",
        "Grep" or "Glob" or "WebSearch" => "search",
        "Edit" or "MultiEdit" or "NotebookEdit" or "Write" => "edit",
        "Bash" or "PowerShell" => "run",
        _ => "other",
    };

    static string? Picked(AgentBlock block) =>
        block.Questions is not { } questions || block.Picks is not { } picks ? null
        : Start(string.Join('\n', questions.Select(q => picks.TryGetValue(q.Question, out var chosen) ? string.Join(", ", chosen) : "").Where(c => c.Length > 0)));

    static string Start(string text) => text.Length <= Longest ? text : text[..Longest];
}
