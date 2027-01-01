using System.Text.Json.Nodes;
using Avalonia.Threading;

namespace Claupet;

/// <summary>
/// Lo que los teléfonos vinculados ven de la Terminal: sus sesiones de agente abiertas. No están las terminales de comandos
/// ni la pestaña que solo mira a un especialista, que no se pueden atender desde el teléfono.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Puede haber cambiado la lista de sesiones, el título de una o cómo va: con lo mismo que se repinta la lista.</summary>
    public event Action? SessionsChanged;

    public IReadOnlyList<OpenSession> PhoneSessions() => PhoneSessions(PhoneProjectNames());

    IReadOnlyList<OpenSession> PhoneSessions(Func<string, string> project)
    {
        var menus = new Dictionary<string, JsonObject>();
        IReadOnlyList<OpenSession> sessions = [.. _tabs.Where(OnPhone).Select(t => PhoneSession(t, project, menus))];
        KeepPhoneChoices(menus.Values);
        return sessions;
    }

    OpenSession PhoneSession(Tab t, Func<string, string> project, Dictionary<string, JsonObject> menus)
    {
        var status = PhoneStatusOf(t);
        if (t.PhoneSince is not { } since || since.Status != status) t.PhoneSince = since = (status, t.PhoneSince is null ? t.QuietSince : Clock());
        return new OpenSession(t.Key, t.Agent.Transcript.SessionId, Title(t), status)
        {
            Agent = t.Agent.Options.Kind,
            AgentName = AgentKinds.Label(t.Agent.Options.Kind),
            Model = KnownModel(t),
            Effort = PhoneEffort(t.Agent) is { } effort ? EffortLabel(effort) : null,
            Project = project(t.ProjectFolder),
            Branch = t.Branch,
            Since = since.At.ToUnixTimeSeconds(),
            OpenedBy = t.OpenedBy,
            Setup = PhoneSetupOf(t, menus),
        };
    }

    /// <summary>Lo que necesitan los planes y los canvas del teléfono (PhoneSheets).</summary>
    internal PhoneScope PhoneScope() => new(ProjectFolders(), PhoneProjectNames(),
        [.. _tabs.Where(t => OnPhone(t) && t.PlanTask is not null).Select(t => new PhoneWorker(t.PlanTask!, t.Key, t.Agent.Options.Kind))]);

    static bool OnPhone(Tab tab) => tab.Shell is null && tab.WatchRun is null;

    static string PhoneStatusOf(Tab tab) =>
        tab.Agent.Paused ? PhoneStatus.Paused
        : Waiting(tab.Agent.Transcript) ? PhoneStatus.Waiting
        : tab.Agent.Transcript.Busy || tab.FirstAsk is not null ? PhoneStatus.Working
        : PhoneStatus.Ready;

    /// <summary>
    /// Un teléfono pidió cerrarla. La pregunta («se detiene», «queda sin contestar»…) ya se hizo allá: aquí no se repite.
    /// Si ya no estaba, no hay nada que hacer.
    /// </summary>
    public void CloseFromPhone(string key)
    {
        if (_tabs.FirstOrDefault(t => t.Key == key && OnPhone(t)) is { } tab) CloseTab(tab);
    }

    // ── Lo que se dice en una sesión ────────────────────────────────────────────────────────

    /// <summary>Lo que va llegando se junta: cada cuánto, a lo más, se les cuenta a los teléfonos.</summary>
    internal static readonly TimeSpan TalkEvery = TimeSpan.FromMilliseconds(400);

    HashSet<string> _watched = [];
    readonly HashSet<Tab> _talking = [];
    IDisposable? _talkTimer;

    /// <summary>Cambió lo que se dice en una sesión que mira un teléfono: su clave y lo último (PhoneTalk).</summary>
    public event Action<string, JsonObject>? TalkChanged;

    /// <summary>Las sesiones que mira algún teléfono: de cada una se cuenta ya lo último, y después lo que cambie.</summary>
    public void Watch(IReadOnlyList<string> keys)
    {
        _watched = [.. keys];
        _talking.Clear();
        foreach (var tab in _tabs.Where(t => _watched.Contains(t.Key) && OnPhone(t))) TalkChanged?.Invoke(tab.Key, PhoneTalk.Of(tab.Agent.Transcript.Blocks));
    }

    void TellTalk(Tab tab)
    {
        if (!_watched.Contains(tab.Key) || !OnPhone(tab)) return;
        _talking.Add(tab);
        _talkTimer ??= DispatcherTimer.RunOnce(() =>
        {
            _talkTimer = null;
            foreach (var changed in _talking.Where(_tabs.Contains)) TalkChanged?.Invoke(changed.Key, PhoneTalk.Of(changed.Agent.Transcript.Blocks));
            _talking.Clear();
        }, TalkEvery);
    }

    /// <summary>Lo mismo que FromPhone. Cambiar los permisos espera a que el agente diga que los cambió.</summary>
    public Task<string> FromPhoneAsync(PhoneOrder order) => order.Change is not { } change ? Task.FromResult(FromPhone(order))
        : _tabs.FirstOrDefault(t => t.Key == order.Session && OnPhone(t)) is { } tab ? ChangeFromPhoneAsync(tab, change)
        : Task.FromResult(PhoneReply.AlreadyClosed);

    /// <summary>Hace lo que pide un teléfono en una sesión, o abre una, y dice qué pasó (PhoneReply).</summary>
    public string FromPhone(PhoneOrder order)
    {
        if (order is { Open: { } opening, Message: { } id, Text: { } first }) return OpenFromPhone(opening, id, first.Trim());
        if (_tabs.FirstOrDefault(t => t.Key == order.Session && OnPhone(t)) is not { } tab) return PhoneReply.AlreadyClosed;
        if (order is { Text: { } text, Message: { } message }) return WriteFromPhone(tab, message, text.Trim());
        // Si el turno terminó mientras tanto, no hay nada que detener.
        tab.Agent.Interrupt();
        return PhoneReply.Done;
    }

    /// <summary>Como si se escribiera en la caja de esa pestaña, que puede no ser la que se ve. En pausa, la retoma.</summary>
    string WriteFromPhone(Tab tab, string message, string text)
    {
        var blocks = tab.Agent.Transcript.Blocks;
        // El teléfono no supo que llegó y lo mandó otra vez.
        if (blocks.Any(b => b.Message == message)) return PhoneReply.Done;
        if (text.Length == 0) return PhoneReply.Failed;
        if (OnlyHere(text))
        {
            var asked = tab.Agent.Transcript.Aside(AgentBlockKind.Ask, text);
            asked.Message = message;
            OnChanged(tab, [asked, tab.Agent.Transcript.Aside(AgentBlockKind.Notice, L.T("Este comando se usa en Claupet Terminal, en el equipo."))]);
            return PhoneReply.Done;
        }
        if (ExtensionCommand(tab, text))
        {
            blocks.Last(b => b.Kind == AgentBlockKind.Ask).Message = message;
            return PhoneReply.Done;
        }
        if (tab.Agent.Paused && Directory.Exists(tab.Agent.Options.Folder)) ResumePaused(tab);
        if (!tab.Agent.Running) return PhoneReply.Failed;
        if (Ask(tab, text, text, []) is not { } ask) return PhoneReply.Failed;
        ask.Message = message;
        return PhoneReply.Done;
    }
}
