namespace Claupet;

/// <summary>Lo que Claupet Canvas, Proyectos y el Navegador le piden a la Terminal: que un agente haga un cambio o lea algo.</summary>
sealed partial class TerminalPane
{
    /// <summary>¿Hay una sesión trabajando en esa carpeta? (el punto de la lista de Proyectos)</summary>
    internal bool WorkingIn(string folder) =>
        _tabs.Any(t => t.Shell is null && t.Agent.Transcript.Busy && global::Claupet.Account.SamePath(t.Agent.Options.Folder, folder));

    /// <summary>
    /// La pestaña de la sesión con esa clave de Canvas (CanvasAgentModel, la que lleva su servidor MCP): su título y si sigue
    /// en su turno. Null si no es una pestaña de esta Console (un agente de afuera, o ya se cerró).
    /// </summary>
    internal (string Title, bool Busy)? CanvasSessionOf(string key) =>
        _tabs.FirstOrDefault(t => t.Shell is null && t.Agent.Driver.CanvasKey == key) is { } tab ? (Title(tab), tab.Agent.Transcript.Busy) : null;

    /// <summary>Las carpetas vinculadas, para buscar en ellas los planes.</summary>
    internal IReadOnlyList<string> ProjectFolders() => Projects();

    /// <summary>El proyecto de la pestaña elegida (el Navegador recuerda la última página de cada uno); null sin pestañas.</summary>
    internal string? CurrentProject => _current?.ProjectFolder;

    /// <summary>
    /// Los ajustes de la Terminal, los mismos que ella guarda: el Navegador escribe ahí lo suyo (con otra copia, una pisaría
    /// lo que guardó la otra).
    /// </summary>
    internal TerminalProjects ProjectSettings => _projects;

    /// <summary>
    /// Un pedido de la sección Proyectos: va a una sesión de esa misma carpeta (nunca a la de otro proyecto). Si no hay, se
    /// abre una que arranca con él ya enviado: devuelve false y hay que mostrar la Terminal.
    /// </summary>
    internal bool AskInFolder(string text, string folder)
    {
        var tab = _tabs.FirstOrDefault(t => Usable(t) && global::Claupet.Account.SamePath(t.Agent.Options.Folder, folder));
        if (tab is not null && Ready(tab))
        {
            tab.Agent.Send(text);
            return true;
        }
        WorkOn(text, folder);
        return false;
    }

    /// <summary>
    /// «Trabajar en esto»: una sesión nueva de Claude Code en la carpeta del proyecto (con la cuenta, el modelo y el
    /// esfuerzo de la última vez) que arranca con el pedido ya enviado. Si no pudo abrir, el pedido queda escrito en la caja.
    /// task: la tarea del plan para la que se abre.
    /// </summary>
    internal void WorkOn(string text, string folder, PlanTaskRef? task = null)
    {
        var last = TerminalRecents.Load();
        var account = Accounts().FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, last.Account ?? "")) ?? Accounts().FirstOrDefault();
        if (OpenAgent(AgentKinds.Claude, Directory.Exists(folder) ? folder : global::Claupet.Account.Home, account, last.Model, last.Effort) is { Agent.Running: true } tab)
        {
            tab.PlanTask = task;
            tab.Agent.Send(text);
            return;
        }
        _input.Text = text;
        _input.CaretIndex = text.Length;
    }

    /// <summary>
    /// Manda el pedido a un agente que esté corriendo en el proyecto de esa carpeta (también en un worktree de sesión del
    /// mismo proyecto): el de la pestaña elegida si es de ahí, o el primero de ahí. Nunca a uno de otro proyecto (antes iba
    /// a la pestaña elegida aunque fuera de otro). Sin carpeta, el elegido o el primero. Si no hay, abre uno de Claude Code
    /// en la carpeta y deja el pedido escrito en la caja (devuelve false: hay que mirar la Terminal para enviarlo cuando arranque).
    /// </summary>
    internal bool AskAgent(string text, string? folder)
    {
        var agents = _tabs.Where(Usable).ToList();
        bool Here(Tab t) => folder is null || SameProject(t.Agent.Options.Folder, folder);
        var tab = _current is { Shell: null } current && Usable(current) && Here(current) ? current : agents.FirstOrDefault(Here);
        if (tab is not null && Ready(tab))
        {
            tab.Agent.Send(text);
            return true;
        }
        var last = TerminalRecents.Load();
        var account = Accounts().FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, last.Account ?? "")) ?? Accounts().FirstOrDefault();
        var project = folder is null ? null : SessionWorktrees.ProjectOf(folder);
        var where = folder is not null && Directory.Exists(folder) ? folder
            : project is not null && Directory.Exists(project) ? project : global::Claupet.Account.Home;
        OpenAgent(AgentKinds.Claude, where, account, last.Model, last.Effort);
        _input.Text = text;
        _input.CaretIndex = text.Length;
        return false;
    }

    /// <summary>
    /// «Pasar a la sesión» del Navegador (los errores de la consola de una página): el texto queda en la caja de la sesión de
    /// agente elegida, donde está el cursor (como al pegar), sin enviarlo: la persona lo revisa y lo manda. Si ya había algo
    /// escrito, va en un párrafo aparte. Nunca en la caja de una terminal de comandos (Intro lo ejecutaría). false si la
    /// pestaña elegida no es de un agente.
    /// </summary>
    internal bool PutInBox(string text)
    {
        if (_creating || _current is not { Shell: null } || string.IsNullOrWhiteSpace(text)) return false;
        var before = (_input.Text ?? "")[..Math.Clamp(Math.Min(_input.SelectionStart, _input.SelectionEnd), 0, (_input.Text ?? "").Length)];
        InsertInBox(before.Trim().Length == 0 ? text : (before.EndsWith('\n') ? "\n" : "\n\n") + text);
        return true;
    }

    /// <summary>Una pestaña de agente que puede recibir un pedido: corre, o se pausó sola y se retoma (Wake) al mandárselo.</summary>
    static bool Usable(Tab t) => t.Shell is null && (t.Agent.Running || t.Hibernated);

    /// <summary>
    /// La retoma si se pausó sola y dice si su agente quedó abierto. Si no abrió, el pedido no puede ir ahí: sigue por
    /// el camino de abrir una pestaña nueva, para que no se pierda.
    /// </summary>
    bool Ready(Tab tab)
    {
        Wake(tab);
        return tab.Agent.Running;
    }

    /// <summary>Si dos carpetas son del mismo proyecto (un worktree de sesión cuenta como el repositorio principal).</summary>
    internal static bool SameProject(string a, string b) =>
        global::Claupet.Account.SamePath(SessionWorktrees.ProjectOf(a), SessionWorktrees.ProjectOf(b));

    /// <summary>Las sesiones de agente que corren, para el chat de la mesa de diseño de Canvas.</summary>
    internal IReadOnlyList<CanvasSession> CanvasSessions() => _tabs
        .Where(t => t.Shell is null && t.Agent.Running)
        .Select(t => new CanvasSession(t.Agent, t.Agent.Driver.Name, t.Agent.Options.Folder, Title(t)))
        .ToList();

    /// <summary>Abre una sesión de Claude Code en esa carpeta para la mesa (sin pasar a la Terminal). Null si no pudo.</summary>
    internal CanvasSession? OpenCanvasSession(string? folder)
    {
        var last = TerminalRecents.Load();
        var account = Accounts().FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, last.Account ?? "")) ?? Accounts().FirstOrDefault();
        var where = folder is not null && Directory.Exists(folder) ? folder : global::Claupet.Account.Home;
        return OpenAgent(AgentKinds.Claude, where, account, last.Model, last.Effort) is { Agent.Running: true } tab
            ? new CanvasSession(tab.Agent, tab.Agent.Driver.Name, tab.Agent.Options.Folder, Title(tab))
            : null;
    }

    /// <summary>Elige en la Terminal la pestaña de esa sesión (para contestar un permiso o seguir ahí).</summary>
    internal void Reveal(TerminalAgent agent)
    {
        if (_tabs.FirstOrDefault(t => t.Agent == agent) is { } tab) Select(tab);
    }

    /// <summary>Las pestañas abiertas, para la búsqueda de la Console (Ctrl+Shift+K): su título, su proyecto, de qué es y cómo mostrarla.</summary>
    internal IReadOnlyList<(string Title, string Project, string Detail, Action Show)> SearchTabs() =>
        [.. _tabs.Select(t => (Title(t), t.Project, Describe(t), (Action)(() => Select(t))))];
}

/// <summary>Una sesión que corre en la Terminal, vista desde Canvas: su agente, su nombre, su carpeta y su título.</summary>
sealed record CanvasSession(TerminalAgent Agent, string Name, string Folder, string Title);

/// <summary>Lo que el chat de la mesa de diseño necesita de la Terminal (null en las pruebas: no hay chat con sesiones).</summary>
sealed class CanvasSessions(Func<IReadOnlyList<CanvasSession>> list, Func<string?, CanvasSession?> open, Action<TerminalAgent> reveal)
{
    public IReadOnlyList<CanvasSession> List() => list();
    public CanvasSession? Open(string? folder) => open(folder);
    public void Reveal(TerminalAgent agent) => reveal(agent);
    /// <summary>Se abrió o se cerró una sesión.</summary>
    public event Action? Changed;
    public void Notify() => Changed?.Invoke();
}
