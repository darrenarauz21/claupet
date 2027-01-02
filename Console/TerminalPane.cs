namespace Claupet;

using System.Text.Json;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;

/// <summary>
/// Claupet Terminal: las sesiones de agente en bloques, como los de PowerShell o bash (pedido, respuesta, pasos, permisos),
/// sin la pantalla de la TUI. Cada pestaña es un Claude Code con su cuenta, su modelo y su esfuerzo. A la izquierda, las
/// pestañas por proyecto (Aside); a la derecha, la sesión elegida o la sesión nueva. No necesita a la bandeja.
/// </summary>
sealed partial class TerminalPane : Grid
{
    // Los íconos, en un cuadro de 24.
    const string BranchIcon = "M7,4 V20 M7,14 A6,6 0 0 0 13,8 H15 M17,8 A2,2 0 1 1 13,8 A2,2 0 1 1 17,8 Z M9,20 A2,2 0 1 1 5,20 A2,2 0 1 1 9,20 Z";
    const string PauseIcon = "M9,6 V18 M15,6 V18";

    /// <summary>Las animaciones (aparecer, pensando, el giro de un paso). Se apagan en Ajustes › Terminal.</summary>
    public static bool Animate { get; set; } = true;

    internal sealed class Tab(TerminalAgent agent, string account)
    {
        public TerminalAgent Agent { get; } = agent;
        /// <summary>Con la que la nombran los teléfonos: la misma mientras la pestaña siga abierta, aunque se pause o cambie de sesión.</summary>
        public string Key { get; } = Guid.NewGuid().ToString("N");
        public string Account { get; } = account;
        /// <summary>El nombre que se anotó para el historial, y de qué sesión (TerminalPane.Names.cs).</summary>
        public (string Session, string? Name)? NameKept { get; set; }
        /// <summary>Cómo va para los teléfonos (PhoneStatus) y desde cuándo.</summary>
        public (string Status, DateTimeOffset At)? PhoneSince { get; set; }
        /// <summary>Cuántas tareas aparte se les contó que tiene corriendo.</summary>
        public int PhoneTasks { get; set; }
        /// <summary>Los pedidos que se escribieron para enviar sin esperar y el agente todavía no recibió (TerminalPane.Delivery.cs).</summary>
        public HashSet<AgentBlock> Hurried { get; } = [];
        /// <summary>El id del pedido con que la abrió un teléfono, y su primer mensaje mientras el agente no arranca (TerminalPane.PhoneStart.cs).</summary>
        public string? OpenedBy { get; set; }
        public string? FirstAsk { get; set; }
        public PhoneAttached? FirstAttached { get; set; }
        /// <summary>La tarea del plan para la que se abrió («Trabajar en esto»); null, ninguna.</summary>
        public PlanTaskRef? PlanTask { get; set; }
        public string? Branch { get; set; } = GitBranch.Of(agent.Options.Folder);
        /// <summary>La carpeta del proyecto: la de la pestaña o, si trabaja en su propio worktree de sesión, la del repositorio principal.</summary>
        public string ProjectFolder { get; } = SessionWorktrees.ProjectOf(agent.Options.Folder);
        /// <summary>Trabaja en su propio worktree (SessionWorktrees), desde la rama principal.</summary>
        public bool OwnWorktree => !string.Equals(ProjectFolder, Agent.Options.Folder, StringComparison.OrdinalIgnoreCase);
        public string Project => Path.GetFileName(ProjectFolder.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : ProjectFolder;
        public string Draft { get; set; } = "";
        /// <summary>Ya se pidió retomarla: un segundo Intro no abre otra.</summary>
        public bool Reopening { get; set; }
        /// <summary>Terminó un turno mientras la persona miraba otra cosa: la lista de íconos lo marca hasta que la abre.</summary>
        public bool Unseen { get; set; }
        /// <summary>La sesión con que quedó anotada entre las pestañas abiertas (al cambiar, se vuelve a anotar).</summary>
        public string? SavedSession { get; set; }
        /// <summary>El modelo que se anotó por última vez.</summary>
        public string? SavedModel { get; set; }
        /// <summary>Las imágenes pegadas en la caja («[Imagen #1]»…): van con el pedido si su marca sigue en el texto.</summary>
        public List<AgentImage> Images { get; } = [];
        /// <summary>
        /// Los textos largos pegados en la caja: en ella solo queda su marca («[Texto #1 · 240 líneas]»), que se cambia por el
        /// texto al enviar (TerminalPane.History.cs). Así la caja no carga con miles de líneas.
        /// </summary>
        public List<(string Marker, string Text)> Pastes { get; } = [];
        /// <summary>El archivo que se ve en la tarjeta flotante (y su línea), si hay uno abierto (TerminalPane.Viewer.cs).</summary>
        public (string Path, int? Line)? Preview { get; set; }
        /// <summary>Los archivos fijados en el panel de la derecha, con su ícono junto a Ramas, Cambios y Procesos.</summary>
        public List<string> Docked { get; } = [];
        /// <summary>Los permisos siguen a la sesión (lo configurado en Claude Code) hasta que se elija otro modo aquí.</summary>
        public bool FollowsSession { get; set; } = agent.Options.Kind == AgentKinds.Claude && agent.Options.PermissionMode is null;
        /// <summary>
        /// La corrida de especialista que esta pestaña mira en vivo (TerminalPane.RunView.cs): su agente no se abre mientras
        /// el especialista trabaja en otro proceso; al terminar, la pestaña sigue su conversación. null, ninguna.
        /// </summary>
        public string? WatchRun { get; set; }
        /// <summary>El .jsonl de la corrida que mira y hasta dónde lo leyó.</summary>
        public string? WatchPath { get; set; }
        public long WatchOffset { get; set; }
        /// <summary>El archivo fijado que se mira en el panel (en vez de la vista de PanelTab); null, ninguno.</summary>
        public string? SideFile { get; set; }
        /// <summary>Una terminal de comandos (TerminalPane.Shell.cs). Entonces Agent no se abre: solo lleva la carpeta.</summary>
        public ShellSession? Shell { get; init; }
        /// <summary>
        /// Lo que se le trajo de otras sesiones para su próximo pedido («Enviar a…» o mensajes que no se mandaron solos): de
        /// quién y qué. Se ve arriba de la caja y va con el pedido siguiente (TerminalPane.Sessions.cs).
        /// </summary>
        public List<(string From, string Text)> Context { get; } = [];
        /// <summary>Mensajes de otras sesiones que esperan a que termine su turno.</summary>
        public Queue<SessionMessage> Waiting { get; } = new();
        /// <summary>Cuántos mensajes de otras sesiones se le mandaron solos desde el último pedido de la persona.</summary>
        public int AutoMessages { get; set; }
        /// <summary>
        /// El especialista con que trabaja esta misma sesión, elegido en la caja (TerminalPane.Specialists.cs); null, ninguno.
        /// No es el de una pestaña abierta como especialista (ese va en Agent.Options.Specialist, desde que abre).
        /// </summary>
        public Specialist? Role { get; set; }
        /// <summary>
        /// El equipo de la pestaña: dos o más especialistas elegidos en la caja. Cada pedido va a todos a la vez, cada uno en
        /// su carril, y la sesión junta lo que digan. Vacío: ninguno o uno solo (ese va en Role).
        /// </summary>
        public List<Specialist> Team { get; set; } = [];
        /// <summary>La nota de que cambió el especialista, para el próximo pedido (se manda una vez); null, nada pendiente.</summary>
        public string? RoleNote { get; set; }
        /// <summary>El modelo y el esfuerzo de antes de elegir un especialista que trae los suyos: vuelven al quitarlo.</summary>
        public (string? Model, string? Effort)? RoleRestore { get; set; }
        /// <summary>Los permisos que le puso un teléfono y que dejan de preguntar, y los de antes (TerminalPane.PhoneChoices.cs); null, ninguno.</summary>
        public PhoneModePut? PhoneMode { get; set; }
        /// <summary>Los que tenía puestos un teléfono antes de cerrar la Console (o de pasar a otra cuenta): vuelven cuando se sabe que sigue vinculado.</summary>
        public PhoneModePut? PhoneModeWas { get; set; }
        /// <summary>Un teléfono le está cambiando los permisos y el agente todavía no contesta.</summary>
        public bool PhoneModeChanging { get; set; }
        /// <summary>Ya se le dijo que los especialistas son también sus subagentes (con el primer pedido).</summary>
        public bool SubagentsTold { get; set; }
        /// <summary>Se pausó sola por estar quieta (TerminalPane.Idle.cs): al volver a ella se retoma sin pedirlo.</summary>
        public bool Hibernated { get; set; }
        /// <summary>Desde cuándo está quieta: terminó su turno, dejó de verse o le escribieron (lo último de eso). Add la pone con el reloj de la Terminal.</summary>
        public DateTimeOffset QuietSince { get; set; } = DateTimeOffset.Now;
        /// <summary>Cuándo pedirle que siga, si su último turno se cortó por el límite de uso; null, nada programado.</summary>
        public DateTimeOffset? ContinueAt { get; set; }
        /// <summary>A la hora de seguir había algo escrito sin enviar en su caja: no se le pidió y la franja lo dice.</summary>
        public bool ContinueSkipped { get; set; }
    }

    /// <summary>
    /// Cuántos bloques de una sesión se dibujan: los últimos. Con todos, cada cambio volvía a acomodar la sesión entera y
    /// una sesión larga (cientos de pasos) se ponía lenta. Los de antes se ven con «Ver los anteriores». Cuentan solo los
    /// sueltos: los de un subagente van dentro de su paso (StartFor).
    /// </summary>
    const int ShownBlocks = 150;
    /// <summary>Cuántos bloques de más se juntan antes de dejar de dibujar los de arriba (para no hacerlo en cada cambio).</summary>
    const int TrimSlack = 50;
    /// <summary>Cuántos se dibujan al abrir una sesión, y cuántos más cada vez que se sube hasta cerca de los primeros.</summary>
    internal const int BlockBatch = 40;

    /// <summary>
    /// Desde dónde dibujar para que se vean los últimos count bloques sueltos antes de end (sin end, hasta el final). Los
    /// de un subagente (con Parent) se dibujan dentro de su paso y no cuentan: si contaran, un subagente con muchos pasos
    /// dejaba fuera de la ventana a su paso y a todo lo de antes, y la sesión se veía vacía.
    /// </summary>
    internal static int StartFor(IReadOnlyList<AgentBlock> blocks, int count, int end = -1)
    {
        var seen = 0;
        for (var i = (end < 0 ? blocks.Count : end) - 1; i >= 0; i--)
            if (blocks[i].Parent is null && ++seen == count) return i;
        return 0;
    }

    /// <summary>Cuántos bloques sueltos (sin los de un subagente) hay entre from y end.</summary>
    static int Loose(IReadOnlyList<AgentBlock> blocks, int from, int end)
    {
        var count = 0;
        for (var i = from; i < end; i++)
            if (blocks[i].Parent is null) count++;
        return count;
    }

    readonly List<Tab> _tabs = [];
    /// <summary>El primer bloque de la sesión elegida que se dibuja; arriba de él, el botón de los anteriores.</summary>
    int _shownFrom;
    Control? _earlier;
    TextBlock? _earlierLabel;
    /// <summary>Ya se pidió mirar si hacen falta más bloques de arriba.</summary>
    bool _earlierQueued;
    /// <summary>Lo que muestra la lista de cada pestaña, para rehacerla solo cuando cambia (no con cada pedazo de texto).</summary>
    readonly Dictionary<Tab, (bool Busy, bool Waiting, bool Running, bool Background, string Title, TurnStop? Stopped)> _tabState = [];
    readonly Dictionary<AgentBlock, Border> _views = [];
    /// <summary>Lo que se va escribiendo de una respuesta: se cambia solo el texto, sin rehacer el bloque.</summary>
    readonly Dictionary<AgentBlock, SelectableTextBlock> _live = [];
    /// <summary>Las respuestas que recibieron pedazos desde el último repintado (FlushLive).</summary>
    readonly HashSet<AgentBlock> _livePending = [];
    IDisposable? _liveTimer;
    /// <summary>Cada cuánto se repinta lo que va llegando (unas 10 veces por segundo se lee igual de fluido).</summary>
    static readonly TimeSpan LiveEvery = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Repinta las respuestas que siguen llegando, con lo que tienen ahora: enteras si son cortas o, si no, su final
    /// (LongText.LiveText). Acomodar decenas de miles de caracteres con cada pedazo trababa.
    /// </summary>
    void FlushLive()
    {
        _liveTimer = null;
        foreach (var block in _livePending)
            if (block.Open && _live.TryGetValue(block, out var text)) text.Text = LongText.LiveText(block.Text);
        _livePending.Clear();
    }

    readonly StackPanel _blocks = new() { Spacing = 6 };
    /// <summary>El tamaño elegido en Ajustes › Terminal agranda o achica los bloques enteros, como un zoom.</summary>
    readonly LayoutTransformControl _zoom = new();
    TerminalLook _look = TerminalLook.Load();
    /// <summary>Los colores del tema, antes de aplicarles el fondo y el color del texto de la Terminal.</summary>
    Ink? _theme;
    /// <summary>La franja de «esta sesión terminó» de la pestaña que se ve.</summary>
    Grid _ended = new();
    readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly TextBox _input = new();
    readonly StackPanel _list = new() { Spacing = 1 };
    Ink _ink = Ink.For(false);
    Tab? _current;
    bool _creating = true;
    Border _send = new();
    TextBlock _context = new();
    Border _contextFill = new();
    Control _contextBox = new Panel();
    Border _interrupt = new();

    /// <summary>La lista de pestañas cambió (para la columna de la izquierda).</summary>
    public event Action? TabsChanged;

    /// <summary>Cambió el ancho de la lista (con descripción o solo íconos): la ventana vuelve a armar la columna.</summary>
    public event Action? ListChanged;

    public TerminalPane()
    {
        _zoom.Child = _blocks;
        _scroll.Content = new Border { Child = _zoom, Padding = new Thickness(20, 12, 20, 16) };
        _scroll.ScrollChanged += (_, e) =>
        {
            if (_earlier is null) return;
            // Se subió hasta cerca del primero (no es que el contenido haya cambiado de alto), o la ventana se agrandó.
            var up = e.OffsetDelta.Y < 0 && e.ExtentDelta.Y == 0 && e.ViewportDelta.Y == 0 && _scroll.Offset.Y < _scroll.Viewport.Height;
            if (up || e.ViewportDelta.Y != 0) QueueEarlier(up);
        };
        WatchMcpNames();
        _input.AddHandler(KeyDownEvent, OnInputKey, RoutingStrategies.Tunnel);
        // Pegar desde el menú de la caja pasa por lo mismo que Ctrl+V: un texto largo entra como «[Texto #1 · 240 líneas]».
        _input.AddHandler(TextBox.PastingFromClipboardEvent, (_, e) =>
        {
            if (_current is not { Shell: null } tab) return;
            e.Handled = true;
            _ = PasteIntoComposerAsync(tab);
        });
        // En la caja de un agente, la flecha de enviar aparece con algo escrito (TerminalPane.Composer.cs). Y con «@», la
        // lista de especialistas.
        _input.TextChanged += (_, _) =>
        {
            _composerText?.Invoke();
            UpdateMentions();
        };
        // La lista de @ sigue al cursor: si sale del @ que se escribía, se cierra.
        _input.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.CaretIndexProperty) UpdateMentions();
        };
        // Ctrl+T: la pestaña nueva, desde cualquier lado de la Terminal (la pantalla completa se lo pasa al programa). Esc,
        // mientras se dicta con el foco fuera de la caja (en el micrófono), cancela el dictado.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && DictatingHere && _dictation == Dictation.Listening)
            {
                e.Handled = true;
                CancelVoice();
                return;
            }
            // F2: el nombre de la pestaña que se ve (TerminalPane.Names.cs).
            if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None && !_creating && _current is { } named)
            {
                e.Handled = true;
                StartNaming(named);
                return;
            }
            if (e.Key != Key.T || e.KeyModifiers != KeyModifiers.Control) return;
            e.Handled = true;
            ShowNew();
        });
        ApplyLook();
        Build();
        SizeChanged += (_, _) => FitShellSoon();
        WatchIdle();
    }

    bool _fitPending;

    /// <summary>Al cambiar el tamaño el panel se acomoda varias veces seguidas: la consola cambia una vez, al final.</summary>
    void FitShellSoon()
    {
        if (_fitPending || _current?.Shell is null) return;
        _fitPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _fitPending = false;
            FitShell();
        }, DispatcherPriority.Background);
    }

    public void SetInk(Ink ink)
    {
        if (ReferenceEquals(ink, _theme)) return;
        _theme = ink;
        _ink = _look.Apply(ink);
        Build();
        RenderList();
    }

    /// <summary>La letra de las sesiones (Ajustes › Terminal).</summary>
    FontFamily Mono => _look.Mono;

    /// <summary>El ancho de la columna de la izquierda: con descripción o solo los íconos.</summary>
    public double ListWidth => _look.IconsOnly ? 64 : _projects.ListWidth;

    void ApplyLook()
    {
        Animate = _look.Animate;
        var scale = _look.Size / TerminalLook.DefaultSize;
        _zoom.LayoutTransform = new ScaleTransform(scale, scale);
        if (_theme is { } theme) _ink = _look.Apply(theme);
    }

    public void FocusInput()
    {
        if (_screen is { } screen) screen.Focus();
        else if (!_creating) _input.Focus();
    }

    /// <summary>
    /// Al cerrar la Console: las pestañas se anotan para la próxima vez, ningún Claude Code queda corriendo, ni una
    /// preparación de worktree (cancelarla detiene su árbol de procesos en el momento), y se detiene el reloj de las
    /// sesiones quietas (TerminalPane.Idle.cs).
    /// </summary>
    public void CloseAll()
    {
        StopIdle();
        foreach (var prep in _preparing.Values) prep.Cancel.Cancel();
        _preparing.Clear();
        SaveOpen();
        _closedAll = true;
        foreach (var tab in _tabs)
        {
            tab.Agent.Dispose();
            tab.Shell?.Dispose();
        }
        _tabs.Clear();
        _tabState.Clear();
    }

    // ── Columna de la izquierda ─────────────────────────────────────────────────────────────

    /// <summary>«Terminal», el cambio de lista, los ajustes y el botón de sesión nueva (solo los botones, con la lista de íconos).</summary>
    public Control Header()
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = _look.IconsOnly ? new Thickness(0, 2, 0, 10) : new Thickness(8, 2, 6, 10) };
        if (!_look.IconsOnly)
            bar.Children.Add(new TextBlock
        {
            Text = L.T("Terminal"),
            FontFamily = Ink.Display,
            FontSize = 16,
            FontWeight = FontWeight.SemiBold,
            Foreground = _ink.Text,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var add = Round(Icons.Plus, L.T("Nueva pestaña (Ctrl+T)"), ShowNew);
        add.Width = 28;
        add.Height = 28;
        add.CornerRadius = new CornerRadius(8);
        _addButton = add;
        var buttons = HeaderButtons(add);
        Grid.SetColumn(buttons, _look.IconsOnly ? 0 : 1);
        if (_look.IconsOnly) Grid.SetColumnSpan(buttons, 2);
        bar.Children.Add(buttons);
        return bar;
    }

    /// <summary>Las pestañas, agrupadas por proyecto.</summary>
    public Control List => _list;

    /// <summary>Una pestaña en la lista, en una línea: su marca, el nombre, lo que la describe (más chico) y su punto.</summary>
    Control TabItem(Tab tab)
    {
        var current = tab == _current && !_creating;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("20,*,Auto"), Height = 34 };
        var claude = tab.Shell is null && tab.Agent.Options.Kind == AgentKinds.Claude;
        var kind = Ui.Text(KindMark(tab), 11, claude ? _ink.Accent : _ink.Tertiary, family: Mono);
        kind.HorizontalAlignment = HorizontalAlignment.Center;
        kind.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(kind);
        var text = new TextBlock
        {
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(9, 0, 6, 0),
            FontFamily = Ink.Sans,
            Inlines =
            [
                new Run(Title(tab)) { FontSize = 13.5, FontWeight = FontWeight.Medium, Foreground = _ink.Text },
                new Run("  " + Describe(tab)) { FontSize = 12, Foreground = _ink.Tertiary },
            ],
        };
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var dot = new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Margin = new Thickness(4, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Dot(tab),
        };
        if (Busy(tab)) Pulse(dot);
        Grid.SetColumn(dot, 2);
        row.Children.Add(dot);
        var item = Ui.Press(row, () => Select(tab), current ? null : (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, Title(tab));
        item.Padding = new Thickness(8, 0);
        item.CornerRadius = new CornerRadius(9);
        if (current) item.Background = _ink.Pill;
        ToolTip.SetTip(item, $"{Title(tab)} · {Describe(tab)}");
        Renames(item, tab);
        return item;
    }

    static bool Waiting(AgentTranscript t) => t.Blocks.Any(b => b.Kind == AgentBlockKind.Permission && b.Answer is null);

    /// <summary>El título de una pestaña: el nombre que le puso la persona o, si no, el automático.</summary>
    static string Title(Tab tab) => tab.Agent.Name ?? AutoTitle(tab);

    /// <summary>El principio de su primer pedido (solo el principio: el pedido puede ser un texto enorme y esto se pide en cada dibujo de la lista).</summary>
    static string AutoTitle(Tab tab) => tab.Shell is { } shell ? ShellTitle(shell) :
        tab.Agent.Transcript.Blocks.FirstOrDefault(b => b.Kind == AgentBlockKind.Ask)?.Text is { Length: > 0 } ask
            && (ask.Length > 200 ? ask[..200] : ask).ReplaceLineEndings(" ") is { Length: > 0 } first
            ? first : "Claude Code";

    static string Describe(Tab tab) => tab.Shell is { } shell ? ShellDescribe(shell) :
        string.Join(" · ", new[] { tab.Account, ModelLabel(tab.Agent.Options.Model), tab.Agent.Options.Effort }.Where(s => !string.IsNullOrEmpty(s)));

    static string ModelLabel(string? model) => model is null ? L.T("modelo por defecto") : Format.ModelChoice(model);

    internal void Select(Tab tab)
    {
        if (_current is { } previous)
        {
            previous.Draft = _input.Text ?? "";
            // Desde ahora no se ve: cuenta como quieta para pausarla sola (TerminalPane.Idle.cs).
            previous.QuietSince = Clock();
        }
        _current = tab;
        tab.Unseen = false;
        _creating = false;
        _input.Text = tab.Draft;
        Build();
        WatchStepProgress();
        RenderList();
        _input.Focus();
        // Se pausó sola: al volver a ella se retoma, sin pedirlo.
        Wake(tab);
        SaveOpen();
    }

    /// <summary>¿Hay algo que se perdería? Un agente con un turno en curso, esperando un permiso o con tareas en segundo plano; un comando corriendo.</summary>
    internal static bool IsWorking(Tab tab) => tab.Shell is { } shell
        ? shell.Running && shell.Transcript.Busy
        : tab.Agent.Running && (tab.Agent.Transcript.Busy || Waiting(tab.Agent.Transcript) || tab.Agent.Transcript.BackgroundTasks > 0);

    /// <summary>Cuántas pestañas se detendrían al cerrar la ventana.</summary>
    public int WorkingCount => _tabs.Count(IsWorking);

    /// <summary>El botón de cerrar: si la pestaña está trabajando, pregunta antes de detenerla.</summary>
    internal async void RequestClose(Tab tab)
    {
        if (IsWorking(tab))
        {
            var (who, what) = tab.Shell is { } shell
                ? (shell.Shell.Label, L.T("Sigue corriendo un comando en «{0}». Si cierra la pestaña, se detiene.", tab.Project))
                : (AgentKinds.Label(tab.Agent.Options.Kind), WorkingText(tab));
            if (!await ConfirmCard.Ask(this, _ink, L.T("¿Detener {0} y cerrar?", who), what, L.T("Detener y cerrar"), L.T("Seguir trabajando"))) return;
        }
        if (_tabs.Contains(tab)) CloseTab(tab);
    }

    /// <summary>Qué se cortaría al cerrar: el turno ya pudo terminar y dejar algo corriendo aparte, y eso no se ve en la pantalla.</summary>
    static string WorkingText(Tab tab)
    {
        var t = tab.Agent.Transcript;
        if (t.Busy || Waiting(t)) return L.T("Sigue trabajando en «{0}». Si cierra la pestaña, se detiene y lo que estaba haciendo queda a medias.", tab.Project);
        return t.BackgroundTasks == 1
            ? L.T("Dejó una tarea corriendo en segundo plano en «{0}». Si cierra la pestaña, se corta.", tab.Project)
            : L.T("Dejó {0} tareas corriendo en segundo plano en «{1}». Si cierra la pestaña, se cortan.", t.BackgroundTasks, tab.Project);
    }

    void CloseTab(Tab tab)
    {
        // La preparación de su worktree, si seguía: se corta (con todo lo que abrió) y se espera a que termine de cortarse.
        Task? preparing = null;
        if (_preparing.Remove(tab, out var prep))
        {
            prep.Cancel.Cancel();
            preparing = prep.Run;
        }
        tab.Agent.Dispose();
        tab.Shell?.Dispose();
        // Su worktree de sesión, si no dejó nada y ninguna otra pestaña lo usa, se borra (con lo hecho, queda).
        var folder = tab.Agent.Options.Folder;
        if (tab.OwnWorktree && !_tabs.Any(t => t != tab && string.Equals(t.Agent.Options.Folder, folder, StringComparison.OrdinalIgnoreCase)))
            _ = Task.Run(async () =>
            {
                if (preparing is not null) await Task.WhenAny(preparing, Task.Delay(TimeSpan.FromSeconds(15)));
                await Task.Delay(1500); // que el agente suelte la carpeta
                await SessionWorktrees.RemoveIfUnusedAsync(folder);
            });
        var index = _tabs.IndexOf(tab);
        _tabs.Remove(tab);
        _tabState.Remove(tab);
        if (_current == tab)
        {
            _current = _tabs.Count == 0 ? null : _tabs[Math.Clamp(index, 0, _tabs.Count - 1)];
            _creating = _current is null;
            _input.Text = _current?.Draft ?? "";
        }
        Build();
        RenderList();
        TabsChanged?.Invoke();
        SaveOpen();
    }

    // ── La sesión ───────────────────────────────────────────────────────────────────────────

    void Build()
    {
        BuildView();
        // Con el panel afuera (el Navegador al lado), la Console pone el nuevo (o lo quita) después del Navegador.
        if (_sideOutside) SideChanged?.Invoke();
    }

    void BuildView()
    {
        (_input.Parent as Panel)?.Children.Remove(_input);
        Children.Clear();
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        StopSide();
        _side = null;
        _sideEdge = null;
        _views.Clear();
        _live.Clear();
        _earlier = null;
        _screen = null;
        _blocks.Children.Clear();
        // Con un fondo propio, la Terminal lo pinta (tapa la escena del tema); si no, se ve el de la ventana.
        Background = _look.OwnBackground ? _ink.Surface : null;
        if (_creating || _current is null)
        {
            Children.Add(EmptyState());
            return;
        }
        if (_current.Shell is not null)
        {
            BuildShell(_current);
            return;
        }
        // Acoplada en el editor: sin la cabecera de la sesión ni el panel de la derecha (TerminalPane.Dock.cs).
        RowDefinitions = new RowDefinitions(_docked ? "0,*,Auto" : "46,*,Auto");
        _side = _projects.PanelOpen && !_docked ? SidePanel(_current) : null;
        ColumnDefinitions = new ColumnDefinitions(_side is not null && !_sideOutside ? "*,Auto" : "*");
        if (_side is not null && !_sideOutside) PutSideInside(_side);
        if (!_docked) Children.Add(SessionHeader(_current));
        Grid.SetRow(_scroll, 1);
        Children.Add(_scroll);
        var composer = Composer(_current);
        Grid.SetRow(composer, 2);
        Children.Add(composer);
        var blocks = _current.Agent.Transcript.Blocks;
        _shownFrom = StartFor(blocks, BlockBatch);
        ShowBlocks(blocks);
        PaintStatus();
        AddPreview(_current);
        Dispatcher.UIThread.Post(() =>
        {
            _scroll.ScrollToEnd();
            FillWithEarlier();
        }, DispatcherPriority.Background);
    }

    /// <summary>Dibuja los bloques desde _shownFrom y, si hay de antes, el botón para verlos.</summary>
    void ShowBlocks(IReadOnlyList<AgentBlock> blocks)
    {
        _views.Clear();
        _live.Clear();
        _blocks.Children.Clear();
        _earlier = Loose(blocks, 0, _shownFrom) > 0 ? Earlier(blocks) : null;
        if (_earlier is not null) _blocks.Children.Add(_earlier);
        for (var i = _shownFrom; i < blocks.Count; i++)
            if (blocks[i].Parent is null) _blocks.Children.Add(View(blocks[i], appear: false));
        if (blocks.Count == 0) _blocks.Children.Add(Starting());
    }

    void QueueEarlier(bool near)
    {
        if (_earlierQueued) return;
        _earlierQueued = true;
        // Después de acomodar: agregar bloques mientras el contenido avisa que se movió lo acomodaría dos veces.
        Dispatcher.UIThread.Post(() =>
        {
            _earlierQueued = false;
            if (near) ShowEarlier();
            FillWithEarlier();
        }, DispatcherPriority.Background);
    }

    /// <summary>Si los bloques dibujados no llenan la vista (no habría cómo subir), dibuja más.</summary>
    void FillWithEarlier()
    {
        while (_earlier is not null && _scroll.Viewport.Height > 0 && _scroll.Extent.Height <= _scroll.Viewport.Height && ShowEarlier()) { }
    }

    /// <summary>
    /// Dibuja otra tanda de bloques de arriba sin tocar los que ya están (siguen su selección y lo desplegado) y sin mover lo
    /// que se está leyendo.
    /// </summary>
    bool ShowEarlier()
    {
        if (_earlier is null || _creating || _current is not { Shell: null } tab) return false;
        var blocks = tab.Agent.Transcript.Blocks;
        var before = _shownFrom;
        if (before <= 0 || before >= blocks.Count) return false;
        _scroll.UpdateLayout();
        var (extent, offset) = (_scroll.Extent.Height, _scroll.Offset);
        _shownFrom = StartFor(blocks, BlockBatch, before);
        var more = new List<Control>();
        for (var i = _shownFrom; i < before; i++)
            if (blocks[i].Parent is null) more.Add(View(blocks[i], appear: false));
        _blocks.Children.InsertRange(_blocks.Children.IndexOf(_earlier) + 1, more);
        // Un grupo de pasos MCP que estaba cortado: su encabezado ahora es otro, más arriba.
        if (McpRun(blocks[before]) is { } run && run[0] != blocks[before])
        {
            Redraw(blocks[before]);
            RefreshMcpRun(run, appear: false);
        }
        // El botón sigue siendo el mismo, así no pierde el foco; sin más de antes, se va.
        if (Loose(blocks, 0, _shownFrom) is var left and > 0) _earlierLabel!.Text = EarlierText(left);
        else
        {
            _blocks.Children.Remove(_earlier);
            _earlier = null;
        }
        _scroll.UpdateLayout();
        _scroll.Offset = offset.WithY(offset.Y + _scroll.Extent.Height - extent);
        return true;
    }

    static string EarlierText(int count) => L.T("Ver los {0} bloques anteriores", count);

    /// <summary>«Ver los N anteriores» (los sueltos, los que se ven): dibuja otra tanda de arriba. Al subir también se ven solos.</summary>
    Control Earlier(IReadOnlyList<AgentBlock> blocks)
    {
        var label = _earlierLabel = Ui.Text(EarlierText(Loose(blocks, 0, _shownFrom)), 12, _ink.Tertiary);
        var press = Ui.Press(label, () => ShowEarlier(), (b, on) => label.Foreground = on ? _ink.Secondary : _ink.Tertiary, L.T("Ver los bloques anteriores"));
        press.HorizontalAlignment = HorizontalAlignment.Center;
        press.Padding = new Thickness(10, 4);
        press.Margin = new Thickness(0, 2, 0, 6);
        press.CornerRadius = new CornerRadius(8);
        return press;
    }

    /// <summary>Con la sesión al final, los bloques de arriba que sobran dejan de dibujarse (siguen con «Ver los anteriores»).</summary>
    void TrimBlocks(IReadOnlyList<AgentBlock> blocks)
    {
        if (Loose(blocks, _shownFrom, blocks.Count) <= ShownBlocks + TrimSlack) return;
        var from = StartFor(blocks, ShownBlocks);
        var gone = new List<Control>();
        for (var i = _shownFrom; i < from; i++)
        {
            if (!_views.Remove(blocks[i], out var view)) continue;
            _live.Remove(blocks[i]);
            gone.Add(view);
        }
        if (_earlier is not null) gone.Add(_earlier);
        _blocks.Children.RemoveAll(gone);
        _shownFrom = from;
        _earlier = Earlier(blocks);
        _blocks.Children.Insert(0, _earlier);
        // Un grupo de pasos MCP que quedó cortado: el primero que se ve pasa a ser su encabezado.
        if (_shownFrom < blocks.Count && McpRun(blocks[_shownFrom]) is { } run) RefreshMcpRun(run, appear: false);
    }

    /// <summary>La posición del bloque en la sesión (se busca desde el final: lo que cambia suele ser lo último).</summary>
    static int IndexOf(IReadOnlyList<AgentBlock> blocks, AgentBlock block)
    {
        for (var i = blocks.Count - 1; i >= 0; i--)
            if (ReferenceEquals(blocks[i], block)) return i;
        return -1;
    }

    /// <summary>Si cambió lo que la lista muestra de la pestaña (su punto, su título). Lo recuerda para la próxima.</summary>
    bool ListStateChanged(Tab tab)
    {
        var t = tab.Agent.Transcript;
        // Los permisos y por qué se detuvo no van en la lista, pero los teléfonos se enteran con ella (SessionsChanged).
        var state = (t.Busy, Waiting(t), tab.Agent.Running, t.BackgroundTasks > 0, Title(tab) + " · " + Describe(tab) + " · " + tab.Agent.PermissionMode, t.Stopped);
        if (_tabState.TryGetValue(tab, out var before) && before == state) return false;
        _tabState[tab] = state;
        return true;
    }

    Control Starting()
    {
        var hint = Ui.Text(L.T("Escriba lo que necesita. Los pasos, los cambios y los permisos se muestran aquí, en bloques."), 13, _ink.Tertiary);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(4, 8);
        return hint;
    }

    void OnInputKey(object? sender, KeyEventArgs e)
    {
        if (_current?.Shell is { } shell && !_creating)
        {
            e.Handled = ShellKey(shell, e);
            return;
        }
        // Mientras se dicta, Esc cancela; Intro no envía y Ctrl+V no pega (la caja espera lo oído).
        if (DictatingHere)
        {
            if (e.Key == Key.Escape && _dictation == Dictation.Listening) CancelVoice();
            if (e.Key is Key.Escape or Key.Enter || (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control)) e.Handled = true;
            return;
        }
        // Con la lista de @ a la vista, las flechas, Intro, Tab y Esc son de ella.
        if (MentionKey(e))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _current is { } tab && tab.Agent.Transcript.Busy)
        {
            e.Handled = true;
            tab.Agent.Interrupt();
            return;
        }
        // Ctrl+V: con una imagen en el portapapeles, va con el pedido («[Imagen #1]»); si no, se pega el texto.
        if (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control && _current is { Shell: null } pasting)
        {
            e.Handled = true;
            _ = PasteIntoComposerAsync(pasting);
            return;
        }
        if (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return;
        e.Handled = true;
        var now = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (now && string.IsNullOrWhiteSpace(_input.Text)) HurryWaiting();
        else Submit(now);
    }

    /// <summary>now: que el agente lo lea ya, sin esperar a que termine el turno.</summary>
    void Submit(bool now = false)
    {
        if (_current?.Shell is { } shell)
        {
            SubmitShell(shell);
            return;
        }
        // Mientras se dicta, no: la caja espera lo oído (la flecha y el Intro no envían).
        if (DictatingHere) return;
        // Una corrida que se mira en vivo: el especialista sigue trabajando en su proceso; lo escrito queda en la caja.
        if (_current is { WatchRun: not null } watching)
        {
            OnChanged(watching, [watching.Agent.Transcript.Notice(L.T("El especialista sigue trabajando: podrá escribirle cuando termine."))]);
            return;
        }
        if (_current is not { } tab) return;
        var text = _input.Text?.Trim() ?? "";
        if (tab.Agent.Ended && !text.StartsWith('/'))
        {
            // No se manda a ningún lado: se retoma y lo escrito sigue en la caja, para enviarlo con otro Intro.
            Reopen(tab);
            return;
        }
        if (text.Length == 0) return;
        // Los comandos de la Terminal: /resume abre el historial, /clear y /new una pestaña nueva como esta.
        if (Command(tab, text))
        {
            _input.Text = "";
            return;
        }
        if (!tab.Agent.Running) return;
        _input.Text = "";
        var images = tab.Images.Where((_, i) => text.Contains($"[Imagen #{i + 1}]", StringComparison.Ordinal)).ToList();
        tab.Images.Clear();
        // Los textos largos pegados vuelven a su lugar (los de las marcas que siguen en la caja). Las menciones (@, #) se
        // buscan en lo que escribió la persona, no dentro de lo pegado.
        var typed = text;
        text = LongText.ExpandPastes(text, tab.Pastes);
        tab.Pastes.Clear();
        var ask = Ask(tab, text, typed, images);
        if (now) Hurry(tab, ask);
        Dispatcher.UIThread.Post(_scroll.ScrollToEnd, DispatcherPriority.Background);
    }

    /// <summary>
    /// Un pedido de la persona, escrito aquí o en un teléfono. typed: lo que escribió ella, sin lo que vino pegado. Devuelve su
    /// bloque; null si la sesión no lo recibió.
    /// </summary>
    AgentBlock? Ask(Tab tab, string text, string typed, IReadOnlyList<AgentImage> images, string? note = null)
    {
        // La persona le escribió: ya no se le pide que siga cuando se reinicie el límite (TerminalPane.Idle.cs).
        CancelContinue(tab);
        // Con el especialista elegido en la caja, la nota de trabajar como él (una vez por cambio); con @especialista, la de
        // pasarle la tarea (a su subagente, si la sesión lo tiene); con #sesión o lo que se le trajo con «Enviar a…», el
        // contexto de esas sesiones. La persona no ve las notas, sí lo que escribió.
        var ask = tab.Agent.Send(text, images, note + SpecialistNotes(tab, typed) + SessionContext(tab, typed));
        tab.AutoMessages = 0; // la persona habló: los mensajes de otras sesiones pueden volver a entrar solos
        TitleFirstAsk(tab, text);
        return ask;
    }

    /// <summary>Llegaron eventos de una sesión: se cambian solo sus bloques (y la lista, si cambió su estado).</summary>
    internal void OnChanged(Tab tab, IReadOnlyList<AgentBlock> changed)
    {
        // Lo que corre cambia con los pasos y los turnos, no con cada pedazo de texto (sin bloques: el segundo plano).
        if (changed.Count == 0 || changed.Any(b => b.Kind is not (AgentBlockKind.Say or AgentBlockKind.Think))) PaintInFlight();
        NoticeFinished(tab);
        TellTalk(tab);
        TellTasks(tab);
        KeepName(tab);
        SendHurried(tab, changed);
        // Claude Code le dio su sesión: se anota, para retomarla aunque la Console no se cierre bien.
        if (tab.Agent.Transcript.SessionId is { } session && session != tab.SavedSession)
        {
            SaveOpen();
            SessionsChanged?.Invoke(); // con ella se reconocen sus permisos
        }
        // Cambió de modelo con /model en la caja.
        else if (tab.SavedModel != tab.Agent.ChosenModel && changed.Any(b => b.Kind == AgentBlockKind.Done)) SaveOpen();
        // Al terminar un turno pudo cambiar el repositorio (archivos editados, un commit).
        if (changed.Any(b => b.Kind == AgentBlockKind.Done))
        {
            // Terminó sin que la persona la mirara: queda marcada hasta que la abra.
            if (tab != _current || _creating) tab.Unseen = true;
            RefreshGit(tab.Agent.Options.Folder, force: true);
            if (tab == _current && !_creating && _projects.PanelOpen && _projects.PanelTab is not ("procesos" or "avance")) LoadSide(tab);
            // Terminó su turno: el mensaje de otra sesión que esperaba, ahora (TerminalPane.Sessions.cs).
            Dispatcher.UIThread.Post(() => Pump(tab), DispatcherPriority.Background);
            // Si se cortó por el límite de uso, a qué hora pedirle que siga (TerminalPane.Idle.cs).
            ScheduleContinue(tab);
        }
        // Empezó o terminó un turno: el reloj para pausarla sola cuenta desde ahora.
        if (changed.Any(b => b.Kind is AgentBlockKind.Done or AgentBlockKind.Ask)) tab.QuietSince = Clock();
        // La lista se rehace solo si cambió lo que muestra de la pestaña: con cada pedazo de texto la rehacía entera.
        var listChanged = ListStateChanged(tab);
        if (tab == _current && !_creating) _paintMode?.Invoke();
        if (tab != _current || _creating)
        {
            if (listChanged) RenderList();
            return;
        }
        var blocks = tab.Agent.Transcript.Blocks;
        var atEnd = _scroll.Offset.Y >= _scroll.Extent.Height - _scroll.Viewport.Height - 40;
        if (changed.Count > 0 && _blocks.Children.Count == 1 && _views.Count == 0 && _earlier is null) _blocks.Children.Clear();
        foreach (var block in InLanes(tab.Agent.Transcript, changed))
        {
            if (_live.ContainsKey(block) && block.Open)
            {
                // Lo que va llegando se pinta junto, cada LiveEvery: antes se volvía a acomodar el texto entero con cada pedazo.
                _livePending.Add(block);
                _liveTimer ??= DispatcherTimer.RunOnce(FlushLive, LiveEvery);
                continue;
            }
            var old = _views.GetValueOrDefault(block);
            // Un bloque de arriba de los que se dibujan (el resultado de un paso viejo): se verá al pedir los anteriores.
            if (old is null && _shownFrom > 0 && IndexOf(blocks, block) is var at and >= 0 && at < _shownFrom) continue;
            var view = View(block, appear: old is null);
            if (old is not null && _blocks.Children.IndexOf(old) is var index and >= 0) _blocks.Children[index] = view;
            else _blocks.Children.Add(view);
        }
        // Bloques que ya no están en la sesión.
        if (_views.Count > 0)
        {
            var present = blocks.ToHashSet();
            foreach (var gone in _views.Keys.Where(b => !present.Contains(b)).ToList())
            {
                _blocks.Children.Remove(_views[gone]);
                _views.Remove(gone);
                _live.Remove(gone);
            }
        }
        // Los grupos de pasos MCP: el que suma un paso, el que termina o el que se resume al pasar a otra cosa.
        if (changed.Count > 0) RefreshMcpRuns(blocks, changed);
        // Un comando que quedó en segundo plano: su avance, en su paso.
        WatchStepProgress();
        if (atEnd) TrimBlocks(blocks);
        PaintStatus();
        // Sin bloques (llegó el uso o el contexto) no se rehace: con cada línea del stream la rehacía y el botón bajo el
        // puntero se destruía (parpadeaba y se perdía el clic). Si cambió el modelo, lo nota ListStateChanged.
        if (listChanged || changed.Any(b => b.Kind is AgentBlockKind.Ask or AgentBlockKind.Done or AgentBlockKind.Permission or AgentBlockKind.Notice))
            RenderList();
        if (atEnd) Dispatcher.UIThread.Post(_scroll.ScrollToEnd, DispatcherPriority.Background);
    }

    /// <summary>Un cuadro de texto sin fondo ni borde propios, con la letra y los colores de la Terminal.</summary>
    void Plain(TextBox box)
    {
        box.Padding = new Thickness(0);
        box.FontFamily = Mono;
        box.Foreground = _ink.Text;
        box.CaretBrush = _ink.Accent;
        box.SelectionBrush = Ui.Translucent(_ink.Accent, 0.35);
        box.VerticalContentAlignment = VerticalAlignment.Center;
        Ui.Bare(_ink, box);
    }

    /// <summary>El buscador de los menús y del panel de la derecha: la píldora con la lupa y la letra chica.</summary>
    (Panel Field, TextBox Box) SearchBox(string hint, string text = "")
    {
        var box = new TextBox { Text = text, PlaceholderText = hint, MinHeight = 0 };
        Plain(box);
        box.FontFamily = Ink.Sans;
        box.FontSize = 12.5;
        box.Padding = new Thickness(30, 6, 8, 6);
        return (Ui.SearchField(_ink, box, _ink.Pill), box);
    }

    // ── Animaciones ─────────────────────────────────────────────────────────────────────────

    /// <summary>Aparece subiendo un poco y aclarándose (lo que llega no salta de golpe).</summary>
    static void Appear(Control view)
    {
        view.Opacity = 0;
        view.RenderTransform = TransformOperations.Parse("translateY(6px)");
        view.Transitions =
        [
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new Avalonia.Animation.Easings.CubicEaseOut() },
            new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new Avalonia.Animation.Easings.CubicEaseOut() },
        ];
        view.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            view.Opacity = 1;
            view.RenderTransform = TransformOperations.Identity;
        }, DispatcherPriority.Render);
    }

    /// <summary>Late suave mientras está vivo (pensando, trabajando); se detiene al salir de la pantalla.</summary>
    static void Pulse(Control control)
    {
        if (!Animate) return;
        Loop(control, new Animation
        {
            Duration = TimeSpan.FromMilliseconds(1100),
            IterationCount = IterationCount.Infinite,
            PlaybackDirection = PlaybackDirection.Alternate,
            Easing = new Avalonia.Animation.Easings.SineEaseInOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 0.35) } },
            },
        });
    }

    /// <summary>Un arco que gira: el paso está trabajando.</summary>
    Control Spinner()
    {
        var spin = new RotateTransform();
        var arc = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M12,4 A8,8 0 1 1 4,12"),
            Stroke = _ink.Accent,
            StrokeThickness = 2.4,
            StrokeLineCap = PenLineCap.Round,
            Width = 24,
            Height = 24,
            RenderTransform = spin,
        };
        var box = new Viewbox { Width = 13, Height = 13, Child = arc };
        if (Animate)
            box.AttachedToVisualTree += (_, _) =>
            {
                var stop = new CancellationTokenSource();
                box.DetachedFromVisualTree += (_, _) => stop.Cancel();
                _ = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(900),
                    IterationCount = IterationCount.Infinite,
                    Children =
                    {
                        new KeyFrame { Cue = new Cue(0), Setters = { new Setter(RotateTransform.AngleProperty, 0d) } },
                        new KeyFrame { Cue = new Cue(1), Setters = { new Setter(RotateTransform.AngleProperty, 360d) } },
                    },
                    // Se anima el arco (un Visual): Avalonia aplica el ángulo a su RenderTransform.
                }.RunAsync(arc, stop.Token);
            };
        return box;
    }

    static void Loop(Control control, Animation animation)
    {
        CancellationTokenSource? stop = null;
        void Start()
        {
            stop?.Cancel();
            stop = new CancellationTokenSource();
            _ = animation.RunAsync(control, stop.Token);
        }
        control.AttachedToVisualTree += (_, _) => Start();
        control.DetachedFromVisualTree += (_, _) => stop?.Cancel();
    }

    /// <summary>En la lista de permisos, la opción de seguir a la sesión (no es un modo de Claude Code).</summary>
    const string SessionModeChoice = "sesion";

    /// <summary>Lo que dice la etiqueta de permisos; siguiendo a la sesión, también el modo real en cuanto se conoce.</summary>
    static string ModeText(Tab tab)
    {
        var agent = tab.Agent;
        if (!tab.FollowsSession) return ModeLabel(agent.PermissionMode ?? "default");
        return agent.PermissionMode is { } mode ? $"{L.T("de la sesión")} · {ModeLabel(mode)}" : L.T("el de la sesión");
    }

    static string ModeLabel(string mode) => mode switch
    {
        "acceptEdits" => L.T("acepta ediciones"),
        "plan" => L.T("solo planifica"),
        "auto" => L.T("automático"),
        "default" or "" => L.T("pregunta antes"),
        _ => mode,
    };

    /// <summary>Una ruta larga se corta por el principio: lo que distingue es el final (el nombre de la carpeta).</summary>
    static string ShortPath(string path) => path.Length <= 56 ? path : "…" + path[^55..];

    /// <summary>Las cuentas con sesión iniciada: las de Ajustes y las carpetas ~/.claude* que tengan credenciales.</summary>
    static IReadOnlyList<Account> Accounts()
    {
        var settings = SettingsStore.Load();
        SettingsStore.DetectNew(settings);
        return settings.Accounts.Where(a => Credentials.Exists(a.ConfigDir)).ToList();
    }

    // ── Piezas ──────────────────────────────────────────────────────────────────────────────

    Border Round(string path, string name, Action onClick) => Ui.IconButton(_ink, path, name, onClick, 30, 14, 1.8);

    Border Pill(string text, IBrush background, IBrush foreground, Action onClick) =>
        Ui.Pill(text, background, foreground, onClick, 12.5, 28, 12, 0.86);

}

/// <summary>Lo último que se eligió en la sesión nueva de la Terminal (carpetas recientes, cuenta, modelo, esfuerzo, permisos).</summary>
sealed class TerminalRecents
{
    public List<string> Folders { get; set; } = [];
    public string? Account { get; set; }
    public string? Model { get; set; }
    public string? Effort { get; set; }
    public string? Mode { get; set; }
    /// <summary>Lo último que se abrió: «agente:claude», «agente:codex»… o el id de una terminal («powershell», «bash»…).</summary>
    public string? Kind { get; set; }
    /// <summary>El menú de la pestaña nueva se abre con más opciones (true) o compacto.</summary>
    public bool MoreOptions { get; set; }

    static string FilePath => DataFolder.In("terminal-recientes.json");

    /// <summary>Recuerda si el menú de la pestaña nueva queda con más opciones o compacto.</summary>
    public static void RememberMoreOptions(bool more)
    {
        var recents = Load();
        recents.MoreOptions = more;
        Save(recents);
    }

    static void Save(TerminalRecents recents)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(recents, CompactJson.Default.TerminalRecents));
        }
        catch (Exception) { }
    }

    public static TerminalRecents Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize(File.ReadAllText(FilePath), CompactJson.Default.TerminalRecents) ?? new();
        }
        catch (Exception) { }
        return new();
    }

    public static void Remember(AgentOptions o, string? kind = null)
    {
        var recents = Load();
        if (kind is not null) recents.Kind = kind;
        recents.Folders.RemoveAll(f => string.Equals(f, o.Folder, StringComparison.OrdinalIgnoreCase));
        recents.Folders.Insert(0, o.Folder);
        if (recents.Folders.Count > 12) recents.Folders.RemoveRange(12, recents.Folders.Count - 12);
        recents.Account = o.ConfigDir;
        recents.Model = o.Model;
        recents.Effort = o.Effort;
        recents.Mode = o.PermissionMode;
        Save(recents);
    }
}
