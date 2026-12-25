using System.Globalization;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// cpt progress: un script dice cómo va («cpt progress "Audio" 3/25 escena 3») y la persona lo ve en la pestaña Avance de
/// la Terminal. Si lo corre un agente de la Terminal, va con su sesión (la variable CLAUPET_SESSION); si no, con la carpeta.
/// </summary>
sealed partial class CptCli
{
    static readonly string[] ProgressGroup = ["progress", "avance", "progreso"];

    int Progress(List<string> args, string cwd)
    {
        if (args.Count == 0) return ProgressList();
        var title = args[0].Trim();
        if (title.Length == 0 || args.Count < 2)
            return Fail(S("Falta el avance: cpt progress <título> <40 | 40% | 3/25 | done | failed> [detalle]",
                "Missing the progress: cpt progress <title> <40 | 40% | 3/25 | done | failed> [detail]"), Usage);
        var session = Environment.GetEnvironmentVariable(ProgressBoard.SessionVariable) is { } key && SessionShare.IsKey(key) ? key : null;
        var id = ProgressBoard.KeyFor(ProgressSources.Script, session ?? cwd, title);
        var value = args[1].Trim().ToLowerInvariant();
        if (value is "clear" or "quitar")
        {
            if (!_dryRun) ProgressBoard.Remove(id);
            if (_json) return Json(new JsonObject { ["id"] = id, ["removed"] = true });
            Say(S($"Se quitó «{title}» de Avance.", $"Removed «{title}» from Progress."));
            return Ok;
        }
        var now = DateTimeOffset.Now;
        var entry = ProgressBoard.Read(id) is { } before && !ProgressStates.Finished(before.State) ? before : new ProgressEntry { Id = id, Started = now };
        entry.Title = title;
        entry.Source = ProgressSources.Script;
        entry.Session = session;
        entry.Folder = cwd;
        entry.Pid = 0; // el script sigue después de que cpt termina: no hay proceso que mirar
        entry.Updated = now;
        switch (value)
        {
            case "done" or "hecho" or "listo":
                entry.State = ProgressStates.Done;
                entry.Percent = 100;
                break;
            case "failed" or "fail" or "error" or "falló" or "fallo":
                entry.State = ProgressStates.Failed;
                break;
            default:
                if (Amount(value) is not { } percent)
                    return Fail(S($"No se entiende «{args[1]}»: use 40, 40%, 3/25, done o failed.", $"Can't read «{args[1]}»: use 40, 40%, 3/25, done or failed."), Usage);
                entry.State = ProgressStates.Running;
                entry.Percent = percent;
                break;
        }
        if (args.Count > 2) entry.Detail = string.Join(' ', args.Skip(2));
        if (!_dryRun) ProgressBoard.Save(entry);
        if (_json) return Json(new JsonObject { ["id"] = id, ["title"] = entry.Title, ["percent"] = entry.Percent, ["state"] = entry.State });
        Say(entry.State switch
        {
            ProgressStates.Done => S($"«{title}»: terminado.", $"«{title}»: done."),
            ProgressStates.Failed => S($"«{title}»: falló.", $"«{title}»: failed."),
            _ => $"«{title}»: {entry.Percent?.ToString("0.#", CultureInfo.InvariantCulture)} %",
        });
        return Ok;
    }

    /// <summary>40, 40%, 40.5 o 3/25, como porcentaje de 0 a 100; null si no se entiende.</summary>
    internal static double? Amount(string value)
    {
        var text = value.Trim().TrimEnd('%').Trim();
        if (text.Split('/') is [var done, var total])
            return Number(done) is { } d && Number(total) is { } t && t > 0 && d >= 0 && d <= t ? Math.Round(d * 100 / t, 1) : null;
        return Number(text) is { } n && n is >= 0 and <= 100 ? n : null;

        static double? Number(string s) =>
            double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
    }

    int ProgressList()
    {
        var entries = ProgressBoard.List(DateTimeOffset.Now);
        if (_json)
            return Json(new JsonArray([.. entries.Select(e => (JsonNode)new JsonObject
            {
                ["id"] = e.Id, ["title"] = e.Title, ["percent"] = e.Percent, ["state"] = e.State, ["source"] = e.Source, ["detail"] = e.Detail,
            })]));
        if (entries.Count == 0)
        {
            Say(S("No hay nada en Avance.", "Nothing in Progress."));
            return Ok;
        }
        foreach (var e in entries)
        {
            var percent = e.Percent is { } p ? p.ToString("0", CultureInfo.InvariantCulture).PadLeft(3) + " %" : "  … ";
            Say($"{percent}  {e.Title}{(e.Detail is { } d ? " · " + d : "")}{(e.State == ProgressStates.Running ? "" : $" ({e.State})")}");
        }
        return Ok;
    }

    int ProgressHelp()
    {
        Say(S("cpt progress <título> <avance> [detalle]   (también: avance, progreso)", "cpt progress <title> <progress> [detail]   (also: avance, progreso)"));
        Say("");
        Say(S("Muestra cómo va un trabajo en la pestaña Avance de la Terminal de Claupet.", "Shows how a job is going in the Progress tab of Claupet Terminal."));
        Say(S("  avance: 40 | 40% | 3/25 | done (hecho) | failed (falló) | clear (quitar)", "  progress: 40 | 40% | 3/25 | done | failed | clear"));
        Say(S("  sin argumentos: la lista de lo que hay en Avance", "  no arguments: what is in Progress now"));
        Say("");
        Say(S("Ejemplo: cpt progress \"Audio\" 3/25 \"escena 3\"", "Example: cpt progress \"Audio\" 3/25 \"scene 3\""));
        return Ok;
    }
}
