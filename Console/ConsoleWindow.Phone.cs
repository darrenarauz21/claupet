namespace Claupet;

/// <summary>Le cuenta a la bandeja qué sesiones hay abiertas, si hay teléfonos que atender, y abre o cierra la que pida uno.</summary>
sealed partial class ConsoleWindow
{
    bool _phone;
    IReadOnlyList<OpenSession>? _phoneSent;
    System.Text.Json.Nodes.JsonObject? _phoneStart;

    /// <summary>Con cada estado de la bandeja: si hay teléfonos, la lista va entera (la bandeja puede ser otra).</summary>
    void SetPhone(bool on)
    {
        if (!on) LeaveBackground(); // no hay para quién seguir abierta
        if (on == _phone && (!on || _phoneSent is not null)) return;
        _phone = on;
        _phoneSent = null;
        SendSessions();
        ReadPhoneStart();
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
        if (_phoneSent is { } sent && sent.SequenceEqual(sessions) && _phoneStart == _terminal.PhoneStart) return;
        (_phoneSent, _phoneStart) = (sessions, _terminal.PhoneStart);
        _client.Send(new ConsoleMessage { Type = ConsoleLink.PhoneSessions, Sessions = sessions, Start = _phoneStart });
    }

    /// <summary>La lista sin ella va primero: cuando el teléfono oye que se cerró, ya no la ve.</summary>
    void CloseFromPhone(string key)
    {
        _terminal.CloseFromPhone(key);
        SendSessions();
        _client.Send(new ConsoleMessage { Type = ConsoleLink.PhoneClosed, Key = key });
    }
}
