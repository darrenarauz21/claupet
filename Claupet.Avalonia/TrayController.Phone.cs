using System.Text.Json.Nodes;
using Avalonia.Threading;

namespace Claupet;

/// <summary>
/// Los teléfonos vinculados: con Claupet Console abierta (a la vista o en segundo plano), claupet-link corre y ven sus
/// sesiones y sus permisos. Al cerrarla se detiene, y los teléfonos saben que Claupet se cerró.
/// </summary>
sealed partial class TrayController
{
    /// <summary>Lo que se espera antes de volver a arrancar claupet-link si se cayó: el doble cada vez, hasta el máximo.</summary>
    static readonly TimeSpan PhoneRetry = TimeSpan.FromSeconds(5), PhoneRetryMax = TimeSpan.FromMinutes(5);

    PhoneLink? _phoneLink;
    PhoneBridge? _phoneBridge;
    bool _consoleOpen;
    TimeSpan _phoneRetry = PhoneRetry;
    string? _phoneState;
    /// <summary>Lo que cada teléfono permitió «en esta sesión» (AlwaysKey → su id): al quitar el teléfono, se retira.</summary>
    readonly Dictionary<string, string> _phoneAllowed = [];

    PhoneBridge PhoneBridge => _phoneBridge ??= new PhoneBridge(OnPhoneAnswered, key => ConsoleHost.CloseSession(key));

    /// <summary>Una copia de prueba (--preview) no atiende teléfonos: los atiende la app de siempre.</summary>
    bool PhoneOn => _settings.Phones && _consoleOpen && PhoneLink.Program is not null && !Program.Args.Contains("--preview");

    bool IConsoleApp.Phone => PhoneOn;

    void IConsoleApp.ConsoleChanged(bool open)
    {
        _consoleOpen = open;
        _phoneRetry = PhoneRetry;
        if (!open) PhoneBridge.SetSessions([]);
        UpdatePhone();
    }

    void IConsoleApp.PhoneSessions(IReadOnlyList<OpenSession> sessions)
    {
        PhoneBridge.SetSessions(sessions);
        PublishPhone();
    }

    void IConsoleApp.PhoneClosed(string key) => PhoneBridge.Closed(key);

    /// <summary>Arranca o detiene claupet-link según haga falta.</summary>
    void UpdatePhone()
    {
        if (PhoneOn == _phoneLink is not null) return;
        if (_phoneLink is { } old)
        {
            _phoneLink = null;
            _phoneState = null;
            _ = old.DisposeAsync().AsTask();
        }
        else
        {
            try
            {
                var link = PhoneLink.Start(PhoneLink.Program!, (phone, request) => Dispatcher.UIThread.InvokeAsync(() => PhoneBridge.Handle(phone, request)));
                link.Stopped += reason => Dispatcher.UIThread.Post(() => OnPhoneStopped(link, reason));
                link.PhonesChanged += () => Dispatcher.UIThread.Post(() => _ = ForgetPhonesAsync(link));
                _phoneLink = link;
                PublishPhone();
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                ErrorLog.Write(ex);
            }
        }
        UpdateApprovals();
    }

    void OnPhoneStopped(PhoneLink link, string reason)
    {
        if (_phoneLink != link) return;
        ErrorLog.Write(new InvalidOperationException("claupet-link: " + reason));
        _phoneLink = null;
        _phoneState = null;
        _ = link.DisposeAsync().AsTask();
        UpdateApprovals();
        DispatcherTimer.RunOnce(UpdatePhone, _phoneRetry);
        _phoneRetry = _phoneRetry * 2 < PhoneRetryMax ? _phoneRetry * 2 : PhoneRetryMax;
    }

    /// <summary>Lo que ven los teléfonos, si cambió.</summary>
    void PublishPhone()
    {
        if (_phoneLink is not { } link) return;
        PhoneBridge.SetPending(_pendingApprovals?.Items ?? []);
        var state = PhoneBridge.State();
        if (state.ToJsonString() is var text && text == _phoneState) return;
        _phoneState = text;
        _ = PublishAsync(link, state);
    }

    static async Task PublishAsync(PhoneLink link, JsonObject state)
    {
        try { await link.PublishAsync(state); }
        catch (Exception ex) when (ex is JsonRpcException or OperationCanceledException) { ErrorLog.Write(ex); }
    }

    /// <summary>Un teléfono contestó un permiso: lo mismo que contestarlo en la isla.</summary>
    void OnPhoneAnswered(PendingApproval item, PhoneChoice choice, string? reason, string phone)
    {
        if (choice == PhoneChoice.AllowInSession && _alwaysAllow.Add(AlwaysKey(item.Request))) _phoneAllowed[AlwaysKey(item.Request)] = phone;
        _pendingApprovals?.Answer(item, choice == PhoneChoice.Deny ? Approvals.Deny(reason) : Approvals.Allow());
        _toasts.Answered(item.Request);
    }

    /// <summary>Cambió la lista de teléfonos: lo que permitió «en esta sesión» uno que ya no está vuelve a preguntarse.</summary>
    async Task ForgetPhonesAsync(PhoneLink link)
    {
        if (_phoneAllowed.Count == 0) return;
        HashSet<string> left;
        try { left = [.. (await link.PhonesAsync()).Select(p => p.Id)]; }
        catch (JsonRpcException ex)
        {
            ErrorLog.Write(ex);
            left = []; // sin saber cuáles quedan, se vuelve a preguntar por todos
        }
        foreach (var key in _phoneAllowed.Where(a => !left.Contains(a.Value)).Select(a => a.Key).ToList())
        {
            _phoneAllowed.Remove(key);
            _alwaysAllow.Remove(key);
        }
    }

    void StopPhone()
    {
        _consoleOpen = false;
        if (_phoneLink is not { } link) return;
        _phoneLink = null;
        // Un momento para que los teléfonos oigan que Claupet se cierra.
        try { Task.Run(() => link.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException ex) { ErrorLog.Write(ex); }
    }
}
