using System.Text.Json.Nodes;
using Avalonia.Threading;

namespace Claupet;

/// <summary>
/// Una sesión que se empieza desde el teléfono: con qué se puede empezar (agentes, proyectos y ramas) y abrirla. Es lo mismo
/// que la pestaña nueva, en su propio worktree, pero no le quita a la persona la pestaña que está mirando.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Las ramas que se ofrecen por proyecto y los pedidos que se recuerdan. Uno más largo no se repite sin leerlo.</summary>
    internal const int PhoneBranches = 20, PhoneRecents = 4, PhoneRecentLength = 200;

    /// <summary>Los agentes del equipo y cómo se arranca uno (las pruebas ponen otros).</summary>
    internal Func<IReadOnlyList<string>> PhoneAgents { get; init; } = AgentKinds.Available;
    internal Action<TerminalAgent> Launch { get; init; } = agent => agent.Start();

    bool _readingStart, _readStartAgain;
    readonly HashSet<string> _openedFromPhone = [];

    /// <summary>Con las palabras del protocolo del teléfono; sin agentes ni proyectos hasta leerlo la primera vez.</summary>
    public JsonObject PhoneStart { get; private set; } = new() { ["agents"] = new JsonArray(), ["projects"] = new JsonArray() };

    /// <summary>Vuelve a leer con qué se puede empezar. Las ramas se leen aparte: SessionsChanged avisa si cambió algo.</summary>
    public void ReadPhoneStart()
    {
        if (_readingStart)
        {
            _readStartAgain = true;
            return;
        }
        _readingStart = true;
        var recents = TerminalRecents.Load();
        var projects = PhoneProjects().Select(p => (Folder: p, Last: _projects.WorktreeOf(p)?.SourceBranch)).ToList();
        var asks = RecentAsks();
        _ = Task.Run(async () =>
        {
            JsonObject? start = null;
            JsonArray? specialists = null;
            try
            {
                specialists = PhoneSpecialistsOf(Specialists.All());
                var branches = await Task.WhenAll(projects.Select(p => PhoneBranchesAsync(p.Folder, p.Last)));
                start = PhoneStartOf(PhoneAgents(), recents, [.. projects.Select((p, i) => (p.Folder, branches[i]))], asks);
            }
            catch (Exception ex) { ErrorLog.Write(ex); }
            Dispatcher.UIThread.Post(() =>
            {
                _readingStart = false;
                var changed = false;
                if (specialists is not null && !JsonNode.DeepEquals(specialists, _phoneSpecialists)) (_phoneSpecialists, changed) = (specialists, true);
                if (start is not null && !JsonNode.DeepEquals(start, PhoneStart)) (PhoneStart, changed) = (start, true);
                if (changed) SessionsChanged?.Invoke();
                if (!_readStartAgain) return;
                _readStartAgain = false;
                ReadPhoneStart();
            });
        });
    }

    /// <summary>El de la pestaña que se mira primero; después, los de las demás abiertas, los de la lista y los recientes.</summary>
    List<string> PhoneProjects()
    {
        IEnumerable<string> here = _current is { } tab ? [tab.ProjectFolder] : [];
        return [.. here.Concat(_tabs.Where(OnPhone).Select(t => t.ProjectFolder)).Concat(_projects.Folders).Concat(TerminalRecents.Load().Folders).Select(SessionWorktrees.ProjectOf)
            .Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Take(10)];
    }

    /// <summary>La que se ofrece primero y las demás; ninguna si la carpeta no tiene git o todavía no tiene commits.</summary>
    static async Task<IReadOnlyList<string>> PhoneBranchesAsync(string project, string? last)
    {
        if (SessionWorktrees.Locate(project) is null) return [];
        var all = await SessionWorktrees.SourceBranchesAsync(project);
        var source = SourceBranch(project, last);
        return all.Contains(source) ? [source, .. all.Where(b => b != source).Take(PhoneBranches - 1)] : [.. all.Take(PhoneBranches)];
    }

    /// <summary>Lo primero que se pidió en cada sesión abierta, la más nueva primero.</summary>
    IReadOnlyList<string> RecentAsks() => [.. _tabs.Where(OnPhone).Reverse()
        .Select(t => t.Agent.Transcript.Blocks.FirstOrDefault(b => b.Kind == AgentBlockKind.Ask) is { } ask ? (ask.Typed ?? ask.Text).Trim() : null)
        .OfType<string>().Where(t => t.Length is > 0 and <= PhoneRecentLength && !t.StartsWith('/')).Distinct().Take(PhoneRecents)];

    /// <summary>
    /// Cómo se llama en el teléfono el proyecto de una carpeta: como en lo que se ofrece, y si ahí no está, sin repetir uno de
    /// esos nombres. Dos carpetas con el mismo nombre no se juntan en el teléfono. Vale en cualquier hilo.
    /// </summary>
    Func<string, string> PhoneProjectNames()
    {
        var offered = new Dictionary<string, string>();
        foreach (var project in PhoneStart["projects"]!.AsArray()) offered.TryAdd((string)project!["id"]!, (string)project["name"]!);
        return folder => offered.TryGetValue(PhoneId.Of(folder), out var name) ? name
            : offered.ContainsValue(FolderName(folder)) ? WithParent(folder) : FolderName(folder);
    }

    static string WithParent(string folder) =>
        Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) is { } parent ? $"{FolderName(folder)} ({FolderName(parent)})" : FolderName(folder);

    /// <summary>Los de la pestaña nueva; "" es el que tenga configurado Claude Code.</summary>
    static IReadOnlyList<string> PhoneModels(string? last)
    {
        string[] main = ["", .. ClaudeModels.Featured(ClaudeModels.Known)];
        return last is { Length: > 0 } && !main.Contains(last) ? [.. main, last] : main;
    }

    static JsonArray PhoneNamed(IEnumerable<string> ids, Func<string, string> name) =>
        new([.. ids.Select(id => new JsonObject { ["id"] = id, ["name"] = id.Length == 0 ? L.T("por defecto") : name(id) })]);

    internal static JsonObject PhoneStartOf(IReadOnlyList<string> agents, TerminalRecents recents,
        IReadOnlyList<(string Folder, IReadOnlyList<string> Branches)> projects, IReadOnlyList<string> asks)
    {
        var names = projects.Select(p => FolderName(p.Folder)).ToList();
        return new JsonObject
        {
            ["agents"] = new JsonArray([.. agents.OrderByDescending(a => "agente:" + a == recents.Kind).Select(a =>
            {
                var agent = new JsonObject { ["id"] = a, ["name"] = AgentKinds.Label(a) };
                // Los otros agentes abren con lo suyo, como en la pestaña nueva.
                if (a != AgentKinds.Claude) return agent;
                agent["models"] = PhoneNamed(PhoneModels(recents.Model), Format.ModelChoice);
                agent["efforts"] = PhoneNamed(["", .. Launcher.Efforts], EffortLabel);
                agent["model"] = recents.Model ?? "";
                agent["effort"] = recents.Effort is { } effort && Launcher.Efforts.Contains(effort) ? effort : "";
                return agent;
            })]),
            ["projects"] = new JsonArray([.. projects.Select((p, i) => new JsonObject
            {
                ["id"] = PhoneId.Of(p.Folder),
                // Dos con el mismo nombre se distinguen por la carpeta en que están.
                ["name"] = names.Count(n => n == names[i]) > 1 ? WithParent(p.Folder) : names[i],
                ["branches"] = new JsonArray([.. p.Branches.Select(b => (JsonNode)b)]),
            })]),
            ["recent"] = new JsonArray([.. asks.Select(a => (JsonNode)a)]),
        };
    }

    /// <summary>
    /// Abre lo que se eligió en el teléfono. Contesta cuando ya se sabe que se puede: preparar el worktree puede tardar más de
    /// lo que el teléfono espera, y la sesión le llega sola en la lista, con OpenedBy.
    /// </summary>
    string OpenFromPhone(PhoneOpening asked, string message, string text, PhoneAttached? attached)
    {
        if (_openedFromPhone.Contains(message)) return PhoneReply.Done;
        if (!_tabs.Any(OnPhone)) return PhoneReply.AlreadyClosed;
        if (text.Length == 0 && attached is null || !PhoneAgents().Contains(asked.Agent)) return PhoneReply.Failed;
        if (attached is not null && NotForAgent(text, [])) return PhoneReply.NotSupported;
        if (PhoneProjects().FirstOrDefault(p => PhoneId.Of(p) == asked.Project) is not { } folder) return PhoneReply.Failed;
        var recents = TerminalRecents.Load();
        var model = asked.Model is { Length: > 0 } m ? m : null;
        var effort = asked.Effort is { Length: > 0 } e ? e : null;
        if (model is not null && !PhoneModels(recents.Model).Contains(model) || effort is not null && !Launcher.Efforts.Contains(effort)) return PhoneReply.Failed;
        var source = asked.Branch ?? SourceBranch(folder, _projects.WorktreeOf(folder)?.SourceBranch);
        var exists = SessionWorktrees.HasBranch(folder, source);
        if (asked.Branch is not null && !exists) return PhoneReply.Failed;

        _openedFromPhone.Add(message);
        var accounts = Accounts();
        var account = accounts.FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, recents.Account ?? "")) ?? accounts.FirstOrDefault();
        Tab? Open(string where, bool start)
        {
            if (OpenAgent(asked.Agent, where, account, model, effort, start: false, aside: true) is not { } tab) return null;
            tab.OpenedBy = message;
            (tab.FirstAsk, tab.FirstAttached) = (text, attached);
            if (start) StartAgent(tab);
            else SessionsChanged?.Invoke();
            return tab;
        }
        if (exists) _ = OpenIsolatedAsync(folder, source, Open);
        else Open(folder, true);
        return PhoneReply.Done;
    }

    /// <summary>Arranca el agente de la pestaña y, si la abrió un teléfono, le da su primer mensaje.</summary>
    void StartAgent(Tab tab)
    {
        Launch(tab.Agent);
        if (tab is not { FirstAsk: { } text, OpenedBy: { } message }) return;
        var attached = tab.FirstAttached;
        (tab.FirstAsk, tab.FirstAttached) = (null, null);
        if (WriteFromPhone(tab, message, text, attached) == PhoneReply.Done) return;
        // No abrió, y ya se dijo por qué: lo que se escribió queda a la vista, para no perderlo.
        var asked = tab.Agent.Transcript.Aside(AgentBlockKind.Ask, WithMarks(text, attached));
        Sign(asked, message, text, attached);
        OnChanged(tab, [asked]);
    }
}
