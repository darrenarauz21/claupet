using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// Si la persona apagó las actualizaciones de Claude Code. Off: las automáticas (se pregunta antes de actualizar); Blocked:
/// todas, también «claude update» (entonces no se busca ni se ofrece nada).
/// </summary>
sealed record ClaudeUpdateChoice(string Channel = "latest", bool Off = false, bool Blocked = false)
{
    /// <summary>Lo que dicen el settings.json de la carpeta, el .claude.json y las variables del equipo (variable: leer una).</summary>
    public static ClaudeUpdateChoice Read(string settingsFile, string profileFile, Func<string, string?> variable)
    {
        using var settings = Open(settingsFile);
        using var profile = Open(profileFile);
        JsonElement? env = settings is not null && settings.RootElement.TryGetProperty("env", out var e) && e.ValueKind == JsonValueKind.Object ? e : null;
        bool On(string name) => IsOn(variable(name)) || env is { } own && own.TryGetProperty(name, out var value) && IsOn(value.ToString());
        // «autoUpdates: false» es la forma vieja de apagarlas. Con autoUpdatesProtectedForNative no lo eligió la persona: lo
        // puso el instalador nativo, para que no la actualice también npm.
        var old = profile is not null && Is(profile.RootElement, "autoUpdates", JsonValueKind.False) && !Is(profile.RootElement, "autoUpdatesProtectedForNative", JsonValueKind.True);
        return new ClaudeUpdateChoice(
            settings is not null && Json.Str(settings.RootElement, "autoUpdatesChannel") is "stable" ? "stable" : "latest",
            old || On("DISABLE_AUTOUPDATER"), On("DISABLE_UPDATES"));
    }

    static bool Is(JsonElement root, string name, JsonValueKind kind) => root.TryGetProperty(name, out var value) && value.ValueKind == kind;

    static bool IsOn(string? value) => value?.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";

    static JsonDocument? Open(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var doc = JsonDocument.Parse(SharedFile.ReadAllText(path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc;
            doc.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }
}

/// <summary>
/// «Mantener Claude Code al día» (Ajustes › Sistema, encendido de entrada). Al abrir la app, y una vez al día, compara el
/// Claude Code instalado con el último de su canal y, si hay uno más nuevo, corre «claude update»: las sesiones abiertas
/// siguen con la versión que tienen y las nuevas usan la nueva. Las que abre Claupet no se actualizan solas, y sin esto los
/// modelos nuevos no salían en los menús. Si la persona apagó las actualizaciones de Claude Code, solo avisa y la fila de
/// Ajustes trae el botón.
/// </summary>
sealed class ClaudeCodeUpdates : IDisposable
{
    /// <summary>La última versión de cada canal ({"stable": …, "latest": …}).</summary>
    public const string ChannelsUrl = "https://registry.npmjs.org/-/package/@anthropic-ai/claude-code/dist-tags";
    static readonly TimeSpan UpdateLimit = TimeSpan.FromMinutes(10);

    readonly AppSettings _settings;
    readonly Action _save;
    readonly Action<Action> _post;
    readonly string _channelsUrl;
    readonly Func<string?> _find;
    readonly Func<string, CancellationToken, Task<SemVersion?>> _version;
    readonly Func<ClaudeUpdateChoice> _choice;
    readonly Func<string, bool> _busy;
    readonly Func<string, Task<bool>> _update;
    readonly Func<string, Task> _models;
    System.Threading.Timer? _timer;
    bool _working, _opened, _waiting;
    /// <summary>Sin conexión, no se vuelve a buscar antes de esta hora.</summary>
    DateTimeOffset _retry;

    /// <summary>post: corre en el hilo de la interfaz. Lo demás, para las pruebas.</summary>
    public ClaudeCodeUpdates(AppSettings settings, Action save, Action<Action> post, string? channelsUrl = null, Func<string?>? find = null,
        Func<string, CancellationToken, Task<SemVersion?>>? version = null, Func<ClaudeUpdateChoice>? choice = null, Func<string, bool>? busy = null,
        Func<string, Task<bool>>? update = null, Func<string, Task>? models = null)
    {
        _settings = settings;
        _save = save;
        _post = post;
        _channelsUrl = channelsUrl ?? ChannelsUrl;
        _find = find ?? Assistant.FindClaude;
        _version = version ?? VersionAsync;
        _choice = choice ?? (() => ClaudeUpdateChoice.Read(Path.Combine(Account.DefaultDir, "settings.json"), Path.Combine(Account.Home, ".claude.json"), Environment.GetEnvironmentVariable));
        _busy = busy ?? Busy;
        _update = update ?? UpdateAsync;
        _models = models ?? RefreshModelsAsync;
    }

    /// <summary>Hay un Claude Code en este equipo: sin él, Ajustes no muestra el interruptor.</summary>
    public bool Present { get; private set; }
    /// <summary>En qué va, para Ajustes; vacío, nada que decir.</summary>
    public string Status { get; private set; } = "";
    /// <summary>Hay una versión nueva que espera a que la persona la pida (el botón de Ajustes).</summary>
    public bool Offered { get; private set; }

    /// <summary>Cambió lo que se ve (en el hilo de la interfaz).</summary>
    public event Action? Changed;
    /// <summary>Un aviso para la persona: título y detalle (en el hilo de la interfaz).</summary>
    public event Action<string, string>? Notify;

    /// <summary>Mira si hay Claude Code y, con watch, cada cinco minutos si toca hacer algo; la primera vez, al minuto de abrir la app.</summary>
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
        if (!_settings.KeepClaudeUpdated || now < _retry || _opened && !_waiting && !Updates.Due(_settings.ClaudeChecked, now)) return;
        _opened = true;
        _ = CheckAsync();
    }

    /// <summary>
    /// Busca y, si hay una más nueva, actualiza. asked: lo pidió la persona con el botón, así que vale aunque tenga apagadas
    /// las actualizaciones de Claude Code. No hace nada con el ajuste apagado.
    /// </summary>
    public async Task CheckAsync(bool asked = false, CancellationToken cancel = default)
    {
        if (_working || !_settings.KeepClaudeUpdated) return;
        _working = true;
        try
        {
            var claude = await Task.Run(_find, cancel);
            Set(() => Present = claude is not null);
            var choice = await Task.Run(_choice, cancel);
            if (claude is null || choice.Blocked)
            {
                Done("");
                return;
            }
            if (await LatestAsync(choice.Channel, cancel) is not { } latest)
            {
                _retry = DateTimeOffset.UtcNow.AddHours(1);
                Set(() => Status = L.T("No se pudo buscar: revise la conexión"));
                return;
            }
            if (await _version(claude, cancel) is not { } installed)
            {
                Done(L.T("No se pudo saber qué versión de Claude Code está instalada"));
                return;
            }
            if (installed >= latest)
            {
                Done(L.T("Claude Code {0} es la versión más nueva", installed));
                return;
            }
            if (choice.Off && !asked)
            {
                Done(L.T("Claude Code {0} está disponible; el de este equipo es {1}", latest, installed), offered: true);
                Once(latest, L.T("Claude Code {0} está disponible", latest), L.T("Sus actualizaciones automáticas están apagadas: actualícelo desde Ajustes › General."));
                return;
            }
            if (await Task.Run(() => _busy(claude), cancel))
            {
                _waiting = true;
                Set(() => (Status, Offered) = (L.T("Claude Code {0} se instala cuando se cierren sus sesiones", latest), false));
                return;
            }
            // Pudo apagarse mientras se buscaba.
            if (!_settings.KeepClaudeUpdated) return;
            Set(() => (Status, Offered) = (L.T("Actualizando Claude Code a la {0}…", latest), false));
            var ok = await _update(claude);
            // Manda lo que quedó instalado, no lo que dijo el comando.
            var now = await _version(claude, cancel);
            if (now > installed)
            {
                try { await _models(claude); }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { ErrorLog.Write(ex); }
                Done(L.T("Claude Code se actualizó a la {0}", now));
                Set(() => Notify?.Invoke(L.T("Claude Code se actualizó a la {0}", now), L.T("Las sesiones nuevas ya la usan.")));
            }
            else
            {
                if (ok) ErrorLog.Write(new IOException($"claude update: sigue en la {installed} (la última es la {latest})"));
                Done(L.T("No se pudo actualizar Claude Code a la {0}: se intenta otra vez mañana", latest), offered: choice.Off);
                var (title, detail) = (L.T("No se pudo actualizar Claude Code a la {0}", latest), L.T("Se intenta otra vez mañana. El motivo está en errores.log."));
                if (asked) Set(() => Notify?.Invoke(title, detail));
                else Once(latest, title, detail);
            }
        }
        catch (OperationCanceledException) { }
        finally { _working = false; }
    }

    /// <summary>Lo de hoy ya está: no se vuelve a mirar hasta mañana.</summary>
    void Done(string status, bool offered = false)
    {
        _waiting = false;
        Set(() =>
        {
            _settings.ClaudeChecked = DateTimeOffset.UtcNow;
            (Status, Offered) = (status, offered);
            _save();
        });
    }

    /// <summary>Un aviso que de cada versión sale una sola vez.</summary>
    void Once(SemVersion version, string title, string detail) => Set(() =>
    {
        if (_settings.ClaudeNotified == version.ToString()) return;
        _settings.ClaudeNotified = version.ToString();
        _save();
        Notify?.Invoke(title, detail);
    });

    /// <summary>La última versión de ese canal; null sin conexión o si es una de prueba.</summary>
    async Task<SemVersion?> LatestAsync(string channel, CancellationToken cancel)
    {
        try
        {
            using var http = SystemProxy.Client(TimeSpan.FromSeconds(20));
            using var doc = JsonDocument.Parse(await http.GetStringAsync(_channelsUrl, cancel));
            return doc.RootElement.ValueKind == JsonValueKind.Object && SemVersion.Parse(Json.Str(doc.RootElement, channel)) is { Pre: "" } version ? version : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException)
        {
            cancel.ThrowIfCancellationRequested();
            ErrorLog.Write(ex);
            return null;
        }
    }

    /// <summary>«claude --version» («2.1.358 (Claude Code)»).</summary>
    static async Task<SemVersion?> VersionAsync(string claude, CancellationToken cancel) =>
        await RunAsync(claude, ["--version"], TimeSpan.FromSeconds(30), cancel) is { Ok: true } result ? CodexUpdates.ReadVersion(result.Output) : null;

    /// <summary>«claude update»: él sabe cómo se instaló (nativo, npm u otro) y lo hace en su lugar.</summary>
    static async Task<bool> UpdateAsync(string claude)
    {
        var result = await RunAsync(claude, ["update"], UpdateLimit);
        if (result is { Ok: true }) return true;
        var why = result is null ? "no abrió" : result.TimedOut ? "tardó demasiado" : (result.Error + " " + result.Output).Trim();
        ErrorLog.Write(new IOException("claude update: " + why));
        return false;
    }

    /// <summary>Un comando corto de claude, con el entorno de siempre (la cuenta, el proxy, nada heredado de otra sesión).</summary>
    static Task<ProcessRun.Result?> RunAsync(string claude, string[] args, TimeSpan limit, CancellationToken cancel = default) =>
        ProcessRun.RunAsync(Assistant.ClaudeStart(claude, null, args), "", limit, cancel);

    /// <summary>
    /// Los modelos que ofrece la versión nueva, sin esperar a que se abra una sesión: se le pide lo que da al empezar una
    /// (initialize) y se cierra. No se manda ningún mensaje, así que no gasta nada de la cuenta.
    /// </summary>
    static async Task RefreshModelsAsync(string claude)
    {
        var start = Assistant.ClaudeStart(claude, null, ["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose"]);
        if (await ProcessRun.RunAsync(start, AgentProtocol.Initialize("1") + "\n", TimeSpan.FromSeconds(60)) is { } result)
            ClaudeModels.Learn(ModelsIn(result.Output));
    }

    /// <summary>La lista de modelos que hay en lo que respondió Claude Code; vacía si no vino.</summary>
    internal static IReadOnlyList<ClaudeModel> ModelsIn(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            try
            {
                if (line.Contains("control_response", StringComparison.Ordinal)
                    && JsonNode.Parse(line)?["response"]?["response"]?["models"] is JsonArray models)
                {
                    using var doc = JsonDocument.Parse(models.ToJsonString());
                    return ClaudeModels.Parse(doc.RootElement);
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
        }
        return [];
    }

    /// <summary>
    /// Hay que esperar a que se cierren sus sesiones: solo con el de npm en Windows, donde el ejecutable abierto está
    /// ocupado y npm lo dejaría a medias. El nativo guarda cada versión aparte.
    /// </summary>
    static bool Busy(string claude) => claude.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) && CodexUpdates.InUse("claude", IsNpmFile);

    internal static bool IsNpmFile(string file) =>
        file.Replace('\\', '/').Contains("/node_modules/@anthropic-ai/claude-code", StringComparison.OrdinalIgnoreCase);

    void Set(Action change) => _post(() =>
    {
        change();
        Changed?.Invoke();
    });

    public void Dispose() => _timer?.Dispose();
}
