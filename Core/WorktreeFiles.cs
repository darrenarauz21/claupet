namespace Claupet;

/// <summary>Las rutas válidas de un .worktreeinclude y las líneas que se dejaron de lado (con su texto, para avisarlo).</summary>
sealed record WorktreeInclude(IReadOnlyList<string> Paths, IReadOnlyList<string> Skipped);

/// <summary>
/// Lo que se copió a un worktree nuevo: cuántos archivos y los avisos (lo que no entró en el tope, las líneas inválidas
/// del .worktreeinclude, los enlaces que no se siguieron). Los avisos se muestran en la sesión.
/// </summary>
sealed record WorktreeCopy(int Files, IReadOnlyList<string> Notes);

/// <summary>
/// Los archivos locales que un worktree nuevo necesita y git no trae, copiados desde la carpeta del proyecto (el checkout
/// principal) sin pisar lo que ya esté:
/// <list type="bullet">
/// <item>Lo que diga .worktreeinclude: una ruta literal por línea, relativa a la raíz, sin comodines ni «!»;
/// solo si git la ignora (lo que está en el repositorio ya llega con el checkout). Copia privada, con un tope.</item>
/// <item>.claude/settings.local.json, si existe y git lo ignora: los permisos locales de Claude Code.</item>
/// <item>Los archivos marcados con skip-worktree en el proyecto (valores locales sobre un archivo del repositorio): se copia
/// la versión local encima y se marcan igual en el worktree, para que nunca salgan como cambios ni se commiteen.</item>
/// </list>
/// Nunca se sigue un enlace simbólico ni una junction: ni la entrada que se copia ni el camino adonde se escribe.
/// Y al revés (AtRiskAsync): cuántos de esos archivos locales de un worktree se perderían al borrarlo.
/// </summary>
static class WorktreeFiles
{
    public const string IncludeFile = ".worktreeinclude";
    /// <summary>Lo que siempre se intenta, aunque no esté en .worktreeinclude.</summary>
    static readonly string[] Always = [".claude/settings.local.json"];

    /// <summary>Topes por worktree nuevo: bytes y entradas copiadas, y rutas que se consideran.</summary>
    public const long MaxBytes = 2L * 1024 * 1024 * 1024;
    public const int MaxEntries = 50_000, MaxCandidates = 1_000;
    const long MaxIncludeBytes = 256 * 1024;

    /// <summary>
    /// Las rutas de un .worktreeinclude: una por línea; las vacías y las que empiezan con «#» no cuentan. Se cambian «\» por
    /// «/» y se quitan un «./» adelante y un «/» al final. Se dejan de lado los comodines (*, ?, [), las negaciones (!), las
    /// rutas absolutas o con unidad y las que tienen «..», «.», un segmento vacío o «.git». Sin repetir; a lo sumo MaxCandidates.
    /// </summary>
    public static WorktreeInclude ParseInclude(string text)
    {
        var paths = new List<string>();
        var skipped = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (Clean(line) is not { } path || paths.Count >= MaxCandidates)
            {
                skipped.Add(line);
                continue;
            }
            if (seen.Add(path)) paths.Add(path);
        }
        return new WorktreeInclude(paths, skipped);
    }

    /// <summary>La ruta relativa limpia, o null si no se acepta.</summary>
    static string? Clean(string line)
    {
        if (line.StartsWith('!') || line.IndexOfAny(['*', '?', '[']) >= 0) return null;
        var path = line.Replace('\\', '/');
        if (path.StartsWith('/') || path.Length > 1 && path[1] == ':') return null;
        if (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
        path = path.TrimEnd('/');
        if (path.Length == 0) return null;
        foreach (var part in path.Split('/'))
            if (part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase)) return null;
        return path;
    }

    /// <summary>
    /// De «git ls-files -v»: los archivos con skip-worktree («S», o «s» si además están como assume-unchanged). Las rutas
    /// entre comillas (con caracteres raros) se dejan de lado.
    /// </summary>
    public static IReadOnlyList<string> ParseSkipWorktree(string lsFiles) =>
        lsFiles.Split('\n').Select(l => l.TrimEnd('\r'))
            .Where(l => l.Length > 2 && l[0] is 'S' or 's' && l[1] == ' ' && l[2] != '"')
            .Select(l => l[2..]).ToList();

    /// <summary>
    /// Copia al worktree lo que necesita desde el proyecto (main) y marca los archivos con skip-worktree. Nunca pisa algo que
    /// ya esté en el worktree, salvo los de skip-worktree (ahí el worktree trae la versión del repositorio, no la local).
    /// </summary>
    public static async Task<WorktreeCopy> CopyAsync(string main, string worktree)
    {
        var notes = new List<string>();
        var files = 0;
        long bytes = 0;
        var entries = 0;

        // 1. .worktreeinclude y lo de siempre, solo si git lo ignora.
        var include = ReadInclude(main, notes);
        var candidates = Always.Concat(include.Paths).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(p => Exists(Path.Combine(main, p))).ToList();
        foreach (var path in await IgnoredAsync(main, candidates))
        {
            var from = Path.Combine(main, path);
            var to = Path.Combine(worktree, path);
            if (IsLink(from) || ThroughLink(worktree, path))
            {
                notes.Add(L.T("No se copió «{0}»: es un enlace o pasa por uno.", path));
                continue;
            }
            if (File.Exists(to) || Directory.Exists(to)) continue;
            var (size, count) = Measure(from);
            if (bytes + size > MaxBytes || entries + count > MaxEntries)
            {
                notes.Add(L.T("No se copió «{0}»: pasa el tope de {1} GB o {2} archivos por worktree.", path, MaxBytes / (1024 * 1024 * 1024), MaxEntries));
                continue;
            }
            var copied = CopyEntry(from, to);
            if (copied < 0)
            {
                notes.Add(L.T("No se pudo copiar «{0}».", path));
                continue;
            }
            bytes += size;
            entries += count;
            files += copied;
        }

        // 2. Los de skip-worktree: la versión local encima, y la misma marca en el worktree.
        var marked = new List<string>();
        foreach (var path in ParseSkipWorktree(await GitRepo.RunAsync(TimeSpan.FromSeconds(30), main, "ls-files", "-v") ?? ""))
        {
            var from = Path.Combine(main, path);
            // Con sparse-checkout, skip-worktree también marca lo que no está en la carpeta: eso no se copia.
            if (!File.Exists(from)) continue;
            // Un archivo del repositorio puede ser un enlace (o estar en una carpeta que lo es): no se escribe a través de él.
            if (ThroughLink(worktree, path))
            {
                notes.Add(L.T("No se copió «{0}»: es un enlace o pasa por uno.", path));
                continue;
            }
            try
            {
                var to = Path.Combine(worktree, path);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(from, to, overwrite: true);
                marked.Add(path);
                files++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { notes.Add(L.T("No se pudo copiar «{0}».", path)); }
        }
        foreach (var chunk in marked.Chunk(100))
            if (await GitRepo.RunAsync(TimeSpan.FromSeconds(30), worktree, ["update-index", "--skip-worktree", "--", .. chunk]) is null)
                notes.Add(L.T("No se pudo marcar con skip-worktree: {0}", string.Join(", ", chunk)));
        return new WorktreeCopy(files, notes);
    }

    /// <summary>
    /// Cuántos archivos locales de un worktree se perderían al borrarlo (git worktree remove borra también lo ignorado y no
    /// mira los skip-worktree). Lo que es igual a lo del proyecto (main) no cuenta: es una copia. Null si no se pudo leer.
    /// <list type="bullet">
    /// <item>Un archivo ignorado cuenta si también está en el proyecto o lo pide .worktreeinclude (o es settings.local.json),
    /// y su contenido no es igual al del proyecto.</item>
    /// <item>Una carpeta entera ignorada (bin, obj, node_modules, cachés…) se puede regenerar: no cuenta, salvo lo que
    /// .worktreeinclude pida de ella, que se compara archivo por archivo.</item>
    /// <item>Un archivo con skip-worktree cuenta si su contenido no es igual al del proyecto.</item>
    /// </list>
    /// </summary>
    public static async Task<int?> AtRiskAsync(string main, string worktree)
    {
        var include = ReadInclude(main, []).Paths.Concat(Always).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool Included(string rel) => include.Any(p => rel.Equals(p, StringComparison.OrdinalIgnoreCase) || rel.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase));
        // --directory: una carpeta ignorada entera sale como una sola línea con «/» al final.
        if (await GitRepo.RunAsync(TimeSpan.FromSeconds(30), worktree, "ls-files", "--others", "--ignored", "--exclude-standard", "--directory") is not { } ignored)
            return null;
        if (await GitRepo.RunAsync(TimeSpan.FromSeconds(30), worktree, "ls-files", "-v") is not { } tracked)
            return null;
        var count = 0;
        foreach (var raw in ignored.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('"')) continue;
            if (!line.EndsWith('/'))
            {
                if ((File.Exists(Path.Combine(main, line)) || Included(line)) && Differs(Path.Combine(worktree, line), Path.Combine(main, line))) count++;
                continue;
            }
            var dir = line.TrimEnd('/');
            if (!include.Any(p => p.Equals(dir, StringComparison.OrdinalIgnoreCase) || p.StartsWith(dir + "/", StringComparison.OrdinalIgnoreCase)
                || dir.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase))) continue;
            var root = Path.Combine(worktree, dir);
            var seen = 0;
            foreach (var entry in Walk(new DirectoryInfo(root)))
            {
                if (++seen > MaxEntries) break;
                if (entry is not FileInfo file) continue;
                var rel = Path.GetRelativePath(worktree, file.FullName).Replace('\\', '/');
                if (Included(rel) && Differs(file.FullName, Path.Combine(main, rel))) count++;
            }
        }
        foreach (var path in ParseSkipWorktree(tracked))
        {
            var mine = Path.Combine(worktree, path);
            if (File.Exists(mine) && Differs(mine, Path.Combine(main, path))) count++;
        }
        return count;
    }

    /// <summary>Si el archivo a no es igual al b (o b no está).</summary>
    static bool Differs(string a, string b)
    {
        try
        {
            var (x, y) = (new FileInfo(a), new FileInfo(b));
            if (!x.Exists) return false;
            if (!y.Exists || x.Length != y.Length) return true;
            using var first = x.OpenRead();
            using var second = y.OpenRead();
            Span<byte> one = stackalloc byte[8192], two = stackalloc byte[8192];
            while (true)
            {
                var read = first.ReadAtLeast(one, one.Length, throwOnEndOfStream: false);
                var other = second.ReadAtLeast(two, two.Length, throwOnEndOfStream: false);
                if (read != other || !one[..read].SequenceEqual(two[..other])) return true;
                if (read == 0) return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; } // sin poder compararlo, se cuida
    }

    static WorktreeInclude ReadInclude(string main, List<string> notes)
    {
        var file = Path.Combine(main, IncludeFile);
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists) return new WorktreeInclude([], []);
            if (info.Length > MaxIncludeBytes)
            {
                notes.Add(L.T("{0} pasa de {1} KB: no se usó.", IncludeFile, MaxIncludeBytes / 1024));
                return new WorktreeInclude([], []);
            }
            var include = ParseInclude(File.ReadAllText(file));
            if (include.Skipped.Count > 0)
                notes.Add(L.T("{0}: se dejaron de lado {1} líneas (comodines, «!», rutas absolutas o con «..»): {2}", IncludeFile,
                    include.Skipped.Count, string.Join(", ", include.Skipped.Take(5))));
            return include;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new WorktreeInclude([], []); }
    }

    static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>Si es un enlace simbólico o una junction.</summary>
    static bool IsLink(string path)
    {
        try { return Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Si escribir en root/relative pasaría por un enlace: alguna parte del camino (la carpeta o el archivo) lo es.</summary>
    static bool ThroughLink(string root, string relative)
    {
        var path = root;
        foreach (var part in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            path = Path.Combine(path, part);
            if (IsLink(path)) return true;
        }
        return false;
    }

    /// <summary>Las que git ignora (las del repositorio no cuentan: ya llegan con el checkout). De a 100, por el largo del comando.</summary>
    static async Task<List<string>> IgnoredAsync(string main, IReadOnlyList<string> paths)
    {
        var ignored = new List<string>();
        foreach (var chunk in paths.Chunk(100))
        {
            // Sale con 1 si ninguna está ignorada: RunAsync da null y no hay nada que sumar.
            var output = await GitRepo.RunAsync(TimeSpan.FromSeconds(30), main, ["check-ignore", "--", .. chunk]) ?? "";
            var hits = new HashSet<string>(output.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0), StringComparer.OrdinalIgnoreCase);
            ignored.AddRange(chunk.Where(hits.Contains));
        }
        return ignored;
    }

    /// <summary>Cuánto pesa y cuántas entradas tiene (un archivo, o una carpeta con todo lo de adentro).</summary>
    static (long Bytes, int Entries) Measure(string path)
    {
        if (File.Exists(path)) return (new FileInfo(path).Length, 1);
        long bytes = 0;
        var entries = 1;
        foreach (var entry in Walk(new DirectoryInfo(path)))
        {
            entries++;
            if (entry is FileInfo file) bytes += file.Length;
            if (entries > MaxEntries) break;
        }
        return (bytes, entries);
    }

    /// <summary>Lo de adentro de una carpeta, sin seguir enlaces (una junction o un symlink a la carpeta de arriba no termina nunca).</summary>
    static IEnumerable<FileSystemInfo> Walk(DirectoryInfo dir)
    {
        IEnumerable<FileSystemInfo> children;
        try { children = dir.EnumerateFileSystemInfos().ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var child in children)
        {
            yield return child;
            if (child is DirectoryInfo sub && !child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                foreach (var inner in Walk(sub)) yield return inner;
        }
    }

    /// <summary>Copia un archivo o una carpeta entera (sin seguir los enlaces de adentro). Devuelve cuántos archivos copió, o -1 si falló.</summary>
    static int CopyEntry(string from, string to)
    {
        try
        {
            if (File.Exists(from))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(from, to);
                return 1;
            }
            var root = new DirectoryInfo(from);
            Directory.CreateDirectory(to);
            var count = 0;
            foreach (var entry in Walk(root))
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                var target = Path.Combine(to, Path.GetRelativePath(root.FullName, entry.FullName));
                if (entry is DirectoryInfo)
                {
                    Directory.CreateDirectory(target);
                    continue;
                }
                if (File.Exists(target)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(entry.FullName, target);
                count++;
            }
            return count;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return -1; }
    }
}
