using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Claupet;

/// <summary>
/// El servidor local de las páginas vivas de Canvas para los motores que no tienen el host virtual de WebView2 (macOS y
/// Linux): sirve los archivos de las carpetas registradas en http://127.0.0.1:&lt;puerto&gt;/&lt;secreto&gt;/&lt;carpeta&gt;/…,
/// para que la página, sus fuentes y su exportación sean del mismo origen. Contra el resto del equipo y las páginas web:
/// solo escucha en 127.0.0.1 (puerto elegido por el sistema), cada ruta lleva un secreto al azar de este arranque, exige
/// «Host: 127.0.0.1:&lt;puerto&gt;» (contra el DNS rebinding), solo responde GET y HEAD, y solo archivos que están dentro de
/// una carpeta registrada (sin «..», sin rutas absolutas, sin enlaces que salgan de ella). Es un servidor HTTP/1.1
/// mínimo sobre TCP, como LocalApiServer: sin http.sys ni permisos de administrador. Arranca la primera vez que se le
/// registra una carpeta y se apaga al cerrar la Console (StopShared). En Windows todavía no lo usa nadie.
/// </summary>
sealed class CanvasPageServer : IDisposable
{
    const int MaxHeader = 16 * 1024, MaxIgnoredBody = 64 * 1024;

    static readonly object SharedLock = new();
    static CanvasPageServer? _shared;

    /// <summary>El de esta Console (se crea la primera vez que se pide).</summary>
    public static CanvasPageServer Shared
    {
        get
        {
            lock (SharedLock) return _shared ??= new CanvasPageServer();
        }
    }

    /// <summary>Apaga el de esta Console, si se llegó a crear (al cerrarla).</summary>
    public static void StopShared()
    {
        CanvasPageServer? shared;
        lock (SharedLock)
        {
            shared = _shared;
            _shared = null;
        }
        shared?.Dispose();
    }

    readonly object _lock = new();
    /// <summary>Las carpetas registradas: su id en la ruta y su ruta completa (y al revés, para registrarla una vez).</summary>
    readonly ConcurrentDictionary<string, string> _folders = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> _ids = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    readonly string _secret = Token(32);
    TcpListener? _listener;
    CancellationTokenSource? _stop;

    /// <summary>El puerto donde escucha (0 si todavía no arrancó).</summary>
    public int Port { get; private set; }

    public bool Running => _listener is not null;

    static string Token(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// Registra una carpeta (si no lo estaba) y arranca el servidor si hace falta. Devuelve la dirección base de esa
    /// carpeta, con «/» al final: lo que está dentro se pide con su ruta relativa.
    /// </summary>
    public Uri Register(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) throw new ArgumentException("Hace falta una ruta completa.", nameof(folder));
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string id;
        lock (_lock)
        {
            if (!_ids.TryGetValue(full, out id!))
            {
                id = Token(12);
                _ids[full] = id;
                _folders[id] = full;
            }
            Start();
        }
        return new Uri($"http://127.0.0.1:{Port}/{_secret}/{id}/");
    }

    /// <summary>La dirección de un archivo: registra su carpeta y le agrega su nombre.</summary>
    public Uri UrlFor(string file)
    {
        var full = Path.GetFullPath(file);
        var folder = Path.GetDirectoryName(full) ?? throw new ArgumentException("El archivo no tiene carpeta.", nameof(file));
        return new Uri(Register(folder), Uri.EscapeDataString(Path.GetFileName(full)));
    }

    void Start()
    {
        if (_listener is not null) return;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(32);
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _stop = new CancellationTokenSource();
        var stop = _stop.Token;
        _ = Task.Run(() => AcceptLoopAsync(listener, stop));
    }

    async Task AcceptLoopAsync(TcpListener listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop); }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => ServeAsync(client, stop));
        }
    }

    async Task ServeAsync(TcpClient client, CancellationToken stop)
    {
        using (client)
        {
            client.ReceiveTimeout = client.SendTimeout = 10_000;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            try
            {
                // Solo desde este equipo (escucha en 127.0.0.1, pero por las dudas).
                if (client.Client.RemoteEndPoint is not IPEndPoint { Address: var from } || !IPAddress.IsLoopback(from)) return;
                var stream = client.GetStream();
                await HandleAsync(stream, timeout.Token);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        }
    }

    async Task HandleAsync(NetworkStream stream, CancellationToken cancel)
    {
        var head = await ReadHeadAsync(stream, cancel);
        if (head is null)
        {
            await WriteStatusAsync(stream, 400, cancel);
            return;
        }
        var lines = head.Split("\r\n");
        var request = lines[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        // Un cuerpo corto se lee antes de responder: cerrar con datos sin leer corta la conexión sin que el cliente lea la respuesta.
        if (int.TryParse(headers.GetValueOrDefault("Content-Length"), out var length) && length is > 0 and <= MaxIgnoredBody)
            await SkipAsync(stream, length, cancel);
        var status = Check(request, headers.GetValueOrDefault("Host"), out var file);
        if (file is null)
        {
            await WriteStatusAsync(stream, status, cancel);
            return;
        }
        await WriteFileAsync(stream, file, request[0] == "HEAD", cancel);
    }

    /// <summary>
    /// Lo que se responde a un pedido: el archivo (con 200) o, si no, el código. Va en orden: pedido mal formado (400),
    /// Host que no es este servidor (403), otro método (405) y lo que no es un archivo de una carpeta registrada (404).
    /// </summary>
    int Check(string[] request, string? host, out string? file)
    {
        file = null;
        if (request.Length != 3 || !request[2].StartsWith("HTTP/1.", StringComparison.Ordinal) || !request[1].StartsWith('/')) return 400;
        if (host != $"127.0.0.1:{Port}") return 403;
        if (request[0] is not ("GET" or "HEAD")) return 405;
        file = Resolve(request[1]);
        return file is null ? 404 : 200;
    }

    /// <summary>
    /// El archivo de una ruta /secreto/carpeta/…, o null si no es uno de una carpeta registrada: otro secreto, «..» o «.»
    /// (también codificados), barras invertidas, rutas absolutas, carpetas, enlaces o lo que no existe.
    /// </summary>
    internal string? Resolve(string target)
    {
        var cut = target.IndexOfAny(['?', '#']);
        var path = cut >= 0 ? target[..cut] : target;
        if (path.Contains('\\') || path.Contains('\0')) return null;
        var parts = path.Split('/');
        // "", secreto, carpeta, y al menos un nombre.
        if (parts.Length < 4 || parts[0].Length != 0) return null;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(parts[1]), Encoding.ASCII.GetBytes(_secret))) return null;
        if (!_folders.TryGetValue(parts[2], out var root)) return null;
        var names = new List<string>(parts.Length - 3);
        foreach (var raw in parts.Skip(3))
        {
            string name;
            try { name = Uri.UnescapeDataString(raw); }
            catch (UriFormatException) { return null; }
            if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(['/', '\\', ':', '\0']) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || Path.IsPathRooted(name) || name.Trim().Length == 0 || name.TrimEnd('.', ' ').Length == 0) return null;
            names.Add(name);
        }
        var full = Path.GetFullPath(Path.Combine([root, .. names]));
        var inside = root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(inside, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return null;
        if (!File.Exists(full)) return null;
        // Ni el archivo ni las carpetas entre él y la registrada pueden ser enlaces: podrían llevar afuera.
        for (var at = full; at.Length > inside.Length; at = Path.GetDirectoryName(at)!)
        {
            try
            {
                if ((File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0) return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
        return full;
    }

    /// <summary>El tipo de contenido por la extensión (lo desconocido va como datos, sin adivinar).</summary>
    internal static string ContentType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".html" or ".htm" => "text/html; charset=utf-8",
        ".js" or ".mjs" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" or ".map" => "application/json; charset=utf-8",
        ".txt" => "text/plain; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".ico" => "image/x-icon",
        ".woff2" => "font/woff2",
        ".woff" => "font/woff",
        ".ttf" => "font/ttf",
        ".otf" => "font/otf",
        ".wasm" => "application/wasm",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".mp4" => "video/mp4",
        ".webm" => "video/webm",
        _ => "application/octet-stream",
    };

    static string Reason(int status) => status switch
    {
        200 => "OK", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error",
    };

    static string Head(int status, string type, long length, string? extra = null) =>
        $"HTTP/1.1 {status} {Reason(status)}\r\nContent-Type: {type}\r\nContent-Length: {length}\r\nCache-Control: no-store\r\n"
        + $"X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n{extra}\r\n";

    static async Task WriteStatusAsync(NetworkStream stream, int status, CancellationToken cancel)
    {
        var body = Encoding.ASCII.GetBytes(Reason(status));
        var head = Encoding.ASCII.GetBytes(Head(status, "text/plain; charset=utf-8", body.Length, status == 405 ? "Allow: GET, HEAD\r\n" : null));
        await stream.WriteAsync(head, cancel);
        await stream.WriteAsync(body, cancel);
        await stream.FlushAsync(cancel);
    }

    static async Task WriteFileAsync(NetworkStream stream, string file, bool headOnly, CancellationToken cancel)
    {
        FileStream source;
        try { source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, useAsync: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await WriteStatusAsync(stream, 404, cancel);
            return;
        }
        await using (source)
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(Head(200, ContentType(file), source.Length)), cancel);
            if (!headOnly) await source.CopyToAsync(stream, cancel);
            await stream.FlushAsync(cancel);
        }
    }

    static async Task SkipAsync(NetworkStream stream, int length, CancellationToken cancel)
    {
        var buffer = new byte[Math.Min(length, 8192)];
        for (var left = length; left > 0;)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(left, buffer.Length)), cancel);
            if (read == 0) return;
            left -= read;
        }
    }

    static async Task<string?> ReadHeadAsync(NetworkStream stream, CancellationToken cancel)
    {
        var buffer = new List<byte>(1024);
        var one = new byte[1];
        while (buffer.Count < MaxHeader)
        {
            if (await stream.ReadAsync(one, cancel) == 0) return null;
            buffer.Add(one[0]);
            var n = buffer.Count;
            if (n >= 4 && buffer[n - 4] == '\r' && buffer[n - 3] == '\n' && buffer[n - 2] == '\r' && buffer[n - 1] == '\n')
                return Encoding.ASCII.GetString(buffer.ToArray(), 0, n - 4);
        }
        return null;
    }

    /// <summary>Deja de escuchar; las carpetas registradas se olvidan.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            _stop?.Cancel();
            _listener?.Stop();
            _listener = null;
            _stop = null;
            Port = 0;
            _folders.Clear();
            _ids.Clear();
        }
    }
}
