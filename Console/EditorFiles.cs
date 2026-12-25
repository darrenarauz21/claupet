namespace Claupet;

using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

/// <summary>
/// Cómo estaba el panel de archivos del editor: la carpeta del proyecto, las carpetas abiertas, si se ve lo ignorado y si
/// el panel está a la vista. Va en editor/explorador.json junto a la sesión del editor (no es un ajuste).
/// </summary>
sealed class EditorExplorerState
{
    public string? Folder { get; set; }
    public List<string> Expanded { get; set; } = [];
    public bool ShowIgnored { get; set; }
    public bool Visible { get; set; } = true;
    /// <summary>«Abiertos» plegado arriba del árbol.</summary>
    public bool OpenFolded { get; set; }
    /// <summary>El ancho del panel, que se cambia arrastrando su borde.</summary>
    public double Width { get; set; } = EditorFiles.DefaultWidth;
    /// <summary>El panel va a la derecha del editor en vez de a la izquierda.</summary>
    public bool Right { get; set; }
    /// <summary>La Terminal dentro del editor (EditorPane.Dock.cs): si se ve, si va a la derecha y cuánto mide.</summary>
    public bool TerminalOpen { get; set; }
    public bool TerminalRight { get; set; }
    public double TerminalHeight { get; set; } = EditorPane.DockHeight;
    public double TerminalWidth { get; set; } = EditorPane.DockWidth;

    /// <summary>Otro archivo en vez del de la persona: las pruebas no tocan su estado.</summary>
    internal static string? FileForTests { get; set; }

    static string FilePath => FileForTests ?? DataFolder.In("editor", "explorador.json");

    public static EditorExplorerState Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<EditorExplorerState>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this), new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
    }
}

/// <summary>
/// El panel de la izquierda del editor: los archivos del proyecto como árbol (crear, renombrar, mover y mandar a la
/// Papelera, con Deshacer) y, en la otra pestaña, buscar en los archivos (EditorFiles.Search.cs). Arriba, el proyecto y
/// su rama; cada archivo lleva su estado de git y lo ignorado por .gitignore no se ve (el ojo lo muestra atenuado). Se
/// refresca solo cuando cambia el disco, también si el cambio lo hizo un agente. La Console pone Header arriba de la
/// columna y Body en su lista; el editor (su dueño) abre lo que se elige y muestra los avisos.
/// </summary>
sealed partial class EditorFiles
{
    /// <summary>El ancho del panel: el de siempre y entre cuánto se puede arrastrar su borde.</summary>
    public const double DefaultWidth = 264, MinWidth = 230, MaxWidth = 420;

    const string NewFileIcon = "M7,3 H14 L19,8 V20 A1,1 0 0 1 18,21 H7 A1,1 0 0 1 6,20 V4 A1,1 0 0 1 7,3 Z M12.5,11 V17 M9.5,14 H15.5";
    const string NewFolderIcon = Icons.FileFolder + " M12,10 V16 M9,13 H15";
    const string EyeIcon = "M2.5,12 C5,7 8.5,5 12,5 S19,7 21.5,12 C19,17 15.5,19 12,19 S5,17 2.5,12 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12 Z";

    /// <summary>Se eligió un archivo: abrirlo (y, si viene, ir a esa línea).</summary>
    public event Action<string, int?>? OpenRequested;
    /// <summary>Un clic en un archivo del árbol: abrirlo en la pestaña de vista previa (la cursiva, que el próximo reemplaza).</summary>
    public event Action<string>? PreviewRequested;
    /// <summary>Cambió lo de arriba (el modo, el proyecto, la rama): la Console vuelve a poner Header.</summary>
    public event Action? HeaderChanged;
    /// <summary>Un aviso corto para el editor; con deshacer, lleva el botón «Deshacer».</summary>
    public event Action<string, Action?>? Notice;
    /// <summary>Algo cambió de lugar o de nombre (ruta vieja, ruta nueva): el editor actualiza sus pestañas.</summary>
    public event Action<string, string>? Moved;
    /// <summary>Algo se fue a la Papelera: el editor cierra sus pestañas sin cambios.</summary>
    public event Action<string>? Trashed;
    /// <summary>El panel cambió de lado: la Console lo vuelve a poner.</summary>
    public event Action? PlaceChanged;

    /// <summary>Los proyectos que se ofrecen al cambiar de carpeta (los vinculados de la Terminal).</summary>
    public Func<IReadOnlyList<string>>? Projects { get; set; }

    readonly EditorExplorerState _state = EditorExplorerState.Load();
    readonly StackPanel _rows = new() { Spacing = 1, Margin = new Thickness(0, 0, 0, 12) };
    readonly Border _body;
    readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Las filas que se ven, en orden (para las flechas y para soltar lo que se arrastra).</summary>
    readonly List<(ProjectEntry Entry, Border Row, int Depth)> _visible = [];
    readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(500) };
    Ink _ink = Ink.For(false);
    string? _root;
    ProjectGit _git = ProjectGit.Empty;
    string? _branch;
    string? _selected;
    string? _active;
    /// <summary>La fila que se está nombrando: un archivo o carpeta que ya existe, o uno nuevo dentro de una carpeta.</summary>
    (string? Path, string Folder, bool NewFolder, bool New)? _naming;
    FileSystemWatcher? _watcher;
    /// <summary>Cambiaron archivos (no solo su contenido): la lista para Ctrl+P y buscar se vuelve a armar.</summary>
    bool _indexStale = true;
    IReadOnlyList<string> _index = [];
    Task<IReadOnlyList<string>>? _indexing;
    bool _searchMode;
    /// <summary>Para no pisar con una lectura de git vieja una más nueva.</summary>
    int _gitRead;
    /// <summary>El editor no se ve: no se vigila el disco ni se lee git (al volver, se lee todo de nuevo).</summary>
    bool _paused = true;

    public EditorFiles()
    {
        _body = new Border { Child = new StackPanel { Children = { _openList, _rows } }, Focusable = true, FocusAdorner = null, Background = Brushes.Transparent };
        _body.KeyDown += (_, e) => Key(e);
        _refresh.Tick += (_, _) =>
        {
            _refresh.Stop();
            Reload();
        };
        foreach (var folder in _state.Expanded) _expanded.Add(folder);
        if (_state.Folder is { } saved && Directory.Exists(saved)) SetRootNow(saved);
    }

    /// <summary>El editor apareció: vuelve a vigilar el disco y a leer git.</summary>
    public void Resume()
    {
        if (!_paused) return;
        _paused = false;
        _indexStale = true;
        Watch();
        Reload();
    }

    /// <summary>El editor dejó de verse (otra sección de la Console, o se cerró): deja de vigilar y descarta lo que llegue tarde.</summary>
    public void Pause()
    {
        if (_paused) return;
        _paused = true;
        _refresh.Stop();
        _searchLater.Stop();
        _searching?.Cancel();
        _watcher?.Dispose();
        _watcher = null;
        _gitRead++;
    }

    public string? Root => _root;
    public bool Visible
    {
        get => _state.Visible;
        set
        {
            _state.Visible = value;
            _state.Save();
        }
    }
    /// <summary>El ancho del panel (se cambia arrastrando su borde y se recuerda).</summary>
    public double PanelWidth
    {
        get => Math.Clamp(_state.Width, MinWidth, MaxWidth);
        set
        {
            _state.Width = Math.Clamp(value, MinWidth, MaxWidth);
            _state.Save();
        }
    }
    /// <summary>El panel va a la derecha del editor (desde ⋯ o arrastrando su ícono de puntos); se recuerda.</summary>
    public bool OnRight
    {
        get => _state.Right;
        set
        {
            if (_state.Right == value) return;
            _state.Right = value;
            _state.Save();
            PlaceChanged?.Invoke();
        }
    }
    /// <summary>Cómo está el panel (y la Terminal del editor, que se guarda con él).</summary>
    internal EditorExplorerState State => _state;
    public bool SearchMode => _searchMode;
    /// <summary>La lista que va en la columna (el árbol o los resultados).</summary>
    public Control Body => _body;

    public void SetInk(Ink ink)
    {
        _ink = ink;
        Render();
    }

    /// <summary>Cambia la carpeta del proyecto (la del panel, Ctrl+P y buscar).</summary>
    public void SetRoot(string folder)
    {
        SetRootNow(folder);
        _state.Folder = _root;
        _state.Save();
        HeaderChanged?.Invoke();
    }

    void SetRootNow(string folder)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        _git = ProjectGit.Empty;
        _branch = null;
        _indexStale = true;
        _index = [];
        _selected = null;
        Watch();
        Reload();
    }

    /// <summary>Si no hay carpeta todavía, toma la del proyecto donde está ese archivo (al abrir uno).</summary>
    public void Adopt(string file)
    {
        if (_root is not null) return;
        var project = Projects?.Invoke().FirstOrDefault(p => Inside(p, file));
        if (project is not null) SetRoot(project);
    }

    /// <summary>El archivo que se ve en el editor: su fila se marca.</summary>
    public void SetActive(string? path)
    {
        if (string.Equals(_active, path, StringComparison.OrdinalIgnoreCase)) return;
        _active = path;
        if (!_searchMode) Render();
    }

    /// <summary>Abre las carpetas hasta ese archivo y lo marca (al abrirlo desde Ctrl+P o desde los resultados).</summary>
    public void Reveal(string path)
    {
        if (_root is null || !Inside(_root, path)) return;
        for (var folder = Path.GetDirectoryName(path); folder is not null && Inside(_root, folder) && !Same(folder, _root); folder = Path.GetDirectoryName(folder))
            _expanded.Add(folder);
        _selected = path;
        SaveExpanded();
        if (!_searchMode) Render();
    }

    static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    static bool Inside(string folder, string path)
    {
        var f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var p = Path.GetFullPath(path);
        return Same(f, p) || p.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // ── Disco y git ─────────────────────────────────────────────────────────────────────────

    void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        if (_root is null || _paused) return;
        try
        {
            _watcher = new FileSystemWatcher(_root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
            };
            void Changed(string path, bool structure)
            {
                var relative = path.Length > _root!.Length ? path[(_root.Length + 1)..].Replace('\\', '/') : "";
                // Dentro de .git, solo el índice y HEAD dicen algo (un commit, otra rama).
                if (relative.StartsWith(".git/", StringComparison.Ordinal) && relative is not (".git/index" or ".git/HEAD")) return;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_paused) return;
                    if (structure) _indexStale = true;
                    _refresh.Stop();
                    _refresh.Start();
                });
            }
            _watcher.Created += (_, e) => Changed(e.FullPath, true);
            _watcher.Deleted += (_, e) => Changed(e.FullPath, true);
            _watcher.Renamed += (_, e) => Changed(e.FullPath, true);
            _watcher.Changed += (_, e) => Changed(e.FullPath, false);
            _watcher.Error += (_, _) => Dispatcher.UIThread.Post(() => { _indexStale = true; _refresh.Start(); });
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException) { ErrorLog.Write(ex); }
    }

    /// <summary>Vuelve a leer git y la carpeta; el árbol se rehace al llegar.</summary>
    void Reload()
    {
        Render();
        if (_root is not { } root || _paused) return;
        var read = ++_gitRead;
        _ = Task.Run(async () =>
        {
            var git = await ProjectGit.ReadAsync(root);
            var status = await GitStatus.ReadAsync(root);
            Dispatcher.UIThread.Post(() =>
            {
                if (read != _gitRead || _root != root || _paused) return;
                _git = git;
                var branchChanged = _branch != status?.Branch;
                _branch = status?.Branch;
                if (branchChanged) HeaderChanged?.Invoke();
                if (!_searchMode) Render();
            });
        });
    }

    /// <summary>Todos los archivos del proyecto (relativos), para Ctrl+P y buscar; se rearma si algo cambió de lugar.</summary>
    public async Task<IReadOnlyList<string>> IndexAsync(bool ignored = false)
    {
        if (_root is not { } root) return [];
        if (ignored) return await ProjectFiles.IndexAsync(root, ignored: true);
        if (!_indexStale) return _index;
        if (_indexing is null)
        {
            _indexStale = false;
            _indexing = ProjectFiles.IndexAsync(root);
        }
        var task = _indexing;
        try
        {
            var list = await task;
            if (_root == root) _index = list;
            return list;
        }
        finally { if (_indexing == task) _indexing = null; }
    }

    /// <summary>Para las pruebas: la lista de archivos ya armada (así no se espera a la de segundo plano).</summary>
    internal void UseIndex(IReadOnlyList<string> index)
    {
        _index = index;
        _indexStale = false;
    }

    void SaveExpanded()
    {
        _state.Expanded = _expanded.Where(Directory.Exists).Take(400).ToList();
        _state.Save();
    }

    // ── Cabecera ────────────────────────────────────────────────────────────────────────────

    /// <summary>Archivos | Buscar, las acciones del árbol (o los campos de buscar) y el proyecto con su rama.</summary>
    public Control Header()
    {
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(2, 0, 2, 6) };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var seg = new Border { Background = _ink.Pill, CornerRadius = new CornerRadius(999), Padding = new Thickness(2) };
        var segs = new StackPanel { Orientation = Orientation.Horizontal };
        segs.Children.Add(Segment(Icons.FileFolder, L.T("Archivos · Ctrl+Mayús+E"), !_searchMode, () => ShowFiles()));
        segs.Children.Add(Segment(Icons.Search, L.T("Buscar en los archivos · Ctrl+Mayús+F"), _searchMode, () => ShowSearch()));
        seg.Child = segs;
        top.Children.Add(seg);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        if (!_searchMode && _root is not null)
        {
            tools.Children.Add(Tool(NewFileIcon, L.T("Archivo nuevo"), () => StartNew(folder: false)));
            tools.Children.Add(Tool(NewFolderIcon, L.T("Carpeta nueva"), () => StartNew(folder: true)));
            tools.Children.Add(Tool(Icons.UpDown, L.T("Plegar todo"), CollapseAll));
            tools.Children.Add(Tool(EyeIcon, _state.ShowIgnored ? L.T("Ocultar lo ignorado por .gitignore") : L.T("Mostrar lo ignorado por .gitignore"), ToggleIgnored, on: _state.ShowIgnored));
        }
        tools.Children.Add(PlaceGrip());
        Grid.SetColumn(tools, 2);
        top.Children.Add(tools);
        panel.Children.Add(top);
        panel.Children.Add(ProjectRow());
        if (_searchMode && _root is not null) panel.Children.Add(SearchFields());
        return panel;
    }

    Control ProjectRow()
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        row.Children.Add(Ui.Icon(Icons.FileFolder, _ink.Secondary, 15));
        var name = Ui.Text(_root is null ? L.T("Elegir una carpeta…") : Path.GetFileName(_root), 13.5, _root is null ? _ink.Secondary : _ink.Text,
            _root is null ? FontWeight.Normal : FontWeight.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Margin = new Thickness(8, 0, 6, 0);
        Grid.SetColumn(name, 1);
        row.Children.Add(name);
        if (_branch is { } branch)
        {
            var b = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            b.Children.Add(Ui.Icon(Icons.Branch, _ink.Tertiary, 12));
            var text = Ui.Text(branch, 11.5, _ink.Tertiary);
            text.MaxWidth = 120;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            b.Children.Add(text);
            ToolTip.SetTip(b, branch);
            Grid.SetColumn(b, 2);
            row.Children.Add(b);
        }
        Border? press = null;
        press = Ui.Press(row, () => PickProject(press!), (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, L.T("Cambiar de proyecto"));
        press.Padding = new Thickness(10, 6);
        press.CornerRadius = new CornerRadius(10);
        ToolTip.SetTip(press, _root is null ? L.T("Elegir la carpeta del proyecto") : _root + "\n" + L.T("Cambiar de proyecto"));
        return press;
    }

    void PickProject(Control anchor)
    {
        var projects = (Projects?.Invoke() ?? []).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();
        var entries = projects.Select(p => new DropList.Entry(p, Path.GetFileName(Path.TrimEndingDirectorySeparator(p)), Selected: _root is not null && Same(p, _root))).ToList();
        entries.Add(new DropList.Entry("*", L.T("Buscar una carpeta…"), Action: true));
        DropList.Show(anchor, _ink, entries, async picked =>
        {
            if (picked is null) return;
            if (picked != "*")
            {
                SetRoot(picked);
                return;
            }
            if (TopLevel.GetTopLevel(anchor)?.StorageProvider is not { } storage) return;
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("Carpeta del proyecto"), AllowMultiple = false });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path) SetRoot(path);
        });
    }

    public void ShowFiles()
    {
        if (_searchMode)
        {
            _searchMode = false;
            HeaderChanged?.Invoke();
        }
        Render();
        _body.Focus();
    }

    // ── Árbol ───────────────────────────────────────────────────────────────────────────────

    public void Render()
    {
        RenderOpen();
        if (_searchMode)
        {
            RenderResults();
            return;
        }
        _rows.Children.Clear();
        _visible.Clear();
        if (_root is null)
        {
            _rows.Children.Add(Hint(L.T("Elija la carpeta del proyecto para ver sus archivos, abrirlos con Ctrl+P y buscar en ellos.")));
            // Los proyectos de la Terminal, a un clic.
            foreach (var project in (Projects?.Invoke() ?? []).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Take(10))
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                line.Children.Add(Ui.Icon(Icons.FileFolder, _ink.Tertiary, 15));
                line.Children.Add(Ui.Text(Path.GetFileName(Path.TrimEndingDirectorySeparator(project)), 13, _ink.Secondary));
                var chosen = project;
                var row = Ui.Press(line, () => SetRoot(chosen), (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, project);
                row.Padding = new Thickness(10, 6);
                row.CornerRadius = new CornerRadius(8);
                ToolTip.SetTip(row, project);
                _rows.Children.Add(row);
            }
            AddRecents();
            return;
        }
        if (!Directory.Exists(_root))
        {
            _rows.Children.Add(Hint(L.T("La carpeta «{0}» ya no está.", _root)));
            return;
        }
        if (_naming is { New: true } atRoot && Same(atRoot.Folder, _root)) _rows.Children.Add(NamingRow(atRoot, 0));
        Walk(_root, 0);
        if (_visible.Count == 0 && _naming is null) _rows.Children.Add(Hint(L.T("La carpeta está vacía.")));
        else _rows.Children.Add(Hint(L.T("Clic derecho para más acciones. F2 cambia el nombre, Supr manda a la Papelera y arrastrar mueve.")));
    }

    void Walk(string folder, int depth)
    {
        foreach (var entry in ProjectFiles.List(folder))
        {
            var relative = ProjectFiles.Relative(_root!, entry.Path);
            var ignored = _git.IsIgnored(relative, entry.Folder);
            if (ignored && !_state.ShowIgnored) continue;
            if (_naming is { New: false } renaming && Same(renaming.Path!, entry.Path))
            {
                _rows.Children.Add(NamingRow(renaming, depth));
                continue;
            }
            var row = Row(entry, relative, depth, ignored);
            _rows.Children.Add(row);
            _visible.Add((entry, row, depth));
            if (entry.Folder && _expanded.Contains(entry.Path))
            {
                if (_naming is { New: true } inside && Same(inside.Folder, entry.Path)) _rows.Children.Add(NamingRow(inside, depth + 1));
                Walk(entry.Path, depth + 1);
            }
        }
    }

    Border Row(ProjectEntry entry, string relative, int depth, bool ignored)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("14,Auto,*,Auto"), Height = 26 };
        if (entry.Folder)
        {
            var chevron = Ui.Icon(Icons.Folded, _ink.Tertiary, 12);
            if (_expanded.Contains(entry.Path)) chevron.RenderTransform = new RotateTransform(90);
            grid.Children.Add(chevron);
        }
        var icon = FileKinds.Icon(entry.Name, entry.Folder, entry.Folder && _expanded.Contains(entry.Path), _ink);
        icon.Margin = new Thickness(2, 0, 6, 0);
        Grid.SetColumn(icon, 1);
        grid.Children.Add(icon);
        var active = !entry.Folder && _active is not null && Same(_active, entry.Path);
        var selected = _selected is not null && Same(_selected, entry.Path);
        var name = Ui.Text(entry.Name, 13, active || selected ? _ink.Text : _ink.Secondary, active ? FontWeight.SemiBold : FontWeight.Normal);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(name, 2);
        grid.Children.Add(name);
        if (Mark(entry, relative) is { } mark)
        {
            Grid.SetColumn(mark, 3);
            grid.Children.Add(mark);
        }
        var row = new Border
        {
            Child = grid,
            Padding = new Thickness(6 + depth * 14, 0, 8, 0),
            CornerRadius = new CornerRadius(7),
            Background = selected || active ? _ink.Pill : Brushes.Transparent,
            Opacity = ignored ? 0.5 : 1,
            Cursor = Ui.Hand,
        };
        ToolTip.SetTip(row, relative);
        Ui.AutomationName(row, entry.Name);
        row.PointerEntered += (_, _) => { if (!IsMarked(entry)) row.Background = _ink.Pill; };
        row.PointerExited += (_, _) => { if (!IsMarked(entry) && _dropTarget != row) row.Background = Brushes.Transparent; };
        Drag(row, entry);
        return row;
    }

    bool IsSelected(ProjectEntry entry) => _selected is not null && Same(_selected, entry.Path);

    /// <summary>Elegida en el árbol o abierta en el editor: queda con fondo.</summary>
    bool IsMarked(ProjectEntry entry) => IsSelected(entry) || (!entry.Folder && _active is not null && Same(_active, entry.Path));

    /// <summary>La letra de git (M, A, D, U) de un archivo, o el punto de una carpeta con cambios adentro.</summary>
    Control? Mark(ProjectEntry entry, string relative)
    {
        if (entry.Folder)
        {
            if (!_git.HasChangesIn(relative)) return null;
            var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = _ink.Warn, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 3, 0) };
            ToolTip.SetTip(dot, L.T("Hay cambios adentro"));
            return dot;
        }
        var (letter, brush, tip) = _git.MarkOf(relative) switch
        {
            GitMark.Modified => ("M", _ink.Warn, L.T("Modificado")),
            GitMark.Added => ("A", _ink.String, L.T("Nuevo")),
            GitMark.Deleted => ("D", _ink.Danger, L.T("Borrado")),
            GitMark.Conflict => ("U", _ink.Danger, L.T("En conflicto")),
            _ => ("", _ink.Text, ""),
        };
        if (letter.Length == 0) return null;
        var text = Ui.Text(letter, 11, brush, FontWeight.SemiBold, Ink.Mono);
        text.Margin = new Thickness(6, 0, 0, 0);
        text.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(text, tip);
        return text;
    }

    /// <summary>La fila con el nombre para escribir: Intro lo guarda, Esc lo deja como estaba (y salir de ella también guarda).</summary>
    Control NamingRow((string? Path, string Folder, bool NewFolder, bool New) naming, int depth)
    {
        var isFolder = naming.New ? naming.NewFolder : naming.Path is { } p && Directory.Exists(p);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("14,Auto,*"), Height = 28 };
        var icon = FileKinds.Icon(naming.New ? "" : Path.GetFileName(naming.Path!), isFolder, false, _ink);
        icon.Margin = new Thickness(2, 0, 6, 0);
        Grid.SetColumn(icon, 1);
        grid.Children.Add(icon);
        var original = naming.New ? "" : Path.GetFileName(naming.Path!);
        var box = new TextBox
        {
            Text = original,
            FontSize = 13,
            FontFamily = Ink.Sans,
            MinHeight = 0,
            Height = 24,
            Padding = new Thickness(6, 2),
            VerticalContentAlignment = VerticalAlignment.Center,
            CaretBrush = _ink.Accent,
        };
        Grid.SetColumn(box, 2);
        grid.Children.Add(box);
        var done = false;
        void Finish(bool keep)
        {
            if (done) return;
            done = true;
            Commit(naming, keep ? box.Text?.Trim() ?? "" : null, () => { done = false; Dispatcher.UIThread.Post(() => box.Focus()); });
        }
        // Antes que el cuadro: Intro y Esc son de la fila.
        box.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; Finish(true); }
            else if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Finish(false); }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // Clic en otra parte de la Console: se guarda. Cambiar de ventana (Alt+Tab) deja la fila como está.
        box.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (done || TopLevel.GetTopLevel(box) is not { } top || box.IsFocused) return;
            if (top.FocusManager?.GetFocusedElement() is Visual focused && TopLevel.GetTopLevel(focused) == top) Finish(true);
        });
        box.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            // El nombre sin la extensión queda elegido, como en el Explorador de Windows.
            var dot = isFolder ? -1 : original.LastIndexOf('.');
            box.SelectionStart = 0;
            box.SelectionEnd = dot > 0 ? dot : original.Length;
        }, DispatcherPriority.Loaded);
        return new Border { Child = grid, Padding = new Thickness(6 + depth * 14, 0, 8, 0) };
    }

    /// <summary>Crea o renombra con lo escrito; si no sirve, avisa y deja la fila abierta (retry vuelve a poner el foco).</summary>
    void Commit((string? Path, string Folder, bool NewFolder, bool New) naming, string? name, Action retry)
    {
        if (name is null || name.Length == 0 || (!naming.New && name == Path.GetFileName(naming.Path!)))
        {
            _naming = null;
            Render();
            _body.Focus();
            return;
        }
        try
        {
            if (naming.New)
            {
                var path = ProjectFiles.Create(naming.Folder, name, naming.NewFolder);
                _naming = null;
                _selected = path;
                _indexStale = true;
                Render();
                if (!naming.NewFolder) OpenRequested?.Invoke(path, null);
                else _body.Focus();
            }
            else
            {
                var old = naming.Path!;
                var path = ProjectFiles.Rename(old, name);
                _naming = null;
                _selected = path;
                Rekey(old, path);
                _indexStale = true;
                Render();
                _body.Focus();
                Moved?.Invoke(old, path);
                Notice?.Invoke(L.T("«{0}» ahora se llama «{1}»", Path.GetFileName(old), name), () =>
                {
                    var back = ProjectFiles.Rename(path, Path.GetFileName(old));
                    Rekey(path, back);
                    _selected = back;
                    Moved?.Invoke(path, back);
                    Render();
                });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice?.Invoke(ex.Message, null);
            retry();
        }
    }

    /// <summary>Las carpetas abiertas que estaban dentro de lo que cambió de lugar siguen abiertas en el lugar nuevo.</summary>
    void Rekey(string old, string now)
    {
        foreach (var folder in _expanded.ToList())
        {
            if (Same(folder, old)) { _expanded.Remove(folder); _expanded.Add(now); }
            else if (folder.StartsWith(old + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                _expanded.Remove(folder);
                _expanded.Add(now + folder[old.Length..]);
            }
        }
        SaveExpanded();
    }

    // ── Acciones ────────────────────────────────────────────────────────────────────────────

    /// <summary>La carpeta donde va lo nuevo: la elegida, la del archivo elegido o la raíz.</summary>
    string TargetFolder() =>
        _selected is { } s && Directory.Exists(s) ? s : _selected is { } f && File.Exists(f) ? Path.GetDirectoryName(f)! : _root!;

    void StartNew(bool folder, string? into = null)
    {
        if (_root is null) return;
        var target = into ?? TargetFolder();
        if (!Same(target, _root)) _expanded.Add(target);
        _naming = (null, target, folder, true);
        if (_searchMode) ShowFiles();
        Render();
    }

    void StartRename(string path)
    {
        if (_root is not null && Same(path, _root)) return;
        _naming = (path, Path.GetDirectoryName(path)!, false, false);
        Render();
    }

    void CollapseAll()
    {
        _expanded.Clear();
        SaveExpanded();
        Render();
    }

    void ToggleIgnored()
    {
        _state.ShowIgnored = !_state.ShowIgnored;
        _state.Save();
        HeaderChanged?.Invoke();
        Render();
    }

    void ToTrash(string path)
    {
        if (_root is not null && Same(path, _root)) return;
        try
        {
            var item = Trash.Send(path);
            if (_selected is not null && Same(_selected, path)) _selected = null;
            _indexStale = true;
            Trashed?.Invoke(path);
            Render();
            _body.Focus();
            Notice?.Invoke(L.T("«{0}» se fue a la Papelera", Path.GetFileName(path)), item.Stored.Length > 0 ? () =>
            {
                Trash.Restore(item);
                _selected = item.Original;
                _indexStale = true;
                Render();
            } : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice?.Invoke(ex.Message, null);
        }
    }

    void MoveTo(string path, string folder)
    {
        try
        {
            var from = Path.GetDirectoryName(path)!;
            var now = ProjectFiles.Move(path, folder);
            if (Same(now, path)) return;
            _expanded.Add(folder);
            Rekey(path, now);
            _selected = now;
            _indexStale = true;
            Moved?.Invoke(path, now);
            Render();
            Notice?.Invoke(L.T("Se movió a «{0}»", Same(folder, _root!) ? Path.GetFileName(_root!) : ProjectFiles.Relative(_root!, folder)), () =>
            {
                var back = ProjectFiles.Move(now, from);
                Rekey(now, back);
                _selected = back;
                Moved?.Invoke(now, back);
                Render();
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice?.Invoke(ex.Message, null);
        }
    }

    void Menu(Control anchor, ProjectEntry? entry)
    {
        var reveal = OperatingSystem.IsWindows() ? L.T("Mostrar en el Explorador de Windows")
            : OperatingSystem.IsMacOS() ? L.T("Mostrar en el Finder") : L.T("Abrir la carpeta");
        List<DropList.Entry> entries = [new("newfile", L.T("Archivo nuevo")), new("newfolder", L.T("Carpeta nueva"))];
        if (entry is not null)
        {
            entries.Add(new("rename", L.T("Cambiar el nombre · F2")));
            entries.Add(new("copy", L.T("Copiar la ruta")));
            entries.Add(new("copyrel", L.T("Copiar la ruta relativa")));
            entries.Add(new("reveal", reveal));
            if (entry.Folder) entries.Add(new("search", L.T("Buscar en esta carpeta")));
            entries.Add(new("trash", L.T("Mandar a la Papelera · Supr"), Action: true, Danger: true));
        }
        DropList.Show(anchor, _ink, entries, picked =>
        {
            var folder = entry is null ? _root! : entry.Folder ? entry.Path : Path.GetDirectoryName(entry.Path)!;
            switch (picked)
            {
                case "newfile": StartNew(false, folder); break;
                case "newfolder": StartNew(true, folder); break;
                case "rename": StartRename(entry!.Path); break;
                case "copy": _ = TopLevel.GetTopLevel(_body)?.Clipboard?.SetTextAsync(entry!.Path); Notice?.Invoke(L.T("Ruta copiada"), null); break;
                case "copyrel": _ = TopLevel.GetTopLevel(_body)?.Clipboard?.SetTextAsync(ProjectFiles.Relative(_root!, entry!.Path)); Notice?.Invoke(L.T("Ruta copiada"), null); break;
                case "reveal": Shell.Reveal(entry!.Path); break;
                case "search": ShowSearch(include: ProjectFiles.Relative(_root!, entry!.Path) + "/"); break;
                case "trash": ToTrash(entry!.Path); break;
            }
        });
    }

    /// <summary>Una carpeta se abre o se cierra; un archivo se abre: fijo (pin) o en la pestaña de vista previa.</summary>
    void Activate(ProjectEntry entry, bool pin)
    {
        _selected = entry.Path;
        if (entry.Folder)
        {
            if (!_expanded.Remove(entry.Path)) _expanded.Add(entry.Path);
            SaveExpanded();
            Render();
            _body.Focus();
        }
        else
        {
            Render();
            if (pin) OpenRequested?.Invoke(entry.Path, null);
            else PreviewRequested?.Invoke(entry.Path);
        }
    }

    // ── Arrastrar y el mouse ────────────────────────────────────────────────────────────────

    Border? _dropTarget;

    /// <summary>
    /// Clic abre en la vista previa (o abre y cierra la carpeta), doble clic lo deja fijo, clic derecho trae el menú y
    /// arrastrar sobre una carpeta mueve.
    /// </summary>
    void Drag(Border row, ProjectEntry entry)
    {
        Point? start = null;
        var dragging = false;
        var clicks = 1;
        row.PointerPressed += (_, e) =>
        {
            var point = e.GetCurrentPoint(row);
            if (point.Properties.IsRightButtonPressed)
            {
                e.Handled = true;
                _selected = entry.Path;
                Render();
                if (_visible.FirstOrDefault(v => Same(v.Entry.Path, entry.Path)).Row is { } fresh) Menu(fresh, entry);
                return;
            }
            if (!point.Properties.IsLeftButtonPressed) return;
            start = e.GetPosition(_rows);
            clicks = e.ClickCount;
            dragging = false;
            e.Pointer.Capture(row);
            e.Handled = true;
        };
        row.PointerMoved += (_, e) =>
        {
            if (start is not { } s) return;
            var at = e.GetPosition(_rows);
            if (!dragging && Math.Abs(at.Y - s.Y) + Math.Abs(at.X - s.X) < 6) return;
            dragging = true;
            ShowDrop(FolderAt(at.Y, entry));
        };
        row.PointerReleased += (_, e) =>
        {
            if (start is null) return;
            start = null;
            e.Pointer.Capture(null);
            e.Handled = true;
            var target = _dropTarget;
            ShowDrop(null);
            if (!dragging)
            {
                // El segundo clic de un doble clic no vuelve a cerrar la carpeta; en un archivo, lo deja fijo.
                if (clicks < 2 || !entry.Folder) Activate(entry, pin: clicks >= 2);
                return;
            }
            dragging = false;
            var folder = _visible.FirstOrDefault(v => v.Row == target).Entry;
            if (folder is not null) MoveTo(entry.Path, folder.Path);
        };
        row.PointerCaptureLost += (_, _) =>
        {
            start = null;
            dragging = false;
            ShowDrop(null);
        };
    }

    /// <summary>La carpeta donde caería lo arrastrado a esa altura: la fila, o la carpeta de un archivo. Nunca él mismo.</summary>
    Border? FolderAt(double y, ProjectEntry dragged)
    {
        foreach (var (entry, row, depth) in _visible)
        {
            if (y < row.Bounds.Top || y > row.Bounds.Bottom) continue;
            var target = entry.Folder ? entry : _visible.FirstOrDefault(v => v.Entry.Folder && Same(v.Entry.Path, Path.GetDirectoryName(entry.Path)!)).Entry;
            if (target is null || Same(target.Path, dragged.Path) || Inside(dragged.Path, target.Path) && dragged.Folder) return null;
            if (Same(Path.GetDirectoryName(dragged.Path)!, target.Path)) return null;
            return _visible.First(v => v.Entry == target).Row;
        }
        return null;
    }

    void ShowDrop(Border? target)
    {
        if (_dropTarget == target) return;
        if (_dropTarget is { } old)
        {
            old.Background = Brushes.Transparent;
        }
        _dropTarget = target;
        if (target is not null)
        {
            target.Background = _ink.Pill;
        }
    }

    // ── Teclado ─────────────────────────────────────────────────────────────────────────────

    void Key(KeyEventArgs e)
    {
        if (_searchMode || _naming is not null) return;
        var at = _selected is null ? -1 : _visible.FindIndex(v => Same(v.Entry.Path, _selected));
        var current = at >= 0 ? _visible[at].Entry : null;
        switch (e.Key)
        {
            case Avalonia.Input.Key.Down when _visible.Count > 0: Select(Math.Min(at + 1, _visible.Count - 1)); break;
            case Avalonia.Input.Key.Up when _visible.Count > 0: Select(Math.Max(at - 1, 0)); break;
            case Avalonia.Input.Key.Right when current is { Folder: true }:
                if (_expanded.Add(current.Path)) { SaveExpanded(); Render(); }
                else Select(Math.Min(at + 1, _visible.Count - 1));
                break;
            case Avalonia.Input.Key.Left when current is not null:
                if (current.Folder && _expanded.Remove(current.Path)) { SaveExpanded(); Render(); }
                else if (_visible.FindIndex(v => Same(v.Entry.Path, Path.GetDirectoryName(current.Path)!)) is var parent and >= 0) Select(parent);
                break;
            case Avalonia.Input.Key.Enter when current is not null: Activate(current, pin: true); break;
            case Avalonia.Input.Key.F2 when current is not null: StartRename(current.Path); break;
            case Avalonia.Input.Key.Delete when current is not null: ToTrash(current.Path); break;
            default: return;
        }
        e.Handled = true;
    }

    void Select(int index)
    {
        if (index < 0 || index >= _visible.Count) return;
        _selected = _visible[index].Entry.Path;
        Render();
        if (_visible.FirstOrDefault(v => Same(v.Entry.Path, _selected)).Row is { } row) row.BringIntoView();
        _body.Focus();
    }

    // ── Piezas ──────────────────────────────────────────────────────────────────────────────

    TextBlock Hint(string text)
    {
        var hint = Ui.Text(text, 12, _ink.Tertiary);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(10, 10, 10, 4);
        hint.LineHeight = 18;
        return hint;
    }

    Border Tool(string icon, string name, Action onClick, bool on = false) =>
        Ui.IconButton(_ink, icon, name, onClick, 28, 15, color: on ? _ink.Accent : _ink.Tertiary, background: on ? _ink.Pill : null, radius: 8);

    Border Segment(string icon, string name, bool on, Action onClick) =>
        Ui.IconButton(_ink, icon, name, onClick, 34, 15, color: on ? _ink.Text : _ink.Tertiary, background: on ? _ink.Raised : null,
            hover: _ink.Track, height: 26, still: on);
}
