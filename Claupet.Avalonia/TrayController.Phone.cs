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
    /// <summary>Lo que cada teléfono permitió «en esta sesión» (Approvals.SameKey → su id): al quitar el teléfono, se retira.</summary>
    readonly Dictionary<string, string> _phoneAllowed = [];

    PhoneBridge PhoneBridge => _phoneBridge ??= new PhoneBridge(OnPhoneAnswered, key => ConsoleHost.CloseSession(key), order => ConsoleHost.PhoneOrder(order), OnPhoneReplied) { See = SeeAlertAsync, Themes = PhoneThemes.Handle };

    PhonePairing? _phonePairing;
    PhonePairing PhonePairing => _phonePairing ??= new PhonePairing(() => _phoneLink, OnPairingChanged, () => DateTimeOffset.Now);

    /// <summary>
    /// Esta app atiende las sesiones de su Terminal. Una copia de prueba (--preview), no: es de la app de siempre. Con --trial
    /// sí: sus datos, sus sesiones y sus tuberías van aparte.
    /// </summary>
    static bool OwnsTerminal => ConsoleLink.Trial || !Program.Args.Contains("--preview");

    /// <summary>Esta app atiende teléfonos.</summary>
    static bool PhonesHere => PhoneProgram.Included && OwnsTerminal;

    /// <summary>claupet-link debe correr: hay teléfonos vinculados, se está vinculando uno o falta terminar de quitarlo.</summary>
    bool PhoneOn => PhonesHere && _consoleOpen && (_settings.Phones || PhonePairing.Active || PhonePairing.Unsaved is not null);

    /// <summary>Hay teléfonos vinculados y se los está atendiendo.</summary>
    bool HasPhones => _phoneLink is not null && _settings.Phones;

    bool IConsoleApp.Phone => PhoneOn && _settings.Phones;

    /// <summary>Cambió la vinculación o la lista: claupet-link corre mientras haga falta, y se ve en Ajustes.</summary>
    void OnPairingChanged()
    {
        if (PhonePairing.Phones is { } phones && _settings.Phones != phones.Count > 0)
        {
            _settings.Phones = phones.Count > 0;
            SettingsStore.Save(_settings);
            UpdateApprovals();
        }
        UpdatePhone();
        PushSettings();
    }

    /// <summary>Una acción de Ajustes › Teléfonos.</summary>
    void OnPhoneSetting(string action) => _ = action switch
    {
        SettingsPages.PhoneShowKey => PhonePairing.ShowAsync(),
        SettingsPages.PhoneHideKey => PhonePairing.HideAsync(),
        SettingsPages.PhoneAcceptKey => PhonePairing.AcceptAsync(),
        SettingsPages.PhoneRejectKey => PhonePairing.RejectAsync(),
        _ when action.StartsWith(SettingsPages.PhoneRemoveKey, StringComparison.Ordinal) => PhonePairing.RemoveAsync(action[SettingsPages.PhoneRemoveKey.Length..]),
        _ => Task.CompletedTask,
    };

    void IConsoleApp.ConsoleChanged(bool open)
    {
        _consoleOpen = open;
        _phoneRetry = PhoneRetry;
        if (!open)
        {
            PhoneBridge.SetSessions([]);
            PhoneBridge.SetSheets(null, null);
            PhonePairing.Reset();
        }
        UpdatePhone();
    }

    void IConsoleApp.PhoneSessions(IReadOnlyList<OpenSession> sessions, JsonObject? start, JsonObject? choices)
    {
        PhoneBridge.SetSessions(sessions, start, choices);
        PublishPhone();
    }

    void IConsoleApp.PhoneClosed(string key) => PhoneBridge.Closed(key);

    void IConsoleApp.PhoneOrdered(int token, string reply) => PhoneBridge.Ordered(token, reply);

    void IConsoleApp.PhoneTalk(string key, JsonObject talk)
    {
        if (_phoneLink is { } link && _settings.Phones) _ = SendAsync(link.PublishTalkAsync(key, talk));
    }

    void IConsoleApp.PhoneSheets(JsonArray plans, JsonArray canvases)
    {
        PhoneBridge.SetSheets(plans, canvases);
        PublishPhone();
    }

    void IConsoleApp.PhoneSheet(string kind, string id, JsonObject sheet)
    {
        if (_phoneLink is { } link && _settings.Phones) _ = SendAsync(link.PublishSheetAsync(kind, id, sheet));
    }

    /// <summary>Arranca o detiene claupet-link según haga falta.</summary>
    void UpdatePhone()
    {
        if (PhoneOn == _phoneLink is not null) return;
        if (_phoneLink is { } old)
        {
            ForgetPhone();
            _ = old.DisposeAsync().AsTask();
        }
        else
        {
            try
            {
                var link = PhoneLink.Start(PhoneProgram.Install(), (phone, request, files) => Dispatcher.UIThread.InvokeAsync(() => PhoneBridge.Handle(phone, request, files)));
                link.Stopped += reason => Dispatcher.UIThread.Post(() => OnPhoneStopped(link, reason));
                link.PhonesChanged += () => Dispatcher.UIThread.Post(() => _ = PhonesChangedAsync(link));
                link.Candidate += candidate => Dispatcher.UIThread.Post(() => PhonePairing.Arrived(candidate));
                link.CodeDigits += (code, digits) => Dispatcher.UIThread.Post(() => PhonePairing.Typed(code, digits));
                link.Watched += sessions => Dispatcher.UIThread.Post(() => { if (_phoneLink == link) ConsoleHost.WatchSessions(sessions); });
                link.SheetsWatched += (kind, ids) => Dispatcher.UIThread.Post(() => { if (_phoneLink == link) ConsoleHost.WatchSheets(kind, ids); });
                link.GalleryWatched += watched => Dispatcher.UIThread.Post(() => { if (_phoneLink == link) WatchGallery(watched); });
                link.MakerWatched += watched => Dispatcher.UIThread.Post(() => { if (_phoneLink == link) WatchMaker(watched); });
                link.CodeGone += code => Dispatcher.UIThread.Post(() => PhonePairing.Gone(code));
                _phoneLink = link;
                PublishPhone();
                if (_settings.Phones) _ = TellPhonesAsync(link);
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                ErrorLog.Write(ex);
            }
        }
        UpdateApprovals();
    }

    /// <summary>Al arrancar, la Console sabe cuáles siguen vinculados: los permisos que puso uno que ya no está no vuelven.</summary>
    async Task TellPhonesAsync(PhoneLink link)
    {
        if (await PhonePairing.RefreshAsync() && _phoneLink == link) ConsoleHost.PhonesLeft([.. PhonePairing.Phones!.Select(p => p.Id)]);
    }

    /// <summary>Sin claupet-link nadie mira nada: la Console deja de contar lo que se dice en sus sesiones, y los planes y canvas enteros.</summary>
    void ForgetPhone()
    {
        _phoneLink = null;
        _phoneState = null;
        WatchGallery(false);
        WatchMaker(false);
        ConsoleHost.WatchSessions([]);
        ConsoleHost.WatchSheets(PhoneSheet.Plan, []);
        ConsoleHost.WatchSheets(PhoneSheet.Canvas, []);
    }

    void OnPhoneStopped(PhoneLink link, string reason)
    {
        if (_phoneLink != link) return;
        ErrorLog.Write(new InvalidOperationException("claupet-link: " + reason));
        ForgetPhone();
        _ = link.DisposeAsync().AsTask();
        PhonePairing.Lost();
        UpdateApprovals();
        DispatcherTimer.RunOnce(UpdatePhone, _phoneRetry);
        _phoneRetry = _phoneRetry * 2 < PhoneRetryMax ? _phoneRetry * 2 : PhoneRetryMax;
    }

    /// <summary>Lo que ven los teléfonos, si cambió.</summary>
    void PublishPhone()
    {
        if (_phoneLink is not { } link || !_settings.Phones) return;
        PhoneBridge.SetPending(_pendingApprovals?.Items ?? []);
        PhoneBridge.SetUsage(PhoneUsage.Of(_settings.Accounts, _snapshots, _agents, DateTimeOffset.Now));
        var state = PhoneBridge.State();
        if (state.ToJsonString() is var text && text == _phoneState) return;
        _phoneState = text;
        _ = SendAsync(link.PublishAsync(state));
    }

    static async Task SendAsync(Task sending)
    {
        try { await sending; }
        catch (Exception ex) when (ex is JsonRpcException or OperationCanceledException) { ErrorLog.Write(ex); }
    }

    /// <summary>Un teléfono contestó un permiso: lo mismo que contestarlo en la isla.</summary>
    void OnPhoneAnswered(PendingApproval item, PhoneChoice choice, string? reason, string phone)
    {
        if (choice == PhoneChoice.AllowInSession) _phoneAllowed[Approvals.SameKey(item.Request)] = phone;
        _pendingApprovals?.Answer(item, choice == PhoneChoice.Deny ? Approvals.Deny(reason) : Approvals.Allow(choice == PhoneChoice.AllowInSession));
        _toasts.Answered(item.Request);
    }

    /// <summary>Una pregunta ya se contestó en su bloque: se quita de la isla sin decir nada a quien la hizo, que ya lo sabe.</summary>
    void OnPhoneReplied(PendingApproval item)
    {
        _pendingApprovals?.Answer(item, null);
        _toasts.Answered(item.Request);
    }

    /// <summary>
    /// Cambió la lista: lo que permitió «en esta sesión» un teléfono que ya no está vuelve a preguntarse, y los permisos que
    /// le puso a una sesión vuelven a los de antes.
    /// </summary>
    async Task PhonesChangedAsync(PhoneLink link)
    {
        var read = await PhonePairing.RefreshAsync();
        if (_phoneLink == link) PublishPhone(); // el primero que se vincula no ha recibido nada
        // Sin saber cuáles quedan, se vuelve a preguntar por todos.
        var left = read ? PhonePairing.Phones!.Select(p => p.Id).ToHashSet() : [];
        foreach (var key in _phoneAllowed.Where(a => !left.Contains(a.Value)).Select(a => a.Key).ToList())
            _phoneAllowed.Remove(key);
        ConsoleHost.PhonesLeft([.. left]);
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
