namespace Claupet;

/// <summary>Un worktree de «git worktree list --porcelain»: su carpeta, su rama (null si no está en una) y si está bloqueado o ya no está su carpeta.</summary>
sealed record WorktreeEntry(string Path, string? Branch, bool Locked, bool Prunable);

/// <summary>Un worktree que se puede limpiar (Skip null) o que se deja, con el porqué. Base: la rama donde ya está su trabajo.</summary>
sealed record CleanupCandidate(string Path, string? Branch, string? Base, string? Skip)
{
    public bool Removable => Skip is null;
}

/// <summary>Lo que hizo la limpieza: lo que se borró, lo que no se pudo (con el porqué) y las ramas que quedaron (con el porqué).</summary>
sealed record CleanupReport(IReadOnlyList<CleanupCandidate> Removed, IReadOnlyList<(CleanupCandidate Item, string Why)> Failed,
    IReadOnlyList<(string Branch, string Why)> KeptBranches);

/// <summary>
/// Limpiar los worktrees que ya cumplieron: primero una vista previa y, si la persona confirma, se borran. Solo se ofrecen
/// los que creó Claupet (su rama guardó de dónde salió, o es una carpeta «proyecto-sesion-…»), nunca el del proyecto, ni
/// uno en la rama principal o en la base de otra rama. Además: sin cambios ni archivos sin seguimiento, sin archivos locales
/// que se perderían (WorktreeFiles.AtRiskAsync), con la rama entera en su base y sin una sesión trabajando ahí. Justo antes
/// de borrar cada uno se vuelve a revisar entero. Nunca se fuerza nada: la carpeta sale con «git worktree remove» y la rama
/// con «git branch -d»; si git no lo hace, se dice por qué.
/// </summary>
static class WorktreeCleanup
{
    /// <summary>Los worktrees de «git worktree list --porcelain», en su orden (el primero es el del proyecto).</summary>
    public static IReadOnlyList<WorktreeEntry> ParseList(string porcelain)
    {
        var list = new List<WorktreeEntry>();
        string? path = null, branch = null;
        bool locked = false, prunable = false, bare = false;
        void Flush()
        {
            if (path is not null && !bare) list.Add(new WorktreeEntry(path, branch, locked, prunable));
            path = branch = null;
            locked = prunable = bare = false;
        }
        foreach (var raw in porcelain.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("worktree ", StringComparison.Ordinal))
            {
                Flush();
                path = line[9..].Replace('/', System.IO.Path.DirectorySeparatorChar);
            }
            else if (line.StartsWith("branch refs/heads/", StringComparison.Ordinal)) branch = line[18..];
            else if (line == "bare") bare = true;
            else if (line == "locked" || line.StartsWith("locked ", StringComparison.Ordinal)) locked = true;
            else if (line == "prunable" || line.StartsWith("prunable ", StringComparison.Ordinal)) prunable = true;
        }
        Flush();
        return list;
    }

    /// <summary>
    /// De «git config --get-regexp ^branch\..*\.claupetbase$»: la base de cada rama que creó Claupet («branch.sesion/1.claupetbase
    /// development» da sesion/1 → development). La clave sale en minúsculas, pero el nombre de la rama queda como es.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ParseBases(string config)
    {
        var bases = new Dictionary<string, string>(StringComparer.Ordinal);
        var suffix = "." + SessionWorktrees.BaseKey.ToLowerInvariant();
        foreach (var raw in config.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var space = line.IndexOf(' ');
            if (space < 0 || !line.StartsWith("branch.", StringComparison.Ordinal)) continue;
            var key = line[..space];
            if (!key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || key.Length <= "branch.".Length + suffix.Length) continue;
            bases[key["branch.".Length..^suffix.Length]] = line[(space + 1)..].Trim();
        }
        return bases;
    }

    /// <summary>Lo que se necesita para revisar cada worktree: el proyecto, su rama principal y las bases guardadas.</summary>
    sealed record Context(string Project, string Main, IReadOnlyDictionary<string, string> Bases, Func<string, bool> InUse, IReadOnlyList<string> ClaudeDirs);

    static async Task<Context?> ReadContextAsync(string folder, Func<string, bool> inUse, IEnumerable<string> claudeDirs)
    {
        if (SessionWorktrees.Locate(folder) is not { } place) return null;
        var project = place.MainRoot ?? place.Root;
        var main = SessionWorktrees.Default(project) ?? GitBranch.Of(project) ?? "main";
        var bases = ParseBases(await GitRepo.RunAsync(project, "config", "--get-regexp", @"^branch\..*\." + SessionWorktrees.BaseKey.ToLowerInvariant() + "$") ?? "");
        return new Context(project, main, bases, inUse, claudeDirs.ToList());
    }

    static async Task<IReadOnlyList<WorktreeEntry>> ListAsync(string project) =>
        ParseList(await GitRepo.RunAsync(project, "worktree", "list", "--porcelain") ?? "").Skip(1).Where(e => !Same(e.Path, project)).ToList();

    /// <summary>
    /// La vista previa: cada worktree del repositorio de folder (salvo el del proyecto), primero los que se pueden borrar.
    /// inUse: si una pestaña abierta trabaja en esa carpeta. Antes se trae lo nuevo de origin, para saber qué ya se fusionó.
    /// </summary>
    public static async Task<IReadOnlyList<CleanupCandidate>> PreviewAsync(string folder, Func<string, bool> inUse, IEnumerable<string> claudeDirs)
    {
        if (SessionWorktrees.Locate(folder) is not { } place) return [];
        await GitRepo.RunAsync(TimeSpan.FromSeconds(30), place.MainRoot ?? place.Root, "fetch", "--quiet", "origin");
        if (await ReadContextAsync(folder, inUse, claudeDirs) is not { } context) return [];
        var list = new List<CleanupCandidate>();
        foreach (var entry in await ListAsync(context.Project)) list.Add(await CheckAsync(context, entry));
        return [.. list.Where(c => c.Removable), .. list.Where(c => !c.Removable)];
    }

    static async Task<CleanupCandidate> CheckAsync(Context context, WorktreeEntry entry)
    {
        var start = entry.Branch is { } b && context.Bases.TryGetValue(b, out var saved) && saved.Length > 0 ? saved : null;
        CleanupCandidate Skip(string why) => new(entry.Path, entry.Branch, start, why);
        if (entry.Prunable || !Directory.Exists(entry.Path)) return Skip(L.T("su carpeta ya no está"));
        if (entry.Locked) return Skip(L.T("está bloqueado (git worktree lock)"));
        if (entry.Branch is not { } branch) return Skip(L.T("no está en una rama"));
        // Solo lo que abrió Claupet: un worktree de development u otra rama de larga vida no se toca, aunque esté en main.
        if (start is null && !SessionWorktrees.IsSession(entry.Path)) return Skip(L.T("no lo creó Claupet"));
        if (branch == context.Main) return Skip(L.T("está en la rama principal"));
        if (context.Bases.Values.Contains(branch, StringComparer.Ordinal)) return Skip(L.T("es la base de otra rama"));
        start ??= context.Main;
        if (context.InUse(entry.Path)) return Skip(L.T("hay una pestaña abierta ahí"));
        if ((await Workspace.ReadAsync(entry.Path, null, context.ClaudeDirs)).Peers.Count > 0) return Skip(L.T("otra sesión trabaja ahí"));
        if (await GitStatus.ReadAsync(entry.Path) is not { } status) return Skip(L.T("no se pudo leer"));
        if (status.Changed > 0) return Skip(L.T("tiene {0} archivos con cambios sin commit", status.Changed));
        switch (await WorktreeFiles.AtRiskAsync(context.Project, entry.Path))
        {
            case null: return Skip(L.T("no se pudieron revisar sus archivos locales"));
            case > 0 and var n: return Skip(n == 1 ? L.T("tiene 1 archivo local que se perdería") : L.T("tiene {0} archivos locales que se perderían", n));
        }
        if (!await SessionWorktrees.IsMergedAsync(context.Project, branch, start)) return Skip(L.T("tiene commits que no están en {0}", start));
        return new CleanupCandidate(entry.Path, branch, start, null);
    }

    /// <summary>
    /// Borra los que se pueden de la vista previa, revisando cada uno otra vez justo antes (pudo abrirse una pestaña, empezar
    /// otra sesión o cambiar algo mientras se miraba la lista). La carpeta sale con «git worktree remove» (sin forzar) y la
    /// rama con «git branch -d». Si git no borra la rama porque no está en la rama actual del proyecto, pero su trabajo ya está
    /// en origin/base, se borra igual (no se pierde nada); si su base solo está en este equipo, la rama queda.
    /// </summary>
    public static async Task<CleanupReport> RunAsync(string folder, IEnumerable<CleanupCandidate> chosen, Func<string, bool> inUse, IEnumerable<string> claudeDirs)
    {
        var removed = new List<CleanupCandidate>();
        var failed = new List<(CleanupCandidate, string)>();
        var kept = new List<(string, string)>();
        if (await ReadContextAsync(folder, inUse, claudeDirs) is not { } context) return new CleanupReport(removed, failed, kept);
        var now = await ListAsync(context.Project);
        foreach (var item in chosen.Where(c => c.Removable))
        {
            var entry = now.FirstOrDefault(e => Same(e.Path, item.Path) && e.Branch == item.Branch);
            var check = entry is null ? item with { Skip = L.T("ya no está en la lista de worktrees") } : await CheckAsync(context, entry);
            if (check.Skip is { } why)
            {
                failed.Add((item, L.T("cambió desde la vista previa: {0}", why)));
                continue;
            }
            if (await GitRepo.RunAsync(TimeSpan.FromSeconds(60), context.Project, "worktree", "remove", check.Path) is null)
            {
                failed.Add((item, L.T("git no lo quitó (¿un archivo abierto o sin seguimiento?)")));
                continue;
            }
            removed.Add(check);
            var branch = check.Branch!;
            if (await GitRepo.RunAsync(context.Project, "branch", "-d", branch) is not null) continue;
            var onRemote = check.Base is { } start && await GitRepo.RunAsync(context.Project, "rev-parse", "--verify", "--quiet", "origin/" + start) is not null
                && await GitRepo.RunAsync(context.Project, "merge-base", "--is-ancestor", branch, "origin/" + start) is not null;
            if (onRemote && await GitRepo.RunAsync(context.Project, "branch", "-D", branch) is not null) continue;
            kept.Add((branch, L.T("git no la borró: su trabajo no está en una rama de origin")));
        }
        return new CleanupReport(removed, failed, kept);
    }

    static bool Same(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
