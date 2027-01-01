namespace Claupet;

/// <summary>
/// Le cuenta a la bandeja qué sesiones, planes y canvas hay, si hay teléfonos que atender, y hace lo que pida uno.
/// </summary>
sealed partial class ConsoleWindow
{
    bool _phone;
    IReadOnlyList<OpenSession>? _phoneSent;
    System.Text.Json.Nodes.JsonObject? _phoneStart, _phoneChoices;
    /// <summary>Los planes y los canvas, para los teléfonos.</summary>
    readonly PhoneSheets _sheets;

    PhoneSheets CreateSheets()
    {
        var sheets = new PhoneSheets(_projects.Index, _projects.Activity, _canvas.Store, _terminal.PhoneScope);
        sheets.Listed += (plans, canvases) => _client.Send(new ConsoleMessage { Type = ConsoleLink.PhoneSheets, Plans = plans, Canvases = canvases });
        sheets.Shown += (kind, id, sheet) => _client.Send(new ConsoleMessage { Type = ConsoleLink.PhoneSheet, Key = id, Value = kind, Sheet = sheet });
        sheets.PlanMoved += _projects.PlanChanged;
        _canvas.DiskChanged += sheets.CanvasChanged;
        _terminal.TabsChanged += sheets.Refresh;
        return sheets;
    }

    /// <summary>Con cada estado de la bandeja: si hay teléfonos, la lista va entera (la bandeja puede ser otra).</summary>
    void SetPhone(bool on)
    {
        if (!on) LeaveBackground(); // no hay para quién seguir abierta
        if (on == _phone && (!on || _phoneSent is not null)) return;
        _phone = on;
        _phoneSent = null;
        SendSessions();
        ReadPhoneStart();
        if (on) _sheets.Start();
        else _sheets.Stop();
    }

    /// <summary>Con qué se abre otra desde el teléfono: al vincular, al cambiar las pestañas y cuando alguien entra o sale de una allá.</summary>
    void ReadPhoneStart()
    {
        if (_phone) _terminal.ReadPhoneStart();
    }

    void SendSessions()
    {
        if (!_phone || !_connected) return;
        var sessions = _terminal.PhoneSessions();
        if (_phoneSent is { } sent && sent.SequenceEqual(sessions) && _phoneStart == _terminal.PhoneStart && _phoneChoices == _terminal.PhoneChoices) return;
        if (_phoneStart != _terminal.PhoneStart) _sheets.Refresh(); // los proyectos pueden llamarse de otra forma
        (_phoneSent, _phoneStart, _phoneChoices) = (sessions, _terminal.PhoneStart, _terminal.PhoneChoices);
        _client.Send(new ConsoleMessage { Type = ConsoleLink.PhoneSessions, Sessions = sessions, Start = _phoneStart, Choices = _phoneChoices });
    }

    /// <summary>
    /// Lo de un plan o un canvas, y lo que trae archivos, espera al disco; los permisos, a que el agente los cambie. Lo demás
    /// de una sesión se hace al momento.
    /// </summary>
    async Task FromPhoneAsync(PhoneOrder order)
    {
        var reply = await (order is not { Move: null, Comment: null } ? _sheets.DoAsync(order)
            : order.Files is null ? _terminal.FromPhoneAsync(order)
            : WithFilesAsync(order));
        _client.Send(new ConsoleMessage { Type = ConsoleLink.PhoneOrdered, Token = order.Token, Value = reply });
    }

    async Task<string> WithFilesAsync(PhoneOrder order)
    {
        try { return _terminal.FromPhone(order, await PhoneFiles.LoadAsync(order.Files)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
            return PhoneReply.Failed;
        }
    }

    /// <summary>La lista sin ella va primero: cuando el teléfono oye que se cerró, ya no la ve.</summary>
    void CloseFromPhone(string key)
    {
        _terminal.CloseFromPhone(key);
        SendSessions();
        _client.Send(new ConsoleMessage { Type = ConsoleLink.PhoneClosed, Key = key });
    }
}
