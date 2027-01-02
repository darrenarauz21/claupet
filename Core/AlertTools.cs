using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// alert_send en el servidor MCP de Claupet: el agente avisa de algo que la persona le pidió vigilar o que no puede esperar,
/// y sale en el equipo y en los teléfonos vinculados. Solo muestra texto. Lo que lee el modelo va en inglés.
/// </summary>
static class AlertTools
{
    public static readonly string[] Names = ["alert_send"];

    public const string Instructions =
        "\nAlerts: when the user asked you to watch for something (a network, a log, a price, a job) and it happens, or " +
        "something can't wait until they look, tell them with alert_send: it pops up on their computer and on their linked " +
        "phones. Never use it to say that a turn or a task ended (Claupet already does), for progress or to ask a question.";

    public static JsonObject[] Tools() =>
    [
        new JsonObject
        {
            ["name"] = "alert_send",
            ["description"] =
                "Alert the user, on their computer and their linked phones, about something they asked you to watch for or that can't wait. " +
                "Not for finished turns, progress or questions. Give it a key when it may change or end: the same key updates that " +
                "alert instead of repeating it, and resolved closes it. Plain text only. Alerts are limited per session, so send one that sums up, not one per event.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["title"] = Str($"What happened, in a few words (up to {Alerts.MaxTitle} characters), in the user's language. Required unless resolved."),
                    ["message"] = Str($"What they need to know and do, in one or two sentences (up to {Alerts.MaxMessage} characters). With resolved, how it ended."),
                    ["level"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = new JsonArray([.. AlertLevels.All.Select(l => (JsonNode)l)]),
                        ["description"] = "info (default): good to know. warning: they should look soon. urgent: they must act now; keep it for real emergencies.",
                    },
                    ["key"] = Str("Your own short id for this alert, e.g. 'port-scan'. The same key updates it."),
                    ["resolved"] = new JsonObject { ["type"] = "boolean", ["description"] = "true when what you alerted about with this key is over." },
                },
            },
        },
    ];

    /// <summary>Anota la alerta de esa sesión (session: su clave; folder: su carpeta; agent: quién es) y devuelve lo que ve el modelo.</summary>
    public static string Run(string tool, JsonElement args, string? session, string folder, string? agent, DateTimeOffset? now = null, string? file = null)
    {
        if (tool != "alert_send") throw new CanvasException($"Unknown tool: {tool}");
        var resolved = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("resolved", out var r) && r.ValueKind == JsonValueKind.True;
        var (outcome, alert) = Alerts.Send(new AlertDraft(Text(args, "title"), Text(args, "message"), Text(args, "level") ?? AlertLevels.Info, Text(args, "key"), resolved),
            new AlertSender(session, folder, agent), now ?? DateTimeOffset.Now, file);
        return outcome switch
        {
            AlertOutcome.Sent => $"Alert recorded: «{alert.Title}» ({alert.Level}). Claupet shows it on the computer, and on the linked phones once they are connected."
                + (alert.Key is null ? "" : $" Use key '{alert.Key}' to update it, and resolved when it is over."),
            AlertOutcome.Updated => $"Updated «{alert.Title}» without notifying the user again: they were notified a short while ago.",
            AlertOutcome.Kept => $"Counted, but the user still sees the earlier {alert.Level} alert «{alert.Title}», which they have not seen yet. Send it as {alert.Level} if it is that serious.",
            AlertOutcome.Limited => $"Not shown: too many alerts from this session in {Alerts.Window.TotalMinutes:0} minutes. It was only counted in «{alert.Title}». Put it together with the next ones and send a single alert later.",
            _ => $"Marked «{alert.Title}» as resolved.",
        };
    }

    static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };

    static string? Text(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
