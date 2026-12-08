using System.Text;

namespace Claupet;

/// <summary>Cómo está un archivo en git, para el árbol del editor: M modificado, A nuevo, D borrado, U en conflicto.</summary>
enum GitMark { None, Modified, Added, Deleted, Conflict }

/// <summary>Un archivo o una carpeta del árbol, con su ruta completa.</summary>
sealed record ProjectEntry(string Path, string Name, bool Folder);

/// <summary>
/// Lo que git dice de la carpeta del proyecto: cómo está cada archivo (relativo a la raíz y con «/») y lo ignorado por
/// .gitignore (archivos y carpetas; una carpeta ignorada termina en «/»). Sin git, vacío.
/// </summary>
sealed class ProjectGit
{
    public static readonly ProjectGit Empty = new(new Dictionary<string, GitMark>(), [], []);

    readonly Dictionary<string, GitMark> _marks;
    readonly HashSet<string> _ignored;
    /// <summary>Carpetas nuevas enteras («nueva/»): todo lo de adentro es nuevo.</summary>
    readonly List<string> _newFolders;

    public ProjectGit(Dictionary<string, GitMark> marks, HashSet<string> ignored, List<string> newFolders)
    {
        _marks = new Dictionary<string, GitMark>(marks, StringComparer.OrdinalIgnoreCase);
        _ignored = new HashSet<string>(ignored, StringComparer.OrdinalIgnoreCase);
        _newFolders = newFolders;
    }

    public bool Any => _marks.Count > 0 || _newFolders.Count > 0;

    public GitMark MarkOf(string relative)
    {
        if (_marks.TryGetValue(relative, out var mark)) return mark;
        return _newFolders.Any(f => relative.StartsWith(f, StringComparison.OrdinalIgnoreCase)) ? GitMark.Added : GitMark.None;
    }

    /// <summary>Si dentro de esa carpeta hay algo con cambios (para el punto de la carpeta).</summary>
    public bool HasChangesIn(string relativeFolder)
    {
        var prefix = relativeFolder.TrimEnd('/') + "/";
        return _marks.Keys.Any(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            || _newFolders.Any(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || prefix.StartsWith(f, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Si .gitignore lo deja afuera (él o una carpeta que lo contiene).</summary>
    public bool IsIgnored(string relative, bool folder)
    {
        if (_ignored.Contains(folder ? relative.TrimEnd('/') + "/" : relative)) return true;
        var at = relative.IndexOf('/');
        while (at > 0)
        {
            if (_ignored.Contains(relative[..(at + 1)])) return true;
            at = relative.IndexOf('/', at + 1);
        }
        return false;
    }

    /// <summary>
    /// Lee la salida de «git status --porcelain=v1 -z --untracked-files=normal --ignored»: «XY ruta\0», y en un
    /// renombre, «R  nueva\0vieja\0».
    /// </summary>
    public static ProjectGit Parse(string output)
    {
        var marks = new Dictionary<string, GitMark>(StringComparer.OrdinalIgnoreCase);
        var ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var newFolders = new List<string>();
        var parts = output.Split('\0');
        for (var i = 0; i < parts.Length; i++)
        {
            var item = parts[i];
            if (item.Length < 4) continue;
            var (x, y, path) = (item[0], item[1], item[3..]);
            if (x is 'R' or 'C') i++; // la ruta vieja viene después
            if (x == '!' && y == '!') { ignored.Add(path); continue; }
            if (x == '?' && y == '?')
            {
                if (path.EndsWith('/')) newFolders.Add(path);
                else marks[path] = GitMark.Added;
                continue;
            }
            marks[path] = x == 'U' || y == 'U' || (x, y) is ('A', 'A') or ('D', 'D') ? GitMark.Conflict
                : x == 'D' || y == 'D' ? GitMark.Deleted
                : x == 'A' ? GitMark.Added
                : GitMark.Modified;
        }
        return new ProjectGit(marks, ignored, newFolders);
    }

    /// <summary>Lo lee con git (hasta 10 s). Vacío si no es un repositorio o git no está.</summary>
    public static async Task<ProjectGit> ReadAsync(string root) =>
        await GitRepo.RunAsync(TimeSpan.FromSeconds(10), root, "status", "--porcelain=v1", "-z", "--untracked-files=normal", "--ignored") is { } output
            ? Parse(output) : Empty;
}

/// <summary>
/// La carpeta del proyecto para el árbol del editor: lo que tiene cada carpeta, la lista de todos los archivos (para
/// Ctrl+P y buscar en los archivos) y crear, renombrar y mover. Borrar va por Trash, a la Papelera.
/// </summary>
static class ProjectFiles
{
    /// <summary>Hasta cuántos archivos se listan para Ctrl+P y buscar: más que eso, el proyecto no es solo código.</summary>
    public const int MaxIndexed = 60_000;

    /// <summary>Carpetas que, sin git, se saltan al listar todo (casi nunca se buscan ahí y pesan mucho).</summary>
    static readonly HashSet<string> Heavy = new(StringComparer.OrdinalIgnoreCase) { ".git", "node_modules", "bin", "obj", ".vs", ".idea", "__pycache__", ".venv", "venv", "dist", "build", "target" };

    /// <summary>Lo que hay en una carpeta: primero las carpetas y después los archivos, por nombre. Nunca .git.</summary>
    public static IReadOnlyList<ProjectEntry> List(string folder)
    {
        try
        {
            var dir = new DirectoryInfo(folder);
            var folders = dir.EnumerateDirectories().Where(d => d.Name != ".git")
                .Select(d => new ProjectEntry(d.FullName, d.Name, true));
            var files = dir.EnumerateFiles().Where(f => f.Name != ".git")
                .Select(f => new ProjectEntry(f.FullName, f.Name, false));
            return folders.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .Concat(files.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return []; }
    }

    /// <summary>La ruta relativa a la raíz, con «/» (como la escribe git).</summary>
    public static string Relative(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
        return relative == "." ? "" : relative;
    }

    /// <summary>
    /// Todos los archivos del proyecto, relativos y con «/». Con git, los que sigue más los nuevos, sin lo ignorado (o con
    /// lo ignorado, si se pide). Sin git, recorriendo la carpeta y saltando las pesadas (node_modules, bin…).
    /// </summary>
    public static async Task<IReadOnlyList<string>> IndexAsync(string root, bool ignored = false, CancellationToken cancel = default)
    {
        if (!ignored && await GitRepo.RunAsync(TimeSpan.FromSeconds(15), root, "ls-files", "-z", "--cached", "--others", "--exclude-standard") is { } output)
        {
            var list = output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal)
                .Where(p => File.Exists(Path.Combine(root, p))) // los borrados siguen en el índice de git
                .Take(MaxIndexed).ToList();
            return list;
        }
        return await Task.Run(() => Walk(root, skipHeavy: !ignored, cancel), cancel);
    }

    static List<string> Walk(string root, bool skipHeavy, CancellationToken cancel)
    {
        var list = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0 && list.Count < MaxIndexed)
        {
            cancel.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder))
                {
                    list.Add(Relative(root, file));
                    if (list.Count >= MaxIndexed) break;
                }
                foreach (var sub in Directory.EnumerateDirectories(folder))
                {
                    var name = Path.GetFileName(sub);
                    if (name == ".git" || (skipHeavy && Heavy.Contains(name))) continue;
                    // Los enlaces (junctions) pueden dar vueltas: no se siguen.
                    if (new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    pending.Push(sub);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    // ── Crear, renombrar y mover ────────────────────────────────────────────────────────────

    static readonly char[] Invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Por qué ese nombre no sirve (en Windows, Linux y macOS), o null si sirve.</summary>
    public static string? NameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return L.T("Escriba un nombre.");
        if (name is "." or "..") return L.T("Ese nombre no se puede usar.");
        if (name.IndexOfAny(Invalid) >= 0 || name.Any(c => c < 32))
            return L.T("El nombre no puede llevar estos caracteres: {0}", "< > : \" / \\ | ? *");
        if (name.EndsWith(' ') || name.EndsWith('.')) return L.T("El nombre no puede terminar en espacio ni en punto.");
        if (Reserved.Contains(Path.GetFileNameWithoutExtension(name))) return L.T("«{0}» es un nombre reservado de Windows.", name);
        return null;
    }

    /// <summary>Si en esa carpeta ya hay algo con ese nombre (sin importar mayúsculas: en Windows es el mismo).</summary>
    public static bool Taken(string folder, string name, string? except = null) =>
        List(folder).Any(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(e.Path, except, StringComparison.OrdinalIgnoreCase));

    /// <summary>Crea un archivo vacío o una carpeta; devuelve su ruta. IOException con el motivo si no se pudo.</summary>
    public static string Create(string folder, string name, bool isFolder)
    {
        if (NameProblem(name) is { } problem) throw new IOException(problem);
        if (Taken(folder, name)) throw new IOException(L.T("Ya hay un «{0}» en esa carpeta.", name));
        var path = Path.Combine(folder, name);
        if (isFolder) Directory.CreateDirectory(path);
        else
        {
            using var _ = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        }
        return path;
    }

    /// <summary>Le cambia el nombre (también si solo cambian mayúsculas); devuelve la ruta nueva.</summary>
    public static string Rename(string path, string name)
    {
        if (NameProblem(name) is { } problem) throw new IOException(problem);
        var folder = Path.GetDirectoryName(path) ?? throw new IOException(L.T("No se puede renombrar la raíz."));
        if (name == Path.GetFileName(path)) return path;
        if (Taken(folder, name, except: path)) throw new IOException(L.T("Ya hay un «{0}» en esa carpeta.", name));
        var target = Path.Combine(folder, name);
        MoveRaw(path, target);
        return target;
    }

    /// <summary>Lo mueve a otra carpeta, con el mismo nombre; devuelve la ruta nueva.</summary>
    public static string Move(string path, string toFolder)
    {
        var name = Path.GetFileName(path);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var to = Path.TrimEndingDirectorySeparator(Path.GetFullPath(toFolder));
        if (string.Equals(Path.GetDirectoryName(full), to, StringComparison.OrdinalIgnoreCase)) return path;
        if (Directory.Exists(full) && (string.Equals(full, to, StringComparison.OrdinalIgnoreCase)
            || to.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            throw new IOException(L.T("No se puede mover una carpeta dentro de sí misma."));
        if (Taken(to, name)) throw new IOException(L.T("Ya hay un «{0}» en «{1}».", name, Path.GetFileName(to)));
        var target = Path.Combine(to, name);
        MoveRaw(full, target);
        return target;
    }

    static void MoveRaw(string from, string to)
    {
        if (Directory.Exists(from))
        {
            // Solo cambian mayúsculas: Directory.Move dice que es la misma; se pasa por un nombre de al lado.
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            {
                var step = from + ".claupet-" + Guid.NewGuid().ToString("N")[..6];
                Directory.Move(from, step);
                Directory.Move(step, to);
            }
            else Directory.Move(from, to);
        }
        else File.Move(from, to);
    }
}

/// <summary>
/// Ctrl+P: busca por nombre con letras salteadas («edp» encuentra EditorPane). Cuenta más lo que va seguido, lo que empieza
/// una palabra (después de «/», «.», «_», «-» o una mayúscula) y los nombres cortos; si no está en el nombre, prueba con la ruta.
/// </summary>
static class FuzzyMatch
{
    public sealed record Result(int Score, IReadOnlyList<int> NameHits, bool InName);

    public static Result? Match(string query, string relativePath)
    {
        query = query.Replace('\\', '/').Trim();
        if (query.Length == 0) return new Result(0, [], true);
        var name = relativePath[(relativePath.LastIndexOf('/') + 1)..];
        // Con «/» en lo escrito, se busca en la ruta completa.
        if (!query.Contains('/') && Score(query, name) is { } inName)
            return new Result(inName.Score + 1000 - name.Length, inName.Hits, true);
        if (Score(query, relativePath) is { } inPath)
        {
            var offset = relativePath.Length - name.Length;
            return new Result(inPath.Score - relativePath.Length, inPath.Hits.Where(h => h >= offset).Select(h => h - offset).ToList(), false);
        }
        return null;
    }

    static (int Score, List<int> Hits)? Score(string query, string text)
    {
        // Codicioso de izquierda a derecha, pero cada letra prefiere el comienzo de una palabra si lo hay más adelante.
        var hits = new List<int>();
        var score = 0;
        var at = 0;
        foreach (var q in query)
        {
            if (q == ' ') continue;
            var found = -1;
            for (var i = at; i < text.Length; i++)
            {
                if (char.ToLowerInvariant(text[i]) != char.ToLowerInvariant(q)) continue;
                if (found < 0) found = i;
                if (i == at || StartsWord(text, i)) { found = i; break; }
            }
            if (found < 0) return null;
            score += 1;
            if (hits.Count > 0 && found == hits[^1] + 1) score += 6;
            if (StartsWord(text, found)) score += 8;
            if (found == 0) score += 10;
            hits.Add(found);
            at = found + 1;
        }
        return (score, hits);
    }

    static bool StartsWord(string text, int i) =>
        i == 0 || text[i - 1] is '/' or '.' or '_' or '-' or ' ' || (char.IsUpper(text[i]) && char.IsLower(text[i - 1]));
}

/// <summary>Qué buscar en los archivos: el texto y sus opciones, y en cuáles («solo en»).</summary>
sealed record FileSearchQuery(string Text, bool MatchCase = false, bool WholeWord = false, bool Regex = false, string? Include = null);

/// <summary>Una línea con lo buscado: el archivo (relativo), el número de línea, su texto y dónde está cada coincidencia.</summary>
sealed record FileSearchHit(string Path, int Line, string Text, IReadOnlyList<(int Start, int Length)> Spans);

/// <summary>Ctrl+Mayús+F: busca en los archivos del proyecto, sin abrir los binarios ni los muy grandes.</summary>
static class FileSearch
{
    public const int MaxHits = 2000;
    const long MaxSize = 4 * 1024 * 1024;

    /// <summary>La expresión para lo escrito; null (y el motivo) si es una expresión regular que no sirve.</summary>
    public static System.Text.RegularExpressions.Regex? Pattern(FileSearchQuery query, out string? problem)
    {
        problem = null;
        if (query.Text.Length == 0) return null;
        var pattern = query.Regex ? query.Text : System.Text.RegularExpressions.Regex.Escape(query.Text);
        if (query.WholeWord) pattern = @"\b" + pattern + @"\b";
        var options = System.Text.RegularExpressions.RegexOptions.CultureInvariant;
        if (!query.MatchCase) options |= System.Text.RegularExpressions.RegexOptions.IgnoreCase;
        try { return new System.Text.RegularExpressions.Regex(pattern, options, TimeSpan.FromMilliseconds(250)); }
        catch (ArgumentException ex)
        {
            problem = ex.Message;
            return null;
        }
    }

    /// <summary>Busca en esos archivos (relativos a root). Se corta en MaxHits líneas; truncated dice si quedó algo.</summary>
    public static (List<FileSearchHit> Hits, bool Truncated) Run(string root, IEnumerable<string> files, FileSearchQuery query, CancellationToken cancel = default)
    {
        var hits = new List<FileSearchHit>();
        if (Pattern(query, out _) is not { } regex) return (hits, false);
        var include = Glob.Parse(query.Include);
        foreach (var file in files)
        {
            cancel.ThrowIfCancellationRequested();
            if (include is not null && !include(file)) continue;
            if (Read(Path.Combine(root, file)) is not { } text) continue;
            var number = 0;
            foreach (var line in Lines(text))
            {
                number++;
                List<(int, int)>? spans = null;
                try
                {
                    foreach (System.Text.RegularExpressions.Match m in regex.Matches(line))
                        if (m.Length > 0) (spans ??= []).Add((m.Index, m.Length));
                }
                catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { break; }
                if (spans is null) continue;
                hits.Add(new FileSearchHit(file, number, line, spans));
                if (hits.Count >= MaxHits) return (hits, true);
            }
        }
        return (hits, false);
    }

    static IEnumerable<string> Lines(string text)
    {
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line) yield return line;
    }

    /// <summary>El texto del archivo; null si no es texto (tiene bytes 0 al principio), es muy grande o no se puede leer.</summary>
    static string? Read(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxSize) return null;
            var bytes = File.ReadAllBytes(path);
            var probe = Math.Min(bytes.Length, 8000);
            // UTF-16 con BOM sí es texto aunque tenga ceros.
            var utf16 = bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF));
            if (!utf16 && Array.IndexOf(bytes, (byte)0, 0, probe) >= 0) return null;
            return TextFiles.Read(path).Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException) { return null; }
    }
}

/// <summary>
/// «Solo en»: patrones separados por comas. «*.cs» mira el nombre; «Console/*.cs» o «docs/**», la ruta; un nombre sin
/// comodines («Console») es esa carpeta en cualquier parte o ese archivo.
/// </summary>
static class Glob
{
    public static Func<string, bool>? Parse(string? patterns)
    {
        if (string.IsNullOrWhiteSpace(patterns)) return null;
        var tests = patterns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(One).ToList();
        return tests.Count == 0 ? null : path => tests.Any(t => t(path));
    }

    static Func<string, bool> One(string pattern)
    {
        pattern = pattern.Replace('\\', '/').TrimStart('/');
        var wild = pattern.IndexOfAny(['*', '?']) >= 0;
        if (!wild)
        {
            var folder = pattern.TrimEnd('/');
            return path => path.Equals(folder, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)
                || path.Contains("/" + folder + "/", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith("/" + folder, StringComparison.OrdinalIgnoreCase);
        }
        var regex = new System.Text.RegularExpressions.Regex("^" + ToRegex(pattern.EndsWith('/') ? pattern + "**" : pattern) + "$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        // Sin «/», el patrón es para el nombre (como en .gitignore).
        return pattern.Contains('/') ? path => regex.IsMatch(path) : path => regex.IsMatch(path[(path.LastIndexOf('/') + 1)..]);
    }

    static string ToRegex(string glob)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '*' && i + 1 < glob.Length && glob[i + 1] == '*')
            {
                i++;
                if (i + 1 < glob.Length && glob[i + 1] == '/') { i++; sb.Append("(?:.*/)?"); }
                else sb.Append(".*");
            }
            else if (c == '*') sb.Append("[^/]*");
            else if (c == '?') sb.Append("[^/]");
            else sb.Append(System.Text.RegularExpressions.Regex.Escape(c.ToString()));
        }
        return sb.ToString();
    }
}
