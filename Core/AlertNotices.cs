namespace Claupet;

/// <summary>
/// Una alerta (Alerts) como aviso de Claupet. Lo que dice quién la manda y qué tan grave es lo pone Claupet; del agente
/// son solo el título y el mensaje.
/// </summary>
static class AlertNotices
{
    /// <summary>
    /// Anota de qué sesión y de qué agente es: con lo que se ve en Claupet Terminal (open), con su tarjeta (card) o, si no
    /// es de una sesión, con la carpeta del script.
    /// </summary>
    public static void Name(AlertEntry alert, OpenSession? open, SessionCard? card)
    {
        alert.Tab = open?.Key ?? alert.Tab;
        alert.AgentName = First(open?.AgentName, card?.Agent, alert.AgentName);
        alert.Agent = First(open?.Agent, AgentKinds.All.FirstOrDefault(k => AgentKinds.Label(k) == alert.AgentName));
        alert.SessionTitle = First(open?.Title, card?.Title, Path.GetFileName(alert.Folder.TrimEnd('\\', '/')), alert.Folder);
    }

    static string First(params string?[] names) => names.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "";

    public static Notice Of(AlertEntry alert)
    {
        var kind = alert.Level switch
        {
            AlertLevels.Urgent => NoticeKind.AlertUrgent,
            AlertLevels.Warning => NoticeKind.AlertWarning,
            _ => NoticeKind.AlertInfo,
        };
        return new Notice(kind, alert.Resolved ? L.T("Resuelta: {0}", alert.Title) : Title(kind, alert.Title),
            $"{alert.SessionTitle} · {(alert.AgentName.Length > 0 ? alert.AgentName : L.T("Un script"))}",
            (alert.Resolved && alert.Outcome is { } outcome ? outcome : alert.Message).ReplaceLineEndings(" "))
        {
            AlertId = alert.Id, AlertNews = alert.News,
            Target = (alert.Tab ?? alert.Session) is { } id && alert.Folder.Length > 0 ? new SessionTarget(id, alert.Folder, null) { OnlyOpen = true } : null,
        };
    }

    static string Title(NoticeKind kind, string title) => kind switch
    {
        NoticeKind.AlertUrgent => L.T("Urgente: {0}", title),
        NoticeKind.AlertWarning => L.T("Alerta: {0}", title),
        _ => L.T("Aviso: {0}", title),
    };

    /// <summary>Una de cada nivel, para verlas sin esperar a que pasen.</summary>
    public static IEnumerable<Notice> Samples() =>
        new[] { NoticeKind.AlertInfo, NoticeKind.AlertWarning, NoticeKind.AlertUrgent }.Select(kind =>
            new Notice(kind, Title(kind, L.T("Equipo nuevo en la red")), L.T("Vigilar la red") + " · Codex", L.T("Lleva 2 min probando puertos")));
}
