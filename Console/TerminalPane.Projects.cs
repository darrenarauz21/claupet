namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

/// <summary>
/// La lista de proyectos de la Terminal: las carpetas vinculadas con sus pestañas, que se pliegan y despliegan (plegado:
/// cuántas pestañas y un punto por cada una; desplegado: la rama y cómo está el repositorio, «↑2 · 3 sin commit»). Su
/// menú «⋯» abre una sesión ahí, abre la carpeta, edita la preparación de sus worktrees de sesión, limpia los worktrees
/// que ya cumplieron o lo desvincula (solo lo quita de la lista).
/// </summary>
sealed partial class TerminalPane
{
    const string DotsIcon = "M5,12 H5.01 M12,12 H12.01 M19,12 H19.01";
    const string FoldAllIcon = "M7,4 L12,9 L17,4 M7,20 L12,15 L17,20";

    readonly TerminalProjects _projects = TerminalProjects.Load();
    /// <summary>Cómo está el repositorio de cada proyecto y cuándo se leyó.</summary>
    readonly Dictionary<string, (GitStatus? Status, DateTime At)> _git = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _gitReading = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Los proyectos en el orden de la lista: los vinculados y, por si acaso, las carpetas con pestañas que no lo estén.</summary>
    List<string> Projects() =>
        _projects.Folders.Concat(_tabs.Select(t => t.ProjectFolder).Where(f => !_projects.Has(f)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    List<Tab> TabsOf(string folder) =>
        _tabs.Where(t => string.Equals(Path.TrimEndingDirectorySeparator(t.ProjectFolder), Path.TrimEndingDirectorySeparator(folder),
            StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Lo arrastró el borde de la lista: se recuerda la medida.</summary>
    public void SetListWidth(double width)
    {
        _projects.ListWidth = Math.Clamp(width, TerminalProjects.MinWidth, TerminalProjects.MaxWidth);
        _projects.Save();
    }

    /// <summary>Al abrir una sesión, su carpeta queda vinculada (la del proyecto, si la sesión va en su propio worktree).</summary>
    void LinkProject(string folder)
    {
        var project = SessionWorktrees.ProjectOf(folder);
        if (_projects.Link(project)) _projects.Save();
        RefreshGit(folder, force: true);
        if (project != folder) RefreshGit(project, force: true);
    }

    PressGuard? _listGuard;

    /// <summary>Rehace la lista; con el botón apretado sobre ella, al soltar (ver PressGuard).</summary>
    void RenderList()
    {
        (_listGuard ??= new PressGuard(_list, RenderListNow)).Run();
        SessionsChanged?.Invoke();
    }

    void RenderListNow()
    {
        PaintInFlight(); // se abrió o se cerró una pestaña, o un comando de una terminal empezó o terminó
        RenderDockTabs();
        var rows = new List<Control>();
        var projects = Projects();
        foreach (var folder in projects)
        {
            var tabs = TabsOf(folder);
            if (_look.IconsOnly)
            {
                // Solo íconos: cada proyecto con su ficha (sus iniciales y su color) y sus pestañas, con la cara de cada una.
                if (tabs.Count == 0) continue;
                rows.Add(IconGroup(folder, tabs, first: rows.Count == 0));
                continue;
            }
            RefreshGit(folder);
            var folded = _projects.IsFolded(folder);
            rows.Add(ProjectHead(folder, tabs, folded));
            if (folded) continue;
            foreach (var tab in tabs) rows.Add(_naming is { } naming && naming.Tab == tab ? naming.Row : TabItem(tab));
        }
        if (projects.Count == 0 && !_look.IconsOnly)
        {
            var empty = Ui.Text(L.T("Sin sesiones abiertas"), 13, _ink.Tertiary);
            empty.Margin = new Thickness(10, 8);
            rows.Add(empty);
        }
        Show(rows);
    }

    /// <summary>
    /// Cambia las filas por estas. La que se está escribiendo (el nombre de una pestaña) no se saca de la ventana: perdería
    /// el foco, y una sesión que trabaja rehace la lista a cada rato.
    /// </summary>
    void Show(List<Control> rows)
    {
        var at = _naming is { } naming ? rows.IndexOf(naming.Row) : -1;
        var shown = at < 0 ? -1 : _list.Children.IndexOf(rows[at]);
        if (at < 0) _naming = null;
        if (shown < 0)
        {
            _list.Children.Clear();
            _list.Children.AddRange(rows);
            return;
        }
        _list.Children.RemoveRange(shown + 1, _list.Children.Count - shown - 1);
        _list.Children.RemoveRange(0, shown);
        _list.Children.InsertRange(0, rows[..at]);
        _list.Children.AddRange(rows[(at + 1)..]);
    }

    /// <summary>La fila de un proyecto: la flecha, el nombre, la rama, el estado del repositorio y el «⋯» al pasar el cursor.</summary>
    Control ProjectHead(string folder, IReadOnlyList<Tab> tabs, bool folded)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } n ? n : folder;
        var status = _git.TryGetValue(folder, out var git) ? git.Status : null;
        // El proyecto es el repositorio: se muestra con su rama principal, no con la que quedó en su carpeta.
        var branch = SessionWorktrees.Default(folder) ?? status?.Branch ?? GitBranch.Of(folder);

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 26 };
        var chevron = Ui.Icon(folded ? Icons.Folded : Icons.Unfolded, _ink.Tertiary, 10, 2);
        chevron.Margin = new Thickness(0, 0, 7, 0);
        row.Children.Add(chevron);
        var label = Ui.Text(name, 12, _ink.Secondary, FontWeight.SemiBold);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(label, 1);
        row.Children.Add(label);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        if (folded && tabs.Count > 0)
        {
            // Plegado: cuántas pestañas y un punto por cada una, con su estado.
            right.Children.Add(Ui.Text(tabs.Count.ToString(), 11.5, _ink.Tertiary));
            foreach (var tab in tabs.Take(6))
            {
                // El mismo punto que la fila de la pestaña (Dot): también los shells y lo que corre en segundo plano.
                var dot = new Border
                {
                    Width = 6,
                    Height = 6,
                    CornerRadius = new CornerRadius(99),
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = Dot(tab),
                };
                if (Busy(tab)) Pulse(dot);
                right.Children.Add(dot);
            }
        }
        // El + a la vista si el proyecto no tiene pestañas; si tiene, al pasar el cursor, como el «⋯».
        Border? add = null;
        add = Ui.Press(Ui.Icon(Icons.Plus, _ink.Secondary, 13, 1.8), () => ShowNew(folder, add!),
            (b, on) => b.Background = on ? _ink.Track : Brushes.Transparent, L.T("Nueva pestaña aquí"));
        add.Width = 24;
        add.Height = 24;
        add.CornerRadius = new CornerRadius(999);
        add.Opacity = tabs.Count == 0 ? 1 : 0;
        ToolTip.SetTip(add, L.T("Nueva pestaña aquí"));
        right.Children.Add(add);
        Border? more = null;
        more = Ui.Press(Ui.Icon(DotsIcon, _ink.Secondary, 14, 3), () => ProjectMenu(more!, folder, tabs.Count),
            (b, on) => b.Background = on ? _ink.Track : Brushes.Transparent, L.T("Más opciones de {0}", name));
        more.Width = 24;
        more.Height = 24;
        more.CornerRadius = new CornerRadius(999);
        more.Opacity = 0;
        ToolTip.SetTip(more, L.T("Más opciones"));
        right.Children.Add(more);
        Grid.SetColumn(right, 2);
        row.Children.Add(right);

        var head = Ui.Press(row, () =>
        {
            _projects.SetFolded(folder, !folded);
            _projects.Save();
            RenderList();
        }, (b, on) =>
        {
            b.Background = on ? _ink.Pill : Brushes.Transparent;
            more.Opacity = on ? 1 : 0;
            add.Opacity = on || tabs.Count == 0 ? 1 : 0;
        }, folded ? L.T("Desplegar {0}", name) : L.T("Plegar {0}", name));
        head.Padding = new Thickness(6, 0, 2, 0);
        head.Margin = new Thickness(2, 6, 2, 0);
        head.CornerRadius = new CornerRadius(7);
        ToolTip.SetTip(head, folder);
        if (folded || branch is null && status is null) return head;
        // Desplegado: la rama y cómo está el repositorio, debajo del nombre («feat/x · ↑2 · 3 sin commit»).
        var info = new TextBlock
        {
            FontSize = 11.5,
            Foreground = _ink.Tertiary,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (branch is not null) info.Inlines!.Add(new Avalonia.Controls.Documents.Run(branch) { FontFamily = Mono });
        if (status is not null)
            info.Inlines!.Add(new Avalonia.Controls.Documents.Run((branch is not null ? " · " : "") + status.Summary)
            {
                Foreground = status.Changed > 0 || status.Ahead > 0 ? _ink.Secondary : _ink.Tertiary,
            });
        // Parece una sesión y se intenta abrir: al tocarla, la pestaña nueva en este proyecto.
        Border? open = null;
        open = Ui.Press(info, () => ShowNew(folder, open!), (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, L.T("Nueva pestaña aquí"));
        open.Padding = new Thickness(25, 2, 8, 2);
        open.Margin = new Thickness(2, 0, 2, 4);
        open.CornerRadius = new CornerRadius(7);
        ToolTip.SetTip(open, L.T("La rama de git de este proyecto; ↑ son commits sin subir. Toque para abrir una pestaña aquí."));
        return new StackPanel { Children = { head, open } };
    }

    void ProjectMenu(Control anchor, string folder, int sessions)
    {
        var shell = DefaultShell;
        var entries = new List<DropList.Entry>();
        if (shell is not null) entries.Add(new("terminal", L.T("Nueva terminal aquí ({0})", shell.Label), Action: true));
        entries.Add(new("nueva", L.T("Abrir un agente u otra pestaña aquí…"), Action: true));
        entries.Add(new("carpeta", L.T("Abrir la carpeta"), Action: true));
        // Con git: la preparación de los worktrees de sesión y la limpieza de los que ya cumplieron.
        var git = SessionWorktrees.Locate(folder) is not null;
        if (git)
        {
            entries.Add(new("preparar", L.T("Preparación de worktrees…"), Action: true));
            entries.Add(new("limpiar", L.T("Limpiar worktrees…"), Action: true));
        }
        entries.Add(new("desvincular", sessions > 0 ? L.T("Desvincular (cierra sus {0} pestañas)", sessions) : L.T("Desvincular el proyecto"), Danger: true));
        DropList.Show(anchor, _ink, entries, picked =>
        {
            switch (picked)
            {
                case "terminal" when shell is not null: OpenShell(shell, folder); break;
                case "nueva": ShowNew(folder, anchor); break;
                case "carpeta": _ = TopLevel.GetTopLevel(this)?.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder)); break;
                case "preparar": _ = EditSetupAsync(folder); break;
                case "limpiar": _ = CleanWorktreesAsync(folder); break;
                case "desvincular": Unlink(folder); break;
            }
        });
    }

    /// <summary>El comando de preparación del proyecto: corre en cada worktree de sesión nuevo antes de abrir el agente.</summary>
    internal async Task EditSetupAsync(string folder)
    {
        var shell = DefaultShell?.Label ?? L.T("la terminal por defecto");
        var value = await ConfirmCard.AskText(this, _ink, L.T("Preparación de worktrees"),
            L.T("Lo que corre en cada worktree de sesión nuevo de este proyecto, antes de abrir el agente (por ejemplo, instalar dependencias). Corre con {0}; cada línea es un paso y se corta en el primero que falle. Lo que deje corriendo se detiene al terminar. Se guarda en este equipo, no en el repositorio. Vacío: sin preparación.", shell),
            _projects.WorktreeOf(folder)?.Setup ?? "", L.T("Un comando por línea"), L.T("Guardar"), L.T("Cancelar"), multiline: true);
        if (value is null) return;
        _projects.WorktreeFor(folder).Setup = value.Trim() is { Length: > 0 } command ? command : null;
        _projects.Save();
    }

    /// <summary>
    /// Limpiar worktrees: primero la vista previa (lo que se borra y lo que se deja, con el porqué); si se confirma, se borran
    /// sin forzar nada y al final se dice cómo salió.
    /// </summary>
    internal async Task CleanWorktreesAsync(string folder)
    {
        IReadOnlyList<CleanupCandidate> preview;
        var dirs = Accounts().Select(a => a.ConfigDir).Append(global::Claupet.Account.DefaultDir).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Las pestañas se miran en el hilo de la interfaz, en el momento en que se pregunta (también justo antes de borrar).
        bool InUse(string path) => Dispatcher.UIThread.CheckAccess()
            ? _tabs.Any(t => Inside(t.Agent.Options.Folder, path))
            : Dispatcher.UIThread.Invoke(() => _tabs.Any(t => Inside(t.Agent.Options.Folder, path)));
        using (ConfirmCard.Busy(this, _ink, L.T("Revisando los worktrees…")))
            preview = await Task.Run(() => WorktreeCleanup.PreviewAsync(folder, InUse, dirs));
        var removable = preview.Where(c => c.Removable).ToList();
        var skipped = preview.Where(c => !c.Removable).ToList();
        if (removable.Count == 0)
        {
            await ConfirmCard.Tell(this, _ink, L.T("No hay worktrees para limpiar"),
                preview.Count == 0 ? L.T("Este proyecto no tiene otros worktrees.") : L.T("Se quedan todos:") + "\n" + Lines(skipped, withReason: true), L.T("Entendido"));
            return;
        }
        var text = L.T("Se borran la carpeta y la rama de estos, que ya están en su rama de origen:") + "\n" + Lines(removable, withReason: false);
        if (skipped.Count > 0) text += "\n\n" + L.T("Se quedan:") + "\n" + Lines(skipped, withReason: true);
        if (!await ConfirmCard.Ask(this, _ink, L.T("Limpiar worktrees"), text,
            removable.Count == 1 ? L.T("Borrar 1 worktree") : L.T("Borrar {0} worktrees", removable.Count), L.T("Cancelar"))) return;
        // Cada uno se vuelve a revisar entero justo antes de borrarlo (pestañas, otras sesiones, cambios, archivos locales).
        CleanupReport report;
        using (ConfirmCard.Busy(this, _ink, L.T("Borrando los worktrees…")))
            report = await Task.Run(() => WorktreeCleanup.RunAsync(folder, removable, InUse, dirs));
        var done = report.Removed.Count == 1 ? L.T("Se borró 1 worktree.") : L.T("Se borraron {0} worktrees.", report.Removed.Count);
        if (report.Failed.Count > 0)
            done += "\n\n" + L.T("No se pudieron borrar:") + "\n" + string.Join("\n", report.Failed.Select(f => "• " + Label(f.Item) + ": " + f.Why));
        if (report.KeptBranches.Count > 0)
            done += "\n\n" + L.T("Ramas que quedaron:") + "\n" + string.Join("\n", report.KeptBranches.Select(k => "• " + k.Branch + ": " + k.Why));
        RefreshGit(folder, force: true);
        await ConfirmCard.Tell(this, _ink, L.T("Limpieza lista"), done, L.T("Entendido"));

        static string Label(CleanupCandidate c) => (c.Branch ?? "?") + " · " + Path.GetFileName(Path.TrimEndingDirectorySeparator(c.Path));
        static string Lines(IEnumerable<CleanupCandidate> list, bool withReason) =>
            string.Join("\n", list.Select(c => "• " + Label(c) + (withReason && c.Skip is { } why ? ": " + why : "")));
    }

    /// <summary>Si la carpeta de una pestaña es esa o está dentro. Una carpeta vacía o inválida no está en ninguna.</summary>
    internal static bool Inside(string folder, string root)
    {
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(root)) return false;
        try
        {
            var a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            var b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>Quita el proyecto de la lista; si alguna de sus pestañas está trabajando, pregunta antes de detenerla.</summary>
    async void Unlink(string folder)
    {
        var working = TabsOf(folder).Count(IsWorking);
        if (working > 0 && !await ConfirmCard.Ask(this, _ink, L.T("¿Detener lo que está corriendo?"),
            working == 1 ? L.T("Una pestaña de este proyecto sigue trabajando. Si lo desvincula, se detiene.") : L.T("{0} pestañas de este proyecto siguen trabajando. Si lo desvincula, se detienen.", working),
            L.T("Detener y desvincular"), L.T("Seguir trabajando"))) return;
        UnlinkNow(folder);
    }

    void UnlinkNow(string folder)
    {
        foreach (var tab in TabsOf(folder))
        {
            tab.Agent.Dispose();
            tab.Shell?.Dispose();
            _tabs.Remove(tab);
            _tabState.Remove(tab);
            if (_current == tab) _current = null;
        }
        _projects.Unlink(folder);
        _projects.Save();
        _git.Remove(folder);
        _current ??= _tabs.FirstOrDefault();
        if (_current is null) _creating = true;
        Build();
        RenderList();
        TabsChanged?.Invoke();
        SaveOpen();
    }

    /// <summary>Pliega todos (o, si ya lo están, los despliega).</summary>
    void FoldAll()
    {
        var projects = Projects();
        var fold = !projects.All(_projects.IsFolded);
        foreach (var folder in projects) _projects.SetFolded(folder, fold);
        _projects.Save();
        RenderList();
        TabsChanged?.Invoke();
    }

    bool AllFolded => Projects() is { Count: > 0 } projects && projects.All(_projects.IsFolded);

    /// <summary>Vuelve a leer el estado del repositorio si es viejo (más de 20 s) o se pide; al llegar, rehace la lista.</summary>
    void RefreshGit(string folder, bool force = false)
    {
        if (_gitReading.Contains(folder)) return;
        if (!force && _git.TryGetValue(folder, out var known) && DateTime.UtcNow - known.At < TimeSpan.FromSeconds(20)) return;
        if (!Directory.Exists(folder)) return;
        _gitReading.Add(folder);
        _ = Task.Run(async () =>
        {
            var status = await GitStatus.ReadAsync(folder);
            Dispatcher.UIThread.Post(() =>
            {
                _gitReading.Remove(folder);
                var changed = !_git.TryGetValue(folder, out var old) || old.Status != status;
                _git[folder] = (status, DateTime.UtcNow);
                if (changed) RenderList();
            });
        });
    }
}
