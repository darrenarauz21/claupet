using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>Las alertas de los agentes (Alerts), con las palabras del protocolo del teléfono.</summary>
static class PhoneAlerts
{
    /// <summary>Lleva la sesión solo si sigue abierta: la carpeta y las claves de Claupet no salen del equipo.</summary>
    public static JsonArray Of(IReadOnlyList<AlertEntry> alerts, IReadOnlyList<OpenSession> open) =>
        new([.. alerts.Select(a => new JsonObject
        {
            ["id"] = a.Id,
            ["session"] = open.FirstOrDefault(s => s.Key == a.Tab || s.Canvas is not null && s.Canvas == a.Session)?.Key,
            ["session_title"] = a.SessionTitle, ["agent"] = a.Agent, ["agent_name"] = a.AgentName,
            ["title"] = a.Title, ["message"] = a.Message, ["level"] = a.Level, ["at"] = a.At.ToUnixTimeSeconds(),
            ["times"] = a.Times, ["news"] = a.News, ["resolved"] = a.Resolved, ["outcome"] = a.Outcome, ["seen"] = a.Seen,
        })]);
}
