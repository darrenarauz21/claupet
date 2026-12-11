using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Claupet;

/// <summary>
/// Los especialistas como herramientas del servidor MCP de Claupet: así cualquier agente (Claude Code, Codex, Gemini,
/// Copilot, OpenCode) les delega una tarea igual. La corrida va en este mismo proceso (el servidor de la sesión que la
/// pide): funciona con la Console cerrada y termina con la sesión. Los textos van en inglés: son para el modelo.
/// </summary>
static class SpecialistTools
{
    public static readonly string[] Names = ["specialist_list", "specialist_ask", "specialist_status"];

    /// <summary>
    /// Lo que se espera dentro de una llamada antes de devolver el id de la corrida: por debajo del tope con que los agentes
    /// cortan una herramienta MCP (Codex corta a los 60 s por defecto).
    /// </summary>
    public static TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(50);

    public const string Instructions =
        "\nSpecialists: the user keeps specialists (agents with their own role, instructions, model and tools). When a task " +
        "matches a specialist's purpose, delegate it with specialist_ask instead of doing it yourself, give it everything " +
        "it needs in the task (it does not see this conversation) and use its result. Call specialist_list to see who is available. " +
        "Long tasks return a run id: check it later with specialist_status.";

    /// <summary>Las corridas de este proceso que siguen: se pueden consultar después de devolver su id.</summary>
    static readonly ConcurrentDictionary<string, Task<SpecialistRun>> Running = new();

    /// <summary>De dónde viene el pedido: la carpeta de la sesión, su clave (CanvasAgentModel) y su cuenta de Claude Code.</summary>
    internal sealed record Caller(string Folder, string? Session, string? ConfigDir);

    public static IEnumerable<JsonObjectTool> Tools() =>
    [
        new("specialist_list", "List the user's specialists you can delegate to: name, purpose (when to use it), agent and model.", []),
        new("specialist_ask",
            "Delegate a task to one of the user's specialists and get its result. It works on its own, with its own agent, model, " +
            "instructions and tools, in the project folder (or its own worktree if it edits files); it does not see this " +
            "conversation, so include all the context it needs. Waits up to about 50 seconds; if it is still working, returns a run " +
            "id to check with specialist_status.",
            [("specialist", "Name or id of the specialist (see specialist_list).", true), ("task", "The task, with all the context it needs.", true)]),
        new("specialist_status", "Check a specialist's run (from specialist_ask): its state, what it did and its result. Waits up to about 50 seconds for it to finish.",
            [("id", "Run id.", true)]),
    ];

    public static string Run(string tool, JsonElement args, Caller caller) => tool switch
    {
        "specialist_list" => List(caller),
        "specialist_ask" => Ask(Arg(args, "specialist") ?? throw new CanvasException("Missing specialist."),
            Arg(args, "task") ?? throw new CanvasException("Missing task."), caller),
        "specialist_status" => Check(Arg(args, "id") ?? throw new CanvasException("Missing id.")),
        _ => throw new CanvasException($"Unknown tool: {tool}"),
    };

    static string List(Caller caller)
    {
        var mine = Mine(caller);
        var all = Specialists.All().Where(s => s.Id != mine?.Specialist).ToList();
        if (all.Count == 0) return "The user has no specialists yet (they are created in Claupet Console › Specialists).";
        var text = new StringBuilder("Specialists you can delegate to with specialist_ask:\n");
        foreach (var s in all)
        {
            text.Append($"- {s.Name} (id {s.Id}): {(s.Purpose.Length > 0 ? s.Purpose : "no purpose written")}");
            text.Append($" · {AgentKinds.Label(s.Agent)}{(s.Model is { } m ? $" · {m}" : "")}{(s.EditsFiles ? " · edits files" : "")}\n");
        }
        if (mine is not null) text.Append("\n(You are working as a delegated specialist: a specialist you delegate to cannot delegate again.)");
        return text.ToString().TrimEnd();
    }

    static string Ask(string who, string task, Caller caller)
    {
        var specialist = Find(who) ?? throw new CanvasException($"No specialist «{who}». Call specialist_list to see the list.");
        var mine = Mine(caller);
        if (mine?.Specialist == specialist.Id) throw new CanvasException("A specialist cannot delegate to itself.");
        var request = new SpecialistRequest(specialist, task, caller.Folder, caller.ConfigDir, caller.Session, (mine?.Depth ?? 0) + 1);
        var started = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = Task.Run(() => SpecialistRunner.RunAsync(request, r => started.TrySetResult(r.Id)));
        var id = started.Task.Wait(TimeSpan.FromSeconds(30)) ? started.Task.Result : null;
        if (id is not null) Running[id] = run;
        if (!run.Wait(Wait)) return $"{specialist.Name} is still working. Run id: {id}. Call specialist_status with this id to get the result.";
        if (id is not null) Running.TryRemove(id, out _);
        return Describe(run.Result);
    }

    static string Check(string id)
    {
        if (Running.TryGetValue(id, out var task))
        {
            if (task.Wait(Wait)) Running.TryRemove(id, out _);
            else return Describe(SpecialistRunner.Read(id) ?? throw new CanvasException($"No run {id}."));
        }
        return Describe(SpecialistRunner.Read(id) ?? throw new CanvasException($"No run {id}."));
    }

    /// <summary>La corrida, para el modelo: quién, cómo va, lo que hizo y su resultado.</summary>
    internal static string Describe(SpecialistRun run)
    {
        var text = new StringBuilder();
        var took = (run.Ended ?? DateTimeOffset.Now) - run.Started;
        var state = run.State switch
        {
            RunStates.Done => "finished",
            RunStates.Failed => "failed",
            RunStates.Stopped => "was stopped",
            RunStates.TimedOut => "reached its time limit",
            RunStates.Waiting => "is waiting for the user's permission",
            _ => "is still working",
        };
        text.Append($"{run.Name} {state} ({(int)took.TotalMinutes}m{took.Seconds:00}s). Run id: {run.Id}.");
        if (run.Steps.Count > 0) text.Append("\nWhat it did: ").Append(string.Join("; ", run.Steps.TakeLast(8)));
        if (run.Result is { Length: > 0 } result) text.Append(RunStates.Finished(run.State) ? "\n\nResult:\n" : "\n\n").Append(result);
        else if (!RunStates.Finished(run.State)) text.Append("\nCall specialist_status again later.");
        return text.ToString();
    }

    /// <summary>El especialista por su id, su nombre o el comienzo de su nombre («revisor» → «Revisor de PRs»), sin tildes ni mayúsculas.</summary>
    internal static Specialist? Find(string who)
    {
        var all = Specialists.All();
        var key = Fold(who.Trim().TrimStart('@'));
        return all.FirstOrDefault(s => s.Id == who.Trim())
            ?? all.FirstOrDefault(s => Fold(s.Name) == key)
            ?? all.FirstOrDefault(s => Slug(s.Name) == Slug(key))
            ?? all.FirstOrDefault(s => Fold(s.Name).StartsWith(key, StringComparison.Ordinal) && key.Length >= 3);
    }

    /// <summary>La corrida que está haciendo esta sesión, si es la de un especialista al que le delegaron algo.</summary>
    static SpecialistRun? Mine(Caller caller) => caller.Session is { Length: > 0 } key ? SpecialistRunner.ActiveFor(key) : null;

    static string? Arg(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    /// <summary>Sin tildes ni mayúsculas.</summary>
    internal static string Fold(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c));
        return plain.ToString();
    }

    static readonly System.Text.RegularExpressions.Regex Mention = new(@"(?<![\w@./\\])@([\p{L}\p{N}][\p{L}\p{N}_-]*)", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Los especialistas que menciona un pedido de la persona («@revisor revisa esto»), sin repetir. Un @ que no es de un
    /// especialista (un correo, una ruta, @archivo) se deja como está: el agente lo recibe igual.
    /// </summary>
    public static IReadOnlyList<(Specialist Specialist, string Token)> Mentions(string text, IReadOnlyList<Specialist> all)
    {
        var found = new List<(Specialist, string)>();
        foreach (System.Text.RegularExpressions.Match m in Mention.Matches(text))
        {
            var token = m.Groups[1].Value;
            var key = Fold(token);
            var specialist = all.FirstOrDefault(s => Slug(s.Name) == key || Fold(s.Name) == key)
                ?? (key.Length >= 3 ? all.FirstOrDefault(s => Slug(s.Name).StartsWith(key, StringComparison.Ordinal)) : null);
            if (specialist is not null && found.All(f => f.Item1.Id != specialist.Id)) found.Add((specialist, token));
        }
        return found;
    }

    /// <summary>
    /// La nota que acompaña un pedido con @especialista (la persona no la ve). Si la sesión lo tiene como subagente propio
    /// (Claude Code, --agents), que le pase la tarea a ese subagente: el trabajo queda en esta misma sesión. Si no, que se
    /// la delegue con specialist_ask (otro agente, aparte). En los dos casos, con el contexto de la conversación y
    /// contándole el resultado. Null si no menciona a nadie. Con varios, que los lance a la vez (cada uno en su carril) y
    /// junte lo que digan. team: no los mencionó en este pedido, son el equipo de la pestaña (va a todos, siempre).
    /// </summary>
    public static string? Directive(IReadOnlyList<(Specialist Specialist, string Token)> mentions, IReadOnlyList<(string Name, Specialist Specialist)>? subagents = null, bool team = false)
    {
        if (mentions.Count == 0) return null;
        var says = team ? "The user's team for this session includes" : "The user mentions";
        var inside = new List<string>();
        var away = new List<(Specialist Specialist, string Token)>();
        foreach (var m in mentions)
            if (subagents?.FirstOrDefault(x => x.Specialist.Id == m.Specialist.Id) is { Name: { } name }) inside.Add($"«{m.Specialist.Name}» (@{m.Token}, your subagent \"{name}\")");
            else away.Add(m);
        var text = new StringBuilder();
        if (inside.Count > 0)
            text.Append($"{says} the specialist{(inside.Count > 1 ? "s" : "")} {string.Join(", ", inside)}. Hand what they ask of " +
                $"{(inside.Count > 1 ? "each one" : "it")} to that subagent of yours (the Agent tool, with that subagent_type), giving it all the " +
                "context it needs from this conversation (it does not see it), and then tell the user the result.");
        if (away.Count > 0)
        {
            if (text.Length > 0) text.Append('\n');
            var who = string.Join(", ", away.Select(m => $"«{m.Specialist.Name}» (@{m.Token}, id {m.Specialist.Id})"));
            text.Append($"{says} the specialist{(away.Count > 1 ? "s" : "")} {who}. Delegate what they ask of " +
                $"{(away.Count > 1 ? "each one" : "it")} with the tool specialist_ask (claupet-canvas server), giving it all the context " +
                "it needs from this conversation (it does not see it), and then tell the user the result.");
        }
        if (team) text.Append("\nThis request goes to every member of the team, each with the part that fits its role.");
        // Varios a la vez: en un solo mensaje, una llamada por especialista; si espera a cada uno, trabajan de a uno.
        if (mentions.Count > 1)
            text.Append("\nThey work at the same time: start all of them in parallel, in a single message with one tool call each, without " +
                "waiting for one to finish before starting the next. When all of them are done, combine their results for the user.");
        return Note(text.ToString());
    }

    /// <summary>
    /// La nota del primer pedido después de elegir (o quitar) el especialista de la pestaña: desde ese pedido, la misma
    /// sesión trabaja como ese especialista, con sus instrucciones, su conversación y sus herramientas. Se manda una vez por
    /// cambio, no con cada pedido. Null si no hay nada que decir.
    /// </summary>
    public static string? RoleNote(Specialist? now, Specialist? before)
    {
        if (now is not null)
            return Note($"The user chose the specialist «{now.Name.Trim()}» for this session in Claupet. From this message on, work as that " +
                "specialist, following the instructions below, until the user changes it. Keep this conversation and this session's tools.\n\n" + now.Prompt());
        if (before is not null)
            return Note($"The user stopped using the specialist «{before.Name.Trim()}» in this session. From this message on, drop its role " +
                "and instructions and work as usual.");
        return null;
    }

    /// <summary>
    /// La nota del primer pedido de una sesión de Claude Code que recibió los especialistas como subagentes: que los use a
    /// ellos (el trabajo queda en esta sesión) en vez de specialist_ask. Null si no recibió ninguno.
    /// </summary>
    public static string? SubagentsNote(IReadOnlyList<(string Name, Specialist Specialist)> subagents) =>
        subagents.Count == 0 ? null
            : Note($"The user's specialists are also your own subagents in this session ({string.Join(", ", subagents.Select(s => $"\"{s.Name}\""))}). " +
                "When a task matches one of them, use that subagent (the Agent tool) instead of specialist_ask, so the work stays in this session.");

    static string? Note(string text) => text.Length == 0 ? null : $"\n\n<{Workspace.Tag}>\n{text}\n</{Workspace.Tag}>";

    /// <summary>El nombre como se escribe después de @: «Revisor de PRs» → «revisor-de-prs».</summary>
    internal static string Slug(string name) =>
        string.Join('-', System.Text.RegularExpressions.Regex.Split(Fold(name), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0));
}

/// <summary>Una herramienta MCP descrita sin JSON: nombre, descripción y sus argumentos de texto (nombre, qué es, si va siempre).</summary>
sealed record JsonObjectTool(string Name, string Description, (string Name, string Description, bool Required)[] Args);
