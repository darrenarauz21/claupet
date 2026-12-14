using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// progress_update en el servidor MCP de Claupet: el agente publica cómo va un trabajo largo (porcentaje, qué hace ahora,
/// sus etapas) y la persona lo ve en la pestaña Avance sin tener que preguntarle. Los textos van en inglés: son para el modelo.
/// </summary>
static class ProgressTools
{
    public static readonly string[] Names = ["progress_update"];

    public const string Instructions =
        "\nProgress: when work takes more than a few minutes (downloads, model runs, batches, long builds or generations), keep " +
        "the user posted with progress_update (percent, a short detail and stages) so they see it in Claupet's Progress tab " +
        "without asking; update it when a stage changes and set state done or failed at the end. Background commands that " +
        "print their progress (a percentage, or a count like 3/25) are read automatically: scripts you write should print it.";

    public static JsonObject[] Tools() =>
    [
        new JsonObject
        {
            ["name"] = "progress_update",
            ["description"] =
                "Show or update the progress of a long piece of work in Claupet's Progress tab (the user sees it live). " +
                "Call it again with the same title to update it. Give percent when you can estimate it (by stages is fine).",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["title"] = Str("Short name of the work, e.g. 'Audio with Qwen3'. The same title updates the same entry."),
                    ["percent"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 100, ["description"] = "Overall progress, 0 to 100. Omit it if you can't estimate it." },
                    ["detail"] = Str("What is happening now, in one short line (e.g. 'scene 2 of 3, about 10 min each')."),
                    ["remaining"] = Str("Estimated time left, short (e.g. '25 min'). Optional."),
                    ["stages"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["description"] = "The stages of the work, in order (optional).",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = new JsonObject
                            {
                                ["text"] = Str("The stage."),
                                ["state"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("done", "running", "pending", "failed") },
                            },
                            ["required"] = new JsonArray("text"),
                        },
                    },
                    ["state"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = new JsonArray("running", "done", "failed"),
                        ["description"] = "running (default) while it goes on; done or failed when it ends.",
                    },
                },
                ["required"] = new JsonArray("title"),
            },
        },
    ];

    /// <summary>Anota el trabajo de esa sesión (session: su clave; folder: su carpeta) y devuelve lo que ve el modelo.</summary>
    public static string Run(string tool, JsonElement args, string? session, string folder, DateTimeOffset? now = null, string? board = null)
    {
        if (tool != "progress_update") throw new CanvasException($"Unknown tool: {tool}");
        var title = Text(args, "title") ?? throw new CanvasException("Missing title.");
        var owner = SessionShare.IsKey(session) ? session : folder;
        var id = ProgressBoard.KeyFor(ProgressSources.Agent, owner, title);
        var time = now ?? DateTimeOffset.Now;
        var entry = ProgressBoard.Read(id, board) ?? new ProgressEntry { Id = id, Started = time };
        // Uno que había terminado y vuelve a empezar: empieza de nuevo.
        if (ProgressStates.Finished(entry.State)) entry = new ProgressEntry { Id = id, Started = time };
        entry.Title = title;
        entry.Source = ProgressSources.Agent;
        entry.Session = SessionShare.IsKey(session) ? session : null;
        entry.Folder = folder;
        entry.Pid = Environment.ProcessId;
        entry.Updated = time;
        entry.State = Text(args, "state") switch
        {
            "done" => ProgressStates.Done,
            "failed" => ProgressStates.Failed,
            _ => ProgressStates.Running,
        };
        if (Percent(args) is { } percent) entry.Percent = percent;
        else if (entry.State == ProgressStates.Done) entry.Percent = 100;
        if (Has(args, "detail")) entry.Detail = Text(args, "detail");
        if (Has(args, "remaining")) entry.Remaining = Text(args, "remaining");
        if (entry.State != ProgressStates.Running) entry.Remaining = null;
        if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("stages", out var stages) && stages.ValueKind == JsonValueKind.Array)
            entry.Stages = [.. stages.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object && Text(s, "text") is not null)
                .Select(s => new ProgressStage { Text = Text(s, "text")!, State = Text(s, "state") ?? ProgressStates.Pending })];
        // Terminó sin volver a mandar las etapas: lo que seguía queda hecho (o, si falló, la que estaba en curso, fallida).
        foreach (var stage in entry.Stages)
            if (entry.State == ProgressStates.Done && stage.State != ProgressStates.Failed) stage.State = ProgressStates.Done;
            else if (entry.State == ProgressStates.Failed && stage.State == ProgressStates.Running) stage.State = ProgressStates.Failed;
        ProgressBoard.Save(entry, board);
        var shown = entry.Percent is { } p ? $" {p.ToString("0.#", CultureInfo.InvariantCulture)}%" : "";
        return entry.State switch
        {
            ProgressStates.Done => $"Marked «{entry.Title}» as done in Claupet's Progress tab.",
            ProgressStates.Failed => $"Marked «{entry.Title}» as failed in Claupet's Progress tab.",
            _ => $"Claupet's Progress tab shows «{entry.Title}»{shown}. Update it when it moves on, and mark it done or failed at the end.",
        };
    }

    static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };

    static bool Has(JsonElement args, string name) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out _);

    static string? Text(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            && v.GetString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;

    /// <summary>El porcentaje, como número o como texto («40», «40%»); null si no vino o no se entiende.</summary>
    static double? Percent(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("percent", out var v)) return null;
        double value;
        if (v.ValueKind == JsonValueKind.Number) value = v.GetDouble();
        else if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString()?.Trim().TrimEnd('%').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) value = parsed;
        else return null;
        return double.IsFinite(value) ? Math.Clamp(value, 0, 100) : null;
    }
}
