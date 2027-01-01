using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// cpt alert: un script que vigila algo avisa en el equipo y en los teléfonos («cpt alert "Puerto abierto" "El 22" --level
/// urgent --key puerto-22»). Es lo mismo que alert_send (Core/Alerts.cs), con los mismos límites. Si lo corre un agente de
/// la Terminal, va con su sesión (la variable CLAUPET_SESSION); si no, con la carpeta.
/// </summary>
sealed partial class CptCli
{
    static readonly string[] AlertGroup = ["alert", "alerta"];

    int Alert(List<string> args, string cwd)
    {
        var words = new List<string>();
        string? key = null;
        var level = AlertLevels.Info;
        var resolved = false;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--level" when i + 1 < args.Count: level = args[++i].Trim().ToLowerInvariant(); break;
                case "--key" when i + 1 < args.Count: key = args[++i]; break;
                case "--resolved" or "--resuelta": resolved = true; break;
                case "--level" or "--key": return Fail(S($"Falta el valor de {args[i]}.", $"Missing the value of {args[i]}."), Usage);
                default: words.Add(args[i]); break;
            }
        }
        if (AlertLevels.Rank(level) < 0)
            return Fail(S($"No se entiende el nivel «{level}»: use {string.Join(", ", AlertLevels.All)}.", $"Can't read the level «{level}»: use {string.Join(", ", AlertLevels.All)}."), Usage);
        if (resolved ? string.IsNullOrWhiteSpace(key) : words.Count == 0 || string.IsNullOrWhiteSpace(words[0]))
            return Fail(resolved ? S("Falta cuál: cpt alert --key <clave> --resolved [cómo terminó]", "Missing which one: cpt alert --key <key> --resolved [how it ended]")
                : S("Falta el título: cpt alert <título> [mensaje]", "Missing the title: cpt alert <title> [message]"), Usage);
        if (_dryRun)
        {
            Say(S("Simulación: no se avisó.", "Dry run: nothing was sent."));
            return Ok;
        }
        var draft = resolved ? new AlertDraft(null, string.Join(' ', words), level, key, true) : new AlertDraft(words[0], string.Join(' ', words.Skip(1)), level, key, false);
        AlertOutcome outcome;
        AlertEntry alert;
        try { (outcome, alert) = Alerts.Send(draft, new AlertSender(Environment.GetEnvironmentVariable(ProgressBoard.SessionVariable), cwd, null), DateTimeOffset.Now); }
        catch (CanvasException ex) { return Fail(ex.Message, Failed); }
        if (_json) return Json(new JsonObject { ["id"] = alert.Id, ["result"] = outcome.ToString().ToLowerInvariant(), ["level"] = alert.Level, ["times"] = alert.Times });
        Say(outcome switch
        {
            AlertOutcome.Sent => S($"Alerta anotada: «{alert.Title}». Claupet avisa al tenerla.", $"Alert recorded: «{alert.Title}». Claupet shows it as soon as it gets it."),
            AlertOutcome.Updated => S($"Se actualizó «{alert.Title}», sin avisar otra vez: se avisó hace poco.", $"Updated «{alert.Title}», without alerting again: it was sent a short while ago."),
            AlertOutcome.Kept => S($"Se contó, pero sigue a la vista «{alert.Title}», más grave y sin ver.", $"Counted, but «{alert.Title}» stays: it is more serious and not seen yet."),
            AlertOutcome.Limited => S("No se avisó: son demasiadas en poco rato. Reúnalas en una sola.", "Not shown: too many in a short while. Put them together in one."),
            _ => S($"«{alert.Title}»: resuelta.", $"«{alert.Title}»: resolved."),
        });
        return Ok;
    }

    int AlertHelp()
    {
        Say(S("cpt alert <título> [mensaje] [--level info|warning|urgent] [--key <clave>]   (también: alerta)", "cpt alert <title> [message] [--level info|warning|urgent] [--key <key>]   (also: alerta)"));
        Say(S("cpt alert --key <clave> --resolved [cómo terminó]", "cpt alert --key <key> --resolved [how it ended]"));
        Say("");
        Say(S("Avisa en el equipo y en los teléfonos vinculados, para scripts que vigilan algo.", "Alerts on the computer and the linked phones, for scripts that watch something."));
        Say(S("  --level      info (si no se dice), warning o urgent", "  --level      info (by default), warning or urgent"));
        Say(S("  --key        la misma clave actualiza esa alerta en vez de repetirla", "  --key        the same key updates that alert instead of repeating it"));
        Say(S("  --resolved   la da por resuelta", "  --resolved   marks it as resolved"));
        Say("");
        Say(S("Ejemplo: cpt alert \"Disco casi lleno\" \"Quedan 2 GB\" --level warning --key disco", "Example: cpt alert \"Disk almost full\" \"2 GB left\" --level warning --key disk"));
        return Ok;
    }
}
