namespace Claupet;

using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;

/// <summary>
/// Las pestañas abiertas sobreviven a cerrar Claupet Console: se anotan (carpeta, cuenta, modelo, esfuerzo, permisos, la
/// sesión del agente, su nombre y lo escrito en la caja) cada vez que se abre, se cierra o se elige una, al desvincular un proyecto y al
/// cerrar la Console, y al abrirla vuelven en el mismo orden, en pausa: con lo de antes a la
/// vista, pero sin abrir ningún agente (abrirlos todos juntos hacía lenta la Console). Cada una se retoma al pedirlo, como
/// una sesión que terminó: Claude Code con --resume; los otros agentes, con lo suyo (thread/resume, session/load). La
/// conversación de estos la guarda cada uno: se ve al retomarla. Las terminales abren.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>
    /// Una pestaña anotada. Role: el especialista elegido en la caja (su id); RoleBack, RoleModel y RoleEffort: el modelo y
    /// el esfuerzo a los que vuelve al quitarlo, si el especialista trajo los suyos.
    /// </summary>
    internal sealed record OpenTab(string Folder, string Kind, string? ConfigDir, string? Model, string? Effort, string? Mode,
        string? Session, string? Shell, string? Distro, string Draft)
    {
        public string? Role { get; init; }
        public bool RoleBack { get; init; }
        public string? RoleModel { get; init; }
        public string? RoleEffort { get; init; }
        /// <summary>El equipo de la pestaña (los ids), si tenía dos o más especialistas.</summary>
        public List<string>? Team { get; init; }
        /// <summary>El nombre que le puso la persona; NameUntold: su agente todavía no lo sabe (TerminalAgent.NameUntold).</summary>
        public string? Name { get; init; }
        public bool NameUntold { get; init; }
        /// <summary>El primer pedido, si la conversación la guarda otro agente (Tab.TitleWas).</summary>
        public string? Title { get; init; }
        /// <summary>Los permisos que le puso un teléfono; Mode tiene los de antes.</summary>
        public PhoneModePut? PhoneMode { get; init; }
    }

    /// <summary>Los permisos que un teléfono le puso a una sesión y que dejan de preguntar, y los que tenía antes.</summary>
    internal sealed record PhoneModePut(string Phone, string Mode, string Before);

    internal sealed record OpenTabs(List<OpenTab> Tabs, int Current);

    bool _restoring;

    /// <summary>Dónde se anotan las pestañas abiertas. Las pruebas ponen uno propio: el de la carpeta de datos lo comparten todas.</summary>
    internal string OpenTabsPath { get; init; } = DataFolder.In("terminal-pestanas.json");

    /// <summary>Una copia de prueba (--preview) no guarda ni abre las pestañas de la app de siempre.</summary>
    static bool PreviewCopy => Program.Args.Contains("--preview");

    /// <summary>Se cerró la Console (CloseAll): lo que llegue después no anota nada (sería una lista vacía).</summary>
    bool _closedAll;

    /// <summary>
    /// Anota las pestañas abiertas, en cada cambio (abrir, cerrar o elegir una, desvincular un proyecto, una sesión nueva)
    /// y al cerrar la Console. Antes solo se anotaban al cerrarla bien: si se cerraba de otra forma (el equipo se apagó, una
    /// actualización, se cortó), al volver aparecían las pestañas que ya se habían cerrado y, con ellas, los proyectos
    /// desvinculados. Es un archivo chico: escribirlo cada vez no se nota.
    /// </summary>
    void SaveOpen()
    {
        if (_closedAll) return;
        // Si se cierra antes de terminar de abrirlas, quedan las de la última vez (no una lista a medias).
        if (PreviewCopy || _restoring) return;
        if (_current is { } current && !_creating) current.Draft = _input.Text ?? "";
        var tabs = new List<OpenTab>();
        var selected = 0;
        foreach (var tab in _tabs)
        {
            // La que mira en vivo a un especialista no vuelve al reiniciar: abriría otro agente sobre su conversación.
            if (tab.WatchRun is not null) continue;
            if (tab == _current) selected = tabs.Count;
            var o = tab.Agent.Options;
            if (tab.Shell is { } shell)
            {
                tabs.Add(new OpenTab(o.Folder, "", null, null, null, null, null, shell.Shell.Id, shell.Shell.Distro, "") { Name = tab.Agent.Name });
                continue;
            }
            tab.SavedSession = tab.Agent.Transcript.SessionId;
            tab.SavedResume = SessionToKeep(tab);
            tab.SavedModel = tab.Agent.ChosenModel;
            tabs.Add(new OpenTab(o.Folder, o.Kind, o.ConfigDir, tab.Agent.ChosenModel, tab.Agent.Effort ?? o.Effort,
                ModeToReopen(tab),
                tab.SavedResume, null, null, tab.Draft)
            {
                Role = tab.Role?.Id,
                RoleBack = tab.RoleRestore is not null,
                RoleModel = tab.RoleRestore?.Model,
                RoleEffort = tab.RoleRestore?.Effort,
                Team = tab.Team.Count > 1 ? [.. tab.Team.Select(s => s.Id)] : null,
                Name = tab.Agent.Name,
                NameUntold = tab.Agent.NameUntold,
                PhoneMode = PhoneModeToKeep(tab),
                Title = o.Kind != AgentKinds.Claude && tab.SavedResume is not null && FirstAsk(tab) is { } first ? first : null,
            });
        }
        try
        {
            // Aparte y después en su lugar: si el proceso muere a mitad, queda la lista de antes entera.
            Directory.CreateDirectory(Path.GetDirectoryName(OpenTabsPath)!);
            var temporary = OpenTabsPath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(new OpenTabs(tabs, selected), CompactJson.Default.TerminalOpenTabs));
                File.Move(temporary, OpenTabsPath, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        catch (Exception) { }
    }

    /// <summary>
    /// A qué conversación vuelve la pestaña. Los otros agentes dan la sesión al abrir, pero solo guardan la que tuvo algún
    /// pedido: sin ninguno, no hay a qué volver.
    /// </summary>
    static string? SessionToKeep(Tab tab)
    {
        var (o, t) = (tab.Agent.Options, tab.Agent.Transcript);
        return o.Kind == AgentKinds.Claude || t.Blocks.Any(b => b.Kind == AgentBlockKind.Ask) ? t.SessionId ?? o.Resume : o.Resume;
    }

    /// <summary>
    /// Una conversación no se abre en dos pestañas (dos agentes escribirían en ella): si quedó anotada dos veces, vale la
    /// primera, con lo que había escrito en la caja de cualquiera de las dos.
    /// </summary>
    internal static OpenTabs Once(OpenTabs saved)
    {
        var tabs = new List<OpenTab>();
        var current = 0;
        for (var i = 0; i < saved.Tabs.Count; i++)
        {
            var tab = saved.Tabs[i];
            var at = tab.Session is null ? -1 : tabs.FindIndex(t => t.Session == tab.Session && t.Kind == tab.Kind
                && global::Claupet.Account.SamePath(t.ConfigDir ?? global::Claupet.Account.DefaultDir, tab.ConfigDir ?? global::Claupet.Account.DefaultDir));
            if (at < 0)
            {
                at = tabs.Count;
                tabs.Add(tab);
            }
            else if (tab.Draft is { Length: > 0 } draft && draft != tabs[at].Draft)
                tabs[at] = tabs[at] with { Draft = tabs[at].Draft is { Length: > 0 } before ? before + "\n" + draft : draft };
            if (i <= saved.Current) current = at;
        }
        return new OpenTabs(tabs, current);
    }

    /// <summary>Vuelve a abrir las pestañas de la última vez (una vez, al abrir la Console).</summary>
    public void RestoreOpen()
    {
        if (PreviewCopy) return;
        OpenTabs? saved = null;
        try
        {
            if (File.Exists(OpenTabsPath)) saved = JsonSerializer.Deserialize(File.ReadAllText(OpenTabsPath), CompactJson.Default.TerminalOpenTabs);
        }
        catch (Exception) { }
        if (saved is not { Tabs.Count: > 0 }) return;
        saved = Once(saved);
        _restoring = true;
        // Leer las conversaciones puede tardar: se hace aparte y las pestañas se arman después, todas juntas y en orden.
        _ = Task.Run(() =>
        {
            var agents = saved.Tabs.Select(Prepare).ToList();
            Dispatcher.UIThread.Post(() =>
            {
                Tab? selected = null;
                for (var i = 0; i < saved.Tabs.Count; i++)
                {
                    var tab = Reopen(saved.Tabs[i], agents[i]);
                    if (tab is not null && (i <= saved.Current || selected is null)) selected = tab;
                }
                if (selected is not null) Select(selected);
                _restoring = false;
            });
        });
    }

    /// <summary>El agente de una pestaña de Claude Code o de otro agente, con su conversación leída si la tiene (sin abrirlo).</summary>
    TerminalAgent? Prepare(OpenTab saved)
    {
        if (saved.Shell is not null || !Directory.Exists(saved.Folder)) return null;
        var claude = saved.Kind == AgentKinds.Claude;
        var configDir = saved.ConfigDir ?? global::Claupet.Account.DefaultDir;
        var path = claude && saved.Session is { } id ? Path.Combine(ClaudeHistory.ProjectDir(configDir, saved.Folder), id + ".jsonl") : null;
        var resume = path is not null && File.Exists(path);
        var options = claude
            ? new AgentOptions(saved.Folder, saved.ConfigDir, saved.Model, saved.Effort, saved.Mode, AgentKinds.Claude, resume ? saved.Session : null)
            : new AgentOptions(saved.Folder, null, saved.Model, saved.Effort, saved.Mode, saved.Kind, saved.Session) { ResumeOnly = saved.Session is not null };
        var agent = NewAgent(options, askIsland: true);
        if (resume)
        {
            try { ClaudeHistory.Replay(path!, agent.Transcript); }
            catch (Exception) { }
            agent.Transcript.Notice(L.T("Lo de arriba es de antes de cerrar Claupet Console."));
        }
        return agent;
    }

    Tab? Reopen(OpenTab saved, TerminalAgent? agent)
    {
        if (!Directory.Exists(saved.Folder)) return null;
        if (saved.Shell is { } shellId)
        {
            var choices = Shells.Available();
            var choice = choices.FirstOrDefault(c => c.Id == shellId && c.Distro == saved.Distro) ?? choices.FirstOrDefault(c => c.Id == shellId);
            if (choice is null) return null;
            OpenShell(choice, saved.Folder, saved.Name);
            return _current;
        }
        if (agent is null) return null;
        var claude = saved.Kind == AgentKinds.Claude;
        var configDir = saved.ConfigDir ?? global::Claupet.Account.DefaultDir;
        var account = claude ? Accounts().FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, configDir)) : null;
        var tab = new Tab(agent, claude ? account?.Label ?? L.T("cuenta por defecto") : AgentKinds.Label(saved.Kind)) { Draft = saved.Draft, TitleWas = saved.Title };
        agent.Changed += changed => OnChanged(tab, changed);
        RestoreRole(tab, saved);
        agent.RestoreName(saved.Name, saved.NameUntold);
        Add(tab);
        // Add deja la caja vacía: lo escrito de esta pestaña vuelve a ella (y se guarda bien al abrir la siguiente).
        _input.Text = tab.Draft;
        // En pausa: el agente abre al retomarla (ResumePaused), no ahora.
        agent.Pause();
        tab.PhoneModeWas = saved.PhoneMode;
        RestorePhoneMode(tab);
        SessionsChanged?.Invoke();
        return tab;
    }

    /// <summary>
    /// Retoma una pestaña en pausa: abre su agente en la misma pestaña, con su conversación, y, si volvió al abrir la
    /// Console, con Claude Code vuelve también el modelo del especialista (el esfuerzo ya quedó anotado como el de la
    /// pestaña). Si se pausó sola (TerminalPane.Idle.cs), ya abre con el modelo que tenía: el del especialista pisaría uno
    /// que la persona eligió después.
    /// </summary>
    void ResumePaused(Tab tab)
    {
        tab.Hibernated = false;
        tab.Agent.Resume();
        if (tab == _current) FocusInput();
    }

    /// <summary>
    /// El especialista que tenía la pestaña, si todavía existe (antes de mostrarla: su etiqueta sale con él). Una
    /// conversación retomada ya tiene su nota; una nueva la recibe con el próximo pedido.
    /// </summary>
    static void RestoreRole(Tab tab, OpenTab saved)
    {
        // El equipo, con los que todavía existen (si quedan menos de dos, ya no es un equipo).
        if (saved.Team is { Count: > 1 } ids && Specialists.All().Where(s => ids.Contains(s.Id)).ToList() is { Count: > 1 } team) tab.Team = team;
        if (saved.Role is not { } id || Specialists.All().FirstOrDefault(s => s.Id == id) is not { } role) return;
        tab.Role = role;
        if (saved.RoleBack) tab.RoleRestore = (saved.RoleModel, saved.RoleEffort);
        if (tab.Agent.Options.Resume is null) tab.RoleNote = SpecialistTools.RoleNote(role, null);
    }
}
