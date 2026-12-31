using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// Lo que se ve en Uso, para el teléfono: los límites de cada cuenta de Claude y los de los otros agentes que hoy se usan.
/// Va el nombre que la persona le puso a la cuenta; nunca su correo ni su carpeta.
/// </summary>
static class PhoneUsage
{
    const int FiveHours = 5 * 60, Week = 7 * 24 * 60;

    public static JsonObject Of(IReadOnlyList<Account> accounts, IReadOnlyDictionary<string, UsageSnapshot> snapshots,
        IReadOnlyList<AgentSnapshot> agents, DateTimeOffset now) => new()
    {
        ["accounts"] = new JsonArray([.. accounts.Select(a =>
        {
            var known = snapshots.GetValueOrDefault(a.ConfigDir);
            return new JsonObject
            {
                ["id"] = PhoneId.Of(a.ConfigDir),
                ["name"] = a.Label,
                ["limits"] = new JsonArray([.. (known?.Limits ?? []).Select(l => Limit(l.Label, l.Percent, l.ResetsAt, Minutes(l.Kind), l.Kind == "weekly_scoped"))]),
                ["models"] = new JsonArray([.. (known?.Breakdown ?? []).Select(m => new JsonObject { ["name"] = m.Name, ["percent"] = Percent(m.Percent) })]),
            };
        })]),
        ["agents"] = new JsonArray([.. agents.Where(a => Agents.ShowsInUsage(a, now)).Select(a => new JsonObject
        {
            ["agent"] = a.Account.Kind,
            ["name"] = UsageAgents.Name(a.Account.Kind),
            ["limits"] = new JsonArray([.. Agents.CurrentLimits(a, now).Select(l => Limit(l.Label, l.Percent, l.ResetsAt, l.WindowMinutes))]),
        })]),
    };

    static int? Minutes(string kind) => kind == "session" ? FiveHours : kind.StartsWith("weekly", StringComparison.Ordinal) ? Week : null;

    static int Percent(double value) => (int)Math.Round(Math.Clamp(value, 0, 100));

    static JsonObject Limit(string name, double percent, DateTimeOffset? resets, int? minutes, bool oneModel = false)
    {
        var limit = new JsonObject { ["name"] = name, ["percent"] = Percent(percent) };
        // Al minuto: el servicio lo cambia por milésimas en cada consulta, y no es una novedad para el teléfono.
        if (resets is { } at) limit["resets"] = Math.Max(0, (long)Math.Round(at.ToUnixTimeSeconds() / 60.0) * 60);
        if (minutes is > 0) limit["minutes"] = minutes;
        if (oneModel) limit["one_model"] = true; // al llegar a 100, los otros modelos siguen
        return limit;
    }
}
