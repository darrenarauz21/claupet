using System.Globalization;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>La sesión que se abrió para una tarea de un plan («Trabajar en esto»): su clave (OpenSession.Key) y su agente.</summary>
sealed record PhoneWorker(PlanTaskRef Task, string Session, string Agent);

/// <summary>
/// Un plan o un canvas con las palabras del protocolo del teléfono: el resumen que va en el estado (Brief) y entero (Of), para
/// el que lo tiene abierto. Nunca dice en qué carpeta está.
/// </summary>
static class PhoneSheet
{
    /// <summary>Los dos tipos, como se nombran entre la bandeja, la Console y claupet-link.</summary>
    public const string Plan = "plan", Canvas = "canvas";

    /// <summary>
    /// Lo que pasa de aquí no se manda: un poco más de lo que muestra el teléfono, porque claupet-link corta a menos que esto y
    /// lo marca. Así un archivo enorme no llena el canal.
    /// </summary>
    const int Name = 300, Notes = 2_100, MostTasks = 400, MostStages = 60, MostSections = 200;

    /// <summary>
    /// Por sección, el texto, los comentarios (los últimos) y lo que dice cada uno: el primero de estos tamaños con el que el
    /// canvas entero no pasa de Whole.
    /// </summary>
    static readonly (int Text, int Comments, int Words)[] Fits = [(40_000, 100, 8_100), (8_000, 40, 1_100), (800, 4, 400)];
    const int Whole = 1_000_000;

    static string Cut(string text, int most) =>
        text.Length <= most ? text : text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)];

    static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    static long Seconds(DateTimeOffset at) => Math.Max(0, at.ToUnixTimeSeconds());

    // ── Planes ──────────────────────────────────────────────────────────────────────────────

    static readonly (PlanState State, string Word)[] States =
        [(PlanState.Pending, "pending"), (PlanState.Blocked, "blocked"), (PlanState.Doing, "doing"), (PlanState.Review, "review"), (PlanState.Done, "done")];

    /// <summary>El estado con esa palabra; null si no se conoce.</summary>
    public static PlanState? StateOf(string word) => States.Where(s => s.Word == word).Select(s => (PlanState?)s.State).FirstOrDefault();

    /// <summary>El último día del plan, incluido; null si no tiene nada con fecha.</summary>
    static string? Ends(Plan plan) => plan.Tasks.Count + plan.Milestones.Count == 0 ? null : Day(plan.Span().To.AddDays(-1));

    public static JsonObject Brief(string id, PlanEntry entry, string project) => new()
    {
        ["id"] = id,
        ["title"] = Cut(entry.Name, Name),
        ["project"] = project,
        ["ends"] = Ends(entry.Plan!),
        ["tasks"] = new JsonObject([.. States.Select(s => KeyValuePair.Create(s.Word, (JsonNode?)entry.Plan!.Tasks.Count(t => t.State == s.State)))]),
    };

    /// <summary>worker: la sesión abierta que trabaja en esa tarea, si se sabe.</summary>
    public static JsonObject Of(PlanEntry entry, Func<string, PhoneWorker?> worker)
    {
        var plan = entry.Plan!;
        return new JsonObject
        {
            ["title"] = Cut(entry.Name, Name),
            ["stages"] = new JsonArray([.. plan.Stages.Take(MostStages).Select(s => new JsonObject { ["id"] = s.Id, ["name"] = Cut(s.Name, Name) })]),
            ["tasks"] = new JsonArray([.. plan.Tasks.Take(MostTasks).Select(t =>
            {
                var working = t.State == PlanState.Done ? null : worker(t.Id);
                var task = new JsonObject
                {
                    ["id"] = t.Id,
                    ["title"] = Cut(t.Title, Name),
                    ["state"] = States.First(s => s.State == t.State).Word,
                    ["stage"] = plan.Stages.Any(s => s.Id == t.Stage) ? t.Stage : null,
                    ["starts"] = Day(t.Start),
                    ["ends"] = Day(t.End.AddDays(-1)),
                    ["notes"] = t.Notes is { } notes ? Cut(notes, Notes) : null,
                };
                // El responsable manda: si es una persona, no la hace el último agente que la cambió.
                if ((working?.Agent ?? AgentOf(t.Owner ?? t.Editor)) is { } agent) (task["agent"], task["agent_name"]) = (agent, AgentKinds.Label(agent));
                if (working is not null) task["session"] = working.Session;
                return task;
            })]),
            ["ends"] = Ends(plan),
        };
    }

    /// <summary>El agente con ese nombre (el que firma en los planes o lo que alguien escribió); null si no es uno.</summary>
    static string? AgentOf(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "claude code" or "claude" => AgentKinds.Claude,
        "codex" or "codex cli" => AgentKinds.Codex,
        "gemini cli" or "gemini" => AgentKinds.Gemini,
        "copilot cli" or "copilot" or "github copilot" => AgentKinds.Copilot,
        "opencode" => AgentKinds.OpenCode,
        _ => null,
    };

    // ── Canvas ──────────────────────────────────────────────────────────────────────────────

    public static JsonObject Brief(CanvasSummary canvas, string project) => new()
    {
        ["id"] = canvas.Id, ["title"] = Cut(canvas.Title, Name), ["project"] = project, ["version"] = Math.Max(0, canvas.Version), ["comments"] = canvas.Comments,
    };

    public static JsonObject Of(CanvasDoc doc)
    {
        var sections = doc.Sections.Take(MostSections)
            .Select(s => (Section: s, Text: Reads(s.Kind) ? s.Content : "", Comments: doc.Comments.Where(c => c.SectionId == s.Id && !c.Resolved).OrderBy(c => c.Created).ToList())).ToList();
        var fit = Fits.FirstOrDefault(f => sections.Sum(s => (long)Math.Min(s.Text.Length, f.Text) + s.Comments.TakeLast(f.Comments).Sum(c => Math.Min(c.Text.Length, f.Words))) <= Whole, Fits[^1]);
        return new JsonObject
        {
            ["title"] = Cut(doc.Title, Name),
            ["version"] = Math.Max(0, doc.Version),
            ["saved"] = Seconds(doc.Updated),
            ["sections"] = new JsonArray([.. sections.Select(s => new JsonObject
            {
                ["id"] = s.Section.Id,
                ["title"] = s.Section.Title is { } title ? Cut(title, Name) : null,
                ["kind"] = s.Section.Kind,
                ["language"] = s.Section.Language,
                ["text"] = Cut(s.Text, fit.Text),
                ["cut"] = s.Text.Length > fit.Text,
                ["comments"] = new JsonArray([.. s.Comments.TakeLast(fit.Comments).Select(c => new JsonObject
                {
                    ["id"] = c.Id,
                    ["author"] = c.Author is null or CanvasJson.User ? null : Cut(c.Author, Name),
                    ["at"] = Seconds(c.Created),
                    ["quote"] = c.Quote is { } quote ? Cut(quote, Name) : null,
                    ["text"] = Cut(c.Text, fit.Words),
                })]),
            })]),
        };
    }

    /// <summary>Lo que se lee como texto; lo demás solo se ve en el equipo.</summary>
    static bool Reads(string kind) => kind is CanvasKinds.Markdown or CanvasKinds.Code or CanvasKinds.Diagram or CanvasKinds.Data;
}
