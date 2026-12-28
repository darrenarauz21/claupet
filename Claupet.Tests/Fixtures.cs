using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>La API del anfitrión de mentira: anota lo que le piden.</summary>
sealed class FakeHostApi : IExtensionHostApi
{
    public List<string> Said { get; } = new();
    public List<(string Title, string Text)> Notices { get; } = new();
    public string? Clipboard { get; set; } = "copiado";

    public Task PetAnimateAsync(string extensionId, string move, int? ms) => Task.CompletedTask;
    public Task PetSayAsync(string extensionId, string text) { lock (Said) Said.Add(text); return Task.CompletedTask; }
    public Task NoticeAsync(string extensionId, string title, string text) { lock (Notices) Notices.Add((title, text)); return Task.CompletedTask; }
    public Task IslandCardAsync(string extensionId, string title, string text) => Task.CompletedTask;
    public Task SpeakAsync(string extensionId, string text, string? voice, CancellationToken cancel) => Task.CompletedTask;
    public Task<string> AskClaudeAsync(string extensionId, string prompt, string? model, CancellationToken cancel) => Task.FromResult("respuesta de Claude");
    public JsonNode Sessions() => new JsonArray();
    public Task<string?> ClipboardReadAsync() => Task.FromResult(Clipboard);
    public Task ClipboardWriteAsync(string text) { Clipboard = text; return Task.CompletedTask; }
    public IDisposable SubscribeAudio(string extensionId, string source, Action<short[]> chunk)
    {
        foreach (var piece in Audio) chunk(piece);
        return new Unsubscribe();
    }

    /// <summary>Lo que «oye» el micrófono al suscribirse, en trozos de 100 ms (de entrada, uno en silencio).</summary>
    public List<short[]> Audio { get; } = [new short[1600]];

    /// <summary>Lo dicho con la voz, con su idioma.</summary>
    public List<(string Text, string Language)> Spoken { get; } = new();

    /// <summary>Lo que tarda en decir algo o en sonar un audio (0: enseguida), para probar voice/stop y audio/stop.</summary>
    public int SpeakMs { get; set; }

    public async Task SpeakAsync(string extensionId, string text, string? voice, string language, CancellationToken cancel)
    {
        lock (Spoken) Spoken.Add((text, language));
        if (SpeakMs > 0) await Task.Delay(SpeakMs, cancel);
    }

    /// <summary>Lo que sonó con audio/play: cuántas muestras y a qué frecuencia.</summary>
    public List<(int Samples, int Rate)> Played { get; } = new();

    public async Task PlayAsync(string extensionId, float[] samples, int rate, CancellationToken cancel)
    {
        lock (Played) Played.Add((samples.Length, rate));
        if (SpeakMs > 0) await Task.Delay(SpeakMs, cancel);
    }

    public HostVoices Voices() => new([("F1", "Femenina"), ("M1", "Masculina")], "F1", Synthesize: true, Listen: false);

    /// <summary>Las tarjetas de island/choose e island/ask que se mostraron (título y opciones).</summary>
    public List<(string Title, IReadOnlyList<(string Id, string Label)> Options, string Primary)> Choices { get; } = new();

    /// <summary>Lo que «elige» la persona (null: la descarta); sin ponerlo, espera hasta que la cancelen.</summary>
    public Func<IReadOnlyList<(string Id, string Label)>, string?>? Choose { get; set; }

    public async Task<string?> ChooseAsync(string extensionId, string title, string text, IReadOnlyList<(string Id, string Label)> options,
        string primary, CancellationToken cancel)
    {
        lock (Choices) Choices.Add((title, options, primary));
        if (Choose is { } choose) return choose(options);
        await Task.Delay(Timeout.Infinite, cancel);
        return null;
    }

    /// <summary>Lo que «escribe» la persona en island/ask (null: la descarta).</summary>
    public string? Typed { get; set; } = "lo escrito";

    /// <summary>El campo del último island/ask.</summary>
    public AskField? AskedField { get; private set; }

    public Task<string?> AskTextAsync(string extensionId, string title, string text, AskField field, CancellationToken cancel)
    {
        AskedField = field;
        return Task.FromResult(Typed);
    }

    /// <summary>Lo que «elige» la persona en files/pick, y los filtros con que se abrió el diálogo.</summary>
    public List<string> Picked { get; } = new();
    public List<FileFilter> Filters { get; } = new();

    public Task<IReadOnlyList<string>> PickFilesAsync(string extensionId, string title, IReadOnlyList<FileFilter> filters, bool multiple, CancellationToken cancel)
    {
        lock (Filters) Filters.AddRange(filters);
        return Task.FromResult<IReadOnlyList<string>>(Picked.ToList());
    }

    public Task<HostAnswer> AskAssistantAsync(string extensionId, string prompt, CancellationToken cancel) =>
        Task.FromResult(new HostAnswer($"respuesta a «{prompt}»", "local", "Gemma", null));

    public Task<string> TranscribeAsync(string extensionId, short[] pcm, string language, CancellationToken cancel) =>
        Task.FromResult($"oído en {language} ({pcm.Length} muestras)");

    public Task<(float[] Samples, int Rate)> SynthesizeAsync(string extensionId, string text, string? voice, string language, CancellationToken cancel) =>
        Task.FromResult((Enumerable.Repeat(0.5f, 4410).ToArray(), 44100));

    sealed class Unsubscribe : IDisposable { public void Dispose() { } }
}

/// <summary>Las claves de las extensiones en memoria (se pierden al cerrar): para las pruebas, sin DPAPI.</summary>
sealed class MemorySecretStore : ISecretStore
{
    readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string), string> _values = new();
    public string? Get(string extensionId, string key) => _values.TryGetValue((extensionId, key), out var v) ? v : null;
    public void Set(string extensionId, string key, string? value)
    {
        if (value is null) _values.TryRemove((extensionId, key), out _);
        else _values[(extensionId, key)] = value;
    }
    public void Remove(string extensionId)
    {
        foreach (var k in _values.Keys.Where(k => k.Item1 == extensionId)) _values.TryRemove(k, out _);
    }
}

/// <summary>Un administrador de extensiones sobre una carpeta temporal, con sus ajustes en memoria.</summary>
sealed class ManagerFixture : IAsyncDisposable
{
    public TempDir Dir { get; } = new();
    public AppSettings Settings { get; } = new();
    public FakeHostApi Api { get; } = new();
    public MemorySecretStore Secrets { get; } = new();
    public ExtensionManager Manager { get; }

    /// <summary>officialKeys: las claves oficiales de la prueba (para el catálogo); sin ellas, ninguna.</summary>
    public ManagerFixture(IReadOnlyList<string>? officialKeys = null)
    {
        var store = new ExtensionStore(Dir["extensiones"], new TrustStore(Dir["extensiones/confianza.json"], officialKeys ?? []));
        Manager = new ExtensionManager(store, () => Settings, change => change(Settings), Secrets)
        {
            HostApi = Api,
            InitializeTimeout = Espera.Tope,
            NativeHostCommand = (dll, single) => (Path.Combine(AppContext.BaseDirectory, "Claupet.exe"),
                single ? [NativeExtensionHost.Flag, dll, NativeExtensionHost.SingleFlag] : [NativeExtensionHost.Flag, dll]),
        };
    }

    /// <summary>Arma, firma (o no) e instala un paquete con ese manifiesto y esos archivos; ocupa las ranuras dadas.</summary>
    public async Task<InstalledExtension> InstallAsync(string manifest, IEnumerable<(string Path, byte[] Data)> files, params string[] slots)
    {
        var folder = Path.Combine(Dir.Path, "fuente-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "manifest.json"), manifest);
        foreach (var (path, data) in files)
        {
            var file = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, data);
        }
        var zip = TestKit.Package(Dir, folder);
        var review = Manager.Store.Prepare(zip);
        return await Manager.InstallAsync(review, slots);
    }

    public async ValueTask DisposeAsync()
    {
        await Manager.DisposeAsync();
        Dir.Dispose();
    }
}

static class Repo
{
    /// <summary>La raíz del repositorio (donde está docs/extensiones), subiendo desde la salida de las pruebas.</summary>
    public static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "docs", "extensiones"))) dir = dir.Parent;
            return dir?.FullName ?? throw new DirectoryNotFoundException("docs/extensiones");
        }
    }

    public static byte[] File(string relative) => System.IO.File.ReadAllBytes(Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>La DLL de ejemplo para esta arquitectura.</summary>
    public static byte[] EcoDll() => CompileEco(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
        == System.Runtime.InteropServices.Architecture.Arm64 ? "aarch64-windows-gnu" : "x86_64-windows-gnu");

    /// <summary>Una de 32 bits, para probar que se rechaza con un motivo claro.</summary>
    public static byte[] EcoDll32() => CompileEco("x86-windows-gnu");

    /// <summary>
    /// Compila docs/extensiones/ejemplos/c/eco.c con Zig (pip install ziglang, en el Python que diga
    /// CLAUPET_ZIG_PYTHON o en el entorno conda claupet-tools, de Miniconda o de Anaconda). Sin Zig, la prueba falla diciendo
    /// cómo instalarlo.
    /// </summary>
    static byte[] CompileEco(string target)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var conda = new[] { "miniconda3", "anaconda3" }.Select(root => Path.Combine(home, root, "envs", "claupet-tools", "python.exe")).ToArray();
        var python = Environment.GetEnvironmentVariable("CLAUPET_ZIG_PYTHON") ?? conda.FirstOrDefault(System.IO.File.Exists) ?? conda[0];
        Assert.True(System.IO.File.Exists(python), $"Hace falta Zig para compilar la DLL de prueba: pip install ziglang y CLAUPET_ZIG_PYTHON=<python> (no está {python}).");
        var output = Path.Combine(Path.GetTempPath(), "claupet-pruebas", $"eco-{target}-{Guid.NewGuid():N}.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var start = new ProcessStartInfo(python) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in new[] { "-m", "ziglang", "cc", "-shared", "-O2", "-target", target, "-o", output, Path.Combine(Root, "docs", "extensiones", "ejemplos", "c", "eco.c") })
            start.ArgumentList.Add(a);
        using var zig = Process.Start(start)!;
        var errors = zig.StandardError.ReadToEnd();
        zig.WaitForExit();
        Assert.True(zig.ExitCode == 0, errors);
        return System.IO.File.ReadAllBytes(output);
    }
}

/// <summary>Un servidor HTTP mínimo de mentira (como los de OpenAI) para probar los adaptadores.</summary>
sealed class FakeHttpServer : IDisposable
{
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly Func<string, string, Dictionary<string, string>, byte[], (int Status, string Type, byte[] Body)> _handler;
    public List<(string Path, Dictionary<string, string> Headers, byte[] Body)> Requests { get; } = new();

    public FakeHttpServer(Func<string, string, Dictionary<string, string>, byte[], (int, string, byte[])> handler)
    {
        _handler = handler;
        _listener.Start();
        _ = Task.Run(LoopAsync);
    }

    public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    async Task LoopAsync()
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(); } catch (Exception) { return; }
            _ = Task.Run(async () =>
            {
                using (client)
                {
                    var stream = client.GetStream();
                    var head = new List<byte>();
                    var one = new byte[1];
                    while (!(head.Count >= 4 && head[^4] == '\r' && head[^3] == '\n' && head[^2] == '\r' && head[^1] == '\n'))
                    {
                        if (await stream.ReadAsync(one) == 0) return;
                        head.Add(one[0]);
                    }
                    var lines = Encoding.ASCII.GetString(head.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                    var parts = lines[0].Split(' ');
                    var headers = lines.Skip(1).Select(l => l.Split(':', 2)).ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
                    var length = headers.TryGetValue("Content-Length", out var l) ? int.Parse(l) : 0;
                    var body = new byte[length];
                    var have = 0;
                    while (have < length) have += await stream.ReadAsync(body.AsMemory(have));
                    lock (Requests) Requests.Add((parts[1], headers, body));
                    var (status, type, reply) = _handler(parts[0], parts[1], headers, body);
                    var response = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} X\r\nContent-Type: {type}\r\nContent-Length: {reply.Length}\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(response);
                    await stream.WriteAsync(reply);
                }
            });
        }
    }

    public void Dispose() => _listener.Stop();
}
