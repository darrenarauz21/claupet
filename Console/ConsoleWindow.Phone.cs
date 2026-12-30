namespace Claupet;

/// <summary>Le cuenta a la bandeja qué sesiones hay abiertas, si hay teléfonos que atender, y cierra la que pida uno.</summary>
sealed partial class ConsoleWindow
{
    bool _phone;
    IReadOnlyList<OpenSession>? _phoneSent;

    /// <summary>Con cada estado de la bandeja: si hay teléfonos, la lista va entera (la bandeja puede ser otra).</summary>
    void SetPhone(bool on)
    {
        if (on == _phone && (!on || _phoneSent is not null)) return;
        _phone = on;
        _phoneSent = null;
        SendSessions();
        if (!on) LeaveBackground(); // ya no hay para quién seguir abierta
    }

    void SendSessions()
    {
        if (!_phone || !_connected) return;
        var sessions = _terminal.PhoneSessions();
        if (_phoneSent is { } sent && sent.SequenceEqual(sessions)) return;
        _phoneSent = sessions;
        _client.Send(new ConsoleMessage { Type = ConsoleLink.PhoneSessions, Sessions = sessions });
    }

    /// <summary>La lista sin ella va primero: cuando el teléfono oye que se cerró, ya no la ve.</summary>
    void CloseFromPhone(string key)
    {
        _terminal.CloseFromPhone(key);
        SendSessions();
        _client.Send(new ConsoleMessage { Type = ConsoleLink.PhoneClosed, Key = key });
    }
}
