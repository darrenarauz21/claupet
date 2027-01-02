using System.Diagnostics;

namespace Claupet.Tests;

/// <summary>Preguntar a cualquier agente y crear con él un tema. Los agentes son falsos: contestan lo que de verdad escribió cada uno.</summary>
[Collection("Assistant.External")]
public sealed class AgentAskTests : IDisposable
{
    const string Theme = """{ "name": "Otoño", "light": { "accent": "#B4602A" }, "dark": { "accent": "#E59A5C" } }""";
    static string Quoted(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    // Respuestas de codex exec --json (0.179), copilot (1.0.105) y opencode run --format json (2.2.7).
    static string CodexSays(string text) => $$$"""
        {"type":"thread.started","thread_id":"01a2cf07-c969-79b3-9b91-9a183d2e48c4"}
        {"type":"turn.started"}
        {"type":"item.completed","item":{"id":"item_0","type":"reasoning","text":"pensando"}}
        {"type":"item.completed","item":{"id":"item_1","type":"agent_message","text":{{{Quoted(text)}}}}}
        {"type":"turn.completed","usage":{"input_tokens":2476,"cached_input_tokens":0,"output_tokens":622,"reasoning_output_tokens":0}}
        """;
    const string CodexSignedOut = """
        {"type":"thread.started","thread_id":"01a2cf07-c969-79b3-9b91-9a183d2e48c4"}
        {"type":"turn.started"}
        {"type":"error","message":"Your access token could not be refreshed because your refresh token has expired. Please log out and sign in again."}
        {"type":"turn.failed","error":{"message":"Your access token could not be refreshed because your refresh token has expired. Please log out and sign in again."}}
        """;
    const string CopilotDenied = "Error: Access denied by policy settings (Request ID: 0)\n\nYour Copilot CLI policy setting may be preventing access. This can happen when:\n  • Your organization has restricted Copilot access\n";
    static string OpenCodeSays(params string[] parts) => """{"type":"step_start","timestamp":1,"sessionID":"ses_1","part":{"id":"prt_1","type":"step-start"}}""" + "\n"
        + string.Join("\n", parts.Select(p => $$$"""{"type":"text","timestamp":2,"sessionID":"ses_1","part":{"id":"prt_2","type":"text","text":{{{Quoted(p)}}}}}"""));
    const string OpenCodeLimit = """
        {"type":"step_start","timestamp":1,"sessionID":"ses_1","part":{"id":"prt_1","type":"step-start"}}
        {"type":"error","timestamp":2,"sessionID":"ses_1","error":{"type":"provider.free-limit","message":"Free usage limit reached. Connect a provider or subscribe to OpenCode Go to keep going, or switch models.","status":429}}
        """;
    static string GeminiSays(string text) => $$"""
        Loaded cached credentials.
        {
          "session_id": "1",
          "response": {{Quoted(text)}},
          "stats": { "models": {} }
        }
        """;

    const string CodexCatalog = """
        {"models":[
          {"slug":"lite","display_name":"Lite","visibility":"list","priority":8,"supported_reasoning_levels":[{"effort":"low"},{"effort":"medium"}]},
          {"slug":"best","display_name":"Best","visibility":"list","priority":1,"supported_reasoning_levels":[{"effort":"low"},{"effort":"medium"},{"effort":"high"}]},
          {"slug":"review","display_name":"Review","visibility":"hide","priority":0},
          {"slug":"--mal","display_name":"Mal","visibility":"list","priority":0}]}
        """;

    // Gemini CLI 0.74 sin sesión: el aviso y, por la salida de error, el JSON.
    const string GeminiSignedOut = """
        Warning: True color (24-bit) support not detected. Using a terminal with true color enabled will result in a better visual experience.
        {
          "session_id": "aae7e311-e1d5-4c0e-9d94-e8e0a6ab6003",
          "error": { "type": "Error", "message": "Invalid auth method selected.", "code": 41 }
        }
        """;

    readonly TempDir _dir = new();
    readonly Func<AgentBrain?>? _agent = Assistant.Agent;
    readonly string _folder = CustomThemes.Folder;
    readonly (Func<string, string?>, Func<ProcessStartInfo, string, TimeSpan, CancellationToken, Task<ProcessRun.Result?>>, Func<IReadOnlyList<string>>) _before =
        (AgentAsk.Find, AgentAsk.Run, AgentAsk.Installed);
    /// <summary>Lo que se le pidió a cada agente: con qué argumentos y qué texto.</summary>
    readonly List<(ProcessStartInfo Start, string Input)> _asked = [];
    /// <summary>Sus ajustes de un solo uso, como estaban mientras respondía: después se borran.</summary>
    readonly List<(string Path, string Text)> _written = [];

    public AgentAskTests()
    {
        CustomThemes.Folder = _dir.Path;
        AgentAsk.Forget();
    }

    public void Dispose()
    {
        (AgentAsk.Find, AgentAsk.Run, AgentAsk.Installed) = _before;
        CustomThemes.Folder = _folder;
        Assistant.Agent = _agent;
        AgentAsk.Forget();
        _dir.Dispose();
    }

    /// <summary>Solo estos agentes instalados, y lo que escribe cada uno en cada pregunta (la última se repite).</summary>
    void Only(params (string Kind, ProcessRun.Result[] Answers)[] agents)
    {
        var count = new Dictionary<string, int>();
        AgentAsk.Installed = () => [.. agents.Select(a => a.Kind)];
        AgentAsk.Find = kind => agents.Any(a => a.Kind == kind) ? "/programas/" + kind : null;
        AgentAsk.Run = (start, input, _, cancel) =>
        {
            cancel.ThrowIfCancellationRequested();
            var kind = Path.GetFileName(start.FileName);
            var args = string.Join(" ", start.ArgumentList);
            if (args == "debug models") return Task.FromResult<ProcessRun.Result?>(Ok(CodexCatalog));
            if (args == "features list") return Task.FromResult<ProcessRun.Result?>(_features);
            _asked.Add((start, input));
            foreach (var path in start.ArgumentList.Where(a => a.EndsWith(".toml", StringComparison.Ordinal)).Distinct().Append(start.Environment.TryGetValue("OPENCODE_CONFIG", out var own) ? own : null))
                if (File.Exists(path)) _written.Add((path, File.ReadAllText(path)));
            var answers = agents.Single(a => a.Kind == kind).Answers;
            var turn = count[kind] = count.GetValueOrDefault(kind) + 1;
            return Task.FromResult<ProcessRun.Result?>(answers[Math.Min(turn, answers.Length) - 1]);
        };
    }

    /// <summary>Lo que dice Codex que tiene.</summary>
    ProcessRun.Result _features = Ok("shell_tool    stable   true\nunified_exec  stable   true\nmulti_agent   stable   true\n");

    static ProcessRun.Result Ok(string output) => new(0, output, "", false);
    static ProcessRun.Result Fail(string output, string error = "") => new(1, output, error, false);

    [Fact]
    public async Task SinClaudeCodeElTemaLoHaceElAgenteInstalado()
    {
        Only((AgentKinds.Codex, [Ok(CodexSays(Theme))]));
        var (theme, error, _) = await CustomThemes.CreateAsync("otoño", new AppSettings());
        Assert.Null(error);
        Assert.Equal("Otoño", theme?.Name);
    }

    [Fact]
    public async Task ElPedidoVaPorLaEntradaSinHerramientasYEnUnaCarpetaVacia()
    {
        const string phrase = "otoño & calc.exe";
        foreach (var (kind, says, closed) in new (string, string, string[])[]
        {
            (AgentKinds.Codex, CodexSays(Theme), ["--sandbox read-only", "approval_policy=never", "web_search=disabled", "--disable shell_tool", "--disable unified_exec", "--disable multi_agent", "--ignore-user-config", "--ephemeral"]),
            (AgentKinds.Copilot, Theme, ["--available-tools=claupet-ninguna", "--disable-builtin-mcps", "--no-custom-instructions"]),
            (AgentKinds.Gemini, GeminiSays(Theme), ["--approval-mode default", "-e none", "--skip-trust", "--policy", "--admin-policy"]),
            (AgentKinds.OpenCode, OpenCodeSays(Theme), ["--agent claupet-respuesta", "--standalone"]),
        })
        {
            _asked.Clear();
            Only((kind, [Ok(says)]));
            var (theme, error, _) = await CustomThemes.CreateAsync(phrase, new AppSettings());
            Assert.Null(error);
            Assert.Equal("#B4602A", CustomThemes.Hex(theme!.Light.Accent));
            var (start, input) = Assert.Single(_asked);
            var args = string.Join(" ", start.ArgumentList);
            Assert.All(closed, c => Assert.Contains(c, args));
            Assert.Contains(phrase, input);
            Assert.DoesNotContain("calc", args);
            Assert.Empty(Directory.EnumerateFileSystemEntries(start.WorkingDirectory));
        }
    }

    [Fact]
    public async Task GeminiYOpenCodeQuitanLasHerramientasConSusAjustesDeUnSoloUso()
    {
        Only((AgentKinds.OpenCode, [Ok(OpenCodeSays("hola"))]), (AgentKinds.Gemini, [Ok(GeminiSays("hola"))]));
        Assert.Equal("hola", (await AgentAsk.AskAsync(AgentKinds.OpenCode, "x")).Text);
        Assert.Contains("\"effect\": \"deny\"", _written[0].Text);
        Assert.Equal("hola", (await AgentAsk.AskAsync(AgentKinds.Gemini, "x")).Text);
        Assert.Contains("toolName = \"*\"\ndecision = \"deny\"\npriority = 998", _written[1].Text.ReplaceLineEndings("\n"));
        Assert.Contains("mcpName = \"*\"", _written[1].Text);
    }

    [Fact]
    public async Task LosAjustesDeUnSoloUsoSeBorranAlTerminarTambienSiFalla()
    {
        Only((AgentKinds.Gemini, [Ok(GeminiSays("hola"))]), (AgentKinds.OpenCode, [Fail(OpenCodeLimit)]));
        var left = Path.Combine(Assistant.WorkDir, "gemini.toml"); // de un cierre a medias
        Directory.CreateDirectory(Assistant.WorkDir);
        File.WriteAllText(left, "{}");
        File.SetLastWriteTimeUtc(left, DateTime.UtcNow.AddDays(-1));
        await AgentAsk.AskAsync(AgentKinds.Gemini, "x");
        Assert.True((await AgentAsk.AskAsync(AgentKinds.OpenCode, "x")).Failed);
        var run = AgentAsk.Run;
        using var cancel = new CancellationTokenSource();
        AgentAsk.Run = async (start, input, limit, token) => { await run(start, input, limit, token); cancel.Cancel(); token.ThrowIfCancellationRequested(); return null; };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AgentAsk.AskAsync(AgentKinds.Gemini, "x", cancel: cancel.Token));

        // Uno por pregunta: dos a la vez no se pisan.
        Assert.Equal(3, _written.Select(w => w.Path).Distinct().Count());
        Assert.All(_written, w => Assert.False(File.Exists(w.Path), w.Path));
        Assert.False(File.Exists(left));
    }

    [Theory]
    [InlineData(1, "")] // no se pudo saber qué tiene
    [InlineData(0, "otra_cosa  stable  true\n")] // no está lo que habría que apagar
    public async Task CodexNoRespondeSiNoSeLePuedeQuitarElPoderEjecutar(int exit, string features)
    {
        Only((AgentKinds.Codex, [Ok(CodexSays(Theme))]));
        _features = new(exit, features, "", false);
        var (theme, error, _) = await CustomThemes.CreateAsync("otoño", new AppSettings());
        Assert.Null(theme);
        Assert.Equal(L.T("No se pudo comprobar que {0} responda sin herramientas. Actualícelo o elija otro agente.", "Codex"), error);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task CopilotNoHeredaElPermisoParaTodo()
    {
        var before = Environment.GetEnvironmentVariable("COPILOT_ALLOW_ALL");
        try
        {
            Environment.SetEnvironmentVariable("COPILOT_ALLOW_ALL", "true");
            Only((AgentKinds.Copilot, [Ok("hola")]));
            Assert.Equal("hola", (await AgentAsk.AskAsync(AgentKinds.Copilot, "x")).Text);
            Assert.False(_asked[0].Start.Environment.ContainsKey("COPILOT_ALLOW_ALL"));
        }
        finally { Environment.SetEnvironmentVariable("COPILOT_ALLOW_ALL", before); }
    }

    /// <summary>Gemini CLI solo acepta ajustes de sistema de un administrador: los de la empresa se dejan como están.</summary>
    [Fact]
    public async Task LosAjustesDeLaEmpresaParaGeminiNoSeCambian()
    {
        const string variable = "GEMINI_CLI_SYSTEM_SETTINGS_PATH";
        var before = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, "/empresa/settings.json");
            Only((AgentKinds.Gemini, [Ok(GeminiSays("hola"))]));
            Assert.Equal("hola", (await AgentAsk.AskAsync(AgentKinds.Gemini, "x")).Text);
            Assert.Equal("/empresa/settings.json", _asked[0].Start.Environment[variable]);
        }
        finally { Environment.SetEnvironmentVariable(variable, before); }
    }

    [Fact]
    public async Task SinSesionIniciadaSigueElSiguienteYSeDice()
    {
        Only((AgentKinds.Codex, [Fail(CodexSignedOut)]), (AgentKinds.Copilot, [Fail("", CopilotDenied)]), (AgentKinds.OpenCode, [Ok(OpenCodeSays(Theme[..20], Theme[20..]))]));
        var (theme, error, note) = await CustomThemes.CreateAsync("otoño", new AppSettings());
        Assert.Null(error);
        Assert.NotNull(theme);
        Assert.Equal("Codex no tiene la sesión iniciada: el tema se hizo con OpenCode.", note);
    }

    [Fact]
    public async Task ElAgenteElegidoNoSeCambiaPorOtroYSuErrorDiceQueHacer()
    {
        Only((AgentKinds.Codex, [Fail(CodexSignedOut)]), (AgentKinds.OpenCode, [Ok(OpenCodeSays(Theme))]));
        var (theme, error, _) = await CustomThemes.CreateAsync("otoño", new AppSettings { ThemeAgent = AgentKinds.Codex });
        Assert.Null(theme);
        Assert.Contains("codex login", error);
        Assert.Single(_asked);

        (_, error, _) = await CustomThemes.CreateAsync("otoño", new AppSettings { ThemeAgent = AgentKinds.Gemini });
        Assert.Contains("Gemini CLI", error);
    }

    [Fact]
    public async Task UnLimiteDeUsoNoGastaOtroAgente()
    {
        Only((AgentKinds.OpenCode, [Fail(OpenCodeLimit)]), (AgentKinds.Codex, [Ok(CodexSays(Theme))]));
        var (theme, error, _) = await CustomThemes.CreateAsync("otoño", new AppSettings());
        Assert.Null(theme);
        Assert.StartsWith("OpenCode: Free usage limit reached", error);
        Assert.Single(_asked);
    }

    [Theory]
    [InlineData("Claro: uso {acento} cálido.\n```json\n@\n```\nEspero que le guste {mucho}.")]
    [InlineData("{\"pensando\": true}\n@")]
    public async Task ElTextoAlrededorDelJsonNoEstorba(string shape)
    {
        Only((AgentKinds.OpenCode, [Ok(OpenCodeSays(shape.Replace("@", Theme)))]));
        var (theme, error, _) = await CustomThemes.CreateAsync("otoño", new AppSettings());
        Assert.Null(error);
        Assert.Equal("Otoño", theme?.Name);
        Assert.Single(_asked);
    }

    [Fact]
    public async Task UnJsonCortadoSePideOtraVezUnaSola()
    {
        Only((AgentKinds.Codex, [Ok(CodexSays(Theme[..60])), Ok(CodexSays(Theme))]));
        var (theme, error, note) = await CustomThemes.CreateAsync("otoño", new AppSettings());
        Assert.Null(error);
        Assert.NotNull(theme);
        Assert.Null(note);
        Assert.Equal(2, _asked.Count);
        Assert.Contains("venía incompleto", _asked[1].Input);

        _asked.Clear();
        Only((AgentKinds.Codex, [Ok(CodexSays("No puedo."))]));
        (theme, error, _) = await CustomThemes.CreateAsync("otoño", new AppSettings());
        Assert.Null(theme);
        Assert.NotNull(error);
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public async Task LaCalidadSeTraduceSinNombresDeModelos()
    {
        Only((AgentKinds.Codex, [Ok("")]));
        Assert.Equal(["best", "lite"], (await AgentAsk.ModelsAsync(AgentKinds.Codex)).Select(m => m.Id));
        Assert.Equal([new("best", "low"), new("lite", "low")], await AgentAsk.PicksAsync(AgentKinds.Codex, 0));
        Assert.Equal([new("best", "high"), new("lite")], await AgentAsk.PicksAsync(AgentKinds.Codex, 2));
        Assert.Equal([new("auto", Tier: "intelligence")], await AgentAsk.PicksAsync(AgentKinds.Copilot, 2));
        Assert.Equal([new()], await AgentAsk.PicksAsync(AgentKinds.OpenCode, 2));
    }

    [Fact]
    public async Task UnModeloElegidoVaTalCualYUnoRaroNoLlega()
    {
        Only((AgentKinds.Codex, [Ok(CodexSays(Theme))]));
        await CustomThemes.CreateAsync("otoño", new AppSettings { ThemeModel = "lite" });
        Assert.Contains("-m lite", string.Join(" ", _asked.Single().Start.ArgumentList));
        _asked.Clear();
        var (theme, error, _) = await CustomThemes.CreateAsync("otoño", new AppSettings { ThemeModel = "--yolo" });
        Assert.Null(theme);
        Assert.NotNull(error);
        Assert.Empty(_asked);
    }

    [Theory]
    [InlineData("lite", true)]
    [InlineData("lite\n", false)] // «$» aceptaba el salto de línea del final
    [InlineData("lite\r\n", false)]
    [InlineData("--yolo", false)]
    public async Task UnNombreDeModeloEsUnaSolaPalabra(string model, bool valid)
    {
        Assert.Equal((valid, valid), (AgentAsk.ValidModel(model), Launcher.IsValid(model)));
        if (!valid) Assert.Equal(L.T("Modelo inválido: «{0}».", model), (await Assistant.AskPlainAsync("x", model, null, default)).Error);
    }

    [Fact]
    public async Task CrearUnTemaConClaudeCodeVaSinHerramientasYLosDemasPedidosSiguenIgual()
    {
        static string Args(AssistantRequest request) => string.Join("|", Assistant.Arguments(request, "s.txt"));
        var ask = CustomThemes.Ask;
        try
        {
            AssistantRequest? sent = null;
            CustomThemes.Ask = (request, _) => { sent = request; return Task.FromResult(new AssistantResult(Theme, null, null, null, null)); };
            Only((AgentKinds.Claude, []));
            Assert.NotNull((await CustomThemes.CreateAsync("otoño", new AppSettings())).Theme);
            Assert.Contains("|--tools||--permission-mode|dontAsk|--permission-prompts|none", Args(sent!));
            Assert.DoesNotContain("Web", Args(sent!));
            Assert.DoesNotContain("--allowedTools", Args(sent!));
        }
        finally { CustomThemes.Ask = ask; }
        Assert.Contains("|--tools|WebSearch,WebFetch|--allowedTools|WebSearch,WebFetch|--permission-mode|dontAsk", Args(new() { Prompt = "x" }));
        Assert.Contains("|--tools|Read,Glob,Grep|--allowedTools|Read,Glob,Grep|--add-dir|", Args(new() { Prompt = "", File = _dir.Path }));
    }

    [Fact]
    public void LeeLosModelosDeLaAyudaDeCadaUno()
    {
        Assert.Equal(["claude-sonnet-5.5", "gpt-6.1-sol"], AgentAsk.CopilotModels("""
              `logLevel`: log level
                - "no"

              `model`: AI model to use for Copilot CLI; can be changed with /model command or --model flag option.
                - "claude-sonnet-5.5"
                - "gpt-6.1-sol"

              `contextTier`: context window tier (e.g., "default" or "long_context").
                - Can also be set with --context flag
            """).Select(m => m.Id));
        Assert.Equal(["opencode/big-pickle", "anthropic/claude"], AgentAsk.OpenCodeModels("opencode/big-pickle\r\nanthropic/claude\r\n\r\n").Select(m => m.Id));
        Assert.Empty(AgentAsk.CodexModels("no es json"));
    }

    [Theory]
    [InlineData("Claude AI usage limit reached for this model.", AskProblem.Other)]
    [InlineData("There's an issue with the selected model (fable). It may not exist or you may not have access to it.", AskProblem.Model)]
    [InlineData("Invalid API key · Please run /login", AskProblem.SignIn)]
    [InlineData("Please set an Auth method in your settings.json", AskProblem.SignIn)]
    [InlineData("Error: Access denied by policy settings", AskProblem.Denied)]
    [InlineData("socket hang up", AskProblem.Other)]
    internal void CadaFalloTieneSuClase(string error, AskProblem problem) => Assert.Equal(problem, AgentAsk.Classify(error));

    [Fact]
    public void PrimeroClaudeYLosDemasPorSuUltimoUso()
    {
        AgentAsk.Installed = () => [AgentKinds.Codex, AgentKinds.Copilot, AgentKinds.Claude];
        var settings = new AppSettings { Agents = [new() { Kind = AgentKinds.Codex }, new() { Kind = AgentKinds.Copilot }] };
        Assert.Equal([AgentKinds.Claude, AgentKinds.Copilot, AgentKinds.Codex],
            AgentAsk.Order(settings, a => DateTimeOffset.UnixEpoch.AddDays(a.Kind == AgentKinds.Copilot ? 2 : 1)));
    }

    [Fact]
    public void LaTarjetaDeCrearDejaElegirAgenteYModelo()
    {
        var rows = SettingsPages.Build(new SettingsState { CustomThemesHere = true, ThemeAgent = "Automático · Codex", ThemeModel = "Según la calidad", ThemeByClaude = false })
            .Single(p => p.Id == "apariencia").Rows;
        Assert.Equal([SettingsPages.ThemeAgentKey, SettingsPages.ThemeModelKey, SettingsPages.ThemeQualityKey],
            rows.Where(r => r.Kind == RowKind.Choice).Select(r => r.Key).Where(k => k.StartsWith("tema-", StringComparison.Ordinal) && k != SettingsPages.ThemeModeKey));
        Assert.DoesNotContain(rows, r => r.Key == SettingsPages.ThemeAgentKey && r.Kind != RowKind.Choice);
        // Con Claude Code solo, no hay agente que elegir.
        Assert.DoesNotContain(SettingsPages.Build(new SettingsState { CustomThemesHere = true }).Single(p => p.Id == "apariencia").Rows, r => r.Key == SettingsPages.ThemeAgentKey);
    }

    // ── El asistente (chat, isla y títulos) con otro agente ──────────────────────────────────

    static AppSettings With(string? agent, string? model = null)
    {
        var settings = new AppSettings { AssistantAgent = agent, AssistantAgentModel = model };
        Assistant.Agent = () => AssistantAgents.Brain(settings);
        return settings;
    }

    static AssistantRequest Chat(string prompt) => new() { Prompt = prompt, Voice = AssistantVoice.Mascot, Model = "haiku" };

    public static TheoryData<string, string> Recorded => new()
    {
        { AgentKinds.Codex, CodexSays("El Nilo **mide** 6650 km.") },
        { AgentKinds.Gemini, GeminiSays("El Nilo **mide** 6650 km.") },
        { AgentKinds.Copilot, "El Nilo **mide** 6650 km.\n" },
        { AgentKinds.OpenCode, OpenCodeSays("El Nilo ", "**mide** 6650 km.") },
    };

    [Theory]
    [MemberData(nameof(Recorded))]
    public async Task SinClaudeCodeElChatLoRespondeElAgenteInstalado(string kind, string output)
    {
        Only((kind, [Ok(output)]));
        var shown = "";
        var result = await Answers.AskAsync(Chat("¿cuál es el río más largo & caudaloso?") with { History = [new(true, "hola"), new(false, "¡Hola!")] }, With(null), t => shown += t);
        Assert.Null(result.Error);
        Assert.Equal(("El Nilo mide 6650 km.", "El Nilo mide 6650 km."), (result.Text, shown.Trim()));
        Assert.Equal(Engine.Cloud, result.By!.Engine);
        Assert.StartsWith("Nube · " + AgentKinds.Label(kind), result.By.Label);
        // Todo por la entrada: las instrucciones, lo anterior y la pregunta. El modelo de Claude Code no se le pasa.
        var (start, input) = Assert.Single(_asked);
        Assert.Contains("<user>\nhola\n</user>\n<assistant>\n¡Hola!\n</assistant>", input.ReplaceLineEndings("\n"));
        Assert.EndsWith("¿cuál es el río más largo & caudaloso?", input);
        Assert.DoesNotContain(start.ArgumentList, a => a.Contains("haiku") || a.Contains("caudaloso"));
    }

    [Fact]
    public async Task LasTareasYLasAccionesSiguenLasMismasReglas()
    {
        Only((AgentKinds.Codex, [Ok(CodexSays("[TAREA] Instala Node\nVa, lo abro."))]));
        With(AgentKinds.Codex);
        Assert.Equal("Instala Node", (await Assistant.AskAsync(Chat("instala node"))).Task?.Prompt);
    }

    [Fact]
    public async Task SiFaltaOPideSesionDiceCualYQueHacer()
    {
        Only((AgentKinds.Codex, [Fail(CodexSignedOut)]), (AgentKinds.Gemini, [Fail("", GeminiSignedOut)]));
        foreach (var (kind, command) in new[] { (AgentKinds.Codex, "codex login"), (AgentKinds.Gemini, "gemini") })
        {
            var signedOut = await Answers.AskAsync(Chat("¿quién pintó Las Meninas?"), With(kind));
            Assert.Equal(AskProblem.SignIn, signedOut.Problem);
            Assert.Contains(AgentKinds.Label(kind), signedOut.Error);
            Assert.Contains($"«{command}»", signedOut.Error);
        }
        var missing = await Answers.AskAsync(Chat("¿quién pintó Las Meninas?"), With(AgentKinds.Copilot));
        Assert.Equal(AskProblem.Missing, missing.Problem);
        Assert.Contains("Copilot CLI", missing.Error);
    }

    [Fact]
    public async Task UsaElModeloElegidoOElSiguienteQueLaCuentaTenga()
    {
        Only((AgentKinds.Codex, [Ok(CodexSays("hola"))]));
        With(AgentKinds.Codex, "best");
        Assert.Equal("Codex · best", (await Assistant.AskAsync(Chat("di algo"))).Model);
        Assert.Contains("best", _asked[0].Start.ArgumentList);

        _asked.Clear();
        Only((AgentKinds.Codex, [Fail("""{"type":"turn.failed","error":{"message":"The requested model is not available for your account."}}"""), Ok(CodexSays("hola"))]));
        With(AgentKinds.Codex);
        Assert.Equal("Codex · lite", (await Assistant.AskAsync(Chat("di algo"))).Model);
        Assert.Equal(2, _asked.Count);
    }

    [Fact]
    public async Task DeUnArchivoSoloElTexto()
    {
        Only((AgentKinds.Gemini, [Ok(GeminiSays("Es una lista.\n\nTiene tres cosas."))]));
        With(AgentKinds.Gemini);
        var text = await Assistant.AskAsync(new AssistantRequest { Prompt = "", Voice = AssistantVoice.Island, File = _dir.Write("lista.txt", "pan, leche, peras") });
        Assert.Null(text.Error);
        Assert.Contains("pan, leche, peras", _asked[0].Input);
        File.WriteAllBytes(_dir["datos.xlsx"], [0x50, 0x4B, 0, 0]);
        Assert.Contains("datos.xlsx", (await Assistant.AskAsync(new AssistantRequest { Prompt = "", File = _dir["datos.xlsx"] })).Error);
        Assert.Single(_asked); // no se le preguntó
    }

    /// <summary>«Automático» mide la pregunta, como con Claude Code, y se lo pide a cada uno a su manera.</summary>
    [Theory]
    [InlineData("hola", "low", "efficiency", "flash", "esfuerzo bajo")]
    [InlineData("explica qué es un puntero", "medium", "balance", "pro", "esfuerzo medio")]
    [InlineData("diseña la arquitectura de una tienda", "high", "intelligence", "pro", "esfuerzo alto")]
    public async Task ElAutomaticoMideLaPregunta(string prompt, string effort, string tier, string gemini, string label)
    {
        async Task<(IList<string> Args, string By)> AskAsync(string kind, string output, string? model = null)
        {
            _asked.Clear();
            Only((kind, [Ok(output)]));
            var reply = await Answers.AskAsync(Chat(prompt), With(kind, model));
            Assert.Null(reply.Error);
            return (Assert.Single(_asked).Start.ArgumentList, reply.By!.Label);
        }
        var codex = await AskAsync(AgentKinds.Codex, CodexSays("listo"));
        Assert.EndsWith(label, codex.By);
        if (effort != "low") Assert.Contains("model_reasoning_effort=" + effort, codex.Args);
        var copilot = await AskAsync(AgentKinds.Copilot, "listo");
        Assert.Contains(tier, copilot.Args);
        Assert.EndsWith(label, copilot.By);
        var google = await AskAsync(AgentKinds.Gemini, GeminiSays("listo"));
        Assert.Contains(gemini, google.Args);
        Assert.DoesNotContain("esfuerzo", google.By);
        Assert.DoesNotContain("esfuerzo", (await AskAsync(AgentKinds.OpenCode, OpenCodeSays("listo"))).By);
        // Con un modelo elegido, ese y sin tocar el esfuerzo.
        var chosen = await AskAsync(AgentKinds.Codex, CodexSays("listo"), "best");
        Assert.DoesNotContain(chosen.Args, a => a.StartsWith("model_reasoning_effort"));
        Assert.DoesNotContain("esfuerzo", chosen.By);
    }

    string Binary(string name, int size = 4)
    {
        File.WriteAllBytes(_dir[name], [0x89, 0x50, .. new byte[size - 2]]);
        return _dir[name];
    }

    /// <summary>Corre la pregunta y devuelve la carpeta de las copias y lo que tenía mientras el agente respondía.</summary>
    async Task<(AssistantResult Result, string? Folder, string[] Names)> WithFiles(string kind, string answer, params string[] files)
    {
        Only((kind, [Ok(answer)]));
        With(kind);
        var (run, folder, names) = (AgentAsk.Run, (string?)null, Array.Empty<string>());
        AgentAsk.Run = (start, input, limit, cancel) =>
        {
            folder = Directory.CreateDirectory(Assistant.WorkDir).EnumerateDirectories("adjuntos-*").SingleOrDefault()?.FullName;
            if (folder is not null) names = [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order()];
            return run(start, input, limit, cancel);
        };
        var result = await Assistant.AskAsync(new AssistantRequest { Prompt = "¿qué ves?", Voice = AssistantVoice.Island, File = files[0], Files = files });
        return (result, folder, names);
    }

    [Theory]
    [MemberData(nameof(Recorded))]
    public async Task UnaImagenVaComoCopiaConNombreFijoYSeBorra(string kind, string output)
    {
        var (result, folder, names) = await WithFiles(kind, output, Binary("mi foto & calc 100%.PNG"));
        Assert.Null(result.Error);
        Assert.Equal(["adjunto-1.png"], names);
        Assert.False(Directory.Exists(folder));
        var (start, input) = Assert.Single(_asked);
        var copy = Path.Combine(folder!, "adjunto-1.png");
        Assert.DoesNotContain(start.ArgumentList, a => a.Contains("calc"));
        if (kind == AgentKinds.Gemini)
        {
            // Lee, y solo de la carpeta donde corre.
            Assert.Equal(folder, start.WorkingDirectory);
            Assert.Contains("adjunto-1.png", input);
            var policy = Assert.Single(_written).Text;
            Assert.Contains("toolName = \"read_file\"", policy);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(policy, "\"allow\""));
            Assert.Contains("toolName = \"*\"", policy);
        }
        else
        {
            Assert.NotEqual(folder, start.WorkingDirectory);
            Assert.Contains(start.ArgumentList, a => a == copy || a == "--image=" + copy);
        }
    }

    [Fact]
    public async Task SinAdjuntosGeminiNoPuedeNiLeer()
    {
        await WithFiles(AgentKinds.Gemini, GeminiSays("Listo."), _dir.Write("nota.txt", "hola"));
        Assert.DoesNotContain("allow", Assert.Single(_written).Text);
    }

    [Theory]
    [InlineData(AgentKinds.Codex, false)]
    [InlineData(AgentKinds.Copilot, false)]
    [InlineData(AgentKinds.Gemini, true)]
    [InlineData(AgentKinds.OpenCode, true)]
    public async Task UnPdfSoloAQuienLoLee(string kind, bool reads)
    {
        var output = kind == AgentKinds.Gemini ? GeminiSays("Es un contrato.") : OpenCodeSays("Es un contrato.");
        var (result, _, _) = await WithFiles(kind, output, Binary("doc.pdf"));
        Assert.Equal(reads ? 1 : 0, _asked.Count);
        if (reads) Assert.Null(result.Error);
        else Assert.Contains(AgentKinds.Label(kind) + " no puede leer archivos PDF", result.Error);
    }

    [Fact]
    public async Task VariosAdjuntosVanTodosYElDemasiadoGrandeSeDice()
    {
        var (_, _, names) = await WithFiles(AgentKinds.Copilot, "Dos cosas.", Binary("a.png"), _dir.Write("b.txt", "peras"), Binary("c.jpg"));
        Assert.Equal(["adjunto-1.png", "adjunto-2.jpg"], names);
        Assert.Contains("peras", _asked[0].Input);
        _asked.Clear();
        var (big, _, _) = await WithFiles(AgentKinds.Copilot, "x", Binary("grande.png", (int)AgentFiles.MaxBytes + 1));
        Assert.Contains("grande.png", big.Error);
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task DeUnaCarpetaVanLosNombresYSuLeeme()
    {
        _dir.Write("proyecto/README.md", "Un juego de naves.");
        _dir.Write("proyecto/src/nave.cs", "class Secreto { }");
        _dir.Write("proyecto/node_modules/x/index.js", "");
        _dir.Write("proyecto/.env", "CLAVE=1");
        var (result, folder, _) = await WithFiles(AgentKinds.Codex, CodexSays("Es un juego."), _dir["proyecto"]);
        Assert.Null(result.Error);
        Assert.Null(folder);
        var input = _asked[0].Input;
        Assert.Contains("src/nave.cs", input);
        Assert.Contains("Un juego de naves.", input);
        foreach (var hidden in new[] { "Secreto", ".env", "CLAVE", "index.js" }) Assert.DoesNotContain(hidden, input);
    }

    /// <summary>Con Claude Code instalado nada cambia, aunque otro agente se use más.</summary>
    [Fact]
    public void ClaudeCodeSigueRespondiendoSiEstaInstalado()
    {
        AgentAsk.Installed = () => [AgentKinds.Claude];
        Assert.Equal((AgentKinds.Claude, ""), (AssistantAgents.For(new()), AssistantAgents.Label(new())));
        AgentAsk.Installed = () => [AgentKinds.Claude, AgentKinds.Codex];
        Assert.Null(AssistantAgents.Brain(new()));
        Assert.Null(AssistantAgents.ModelLabel(new()));
        Assert.Equal("Codex · best", AssistantAgents.ModelLabel(new() { AssistantAgent = AgentKinds.Codex, AssistantAgentModel = "best" }));
        AgentAsk.Installed = () => [];
        Assert.Equal(AgentKinds.Claude, AssistantAgents.For(new()));
        Assert.Equal(AgentKinds.Claude, AssistantAgents.For(new() { AssistantAgent = "otro" }));
    }

    [Fact]
    public void LosAjustesOfrecenElAgenteSoloSiHayOtro()
    {
        string[] Keys(SettingsState s) => [.. SettingsPages.Build(s).Single(p => p.Id == "asistente").Rows.Select(r => r.Key)];
        Assert.DoesNotContain("assistant-agent", Keys(new() { Chat = true }));
        var other = Keys(new() { Chat = true, AssistantAgent = "Codex", AssistantAgentModel = "best" });
        Assert.Contains("assistant-agent", other);
        Assert.Contains("assistant-model", other);
        Assert.DoesNotContain("account", other); // la cuenta es de Claude Code
    }
}
