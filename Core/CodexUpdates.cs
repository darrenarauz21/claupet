using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>
/// El Codex que usa la Terminal: su ejecutable, su versión y, si lo puso npm, la carpeta de su paquete y la de npm
/// (prefix) donde está. Sin Package (el de la extensión de VS Code, Homebrew…) lo actualiza quien lo instaló.
/// </summary>
sealed record CodexInstall(string Path, SemVersion? Version, string? Package = null, string? Prefix = null)
{
    public bool FromNpm => Package is not null;

    /// <summary>
    /// Lo que hay detrás de ese ejecutable. npm deja en Windows «prefix\codex.cmd» junto a «prefix\node_modules», y en
    /// los demás «prefix/bin/codex», un enlace a «prefix/lib/node_modules/@openai/codex/bin/codex.js».
    /// </summary>
    public static CodexInstall Read(string path)
    {
        try
        {
            if (System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)) is { } folder)
            {
                var real = File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName;
                var parent = System.IO.Path.GetDirectoryName(folder);
                foreach (var (prefix, modules) in new[] { (folder, "node_modules"), (parent, System.IO.Path.Combine("lib", "node_modules")) })
                {
                    if (prefix is null) continue;
                    var package = System.IO.Path.Combine(prefix, modules, "@openai", "codex");
                    // En Unix, solo si el enlace lleva a ese paquete: puede haber otro Codex en la misma carpeta bin.
                    var own = prefix == folder
                        ? path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                        : real?.StartsWith(package + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal) == true;
                    if (own && PackageVersion(package) is { } version) return new CodexInstall(path, version, package, prefix);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new CodexInstall(path, null);
    }

    /// <summary>La versión del package.json de esa carpeta; null si no está o no se entiende.</summary>
    public static SemVersion? PackageVersion(string package)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(package, "package.json")));
            return SemVersion.Parse(Json.Str(doc.RootElement, "version"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }
}

/// <summary>
/// «Mantener Codex al día» (Ajustes › Sistema, apagado de entrada): una vez al día compara el Codex instalado con el último
/// de npm. Si lo puso npm y no hay ninguna sesión suya abierta, lo actualiza en su misma carpeta; si hay una, espera a que
/// se cierre (en Windows su ejecutable está ocupado y npm lo dejaría a medias). Si viene de otro lado, solo avisa. El de
/// Claude Code es ClaudeCodeUpdates.
/// </summary>
sealed partial class CodexUpdates : IDisposable
{
    public const string LatestUrl = "https://registry.npmjs.org/@openai/codex/latest";
    static readonly TimeSpan InstallLimit = TimeSpan.FromMinutes(10);

    readonly AppSettings _settings;
    readonly Action _save;
    readonly Action<Action> _post;
    readonly string _latestUrl;
    readonly Func<CodexInstall?> _find;
    readonly Func<bool> _inUse;
    readonly Func<CodexInstall, SemVersion, Task<bool>> _install;
    System.Threading.Timer? _timer;
    bool _working;
    /// <summary>La versión que espera a que se cierren las sesiones de Codex, y cuándo se supo de ella.</summary>
    (SemVersion Version, DateTimeOffset At)? _pending;
    /// <summary>Sin conexión, no se vuelve a buscar antes de esta hora.</summary>
    DateTimeOffset _retry;

    /// <summary>post: corre en el hilo de la interfaz. Lo demás, para las pruebas.</summary>
    public CodexUpdates(AppSettings settings, Action save, Action<Action> post, string? latestUrl = null, Func<CodexInstall?>? find = null,
        Func<bool>? inUse = null, Func<CodexInstall, SemVersion, Task<bool>>? install = null)
    {
        _settings = settings;
        _save = save;
        _post = post;
        _latestUrl = latestUrl ?? LatestUrl;
        _find = find ?? (() => CodexDriver.Find() is { } path ? CodexInstall.Read(path) : null);
        _inUse = inUse ?? (() => InUse("codex", IsNpmFile));
        _install = install ?? InstallAsync;
    }

    /// <summary>Hay un Codex en este equipo: sin él, Ajustes no muestra el interruptor.</summary>
    public bool Present { get; private set; }
    /// <summary>En qué va, para Ajustes; vacío, nada que decir.</summary>
    public string Status { get; private set; } = "";

    /// <summary>Cambió lo que se ve (en el hilo de la interfaz).</summary>
    public event Action? Changed;
    /// <summary>Un aviso para la persona: título y detalle (en el hilo de la interfaz).</summary>
    public event Action<string, string>? Notify;

    /// <summary>
    /// Mira si hay Codex y, con watch, cada cinco minutos si toca hacer algo; la primera vez, al minuto de abrir la app.
    /// </summary>
    public void Start(bool watch)
    {
        _ = Task.Run(() =>
        {
            var present = _find() is not null;
            Set(() => Present = present);
        });
        if (watch) _timer ??= new System.Threading.Timer(_ => _post(Tick), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
    }

    void Tick()
    {
        var now = DateTimeOffset.UtcNow;
        if (_settings.KeepCodexUpdated && now >= _retry && (_pending is not null || Updates.Due(_settings.CodexChecked, now))) _ = CheckAsync();
    }

    /// <summary>Busca y, si toca y se puede, actualiza. No hace nada con el ajuste apagado.</summary>
    public async Task CheckAsync(CancellationToken cancel = default)
    {
        if (_working || !_settings.KeepCodexUpdated) return;
        _working = true;
        try
        {
            var codex = await Task.Run(_find, cancel);
            Set(() => Present = codex is not null);
            if (codex is null)
            {
                Done("");
                return;
            }
            var now = DateTimeOffset.UtcNow;
            if (_pending is not { } known || now - known.At >= TimeSpan.FromDays(1))
            {
                if (await LatestAsync(cancel) is not { } found)
                {
                    _retry = now.AddHours(1);
                    Set(() => Status = L.T("No se pudo buscar: revise la conexión"));
                    return;
                }
                known = (found, now);
            }
            var latest = known.Version;
            var installed = codex.Version ?? await AskVersionAsync(codex.Path, cancel);
            if (installed is null)
            {
                Done(L.T("No se pudo saber qué versión de Codex está instalada"));
                return;
            }
            if (installed >= latest)
            {
                Done(L.T("Codex {0} es la versión más nueva", installed));
                return;
            }
            if (!codex.FromNpm)
            {
                Done(L.T("Codex {0} está disponible; el de este equipo es {1}", latest, installed));
                Once(latest, L.T("Codex {0} está disponible", latest), L.T("Este Codex no se instaló con npm: actualícelo donde lo instaló."));
                return;
            }
            if (await Task.Run(_inUse, cancel))
            {
                _pending = known;
                Set(() => Status = L.T("Codex {0} se instala cuando se cierren las sesiones de Codex", latest));
                return;
            }
            // Pudo apagarse mientras se buscaba.
            if (!_settings.KeepCodexUpdated) return;
            Set(() => Status = L.T("Actualizando Codex a la {0}…", latest));
            var ok = await _install(codex, latest);
            if (ok)
            {
                Done(L.T("Codex {0} es la versión más nueva", latest));
                Set(() => Notify?.Invoke(L.T("Codex se actualizó a la {0}", latest), L.T("Las sesiones nuevas ya la usan.")));
            }
            else
            {
                Done(L.T("No se pudo actualizar Codex a la {0}: se intenta otra vez mañana", latest));
                Once(latest, L.T("No se pudo actualizar Codex a la {0}", latest), L.T("Se intenta otra vez mañana. El motivo está en errores.log."));
            }
        }
        catch (OperationCanceledException) { }
        finally { _working = false; }
    }

    /// <summary>Lo de hoy ya está: no se vuelve a mirar hasta mañana.</summary>
    void Done(string status) => Set(() =>
    {
        _pending = null;
        _settings.CodexChecked = DateTimeOffset.UtcNow;
        Status = status;
        _save();
    });

    /// <summary>Un aviso que de cada versión sale una sola vez.</summary>
    void Once(SemVersion version, string title, string detail) => Set(() =>
    {
        if (_settings.CodexNotified == version.ToString()) return;
        _settings.CodexNotified = version.ToString();
        _save();
        Notify?.Invoke(title, detail);
    });

    /// <summary>La última versión publicada en npm; null sin conexión o si es una de prueba.</summary>
    async Task<SemVersion?> LatestAsync(CancellationToken cancel)
    {
        try
        {
            using var http = SystemProxy.Client(TimeSpan.FromSeconds(20));
            using var doc = JsonDocument.Parse(await http.GetStringAsync(_latestUrl, cancel));
            return doc.RootElement.ValueKind == JsonValueKind.Object && SemVersion.Parse(Json.Str(doc.RootElement, "version")) is { Pre: "" } version ? version : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException)
        {
            cancel.ThrowIfCancellationRequested();
            ErrorLog.Write(ex);
            return null;
        }
    }

    /// <summary>«codex --version» («codex-cli 0.179.0»), para el que no puso npm.</summary>
    static async Task<SemVersion?> AskVersionAsync(string path, CancellationToken cancel) =>
        await ProcessRun.RunAsync(path, ["--version"], TimeSpan.FromSeconds(15), cancel) is { Ok: true } result ? ReadVersion(result.Output) : null;

    internal static SemVersion? ReadVersion(string output) => SemVersion.Parse(VersionText().Match(output).Value);

    [GeneratedRegex(@"\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?")]
    private static partial Regex VersionText();

    /// <summary>
    /// Hay un programa con ese nombre abierto desde el paquete de npm (own), en Claupet o en otra terminal. El Codex de VS
    /// Code es otro archivo y no estorba. Si de un proceso no se puede saber su archivo, cuenta como abierto.
    /// </summary>
    internal static bool InUse(string name, Func<string, bool> own)
    {
        var busy = false;
        foreach (var process in Process.GetProcessesByName(name))
            using (process)
            {
                try
                {
                    if (process.HasExited) continue;
                    busy |= process.MainModule?.FileName is not { } file || own(file);
                }
                catch (InvalidOperationException) { } // se cerró mientras se miraba
                catch (Exception ex) when (ex is Win32Exception or NotSupportedException) { busy = true; }
            }
        return busy;
    }

    /// <summary>
    /// Es de un paquete de Codex de npm (el suyo o el de su sistema, «codex-win32-x64»). No se compara con la carpeta entera:
    /// Windows puede dar la misma ruta en su forma corta («C:\Users\NOMBRE~1»).
    /// </summary>
    internal static bool IsNpmFile(string file) =>
        file.Replace('\\', '/').Contains("/node_modules/@openai/codex", StringComparison.OrdinalIgnoreCase);

    /// <summary>Lo instala npm, en la carpeta donde ya estaba, y se comprueba que haya quedado esa versión.</summary>
    static async Task<bool> InstallAsync(CodexInstall codex, SemVersion version)
    {
        var (program, args, environment) = InstallCommand(codex, version);
        var result = await ProcessRun.RunAsync(program, args, InstallLimit, environment: environment);
        if (result is { Ok: true } && CodexInstall.PackageVersion(codex.Package!) is { } now && now >= version) return true;
        var why = result is null ? "npm no está" : result.TimedOut ? "npm tardó demasiado" : result.Error.Trim();
        ErrorLog.Write(new IOException($"npm install @openai/codex@{version}: {why}"));
        return false;
    }

    /// <summary>
    /// El comando de npm. La carpeta va en una variable y no en la línea: en Windows npm es un .cmd y pasa por cmd.exe, que
    /// leería los «&amp;» o espacios de la ruta. Por lo mismo npm se busca en el PATH, y nunca en la carpeta actual.
    /// </summary>
    internal static (string Program, string[] Args, Dictionary<string, string> Environment) InstallCommand(CodexInstall codex, SemVersion version)
    {
        var environment = SystemProxy.Variables();
        environment["npm_config_prefix"] = codex.Prefix!;
        string[] npm = ["install", "-g", $"@openai/codex@{version}", "--no-fund", "--no-audit"];
        if (!OperatingSystem.IsWindows()) return ("npm", npm, environment);
        environment["NoDefaultCurrentDirectoryInExePath"] = "1";
        return (Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe", ["/d", "/c", "npm", .. npm], environment);
    }

    void Set(Action change) => _post(() =>
    {
        change();
        Changed?.Invoke();
    });

    public void Dispose() => _timer?.Dispose();
}
