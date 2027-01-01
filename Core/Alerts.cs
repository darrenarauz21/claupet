using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Claupet;

/// <summary>Los niveles de una alerta, como se guardan y como van al teléfono.</summary>
static class AlertLevels
{
    public const string Info = "info", Warning = "warning", Urgent = "urgent";

    public static readonly string[] All = [Info, Warning, Urgent];

    public static int Rank(string level) => Array.IndexOf(All, level);
}

/// <summary>Una alerta que mandó un agente (alert_send) o un script (cpt alert).</summary>
sealed class AlertEntry
{
    public string Id { get; set; } = "";
    /// <summary>La que le puso quien la mandó, para actualizarla o darla por resuelta; null, ninguna.</summary>
    public string? Key { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string Level { get; set; } = AlertLevels.Info;
    /// <summary>De quién es: la sesión o, sin ella, la carpeta.</summary>
    public string Owner { get; set; } = "";
    /// <summary>La clave de la sesión con que se abrió el agente (CanvasAgentModel); null si no vino de Claupet Terminal.</summary>
    public string? Session { get; set; }
    /// <summary>La pestaña de esa sesión, como la nombran los teléfonos. Sigue valiendo si el agente se pausa y vuelve.</summary>
    public string? Tab { get; set; }
    public string Folder { get; set; } = "";
    /// <summary>Quién la mandó (cuál, de AgentKinds, y cómo se llama) y desde qué sesión: lo pone Claupet, nunca el texto de la alerta. Vacío: un script.</summary>
    public string Agent { get; set; } = "";
    public string AgentName { get; set; } = "";
    public string SessionTitle { get; set; } = "";
    /// <summary>Cuándo fue novedad por última vez, y cuándo cambió.</summary>
    public DateTimeOffset At { get; set; }
    public DateTimeOffset Updated { get; set; }
    /// <summary>Cuántas veces llegó.</summary>
    public int Times { get; set; } = 1;
    /// <summary>Cuántas veces fue novedad: cada vez que sube se avisa otra vez. Shown: hasta cuál se avisó en el equipo.</summary>
    public int News { get; set; } = 1;
    public int Shown { get; set; }
    public bool Resolved { get; set; }
    /// <summary>Cómo terminó, si quien la dio por resuelta lo dijo.</summary>
    public string? Outcome { get; set; }
    /// <summary>La persona ya la vio, aquí o en un teléfono.</summary>
    public bool Seen { get; set; }
}

/// <summary>Lo que se manda. Con Resolved, Message es cómo terminó.</summary>
sealed record AlertDraft(string? Title, string? Message, string Level, string? Key, bool Resolved);

/// <summary>De dónde viene, según Claupet.</summary>
sealed record AlertSender(string? Session, string Folder, string? Agent);

enum AlertOutcome
{
    /// <summary>Se avisa a la persona.</summary>
    Sent,
    /// <summary>Se sumó a una que ya estaba, sin volver a avisar.</summary>
    Updated,
    /// <summary>Se contó, pero sigue a la vista la más grave, que la persona todavía no ha visto.</summary>
    Kept,
    /// <summary>Son demasiadas: se contó en la última de la sesión y su texto no llega.</summary>
    Limited,
    Resolved,
}

sealed class AlertFile
{
    public List<AlertEntry> Alerts { get; set; } = [];
    /// <summary>Los avisos de hace poco, para el límite por sesión.</summary>
    public List<AlertMark> Sent { get; set; } = [];
}

sealed class AlertMark
{
    public string Owner { get; set; } = "";
    public bool Urgent { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>Generado al compilar: cpt se publica con AOT y no puede usar reflexión.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AlertFile))]
sealed partial class AlertJson : JsonSerializerContext;

/// <summary>
/// Las alertas, en un archivo que escriben el servidor MCP de cada sesión y cpt, y que lee la bandeja, que es la que avisa.
/// El texto lo escribe un modelo que pudo leer algo hostil: se guarda limpio y corto, se cuenta cuántas manda cada sesión, y
/// una alerta solo se muestra, no permite ni ejecuta nada.
/// </summary>
static class Alerts
{
    public const int MaxTitle = 80, MaxMessage = 400, MaxKey = 60, MaxName = 120;

    /// <summary>Lo que se le puede avisar a la persona desde una sesión en ese rato. Las urgentes se cuentan aparte: las demás no les quitan el lugar.</summary>
    public const int MaxPerWindow = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    /// <summary>Una que se repite o cambia no vuelve a avisar antes de esto, salvo que se agrave.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(5);

    /// <summary>Lo que llega a guardarse si la bandeja está cerrada; abierta, aplica lo de los ajustes (Take).</summary>
    internal const int MaxStored = 500;

    public static string DefaultFile => DataFolder.In("alertas", "alertas.json");

    // ── El texto ────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Texto plano, corto y que se lee como está escrito: sin caracteres de control ni invisibles, que pueden esconder algo o
    /// mostrarlo al revés. lines: deja los saltos de línea.
    /// </summary>
    internal static string Clean(string? text, int max, bool lines = false)
    {
        var kept = new List<Rune>();
        foreach (var rune in (text ?? "").ReplaceLineEndings("\n").EnumerateRunes())
        {
            var breaks = lines && rune.Value == '\n';
            if (breaks || Rune.IsWhiteSpace(rune))
            {
                // Uno solo entre palabras; si alguno era un salto, queda el salto.
                if (kept.Count > 0 && !Rune.IsWhiteSpace(kept[^1])) kept.Add(new Rune(breaks ? '\n' : ' '));
                else if (breaks && kept.Count > 0) kept[^1] = rune;
            }
            else if (rune != Rune.ReplacementChar && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)) kept.Add(rune);
        }
        if (kept.Count > 0 && Rune.IsWhiteSpace(kept[^1])) kept.RemoveAt(kept.Count - 1);
        var clean = string.Concat(kept.Take(max)).TrimEnd();
        return kept.Count > max ? clean + "…" : clean;
    }

    // ── Mandar ──────────────────────────────────────────────────────────────────────────────

    /// <summary>La anota y dice qué pasó, con la alerta en la que quedó. Lanza CanvasException si le falta algo.</summary>
    public static (AlertOutcome Outcome, AlertEntry Alert) Send(AlertDraft draft, AlertSender sender, DateTimeOffset now, string? file = null)
    {
        var title = Clean(draft.Title, MaxTitle);
        var message = Clean(draft.Message, MaxMessage, lines: true);
        var key = Clean(draft.Key, MaxKey) is { Length: > 0 } k ? k : null;
        if (AlertLevels.Rank(draft.Level) < 0) throw new CanvasException($"Unknown level: {Clean(draft.Level, 20)}. Use {string.Join(", ", AlertLevels.All)}.");
        if (draft.Resolved && key is null) throw new CanvasException("To resolve an alert, pass the key it was sent with.");
        if (!draft.Resolved && title.Length == 0) throw new CanvasException("Missing title.");
        var session = SessionShare.IsKey(sender.Session) ? sender.Session : null;
        var owner = session ?? sender.Folder;

        return Change(file ?? DefaultFile, book =>
        {
            book.Sent.RemoveAll(m => now - m.At >= Window);
            var there = book.Alerts.FirstOrDefault(a => a.Owner == owner && (key is not null ? a.Key == key
                : a.Key is null && !a.Resolved && string.Equals(a.Title, title, StringComparison.OrdinalIgnoreCase) && a.Message == message));
            if (draft.Resolved)
            {
                if (there is null) throw new CanvasException("There is no alert with that key from this session.");
                there.Resolved = true;
                there.Updated = now;
                if (message.Length > 0) there.Outcome = message;
                return (AlertOutcome.Resolved, there);
            }
            if (there is null)
            {
                if (!Allow(book, owner, draft.Level, now))
                {
                    // Una de las que gastaron el límite. Si la persona las borró, no queda dónde contarla.
                    var last = book.Alerts.Where(a => a.Owner == owner).OrderBy(a => (a.Level == AlertLevels.Urgent) == (draft.Level == AlertLevels.Urgent)).ThenBy(a => a.At).LastOrDefault()
                        ?? throw new CanvasException("Too many alerts from this session. Wait a few minutes.");
                    last.Times++;
                    last.Updated = now;
                    return (AlertOutcome.Limited, last);
                }
                there = new AlertEntry
                {
                    Id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)), Key = key, Title = title, Message = message, Level = draft.Level,
                    Owner = owner, Session = session, Folder = sender.Folder, AgentName = Clean(sender.Agent, MaxName), At = now, Updated = now,
                };
                book.Alerts.Add(there);
                Trim(book, MaxStored);
                return (AlertOutcome.Sent, there);
            }

            var rank = AlertLevels.Rank(draft.Level) - AlertLevels.Rank(there.Level);
            there.Times++;
            there.Updated = now;
            // Una más leve no tapa la grave que la persona no ha visto.
            if (rank < 0 && !there.Seen && !there.Resolved) return (AlertOutcome.Kept, there);
            var changed = there.Title != title || there.Message != message;
            var news = there.Resolved || rank > 0 || (changed || there.Seen) && now - there.At >= Quiet;
            (there.Title, there.Message, there.Level, there.Resolved, there.Outcome) = (title, message, draft.Level, false, null);
            if (!news) return (AlertOutcome.Updated, there);
            if (!Allow(book, owner, draft.Level, now)) return (AlertOutcome.Updated, there);
            there.News++;
            there.At = now;
            there.Seen = false;
            return (AlertOutcome.Sent, there);
        });
    }

    static bool Allow(AlertFile book, string owner, string level, DateTimeOffset now)
    {
        var urgent = level == AlertLevels.Urgent;
        if (book.Sent.Count(m => m.Owner == owner && m.Urgent == urgent) >= MaxPerWindow) return false;
        book.Sent.Add(new AlertMark { Owner = owner, Urgent = urgent, At = now });
        return true;
    }

    /// <summary>Deja esa cantidad. Salen primero las ya vistas o resueltas y las más viejas; al final, las urgentes sin ver.</summary>
    static void Trim(AlertFile book, int keep)
    {
        static int Weight(AlertEntry a) => a.Seen || a.Resolved ? 0 : a.Level == AlertLevels.Urgent ? 2 : 1;
        foreach (var old in book.Alerts.OrderBy(Weight).ThenBy(a => a.Updated).Take(book.Alerts.Count - keep).ToList()) book.Alerts.Remove(old);
    }

    // ── La bandeja ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Las que hay, primero las urgentes sin ver y después las más recientes, y cuáles de ellas hay que avisar: quedan
    /// anotadas como avisadas. name pone de qué sesión y qué agente es cada una. Borra las que pasan de keep o de days.
    /// </summary>
    public static (IReadOnlyList<AlertEntry> All, IReadOnlyList<AlertEntry> New) Take(Action<AlertEntry> name, int keep, int days, DateTimeOffset now, string? file = null)
    {
        file ??= DefaultFile;
        if (!File.Exists(file)) return ([], []);
        return Change(file, book =>
        {
            book.Alerts.RemoveAll(a => now - a.Updated > TimeSpan.FromDays(days));
            Trim(book, keep);
            var fresh = book.Alerts.Where(a => a.Shown < a.News).OrderBy(a => a.At).ToList();
            foreach (var alert in fresh)
            {
                name(alert);
                alert.SessionTitle = Clean(alert.SessionTitle, MaxName);
                alert.Shown = alert.News;
            }
            var all = book.Alerts.OrderByDescending(a => a is { Seen: false, Resolved: false, Level: AlertLevels.Urgent }).ThenByDescending(a => a.At).ToList();
            return ((IReadOnlyList<AlertEntry>)all, (IReadOnlyList<AlertEntry>)fresh);
        });
    }

    /// <summary>La persona la vio. news: la que tenía a la vista; si hubo otra novedad después, no cuenta. Dice si valió.</summary>
    public static bool See(string id, int news, string? file = null)
    {
        file ??= DefaultFile;
        if (!File.Exists(file)) return false;
        return Change(file, book =>
        {
            if (book.Alerts.FirstOrDefault(a => a.Id == id) is not { } alert || alert.News != news) return false;
            return alert.Seen = true;
        });
    }

    // ── El archivo ──────────────────────────────────────────────────────────────────────────

    static T Change<T>(string file, Func<AlertFile, T> change) =>
        SharedFile.WithLock(file + ".lock", () => "The alerts file is busy. Try again.", () =>
        {
            var before = File.Exists(file) ? SharedFile.ReadAllText(file) : "";
            var book = Read(before);
            var result = change(book);
            var after = JsonSerializer.Serialize(book, AlertJson.Default.AlertFile);
            if (after != before) SharedFile.Replace(file, after);
            return result;
        });

    /// <summary>Uno dañado empieza de nuevo: una alerta nueva no puede quedarse sin salir por eso.</summary>
    static AlertFile Read(string text)
    {
        try { return text.Length == 0 ? new() : JsonSerializer.Deserialize(text, AlertJson.Default.AlertFile) ?? new(); }
        catch (JsonException ex)
        {
            ErrorLog.Write(ex);
            return new();
        }
    }
}
