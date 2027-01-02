using Avalonia.Threading;

namespace Claupet;

/// <summary>
/// Claupet Console del lado de esta bandeja (Linux y macOS, y Windows para probar). Lo que es igual en todos los
/// sistemas lo hace ConsoleHost; aquí van los ajustes que esta app ya tiene (lo demás no aparece: PlatformFeatures), sus
/// acciones y el chat, que responde el mismo asistente de Respuestas. Con la isla, la conversación rápida es la suya.
/// </summary>
sealed partial class TrayController : IConsoleApp
{
    /// <summary>
    /// Lo que esta app ya sabe hacer; al traer algo de Windows, se agrega aquí y aparecen sus filas. Las acciones en el
    /// equipo, donde hay un escritorio que las haga (macOS y Linux).
    /// </summary>
    static PlatformFeatures Features => PlatformFeatures.MascotChat | PlatformFeatures.Island | PlatformFeatures.Mic | PlatformFeatures.ReadAloud
        | PlatformFeatures.MascotSize | PlatformFeatures.FileDrops | PlatformFeatures.Updates
        | (SystemActions.Desktop is null ? PlatformFeatures.None : PlatformFeatures.Actions)
        | (OperatingSystem.IsWindows() ? PlatformFeatures.Hotkeys | PlatformFeatures.LocalModel : PlatformFeatures.None)
        | (HasExtensions ? PlatformFeatures.Extensions : PlatformFeatures.None)
        | (OwnsShortcuts ? PlatformFeatures.Shortcuts : PlatformFeatures.None);

    /// <summary>Los accesos directos de Windows, salvo en una copia de prueba (los reapuntaría a ella).</summary>
    static bool OwnsShortcuts => OperatingSystem.IsWindows() && !Program.Args.Contains("--preview");

    ConsoleHost? _consoleHost;
    ConsoleHost ConsoleHost => _consoleHost ??= new ConsoleHost(this);
    readonly ChatThread _quick = new();
    ChatTarget? _quickChat;
    CancellationTokenSource? _quickAsking;

    ChatTarget QuickTarget => _quickChat ??= new ChatTarget(_quick, AssistantVoice.Console, island: false, asking => ShowQuick(QuickTarget, asking));

    /// <summary>La conversación rápida de la Console: con la isla encendida, la de la isla (como en Windows).</summary>
    ChatTarget QuickChat => _settings.Island ? IslandChat : QuickTarget;

    void StartConsole() => ConsoleHost.Start();

    async Task OpenConsoleAsync(string? section = null)
    {
        if (ConsoleHost.Open(section) is { } problem) await Dialogs.Info(L.T("No se pudo abrir Claupet Console: {0}", problem), _theme);
    }

    // ── Ajustes ─────────────────────────────────────────────────────────────────────────────

    SettingsState IConsoleApp.SettingsState()
    {
        var s = _settings;
        var preset = AnswerPresets.Current(s);
        return new SettingsState
        {
            Features = Features,
            Phones = PhonesHere ? PhonePairing.View() : null,
            Notifications = s.Notifications,
            Sound = s.Sound,
            SoundPack = SoundPackChoices().FirstOrDefault(p => p.Id == s.SoundPack).Label ?? Sounds.Packs[0].Label,
            Palette = Theme.PaletteLabel(s.Palette),
            ThemeMode = ThemeModes.Label(s.ThemeMode),
            ThemeStatus = _themeStatus, ThemeProblem = _themeProblem, ThemeCreating = _themeCreating, CustomThemesHere = true,
            ThemeAgent = ThemeAgentText, ThemeModel = ThemeModelText, ThemeByClaude = ThemeAgent == AgentKinds.Claude,
            ThemeQuality = ThemeQualityText, ThemeProvider = _extensions?.ProviderFor(ExtensionSlots.Assistant)?.Manifest.Name.Text,
            Mascot = _pet is { } pet ? pet.Name : Mascots.Label(Mascots.ChoiceOf(s)),
            DesktopMascot = s.DesktopMascot,
            AgentPets = s.AgentPets,
            MascotSize = MascotSizes.Label(s.MascotSize),
            MascotAllDesktops = s.MascotAllDesktops,
            Speak = s.Speak,
            FlowGestures = s.FlowGestures,
            DanceToMusic = s.DanceToMusic,
            NoticeGestures = s.NoticeGestures,
            GreetOnAppear = s.GreetOnAppear,
            AngryOnClicks = s.AngryOnClicks,
            SleepWithoutSessions = s.SleepWithoutSessions,
            Chat = s.Chat,
            MascotModel = ExternalLabel(ExtensionSlots.Assistant) ?? ModelLabel(MascotModel),
            AssistantAccount = AssistantAccounts.Label(s),
            AssistantAgent = Handling(ExtensionSlots.Assistant) is null ? AssistantAgents.Label(s) : "",
            AssistantAgentModel = Handling(ExtensionSlots.Assistant) is null && AssistantAgents.For(s) != AgentKinds.Claude ? s.AssistantAgentModel ?? L.T("Automático") : "",
            TaskFolder = TaskFolders.Label(s),
            AnalyzeDrops = s.AnalyzeDrops,
            Mic = s.Mic,
            MicKey = TalkKeyLabel,
            VoicePause = VoicePauses.Label(s.VoicePause),
            ChatKey = KeyNames.Label(s.ChatKey),
            CopilotKey = s.CopilotKey,
            VoiceStatus = VoiceStatusText().Status,
            VoiceAction = VoiceStatusText().Action,
            ReadAloud = s.ReadAloud,
            ReadAloudVoice = ExternalLabel(ExtensionSlots.TextToSpeech) ?? VoiceLabel(s.ReadAloudVoice),
            SpeechStatus = SpeechStatusText().Status,
            SpeechAction = SpeechStatusText().Action,
            IslandModel = ExternalLabel(ExtensionSlots.Assistant) ?? ModelLabel(s.IslandModel),
            LocalModel = L.T("{0} · unos {1} de RAM", LocalChoice.Name, LocalChoice.Ram),
            LocalStatus = LocalStatusText().Status,
            LocalAction = LocalStatusText().Action,
            LocalReady = LocalModel.Ready(LocalChoice),
            LocalIdle = L.T("{0} min", s.LocalIdleMinutes),
            LocalGpu = LocalGpuLabel(),
            Island = s.Island,
            IslandHover = s.IslandHover,
            IslandWhileBusy = s.IslandWhileBusy,
            WeeklyRecap = s.WeeklyRecap,
            Approvals = ApprovalsText(),
            Grants = Capabilities.Available.Select(c => new GrantState(c.Id, c.Label, Capabilities.Allowed(s, c.Id))).ToList(),
            StartWithWindows = StartupRegistration.IsEnabled,
            StartMenuShortcut = s.StartMenuShortcut,
            DesktopShortcut = s.DesktopShortcut,
            Accounts = s.Accounts.Count,
            Language = L.Label,
            CloudModel = AssistantAgents.ModelLabel(s) ?? "Claude · " + AssistantModels.Label(s.IslandModel),
            GeneralLocal = AnswerTopics.First(s, AnswerTopics.General) == Engine.Local,
            Fallback = FallbackLabel(s.AnswerFallback),
            FallbackHint = s.AnswerFallback switch
            {
                Engine.Cloud => L.T("Sin IA, luego el modelo local (si está descargado) y al final la nube."),
                Engine.Local => L.T("Nunca llega a la nube, salvo internet, archivos y tareas."),
                _ => L.T("Si el primero no entiende, Claupet pide decirlo de otra forma."),
            },
            ShowWho = s.ShowWhoAnswered,
            City = CityLabel(),
            Saved = AnswerStats.ThisWeek() is var (none, local) && none + local == 1 ? L.T("1 respuesta") : L.T("{0} respuestas", none + local),
            SavedDetail = AnswerStats.ThisWeek() is var (n, l) && n + l > 0 ? L.T("{0} sin IA · {1} con el modelo local", n, l) : "",
            AnswerPreset = AnswerPresets.Label(preset),
            AnswerPresetHint = AnswerPresets.Describe(preset),
            Extensions = ExtensionsSummary(),
            AnswerCustom = preset == AnswerPresets.Custom,
            TopicEngines = AnswerTopics.All.Select(t => new TopicState(t.Id, L.T(t.Label),
                t.Fixed ? L.T("Siempre la nube") : EngineLabel(AnswerTopics.First(s, t.Id)), t.Fixed)).ToList(),
            AccountList = Agents.AccountStates(s),
            AgentList = Agents.AgentStates(s, _agents),
            CheckUpdates = s.CheckUpdates,
            UpdateStatus = _updates?.Row().Status ?? "",
            UpdateAction = _updates?.Row().Action ?? "",
            KeepCodexUpdated = _codexUpdates is { Present: true } ? s.KeepCodexUpdated : null,
            CodexStatus = _codexUpdates?.Status ?? "",
            KeepClaudeUpdated = _claudeUpdates is { Present: true } ? s.KeepClaudeUpdated : null,
            ClaudeStatus = _claudeUpdates?.Status ?? "",
            ClaudeOffered = _claudeUpdates?.Offered == true,
            Skills = SkillList(),
            SkillStatus = _skillStatus,
            SkillProblem = _skillProblem,
        };
    }

    static string FallbackLabel(Engine engine) => engine switch
    {
        Engine.Cloud => L.T("Hasta la nube"),
        Engine.Local => L.T("Hasta el modelo local"),
        _ => L.T("No pasar"),
    };

    string IConsoleApp.Palette => _settings.Palette;
    string IConsoleApp.ThemeMode => _settings.ThemeMode;
    string? IConsoleApp.CustomTheme => _settings.CustomTheme;

    /// <summary>
    /// La acción de una fila de la Console. Las listas (estilo de sonido, color, mascota, idioma, modo…) se eligen allá;
    /// los interruptores y lo demás, como en la vista Ajustes de esta app.
    /// </summary>
    void IConsoleApp.Act(string key)
    {
        if (key == ConsoleLink.UpdateClose)
        {
            CloseUpdateBanner();
            return;
        }
        if (key.StartsWith("grant:", StringComparison.Ordinal))
        {
            ToggleGrant(key["grant:".Length..]);
            PushSettings();
            return;
        }
        if (key.StartsWith("agentpet:", StringComparison.Ordinal))
        {
            ChooseAgentPet(key["agentpet:".Length..]);
            return;
        }
        if (key.StartsWith("agent:", StringComparison.Ordinal))
        {
            ToggleAgent(key["agent:".Length..]);
            PushSettings();
            return;
        }
        if (ThemeAction(key)) return;
        if (SkillAction(key)) return;
        if (key.StartsWith("topic:", StringComparison.Ordinal))
        {
            var topic = AnswerTopics.Find(key["topic:".Length..]);
            Choose(AnswerTopics.Choices(topic).Select(e => (e.ToString(), EngineLabel(e))), AnswerTopics.First(_settings, topic.Id).ToString(), v =>
            {
                var engine = Enum.Parse<Engine>(v);
                if (engine == topic.Default) _settings.AnswerEngines.Remove(topic.Id);
                else _settings.AnswerEngines[topic.Id] = engine;
                SettingsStore.Save(_settings);
                if (engine == Engine.Local) ModelPicked(AssistantModels.Local); // si falta, se descarga
            });
            return;
        }
        switch (key)
        {
            case "pack": Choose(SoundPackChoices(), _settings.SoundPack, id => _ = OnSettingAsync("pack:" + id)); break;
            case "palette": Choose(Theme.PaletteChoices(), _settings.Palette, id => _ = OnSettingAsync("palette:" + id)); break;
            case SettingsPages.ThemeModeKey: Choose(ThemeModes.Choices(), _settings.ThemeMode, SetThemeMode); break;
            case "mascot": Choose(MascotChoices(), MascotChoice, id => _ = OnSettingAsync("mascot:" + id)); break;
            case "language": Choose(L.Choices, L.Language, id => _ = OnSettingAsync("language:" + id)); break;
            case "answerpreset":
                Choose(AnswerPresets.Choices(), AnswerPresets.Current(_settings), v =>
                {
                    AnswerPresets.Apply(_settings, v);
                    SettingsStore.Save(_settings);
                    if (AnswerPresets.UsesLocal(v)) ModelPicked(AssistantModels.Local); // si falta, se descarga
                });
                break;
            case "fallback":
                Choose(new[] { Engine.Cloud, Engine.Local, Engine.None }.Select(e => (e.ToString(), FallbackLabel(e))), _settings.AnswerFallback.ToString(), v =>
                {
                    _settings.AnswerFallback = Enum.Parse<Engine>(v);
                    SettingsStore.Save(_settings);
                });
                break;
            case "who":
                _settings.ShowWhoAnswered = !_settings.ShowWhoAnswered;
                SettingsStore.Save(_settings);
                PushSettings();
                break;
            case "city": PickCity(); break;
            case "mmodel":
                // Con el asistente de una extensión, el modelo se elige en sus ajustes.
                if (ExternalIn(ExtensionSlots.Assistant)) break;
                Choose(MascotModelChoices(), MascotModel, m =>
                {
                    _settings.MascotModel = m;
                    SettingsStore.Save(_settings);
                    _chatBubble?.SetModel(m);
                    ModelPicked(m);
                });
                break;
            case "account":
                Choose(AssistantAccounts.Choices(_settings), _settings.AssistantAccount ?? "", a =>
                {
                    _settings.AssistantAccount = a.Length == 0 ? null : a;
                    SettingsStore.Save(_settings);
                });
                break;
            case "assistant-agent":
                Choose(AssistantAgents.Choices(), _settings.AssistantAgent ?? "", id =>
                {
                    var agent = id.Length == 0 ? null : id;
                    if (agent != _settings.AssistantAgent) _settings.AssistantAgentModel = null; // el modelo es de un agente
                    _settings.AssistantAgent = agent;
                    SettingsStore.Save(_settings);
                    PushIslandModel();
                });
                break;
            case "assistant-model": _ = ChooseAssistantModelAsync(); break;
            case "folder": Choose(TaskFolders.Choices(_settings, _lastSessions), _settings.TaskFolder ?? "", f => _ = PickTaskFolderAsync(f)); break;
            case "imodel":
                if (ExternalIn(ExtensionSlots.Assistant)) break;
                Choose(IslandModelChoices(), _settings.IslandModel ?? "", m =>
                {
                    _settings.IslandModel = m.Length == 0 ? null : m;
                    SettingsStore.Save(_settings);
                    ModelPicked(m);
                    PushIslandModel();
                });
                break;
            case "size": Choose(MascotSizes.Choices, _settings.MascotSize, SetMascotSize); break;
            case "localmodel": PickLocalModel(); break;
            case "localidle": PickLocalIdle(); break;
            case "localgpu": PickLocalGpu(); break;
            case "local": LocalModelAction(); break;
            case "voicepause":
                Choose(VoicePauses.Choices(), _settings.VoicePause, id =>
                {
                    _settings.VoicePause = id;
                    SettingsStore.Save(_settings);
                    if (_voice is { } voice) voice.PauseMs = VoicePauses.Ms(id);
                });
                break;
            // En Windows se puede grabar otra tecla o combinación; en Linux y macOS, solo las que se mantienen.
            case "mickey":
                Choose(KeyChoices(MicKeys.Choices, OperatingSystem.IsWindows() ? _settings.MicKey : "", L.T("Grabar otra tecla…")),
                    MicKeys.IsHold(_settings.MicKey) || TalkIsCombo ? _settings.MicKey : MicKeys.Choices[0].Id, k =>
                    {
                        if (k != RecordChoice) SetMicKey(k);
                        else _ = RecordKeyAsync(talk: true, combo =>
                        {
                            SetMicKey(combo);
                            PushSettings();
                        });
                    });
                break;
            case "chatkey":
                Choose(KeyChoices([(KeyNames.DefaultChat, KeyNames.Label(KeyNames.DefaultChat))], _settings.ChatKey, L.T("Grabar otra combinación…")),
                    _settings.ChatKey, k =>
                    {
                        if (k != RecordChoice) SetChatKey(k);
                        else _ = RecordKeyAsync(talk: false, combo =>
                        {
                            SetChatKey(combo);
                            PushSettings();
                        });
                    });
                break;
            case "readvoice":
                if (!ExternalIn(ExtensionSlots.TextToSpeech)) Choose(VoiceChoices(), _settings.ReadAloudVoice, SetReadAloudVoice);
                break;
            default: _ = OnSettingAsync(key); break;
        }
    }

    /// <summary>Dónde sale la lista de una fila: null, en la Console; si no, en el popup (OnQuickSetting).</summary>
    Action<IEnumerable<(string Id, string Label)>, string, Action<string>>? _menu;

    /// <summary>Una lista para elegir: en la Console, junto a su fila (o en el popup); elegida, se guarda y se avisa a todos.</summary>
    void Choose(IEnumerable<(string Id, string Label)> options, string selected, Action<string> pick)
    {
        void Picked(string id)
        {
            pick(id);
            PushSettings();
        }
        if (_menu is { } menu) menu(options, selected, Picked);
        else ConsoleHost.Offer(options, selected, Picked, null);
    }

    string CityLabel() => _settings.WeatherPlace switch
    {
        WeatherService.ByCity when !string.IsNullOrWhiteSpace(_settings.WeatherCity) => _settings.WeatherCity,
        WeatherService.ByWindows => L.T("Ubicación de Windows"),
        WeatherService.Off => L.T("Ubicación desactivada"),
        _ => L.T("Automática (por la IP)"),
    };

    /// <summary>Mi ciudad: por la IP, la ubicación de Windows (solo ahí), una escrita o desactivada (se pregunta la ciudad).</summary>
    void PickCity()
    {
        List<(string, string)> choices = [(WeatherService.ByIp, L.T("Automática (por la IP)"))];
        if (OperatingSystem.IsWindows()) choices.Add((WeatherService.ByWindows, L.T("Ubicación de Windows")));
        choices.Add((WeatherService.ByCity, L.T("Escribir una ciudad…")));
        choices.Add((WeatherService.Off, L.T("Ubicación desactivada")));
        Choose(choices, _settings.WeatherPlace, id => _ = SetCityAsync(id));
    }

    /// <summary>
    /// La escrita se busca en Open-Meteo (y queda con su nombre); la de Windows se prueba antes de elegirla, porque puede
    /// estar apagada en Configuración › Privacidad.
    /// </summary>
    async Task SetCityAsync(string id)
    {
        if (id == WeatherService.ByCity)
        {
            var name = await Dialogs.Ask(L.T("Mi ciudad"), L.T("Su ciudad, para el clima:"), _settings.WeatherCity ?? "", _theme);
            if (name is null) return;
            if (await WeatherService.GeocodeAsync(name, CancellationToken.None) is not { } place)
            {
                await Dialogs.Info(L.T("No encontré «{0}». Pruebe con otro nombre o sin abreviaturas.", name), _theme);
                return;
            }
            _settings.WeatherPlace = WeatherService.ByCity;
            _settings.WeatherCity = place.Name;
        }
        else if (id == WeatherService.ByWindows && OperatingSystem.IsWindows())
        {
            if (await WindowsLocation.GetAsync(CancellationToken.None) is null)
            {
                await Dialogs.Info(L.T("Windows no dio la ubicación. Revise Configuración › Privacidad y seguridad › Ubicación, y que las apps de escritorio puedan usarla."), _theme);
                return;
            }
            _settings.WeatherPlace = WeatherService.ByWindows;
        }
        else _settings.WeatherPlace = id == WeatherService.Off ? WeatherService.Off : WeatherService.ByIp;
        SettingsStore.Save(_settings);
        PushSettings();
    }

    // ── Chat ────────────────────────────────────────────────────────────────────────────────

    ChatTarget IConsoleApp.QuickChat => QuickChat;
    // Con la isla, es la misma conversación de la isla (y de la nubecita); sin ella, con el chat de la mascota, la de la nubecita.
    string IConsoleApp.QuickHint => _settings.Island ? L.T("La de la isla") : _settings.Chat ? L.T("La de la nubecita") : L.T("Se olvida a los 10 minutos sin escribir");
    string IConsoleApp.QuickAbout => _settings.Island
        ? L.T("Es la misma conversación de la isla y de la nubecita; se olvida a los 10 minutos sin escribir.")
        : _settings.Chat
        ? L.T("Es la misma conversación de la nubecita; se olvida a los 10 minutos sin escribir.")
        : L.T("Para preguntas sueltas; se olvida a los 10 minutos sin escribir.");

    void IConsoleApp.AskQuick(string text) => AskQuick(text, []);

    void IConsoleApp.AskQuick(string text, IReadOnlyList<string> files) => AskQuick(text, files);

    void AskQuick(string text, IReadOnlyList<string> files)
    {
        _quickAsking?.Cancel();
        _quickAsking = new CancellationTokenSource();
        _ = AskChatAsync(QuickChat, text, _quickAsking.Token, files);
    }

    void IConsoleApp.StopQuick() => _quickAsking?.Cancel();

    /// <summary>
    /// El título de una sesión del historial, con el asistente que esté elegido: el de una extensión, el modelo local o
    /// Claude (Haiku, con la cuenta del asistente) o el agente que responde. Si las respuestas no deben salir del equipo, no se usan.
    /// </summary>
    Task<string?> IConsoleApp.SessionTitleAsync(string prompt, CancellationToken cancel) =>
        SessionTitles.AskAsync(prompt, Assistant.External?.Invoke(), Assistant.Local?.Invoke(), cloud: _settings.AnswerFallback != Engine.Local,
            async (text, c) => AssistantAgents.Brain(_settings) is { } agent
                ? (await agent.RespondAsync(new BrainRequest("", [new BrainMessage("user", text)], null), null, c)).Text
                : (await Assistant.AskPlainAsync(text, "haiku", AssistantAccounts.ConfigDir(_settings), c)).Text, cancel);

    /// <summary>Los modelos los dice el agente: la primera vez, la lista tarda un momento en salir.</summary>
    async Task ChooseAssistantModelAsync()
    {
        var agent = AssistantAgents.For(_settings);
        var models = await AgentAsk.ModelsAsync(agent);
        if (agent != AssistantAgents.For(_settings)) return;
        Choose([("", L.T("Automático")), .. models.Select(m => (m.Id, m.Label))], _settings.AssistantAgentModel ?? "", id =>
        {
            _settings.AssistantAgentModel = id.Length == 0 ? null : id;
            SettingsStore.Save(_settings);
            PushIslandModel();
        });
    }

    void IConsoleApp.ClearQuick()
    {
        _quickAsking?.Cancel();
        _quick.Clear();
        QuickChat.Show(false);
    }

    Task IConsoleApp.AskAsync(ChatTarget chat, string text, CancellationToken cancel) => AskChatAsync(chat, text, cancel);

    Task IConsoleApp.AskAsync(ChatTarget chat, string text, IReadOnlyList<string> files, CancellationToken cancel) =>
        AskChatAsync(chat, text, cancel, files);

    /// <summary>
    /// Le pregunta al asistente (sin IA, el modelo local o la nube, según Respuestas) con el modelo de las conversaciones.
    /// Lo que va llegando se ve en la Console (y en la isla). Una tarea se ofrece abrir; las acciones en el equipo todavía no
    /// están en esta app: se dice. Con archivos adjuntos, el asistente los lee (ChatAttachments).
    /// </summary>
    async Task AskChatAsync(ChatTarget chat, string text, CancellationToken cancel, IReadOnlyList<string>? attached = null)
    {
        var files = ChatAttachments.Usable(attached);
        if (text.Length == 0 && files.Count == 0) return;
        var history = chat.Log.Turns.TakeLast(40).ToList();
        chat.Log.Add(new ChatTurn(true, ChatAttachments.Turn(text, files)));
        chat.Streaming = "";
        chat.Show(true);
        // Con la voz encendida, la respuesta no se muestra mientras llega: sale cuando empieza a sonar. Con la voz de Claupet
        // empieza a hablar antes de que termine (LiveAnswer) y desde ahí va saliendo.
        var speaking = _settings.ReadAloud;
        Action? whenVoice = null; // el final, si la respuesta terminó antes de que sonara la voz
        // Los pedazos se juntan y la Console se entera como mucho diez veces por segundo: antes, con cada pedazo se copiaba
        // la respuesta y se mandaba la conversación.
        var pending = new System.Text.StringBuilder();
        var flushing = false;
        void Flush()
        {
            string add;
            lock (pending)
            {
                add = pending.ToString();
                pending.Clear();
                flushing = false;
            }
            // Terminó (o empezó otra) mientras esperaba: lo de la respuesta ya está en su turno.
            if (cancel.IsCancellationRequested || chat.Streaming is null || add.Length == 0) return;
            chat.Streaming += add;
            chat.Show(true);
        }
        void Stream(string piece)
        {
            VoiceTimings.Mark(VoiceTimings.FirstWord);
            if (cancel.IsCancellationRequested) return;
            lock (pending)
            {
                pending.Append(piece);
                if (flushing || speaking) return; // con la voz, se junta hasta que suene
                flushing = true;
            }
            _ = Task.Delay(100).ContinueWith(_ => Dispatcher.UIThread.Post(Flush), TaskScheduler.Default);
        }
        // «/comando …»: lo atiende la habilidad de una extensión, no el asistente.
        if (files.Count == 0 && SkillCommand(text) is { } command)
        {
            var answer = await RunSkillCommandAsync(command, Stream, cancel);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                chat.Streaming = null;
                if (cancel.IsCancellationRequested)
                {
                    chat.Show(false);
                    return;
                }
                if (answer.Length == 0) answer = L.T("Listo. (^_^)");
                ReadAloudIfOn(answer, () =>
                {
                    if (cancel.IsCancellationRequested) return;
                    chat.Log.Add(new ChatTurn(false, answer));
                    chat.Show(false);
                });
            });
            return;
        }
        var request = new AssistantRequest
        {
            Prompt = ChatAttachments.Prompt(text, files),
            File = ChatAttachments.Target(files),
            Files = files,
            Voice = chat.Voice,
            Model = _settings.IslandModel,
            ConfigDir = AssistantAccounts.ConfigDir(_settings),
            Context = AssistantContext(),
            History = history,
            Mascot = Mascots.Selected,
            Expressive = Expressive,
        };
        var live = await Dispatcher.UIThread.InvokeAsync(() => StartLiveAnswer(() =>
        {
            if (cancel.IsCancellationRequested) return;
            lock (pending) speaking = false;
            Flush(); // lo que llegó mientras la voz no sonaba
            whenVoice?.Invoke();
            whenVoice = null;
        }));
        if (live is not null) request = request with { OnSpoken = live.Push };
        AssistantResult result;
        try { result = await Answers.AskAsync(request, _settings, Stream, cancel: cancel); }
        catch (Exception ex)
        {
            ErrorLog.Write(ex);
            result = new AssistantResult("", null, null, null, ex.Message);
        }
        VoiceTimings.Mark(VoiceTimings.Answer);
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            chat.Streaming = null;
            if (cancel.IsCancellationRequested)
            {
                live?.Finish();
                chat.Show(false);
                return;
            }
            var reply = result.Failed ? $"{result.Error} (._.)"
                : result.Task is not null ? result.Text.Length > 0 ? result.Text : L.T("Eso es una tarea para Claude Code.")
                // Si pidió algo en el equipo, lo hace (con su permiso); si trajo datos, la respuesta empieza de nuevo con ellos.
                : await RunActionAsync(result, request, chat.Island, Stream, () =>
                {
                    lock (pending) pending.Clear(); // lo que quedaba de la respuesta de antes no va a la nueva
                    chat.Streaming = "";
                    chat.Show(true);
                }, cancel);
            chat.Streaming = null;
            if (cancel.IsCancellationRequested)
            {
                live?.Finish();
                chat.Show(false);
                return;
            }
            void Show()
            {
                if (cancel.IsCancellationRequested) return;
                chat.Log.Add(new ChatTurn(false, reply, _settings.ShowWhoAnswered ? result.By?.Label : null));
                chat.Show(false);
                if (result is { Failed: false, Task: { } task }) _ = OfferTaskAsync(task);
            }
            // Ya se está leyendo mientras llegaba: el final sale ahora (o cuando suene la primera frase).
            if (live?.Finish() == true)
            {
                if (!result.Failed)
                {
                    bool waiting;
                    lock (pending) waiting = speaking;
                    if (waiting) whenVoice = Show;
                    else Show();
                    return;
                }
                _readAloud?.Stop(); // lo que alcanzó a decir de una respuesta que falló, no sigue: se lee el error
            }
            ReadAloudIfOn(result, reply, Show);
        });
    }

    string IConsoleApp.ChatModel => ModelLabel(_settings.IslandModel);
    bool IConsoleApp.ReadAloud => _settings.ReadAloud;
    void IConsoleApp.Post(Action action) => Dispatcher.UIThread.Post(action);
}
