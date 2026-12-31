using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Claupet.Tests;

/// <summary>
/// El servidor local de las páginas vivas (CanvasPageServer), solo contra 127.0.0.1: sirve lo de las carpetas registradas
/// y nada más, con el secreto en la ruta, el Host de este servidor y solo GET y HEAD.
/// </summary>
[Collection("CanvasPageServer")] // comparte el servidor de la Console con CanvasNativoTests
public sealed class CanvasPageServerTests
{
    /// <summary>Lo que responde el servidor a un pedido escrito a mano (sin que un cliente HTTP lo normalice).</summary>
    sealed record Reply(int Status, Dictionary<string, string> Headers, string Body);

    static async Task<Reply> Raw(int port, string request)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(request));
        using var all = new MemoryStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await stream.CopyToAsync(all, timeout.Token);
        var text = Encoding.UTF8.GetString(all.ToArray());
        var split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        Assert.True(split > 0, "respuesta sin cabeceras: " + text);
        var lines = text[..split].Split("\r\n");
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
            if (line.IndexOf(':') is var colon and > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        return new Reply(int.Parse(lines[0].Split(' ')[1]), headers, text[(split + 4)..]);
    }

    static Task<Reply> Get(Uri url, string method = "GET", string? host = null, string? path = null) =>
        Raw(url.Port, $"{method} {path ?? url.PathAndQuery} HTTP/1.1\r\nHost: {host ?? $"127.0.0.1:{url.Port}"}\r\nConnection: close\r\n\r\n");

    sealed class Scene : IDisposable
    {
        public TempDir Dir { get; } = new();
        public CanvasPageServer Server { get; } = new();
        public string Folder { get; }
        public Uri Base { get; }

        public Scene()
        {
            Folder = Dir["vista"];
            Dir.Write("vista/pizarra.html", "<!doctype html><p>hola</p>");
            Dir.Write("vista/fuentes/Excalifont.woff2", "fuente");
            Dir.Write("vista/app.js", "console.log(1)");
            Dir.Write("secreto.txt", "no se ve");
            Base = Server.Register(Folder);
        }

        public void Dispose()
        {
            Server.Dispose();
            Dir.Dispose();
        }
    }

    [Fact]
    public async Task Sirve_los_archivos_de_la_carpeta_registrada()
    {
        using var scene = new Scene();
        Assert.True(scene.Server.Running);
        Assert.Equal("127.0.0.1", scene.Base.Host);
        Assert.Equal(scene.Server.Port, scene.Base.Port);
        Assert.NotEqual(0, scene.Base.Port);

        var page = await Get(new Uri(scene.Base, "pizarra.html"));
        Assert.Equal(200, page.Status);
        Assert.Equal("<!doctype html><p>hola</p>", page.Body);
        Assert.Equal("text/html; charset=utf-8", page.Headers["Content-Type"]);
        Assert.Equal("no-store", page.Headers["Cache-Control"]);
        Assert.Equal("nosniff", page.Headers["X-Content-Type-Options"]);
        Assert.Equal(Encoding.UTF8.GetByteCount(page.Body).ToString(), page.Headers["Content-Length"]);

        var font = await Get(new Uri(scene.Base, "fuentes/Excalifont.woff2"));
        Assert.Equal(200, font.Status);
        Assert.Equal("font/woff2", font.Headers["Content-Type"]);
        Assert.Equal("text/javascript; charset=utf-8", (await Get(new Uri(scene.Base, "app.js"))).Headers["Content-Type"]);

        // La consulta y el ancla no cambian el archivo.
        Assert.Equal(200, (await Get(scene.Base, path: scene.Base.AbsolutePath + "pizarra.html?v=2")).Status);
    }

    [Fact]
    public async Task HEAD_da_las_cabeceras_sin_el_cuerpo_y_POST_da_405()
    {
        using var scene = new Scene();
        var url = new Uri(scene.Base, "pizarra.html");
        var head = await Get(url, "HEAD");
        Assert.Equal(200, head.Status);
        Assert.Equal("", head.Body);
        Assert.Equal("26", head.Headers["Content-Length"]);

        var post = await Raw(url.Port, $"POST {url.AbsolutePath} HTTP/1.1\r\nHost: 127.0.0.1:{url.Port}\r\nContent-Length: 5\r\nConnection: close\r\n\r\nhola!");
        Assert.Equal(405, post.Status);
        Assert.Equal("GET, HEAD", post.Headers["Allow"]);
        foreach (var method in new[] { "PUT", "DELETE", "OPTIONS", "PATCH", "TRACE", "CONNECT" })
            Assert.Equal(405, (await Get(url, method)).Status);
    }

    [Fact]
    public async Task El_Host_tiene_que_ser_este_servidor()
    {
        using var scene = new Scene();
        var url = new Uri(scene.Base, "pizarra.html");
        foreach (var host in new[] { "localhost:" + url.Port, "127.0.0.1", "127.0.0.1:1", "evil.example:" + url.Port, "evil.example", "" })
            Assert.Equal(403, (await Get(url, host: host)).Status);
        var none = await Raw(url.Port, $"GET {url.AbsolutePath} HTTP/1.1\r\nConnection: close\r\n\r\n");
        Assert.Equal(403, none.Status);
    }

    [Fact]
    public async Task Sin_el_secreto_o_con_otra_carpeta_no_hay_nada()
    {
        using var scene = new Scene();
        var parts = scene.Base.AbsolutePath.Trim('/').Split('/');
        var (secret, folder) = (parts[0], parts[1]);
        var port = scene.Base.Port;
        var url = new Uri(scene.Base, "pizarra.html");
        // Otra primera letra, distinta siempre: el secreto es al azar y puede empezar con cualquiera.
        var other = secret[0] == 'x' ? 'y' : 'x';
        foreach (var path in new[]
        {
            $"/{folder}/pizarra.html",
            $"/{other}{secret[1..]}/{folder}/pizarra.html",
            $"/{secret.ToUpperInvariant()}/{folder}/pizarra.html",
            $"/{secret}/otra/pizarra.html",
            $"/{secret}/pizarra.html",
            "/pizarra.html",
            "/",
        })
            Assert.Equal(404, (await Get(url, path: path)).Status);
        Assert.Equal(400, (await Raw(port, $"GET http://127.0.0.1:{port}/{secret}/{folder}/pizarra.html HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\n\r\n")).Status);
        Assert.Equal(400, (await Raw(port, "basura\r\n\r\n")).Status);
    }

    [Fact]
    public async Task No_sale_de_la_carpeta_registrada()
    {
        using var scene = new Scene();
        var url = new Uri(scene.Base, "pizarra.html");
        var root = scene.Base.AbsolutePath; // /secreto/carpeta/
        var outside = scene.Dir["secreto.txt"];
        foreach (var path in new[]
        {
            root + "../secreto.txt",
            root + "fuentes/../../secreto.txt",
            root + "%2e%2e/secreto.txt",
            root + "%2E%2E/secreto.txt",
            root + ".%2e/secreto.txt",
            root + "%2e%2e%2fsecreto.txt",
            root + "%2e%2e%5csecreto.txt",
            root + "..%5csecreto.txt",
            root + "..\\secreto.txt",
            root + "./pizarra.html",
            root + "fuentes//Excalifont.woff2",
            root + "%00pizarra.html",
            root + Uri.EscapeDataString(outside),
            root + outside.Replace('\\', '/'),
            root + "C:/Windows/win.ini",
            root + "C:%5cWindows%5cwin.ini",
            root + "pizarra.html:Zone.Identifier",
            root + "...",
        })
        {
            var reply = await Get(url, path: path);
            Assert.True(reply.Status == 404, $"{path}: {reply.Status}");
            Assert.DoesNotContain("no se ve", reply.Body);
        }
    }

    [Fact]
    public async Task Una_carpeta_o_lo_que_no_existe_da_404()
    {
        using var scene = new Scene();
        Assert.Equal(404, (await Get(scene.Base)).Status);
        Assert.Equal(404, (await Get(new Uri(scene.Base, "fuentes"))).Status);
        Assert.Equal(404, (await Get(new Uri(scene.Base, "fuentes/"))).Status);
        Assert.Equal(404, (await Get(new Uri(scene.Base, "no-existe.html"))).Status);
    }

    [Fact]
    public async Task Un_enlace_dentro_de_la_carpeta_no_lleva_afuera()
    {
        using var scene = new Scene();
        var link = Path.Combine(scene.Folder, "enlace.txt");
        try { File.CreateSymbolicLink(link, scene.Dir["secreto.txt"]); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // Windows sin modo de desarrollador: no deja crear enlaces
        var reply = await Get(new Uri(scene.Base, "enlace.txt"));
        Assert.Equal(404, reply.Status);
        Assert.DoesNotContain("no se ve", reply.Body);
    }

    [Fact]
    public void Una_carpeta_se_registra_una_vez_y_hace_falta_una_ruta_completa()
    {
        using var scene = new Scene();
        Assert.Equal(scene.Base, scene.Server.Register(scene.Folder));
        Assert.Equal(scene.Base, scene.Server.Register(scene.Folder + Path.DirectorySeparatorChar));
        Assert.Equal(new Uri(scene.Base, "pizarra.html"), scene.Server.UrlFor(Path.Combine(scene.Folder, "pizarra.html")));
        Assert.Equal(new Uri(scene.Base, "con%20espacio%23.html"), scene.Server.UrlFor(Path.Combine(scene.Folder, "con espacio#.html")));
        var other = scene.Server.Register(scene.Dir.Path);
        Assert.NotEqual(scene.Base, other);
        Assert.Equal(scene.Base.Port, other.Port);
        Assert.Throws<ArgumentException>(() => scene.Server.Register("vista"));
        Assert.Throws<ArgumentException>(() => scene.Server.Register(""));
    }

    [Fact]
    public async Task Al_apagarlo_deja_de_escuchar()
    {
        var scene = new Scene();
        var url = new Uri(scene.Base, "pizarra.html");
        Assert.Equal(200, (await Get(url)).Status);
        scene.Dispose();
        Assert.False(scene.Server.Running);
        await Assert.ThrowsAnyAsync<SocketException>(async () =>
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, url.Port);
        });
    }

    [Fact]
    public void No_arranca_hasta_que_se_usa_y_el_compartido_se_apaga()
    {
        using var fresh = new CanvasPageServer();
        Assert.False(fresh.Running);
        Assert.Equal(0, fresh.Port);

        using var dir = new TempDir();
        var shared = CanvasPageServer.Shared;
        Assert.Same(shared, CanvasPageServer.Shared);
        shared.Register(dir.Path);
        Assert.True(shared.Running);
        CanvasPageServer.StopShared();
        Assert.False(shared.Running);
        Assert.NotSame(shared, CanvasPageServer.Shared);
        CanvasPageServer.StopShared();
    }

    [Theory]
    [InlineData("a.html", "text/html; charset=utf-8")]
    [InlineData("a.HTM", "text/html; charset=utf-8")]
    [InlineData("a.css", "text/css; charset=utf-8")]
    [InlineData("a.mjs", "text/javascript; charset=utf-8")]
    [InlineData("a.json", "application/json; charset=utf-8")]
    [InlineData("a.svg", "image/svg+xml")]
    [InlineData("a.png", "image/png")]
    [InlineData("a.ttf", "font/ttf")]
    [InlineData("a.wasm", "application/wasm")]
    [InlineData("a.exe", "application/octet-stream")]
    [InlineData("sin-extension", "application/octet-stream")]
    public void El_tipo_de_contenido_sale_de_la_extension(string file, string expected) =>
        Assert.Equal(expected, CanvasPageServer.ContentType(file));
}
