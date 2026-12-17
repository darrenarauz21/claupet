namespace Claupet;

using System.Text.Json;
using Avalonia.Threading;

/// <summary>
/// Las capturas de pizarra que piden los agentes (board_screenshot, board_view): el servidor MCP deja un pedido en
/// CanvasStore.CapturesPath y la Console, si tiene esa pizarra a la vista, se la pide a su página y deja el PNG al lado.
/// Si no la tiene, responde «.no» para que el agente no espere de más.
/// </summary>
sealed partial class CanvasPane
{
    FileSystemWatcher? _shots;

    /// <summary>Los pedidos que esperan la respuesta de una página: el pedido y la página a la que se le pidió.</summary>
    readonly Dictionary<string, (string Key, DateTime Since)> _shotPages = [];

    /// <summary>
    /// Empieza a atender capturas: anota el proceso (sin una Console abierta, el agente no pide), si puede mostrar pizarras
    /// (NoteBoards) y mira la carpeta. Lo llama la ventana de la Console; las pruebas, cuando lo prueban.
    /// </summary>
    public void ServeShots()
    {
        if (_shots is not null) return;
        try
        {
            Directory.CreateDirectory(_store.CapturesPath);
            File.WriteAllText(_store.ConsolePidPath, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _shots = new FileSystemWatcher(_store.CapturesPath, "*.pedido") { NotifyFilter = NotifyFilters.FileName };
            _shots.Created += (_, e) => Dispatcher.UIThread.Post(() => OnShotAsked(e.FullPath));
            _shots.Renamed += (_, e) => Dispatcher.UIThread.Post(() => OnShotAsked(e.FullPath));
            _shots.EnableRaisingEvents = true;
            // Si puede mostrar pizarras: lo que quedó de una Console anterior se reemplaza.
            _boardsNoted = null;
            NoteBoards();
            // Y qué pizarras tiene abiertas (ninguna, si todavía no mostró nada).
            _openNoted = null;
            NoteOpenBoards();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorLog.Write(ex);
        }
    }

    /// <summary>Deja de atender capturas y borra la anotación del proceso, si es la suya.</summary>
    void StopShots()
    {
        if (_shots is null) return;
        _shots.Dispose();
        _shots = null;
        try
        {
            if (File.Exists(_store.ConsolePidPath) && File.ReadAllText(_store.ConsolePidPath).Trim() == Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                File.Delete(_store.ConsolePidPath);
                _store.NoteConsoleBoards(LiveIssue.None);
                _store.ForgetOpenBoards();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>El nombre de un pedido: 16 letras hexadecimales (CanvasStore.Capture).</summary>
    static bool IsShotId(string id) => id.Length == 16 && id.All(char.IsAsciiHexDigitLower);

    void OnShotAsked(string path)
    {
        var id = Path.GetFileNameWithoutExtension(path);
        if (!IsShotId(id) || _shotPages.ContainsKey(id)) return;
        // Los que nadie respondió (la página se cerró a mitad): fuera.
        foreach (var old in _shotPages.Where(p => DateTime.UtcNow - p.Value.Since > TimeSpan.FromSeconds(30)).Select(p => p.Key).ToList()) _shotPages.Remove(old);
        string? canvas, section, of;
        JsonElement area;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var root = json.RootElement;
            string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            (canvas, section, of) = (Str("canvas"), Str("section"), Str("of"));
            area = root.TryGetProperty("area", out var a) && a.ValueKind == JsonValueKind.Object ? a.Clone() : default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return; // ya no está (el agente se cansó de esperar) o no se puede leer
        }
        if (canvas is null || of is not ("view" or "all" or "selection" or "area"))
        {
            AnswerShot(id, null, force: true);
            return;
        }
        // La página que muestra esa pizarra: la de pantalla completa primero, después las del documento que se ve.
        var key = _boardTarget
            .Where(p => p.Value.Doc == canvas && (section is null || p.Value.Section == section)
                && _live.TryGetValue(p.Key, out var shown) && shown.View.IsEffectivelyVisible)
            .OrderBy(p => p.Key == FullKey ? 0 : 1)
            .Select(p => p.Key)
            .FirstOrDefault();
        if (key is null || !_live.TryGetValue(key, out var page))
        {
            AnswerShot(id, null, force: true);
            return;
        }
        _shotPages[id] = (key, DateTime.UtcNow);
        page.Post(JsonSerializer.Serialize(new
        {
            t = "shot", id, of,
            area = area.ValueKind == JsonValueKind.Object ? area : (JsonElement?)null,
        }));
    }

    /// <summary>
    /// La respuesta de la página (png: data URI, o null si no había nada): deja el PNG para el agente, o «.no». Solo si el
    /// pedido sigue esperando y fue de esta Console.
    /// </summary>
    void AnswerShot(string id, string? png, bool force = false)
    {
        if (!IsShotId(id) || (!_shotPages.Remove(id) && !force)) return;
        var dir = _store.CapturesPath;
        try
        {
            if (!File.Exists(Path.Combine(dir, id + ".pedido"))) return; // el agente ya no espera
            const string prefix = "data:image/png;base64,";
            byte[]? bytes = null;
            if (png is not null && png.StartsWith(prefix, StringComparison.Ordinal))
            {
                bytes = new byte[png.Length];
                if (!Convert.TryFromBase64String(png[prefix.Length..], bytes, out var length)) bytes = null;
                else Array.Resize(ref bytes, length);
            }
            if (bytes is { Length: > 0 })
            {
                var file = Path.Combine(dir, id + ".png");
                File.WriteAllBytes(file + ".tmp", bytes);
                File.Move(file + ".tmp", file, overwrite: true);
            }
            else File.WriteAllText(Path.Combine(dir, id + ".no"), "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
        }
    }
}
