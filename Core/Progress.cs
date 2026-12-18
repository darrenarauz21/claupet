using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Claupet;

/// <summary>Los estados de un trabajo con avance y de sus etapas, como se guardan en su archivo.</summary>
static class ProgressStates
{
    public const string Running = "running", Done = "done", Failed = "failed", Stopped = "stopped", Pending = "pending";

    public static bool Finished(string state) => state is Done or Failed or Stopped;
}

/// <summary>
/// De dónde viene un trabajo: una descarga de Claupet, lo que informa el agente (progress_update), un script
/// (cpt progress) o un comando cuyo avance se lee de lo que imprime.
/// </summary>
static class ProgressSources
{
    public const string Download = "download", Agent = "agent", Script = "script", Command = "command";
}

/// <summary>Una etapa de un trabajo: qué es y si está hecha, en curso o pendiente.</summary>
sealed class ProgressStage
{
    public string Text { get; set; } = "";
    public string State { get; set; } = ProgressStates.Pending;
}

/// <summary>Un trabajo con avance que se ve en la pestaña Avance de la Terminal.</summary>
sealed class ProgressEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Detail { get; set; }
    /// <summary>De 0 a 100; null si no se sabe (la barra se mueve sin número).</summary>
    public double? Percent { get; set; }
    /// <summary>Lo que falta, como lo dijo quien informa («00:15», «unos 10 min»); null si no lo dijo.</summary>
    public string? Remaining { get; set; }
    public string Source { get; set; } = ProgressSources.Script;
    public string State { get; set; } = ProgressStates.Running;
    public List<ProgressStage> Stages { get; set; } = [];
    /// <summary>La clave de la sesión de la Terminal que lo informó, si se sabe.</summary>
    public string? Session { get; set; }
    public string? Folder { get; set; }
    /// <summary>El proceso que lo sigue: si muere con el trabajo en curso, el trabajo queda detenido. 0: no se mira.</summary>
    public int Pid { get; set; }
    public DateTimeOffset Started { get; set; }
    public DateTimeOffset Updated { get; set; }
}

/// <summary>El JSON de los archivos de avance, generado al compilar: cpt se publica con AOT y no puede usar reflexión.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ProgressEntry))]
sealed partial class ProgressJson : JsonSerializerContext;

/// <summary>
/// El tablero de avance: un archivo por trabajo en «avance/&lt;id&gt;.json», escrito por el proceso que lo sigue (la bandeja
/// con sus descargas, el servidor MCP con lo que informa el agente, cpt con lo que informa un script) y leído por la
/// Console. Lo terminado se ve un rato y se borra solo.
/// </summary>
static class ProgressBoard
{
    /// <summary>La variable con la clave de la sesión de la Terminal: la heredan los comandos del agente (cpt progress la lee).</summary>
    public const string SessionVariable = "CLAUPET_SESSION";

    /// <summary>Cuánto se sigue viendo un trabajo terminado.</summary>
    public static readonly TimeSpan KeepFinished = TimeSpan.FromMinutes(15);

    /// <summary>Tras cuánto sin noticias se olvida un trabajo en curso que nadie cerró.</summary>
    public static readonly TimeSpan ForgetQuiet = TimeSpan.FromHours(12);

    public const int MaxTitle = 120, MaxDetail = 300, MaxRemaining = 40, MaxStages = 20, MaxStage = 120;

    static string? _folder;

    /// <summary>Dónde están los archivos (las pruebas pasan otra carpeta a cada método).</summary>
    public static string Folder
    {
        get => _folder ?? DataFolder.In("avance");
        set => _folder = value;
    }

    /// <summary>La clave de un trabajo: de dónde viene, de quién (la sesión o la carpeta) y su título. El mismo título, el mismo trabajo.</summary>
    public static string KeyFor(string source, string? owner, string title)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes((owner ?? "") + "\n" + title.Trim().ToLowerInvariant()));
        return source + "-" + Convert.ToHexStringLower(hash)[..16];
    }

    /// <summary>Una clave válida: letras minúsculas, números y guiones; nada que salga de la carpeta.</summary>
    public static bool IsKey(string? id) =>
        id is { Length: > 0 and <= 80 } && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    public static ProgressEntry? Read(string id, string? folder = null) =>
        IsKey(id) ? Load(Path.Combine(folder ?? Folder, id + ".json")) : null;

    /// <summary>Guarda el trabajo (recorta los textos largos y deja el porcentaje entre 0 y 100).</summary>
    public static void Save(ProgressEntry entry, string? folder = null)
    {
        if (!IsKey(entry.Id)) throw new ArgumentException("bad progress id", nameof(entry));
        Clean(entry);
        var file = Path.Combine(folder ?? Folder, entry.Id + ".json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + "." + Environment.ProcessId + "." + Environment.CurrentManagedThreadId + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(entry, ProgressJson.Default.ProgressEntry), new UTF8Encoding(false));
            // Otro proceso puede estar leyéndolo justo ahora (en Windows no se reemplaza un archivo abierto): se reintenta un
            // momento después, porque el cierre de una descarga se escribe una sola vez.
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.Move(temp, file, overwrite: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(10 * (attempt + 1)); }
            }
            // Sigue abierto: se escribe encima, compartiéndolo. Quien lo lea a medias no lo entiende y lo lee en la próxima vuelta.
            using (var stream = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                stream.Write(File.ReadAllBytes(temp));
            File.Delete(temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
    }

    public static void Remove(string id, string? folder = null)
    {
        if (!IsKey(id)) return;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                File.Delete(Path.Combine(folder ?? Folder, id + ".json"));
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(15); }
        }
    }

    /// <summary>
    /// Los trabajos del tablero: los que siguen primero (del más viejo al más nuevo) y después los terminados (del más
    /// reciente). De paso ordena la carpeta: borra lo terminado hace más de KeepFinished y lo que calla hace más de
    /// ForgetQuiet, y deja detenido lo que seguía en curso si su proceso ya no está.
    /// </summary>
    public static IReadOnlyList<ProgressEntry> List(DateTimeOffset now, string? folder = null)
    {
        var dir = folder ?? Folder;
        var list = new List<ProgressEntry>();
        if (!Directory.Exists(dir)) return list;
        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            if (Load(file) is not { } entry || !IsKey(entry.Id) || Path.GetFileNameWithoutExtension(file) != entry.Id) continue;
            var finished = ProgressStates.Finished(entry.State);
            if ((finished && now - entry.Updated > KeepFinished) || (!finished && now - entry.Updated > ForgetQuiet))
            {
                Remove(entry.Id, dir);
                continue;
            }
            if (!finished && entry.Pid > 0 && !SessionShare.Alive(entry.Pid))
            {
                entry.State = ProgressStates.Stopped;
                entry.Updated = now;
                Save(entry, dir);
            }
            list.Add(entry);
        }
        return [.. list.Where(e => !ProgressStates.Finished(e.State)).OrderBy(e => e.Started),
            .. list.Where(e => ProgressStates.Finished(e.State)).OrderByDescending(e => e.Updated)];
    }

    static string StageState(string? state) => state is ProgressStates.Done or ProgressStates.Running or ProgressStates.Failed ? state : ProgressStates.Pending;

    /// <summary>
    /// Lo deja dentro de lo que la vista sabe mostrar: textos recortados, el porcentaje entre 0 y 100, estados conocidos.
    /// Vale al guardar y al leer (un archivo de otra versión o tocado a mano no rompe la pestaña).
    /// </summary>
    static ProgressEntry Clean(ProgressEntry entry)
    {
        entry.Title = Clip((entry.Title ?? "").ReplaceLineEndings(" ").Trim(), MaxTitle);
        entry.Detail = entry.Detail is { } detail && detail.Trim().Length > 0 ? Clip(detail.Trim(), MaxDetail) : null;
        entry.Remaining = entry.Remaining is { } remaining && remaining.Trim().Length > 0 ? Clip(remaining.Trim(), MaxRemaining) : null;
        entry.Percent = entry.Percent is { } percent && double.IsFinite(percent) ? Math.Round(Math.Clamp(percent, 0, 100), 1) : null;
        entry.State = entry.State is ProgressStates.Running or ProgressStates.Done or ProgressStates.Failed or ProgressStates.Stopped ? entry.State : ProgressStates.Running;
        entry.Stages = [.. (entry.Stages ?? []).Where(s => s?.Text is { } text && text.Trim().Length > 0).Take(MaxStages)
            .Select(s => new ProgressStage { Text = Clip(s.Text.ReplaceLineEndings(" ").Trim(), MaxStage), State = StageState(s.State) })];
        return entry;
    }

    /// <summary>Lee un archivo sin estorbar al que lo reemplaza (comparte también el borrado).</summary>
    static ProgressEntry? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize(stream, ProgressJson.Default.ProgressEntry) is { } entry ? Clean(entry) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    static string Clip(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}

/// <summary>
/// Un trabajo de Claupet con avance (una descarga) en el tablero: anota cómo va sin escribir el archivo con cada pedazo
/// que llega (a lo sumo dos veces por segundo) y al final dice cómo terminó.
/// </summary>
sealed class ProgressTracker
{
    static readonly TimeSpan Every = TimeSpan.FromMilliseconds(500);

    readonly ProgressEntry _entry;
    readonly string? _folder;
    readonly Func<DateTimeOffset> _clock;
    readonly object _gate = new();
    DateTimeOffset _written;

    ProgressTracker(ProgressEntry entry, string? folder, Func<DateTimeOffset> clock)
    {
        _entry = entry;
        _folder = folder;
        _clock = clock;
    }

    public string Id => _entry.Id;

    /// <summary>Lo anota en curso, en 0 %. id: fija por trabajo («download-local-model»), así un reintento reemplaza al anterior.</summary>
    public static ProgressTracker Start(string id, string title, string? detail = null, string? folder = null, Func<DateTimeOffset>? clock = null)
    {
        clock ??= () => DateTimeOffset.Now;
        var now = clock();
        var entry = new ProgressEntry
        {
            Id = id, Title = title, Detail = detail, Percent = 0, Source = ProgressSources.Download,
            Pid = Environment.ProcessId, Started = now, Updated = now,
        };
        var tracker = new ProgressTracker(entry, folder, clock);
        lock (tracker._gate) tracker.Write(force: true);
        return tracker;
    }

    /// <summary>Cuánto va, de 0 a 1.</summary>
    public void Report(double fraction)
    {
        lock (_gate)
        {
            if (ProgressStates.Finished(_entry.State) || !double.IsFinite(fraction)) return;
            _entry.Percent = Math.Clamp(fraction, 0, 1) * 100;
            Write(force: false);
        }
    }

    /// <summary>Cómo terminó (done, failed o stopped) y, si hace falta, por qué.</summary>
    public void Finish(string state, string? detail = null)
    {
        lock (_gate)
        {
            if (ProgressStates.Finished(_entry.State)) return;
            _entry.State = ProgressStates.Finished(state) ? state : ProgressStates.Done;
            if (_entry.State == ProgressStates.Done) _entry.Percent = 100;
            if (detail is not null) _entry.Detail = detail;
            Write(force: true);
        }
    }

    void Write(bool force)
    {
        var now = _clock();
        if (!force && now - _written < Every) return;
        _written = now;
        _entry.Updated = now;
        ProgressBoard.Save(_entry, _folder);
    }
}
