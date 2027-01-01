namespace Claupet;

/// <summary>
/// Las alertas que mandan los agentes (alert_send) y los scripts (cpt alert): esta app es la que las avisa, también las que
/// llegaron con ella cerrada, y la que las pasa a los teléfonos. Solo se muestran: tocar una lleva a su sesión.
/// </summary>
sealed partial class TrayController
{
    DateTime _alertsAt;
    bool _takingAlerts;

    void StartAlerts()
    {
        if (!OwnsTerminal) return;
        _sessionTimer.Tick += (_, _) => _ = TakeAlertsAsync();
        _toasts.CloseClicked += notice => _ = SeeAlertAsync(notice);
        _ = TakeAlertsAsync();
    }

    /// <summary>Si el archivo cambió: avisa las nuevas y pone al día las que están a la vista.</summary>
    async Task TakeAlertsAsync()
    {
        // La hora, antes de leer: lo que llegue mientras tanto se mira en la próxima vuelta.
        var at = File.GetLastWriteTimeUtc(Alerts.DefaultFile);
        if (_takingAlerts || at == _alertsAt) return;
        _takingAlerts = true;
        try
        {
            var open = PhoneBridge.Sessions;
            var (keep, days) = (_settings.AlertsKept, _settings.AlertDays);
            var (all, fresh) = await Task.Run(() => Alerts.Take(
                a => AlertNotices.Name(a, open.FirstOrDefault(s => s.Canvas is not null && s.Canvas == a.Session), a.Session is { } key ? SessionShare.Read(key) : null),
                keep, days, DateTimeOffset.Now));
            var first = _alertsAt == default;
            _alertsAt = at;
            PhoneBridge.SetAlerts(all);
            PublishPhone();
            _toasts.Alerts([.. all.Where(a => !a.Seen).Select(AlertNotices.Of)]);
            if (!_settings.Notifications) return;
            // Al abrir Claupet, las urgentes que nadie vio vuelven a la pantalla, sin repetir el sonido.
            if (first)
                foreach (var alert in all.Where(a => a is { Level: AlertLevels.Urgent, Seen: false, Resolved: false }).Except(fresh).Reverse()) _toasts.Show(AlertNotices.Of(alert), _theme);
            foreach (var alert in fresh) ShowNotice(AlertNotices.Of(alert));
        }
        catch (Exception ex) when (ex is CanvasException or IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
        finally { _takingAlerts = false; }
    }

    /// <summary>La persona tocó la alerta o la cerró.</summary>
    async Task SeeAlertAsync(Notice notice)
    {
        if (notice.AlertId is not { } id) return;
        try { await SeeAlertAsync(id, notice.AlertNews); }
        catch (Exception ex) when (ex is CanvasException or IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
    }

    /// <summary>La vio, aquí o en un teléfono.</summary>
    async Task<bool> SeeAlertAsync(string id, int news)
    {
        var seen = await Task.Run(() => Alerts.See(id, news));
        if (seen) await TakeAlertsAsync();
        return seen;
    }
}
