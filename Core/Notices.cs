using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Claupet;

/// <summary>Extension: lo que avisa una extensión (notice/show), con su nombre en Detail. Alert*: una alerta de un agente o de un script (AlertNotices).</summary>
enum NoticeKind { Done, Question, Permission, Failed, Retrying, Closed, UsageHigh, UsageCritical, UsageReset, Expired, Reminder, Extension, AlertInfo, AlertWarning, AlertUrgent }

sealed record Notice(NoticeKind Kind, string Title, string Subtitle, string Detail, string? SessionId = null, string? AccountDir = null)
{
    /// <summary>Lo que necesita su atención se queda hasta que lo cierre; lo demás se va a los 6 s.</summary>
    public bool Sticky => Kind is NoticeKind.Question or NoticeKind.Permission or NoticeKind.Failed
        or NoticeKind.Closed or NoticeKind.Expired or NoticeKind.Reminder or NoticeKind.AlertWarning or NoticeKind.AlertUrgent;

    /// <summary>La alerta que muestra, cuál de sus novedades (AlertEntry.News) y a qué sesión lleva; null si no es una o no vino de una sesión.</summary>
    public string? AlertId { get; init; }
    public int AlertNews { get; init; }
    public SessionTarget? Target { get; init; }

    /// <summary>
    /// El pedido del hook PermissionRequest que lo originó (si vino por ahí): el aviso sabe qué herramienta y qué pedido
    /// mirar, y se va también cuando se responde en la isla.
    /// </summary>
    public ApprovalRequest? Request { get; init; }
}

/// <summary>
/// Compara cada lectura con la anterior y devuelve los avisos de lo que cambió. La primera lectura
/// solo fija la referencia: al arrancar no avisa de lo que ya pasó.
/// </summary>
sealed class NoticeDetector
{
    /// <summary>Archivo donde el hook de Claude Code («--hook») deja los eventos de notificación.</summary>
    public static string EventsPath => DataFolder.In("events.jsonl");

    Dictionary<string, SessionInfo>? _sessions;
    readonly Dictionary<string, double> _percents = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _expired = new(StringComparer.OrdinalIgnoreCase);
    bool _usageReady;
    long _eventsOffset = -1;

    /// <summary>Olvida la referencia (al encender las notificaciones, para no avisar de lo viejo).</summary>
    public void Reset()
    {
        _sessions = null;
        _eventsOffset = -1;
    }

    public List<Notice> Sessions(IReadOnlyList<SessionInfo> now)
    {
        var notices = new List<Notice>();
        var previous = _sessions;
        _sessions = now.ToDictionary(s => s.SessionId, StringComparer.OrdinalIgnoreCase);
        if (previous is null) return notices;

        foreach (var s in now)
        {
            if (!previous.TryGetValue(s.SessionId, out var before)) continue;
            var title = s.DisplayTitle;
            var where = $"{s.Account.Label} · {Path.GetFileName(s.Cwd.TrimEnd('\\', '/'))}";

            if (s.ErrorAt is not null && s.ErrorAt != before.ErrorAt)
                notices.Add(new Notice(NoticeKind.Failed, L.T("Falló"), title, s.ErrorText ?? L.T("Error de la API"), s.SessionId));
            else if (s.TurnEndedAt is not null && s.TurnEndedAt != before.TurnEndedAt)
            {
                var detail = new List<string>();
                if (s.LastTurn is { } d) detail.Add(Format.Duration(d));
                if (s.Steps > 0) detail.Add(s.Steps == 1 ? L.T("1 paso") : L.T("{0} pasos", s.Steps));
                detail.Add(s.Account.Label);
                notices.Add(new Notice(NoticeKind.Done, L.T("Terminó"), title, string.Join(" · ", detail), s.SessionId));
            }

            if (s.AwaitingAnswer && !before.AwaitingAnswer)
                notices.Add(new Notice(NoticeKind.Question, L.T("Le está preguntando"), title, where, s.SessionId));

            // Un reintento aislado es normal; se avisa una vez cuando ya van tres.
            if (s.RetryAt != before.RetryAt && s.RetryAttempt >= 3 && (before.RetryAttempt < 3 || before.RetryAt is null))
                notices.Add(new Notice(NoticeKind.Retrying, L.T("Reintentando"), title,
                    L.T("Intento {0} de {1} · {2}", s.RetryAttempt, Math.Max(s.RetryAttempt, s.MaxRetries), s.Account.Label), s.SessionId));
        }

        foreach (var gone in previous.Values.Where(p => p.State == SessionState.Working && !_sessions.ContainsKey(p.SessionId)))
            notices.Add(new Notice(NoticeKind.Closed, L.T("Se cerró mientras trabajaba"), gone.DisplayTitle,
                $"{gone.Account.Label} · {Path.GetFileName(gone.Cwd.TrimEnd('\\', '/'))}", gone.SessionId));

        return notices;
    }

    public List<Notice> Usage(IEnumerable<Account> accounts, IReadOnlyDictionary<string, UsageSnapshot> snapshots)
    {
        var notices = new List<Notice>();
        foreach (var account in accounts)
        {
            if (!snapshots.TryGetValue(account.ConfigDir, out var snap)) continue;

            var expired = snap.SessionExpired;
            if (expired && _expired.Add(account.ConfigDir) && _usageReady)
                notices.Add(new Notice(NoticeKind.Expired, L.T("Sesión vencida"), account.Label,
                    L.T("Abra Claude Code con esta cuenta"), AccountDir: account.ConfigDir));
            if (!expired) _expired.Remove(account.ConfigDir);
            if (snap.Error is not null) continue;

            foreach (var limit in snap.Limits.Where(l => l.Kind is "session" or "weekly_all"))
            {
                var key = account.ConfigDir + "|" + limit.Kind;
                var window = limit.Kind == "session" ? L.T("Sesión de 5 h") : L.T("Semana");
                var subtitle = $"{window} · {account.Label}";
                if (_usageReady && _percents.TryGetValue(key, out var before))
                {
                    if (before >= 95 && limit.Percent < before - 20)
                        notices.Add(new Notice(NoticeKind.UsageReset, L.T("Límite reiniciado"), subtitle,
                            L.T("Ya puede volver a usarlo"), AccountDir: account.ConfigDir));
                    else if (limit.Percent >= 95 && before < 95)
                        notices.Add(new Notice(NoticeKind.UsageCritical, L.T("Uso al {0:0} %", limit.Percent), subtitle,
                            Format.Reset(limit.ResetsAt), AccountDir: account.ConfigDir));
                    else if (limit.Percent >= 80 && before < 80)
                        notices.Add(new Notice(NoticeKind.UsageHigh, L.T("Uso al {0:0} %", limit.Percent), subtitle,
                            Format.Reset(limit.ResetsAt), AccountDir: account.ConfigDir));
                }
                _percents[key] = limit.Percent;
            }
        }
        _usageReady = true;
        return notices;
    }

    /// <summary>Eventos nuevos del hook Notification de Claude Code (avisos de permisos).</summary>
    public List<Notice> HookEvents()
    {
        var notices = new List<Notice>();
        try
        {
            if (!File.Exists(EventsPath)) { _eventsOffset = Math.Max(_eventsOffset, 0); return notices; }
            using var fs = new FileStream(EventsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (_eventsOffset < 0 || _eventsOffset > fs.Length) { _eventsOffset = fs.Length; return notices; }
            if (fs.Length == _eventsOffset) return notices;
            fs.Seek(_eventsOffset, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            var text = reader.ReadToEnd();
            var end = text.LastIndexOf('\n');
            if (end < 0) return notices;
            _eventsOffset += Encoding.UTF8.GetByteCount(text[..(end + 1)]);

            foreach (var line in text[..end].Split('\n'))
            {
                if (line.Trim().Length == 0) continue;
                using var doc = JsonDocument.Parse(line);
                var r = doc.RootElement;
                // Un aviso de la propia Claupet (Post): lo que terminó en segundo plano en la Terminal.
                if (r.TryGetProperty(OwnNotice, out var own) && own.ValueKind == JsonValueKind.Object)
                {
                    var kind = Json.Str(own, "kind") == "failed" ? NoticeKind.Failed : NoticeKind.Done;
                    notices.Add(new Notice(kind, Json.Str(own, "title") ?? "", Json.Str(own, "subtitle") ?? "", Json.Str(own, "detail") ?? "", Json.Str(own, "session")));
                    continue;
                }
                var message = Json.Str(r, "message") ?? "";
                var type = Json.Str(r, "notification_type") ?? "";
                var isPermission = type.Contains("permission", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("permission", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("permiso", StringComparison.OrdinalIgnoreCase);
                if (!isPermission) continue; // «esperando su respuesta» ya lo cubren Terminó y Le pregunta

                var id = Json.Str(r, "session_id");
                var title = id is not null && _sessions?.TryGetValue(id, out var s) == true
                    ? s.DisplayTitle
                    : Path.GetFileName((Json.Str(r, "cwd") ?? "Claude Code").TrimEnd('\\', '/'));
                notices.Add(new Notice(NoticeKind.Permission, L.T("Necesita su permiso"), title, message, id));
            }
        }
        catch (Exception) { }
        return notices;
    }

    /// <summary>La clave de los avisos que deja la propia Claupet en events.jsonl (los demás son del hook).</summary>
    const string OwnNotice = "claupet_notice";

    /// <summary>
    /// Deja un aviso para la bandeja (la Console es otro proceso): lo lee con los eventos del hook y lo muestra como los
    /// demás (globo, mascota, sonido), si los avisos están encendidos. failed: terminó mal.
    /// </summary>
    public static void Post(string title, string subtitle, string detail, string? sessionId = null, bool failed = false)
    {
        try
        {
            var line = new System.Text.Json.Nodes.JsonObject();
            line[OwnNotice] = new System.Text.Json.Nodes.JsonObject
            {
                ["kind"] = failed ? "failed" : "done", ["title"] = title, ["subtitle"] = subtitle, ["detail"] = detail, ["session"] = sessionId,
            };
            var bytes = Encoding.UTF8.GetBytes(line.ToJsonString() + "\n");
            Directory.CreateDirectory(Path.GetDirectoryName(EventsPath)!);
            using var fs = new FileStream(EventsPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            fs.Write(bytes); // de una sola vez, como el hook
        }
        catch (Exception) { }
    }

    /// <summary>Lo que ejecuta Claude Code como hook: guarda el evento y termina, sin escribir nada.</summary>
    public static int RunHook()
    {
        try
        {
            var input = HookInstaller.ReadEvent(Console.OpenStandardInput());
            using var doc = JsonDocument.Parse(input);
            var line = EventLine(doc.RootElement, DateTimeOffset.Now);
            Directory.CreateDirectory(Path.GetDirectoryName(EventsPath)!);
            using var fs = new FileStream(EventsPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            fs.Write(line); // de una sola vez: varios hooks pueden escribir a la par
        }
        catch (Exception) { }
        return 0;
    }

    /// <summary>
    /// La línea que el hook agrega a events.jsonl, con su salto de línea. Con Utf8JsonWriter y no JsonSerializer: el
    /// mismo JSON, sin la reflexión que el serializador prepara la primera vez (el hook vive un solo evento, así que
    /// siempre es la primera).
    /// </summary>
    internal static byte[] EventLine(JsonElement r, DateTimeOffset at)
    {
        var line = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(line))
        {
            writer.WriteStartObject();
            writer.WriteString("at", at.ToString("O"));
            writer.WriteString("event", Json.Str(r, "hook_event_name"));
            writer.WriteString("notification_type", Json.Str(r, "notification_type"));
            writer.WriteString("message", Json.Str(r, "message"));
            writer.WriteString("session_id", Json.Str(r, "session_id"));
            writer.WriteString("cwd", Json.Str(r, "cwd"));
            writer.WriteEndObject();
        }
        line.Write("\n"u8);
        return line.WrittenSpan.ToArray();
    }

    /// <summary>Un aviso de cada tipo, para verlos sin esperar a que pasen.</summary>
    public static IEnumerable<Notice> Samples() =>
    [
        new(NoticeKind.Done, L.T("Terminó"), L.T("Monitor de uso"), L.T("2 min 25 s · 14 pasos · personal")),
        new(NoticeKind.Question, L.T("Le está preguntando"), L.T("Agregar pruebas al inicio de sesión"), L.T("principal · mi-proyecto")),
        new(NoticeKind.Permission, L.T("Necesita su permiso"), L.T("Ordenar las ramas del repositorio"), L.T("Pide permiso para usar Bash")),
        new(NoticeKind.Failed, L.T("Falló"), L.T("Resumen del informe mensual"), "API Error: Can't reach the API server — check your internet or DNS"),
        new(NoticeKind.Retrying, L.T("Reintentando"), L.T("Resumen del informe mensual"), L.T("Intento 3 de 10 · principal")),
        new(NoticeKind.Closed, L.T("Se cerró mientras trabajaba"), L.T("Corregir el cálculo de totales"), L.T("principal · mi-proyecto")),
        new(NoticeKind.UsageHigh, L.T("Uso al 82 %"), L.T("Sesión de 5 h · personal"), L.T("Reinicia en 1 h 20 min")),
        new(NoticeKind.UsageCritical, L.T("Uso al 96 %"), L.T("Semana · principal"), L.T("Reinicia el jueves, 6:00 a. m.")),
        new(NoticeKind.UsageReset, L.T("Límite reiniciado"), L.T("Sesión de 5 h · personal"), L.T("Ya puede volver a usarlo")),
        new(NoticeKind.Expired, L.T("Sesión vencida"), L.T("personal"), L.T("Abra Claude Code con esta cuenta")),
        .. AlertNotices.Samples(),
    ];
}
