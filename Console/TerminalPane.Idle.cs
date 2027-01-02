namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// Las sesiones quietas y el límite de uso (Ajustes › Terminal). Una pestaña de agente que terminó su turno, no se ve
/// y nadie tocó en un rato se pausa sola: su proceso se cierra (cada agente abierto ocupa memoria) y queda como las
/// que vuelven al abrir la Console. Al volver a verla, o si le llega un mensaje de otra sesión, se retoma su conversación,
/// con lo escrito en su caja. Y si un turno se cortó por el límite de uso de la cuenta y se sabe cuándo se reinicia, a esa
/// hora se le pide que siga, salvo que la persona le escriba antes, tenga algo escrito sin enviar o lo cancele en la
/// franja de arriba de la caja.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>El reloj de las pausas y del límite, de cada Terminal (las pruebas ponen otro).</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    /// <summary>Cada cuánto se mira si hay que pausar alguna pestaña o pedirle que siga.</summary>
    static readonly TimeSpan IdleCheckEvery = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Los puertos de las páginas locales abiertas en el Navegador (ConsoleWindow lo conecta con BrowserPanel.LocalPorts; la
    /// Terminal no depende de su vista). Sin Navegador, ninguno.
    /// </summary>
    internal Func<IReadOnlyCollection<int>>? OpenLocalPorts { get; set; }

    /// <summary>
    /// De los procesos de esas sesiones, los que sirven alguna página de esos puertos (LocalServers.Serving, que lee el
    /// sistema; las pruebas ponen otro).
    /// </summary>
    internal Func<IReadOnlyList<int>, IReadOnlyCollection<int>, IReadOnlySet<int>> Serving { get; set; } = LocalServers.Serving;

    /// <summary>De esas sesiones, las que tienen abierto algún proceso que lanzó su agente (ProcessTree.StillRunning; las pruebas ponen otro).</summary>
    internal Func<IReadOnlyList<(int Pid, DateTimeOffset Since)>, IReadOnlySet<int>> StillRunning { get; set; } = ProcessTree.StillRunning;

    /// <summary>Hay una consulta de quién escucha en curso: no se empieza otra hasta que termine.</summary>
    bool _checkingPorts;

    DispatcherTimer? _idleTimer;
    /// <summary>La ventana en que está la Terminal: si se minimiza u oculta, la pestaña elegida tampoco se ve.</summary>
    Window? _idleWindow;
    readonly Border _limitBar = new() { IsVisible = false, Margin = new Thickness(12, 0, 12, 6) };

    /// <summary>Para las pruebas: los ajustes de la Terminal sin leer ni guardar terminal.json.</summary>
    internal void UseLook(TerminalLook look)
    {
        _look = look;
        ApplyLook();
    }

    /// <summary>Empieza a mirar las pestañas quietas y las que esperan el reinicio del límite (una vez).</summary>
    void WatchIdle()
    {
        if (_idleTimer is not null) return;
        _idleTimer = new DispatcherTimer { Interval = IdleCheckEvery };
        _idleTimer.Tick += (_, _) => CheckIdle();
        _idleTimer.Start();
    }

    /// <summary>Al cerrar la Console: el reloj se detiene y se deja de mirar la ventana.</summary>
    void StopIdle()
    {
        _idleTimer?.Stop();
        _idleTimer = null;
        if (_idleWindow is { } window) window.PropertyChanged -= OnIdleWindowChanged;
        _idleWindow = null;
    }

    /// <summary>
    /// La Terminal se ve: está en una ventana visible y no minimizada. En otra sección de la Console no está en la ventana
    /// (ConsoleWindow cambia su contenido), así que tampoco se ve.
    /// </summary>
    bool OnScreen => TopLevel.GetTopLevel(this) is Window { IsVisible: true } window && window.WindowState != WindowState.Minimized;

    /// <summary>La pestaña se ve: es la elegida y la Terminal está a la vista.</summary>
    bool Shows(Tab tab) => tab == _current && !_creating && OnScreen;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is Window window && window != _idleWindow)
        {
            if (_idleWindow is { } old) old.PropertyChanged -= OnIdleWindowChanged;
            _idleWindow = window;
            window.PropertyChanged += OnIdleWindowChanged;
        }
        // Se volvió a la Terminal desde otra sección: la pestaña elegida se ve otra vez.
        WakeShown();
    }

    void OnIdleWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty || e.Property == IsVisibleProperty) WakeShown();
    }

    /// <summary>La pestaña elegida volvió a verse (la ventana se restauró o se volvió a la Terminal): si se pausó sola, se retoma.</summary>
    void WakeShown()
    {
        if (_current is not { Shell: null } tab || !Shows(tab)) return;
        tab.QuietSince = Clock();
        Wake(tab);
    }

    /// <summary>
    /// Una vuelta: la pestaña que se ve sigue «mirada»; a la que le toca seguir después del límite se le pide; y la que lleva
    /// quieta el tiempo elegido se pausa, salvo que sirva una página abierta en el Navegador (PauseUnlessServing).
    /// </summary>
    internal void CheckIdle()
    {
        var now = Clock();
        if (_current is { Shell: null } shown && Shows(shown)) shown.QuietSince = now;
        var due = new List<Tab>();
        foreach (var tab in _tabs.Where(t => t.Shell is null).ToList())
        {
            // Mientras algo suyo corre aparte no está quieta: al terminar, el agente todavía tiene que leer cómo salió.
            if (tab.Agent.Driver.LeftRunning) tab.QuietSince = now;
            TellTasks(tab); // una que calló demasiado tiempo deja de contar sin que llegue nada
            // Mientras espera el reinicio del límite también se puede pausar: a la hora de seguir, se retoma primero.
            if (tab.ContinueAt is { } at && now >= at) ContinueAfterLimit(tab);
            else if (DueNow(tab, now)) due.Add(tab);
        }
        if (due.Count > 0) PauseUnlessServing(due);
    }

    /// <summary>La opción está encendida y la pestaña ya se puede pausar (SessionHibernation.Due).</summary>
    bool DueNow(Tab tab, DateTimeOffset now) =>
        _look.HibernateIdle && SessionHibernation.Due(IdleOf(tab), now, TimeSpan.FromMinutes(SessionHibernation.Clamp(_look.HibernateMinutes)));

    /// <summary>
    /// Pausa las que tocan, salvo las que sirven una página local abierta en el Navegador (al cerrar su proceso se cerraría
    /// el servidor que dejaron corriendo) y las de otros agentes que dejaron corriendo un proceso: Claude Code avisa de los
    /// suyos, ellos no siempre. Quién escucha en esos puertos solo se lee si hay alguna página local abierta, y
    /// fuera del hilo de la vista (en macOS son dos comandos); al terminar se vuelve a mirar cada pestaña, que pudo cambiar.
    /// </summary>
    void PauseUnlessServing(List<Tab> due)
    {
        var ports = OpenLocalPorts?.Invoke() ?? [];
        var launched = due.Where(t => t.Agent.Options.Kind != AgentKinds.Claude && t.Agent.ProcessId is not null && t.Agent.CommandsSince is not null)
            .Select(t => (t.Agent.ProcessId!.Value, t.Agent.CommandsSince!.Value)).ToList();
        if (ports.Count == 0 && launched.Count == 0)
        {
            foreach (var tab in due) Hibernate(tab);
            return;
        }
        // Solo se pausa una sesión con su proceso abierto (Due pide que corra).
        var sessions = due.Where(t => t.Agent.ProcessId is not null).Select(t => (Tab: t, Pid: t.Agent.ProcessId!.Value)).ToList();
        if (sessions.Count == 0 || _checkingPorts) return;
        _checkingPorts = true;
        var roots = sessions.Select(s => s.Pid).ToList();
        var (serving, running) = (Serving, StillRunning);
        _ = Task.Run(() =>
        {
            var busy = running(launched);
            return (Busy: busy, Kept: ports.Count == 0 ? busy : busy.Concat(serving(roots, ports)).ToHashSet());
        }).ContinueWith(check => Dispatcher.UIThread.Post(() =>
        {
            _checkingPorts = false;
            // Si no se pudo saber, esta vez no se pausa ninguna: se vuelve a mirar en la próxima vuelta.
            if (!check.IsCompletedSuccessfully) return;
            var now = Clock();
            foreach (var (tab, pid) in sessions)
                if (check.Result.Busy.Contains(pid)) tab.QuietSince = now; // como LeftRunning: cuenta desde que termine
                else if (!check.Result.Kept.Contains(pid) && _tabs.Contains(tab) && tab.Agent.ProcessId == pid && DueNow(tab, now)) Hibernate(tab);
        }), TaskScheduler.Default);
    }

    /// <summary>Lo que se mira de una pestaña para pausarla sola.</summary>
    internal IdleTab IdleOf(Tab tab)
    {
        var agent = tab.Agent;
        var t = agent.Transcript;
        return new IdleTab(
            Resumable: CanResume(tab) && agent.Driver.TellsBackground,
            Running: agent.Running,
            Busy: t.Busy,
            AwaitingAnswer: Waiting(t),
            Visible: Shows(tab),
            BackgroundTasks: t.BackgroundTasks,
            SpecialistsRunning: _runs.Values.Any(r => r.From == agent.Driver.CanvasKey && !RunStates.Finished(r.State)),
            MessagesWaiting: tab.Waiting.Count > 0,
            QuietSince: tab.QuietSince)
        {
            Scheduled = SessionHibernation.Scheduled(t.Blocks),
            TrackedTasks = t.TrackedTasks(Clock()),
            LeftRunning = agent.Driver.LeftRunning,
        };
    }

    /// <summary>Se puede retomar después: su conversación está guardada.</summary>
    static bool CanResume(Tab tab)
    {
        var o = tab.Agent.Options;
        if (o.Kind != AgentKinds.Claude) return tab.Agent.Driver.Resumable && tab.Agent.Transcript.Blocks.Any(b => b.Kind == AgentBlockKind.Ask);
        if (tab.Agent.Transcript.SessionId is not { } id || !Guid.TryParse(id, out _)) return false;
        try { return File.Exists(Path.Combine(ClaudeHistory.ProjectDir(o.ConfigDir ?? global::Claupet.Account.DefaultDir, o.Folder), id + ".jsonl")); }
        catch (Exception) { return false; }
    }

    /// <summary>La pausa: cierra el agente y deja la pestaña en pausa, para retomarla al volver.</summary>
    void Hibernate(Tab tab)
    {
        var minutes = SessionHibernation.Clamp(_look.HibernateMinutes);
        if (tab.Agent.Hibernate(tab.FollowsSession, L.T("Se pausó tras {0} sin uso, para liberar memoria. Se retoma al volver a esta pestaña.", IdleLabel(minutes))))
            tab.Hibernated = true;
    }

    /// <summary>Retoma una pestaña que se pausó sola (al volver a verla, si le llega un mensaje o si le toca seguir después del límite).</summary>
    void Wake(Tab tab)
    {
        if (!tab.Hibernated) return;
        if (!tab.Agent.Paused)
        {
            tab.Hibernated = false;
            return;
        }
        tab.QuietSince = Clock();
        ResumePaused(tab);
    }

    /// <summary>
    /// Al cerrar un turno: si se cortó por el límite de uso y se sabe cuándo se reinicia (menos de 24 horas), se programa
    /// el pedido de seguir; si no, se olvida lo que hubiera.
    /// </summary>
    internal void ScheduleContinue(Tab tab)
    {
        var t = tab.Agent.Transcript;
        tab.ContinueAt = _look.ContinueAfterLimit && t.LimitHit ? LimitResume.When(t.LimitResetsAt, Clock()) : null;
        tab.ContinueSkipped = false;
        if (tab == _current) DrawLimit();
    }

    /// <summary>La persona escribió o lo canceló: ya no se le pide que siga (y se quita el aviso de que no se pidió).</summary>
    internal void CancelContinue(Tab tab)
    {
        if (tab.ContinueAt is null && !tab.ContinueSkipped) return;
        tab.ContinueAt = null;
        tab.ContinueSkipped = false;
        if (tab == _current) DrawLimit();
    }

    /// <summary>Lo escrito sin enviar en la caja de la pestaña: la caja, si es la elegida; si no, lo que quedó guardado de ella.</summary>
    string DraftOf(Tab tab) => tab == _current && !_creating ? _input.Text ?? "" : tab.Draft;

    /// <summary>
    /// Le toca seguir. Si la persona tiene algo escrito sin enviar, no se le pide (se mandaría en medio de lo que escribe):
    /// la franja lo dice. Si no, y si se pausó sola, primero se retoma; si sigue abierta y quieta (y la opción sigue
    /// encendida), se le manda el pedido. Si la persona ya le escribió, no llega aquí (CancelContinue).
    /// </summary>
    void ContinueAfterLimit(Tab tab)
    {
        tab.ContinueAt = null;
        if (_look.ContinueAfterLimit && _tabs.Contains(tab))
        {
            if (!string.IsNullOrWhiteSpace(DraftOf(tab))) tab.ContinueSkipped = true;
            else
            {
                Wake(tab);
                if (tab.Agent.Running && !tab.Agent.Transcript.Busy) tab.Agent.Send(LimitResume.Prompt);
            }
        }
        if (tab == _current) DrawLimit();
    }

    /// <summary>
    /// La franja de arriba de la caja: cuándo se le pedirá que siga, con Cancelar; o, si a esa hora había algo escrito sin
    /// enviar, que no se le pidió, con × para quitarla.
    /// </summary>
    void DrawLimit()
    {
        if (_creating || _current is not { Shell: null } tab || (tab.ContinueAt is null && !tab.ContinueSkipped))
        {
            _limitBar.IsVisible = false;
            return;
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        TextBlock text;
        Control button;
        if (tab.ContinueAt is { } at)
        {
            var resets = (tab.Agent.Transcript.LimitResetsAt ?? at).LocalDateTime;
            text = Ui.Text(L.T("Se cortó por el límite de uso. A las {0:t} se reinicia y le pedirá que siga.", resets), 12.5, _ink.Secondary);
            ToolTip.SetTip(text, L.T("Si le escribe antes, ya no se lo pide. Se apaga en Ajustes › Terminal."));
            button = RunButton(L.T("Cancelar"), () => CancelContinue(tab));
        }
        else
        {
            text = Ui.Text(L.T("Ya se reinició el límite de uso. No se le pidió que siga porque hay texto sin enviar en la caja."), 12.5, _ink.Secondary);
            button = RunButton("×", () => CancelContinue(tab));
            ToolTip.SetTip(button, L.T("Quitar el aviso"));
        }
        text.TextWrapping = TextWrapping.Wrap;
        text.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(text);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(button, 1);
        grid.Children.Add(button);
        _limitBar.Child = new Border { Background = _ink.Raised, BorderBrush = _ink.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6), Child = grid };
        _limitBar.IsVisible = true;
    }

    /// <summary>Para las pruebas: si se ve la franja del límite.</summary>
    internal bool LimitShown => _limitBar.IsVisible;

    /// <summary>«30 min», «2 h»: la espera para pausar, como se elige en Ajustes.</summary>
    internal static string IdleLabel(int minutes) => minutes < 60
        ? L.T("{0} min", minutes)
        : L.T("{0} h", minutes / 60);
}
