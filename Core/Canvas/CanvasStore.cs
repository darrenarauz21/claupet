using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Claupet;

/// <summary>
/// Lo que se muestra de un canvas en la lista, sin cargar su contenido. Project: la carpeta del proyecto con que se hizo
/// (la del repositorio principal si fue en un worktree de sesión), o null. Authors: quiénes trabajaron en él y con qué
/// modelo, del más reciente al más viejo: una línea cada uno, «autor» o «autor⇥modelo», en un solo texto para que dos
/// resúmenes iguales sigan siendo iguales.
/// </summary>
sealed record CanvasSummary(string Id, string Title, DateTimeOffset Updated, int Version, int Sections, string? LastAuthor, string? Plan = null,
    string? Project = null, string Authors = "", string Type = CanvasTypes.Document)
{
    /// <summary>Cada autor con un modelo (o sin él, si no se sabe), del más reciente al más viejo.</summary>
    public IReadOnlyList<(string Author, string? Model)> Entries => Authors.Length == 0 ? []
        : [.. Authors.Split('\n').Select(line => line.IndexOf('\t') is var tab and >= 0 ? (line[..tab], (string?)line[(tab + 1)..]) : (line, null))];

    /// <summary>Quiénes trabajaron en él, sin repetir, del más reciente al más viejo.</summary>
    public IReadOnlyList<string> AuthorList => [.. Entries.Select(e => e.Author).Distinct()];

    /// <summary>Los modelos con que trabajó ese autor, del más reciente al más viejo (vacío si no se sabe).</summary>
    public IReadOnlyList<string> ModelsOf(string author) =>
        [.. Entries.Where(e => e.Author == author && e.Model is not null).Select(e => e.Model!).Distinct()];

    /// <summary>Del documento: los autores (con su modelo) de sus cambios, del último al primero, y los de sus secciones.</summary>
    public static CanvasSummary Of(CanvasDoc doc) => new(doc.Id, doc.Title, doc.Updated, doc.Version, doc.Sections.Count,
        doc.Changes.LastOrDefault()?.Author, doc.Plan,
        doc.Folder is { Length: > 0 } folder ? Path.TrimEndingDirectorySeparator(SessionWorktrees.ProjectOf(folder)) : null,
        string.Join('\n', doc.Changes.AsEnumerable().Reverse().Select(c => (c.Author, c.Model))
            .Concat(doc.Sections.OrderByDescending(s => s.Updated).Select(s => (s.Author, s.Model)))
            .Select(e => (e.Author ?? CanvasJson.User) + (e.Model is { Length: > 0 } m ? "\t" + m : ""))
            .Distinct()), CanvasTypes.Of(doc));
}

/// <summary>
/// Los canvas en disco: «Canvas\&lt;id&gt;.json» en la carpeta de datos de Claupet, y en «Canvas\historial\&lt;id&gt;\» una copia
/// de cada versión anterior (las últimas MaxVersions). Los escriben la app y los servidores MCP (otros procesos, uno por
/// agente): cada cambio lee, aplica y guarda con un candado de archivo, y se guarda entero o nada (un .tmp que se mueve).
/// </summary>
sealed class CanvasStore(string root)
{
    public const int MaxVersions = 60;
    const string Extension = ".json";

    public static CanvasStore Default => new(DataFolder.In("Canvas"));

    public string Root { get; } = root;
    string HistoryRoot => Path.Combine(Root, "historial");
    /// <summary>Lo que un agente pidió mostrar (canvas_open): la Console lo abre.</summary>
    public string OpenRequestPath => Path.Combine(Root, "abrir.txt");

    string FileOf(string id) => Path.Combine(Root, SafeId(id) + Extension);

    /// <summary>Un id es lo que se generó aquí (letras, números, guiones): nada que salga de la carpeta.</summary>
    static string SafeId(string id) => IsId(id) ? id : throw new CanvasException(L.T("Id de canvas no válido: {0}", id));

    public static bool IsId(string id) => id.Length is > 0 and <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>
    /// El resumen de cada archivo ya leído, con su fecha y tamaño: la lista solo vuelve a leer (y a interpretar) los que
    /// cambiaron. Sin esto, cada cambio de una sección leía todos los canvas.
    /// </summary>
    readonly Dictionary<string, (DateTime Time, long Length, CanvasSummary Summary)> _summaries = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<CanvasSummary> List()
    {
        if (!Directory.Exists(Root)) return [];
        var list = new List<CanvasSummary>();
        lock (_summaries)
        {
            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var info in new DirectoryInfo(Root).EnumerateFiles("*" + Extension))
            {
                present.Add(info.FullName);
                if (_summaries.TryGetValue(info.FullName, out var known) && known.Time == info.LastWriteTimeUtc && known.Length == info.Length)
                {
                    list.Add(known.Summary);
                    continue;
                }
                if (Read(info.FullName) is not { } doc) continue; // a medio escribir o dañado: no se guarda, se lee la próxima vez
                var summary = CanvasSummary.Of(doc);
                _summaries[info.FullName] = (info.LastWriteTimeUtc, info.Length, summary);
                list.Add(summary);
            }
            foreach (var gone in _summaries.Keys.Where(k => !present.Contains(k)).ToList()) _summaries.Remove(gone);
        }
        return [.. list.OrderByDescending(s => s.Updated)];
    }

    public CanvasDoc? Load(string id) => Read(FileOf(id));

    /// <summary>
    /// Un canvas nuevo, vacío o con sus primeras secciones (las de un modelo: se validan como cualquier insert). model: con
    /// qué modelo trabajaba el agente, si se sabe; queda en el cambio y en las secciones que hizo.
    /// </summary>
    public CanvasDoc Create(string? title, string? author, IReadOnlyList<CanvasOp>? sections = null, string? folder = null, string? model = null,
        string? type = null)
    {
        type ??= CanvasTypes.Document;
        if (!CanvasTypes.IsValid(type)) throw new CanvasException(L.T("Tipo de canvas «{0}» no válido; puede ser: {1}.", type, string.Join(", ", CanvasTypes.All)));
        // Una pizarra es una sección board; si no la traen, va vacía.
        if (type == CanvasTypes.Board && sections?.Any(s => s.Kind == CanvasKinds.Board) != true)
            sections = [new CanvasOp("insert", Kind: CanvasKinds.Board), .. sections ?? []];
        var now = DateTimeOffset.Now;
        var doc = new CanvasDoc
        {
            Id = NewId(),
            Title = string.IsNullOrWhiteSpace(title) ? CanvasTypes.Untitled(type) : title.Trim()[..Math.Min(title.Trim().Length, CanvasEngine.MaxTitle)],
            Type = type == CanvasTypes.Document ? null : type,
            Folder = folder,
            Created = now,
            Updated = now,
        };
        var touched = new List<string>();
        if (sections is { Count: > 0 })
        {
            var applied = CanvasEngine.Apply(doc, [.. sections.Select(s => s with { Op = "insert", After = null })], author, now);
            doc = applied.Doc;
            touched.AddRange(applied.Sections);
        }
        doc.Version = 1;
        StampModel(doc, touched, model);
        doc.Changes.Add(new CanvasChange { Version = 1, Author = author, Model = model, Time = now, Summary = L.T("creó el canvas"), Sections = touched });
        WithLock(() => Write(doc));
        return doc;
    }

    /// <summary>Las secciones que tocó un cambio llevan el modelo de quien las cambió (null si fue la persona o no se sabe).</summary>
    static void StampModel(CanvasDoc doc, IEnumerable<string> touched, string? model)
    {
        foreach (var id in touched)
            if (doc.Section(id) is { } section) section.Model = model;
    }

    /// <summary>
    /// Aplica operaciones y guarda una versión nueva. baseVersion: la que leyó quien edita; si el canvas cambió desde
    /// entonces, las operaciones que dependen de posiciones podrían caer mal, así que se rechazan (las de «edit» buscan
    /// el texto y siguen valiendo: con baseVersion null no se compara).
    /// </summary>
    public CanvasApplied Apply(string id, IReadOnlyList<CanvasOp> ops, string? author, int? baseVersion = null, string? model = null) => WithLock(() =>
    {
        var current = Load(id) ?? throw new CanvasException(L.T("No hay un canvas {0}.", id));
        if (baseVersion is { } expected && expected != current.Version)
            throw new CanvasException(L.T("El canvas cambió (va en la versión {0}, usted leyó la {1}): léalo otra vez y vuelva a intentar.", current.Version, expected));
        var now = DateTimeOffset.Now;
        var applied = CanvasEngine.Apply(current, ops, author, now);
        StampModel(applied.Doc, applied.Sections, model);
        Save(current, applied.Doc, author, now, applied.Summary, applied.Sections, model);
        return applied;
    });

    /// <summary>
    /// Lo último que hizo un agente en una pizarra, para deshacerlo: quién (author, o el último agente que la cambió) y sus
    /// versiones, cada una con la pizarra de antes y de después. Con since (cuándo se le pidió), las suyas desde entonces;
    /// sin él, las seguidas hasta una pausa de más de 5 minutos. Null si no hay nada de un agente.
    /// </summary>
    public (string Author, IReadOnlyList<(string Before, string After)> Steps)? LastAgentWork(string id, string sectionId, string? author, DateTimeOffset? since = null)
    {
        if (Load(id) is not { } doc) return null;
        // Lo que no cambió el dibujo (Unseen) no se deshace: se mira lo visible.
        var changes = doc.Changes.Where(c => c.Sections.Contains(sectionId) && c.Unseen != true).OrderByDescending(c => c.Version).ToList();
        if (changes.FirstOrDefault(c => c.Author is { } a && a != CanvasJson.User && (author is null || a == author)) is not { } latest) return null;
        var who = latest.Author!;
        var group = new List<CanvasChange>();
        foreach (var change in changes.SkipWhile(c => c != latest))
        {
            if (change.Author != who) continue; // la persona u otro agente trabajaban a la vez
            if (since is { } asked ? change.Time < asked : group.Count > 0 && group[^1].Time - change.Time > TimeSpan.FromMinutes(5)) break;
            group.Add(change);
            if (group.Count == 50) break;
        }
        var steps = new List<(string Before, string After)>();
        foreach (var change in group.OrderBy(c => c.Version))
        {
            // Sin su versión en el historial no se sabe qué hizo: se salta.
            if (LoadVersion(id, change.Version)?.Section(sectionId)?.Content is not { } after) continue;
            var before = change.Version > 1 ? LoadVersion(id, change.Version - 1)?.Section(sectionId)?.Content ?? CanvasBoard.Empty : CanvasBoard.Empty;
            steps.Add((before, after));
        }
        return steps.Count == 0 ? null : (who, steps);
    }

    /// <summary>Los pedidos de captura de una pizarra: un agente los deja, la Console que la tiene abierta responde con su PNG.</summary>
    public string CapturesPath => Path.Combine(Root, "capturas");

    /// <summary>Dónde la Console anota su proceso: sin una Console abierta, no hay a quién pedirle una captura.</summary>
    public string ConsolePidPath => Path.Combine(CapturesPath, "console.pid");

    /// <summary>Si hay una Console abierta (la que anotó su proceso sigue corriendo).</summary>
    public bool ConsoleOpen()
    {
        try
        {
            if (!File.Exists(ConsolePidPath) || !int.TryParse(File.ReadAllText(ConsolePidPath).Trim(), out var pid)) return false;
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Dónde la Console anota por qué no puede mostrar pizarras (un LiveIssue); sin el archivo, puede.</summary>
    public string ConsoleBoardsPath => Path.Combine(CapturesPath, "console.pizarras");

    /// <summary>La Console anota si puede mostrar pizarras (None: puede), para que los agentes lo sepan (BoardsOff).</summary>
    public void NoteConsoleBoards(LiveIssue issue)
    {
        try
        {
            if (issue == LiveIssue.None)
            {
                if (File.Exists(ConsoleBoardsPath)) File.Delete(ConsoleBoardsPath);
                return;
            }
            Directory.CreateDirectory(CapturesPath);
            File.WriteAllText(ConsoleBoardsPath, issue.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Por qué no se ven las pizarras: lo que anotó la Console abierta o, sin una abierta, lo de este equipo
    /// (LiveIssues.Here: otro sistema, sin WebView2). None si se ven.
    /// </summary>
    public LiveIssue BoardsOff()
    {
        if (!ConsoleOpen()) return LiveIssues.Here();
        try
        {
            return File.Exists(ConsoleBoardsPath) && Enum.TryParse<LiveIssue>(File.ReadAllText(ConsoleBoardsPath).Trim(), out var issue) && Enum.IsDefined(issue)
                ? issue
                : LiveIssue.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return LiveIssue.None; }
    }

    /// <summary>
    /// Dónde la Console anota qué pizarras tiene abiertas (una por línea, «canvas/sección»): las que tienen su página viva,
    /// que es donde se convierten los diagramas Mermaid que esperan. Va al lado de console.pizarras, en la misma carpeta.
    /// </summary>
    public string ConsoleOpenBoardsPath => Path.Combine(CapturesPath, "console.abiertas");

    /// <summary>La Console anota las pizarras que tiene abiertas («canvas/sección»), para que los agentes sepan si esperar.</summary>
    public void NoteOpenBoards(IEnumerable<string> boards)
    {
        try
        {
            Directory.CreateDirectory(CapturesPath);
            var temp = ConsoleOpenBoardsPath + ".tmp";
            File.WriteAllText(temp, string.Join('\n', boards.Distinct().Order(StringComparer.Ordinal)), new UTF8Encoding(false));
            File.Move(temp, ConsoleOpenBoardsPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Borra la anotación de las pizarras abiertas (la Console se cierra).</summary>
    public void ForgetOpenBoards() => TryDelete(ConsoleOpenBoardsPath);

    /// <summary>
    /// Si la Console abierta tiene esa pizarra abierta: false sin Console o si no está en lo que anotó; null si la Console no
    /// lo anota (una versión anterior) o no se pudo leer, y entonces no se sabe.
    /// </summary>
    public bool? BoardOpen(string id, string sectionId)
    {
        if (!ConsoleOpen()) return false;
        try
        {
            if (!File.Exists(ConsoleOpenBoardsPath)) return null;
            var key = id + "/" + sectionId;
            return File.ReadAllText(ConsoleOpenBoardsPath).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Le pide a la Console una captura de una pizarra (of: all, view, selection o area) y espera su PNG en base64 hasta
    /// timeout. Null si no hay una Console abierta, si no tiene esa pizarra a la vista (responde «.no»: no se espera de más)
    /// o si no respondió a tiempo.
    /// </summary>
    public string? Capture(string id, string? section, string of, (double X, double Y, double W, double H)? area, TimeSpan timeout)
    {
        if (!IsId(id) || !ConsoleOpen()) return null;
        Directory.CreateDirectory(CapturesPath);
        var request = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var ask = Path.Combine(CapturesPath, request + ".pedido");
        var png = Path.Combine(CapturesPath, request + ".png");
        var no = Path.Combine(CapturesPath, request + ".no");
        try
        {
            File.WriteAllText(ask + ".tmp", JsonSerializer.Serialize(new
            {
                canvas = id, section, of,
                area = area is { } a ? new { x = a.X, y = a.Y, width = a.W, height = a.H } : null,
            }), new UTF8Encoding(false));
            File.Move(ask + ".tmp", ask, overwrite: true);
            var until = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < until)
            {
                if (File.Exists(png))
                {
                    try { return Convert.ToBase64String(File.ReadAllBytes(png)); }
                    catch (IOException) { } // todavía se está escribiendo
                }
                if (File.Exists(no)) return null;
                Thread.Sleep(80);
            }
            return null;
        }
        finally
        {
            TryDelete(ask);
            TryDelete(ask + ".tmp");
            TryDelete(png);
            TryDelete(no);
        }
    }

    /// <summary>
    /// Cambia la pizarra de un canvas (la sección sectionId, o la primera pizarra) a partir de lo que tiene guardado ahora,
    /// con el candado tomado: la página y uno o varios agentes no se pisan, cada uno parte de lo último. change recibe el
    /// contenido de ahora y devuelve el nuevo; si no cambió, no se guarda nada (null). preview, si va, da la imagen que vale
    /// para el contenido nuevo (o null si ya no vale: entonces la pizarra queda sin imagen hasta que la Console la rehaga).
    /// </summary>
    public CanvasApplied? UpdateBoard(string id, string? sectionId, Func<string, string> change, string? author, string? model = null,
        Func<string, string?>? preview = null) => WithLock(() =>
    {
        var current = Load(id) ?? throw new CanvasException(L.T("No hay un canvas {0}.", id));
        var section = (sectionId is null ? current.Sections.FirstOrDefault(s => s.Kind == CanvasKinds.Board) : current.Section(sectionId))
            ?? throw new CanvasException(sectionId is null ? L.T("El canvas {0} no tiene pizarra.", id) : L.T("No hay una sección {0}.", sectionId));
        if (section.Kind != CanvasKinds.Board) throw new CanvasException(L.T("La sección {0} no es una pizarra.", section.Id));
        var next = change(section.Content);
        if (next == section.Content) return null;
        var now = DateTimeOffset.Now;
        var applied = CanvasEngine.Apply(current, [new CanvasOp("replace", Id: section.Id, Content: next, Preview: preview?.Invoke(next) ?? "")], author, now);
        StampModel(applied.Doc, applied.Sections, model);
        // Lo de un agente que no cambia ningún elemento (un diagrama que espera, un error, una explicación) queda anotado:
        // no es lo último que deshace Ctrl+Z.
        var unseen = author is not null && author != CanvasJson.User && SameDrawing(section.Content, next);
        Save(current, applied.Doc, author, now, applied.Summary, applied.Sections, model, unseen);
        return applied;
    });

    /// <summary>
    /// Para exportar: el canvas con cada canvas insertado reemplazado por lo que se ve de él (la pizarra, las pantallas de
    /// una mesa o las secciones de un documento), un solo nivel. Uno que ya no está queda igual: la exportación lo avisa.
    /// </summary>
    public CanvasDoc Expanded(CanvasDoc doc)
    {
        if (!doc.Sections.Any(s => s.Kind == CanvasKinds.Embed)) return doc;
        var copy = doc.Clone();
        var sections = new List<CanvasSection>();
        foreach (var section in copy.Sections)
        {
            if (section.Kind != CanvasKinds.Embed || section.Content == doc.Id || !IsId(section.Content) || Load(section.Content) is not { } target)
            {
                sections.Add(section);
                continue;
            }
            var desk = CanvasTypes.Of(target) == CanvasTypes.Desk;
            var first = true;
            foreach (var inner in target.Sections.Where(s => s.Kind != CanvasKinds.Embed && (!desk || CanvasDesk.IsScreen(s))))
            {
                inner.Id = section.Id + "-" + inner.Id;
                // El nombre del canvas insertado, arriba de lo suyo (el Markdown no lleva título: va su texto).
                if (first && inner.Title is null && inner.Kind != CanvasKinds.Markdown) inner.Title = target.Title;
                first = false;
                sections.Add(inner);
            }
        }
        copy.Sections = sections;
        return copy;
    }

    /// <summary>
    /// Guarda cómo se ve una pizarra (su PNG) sin crear una versión: no es un cambio de nadie, solo lo que la Console dibujó
    /// del contenido que ya estaba. Si la pizarra cambió mientras tanto (content ya no es el suyo), no se guarda: false.
    /// </summary>
    public bool SetPreview(string id, string sectionId, string content, string png) => WithLock(() =>
    {
        if (!CanvasBoard.IsPreview(png) || png.Length > CanvasEngine.MaxContent) return false;
        if (Load(id) is not { } doc || doc.Section(sectionId) is not { Kind: CanvasKinds.Board } section || section.Content != content) return false;
        if (section.Preview == png) return true;
        section.Preview = png;
        Write(doc);
        return true;
    });

    /// <summary>Vuelve a una versión anterior, como un cambio más (la de ahora queda en el historial).</summary>
    public CanvasDoc Restore(string id, int version, string? author) => WithLock(() =>
    {
        var current = Load(id) ?? throw new CanvasException(L.T("No hay un canvas {0}.", id));
        var old = LoadVersion(id, version) ?? throw new CanvasException(L.T("No está la versión {0}.", version));
        var doc = old.Clone();
        doc.Changes = current.Changes;
        var now = DateTimeOffset.Now;
        Save(current, doc, author, now, L.T("volvió a la versión {0}", version), [.. doc.Sections.Select(s => s.Id)]);
        return doc;
    });

    /// <summary>Si dos contenidos de pizarra tienen el mismo dibujo (los mismos elementos en la misma versión).</summary>
    static bool SameDrawing(string before, string after)
    {
        try { return CanvasBoardScene.SameElements(before, after); }
        catch (Exception ex) when (ex is JsonException or CanvasException or InvalidOperationException) { return false; }
    }

    void Save(CanvasDoc previous, CanvasDoc doc, string? author, DateTimeOffset now, string summary, IReadOnlyList<string> sections, string? model = null,
        bool unseen = false)
    {
        // La anterior, al historial (las más viejas se borran).
        var history = Path.Combine(HistoryRoot, SafeId(previous.Id));
        Directory.CreateDirectory(history);
        WriteFile(Path.Combine(history, previous.Version + Extension), previous);
        foreach (var old in Versions(previous.Id).Skip(MaxVersions)) TryDelete(Path.Combine(history, old + Extension));

        doc.Id = previous.Id;
        doc.Created = previous.Created;
        doc.Version = previous.Version + 1;
        doc.Updated = now;
        doc.Changes.Add(new CanvasChange { Version = doc.Version, Author = author, Model = model, Time = now, Summary = summary, Sections = [.. sections], Unseen = unseen ? true : null });
        if (doc.Changes.Count > CanvasDoc.MaxChanges) doc.Changes.RemoveRange(0, doc.Changes.Count - CanvasDoc.MaxChanges);
        Write(doc);
    }

    /// <summary>Las versiones guardadas en el historial, de la más nueva a la más vieja.</summary>
    public IReadOnlyList<int> Versions(string id)
    {
        var history = Path.Combine(HistoryRoot, SafeId(id));
        if (!Directory.Exists(history)) return [];
        return [.. Directory.EnumerateFiles(history, "*" + Extension)
            .Select(f => int.TryParse(Path.GetFileNameWithoutExtension(f), out var v) ? v : -1)
            .Where(v => v > 0).OrderByDescending(v => v)];
    }

    public CanvasDoc? LoadVersion(string id, int version) =>
        Load(id) is { } current && current.Version == version ? current : Read(Path.Combine(HistoryRoot, SafeId(id), version + Extension));

    /// <summary>Lo borrado queda aquí, con su historial, para poder deshacerlo; pasado TrashKeep se borra de verdad.</summary>
    string TrashRoot => Path.Combine(Root, "papelera");
    public static readonly TimeSpan TrashKeep = TimeSpan.FromDays(30);

    /// <summary>Lo pasa a la papelera con su historial (Undelete lo devuelve) y vacía lo que lleva más de TrashKeep ahí.</summary>
    public void Delete(string id) => WithLock(() =>
    {
        var safe = SafeId(id);
        var file = FileOf(id);
        if (File.Exists(file))
        {
            Directory.CreateDirectory(TrashRoot);
            var trashed = Path.Combine(TrashRoot, safe + Extension);
            File.Move(file, trashed, overwrite: true);
            // La fecha del archivo pasa a ser la de cuando se borró: con ella se vacía la papelera.
            File.SetLastWriteTimeUtc(trashed, DateTime.UtcNow);
        }
        MoveFolder(Path.Combine(HistoryRoot, safe), Path.Combine(TrashRoot, "historial", safe));
        EmptyTrash(DateTime.UtcNow - TrashKeep);
        return 0;
    });

    /// <summary>Devuelve de la papelera un canvas borrado, con su historial. False si ya no está ahí o si hay otro con su id.</summary>
    public bool Undelete(string id) => WithLock(() =>
    {
        var safe = SafeId(id);
        var trashed = Path.Combine(TrashRoot, safe + Extension);
        var file = FileOf(id);
        if (!File.Exists(trashed) || File.Exists(file)) return false;
        File.Move(trashed, file);
        MoveFolder(Path.Combine(TrashRoot, "historial", safe), Path.Combine(HistoryRoot, safe));
        return true;
    });

    /// <summary>Borra de la papelera lo que se borró antes de esa fecha (UTC).</summary>
    void EmptyTrash(DateTime before)
    {
        if (!Directory.Exists(TrashRoot)) return;
        foreach (var old in new DirectoryInfo(TrashRoot).EnumerateFiles("*" + Extension).Where(f => f.LastWriteTimeUtc < before).ToList())
        {
            var id = Path.GetFileNameWithoutExtension(old.Name);
            TryDelete(old.FullName);
            try { Directory.Delete(Path.Combine(TrashRoot, "historial", id), recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Mueve una carpeta (pisando la de destino); si no está o no se puede, se deja como está.</summary>
    static void MoveFolder(string from, string to)
    {
        try
        {
            if (!Directory.Exists(from)) return;
            if (Directory.Exists(to)) Directory.Delete(to, recursive: true);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            Directory.Move(from, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Que la Console le avise a la persona de este canvas (lo pide un agente; si la Console no está abierta, lo verá al
    /// abrirla). session: la clave de la sesión que lo pide (CanvasAgentModel), para nombrarla y avisar cuando termine su
    /// turno; author: su agente. Cada pedido va en su línea: dos agentes seguidos ya no se pisan.
    /// </summary>
    public void RequestOpen(string id, string? session = null, string? author = null)
    {
        var line = string.Join('\t', SafeId(id),
            session is { Length: > 0 and <= 64 } s && s.All(char.IsAsciiHexDigit) ? s : "",
            author is null ? "" : new string(author.Where(c => !char.IsControl(c)).Take(60).ToArray()).Trim());
        WithLock(() => File.AppendAllText(OpenRequestPath, line + "\n", new UTF8Encoding(false)));
    }

    /// <summary>
    /// Los canvas que se pidió mostrar, una sola vez (se borran los pedidos), sin repetir: de un mismo canvas vale el último
    /// pedido. Lee también el pedido de antes (solo el id), el de una sesión que corre con una versión anterior.
    /// </summary>
    public IReadOnlyList<CanvasOpenRequest> TakeOpenRequests()
    {
        try
        {
            var lines = WithLock(() =>
            {
                if (!File.Exists(OpenRequestPath)) return [];
                var all = File.ReadAllLines(OpenRequestPath);
                File.Delete(OpenRequestPath);
                return all;
            });
            var requests = new List<CanvasOpenRequest>();
            foreach (var line in lines)
            {
                var parts = line.Split('\t');
                var id = parts[0].Trim();
                try { if (id.Length == 0 || !File.Exists(FileOf(id))) continue; }
                catch (CanvasException) { continue; }
                requests.RemoveAll(r => r.Id == id);
                requests.Add(new CanvasOpenRequest(id, parts.ElementAtOrDefault(1) is { Length: > 0 } s ? s : null,
                    parts.ElementAtOrDefault(2) is { Length: > 0 } a ? a : null));
            }
            return requests;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CanvasException) { return []; }
    }

    // ── Archivos ────────────────────────────────────────────────────────────────────────────

    static string NewId() => DateTime.Now.ToString("yyyyMMdd") + "-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();

    static CanvasDoc? Read(string file)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(file)) return null;
                var doc = JsonSerializer.Deserialize<CanvasDoc>(File.ReadAllText(file), CanvasJson.Options);
                return doc is { Id.Length: > 0 } ? doc : null;
            }
            catch (IOException) when (attempt < 5) { Thread.Sleep(40); }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
        }
    }

    void Write(CanvasDoc doc)
    {
        Directory.CreateDirectory(Root);
        WriteFile(FileOf(doc.Id), doc);
    }

    static void WriteFile(string file, CanvasDoc doc)
    {
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(doc, CanvasJson.Options), new UTF8Encoding(false));
        File.Move(tmp, file, overwrite: true);
    }

    static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Un candado entre procesos: un archivo abierto sin compartir. Si otro lo tiene, se espera (hasta 5 s).</summary>
    T WithLock<T>(Func<T> action)
    {
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, ".candado");
        var until = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            FileStream? handle = null;
            try { handle = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (DateTime.UtcNow < until) { Thread.Sleep(25); continue; }
            catch (IOException) { throw new CanvasException(L.T("El canvas está ocupado; intente de nuevo.")); }
            using (handle) return action();
        }
    }

    void WithLock(Action action) => WithLock(() => { action(); return 0; });
}

/// <summary>
/// Un agente pidió mostrar un canvas: cuál, la clave de su sesión (CanvasAgentModel; null si no se sabe, como desde una
/// versión anterior) y su agente («Claude Code», «Codex»…).
/// </summary>
sealed record CanvasOpenRequest(string Id, string? Session, string? Author);

/// <summary>
/// Avisa cuando cambia un canvas en disco (lo cambió la app, otro proceso o un agente por MCP), o cuando un agente pide
/// mostrar uno. Los avisos llegan en otro hilo y juntos (varios cambios seguidos, un solo aviso por canvas).
/// </summary>
sealed class CanvasWatcher : IDisposable
{
    readonly FileSystemWatcher _watcher;
    readonly Timer _timer;
    readonly HashSet<string> _pending = [];
    bool _open;

    public event Action<string>? Changed;
    public event Action? OpenRequested;

    public CanvasWatcher(CanvasStore store)
    {
        Directory.CreateDirectory(store.Root);
        _timer = new Timer(_ => Flush());
        _watcher = new FileSystemWatcher(store.Root) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
        FileSystemEventHandler onChange = (_, e) => Queue(e.Name);
        _watcher.Changed += onChange;
        _watcher.Created += onChange;
        _watcher.Deleted += onChange;
        _watcher.Renamed += (_, e) => Queue(e.Name);
        _watcher.EnableRaisingEvents = true;
    }

    void Queue(string? name)
    {
        if (name is null) return;
        lock (_pending)
        {
            if (name == "abrir.txt") _open = true;
            else if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) _pending.Add(Path.GetFileNameWithoutExtension(name));
            else return;
        }
        _timer.Change(120, Timeout.Infinite);
    }

    void Flush()
    {
        string[] ids;
        bool open;
        lock (_pending)
        {
            ids = [.. _pending];
            _pending.Clear();
            open = _open;
            _open = false;
        }
        foreach (var id in ids) Changed?.Invoke(id);
        if (open) OpenRequested?.Invoke();
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _timer.Dispose();
    }
}
