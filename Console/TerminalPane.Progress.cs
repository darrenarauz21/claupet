namespace Claupet;

using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;
using ShapePath = Avalonia.Controls.Shapes.Path;

/// <summary>
/// La vista Avance del panel de la derecha: cómo va todo lo que tiene porcentaje, sin tener que preguntarle al agente.
/// Junta las descargas de Claupet (modelo local, voces, extensiones, actualización), lo que el agente informa con
/// progress_update, lo que un script informa con cpt progress y los comandos en segundo plano (y de las terminales) que
/// imprimen su avance. Se lee cada 2 s mientras se ve; si nada cambió de forma, solo cambian las cifras y las barras, que
/// llegan al valor nuevo con una transición. Cada trabajo es una fila sin caja: ícono de origen, título, chip de estado,
/// barra de 3 px, una línea de detalle con el tiempo a la derecha y sus etapas. Lo de otras sesiones va agrupado por sesión.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Las barras de los pasos MCP: el mismo símbolo de Avance en el chat y en el panel.</summary>
    const string ProgressIcon = "M5,19 V14 M10,19 V9 M15,19 V12 M20,19 V5";
    /// <summary>Un comando en segundo plano: el indicador de una terminal.</summary>
    const string CommandIcon = "M4.5,6.5 L9.5,12 L4.5,17.5 M12,18 H19.5";
    /// <summary>El cuadrado del chip «Detenido».</summary>
    const string StoppedIcon = "M7.5,7.5 H16.5 V16.5 H7.5 Z";

    /// <summary>Por debajo de este ancho del panel, los chips de lo terminado muestran solo su ícono y la cuenta de etapas se oculta.</summary>
    internal const double ProgressNarrow = 260;
    /// <summary>Por debajo de este ancho del panel se oculta el título de la derecha de la barra.</summary>
    internal const double PanelTitleMin = 250;
    /// <summary>Con más etapas que estas, se ve una ventana de tres y se despliegan.</summary>
    internal const int StagesAll = 5;
    /// <summary>Cuánto se ve el final de un trabajo terminado (la barra llena, las etapas hechas) antes de recogerse.</summary>
    internal static readonly TimeSpan ProgressSettle = TimeSpan.FromMilliseconds(2100);
    /// <summary>Tres lecturas fallidas seguidas: el pie lo avisa.</summary>
    internal const int ProgressFailuresShown = 3;

    /// <summary>Algo con avance: qué es, cuánto va, cómo terminó, sus etapas, de qué pestaña es (si es de una), la clave de la sesión que lo informó y su carpeta.</summary>
    internal sealed record ProgressItem(string Key, string Title, string? Detail, double? Percent, string? Remaining, string State,
        string Source, IReadOnlyList<ProgressStage> Stages, Tab? Tab, DateTimeOffset Updated, string? Session = null, string? Folder = null);

    /// <summary>Lo que cambia en cada lectura de una fila, sin rehacerla.</summary>
    sealed class ProgressParts
    {
        public required Border Track;
        public required Border Fill;
        public TextBlock? ChipText;
        public required TextBlock Detail;
        public required TextBlock Right;
        public required Control Line;
        public required bool Estimate;
        public bool Indeterminate;
        /// <summary>La parte llena de la barra (0 a 100) que se ve, a la que va y la cifra a la vista.</summary>
        public double Share, Target, Shown;
        public DispatcherTimer? Count;
    }

    /// <summary>Un comando que se lee: su clave, su título, de qué pestaña es y su salida (un archivo o las últimas líneas).</summary>
    sealed record ProgressSource(string Key, string Title, Tab Tab, string? File, string? Text);

    DispatcherTimer? _progressTimer;
    /// <summary>Lo que se dibujó (en qué panel y con qué forma): si sigue igual, solo cambian los números.</summary>
    (StackPanel Body, string Key)? _progressShown;
    readonly Dictionary<string, ProgressParts> _progressParts = [];
    /// <summary>La fila de cada trabajo y la caja de sus etapas, para animar lo que sale, lo que se despliega y llevarlo a la vista.</summary>
    readonly Dictionary<string, Border> _progressRows = [];
    readonly Dictionary<string, Border> _progressStageBoxes = [];
    /// <summary>Lo que se dibujó la última vez, por clave: de ahí parten las transiciones al rehacer.</summary>
    Dictionary<string, ProgressItem> _progressPrev = [];
    /// <summary>La última lectura (pestaña y trabajos), para repintar sin leer de nuevo.</summary>
    (Tab Tab, IReadOnlyList<ProgressItem> Items)? _progressLast;
    /// <summary>Las etapas desplegadas, por clave del trabajo, mientras la Console siga abierta.</summary>
    readonly HashSet<string> _progressOpen = [];
    /// <summary>Lo que acaba de terminar bien: hasta cuándo se ve lleno antes de recogerse.</summary>
    readonly Dictionary<string, DateTimeOffset> _progressEnding = [];
    /// <summary>Lo que terminó de verse lleno: al rehacer, su barra y sus etapas se recogen con una transición.</summary>
    readonly HashSet<string> _progressCollapse = [];
    /// <summary>El alto de las etapas de un trabajo antes de desplegarlas o recogerlas, y el que se acaba de desplegar o recoger.</summary>
    readonly Dictionary<string, double> _progressResize = [];
    string? _progressToggled;
    /// <summary>Mientras salen filas (200 ms), no se rehace la lista.</summary>
    bool _progressLeaving;
    /// <summary>El trabajo que hay que llevar a la vista al pintar («Ver en Avance»).</summary>
    string? _progressFocus;
    int _progressFailures;
    TextBlock? _progressFoot;
    /// <summary>El último porcentaje que mostró cada comando: si sus últimas líneas no lo dicen, sigue el de antes.</summary>
    readonly Dictionary<string, double> _commandPercent = [];
    /// <summary>Un número propio para cada pestaña y cada comando de terminal: la clave de su fila, sin choques.</summary>
    readonly ConditionalWeakTable<object, string> _progressKeys = new();
    int _progressNext;

    string KeyOf(object owner) => _progressKeys.GetValue(owner, _ => (++_progressNext).ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Lo que ve la prueba: las filas de Avance, en orden.</summary>
    internal IReadOnlyList<ProgressItem> ProgressShown { get; private set; } = [];

    /// <summary>Lo que ve la prueba: si un trabajo que acaba de terminar se está viendo lleno, antes de recogerse.</summary>
    internal bool ProgressSettling(string key) => _progressEnding.ContainsKey(key);

    /// <summary>Lo que ve la prueba: el texto del pie (null si no hay pie, como en el estado vacío).</summary>
    internal string? ProgressFootText => _progressFoot?.Text;

    void StartProgress(Tab tab)
    {
        _sideBody.Spacing = 0; // las separaciones de la vista ya lo incluyen
        _progressFoot = null;
        ClearProgressDot(tab);
        ShowProgress(tab);
        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _progressTimer.Tick += (_, _) => ShowProgress(tab);
        _progressTimer.Start();
    }

    /// <summary>Toma lo que hay que leer (en el hilo de la interfaz), lo lee aparte y lo pinta si la vista sigue siendo la misma.</summary>
    void ShowProgress(Tab tab)
    {
        if (_sideGuard?.Held == true) return; // se intenta en la próxima vuelta
        var version = _sideVersion;
        var sources = ReadableOutputs();
        var board = ProgressBoard.Folder;
        _ = Task.Run(() =>
        {
            var entries = ProgressBoard.List(DateTimeOffset.Now, board);
            var read = sources.Select(s => (s, s.File is { } file ? ProgressParser.ReadTail(file) : ProgressParser.Parse(s.Text ?? ""))).ToList();
            return (entries, read);
        }).ContinueWith(task =>
        {
            if (!task.IsCompletedSuccessfully)
            {
                if (task.Exception is { } problem) ErrorLog.Write(problem);
                Dispatcher.UIThread.Post(() => { if (version == _sideVersion) ProgressReadFailed(tab); });
                return;
            }
            Dispatcher.UIThread.Post(() =>
            {
                if (version != _sideVersion) return;
                _progressFailures = 0;
                NoteProgress(task.Result.entries);
                PaintProgress(tab, ProgressItems(task.Result.entries, task.Result.read));
            });
        }, TaskScheduler.Default);
    }

    /// <summary>Una lectura que falló: a la tercera seguida, el pie lo avisa y la lista se queda con lo último leído.</summary>
    internal void ProgressReadFailed(Tab tab)
    {
        if (++_progressFailures < ProgressFailuresShown) return;
        if (_progressFoot is { } foot && _progressShown?.Body == _sideBody) PaintFoot(foot);
        else PaintProgress(tab, _progressLast?.Items ?? [], force: true);
    }

    /// <summary>Los comandos en segundo plano de cada sesión (su salida está en un archivo) y lo que corre en cada terminal.</summary>
    List<ProgressSource> ReadableOutputs()
    {
        var sources = new List<ProgressSource>();
        foreach (var t in _tabs)
        {
            if (t.Shell is { } shell)
            {
                if (shell.Transcript.Blocks.LastOrDefault(b => b.Running) is { } block)
                    sources.Add(new("shell-" + KeyOf(block), block.Command.ReplaceLineEndings(" ").Trim(), t, null,
                        string.Join("\n", block.Lines.TakeLast(40))));
                continue;
            }
            foreach (var (key, task, step, file) in BackgroundCommands(t))
            {
                var title = task.Description.Length > 0 ? task.Description : step.Text is { Length: > 0 } text ? text : Title(t);
                sources.Add(new(key, title, t, file, null));
            }
        }
        return sources;
    }

    /// <summary>
    /// Los comandos que una sesión dejó en segundo plano y siguen corriendo, con el paso que los lanzó y el archivo donde
    /// Claude Code guarda lo que imprimen. Los leen la pestaña Avance y el chat (TerminalPane.StepProgress.cs).
    /// </summary>
    IEnumerable<(string Key, AgentTask Task, AgentBlock Step, string File)> BackgroundCommands(Tab tab)
    {
        var transcript = tab.Agent.Transcript;
        foreach (var task in transcript.Tasks)
        {
            if (!task.Background || task.State != StepState.Running) continue;
            if (transcript.StepById(task.StepId) is not { } step || ProgressParser.CommandOutput(step.Output) is not { } file) continue;
            yield return ("command-" + KeyOf(tab) + "-" + task.Id, task, step, file);
        }
    }

    /// <summary>
    /// El porcentaje de un comando: el que acaba de leerse o, si sus últimas líneas no lo dicen, el último que dijo. Null
    /// si nunca dijo cuánto va.
    /// </summary>
    double? CommandPercent(string key, double? read)
    {
        if (read is { } now) return _commandPercent[key] = now;
        return _commandPercent.TryGetValue(key, out var before) ? before : null;
    }

    /// <summary>La pestaña de un trabajo del tablero: la de su sesión o, si es un script de fuera de la Terminal, la que trabaja en su carpeta.</summary>
    Tab? ProgressTab(ProgressEntry e)
    {
        var tab = e.Session is { } session ? _tabs.FirstOrDefault(t => t.Shell is null && t.Agent.Driver.CanvasKey == session) : null;
        if (tab is null && e.Session is null && e.Source == ProgressSources.Script && e.Folder is { } folder)
            tab = _tabs.FirstOrDefault(t => t.Shell is null && SameFolder(t.Agent.Options.Folder, folder));
        return tab;
    }

    /// <summary>Junta el tablero con lo leído de los comandos. Un comando que nunca dijo cuánto va no se muestra (está en Procesos).</summary>
    List<ProgressItem> ProgressItems(IReadOnlyList<ProgressEntry> entries, IReadOnlyList<(ProgressSource Source, ParsedProgress? Parsed)> read)
    {
        var items = new List<ProgressItem>();
        var now = DateTimeOffset.Now;
        foreach (var (source, parsed) in read)
        {
            if (CommandPercent(source.Key, parsed?.Percent) is not { } percent) continue;
            items.Add(new(source.Key, source.Title, parsed?.Line, percent, parsed?.Remaining, ProgressStates.Running, ProgressSources.Command, [], source.Tab, now));
        }
        // Los comandos que ya no corren se olvidan.
        foreach (var gone in _commandPercent.Keys.Except(read.Select(r => r.Source.Key)).ToList()) _commandPercent.Remove(gone);
        foreach (var e in entries)
            items.Add(new(e.Id, e.Title, e.Detail, e.Percent, e.Remaining, e.State, e.Source, e.Stages, ProgressTab(e), e.Updated, e.Session, e.Folder));
        return items;
    }

    // ── Grupos ─────────────────────────────────────────────────────────────────────────────

    /// <summary>De quién es un trabajo de otra sesión: su pestaña, una sesión cerrada, la carpeta de un script o nada.</summary>
    internal enum ProgressOwner { Session, Closed, Folder, Outside }

    /// <summary>Un grupo de Otras sesiones: de quién es, su pestaña o su carpeta, y sus trabajos.</summary>
    internal sealed record ProgressGroup(ProgressOwner Owner, Tab? Tab, string? Folder, IReadOnlyList<ProgressItem> Items);

    /// <summary>
    /// Lo de esta sesión primero, después las descargas de Claupet y al final lo de las otras sesiones, agrupado: una fila por
    /// pestaña, en el orden de las pestañas, y después las sesiones cerradas y los scripts sin sesión (por su carpeta).
    /// </summary>
    internal (List<ProgressItem> Mine, List<ProgressItem> Claupet, List<ProgressGroup> Others) ProgressGroups(Tab current, IReadOnlyList<ProgressItem> items)
    {
        static bool IsClaupet(ProgressItem i) => i.Tab is null && i.Source == ProgressSources.Download;
        var mine = items.Where(i => i.Tab == current).ToList();
        var claupet = items.Where(IsClaupet).ToList();
        var rest = items.Where(i => i.Tab != current && !IsClaupet(i)).ToList();
        var others = new List<ProgressGroup>();
        foreach (var tab in _tabs)
            if (rest.Where(i => i.Tab == tab).ToList() is { Count: > 0 } list) others.Add(new(ProgressOwner.Session, tab, null, list));
        // Lo de una pestaña que ya no está en la lista va con las sesiones cerradas.
        var loose = rest.Where(i => i.Tab is null || !_tabs.Contains(i.Tab));
        foreach (var group in loose.GroupBy(i => i.Session is not null || i.Tab is not null ? "closed" : ProgressFolderName(i.Folder) is { } name ? "dir:" + name : ""))
        {
            var owner = group.Key == "closed" ? ProgressOwner.Closed : group.Key.Length > 0 ? ProgressOwner.Folder : ProgressOwner.Outside;
            others.Add(new(owner, null, owner == ProgressOwner.Folder ? group.Key[4..] : null, [.. group]));
        }
        return (mine, claupet, others);
    }

    /// <summary>El último tramo de una carpeta («herramientas»); null sin carpeta.</summary>
    internal static string? ProgressFolderName(string? folder) =>
        folder?.TrimEnd('/', '\\') is { Length: > 0 } trimmed ? System.IO.Path.GetFileName(trimmed) is { Length: > 0 } name ? name : trimmed : null;

    // ── Lo que se ve de cada trabajo ───────────────────────────────────────────────────────

    /// <summary>
    /// El estado con que se pinta una etapa: si el trabajo ya no corre, la que quedó «en curso» se pinta hecha si terminó,
    /// pendiente si se detuvo y fallida si falló (pendiente si ya hay otra fallida). Ningún punto late fuera de un trabajo en curso.
    /// </summary>
    internal static string StageShown(string job, string stage, bool anyFailed) =>
        job == ProgressStates.Running || stage != ProgressStates.Running ? stage
        : job == ProgressStates.Done ? ProgressStates.Done
        : job == ProgressStates.Stopped || anyFailed ? ProgressStates.Pending
        : ProgressStates.Failed;

    internal static List<string> StagesShown(string job, IReadOnlyList<ProgressStage> stages)
    {
        var anyFailed = stages.Any(s => s.State == ProgressStates.Failed);
        return [.. stages.Select(s => StageShown(job, s.State, anyFailed))];
    }

    /// <summary>
    /// Qué etapas se ven: hasta 5, todas; más de 5 en curso o fallido, la anterior, la actual y la siguiente, con la fila de
    /// desplegar; terminado, solo la fila de desplegar; desplegado, todas. Toggle: si va la fila «Ver las N etapas».
    /// </summary>
    internal static (int From, int Count, bool Toggle) VisibleStages(string job, IReadOnlyList<string> stages, bool open)
    {
        var n = stages.Count;
        if (n == 0) return (0, 0, false);
        if (job == ProgressStates.Done) return open ? (0, n, true) : (0, 0, true);
        if (n <= StagesAll || open) return (0, n, n > StagesAll);
        var list = stages.ToList();
        var at = list.FindIndex(s => s is ProgressStates.Running or ProgressStates.Failed);
        if (at < 0) at = Math.Max(0, list.FindIndex(s => s == ProgressStates.Pending));
        return (Math.Max(0, Math.Min(at - 1, n - 3)), 3, true);
    }

    /// <summary>La cifra del chip en curso: «≈ 40 %» lo que estima el agente, «62 %» lo medido (Math.Floor, espacio duro antes de «%»).</summary>
    internal static string PercentText(double percent, bool estimate) =>
        (estimate ? "≈ " : "") + Math.Floor(percent).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " %";

    /// <summary>
    /// Lo que va a la derecha de la línea de detalle: «hace …» si terminó, «actualizado …» si el agente o el script callan
    /// hace más de 2 min (gana sobre «faltan»), «faltan …» si quien informa lo dijo y el detalle no lo trae ya. Old: va en
    /// el color más apagado.
    /// </summary>
    internal static (string Text, bool Old) ProgressRight(ProgressItem item, DateTimeOffset now)
    {
        if (ProgressStates.Finished(item.State)) return (Format.Ago(item.Updated), true);
        if (item.Source is ProgressSources.Agent or ProgressSources.Script && now - item.Updated > TimeSpan.FromMinutes(2))
            return (L.T("actualizado {0}", Format.Ago(item.Updated)), true);
        if (item.Remaining is { Length: > 0 } remaining && item.Detail?.Contains(remaining, StringComparison.Ordinal) != true)
            return (L.T("faltan {0}", remaining), false);
        return ("", false);
    }

    /// <summary>El detalle: el que manda quien informa; un detenido sin detalle dice que su proceso se cerró.</summary>
    internal static string ProgressDetail(ProgressItem item) =>
        item.Detail is { Length: > 0 } detail ? detail
        : item.State == ProgressStates.Stopped ? L.T("El proceso se cerró antes de terminar.") : "";

    /// <summary>
    /// Lo que se pinta de un trabajo: lo que acaba de terminar bien se ve un momento lleno, con todas sus etapas hechas,
    /// antes de pasar a «Terminado» y recogerse.
    /// </summary>
    ProgressItem Displayed(ProgressItem item) =>
        _progressEnding.ContainsKey(item.Key)
            ? item with { State = ProgressStates.Running, Percent = 100, Remaining = null, Stages = [.. item.Stages.Select(s => new ProgressStage { Text = s.Text, State = ProgressStates.Done })] }
            : item;

    /// <summary>Lo que terminó bien desde la lectura anterior pasa a verse lleno por ProgressSettle; lo que ya se vio lleno, se recoge.</summary>
    void NoteEndings(IReadOnlyList<ProgressItem> items, bool sameBody)
    {
        var now = Clock();
        foreach (var key in _progressEnding.Where(e => e.Value <= now).Select(e => e.Key).ToList())
        {
            _progressEnding.Remove(key);
            if (Animate) _progressCollapse.Add(key);
        }
        foreach (var key in _progressEnding.Keys.Where(k => items.All(i => i.Key != k)).ToList()) _progressEnding.Remove(key);
        if (!Animate || !sameBody) return;
        foreach (var item in items)
        {
            if (item.State != ProgressStates.Done || _progressEnding.ContainsKey(item.Key) || _progressCollapse.Contains(item.Key)) continue;
            if (!_progressPrev.TryGetValue(item.Key, out var before) || before.State != ProgressStates.Running) continue;
            _progressEnding[item.Key] = now + ProgressSettle;
            DispatcherTimer.RunOnce(RepaintProgress, ProgressSettle + TimeSpan.FromMilliseconds(10));
        }
    }

    /// <summary>Vuelve a pintar lo último leído (desplegar etapas, otro ancho, el fin de un trabajo), sin leer de nuevo.</summary>
    internal void RepaintProgress()
    {
        if (_progressLast is not { } last || _progressShown?.Body != _sideBody || _projects.PanelTab != "avance") return;
        PaintProgress(last.Tab, last.Items, force: true);
    }

    /// <summary>La forma de una fila: si cambia (otro estado, otras etapas, otra pestaña, desplegada), se rehace la lista.</summary>
    string Shape(ProgressItem i) =>
        $"{i.Key}/{i.State}/{i.Percent is null}/{(i.Tab is null ? "" : KeyOf(i.Tab))}/{i.Session}/{_progressOpen.Contains(i.Key)}/" +
        string.Join(";", i.Stages.Select(s => s.State + ":" + s.Text));

    /// <summary>El ancho del panel ahora (mientras se arrastra su borde, el de ese momento).</summary>
    double SideWidth => _sidePanel?.Width is { } width && double.IsFinite(width) ? width : _projects.PanelWidth;

    /// <summary>Lo de esta sesión primero, después las descargas de Claupet y al final lo de las otras sesiones.</summary>
    internal void PaintProgress(Tab current, IReadOnlyList<ProgressItem> items, bool force = false)
    {
        _progressLast = (current, items);
        var sameBody = _progressShown?.Body == _sideBody;
        if (sameBody && _progressLeaving) return; // al terminar de salir se pinta lo último
        NoteEndings(items, sameBody);
        var (mine, claupet, others) = ProgressGroups(current, items);
        ProgressShown = [.. mine, .. claupet, .. others.SelectMany(g => g.Items)];
        var shown = ProgressShown.Select(Displayed).ToList();
        var narrow = SideWidth < ProgressNarrow;
        var failing = _progressFailures >= ProgressFailuresShown;
        var key = $"{narrow}|{failing}|{mine.Count},{claupet.Count}|" + string.Join("|", shown.Select(Shape)) + "|" +
            string.Join(",", others.Select(g => g.Owner + ":" + (g.Tab is null ? g.Folder : KeyOf(g.Tab)) + ":" + g.Items.Count));
        if (!force && sameBody && _progressShown?.Key == key)
        {
            foreach (var item in shown)
                if (_progressParts.TryGetValue(item.Key, out var parts)) Fill(parts, item);
            _progressPrev = shown.ToDictionary(i => i.Key);
            return;
        }
        if (_sideGuard?.Held == true) return;

        // Lo que se fue (la «×» o un comando que terminó) sale primero, con su alto a 0; después se rehace.
        if (sameBody && Animate && !force && _progressPrev.Keys.Where(k => shown.All(i => i.Key != k) && _progressRows.ContainsKey(k)).ToList() is { Count: > 0 } gone)
        {
            _progressLeaving = true;
            foreach (var k in gone) Leave(_progressRows[k]);
            DispatcherTimer.RunOnce(() =>
            {
                _progressLeaving = false;
                RepaintProgress();
            }, TimeSpan.FromMilliseconds(220));
            return;
        }

        // De lo que ya estaba parten las barras, las cifras y los colores; las etapas que se recogen, de su alto de antes.
        var previous = sameBody ? _progressPrev : [];
        if (!sameBody) _progressResize.Clear();
        foreach (var k in _progressCollapse)
            if (!_progressResize.ContainsKey(k) && _progressStageBoxes.TryGetValue(k, out var box) && box.Bounds.Height > 0) _progressResize[k] = box.Bounds.Height;
        var hadRows = sameBody && _progressRows.Count > 0;
        foreach (var parts in _progressParts.Values) parts.Count?.Stop();
        _progressShown = (_sideBody, key);
        _progressParts.Clear();
        _progressRows.Clear();
        _progressStageBoxes.Clear();
        _progressFoot = null;
        _sideBody.Children.Clear();
        _progressPrev = shown.ToDictionary(i => i.Key);
        var byKey = _progressPrev;
        try
        {
            if (ProgressShown.Count == 0)
            {
                _sideBody.Children.Add(ProgressEmpty());
                if (failing) _sideBody.Children.Add(ProgressFoot());
                return;
            }
            var firstHeader = true;
            void Header(string title, IEnumerable<ProgressItem> list)
            {
                _sideBody.Children.Add(GroupHeader(title, list.Count(i => i.State == ProgressStates.Running), firstHeader));
                firstHeader = false;
            }
            void Rows(IEnumerable<ProgressItem> list)
            {
                foreach (var item in list)
                {
                    var row = ProgressRow(byKey[item.Key], previous.GetValueOrDefault(item.Key), narrow);
                    if (hadRows && !previous.ContainsKey(item.Key)) Enter(row);
                    _sideBody.Children.Add(row);
                }
            }
            if (mine.Count > 0)
            {
                Header(L.T("Esta sesión"), mine);
                Rows(mine);
            }
            if (claupet.Count > 0)
            {
                Header("Claupet", claupet);
                Rows(claupet);
            }
            if (others.Count > 0)
            {
                Header(L.T("Otras sesiones"), others.SelectMany(g => g.Items));
                foreach (var group in others)
                {
                    _sideBody.Children.Add(OwnerRow(group));
                    Rows(group.Items);
                }
            }
            _sideBody.Children.Add(ProgressFoot());
            if (_progressFocus is { } focus && _progressRows.TryGetValue(focus, out var target))
            {
                _progressFocus = null;
                Dispatcher.UIThread.Post(() => target.BringIntoView(), DispatcherPriority.Background);
            }
        }
        finally
        {
            _progressCollapse.Clear();
            _progressResize.Clear();
            _progressToggled = null;
        }
    }

    // ── Piezas ─────────────────────────────────────────────────────────────────────────────

    /// <summary>El azul de avance: el de la etiqueta «Avance» de los pasos MCP, fijo en todas las paletas.</summary>
    IBrush ProgressBlue => McpTint("progress");

    /// <summary>El fondo suave de un chip: el 14 % de su color en oscuro y el 10 % en claro.</summary>
    IBrush Soft(IBrush brush) => Ui.Translucent(brush, _ink.Dark ? 0.14 : 0.10);

    static TextBlock Small(string text, IBrush brush, double size = 11.5, FontWeight weight = FontWeight.Normal, bool tabular = false)
    {
        var block = Ui.Text(text, size, brush, weight);
        if (tabular) block.FontFeatures = [FontFeature.Parse("tnum")];
        return block;
    }

    /// <summary>«Esta sesión», «Claupet» u «Otras sesiones», con la cuenta de lo que corre a la derecha.</summary>
    Control GroupHeader(string title, int running, bool first)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, first ? 6 : 14, 8, 4) };
        row.Children.Add(Small(title, _ink.Tertiary, weight: FontWeight.SemiBold));
        var count = Small(running > 0 ? L.T("{0} en curso", running) : "", _ink.Tertiary, tabular: true);
        count.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(count, 1);
        row.Children.Add(count);
        return row;
    }

    /// <summary>La fila de una sesión en Otras sesiones (lleva a ella), o la fija de una sesión cerrada o de un script sin sesión.</summary>
    Control OwnerRow(ProgressGroup group)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var name = Small(group.Owner switch
        {
            ProgressOwner.Session => Title(group.Tab!),
            ProgressOwner.Closed => L.T("Sesión cerrada"),
            ProgressOwner.Folder => group.Folder!,
            _ => L.T("Fuera de la Terminal"),
        }, _ink.Secondary, 12, FontWeight.SemiBold);
        Grid.SetColumn(name, 1);
        row.Children.Add(name);
        var holder = new Border { Height = 28, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 0, 4, 0), Child = row };
        if (group.Owner is ProgressOwner.Session or ProgressOwner.Closed)
        {
            var color = group.Owner == ProgressOwner.Session ? Dot(group.Tab!) : _ink.Track;
            if (ReferenceEquals(color, _ink.Hairline)) color = _ink.Track; // quieta
            row.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = color, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        else
        {
            var folder = Ui.Icon(Icons.Folder, _ink.Tertiary, 13, 1.8);
            folder.Margin = new Thickness(-3, 0, 8, 0);
            row.Children.Add(folder);
        }
        if (group.Owner != ProgressOwner.Session)
        {
            holder.Margin = new Thickness(0, 4, 0, 2);
            holder.Background = Brushes.Transparent;
            ToolTip.SetTip(holder, group.Owner switch
            {
                ProgressOwner.Closed => L.T("La sesión que lo informó ya no está abierta en esta Console"),
                ProgressOwner.Folder => L.T("Script de fuera de la Terminal, en la carpeta {0}", group.Folder!),
                _ => L.T("Script de fuera de la Terminal"),
            });
            return holder;
        }
        var tab = group.Tab!;
        var arrow = Ui.Icon(Icons.Forward, _ink.Tertiary, 14, 2);
        var go = new Border { Width = 22, Height = 22, Child = arrow, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(go, 2);
        row.Children.Add(go);
        var tip = L.T("Ir a la sesión «{0}»", Title(tab));
        var press = Ui.Press(holder, () => { if (_tabs.Contains(tab)) Select(tab); }, (_, on) =>
        {
            holder.Background = on ? _ink.Pill : Brushes.Transparent;
            name.Foreground = on ? _ink.Text : _ink.Secondary;
            ((ShapePath)arrow.Child!).Stroke = on ? _ink.Text : _ink.Tertiary;
        }, tip);
        press.Margin = new Thickness(0, 4, 0, 2);
        ToolTip.SetTip(press, tip);
        return press;
    }

    /// <summary>El ícono de dónde viene un trabajo, con lo que eso significa al pasar el mouse.</summary>
    static (string Icon, string Tip) SourceIcon(string source) => source switch
    {
        ProgressSources.Agent => (Icons.Spark, L.T("Lo informa el agente: el porcentaje es una estimación")),
        ProgressSources.Command => (CommandIcon, L.T("Comando en segundo plano: el porcentaje sale de lo que imprime")),
        ProgressSources.Download => (Icons.Download, L.T("Descarga de Claupet")),
        _ => (Icons.Code, L.T("Script con cpt progress")),
    };

    /// <summary>Los colores según el estado: la barra (azul de avance en curso, Danger si falló, Warn si se detuvo) y el chip.</summary>
    (IBrush Fill, IBrush ChipBack, IBrush ChipText) StateBrushes(string state) => state switch
    {
        ProgressStates.Failed => (_ink.Danger, Soft(_ink.Danger), _ink.Danger),
        ProgressStates.Stopped => (_ink.Warn, Soft(_ink.Warn), _ink.Warn),
        ProgressStates.Done => (ProgressBlue, _ink.Pill, _ink.Secondary),
        _ => (ProgressBlue, Soft(ProgressBlue), ProgressBlue),
    };

    /// <summary>Un trabajo: ícono, título, chip, la «×» si terminó, la barra, la línea de detalle y sus etapas.</summary>
    Border ProgressRow(ProgressItem item, ProgressItem? before, bool narrow)
    {
        var finished = ProgressStates.Finished(item.State);
        var running = item.State == ProgressStates.Running;
        var changed = Animate && before is not null && before.State != item.State;
        var box = new StackPanel();
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), MinHeight = 22 };
        var (icon, tip) = SourceIcon(item.Source);
        var source = new Border { Height = 22, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, Child = Ui.Icon(icon, _ink.Tertiary, 14, 1.8) };
        ToolTip.SetTip(source, tip);
        head.Children.Add(source);
        var title = Ui.Text(item.Title, 13, _ink.Text, FontWeight.SemiBold);
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxLines = 2;
        title.LineHeight = 18;
        title.VerticalAlignment = VerticalAlignment.Top;
        title.Margin = new Thickness(6, 3, 0, 0);
        ToolTip.SetTip(title, item.Title);
        Grid.SetColumn(title, 1);
        head.Children.Add(title);

        // El chip: la cifra en curso; el estado (ícono y palabra) si terminó. Sin porcentaje, sin chip.
        var (fill, chipBack, chipText) = StateBrushes(item.State);
        var estimate = item.Source == ProgressSources.Agent && running;
        var wasShown = Animate && before is { State: ProgressStates.Running, Percent: { } old } ? old : (double?)null;
        TextBlock? chipLabel = null;
        Border? chip = null;
        if (running && item.Percent is { } percent)
        {
            chipLabel = Small(PercentText(wasShown ?? percent, estimate), chipText, weight: FontWeight.SemiBold, tabular: true);
            chip = new Border { Child = chipLabel, Padding = new Thickness(7, 0) };
            if (estimate) ToolTip.SetTip(chip, L.T("Estimación del agente"));
            if (changed) FadeBrush(chipLabel, TextBlock.ForegroundProperty, StateBrushes(before!.State).ChipText, chipText);
        }
        else if (finished)
        {
            var (mark, word) = item.State switch
            {
                ProgressStates.Done => (Icons.Check, L.T("Terminado")),
                ProgressStates.Failed => (Icons.Cross, L.T("Falló")),
                _ => (StoppedIcon, L.T("Detenido")),
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            var glyph = Ui.Icon(mark, chipText, 11, 2.4);
            content.Children.Add(glyph);
            TextBlock? label = narrow ? null : Small(word, chipText, weight: FontWeight.SemiBold);
            if (label is not null) content.Children.Add(label);
            // Cambió de estado: el ícono y la palabra llegan a su color en 180 ms, con el fondo.
            if (changed)
            {
                var oldText = StateBrushes(before!.State).ChipText;
                FadeBrush((ShapePath)glyph.Child!, ShapePath.StrokeProperty, oldText, chipText);
                if (label is not null) FadeBrush(label, TextBlock.ForegroundProperty, oldText, chipText);
            }
            chip = new Border { Child = content, Padding = narrow ? new Thickness(0) : new Thickness(7, 0) };
            if (narrow) chip.Width = 20;
            ToolTip.SetTip(chip, word);
            Ui.AutomationName(chip, word);
        }
        if (chip is not null)
        {
            chip.Height = 20;
            chip.CornerRadius = new CornerRadius(6);
            chip.Background = chipBack;
            chip.VerticalAlignment = VerticalAlignment.Top;
            chip.Margin = new Thickness(6, 1, 0, 0);
            // Cambió de estado: el color llega en 180 ms desde el de antes.
            if (changed) FadeBrush(chip, Border.BackgroundProperty, StateBrushes(before!.State).ChipBack, chipBack);
            Grid.SetColumn(chip, 2);
            head.Children.Add(chip);
        }
        if (finished)
        {
            var remove = CloseButton(L.T("Quitar de Avance"), () =>
            {
                ProgressBoard.Remove(item.Key);
                if (_progressLast is { } last) ShowProgress(last.Tab);
            });
            remove.Margin = new Thickness(6, 1, -4, 0);
            Grid.SetColumn(remove, 3);
            head.Children.Add(remove);
        }
        box.Children.Add(head);

        // La barra de 3 px: en curso, azul; falló o se detuvo, hasta donde llegó; terminado, se recoge.
        var fillBar = new Border { Background = fill, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var track = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = _ink.Track, Margin = new Thickness(0, 6, 0, 0), ClipToBounds = true, Child = fillBar };
        if (changed) FadeBrush(fillBar, Border.BackgroundProperty, StateBrushes(before!.State).Fill, fill);
        if (item.State == ProgressStates.Done)
        {
            if (_progressCollapse.Contains(item.Key) && Animate) Collapse(track);
            else track.IsVisible = false;
        }
        box.Children.Add(track);

        // La línea de detalle: el detalle a la izquierda y el tiempo a la derecha; si falló o se detuvo, el motivo a lo ancho.
        var reason = item.State is ProgressStates.Failed or ProgressStates.Stopped;
        var detail = Small("", item.State == ProgressStates.Failed ? _ink.Danger : reason ? _ink.Secondary : _ink.Tertiary);
        detail.LineHeight = 16;
        var right = Small("", _ink.Secondary, tabular: true);
        right.LineHeight = 16;
        Panel line;
        if (reason)
        {
            detail.TextWrapping = TextWrapping.Wrap;
            detail.MaxLines = 4;
            right.HorizontalAlignment = HorizontalAlignment.Left;
            line = new StackPanel { Spacing = 2, Margin = new Thickness(0, 5, 0, 0), Children = { detail, right } };
        }
        else
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 5, 0, 0) };
            grid.Children.Add(detail);
            right.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
            line = grid;
        }
        box.Children.Add(line);

        // La barra y la cifra parten de donde estaban.
        var parts = new ProgressParts
        {
            Track = track, Fill = fillBar, ChipText = chipLabel, Detail = detail, Right = right, Line = line, Estimate = estimate,
            Indeterminate = running && item.Percent is null,
            Share = before is not null && Animate ? Share(before) : Share(item),
            Shown = wasShown ?? item.Percent ?? 0,
        };
        parts.Target = parts.Share;
        track.SizeChanged += (_, e) =>
        {
            if (parts.Indeterminate) return;
            if (e.PreviousSize.Width <= 0)
            {
                // Primera vez: la barra aparece donde estaba y de ahí va a la nueva (el color sigue con su transición).
                KeepColorOnly(fillBar);
                fillBar.Width = e.NewSize.Width * parts.Share / 100;
                if (Math.Abs(parts.Target - parts.Share) > 0.001) Dispatcher.UIThread.Post(() => ApplyBar(parts), DispatcherPriority.Render);
                return;
            }
            // Al cambiar el ancho del panel no se anima el arrastre.
            KeepColorOnly(fillBar);
            parts.Share = parts.Target;
            fillBar.Width = e.NewSize.Width * parts.Target / 100;
        };
        if (parts.Indeterminate) Sweep(track, fillBar);
        _progressParts[item.Key] = parts;
        Fill(parts, item);

        var states = StagesShown(item.State, item.Stages);
        if (states.Count > 0) box.Children.Add(StagesBox(item, before, states, narrow));

        var holder = new Border { Padding = new Thickness(8), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 6), Child = box, ClipToBounds = true };
        _progressRows[item.Key] = holder;
        return holder;
    }

    /// <summary>La «×» de 22 × 22: el ícono en Tertiary; al pasar el mouse, en Text sobre Pill.</summary>
    Border CloseButton(string name, Action onClick)
    {
        var glyph = Ui.Icon(Icons.Close, _ink.Tertiary, 12, 2);
        var button = Ui.Press(glyph, onClick, (b, on) =>
        {
            b.Background = on ? _ink.Pill : Brushes.Transparent;
            ((ShapePath)glyph.Child!).Stroke = on ? _ink.Text : _ink.Tertiary;
        }, name);
        button.Width = 22;
        button.Height = 22;
        button.CornerRadius = new CornerRadius(6);
        button.VerticalAlignment = VerticalAlignment.Top;
        ToolTip.SetTip(button, name);
        return button;
    }

    /// <summary>Quita la transición del ancho de la barra y deja la del color (la de 180 ms al fallar o detenerse).</summary>
    static void KeepColorOnly(Border fill)
    {
        if (fill.Transitions is not { } transitions) return;
        foreach (var width in transitions.Where(t => t is TransitionBase { Property: var p } && p == Layoutable.WidthProperty).ToList()) transitions.Remove(width);
    }

    /// <summary>La parte llena de la barra: terminado, entera; en curso o hasta donde llegó, su porcentaje.</summary>
    static double Share(ProgressItem item) => Math.Clamp(item.State == ProgressStates.Done ? 100 : item.Percent ?? 0, 0, 100);

    /// <summary>Lleva la barra a su valor: 1500 ms si sube, 250 ms si baja (CubicEaseOut); sin animaciones, salta.</summary>
    static void ApplyBar(ProgressParts parts)
    {
        var width = parts.Track.Bounds.Width;
        if (width <= 0 || parts.Indeterminate) return;
        if (Animate && Math.Abs(parts.Target - parts.Share) > 0.001)
        {
            // Se cambia solo la del ancho: la del color puede estar en curso (la barra que acaba de fallar).
            KeepColorOnly(parts.Fill);
            var transitions = parts.Fill.Transitions ??= new Transitions();
            transitions.Add(new DoubleTransition { Property = Layoutable.WidthProperty, Duration = TimeSpan.FromMilliseconds(parts.Target < parts.Share ? 250 : 1500), Easing = new CubicEaseOut() });
            if (!transitions.Any(t => t is BrushTransition { Property: var p } && p == Border.BackgroundProperty))
                transitions.Add(new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(180) });
        }
        parts.Share = parts.Target;
        parts.Fill.Width = width * parts.Target / 100;
    }

    /// <summary>Los números, la barra y la línea de abajo de una fila (lo que cambia en cada vuelta).</summary>
    void Fill(ProgressParts parts, ProgressItem item)
    {
        if (!parts.Indeterminate)
        {
            parts.Target = Share(item);
            ApplyBar(parts);
        }
        if (parts.ChipText is { } chip && item.Percent is { } percent) CountTo(parts, chip, percent);

        var detail = ProgressDetail(item);
        var reason = item.State is ProgressStates.Failed or ProgressStates.Stopped;
        parts.Detail.Text = reason ? detail : detail.ReplaceLineEndings(" ");
        ToolTip.SetTip(parts.Detail, detail.Length > 0 ? detail : null);
        parts.Detail.IsVisible = detail.Length > 0 || !reason;
        var (right, old) = _progressEnding.ContainsKey(item.Key) ? ("", false) : ProgressRight(item, DateTimeOffset.Now);
        parts.Right.Text = right;
        parts.Right.Foreground = old ? _ink.Tertiary : _ink.Secondary;
        parts.Right.IsVisible = right.Length > 0;
        parts.Line.IsVisible = detail.Length > 0 || right.Length > 0;
    }

    /// <summary>La cifra del chip cuenta del valor viejo al nuevo con la curva de la barra (1500 ms, en enteros); si baja, salta.</summary>
    static void CountTo(ProgressParts parts, TextBlock chip, double target)
    {
        parts.Count?.Stop();
        var from = parts.Shown;
        if (!Animate || target <= from)
        {
            parts.Shown = target;
            chip.Text = PercentText(target, parts.Estimate);
            return;
        }
        var began = DateTime.UtcNow;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        timer.Tick += (_, _) =>
        {
            var t = Math.Clamp((DateTime.UtcNow - began).TotalMilliseconds / 1500, 0, 1);
            parts.Shown = from + (target - from) * (1 - Math.Pow(1 - t, 3));
            chip.Text = PercentText(parts.Shown, parts.Estimate);
            if (t < 1) return;
            parts.Shown = target;
            timer.Stop();
        };
        parts.Count = timer;
        timer.Start();
    }

    /// <summary>Las etapas que se ven y, si hace falta, la fila para desplegarlas.</summary>
    Border StagesBox(ProgressItem item, ProgressItem? before, List<string> states, bool narrow)
    {
        var open = _progressOpen.Contains(item.Key);
        var (from, count, toggle) = VisibleStages(item.State, states, open);
        var list = new StackPanel { Spacing = 2, Margin = new Thickness(0, 8, 0, 0) };
        var beforeStates = before is null ? null : StagesShown(before.State, before.Stages);
        for (var i = from; i < from + count; i++)
        {
            var was = beforeStates is not null && i < beforeStates.Count && before!.Stages[i].Text == item.Stages[i].Text ? beforeStates[i] : null;
            list.Children.Add(StageRow(item.Stages[i].Text, states[i], was, item.State == ProgressStates.Running));
        }
        if (toggle)
            list.Children.Add(StagesToggle(item.Key, states.Count, states.Count(s => s == ProgressStates.Done), open, narrow, _progressToggled == item.Key));
        var holder = new Border { Child = list, ClipToBounds = true };
        _progressStageBoxes[item.Key] = holder;
        if (Animate && _progressResize.TryGetValue(item.Key, out var oldHeight)) Resize(holder, oldHeight, 220);
        return holder;
    }

    /// <summary>«Ver las N etapas» o «Mostrar menos», con «H de N hechas» a la derecha (por debajo de 260 px, sin la cuenta).</summary>
    Control StagesToggle(string key, int total, int done, bool open, bool narrow, bool turned)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var chevron = Ui.Icon(Icons.Unfolded, _ink.Secondary, 12, 2.2);
        chevron.RenderTransformOrigin = RelativePoint.Center;
        var angle = open ? 180 : 0;
        // Recién desplegada o recogida: el chevron gira en 200 ms desde donde estaba.
        var animate = turned && Animate;
        chevron.RenderTransform = TransformOperations.Parse($"rotate({(animate ? 180 - angle : angle)}deg)");
        if (animate)
        {
            chevron.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(200) }];
            chevron.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => chevron.RenderTransform = TransformOperations.Parse($"rotate({angle}deg)"), DispatcherPriority.Render);
        }
        row.Children.Add(chevron);
        var label = open ? L.T("Mostrar menos") : L.T("Ver las {0} etapas", total);
        var text = Small(label, _ink.Secondary, 12);
        text.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var tally = Small(L.T("{0} de {1} hechas", done, total), _ink.Tertiary, 12, tabular: true);
        tally.Margin = new Thickness(8, 0, 0, 0);
        tally.IsVisible = !narrow;
        Grid.SetColumn(tally, 2);
        row.Children.Add(tally);
        var holder = new Border { Height = 24, CornerRadius = new CornerRadius(6), Padding = new Thickness(4, 0, 6, 0), Child = row };
        var press = Ui.Press(holder, () =>
        {
            if (_progressStageBoxes.TryGetValue(key, out var box)) _progressResize[key] = box.Bounds.Height;
            if (!_progressOpen.Remove(key)) _progressOpen.Add(key);
            _progressToggled = key;
            RepaintProgress();
        }, (_, on) =>
        {
            holder.Background = on ? _ink.Pill : Brushes.Transparent;
            text.Foreground = on ? _ink.Text : _ink.Secondary;
            ((ShapePath)chevron.Child!).Stroke = on ? _ink.Text : _ink.Secondary;
        }, label);
        press.Margin = new Thickness(-4, 2, 0, 0);
        return press;
    }

    /// <summary>
    /// Una etapa: hecha (una marca), en curso (un punto azul que late), falló (una cruz) o pendiente (un aro). was: su estado
    /// en la lectura anterior; si cambió, la marca se dibuja en 240 ms y el texto cambia de color en 180 ms.
    /// </summary>
    Control StageRow(string text, string state, string? was, bool live)
    {
        IBrush Color(string s) => s switch
        {
            ProgressStates.Running => _ink.Text,
            ProgressStates.Done => _ink.Secondary,
            ProgressStates.Failed => _ink.Danger,
            _ => _ink.Tertiary,
        };
        var fresh = Animate && was is not null && was != state;
        Control mark = state switch
        {
            ProgressStates.Done => Ui.Icon(Icons.Check, _ink.Secondary, 11, 2.4),
            ProgressStates.Failed => Ui.Icon(Icons.Cross, _ink.Danger, 11, 2.4),
            ProgressStates.Running => new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = ProgressBlue },
            _ => new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), BorderBrush = _ink.Tertiary, BorderThickness = new Thickness(1.2) },
        };
        if (state == ProgressStates.Running && live) Pulse(mark);
        if (fresh && mark is Viewbox { Child: ShapePath path }) Draw(path);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        var holder = new Border { Width = 14, Height = 18, Child = mark, VerticalAlignment = VerticalAlignment.Top };
        Ui.AutomationName(holder, state switch
        {
            ProgressStates.Done => L.T("hecha"),
            ProgressStates.Running => L.T("en curso"),
            ProgressStates.Failed => L.T("falló"),
            _ => L.T("pendiente"),
        });
        var label = Ui.Text(text, 12, Color(state), state == ProgressStates.Running ? FontWeight.Medium : FontWeight.Normal);
        label.TextWrapping = TextWrapping.Wrap;
        label.LineHeight = 18;
        label.VerticalAlignment = VerticalAlignment.Top;
        label.Margin = new Thickness(6, 0, 0, 0);
        if (fresh) FadeBrush(label, TextBlock.ForegroundProperty, Color(was!), Color(state));
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), MinHeight = 18 };
        row.Children.Add(holder);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        return row;
    }

    /// <summary>Nada en curso: la caja con las barras de Avance, el título, qué aparece aquí y una pista.</summary>
    Control ProgressEmpty()
    {
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(14, 28, 14, 8) };
        panel.Children.Add(new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = _ink.Pill, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 6), Child = Ui.Icon(ProgressIcon, _ink.Tertiary, 18, 2),
        });
        var title = Ui.Text(L.T("Nada en curso"), 13, _ink.Text, FontWeight.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(title);
        TextBlock Para(string text, IBrush brush)
        {
            var block = Ui.Text(text, 12, brush);
            block.TextWrapping = TextWrapping.Wrap;
            block.LineHeight = 17;
            return block;
        }
        panel.Children.Add(Para(L.T("Aquí aparecen las descargas de Claupet, los comandos que muestran su porcentaje y el avance que informan los agentes."), _ink.Secondary));
        var hint = Para(L.T("Para un trabajo largo, pídale al agente que informe su avance."), _ink.Tertiary);
        hint.Margin = new Thickness(0, 4, 0, 0);
        panel.Children.Add(hint);
        return panel;
    }

    /// <summary>El pie: cada cuánto se lee o, si tres lecturas seguidas fallaron, que no se pudo leer.</summary>
    TextBlock ProgressFoot()
    {
        var foot = Ui.Text("", 11.5, _ink.Tertiary);
        foot.TextWrapping = TextWrapping.Wrap;
        foot.LineHeight = 16;
        foot.Margin = new Thickness(8, 14, 8, 0);
        _progressFoot = foot;
        PaintFoot(foot);
        return foot;
    }

    void PaintFoot(TextBlock foot)
    {
        var failing = _progressFailures >= ProgressFailuresShown;
        foot.Text = failing ? L.T("No se pudo leer el avance. Se reintenta cada 2 segundos.") : L.T("Se actualiza cada 2 segundos.");
        foot.Foreground = failing ? _ink.Warn : _ink.Tertiary;
    }

    // ── Movimiento ─────────────────────────────────────────────────────────────────────────

    /// <summary>Un color que llega desde otro en 180 ms (sin animaciones, ya está en el nuevo).</summary>
    static void FadeBrush(Control control, AvaloniaProperty property, IBrush from, IBrush to)
    {
        if (!Animate) return;
        control.SetValue(property, from);
        var transitions = control.Transitions ?? new Transitions();
        transitions.Add(new BrushTransition { Property = property, Duration = TimeSpan.FromMilliseconds(180) });
        control.Transitions = transitions;
        control.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => control.SetValue(property, to), DispatcherPriority.Render);
    }

    /// <summary>Un trabajo nuevo: aparece en 180 ms, de opacidad 0 a 1 y subiendo 4 px.</summary>
    static void Enter(Control row)
    {
        if (!Animate) return;
        row.Opacity = 0;
        row.RenderTransform = TransformOperations.Parse("translateY(4px)");
        row.Transitions =
        [
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new CubicEaseOut() },
            new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new CubicEaseOut() },
        ];
        row.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            row.Opacity = 1;
            row.RenderTransform = TransformOperations.Identity;
        }, DispatcherPriority.Render);
    }

    /// <summary>Un trabajo que sale (la «×» o un comando que terminó): alto y opacidad a 0 en 200 ms; lo de abajo sube con el alto.</summary>
    static void Leave(Border row)
    {
        row.Height = row.Bounds.Height;
        row.Transitions =
        [
            new DoubleTransition { Property = Layoutable.HeightProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new CubicEaseOut() },
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) },
            new ThicknessTransition { Property = Layoutable.MarginProperty, Duration = TimeSpan.FromMilliseconds(200) },
            new ThicknessTransition { Property = Border.PaddingProperty, Duration = TimeSpan.FromMilliseconds(200) },
        ];
        Dispatcher.UIThread.Post(() =>
        {
            row.Height = 0;
            row.Opacity = 0;
            row.Margin = new Thickness(0);
            row.Padding = new Thickness(8, 0);
        }, DispatcherPriority.Render);
    }

    /// <summary>La barra de lo que terminó bien se recoge: alto de 3 a 0 y su margen, en 200 ms.</summary>
    static void Collapse(Border track)
    {
        track.Transitions =
        [
            new DoubleTransition { Property = Layoutable.HeightProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new CubicEaseOut() },
            new ThicknessTransition { Property = Layoutable.MarginProperty, Duration = TimeSpan.FromMilliseconds(200) },
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) },
        ];
        track.AttachedToVisualTree += (_, _) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                track.Height = 0;
                track.Margin = new Thickness(0);
                track.Opacity = 0;
            }, DispatcherPriority.Render);
            DispatcherTimer.RunOnce(() => track.IsVisible = false, TimeSpan.FromMilliseconds(220));
        };
    }

    /// <summary>Las etapas que se despliegan o se recogen: el alto va del de antes al nuevo con CubicEaseOut.</summary>
    static void Resize(Border holder, double from, int milliseconds)
    {
        holder.Height = from;
        holder.Loaded += Grow;
        void Grow(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            holder.Loaded -= Grow;
            if (holder.Child is not { } child) return;
            child.Measure(new Size(holder.Bounds.Width, double.PositiveInfinity));
            holder.Transitions = [new DoubleTransition { Property = Layoutable.HeightProperty, Duration = TimeSpan.FromMilliseconds(milliseconds), Easing = new CubicEaseOut() }];
            holder.Height = child.DesiredSize.Height;
            DispatcherTimer.RunOnce(() =>
            {
                holder.Transitions = null;
                holder.Height = double.NaN;
            }, TimeSpan.FromMilliseconds(milliseconds + 20));
        }
    }

    /// <summary>La marca de una etapa que queda hecha (o fallida) se dibuja en 240 ms: el trazo va de vacío a entero.</summary>
    static void Draw(ShapePath path)
    {
        // Avalonia mide los trazos discontinuos en grosores de trazo: la marca mide menos de 10.
        path.StrokeDashArray = new AvaloniaList<double> { 10, 10 };
        path.StrokeDashOffset = 10;
        path.Transitions = [new DoubleTransition { Property = Avalonia.Controls.Shapes.Shape.StrokeDashOffsetProperty, Duration = TimeSpan.FromMilliseconds(240), Easing = new CubicEaseOut() }];
        path.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => path.StrokeDashOffset = 0, DispatcherPriority.Render);
    }

    /// <summary>Sin porcentaje: un tramo del 30 % que cruza la pista de −30 % a 100 % en 1400 ms, sin fin; sin animaciones, quieto a la izquierda.</summary>
    static void Sweep(Border track, Border fill)
    {
        var move = new TranslateTransform();
        fill.RenderTransform = move;
        DispatcherTimer? timer = null;
        void Run(double width)
        {
            timer?.Stop();
            fill.Width = width * 0.3;
            move.X = 0;
            if (!Animate || width <= 0) return;
            var began = DateTime.UtcNow;
            var easing = new SineEaseInOut();
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += (_, _) =>
            {
                var t = (DateTime.UtcNow - began).TotalMilliseconds % 1400 / 1400;
                move.X = -width * 0.3 + easing.Ease(t) * width * 1.3;
            };
            timer.Start();
        }
        track.SizeChanged += (_, e) => Run(e.NewSize.Width);
        track.DetachedFromVisualTree += (_, _) => timer?.Stop();
    }
}
