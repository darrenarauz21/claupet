using System.Globalization;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// Lo último que se dijo y se hizo en una sesión, con las palabras del protocolo del teléfono: lo mismo que muestra
/// Claupet Terminal, sin lo que piensa el agente, su lista de tareas ni lo de sus subagentes. Un permiso o una pregunta
/// entra cuando ya tiene respuesta: mientras espera, el teléfono lo sabe por el estado (PhoneBridge.State).
/// </summary>
static class PhoneTalk
{
    /// <summary>Cuántos elementos van; los de antes se ven en el equipo.</summary>
    internal const int Shown = 120;

    /// <summary>De un texto más largo solo va el principio: claupet-link lo corta a menos que esto y lo marca con puntos suspensivos.</summary>
    internal const int Longest = 20_000;

    public static JsonObject Of(AgentTranscript transcript) => Of(transcript.Blocks, transcript);

    internal static JsonObject Of(IReadOnlyList<AgentBlock> blocks, AgentTranscript? transcript = null)
    {
        var items = new List<JsonNode>();
        var earlier = false;
        for (var i = blocks.Count - 1; i >= 0 && !earlier; i--)
        {
            if (What(blocks[i], transcript) is not { } what) continue;
            if (items.Count == Shown) earlier = true;
            else items.Add(new JsonObject { ["id"] = blocks[i].Number.ToString(CultureInfo.InvariantCulture), ["what"] = what });
        }
        items.Reverse();
        return new JsonObject { ["items"] = new JsonArray([.. items]), ["earlier"] = earlier };
    }

    static JsonObject? What(AgentBlock block, AgentTranscript? transcript) => block switch
    {
        { Parent: not null } => null,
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
            ["progress"] = block.State switch
            {
                StepState.Running => "running",
                StepState.Waiting => "waiting",
                StepState.Failed => "failed",
                StepState.Denied => "denied",
                _ => "done",
            },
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
