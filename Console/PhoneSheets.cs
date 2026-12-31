using System.Text.Json.Nodes;
using Avalonia.Threading;

namespace Claupet;

/// <summary>
/// Lo que los planes y los canvas toman de la Terminal: sus carpetas de proyecto, cómo se llama en el teléfono el proyecto de
/// una carpeta y qué sesión se abrió para qué tarea.
/// </summary>
sealed record PhoneScope(IReadOnlyList<string> Folders, Func<string, string> Name, IReadOnlyList<PhoneWorker> Workers);

/// <summary>
/// Los planes y los canvas que ven los teléfonos vinculados: los mismos de Proyectos y de Canvas, sin lo desvinculado. De todos
/// va un resumen; enteros, solo los que algún teléfono tiene abiertos, al abrirlos y cada vez que cambia su archivo. Lee y
/// escribe aparte y de a una cosa, fuera del hilo de la interfaz; avisa en él. Sin teléfonos no mira ni lee nada.
/// </summary>
sealed class PhoneSheets : IDisposable
{
    /// <summary>De cada tipo, los últimos que cambiaron.</summary>
    internal const int Most = 40;
    /// <summary>En caracteres: el mismo tope de claupet-link.</summary>
    internal const int LongestComment = 8_000;

    /// <summary>Lo que se espera a que un archivo termine de cambiar y, si el sistema no pudo contar todos los cambios, a que se calme.</summary>
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250), Calm = TimeSpan.FromSeconds(5);
    static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    readonly PlanIndex _index;
    readonly PlanActivity _activity;
    readonly CanvasStore _store;
    readonly Func<PhoneScope> _scope;
    readonly Timer _settle;

    /// <summary>Los resúmenes: los planes y los canvas.</summary>
    public event Action<JsonArray, JsonArray>? Listed;
    /// <summary>Uno que mira algún teléfono, entero: su tipo (PhoneSheet.Plan o Canvas), su id y lo que dice.</summary>
    public event Action<string, string, JsonObject>? Shown;
    /// <summary>Un teléfono movió una tarea de ese plan (su archivo).</summary>
    public event Action<string>? PlanMoved;

    public PhoneSheets(PlanIndex index, PlanActivity activity, CanvasStore store, Func<PhoneScope> scope)
    {
        (_index, _activity, _store, _scope) = (index, activity, store, scope);
        _settle = new Timer(_ => TakeTouched());
    }

    // ── En el hilo de la interfaz ───────────────────────────────────────────────────────────

    volatile bool _on;
    bool _asked;

    /// <summary>Hay teléfonos: lee todo y lo cuenta.</summary>
    public void Start()
    {
        if (!_on) _index.HiddenChanged += OnHiddenChanged;
        _on = true;
        Read(all: true);
    }

    public void Stop()
    {
        if (!_on) return;
        _on = false;
        _index.HiddenChanged -= OnHiddenChanged;
        Enqueue(Forget);
    }

    /// <summary>Cambiaron las pestañas o los nombres de los proyectos. Solo se vuelve a buscar en el disco si hay otras carpetas.</summary>
    public void Refresh()
    {
        if (!_on || _asked) return;
        _asked = true;
        Dispatcher.UIThread.Post(() =>
        {
            _asked = false;
            if (_on) Read(all: false);
        });
    }

    void OnHiddenChanged() => Dispatcher.UIThread.Post(() => { if (_on) Read(all: true); });

    void Read(bool all)
    {
        var here = _scope();
        Enqueue(() => Take(here, all));
    }

    /// <summary>Los que mira algún teléfono, por su id: van ya enteros, y después cada vez que cambien.</summary>
    public void Watch(string kind, IReadOnlyList<string> ids) => Enqueue(() =>
    {
        _watched[kind] = [.. ids];
        foreach (var gone in _shown.Keys.Where(k => k.Kind == kind && !_watched[kind].Contains(k.Id)).ToList()) _shown.Remove(gone);
        foreach (var id in ids) Show(kind, id, always: true);
    });

    /// <summary>Un canvas cambió en el disco (lo avisa el vigilante de Canvas).</summary>
    public void CanvasChanged(string id)
    {
        if (!_on) return;
        Enqueue(() =>
        {
            ListCanvases();
            Tell();
            Show(PhoneSheet.Canvas, id);
        });
    }

    /// <summary>Hace lo que pide un teléfono y dice qué pasó (PhoneReply), ya guardado.</summary>
    public Task<string> DoAsync(PhoneOrder order) => Enqueue(() =>
    {
        try
        {
            return order switch
            {
                { Move: { } move } => Move(move),
                { Comment: { } comment, Message: { } message, Text: { } text } => Comment(comment, message, text.Trim()),
                _ => PhoneReply.NotSupported,
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write(ex);
            return PhoneReply.Failed;
        }
    });

    // ── Aparte, de a una cosa ───────────────────────────────────────────────────────────────

    readonly object _queue = new();
    Task _last = Task.CompletedTask;

    PhoneScope _here = new([], f => f, []);
    bool _read;
    /// <summary>Por su id en el teléfono: un id que no está aquí no es de nada.</summary>
    Dictionary<string, PlanEntry> _plans = [];
    IReadOnlyList<CanvasSummary> _canvases = [];
    readonly Dictionary<string, HashSet<string>> _watched = new() { [PhoneSheet.Plan] = [], [PhoneSheet.Canvas] = [] };
    /// <summary>Lo último que se mandó: lo que no cambió no se manda otra vez.</summary>
    string? _told;
    readonly Dictionary<(string Kind, string Id), string> _shown = [];
    /// <summary>Los comentarios ya escritos, por el id que les puso el teléfono.</summary>
    readonly HashSet<string> _commented = [];

    Task<T> Enqueue<T>(Func<T> work)
    {
        lock (_queue)
        {
            var next = _last.ContinueWith(_ => work(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            _last = next;
            return next;
        }
    }

    void Enqueue(Action work) => Enqueue(() =>
    {
        try { work(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorLog.Write(ex); }
        return 0;
    });

    void Post(Action tell) => Dispatcher.UIThread.Post(() => { if (_on) tell(); });

    void Forget()
    {
        foreach (var watcher in _watchers.Values) watcher.Dispose();
        _watchers.Clear();
        _plans = [];
        _canvases = [];
        foreach (var ids in _watched.Values) ids.Clear();
        _shown.Clear();
        _told = null;
        _read = false;
    }

    void Take(PhoneScope here, bool all)
    {
        var search = all || !_read || !here.Folders.SequenceEqual(_here.Folders, Paths);
        _here = here;
        _read = true;
        if (search) FindPlans();
        if (all) ListCanvases();
        Tell();
        ShowPlans();
        if (!all) return;
        foreach (var id in _watched[PhoneSheet.Canvas]) Show(PhoneSheet.Canvas, id);
    }

    void ShowPlans()
    {
        foreach (var id in _watched[PhoneSheet.Plan]) Show(PhoneSheet.Plan, id);
    }

    void FindPlans()
    {
        WatchFolders(); // antes de buscar: lo que cambie mientras tanto también se oye
        var before = _plans;
        _plans = [];
        foreach (var entry in _index.Scan(_here.Folders))
        {
            // A medio escribir: queda como estaba hasta que se pueda leer.
            var id = PhoneId.Of(entry.Path);
            if ((entry.Plan is null ? before.GetValueOrDefault(id) : entry) is { } readable) _plans[id] = readable;
        }
        WatchFolders(); // los agregados a mano están en otras carpetas
    }

    void ListCanvases() => _canvases = [.. _store.List().Where(c => CanvasStore.IsId(c.Id) && !_index.IsHidden(c.Project))];

    void Tell()
    {
        if (!_read) return;
        var plans = new JsonArray([.. _plans.OrderByDescending(p => p.Value.Modified).Take(Most).Select(p => PhoneSheet.Brief(p.Key, p.Value, _here.Name(ProjectOf(p.Value))))]);
        var canvases = new JsonArray([.. _canvases.Take(Most).Select(c => PhoneSheet.Brief(c, c.Project is { } project ? _here.Name(project) : ""))]);
        var now = plans.ToJsonString() + canvases.ToJsonString();
        if (now == _told) return;
        _told = now;
        Post(() => Listed?.Invoke(plans, canvases));
    }

    /// <summary>
    /// La carpeta del proyecto de un plan. Uno agregado a mano trae la carpeta en que está: su proyecto es el que la contiene
    /// (el principal, si es un worktree de sesión) o el repositorio.
    /// </summary>
    string ProjectOf(PlanEntry entry)
    {
        if (_here.Folders.Contains(entry.Folder, Paths)) return entry.Folder;
        var folder = SessionWorktrees.ProjectOf(entry.Folder);
        return _here.Folders.Where(f => Inside(f, folder)).MaxBy(f => f.Length) ?? SessionWorktrees.Locate(folder)?.Root ?? folder;
    }

    /// <summary>Lo manda entero si algún teléfono lo mira y cambió. always: aunque sea lo mismo, porque lo acaba de abrir.</summary>
    void Show(string kind, string id, bool always = false)
    {
        if (!_watched[kind].Contains(id)) return;
        var sheet = kind == PhoneSheet.Plan
            ? _plans.TryGetValue(id, out var entry) ? PhoneSheet.Of(entry, task => _here.Workers.LastOrDefault(w => w.Task.Task == task && Paths.Equals(w.Task.Plan, entry.Path))) : null
            : _canvases.Any(c => c.Id == id) && _store.Load(id) is { } doc ? PhoneSheet.Of(doc) : null;
        if (sheet is null) return;
        var now = sheet.ToJsonString();
        if (!always && _shown.GetValueOrDefault((kind, id)) == now) return;
        _shown[(kind, id)] = now;
        Post(() => Shown?.Invoke(kind, id, sheet));
    }

    string Move(PhoneMove move)
    {
        if (PhoneSheet.StateOf(move.From) is not { } from || PhoneSheet.StateOf(move.To) is not { } to) return PhoneReply.NotSupported;
        if (!_plans.TryGetValue(move.Plan, out var entry) || !PlanTools.Move(entry.Path, move.Task, from, to, _activity, L.T("Usted"))) return PhoneReply.TooLate;
        Reread(move.Plan, entry);
        Tell();
        Show(PhoneSheet.Plan, move.Plan);
        Post(() => PlanMoved?.Invoke(entry.Path));
        return PhoneReply.Done;
    }

    string Comment(PhoneComment comment, string message, string text)
    {
        if (_commented.Contains(message)) return PhoneReply.Done;
        if (text.Length == 0) return PhoneReply.Failed;
        if (text.EnumerateRunes().Count() > LongestComment) return PhoneReply.TooLong;
        if (_canvases.All(c => c.Id != comment.Canvas)) return PhoneReply.TooLate;
        try { _store.Apply(comment.Canvas, [new CanvasOp("comment", Section: comment.Section, Text: text)], CanvasJson.User); }
        catch (CanvasException) when (_store.Load(comment.Canvas)?.Section(comment.Section) is null) { return PhoneReply.TooLate; }
        _commented.Add(message);
        ListCanvases();
        Tell();
        Show(PhoneSheet.Canvas, comment.Canvas);
        return PhoneReply.Done;
    }

    // ── Los archivos de los planes ──────────────────────────────────────────────────────────

    readonly Dictionary<string, FileSystemWatcher> _watchers = new(Paths);
    readonly HashSet<string> _touched = new(Paths);
    bool _lost;

    static bool Inside(string folder, string path)
    {
        var (outer, inner) = (Path.TrimEndingDirectorySeparator(folder), Path.TrimEndingDirectorySeparator(path));
        return Paths.Equals(outer, inner)
            || inner.StartsWith(Path.EndsInDirectorySeparator(outer) ? outer : outer + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>
    /// Mira cada proyecto con todo lo de adentro, y la carpeta de cada plan que esté en otra parte. De la carpeta de la persona
    /// (o una que la contenga) no: ahí cambia de todo a cada momento, así que solo se miran ella y donde ya hay planes.
    /// </summary>
    void WatchFolders()
    {
        var wanted = new Dictionary<string, bool>(Paths);
        foreach (var folder in _here.Folders.Where(f => !_index.IsHidden(f))) wanted[folder] = !Inside(folder, Account.Home);
        foreach (var folder in _plans.Values.Select(p => Path.GetDirectoryName(p.Path)!).Distinct(Paths))
            if (!wanted.Any(w => w.Value && Inside(w.Key, folder))) wanted.TryAdd(folder, false);
        foreach (var gone in _watchers.Keys.Where(f => !wanted.ContainsKey(f) || !Directory.Exists(f)).ToList())
        {
            _watchers[gone].Dispose();
            _watchers.Remove(gone);
        }
        foreach (var (folder, deep) in wanted)
        {
            if (_watchers.ContainsKey(folder) || !Directory.Exists(folder)) continue;
            try
            {
                var watcher = new FileSystemWatcher(folder, "*" + Plan.Extension)
                {
                    IncludeSubdirectories = deep,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                    InternalBufferSize = 64 * 1024,
                };
                watcher.Changed += (_, e) => Touch(e.FullPath);
                watcher.Created += (_, e) => Touch(e.FullPath);
                watcher.Deleted += (_, e) => Touch(e.FullPath);
                watcher.Renamed += (_, e) => Touch(e.FullPath, e.OldFullPath);
                watcher.Error += (_, _) => Lost();
                watcher.EnableRaisingEvents = true;
                _watchers[folder] = watcher;
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException) { ErrorLog.Write(ex); }
        }
    }

    void Touch(params ReadOnlySpan<string> paths)
    {
        lock (_touched)
            foreach (var path in paths)
                if (Plan.IsPlanFile(path)) _touched.Add(path);
        Wait(Settle);
    }

    void Lost()
    {
        lock (_touched) _lost = true;
        Wait(Calm);
    }

    void Wait(TimeSpan time)
    {
        try { _settle.Change(time, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { } // la ventana se cerró
    }

    void TakeTouched()
    {
        string[] paths;
        bool search;
        lock (_touched)
        {
            (paths, search) = ([.. _touched], _lost);
            _touched.Clear();
            _lost = false;
        }
        if (!_on) return;
        Enqueue(() =>
        {
            // Uno que ya se conocía se lee solo; si apareció o se fue alguno, se busca otra vez.
            foreach (var path in paths)
                if (PhoneId.Of(path) is var id && _plans.TryGetValue(id, out var known) && File.Exists(path)) Reread(id, known);
                else search = true;
            if (search && _read) FindPlans();
            Tell();
            ShowPlans();
        });
    }

    void Reread(string id, PlanEntry known)
    {
        if (PlanIndex.Read(known.Path, known.Folder) is { Plan: not null } entry) _plans[id] = entry;
    }

    public void Dispose()
    {
        Stop();
        _settle.Dispose();
    }
}
