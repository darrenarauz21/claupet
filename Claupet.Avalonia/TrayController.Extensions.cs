using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;

namespace Claupet;

/// <summary>
/// Las extensiones en la app Avalonia, como en la de WinForms (TrayApp.Extensions.cs): el gestor, lo que Claupet les
/// ofrece (IExtensionHostApi), los eventos que escuchan las habilidades, los comandos «/…» del chat y la API local. Se
/// ven y se manejan en Claupet Console (Ajustes › Extensiones, ExtensionsPanel). Por ahora, solo en Windows (las claves
/// van cifradas con DPAPI).
/// </summary>
sealed partial class TrayController : IExtensionsHost
{
    static bool HasExtensions => OperatingSystem.IsWindows();

    /// <summary>
    /// Una copia de prueba (--preview) muestra las extensiones pero no limpia su carpeta ni arranca las que escuchan ni la
    /// API local: las corre la app de siempre, y así no corren dos veces.
    /// </summary>
    static bool RunsExtensions => !Program.Args.Contains("--preview");

    ExtensionManager? _extensions;
    PetSheet? _pet;
    LocalApiServer? _localApi;
    readonly SharedAudio _audio = new();
    string? _localApiError;
    readonly Dictionary<string, (SessionState State, string? Action)> _seenSessions = new();

    public ExtensionManager Extensions => _extensions!;

    void SetupExtensions()
    {
        if (!OperatingSystem.IsWindows()) return;
        var store = new ExtensionStore();
        try { if (RunsExtensions) store.CleanStaging(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
        var extensions = _extensions = new ExtensionManager(store, () => _settings, change => OnUi(() =>
        {
            change(_settings);
            SettingsStore.Save(_settings);
        }), new DpapiSecretStore(DpapiSecretStore.DefaultPath)) { HostApi = new HostApi(this) };
        extensions.Changed += () => Dispatcher.UIThread.Post(OnExtensionsChanged);
        extensions.Disabled += (name, reason) => Dispatcher.UIThread.Post(() => ShowExtensionNotice(name, L.T("Se apagó: {0}", reason)));
        // Ajustes › Extensiones de Claupet Console las muestra y las maneja.
        ConsoleHost.UseExtensions(this);

        // Las ranuras exclusivas: si una extensión ocupa la del asistente, el integrado no corre. Las de voz se reparten por
        // idioma (VoiceRouting): la extensión en los que dice o entiende, lo integrado en los demás.
        Assistant.External = () => ExtensionProviders.Assistant(extensions);
        VoiceInput.External = language => ExtensionProviders.SpeechToText(extensions, language);
        ReadAloud.External = language => ExtensionProviders.TextToSpeech(extensions, language);
        HostVoice.Extra = extensions.SpokenLanguages;
        ReadAloud.PackVoice = (voice, cancel) => extensions.VoiceFileAsync(voice, cancel);
        Sounds.PackFile = (pack, name) => extensions.SoundFile(pack, name);
        // Los servidores MCP de las extensiones se suman al del canvas en cada agente que se abre.
        ExtensionMcp.Source = extensions.McpServers;
        _quick.Added += turn => _ = BroadcastAsync("chat", new JsonObject { ["from"] = turn.FromPerson ? "person" : "claupet", ["text"] = turn.Text });
    }

    /// <summary>Alguna habilidad escucha las sesiones: se leen aunque no haya nada a la vista.</summary>
    bool ExtensionsWatchSessions =>
        _extensions?.Skills.Any(s => s.Manifest.Events.Contains("session") || s.Manifest.Events.Contains("toolUse")) == true;

    /// <summary>Al abrir la app: verifica los paquetes de datos, la API local y las habilidades que escuchan eventos.</summary>
    async Task StartExtensionsAsync()
    {
        if (_extensions is not { } extensions) return;
        try
        {
            await extensions.VerifyPacksAsync();
            if (_settings.CustomPet is not null) await LoadPetAsync();
            if (!RunsExtensions) return;
            UpdateLocalApi();
            await extensions.StartListenersAsync();
        }
        catch (Exception ex) { ErrorLog.Write(ex); }
    }

    /// <summary>En el hilo de la interfaz, esperando a que termine (el gestor cambia los ajustes desde otros hilos).</summary>
    static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Invoke(action);
    }

    static Task<T> OnUiAsync<T>(Func<T> work) => Dispatcher.UIThread.InvokeAsync(work).GetTask();

    void OnExtensionsChanged()
    {
        PushSettings();
        if (_extensions is not { } extensions) return;
        _ = extensions.VerifyPacksAsync();
        // La mascota de un paquete que se apagó o se quitó: vuelve la de siempre.
        var petId = _settings.CustomPet is { } id && extensions.Pets().Any(p => p.Id == id) ? id : null;
        if (petId is null && _pet is not null)
        {
            _pet = null;
            UpdateMascotWindow();
        }
        else if (petId is not null && _pet is null) _ = LoadPetAsync();
        UpdateVoice();
    }

    async Task LoadPetAsync()
    {
        if (_extensions is not { } extensions) return;
        var pet = _settings.CustomPet is { } id ? await extensions.PetAsync(id) : null;
        if (pet is null && _settings.CustomPet is not null && !extensions.Pets().Any(p => p.Id == _settings.CustomPet)) _settings.CustomPet = null;
        _pet = pet;
        UpdateMascotWindow();
        PushSettings();
    }

    /// <summary>Las mascotas de la app y, detrás, las de los paquetes instalados.</summary>
    IEnumerable<(string Id, string Label)> MascotChoices() => _extensions is { } extensions
        ? Mascots.Choices.Concat(extensions.Pets().Select(p => (ExtensionManager.PackPrefix + p.Id, p.Label)))
        : Mascots.Choices;

    string MascotChoice => _settings.CustomPet is { } pet ? ExtensionManager.PackPrefix + pet : Mascots.ChoiceOf(_settings);

    /// <summary>Lo elegido en «Mascota»: la de un paquete (sale al escritorio) o una de la app, que quita la del paquete.</summary>
    void PickMascot(string choice)
    {
        if (choice.StartsWith(ExtensionManager.PackPrefix, StringComparison.Ordinal))
        {
            _settings.CustomPet = choice[ExtensionManager.PackPrefix.Length..];
            _settings.DesktopMascot = true;
            SettingsStore.Save(_settings);
            _ = LoadPetAsync();
            return;
        }
        if (_settings.CustomPet is not null)
        {
            _settings.CustomPet = null;
            _pet = null;
        }
        SetMascot(choice);
    }

    /// <summary>
    /// La extensión que hace lo de esa ranura en el idioma de la app: la voz y el micrófono se reparten por idioma
    /// (VoiceRouting); el asistente, la que ocupa la ranura. null: el integrado.
    /// </summary>
    InstalledExtension? Handling(string slot) => slot switch
    {
        ExtensionSlots.TextToSpeech => _extensions?.SpeakerFor(L.Language),
        ExtensionSlots.SpeechToText => _extensions?.ListenerFor(L.Language),
        _ => _extensions?.ProviderFor(slot),
    };

    /// <summary>La extensión que hace lo de esa ranura en el idioma de la app, dicha para Ajustes; null: el integrado.</summary>
    string? ExternalLabel(string slot) => Handling(slot) is { } ext ? L.T("{0} (extensión)", ext.Manifest.Name.Text) : null;

    /// <summary>Si una extensión lo hace en el idioma de la app, abre su página en Claupet Console (lo suyo se elige allí) y devuelve true.</summary>
    bool ExternalIn(string slot)
    {
        if (Handling(slot) is not { } ext) return false;
        _ = OpenConsoleAsync(ExtensionsPanel.DetailPage(ext.Id));
        return true;
    }

    /// <summary>Los estilos de sonido de la app y, detrás, los de los paquetes.</summary>
    IEnumerable<(string Id, string Label)> SoundPackChoices() => Sounds.Packs.Concat(_extensions?.SoundPacks() ?? []);

    /// <summary>El resumen de Ajustes › Extensiones.</summary>
    string ExtensionsSummary() => _extensions is not { } extensions ? ""
        : extensions.Installed.Count == 0 ? L.T("Ninguna")
        : L.T("{0} de {1} encendidas", extensions.Installed.Count(e => extensions.IsEnabled(e.Id)), extensions.Installed.Count);

    /// <summary>Un aviso con el nombre de la extensión: así nadie se hace pasar por Claupet o por Claude Code.</summary>
    void ShowExtensionNotice(string extension, string text, string? title = null)
    {
        var notice = new Notice(NoticeKind.Extension, title ?? extension, text, title is null ? "" : L.T("De la extensión «{0}»", extension));
        _toasts.Show(notice, _theme);
        _director.Notice(notice.Kind);
    }

    Task BroadcastAsync(string name, JsonNode data)
    {
        if (_extensions is not { } extensions || !extensions.Skills.Any(s => s.Manifest.Events.Contains(name))) return Task.CompletedTask;
        return Task.Run(async () =>
        {
            try { await extensions.BroadcastAsync(name, data); }
            catch (Exception ex) { ErrorLog.Write(ex); }
        });
    }

    /// <summary>Los cambios de estado y de herramienta de las sesiones, para las habilidades que los escuchan.</summary>
    void BroadcastSessions(IReadOnlyList<SessionInfo> sessions)
    {
        if (_extensions is not { } extensions) return;
        var listening = extensions.Skills.Any(s => s.Manifest.Events.Contains("session") || s.Manifest.Events.Contains("toolUse"));
        foreach (var s in sessions)
        {
            var had = _seenSessions.TryGetValue(s.SessionId, out var before);
            _seenSessions[s.SessionId] = (s.State, s.Action);
            if (!listening || !had) continue;
            if (before.State != s.State) _ = BroadcastAsync("session", SessionJson(s));
            if (s.Action is { Length: > 0 } action && action != before.Action)
                _ = BroadcastAsync("toolUse", new JsonObject { ["session"] = s.SessionId, ["title"] = s.DisplayTitle, ["action"] = action });
        }
        foreach (var gone in _seenSessions.Keys.Where(k => sessions.All(s => s.SessionId != k)).ToList()) _seenSessions.Remove(gone);
    }

    static JsonObject SessionJson(SessionInfo s) => new()
    {
        ["id"] = s.SessionId, ["title"] = s.DisplayTitle, ["state"] = s.State.ToString().ToLowerInvariant(), ["folder"] = s.Cwd,
        ["account"] = s.Account.Label, ["model"] = s.Model, ["action"] = s.Action, ["awaitingAnswer"] = s.AwaitingAnswer,
        ["startedAt"] = s.StartedAt?.ToString("O"),
    };

    // ── Comandos de las habilidades ─────────────────────────────────────────────────────────

    /// <summary>«/comando lo demás»: la habilidad que lo atiende; null si no es el comando de ninguna (va al asistente).</summary>
    (InstalledExtension Skill, string Command, string Text)? SkillCommand(string text)
    {
        text = text.Trim();
        if (_extensions is not { } extensions || text.Length < 2 || text[0] != '/') return null;
        var space = text.IndexOfAny([' ', '\n']);
        var name = (space < 0 ? text[1..] : text[1..space]).ToLowerInvariant();
        return extensions.SkillForCommand(name) is { } skill ? (skill, name, space < 0 ? "" : text[(space + 1)..].Trim()) : null;
    }

    ExtensionManager? IConsoleApp.ExtensionManager => _extensions;

    IReadOnlyList<AgentCommand> IConsoleApp.ExtensionCommands => _extensions is not { } extensions ? []
        : [.. extensions.Skills.OrderBy(e => e.Record.InstalledAt).SelectMany(e => e.Manifest.Commands).DistinctBy(c => c.Name)
            .Select(c => new AgentCommand(c.Name, c.Description.Text))];

    async Task<string> IConsoleApp.ExtensionCommandAsync(string text)
    {
        // Se apagó o se quitó entre que se ofreció y se envió.
        if (SkillCommand(text) is not { } command) return L.T("Ninguna extensión encendida atiende {0}.", text.Split(' ', '\n')[0]);
        return await RunSkillCommandAsync(command, null, CancellationToken.None) is { Length: > 0 } answer ? answer : L.T("Listo. (^_^)");
    }

    /// <summary>Le pasa el comando a su habilidad; lo que va escribiendo (avances con «text») llega a onText en este hilo.</summary>
    async Task<string> RunSkillCommandAsync((InstalledExtension Skill, string Command, string Text) command, Action<string>? onText, CancellationToken cancel)
    {
        var (skill, name, text) = command;
        try
        {
            var reply = await Extensions.CallAsync(skill.Id, "skill/command",
                new JsonObject { ["command"] = name, ["text"] = text, ["language"] = L.Language }, cancel,
                progress => { if (Json.Str(progress, "text") is { } piece && onText is not null) Dispatcher.UIThread.Post(() => onText(piece)); },
                TimeSpan.FromMinutes(5));
            return reply.ValueKind == JsonValueKind.Object && Json.Str(reply, "reply") is { } r ? r.Trim() : "";
        }
        catch (OperationCanceledException) { return ""; }
        catch (ExtensionUnavailableException ex) { return ex.Message + " (._.)"; }
        catch (JsonRpcException ex) { return L.T("«{0}» falló: {1}", skill.Manifest.Name.Text, ex.Message) + " (._.)"; }
    }

    // ── Instalar ────────────────────────────────────────────────────────────────────────────

    static bool IsPackage(string file) => file.EndsWith(".claupet", StringComparison.OrdinalIgnoreCase) && File.Exists(file);

    /// <summary>
    /// Un paquete soltado: Claupet Console se abre en la revisión (qué es, la firma, los permisos, las ranuras) y se
    /// instala solo si la persona lo acepta allí.
    /// </summary>
    Task InstallPackageAsync(string path) => ConsoleHost.Extensions?.ReviewAsync(path) ?? Task.CompletedTask;

    async Task IExtensionsHost.InstalledAsync(InstalledExtension installed, bool update, bool useAsPet)
    {
        await Extensions.VerifyPacksAsync();
        await OnUiAsync(async () =>
        {
            if (useAsPet)
            {
                _settings.CustomPet = installed.Id;
                SettingsStore.Save(_settings);
                await LoadPetAsync();
            }
            if (installed.Manifest.Events.Count > 0)
                try { await Extensions.ChannelAsync(installed.Id); }
                catch (ExtensionUnavailableException ex) { ShowExtensionNotice(installed.Manifest.Name.Text, ex.Message); }
            ShowExtensionNotice(installed.Manifest.Name.Text, update ? L.T("Actualizada a la versión {0}.", installed.Manifest.Version) : L.T("Instalada."));
            OnExtensionsChanged();
            return true;
        }).Unwrap();
    }

    // ── La API local ────────────────────────────────────────────────────────────────────────

    public bool LocalApiEnabled => _settings.Extensions.LocalApi;

    public string LocalApiStatus =>
        _localApi is { Running: true } api ? api.Url
        : _localApiError is { } error ? L.T("No se pudo abrir el puerto {0}: {1}", _settings.Extensions.LocalApiPort, error)
        : L.T("Apagada");

    public void SetLocalApi(bool on)
    {
        _settings.Extensions.LocalApi = on;
        SettingsStore.Save(_settings);
        UpdateLocalApi();
    }

    void UpdateLocalApi()
    {
        if (_extensions is not { } extensions || !RunsExtensions) return;
        if (_settings.Extensions.LocalApi && _localApi is null)
        {
            var api = new LocalApiServer(extensions, () => _settings.Extensions.ApiTokens);
            try
            {
                api.Start(_settings.Extensions.LocalApiPort);
                _localApi = api;
                extensions.LocalApi = api;
                _localApiError = null;
            }
            catch (SocketException ex)
            {
                _localApiError = ex.Message;
                _ = api.DisposeAsync();
            }
        }
        else if (!_settings.Extensions.LocalApi && _localApi is { } running)
        {
            extensions.LocalApi = null;
            _localApi = null;
            _ = running.DisposeAsync();
        }
        PushSettings();
    }

    public IReadOnlyList<ApiToken> ApiTokens => _settings.Extensions.ApiTokens;

    public string CreateApiToken(string name, IReadOnlyList<string> permissions)
    {
        var (token, saved) = LocalApiServer.NewToken(name, permissions);
        _settings.Extensions.ApiTokens.Add(saved);
        SettingsStore.Save(_settings);
        return token;
    }

    public void RevokeApiToken(string id)
    {
        _settings.Extensions.ApiTokens.RemoveAll(t => t.Id == id);
        SettingsStore.Save(_settings);
    }

    /// <summary>Al salir: la API local y las extensiones que corren, sin esperar más de 3 s.</summary>
    void StopExtensions()
    {
        if (_extensions is not { } extensions) return;
        var api = _localApi;
        Task.Run(async () =>
        {
            try
            {
                if (api is not null) await api.DisposeAsync();
                await extensions.StopAllAsync();
            }
            catch (Exception ex) { ErrorLog.Write(ex); }
        }).Wait(3000);
        _audio.Dispose();
    }

    // ── Lo que Claupet les ofrece ──────────────────────────────────────────────────────────

    /// <summary>
    /// La API del anfitrión del lado de la app. El gestor ya comprobó el permiso de cada método; aquí se atiende en el
    /// hilo de la interfaz. Lo que se muestra lleva el nombre de quien lo pidió.
    /// </summary>
    sealed class HostApi(TrayController app) : IExtensionHostApi
    {
        /// <summary>Los gestos que una extensión puede pedir: no los de la coreografía de un archivo (atrapar, cargar, lanzar, caminar).</summary>
        static readonly ChibiMove[] Gestures =
        [
            ChibiMove.Idle, ChibiMove.Dance, ChibiMove.Wave, ChibiMove.Cheer, ChibiMove.Think, ChibiMove.Dizzy, ChibiMove.Sleep,
            ChibiMove.Maracas, ChibiMove.Pout, ChibiMove.Sulk, ChibiMove.Fury, ChibiMove.Calm, ChibiMove.Listen, ChibiMove.Talk,
            ChibiMove.Read, ChibiMove.Search, ChibiMove.Edit, ChibiMove.Run, ChibiMove.Web, ChibiMove.Agent, ChibiMove.Ponder,
            ChibiMove.Tool, ChibiMove.Built,
        ];

        string NameOf(string id) => app.Extensions.Find(id)?.Manifest.Name.Text
            ?? app._settings.Extensions.ApiTokens.FirstOrDefault(t => "api:" + t.Id == id)?.Name ?? id;

        public Task PetAnimateAsync(string extensionId, string move, int? ms)
        {
            var gesture = Gestures.FirstOrDefault(g => PetSheet.AnimationOf(g).Equals(move, StringComparison.OrdinalIgnoreCase), (ChibiMove)(-1));
            if ((int)gesture < 0)
                throw new JsonRpcException(JsonRpcException.InvalidParams, L.T("Gesto desconocido: «{0}» (son: {1}).", move, string.Join(", ", Gestures.Select(PetSheet.AnimationOf))));
            return OnUiAsync(() =>
            {
                if (app._mascotWindow is not null && !app._carrying) app._director.Gesture(gesture, ms ?? 2500);
                return true;
            });
        }

        public Task PetSayAsync(string extensionId, string text) => OnUiAsync(() =>
        {
            var name = NameOf(extensionId);
            if (app._mascotWindow is { } mascot && app._chatBubble?.IsVisible != true)
                app._bubble.Say(new Notice(NoticeKind.Extension, name, text, ""), mascot.Chibi, mascot.ScreenBounds);
            else app.ShowExtensionNotice(name, text);
            return true;
        });

        public Task NoticeAsync(string extensionId, string title, string text) => OnUiAsync(() =>
        {
            if (!app._settings.Notifications) return false;
            app.ShowExtensionNotice(NameOf(extensionId), text, title);
            if (app._settings.Sound && app._island?.Muted != true) app._sounds.Play(NoticeKind.Extension, app._settings.SoundPack);
            return true;
        });

        public Task IslandCardAsync(string extensionId, string title, string text) => OnUiAsync(() =>
        {
            var name = NameOf(extensionId);
            if (app._island is { } island)
                _ = island.Choose(title, $"{text}\n\n{L.T("De la extensión «{0}»", name)}", [("ok", L.T("Listo"))], "ok");
            else app.ShowExtensionNotice(name, text, title);
            return true;
        });

        public Task SpeakAsync(string extensionId, string text, string? voice, CancellationToken cancel) =>
            SpeakAsync(extensionId, text, voice, L.Language, cancel);

        /// <summary>
        /// Responde cuando termina de hablar (o lo cortan), como dice la guía: antes respondía enseguida y la parte
        /// siguiente cortaba a la anterior. Como mucho 10 minutos (el texto llega hasta 4000 caracteres).
        /// </summary>
        public async Task SpeakAsync(string extensionId, string text, string? voice, string language, CancellationToken cancel)
        {
            var spoken = await OnUiAsync(() => (app._readAloud ??= new ReadAloud()).SayAsync(text, VoiceFor(voice), language, cancel));
            await Task.WhenAny(spoken, Task.Delay(TimeSpan.FromMinutes(10), cancel));
        }

        /// <summary>La voz pedida, si es de Claupet o de un paquete instalado; si no, la elegida en Ajustes.</summary>
        string VoiceFor(string? voice) =>
            voice is not null && (ClaupetVoices.Choices.Any(c => c.Id == voice) || app.Extensions.PackVoices().Any(v => v.Id == voice))
                ? voice : app._settings.ReadAloudVoice;

        public async Task<(float[] Samples, int Rate)> SynthesizeAsync(string extensionId, string text, string? voice, string language, CancellationToken cancel)
        {
            var reader = await OnUiAsync(() => app._readAloud ??= new ReadAloud());
            try { return await reader.RenderAsync(text, await OnUiAsync(() => VoiceFor(voice)), language, cancel); }
            catch (InvalidOperationException ex) { throw new JsonRpcException(JsonRpcException.InternalError, ex.Message); }
        }

        /// <summary>
        /// Whisper para las extensiones, aparte del micrófono de Claupet (que lo suelta al no usarlo): se carga al pedirlo y
        /// se suelta al minuto sin uso, para no tener 850 MB ocupados.
        /// </summary>
        Transcriber? _transcriber;
        System.Threading.Timer? _transcriberIdle;
        readonly object _transcriberGate = new();

        public async Task<string> TranscribeAsync(string extensionId, short[] pcm, string language, CancellationToken cancel)
        {
            if (VoiceInput.External?.Invoke(language) is { } external) return await external.TranscribeAsync(pcm, language, cancel);
            if (!VoiceModel.Ready)
                throw new JsonRpcException(JsonRpcException.InternalError, L.T("Falta el modelo de voz (Whisper): se descarga al encender el micrófono en Ajustes › Asistente."));
            Transcriber transcriber;
            lock (_transcriberGate)
            {
                transcriber = _transcriber ??= new Transcriber();
                _transcriberIdle ??= new System.Threading.Timer(_ =>
                {
                    lock (_transcriberGate)
                    {
                        _transcriber?.Dispose();
                        _transcriber = null;
                    }
                });
                _transcriberIdle.Change(Timeout.Infinite, Timeout.Infinite);
            }
            try { return await transcriber.TranscribeAsync(pcm, cancel, language); }
            finally
            {
                lock (_transcriberGate) _transcriberIdle?.Change(TimeSpan.FromMinutes(1), Timeout.InfiniteTimeSpan);
            }
        }

        public HostVoices Voices() => new(
            ClaupetVoices.Choices.Concat(app.Extensions.PackVoices()).ToList(),
            app._settings.ReadAloudVoice,
            Synthesize: ReadAloud.External?.Invoke(L.Language) is not null || ClaupetVoiceModel.Ready,
            Listen: VoiceInput.External?.Invoke(L.Language) is not null || VoiceModel.Ready);

        public async Task PlayAsync(string extensionId, float[] samples, int rate, CancellationToken cancel)
        {
            var reader = await OnUiAsync(() => app._readAloud ??= new ReadAloud());
            try { await reader.PlayAsync(samples, rate, cancel); }
            catch (IOException ex) { throw new JsonRpcException(JsonRpcException.InternalError, ex.Message); }
        }

        /// <summary>«De la extensión X» debajo del texto: así nadie se hace pasar por Claupet en una tarjeta.</summary>
        string Signed(string extensionId, string text) =>
            (text.Length > 0 ? text + "\n\n" : "") + L.T("De la extensión «{0}»", NameOf(extensionId));

        /// <summary>En la isla, que se puede quitar si el pedido se cancela; si la isla está apagada, en una ventana.</summary>
        public async Task<string?> ChooseAsync(string extensionId, string title, string text, IReadOnlyList<(string Id, string Label)> options,
            string primary, CancellationToken cancel)
        {
            var detail = Signed(extensionId, text);
            var (island, choosing) = await OnUiAsync<(IslandWindow?, Task<string?>)>(() => app._island is { } i
                ? (i, i.Choose(title, detail, options, primary))
                : (null, Dialogs.Choose($"{title}\n\n{detail}", app._theme, options, primary)));
            using var registration = cancel.Register(() => Dispatcher.UIThread.Post(() => island?.CancelChoice(choosing)));
            return await choosing.WaitAsync(cancel);
        }

        public async Task<string?> AskTextAsync(string extensionId, string title, string text, AskField field, CancellationToken cancel)
        {
            var detail = Signed(extensionId, text);
            var (island, asking) = await OnUiAsync<(IslandWindow?, Task<string?>)>(() => app._island is { } i
                ? (i, i.Ask(title, detail, field with { Placeholder = field.Placeholder ?? L.T("Escriba aquí…") }))
                : (null, Dialogs.Ask(title, detail, field.Value ?? "", app._theme, field.Secret, field.Accept, field.Cancel)));
            using var registration = cancel.Register(() => Dispatcher.UIThread.Post(() => island?.CancelChoice(asking)));
            return await asking.WaitAsync(cancel);
        }

        /// <summary>
        /// El diálogo de Windows para elegir archivos, con el nombre de la extensión en el título. Lo abre una ventana
        /// invisible propia (la isla y la mascota pueden estar escondidas), que se cierra al terminar.
        /// </summary>
        public Task<IReadOnlyList<string>> PickFilesAsync(string extensionId, string title, IReadOnlyList<FileFilter> filters, bool multiple, CancellationToken cancel) =>
            OnUiAsync(async () =>
            {
                var name = NameOf(extensionId);
                var owner = new Avalonia.Controls.Window
                {
                    Width = 1, Height = 1, Opacity = 0, ShowInTaskbar = false, Topmost = true, CanResize = false,
                    WindowDecorations = Avalonia.Controls.WindowDecorations.None,
                    WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen,
                };
                owner.Show();
                try
                {
                    var files = await owner.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                    {
                        Title = title.Length > 0 ? $"{name} · {title}" : L.T("«{0}» le pide un archivo", name),
                        AllowMultiple = multiple,
                        FileTypeFilter = filters.Count == 0 ? null
                            : filters.Select(f => new Avalonia.Platform.Storage.FilePickerFileType(f.Name) { Patterns = f.Extensions.Select(e => "*." + e).ToList() }).ToList(),
                    }).WaitAsync(cancel);
                    return (IReadOnlyList<string>)files.Select(Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath).OfType<string>().ToList();
                }
                finally { owner.Close(); }
            }).Unwrap();

        /// <summary>
        /// Como una pregunta a la mascota, repartida según Ajustes › Respuestas, pero sin lo que la app sabe de la persona: sin
        /// la conversación, sin el contexto de sus sesiones y sin la ubicación del equipo. Una acción (abrir algo, una nota)
        /// no se hace: se dice cuál era.
        /// </summary>
        public async Task<HostAnswer> AskAssistantAsync(string extensionId, string prompt, CancellationToken cancel)
        {
            var (request, settings) = await OnUiAsync(() => (new AssistantRequest
            {
                Prompt = prompt, Voice = AssistantVoice.Mascot, Model = app.MascotModel, ConfigDir = AssistantAccounts.ConfigDir(app._settings),
                Mascot = Mascots.Selected, NoLocation = true,
            }, app._settings));
            var result = await Answers.AskAsync(request, settings, cancel: cancel);
            if (result.Failed) throw new JsonRpcException(JsonRpcException.InternalError, result.Error!);
            var engine = result.By?.Engine switch { Engine.None => "none", Engine.Local => "local", _ => "cloud" };
            return new HostAnswer(result.Text.Trim(), engine, result.By?.Detail ?? result.Model, result.Action?.Kind);
        }

        public async Task<string> AskClaudeAsync(string extensionId, string prompt, string? model, CancellationToken cancel)
        {
            var (text, error) = await Assistant.AskPlainAsync(prompt, model, AssistantAccounts.ConfigDir(app._settings), cancel);
            return text ?? throw new JsonRpcException(JsonRpcException.InternalError, error ?? L.T("Claude Code no respondió."));
        }

        public JsonNode Sessions() =>
            new JsonArray((app._lastSessions ?? []).Select(s => (JsonNode)SessionJson(s)).ToArray());

        public Task<string?> ClipboardReadAsync() =>
            OnUiAsync(() => OperatingSystem.IsWindows() ? WinClipboard.GetText() : null);

        public Task ClipboardWriteAsync(string text) => OnUiAsync(() =>
        {
            if (OperatingSystem.IsWindows()) WinClipboard.SetText(text.Length == 0 ? " " : text);
            return true;
        });

        public IDisposable SubscribeAudio(string extensionId, string source, Action<short[]> chunk)
        {
            IDisposable subscription;
            try { subscription = app._audio.Subscribe(source, chunk); }
            catch (InvalidOperationException ex) { throw new JsonRpcException(JsonRpcException.InternalError, ex.Message); }
            // Escuchar no pasa desapercibido: se avisa quién y qué.
            var name = NameOf(extensionId);
            Dispatcher.UIThread.Post(() => app.ShowExtensionNotice(name, source == SharedAudio.SystemSource
                ? L.T("Está escuchando lo que suena en el equipo.") : L.T("Está escuchando el micrófono.")));
            return subscription;
        }
    }
}
