using System.Text.Json;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Claupet;

namespace Claupet.Tests;

/// <summary>
/// Los pasos MCP en la Terminal: su nombre (las herramientas de Claupet y de los contratos con nombre propio, las de una
/// extensión con lo que dice su servidor), sus datos sin nada secreto, lo que tardaron y el grupo que se resume al terminar.
/// </summary>
[Collection(nameof(PasosMcpTests))] // el catálogo es uno solo para todo el proceso
public sealed class PasosMcpTests
{
    static JsonElement Input(object value) => JsonSerializer.SerializeToElement(value);

    static string Use(string id, string tool, object input) =>
        JsonSerializer.Serialize(new { type = "assistant", message = new { id = "m-" + id, content = new object[] { new { type = "tool_use", id, name = tool, input } } } });

    static string Result(string id, string text, bool error = false) =>
        JsonSerializer.Serialize(new { type = "user", message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, is_error = error, content = text } } } });

    /// <summary>Un catálogo con el servidor del Editor de video, que contesta sin abrir ningún programa.</summary>
    static (TempDir Dir, List<string> Asked) Editor(Dictionary<string, McpToolInfo>? tools = null)
    {
        // Una pregunta de la prueba anterior que no ha terminado se contaría en esta.
        Until(() => !McpToolCatalog.Busy);
        var dir = new TempDir();
        var asked = new List<string>();
        McpToolCatalog.File = dir["mcp.json"];
        McpToolCatalog.Sources = () => [new McpSource("tutorial-editor", "Editor de video", "claupet.editor-video@1.2.0",
            new McpServer("tutorial-editor", "stdio", "node", [], new Dictionary<string, string>(), null, new Dictionary<string, string>(), "claupet.editor-video"))];
        McpToolCatalog.Ask = (server, _) =>
        {
            lock (asked) asked.Add(server.Name);
            return Task.FromResult<Dictionary<string, McpToolInfo>?>(tools ?? new()
            {
                ["voice_settings"] = new(null, "Lee o cambia cómo suena la voz, guardado en guion.json: la voz…"),
                ["voice_generate"] = new(null, "Genera la voz (audio/<escena>.mp3 y su .json con el tiempo de cada palabra)."),
                ["render"] = new("Renderizar el video", "Arma el video final."),
            });
        };
        return (dir, asked);
    }

    static void Until(Func<bool> done)
    {
        var deadline = DateTime.UtcNow + Espera.Tope;
        while (!done() && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Assert.True(done());
    }

    [Theory]
    [InlineData("mcp__tutorial-editor__voice_generate", "tutorial-editor", "voice_generate")]
    [InlineData("mcp__claude_ai_Atlassian__getJiraIssue", "claude_ai_Atlassian", "getJiraIssue")]
    [InlineData("mcp__claupet-canvas__canvas_edit", "claupet-canvas", "canvas_edit")]
    public void ReconoceElServidorYLaHerramienta(string tool, string server, string name) => Assert.Equal((server, name), McpSteps.Parse(tool));

    [Theory]
    [InlineData("Bash")]
    [InlineData("mcp__solo")]
    [InlineData("mcp____x")]
    [InlineData(null)]
    public void LoQueNoEsUnPasoMcpNoSeToca(string? tool) => Assert.Null(McpSteps.Parse(tool));

    [Fact]
    public void LasHerramientasDeClaupetTienenNombrePropioMientrasCorrenYAlTerminar()
    {
        var edit = McpSteps.Label("claupet-canvas", "canvas_edit");
        Assert.Equal(("Canvas", "canvas", L.T("editando el canvas"), L.T("editó el canvas")), (edit.Server, edit.Icon, edit.Running, edit.Done));
        Assert.Equal((L.T("Avance"), "progress"), (McpSteps.Label("claupet-canvas", "progress_update").Server, McpSteps.Label("claupet-canvas", "progress_update").Tint));
        Assert.Equal((L.T("Alertas"), "alert"), (McpSteps.Label("claupet-canvas", "alert_send").Server, McpSteps.Label("claupet-canvas", "alert_send").Tint));
        Assert.Equal(L.T("Especialistas"), McpSteps.Label("claupet-canvas", "specialist_ask").Server);
        Assert.Equal(L.T("leyó el contrato"), McpSteps.Label("contratos", "contract_read").Done);
        // Una herramienta nueva de Claupet que todavía no está en la tabla: con su parte y su nombre en palabras.
        Assert.Equal((L.T("Planes"), "plan archive"), (McpSteps.Label("claupet-canvas", "plan_archive").Server, McpSteps.Label("claupet-canvas", "plan_archive").Done));
    }

    [Fact]
    public void UnServidorQueNoEsDeUnaExtensionSeVeConSuNombreEnPalabras()
    {
        using var _ = Editor().Dir;
        var jira = McpSteps.Label("claude_ai_Atlassian", "getJiraIssue");
        Assert.Equal(("Atlassian", "plug", "other", "get jira issue"), (jira.Server, jira.Icon, jira.Tint, jira.Done));
    }

    [Theory]
    [InlineData("Genera la voz (audio/<escena>.mp3 y su .json).", "Genera la voz")]
    [InlineData("Lee o cambia cómo suena la voz, guardado en guion.json", "Lee o cambia cómo suena la voz")]
    [InlineData("Cambia una voz. start y end son segundos", "Cambia una voz")]
    [InlineData("Una descripción que sigue y sigue sin ningún signo que la corte en un nombre corto de verdad", null)]
    [InlineData(null, null)]
    public void ElComienzoDeLaDescripcionSirveDeNombre(string? description, string? name) => Assert.Equal(name, McpSteps.Head(description));

    [Fact]
    public void UnaExtensionSeNombraConLoQueDiceSuServidorYSeLePreguntaUnaSolaVez()
    {
        var (dir, asked) = Editor();
        using var _ = dir;
        var learned = new List<string>();
        void Learned(string server) { lock (learned) learned.Add(server); }
        McpToolCatalog.Learned += Learned;
        try
        {
            // Todavía no se sabe: su nombre en palabras, y se pregunta aparte.
            Assert.Equal("voice generate", McpSteps.Label("tutorial-editor", "voice_generate").Done);
            Until(() => { lock (learned) return learned.Count == 1; });
            var generate = McpSteps.Label("tutorial-editor", "voice_generate");
            Assert.Equal(("Editor de video", "plug", "extension", "genera la voz"), (generate.Server, generate.Icon, generate.Tint, generate.Done));
            Assert.Equal("renderizar el video", McpSteps.Label("tutorial-editor", "render").Done); // el title manda
            Assert.Equal("clip add", McpSteps.Label("tutorial-editor", "clip_add").Done); // no la nombró
            Assert.Single(asked);

            // Queda guardado por versión: otra Console no vuelve a preguntar.
            McpToolCatalog.File = dir["mcp.json"];
            Assert.Equal("genera la voz", McpSteps.Label("tutorial-editor", "voice_generate").Done);
            Assert.Single(asked);
        }
        finally { McpToolCatalog.Learned -= Learned; }
    }

    [Fact]
    public void ElCatalogoLeeTitleYAnnotations()
    {
        var tools = McpToolCatalog.Tools(Input(new
        {
            tools = new object[]
            {
                new { name = "a", title = "Primera", description = "Hace a." },
                new { name = "b", annotations = new { title = "Segunda" }, description = "Hace b." },
                new { name = "c", description = "Hace c." },
            },
        }));
        Assert.Equal(new string?[] { "Primera", "Segunda", null }, new[] { "a", "b", "c" }.Select(n => tools[n].Title));
        Assert.Equal("Hace c.", tools["c"].Description);
    }

    [Fact]
    public void LosDatosVanPrimeroLosQueDicenSobreQueTrabajaYSinSecretos()
    {
        var args = McpSteps.Args("tutorial-editor", "voice_generate", Input(new
        {
            speed = 1.1, project = "Catálogo", elevenlabs_api_key = "sk-123", apiKey = "x", token = "y", password = "z",
            issueIdOrKey = "ECC-123", scenes = new[] { "01", "02" }, clips = new object[] { new { a = 1 }, new { a = 2 }, new { a = 3 } },
            reference = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789", file = "guion_del_video_version_final_2026.md", extra = new { nested = true },
        }));
        Assert.Equal(["project", "file", "speed", "issueIdOrKey", "scenes", "clips"], args.Select(a => a.Key));
        Assert.Equal(["Catálogo", "guion_del_video_version_final_2026.md", "1.1", "ECC-123", "01, 02", L.T("{0} elementos", 3)], args.Select(a => a.Value));
        Assert.Equal(["Catálogo", "guion_del_video_version_final_2026.md", "1.1"], McpSteps.Chips(args));
    }

    [Fact]
    public void LoDeClaupetSeMuestraComoLoReconoceLaPersona()
    {
        var edit = McpSteps.Args("claupet-canvas", "canvas_edit", Input(new { id = "no-existe", ops = new object[] { new { op = "edit" }, new { op = "insert" } } }));
        Assert.Equal(["no-existe", L.T("{0} cambios", 2)], edit.Select(a => a.Value));
        var progress = McpSteps.Args("claupet-canvas", "progress_update", Input(new { title = "Audio con Qwen3", percent = 40.4 }));
        Assert.Equal(["Audio con Qwen3", "≈ 40 %"], progress.Select(a => a.Value));
    }

    [Theory]
    [InlineData("apiKey", true)]
    [InlineData("ELEVENLABS_API_KEY", true)]
    [InlineData("access-token", true)]
    [InlineData("key", true)]
    [InlineData("Authorization", true)]
    [InlineData("issueIdOrKey", false)]
    [InlineData("keyword", false)]
    [InlineData("monkey", false)]
    public void ReconoceLasClavesSecretas(string name, bool secret) => Assert.Equal(secret, McpSteps.IsSecret(name));

    [Fact]
    public void ElPasoGuardaSusDatosYLoQueTardo()
    {
        using var _ = Editor().Dir;
        var t = new AgentTranscript();
        var now = new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero);
        t.Clock = () => now;
        t.Apply(Use("v1", "mcp__tutorial-editor__voice_settings", new { project = "Catálogo", voice_id = "M1" }));
        var step = t.Blocks.Single(b => b.Kind == AgentBlockKind.Step);
        Assert.Equal(("Catálogo · M1", now), (step.Text, step.Started));
        Assert.Equal(new KeyValuePair<string, string>[] { new("project", "Catálogo"), new("voice_id", "M1") }, step.Args);
        Assert.Equal(L.T("editando el canvas"), AgentSteps.Verb(new AgentBlock { Kind = AgentBlockKind.Step, Tool = "mcp__claupet-canvas__canvas_edit", State = StepState.Running }));
        now = now.AddSeconds(1.5);
        t.Apply(Result("v1", "Voz M1 guardada."));
        Assert.Equal(now, step.Finished);
        Assert.Equal(1.5.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " s", TerminalPane.McpTook(step.Started, step.Finished));
        Assert.Equal("1 min 40 s", TerminalPane.McpTook(now, now.AddSeconds(100)));
        Assert.Null(TerminalPane.McpTook(now, null));
    }

    [Fact]
    public void LosPasosSeguidosDelMismoServidorSeResumenAlTerminar() => Headless.Run(() =>
    {
        using var dir = Editor().Dir;
        var pane = new TerminalPane();
        var window = new Window { Width = 1000, Height = 760, Content = pane };
        window.Show();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta-de-prueba");
        pane.Add(tab);
        var t = tab.Agent.Transcript;
        try
        {
            t.Apply(Use("a1", "mcp__claupet-canvas__canvas_read", new { id = "x" }));
            t.Apply(Result("a1", "ok"));
            t.Apply(Use("a2", "mcp__claupet-canvas__canvas_edit", new { id = "x", ops = new object[] { new { op = "edit" } } }));
            pane.Select(tab);
            Headless.Frame(window);
            var steps = t.Blocks.Where(b => b.Kind == AgentBlockKind.Step).ToList();
            // Uno sigue trabajando: el grupo va abierto, con los dos pasos.
            Assert.True(pane.BlockShown(steps[0]) && pane.BlockShown(steps[1]));
            Assert.Contains(Texts(pane), s => s == L.T("{0} pasos", 2));

            // Terminan los dos y el agente sigue con otra cosa: el grupo se resume en una línea y el segundo se esconde.
            var changed = new List<AgentBlock>(t.Apply(Result("a2", "ok")));
            changed.AddRange(t.Apply("""{"type":"assistant","message":{"id":"m-s","content":[{"type":"text","text":"Listo."}]}}"""));
            Changed(pane, tab, changed);
            Headless.Frame(window);
            Assert.True(pane.BlockShown(steps[0]));
            Assert.False(pane.BlockShown(steps[1]));
            var summary = char.ToUpper(L.T("leyó el canvas")[0]) + L.T("leyó el canvas")[1..] + ", " + L.T("editó el canvas") + " · " + L.T("{0} pasos", 2);
            Assert.Contains(Texts(pane), s => s == summary);

            // Se abre a mano y queda abierto.
            pane.ToggleMcpGroup(steps[0]);
            Headless.Frame(window);
            Assert.True(pane.BlockShown(steps[1]));
            pane.ToggleMcpGroup(steps[0]);
            Assert.False(pane.BlockShown(steps[1]));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    [Fact]
    public void UnPasoQueFallaMuestraElMotivoSinAbrirNada() => Headless.Run(() =>
    {
        using var dir = Editor().Dir;
        var pane = new TerminalPane();
        var window = new Window { Width = 1000, Height = 760, Content = pane };
        window.Show();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta-de-prueba");
        pane.Add(tab);
        try
        {
            tab.Agent.Transcript.Apply(Use("f1", "mcp__tutorial-editor__render", new { project = "Catálogo" }));
            tab.Agent.Transcript.Apply(Result("f1", "Falta ffmpeg.", error: true));
            pane.Select(tab);
            Headless.Frame(window);
            Assert.Contains(Texts(pane), s => s == "Falta ffmpeg.");
            Assert.Contains(Texts(pane), s => s == "Catálogo");
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    // ── Lo que corrigió la revisión ─────────────────────────────────────────────────────────

    [Fact]
    public async Task LaConversacionConElServidorSaltaSusPeticionesYSigueLasPaginas()
    {
        // Lo que contesta el servidor, en orden: un aviso, una petición suya con id 1 (no es la respuesta), la respuesta a
        // initialize, un id que no es número y las dos páginas de tools/list.
        var output = new StringReader(string.Join("\n",
            """{"jsonrpc":"2.0","method":"notifications/message","params":{"level":"info"}}""",
            """{"jsonrpc":"2.0","id":1,"method":"ping"}""",
            "no es json",
            """{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18"}}""",
            """{"jsonrpc":"2.0","id":"2","result":{"tools":[{"name":"falso"}]}}""",
            """{"jsonrpc":"2.0","id":2,"result":{"tools":[{"name":"a","title":"Hacer\nA"}],"nextCursor":"p2"}}""",
            """{"jsonrpc":"2.0","id":3,"result":{"tools":[{"name":"b","description":"Hace b."}]}}"""));
        var input = new StringWriter();
        var tools = await McpToolCatalog.Handshake(input, output, CancellationToken.None);
        Assert.Equal(["a", "b"], tools!.Keys.Order());
        Assert.Equal("Hacer A", tools["a"].Title); // en una línea
        var sent = input.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["initialize", "notifications/initialized", "tools/list", "tools/list"], sent.Select(l => JsonDocument.Parse(l).RootElement.GetProperty("method").GetString()));
        Assert.Contains("\"cursor\":\"p2\"", sent[^1]);

        // Si se corta antes de contestar initialize: nada.
        Assert.Null(await McpToolCatalog.Handshake(new StringWriter(), new StringReader("""{"jsonrpc":"2.0","id":1,"error":{"code":-1}}"""), CancellationToken.None));
    }

    [Fact]
    public void UnServidorQueNoContestaNoQuedaGuardadoYSeReintentaMasTarde()
    {
        var (dir, asked) = Editor();
        using var _ = dir;
        McpToolCatalog.Ask = (server, _) =>
        {
            lock (asked) asked.Add(server.Name);
            return Task.FromResult<Dictionary<string, McpToolInfo>?>(null);
        };
        Assert.Null(McpToolCatalog.Tool("tutorial-editor", "voice_generate"));
        Until(() => { lock (asked) return asked.Count == 1; });
        Thread.Sleep(50);
        Assert.Null(McpToolCatalog.Tool("tutorial-editor", "voice_generate")); // dentro de los 10 minutos no se vuelve a preguntar
        Thread.Sleep(50);
        Assert.Single(asked);
        Assert.False(File.Exists(dir["mcp.json"])); // nada guardado: la próxima Console vuelve a intentar
    }

    [Fact]
    public void AlReabrirUnaSesionLoQueTardoSaleDeLaHoraDelHistorial()
    {
        var t = new AgentTranscript();
        t.Clock = () => new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero); // el reloj de ahora no cuenta
        t.Apply(Use("h1", "mcp__claupet-canvas__canvas_read", new { id = "x" })[..^1] + ""","timestamp":"2026-12-14T15:00:00.000Z"}""");
        t.Apply(Result("h1", "ok")[..^1] + ""","timestamp":"2026-12-14T15:00:02.500Z"}""");
        var step = t.Blocks.Single(b => b.Kind == AgentBlockKind.Step);
        Assert.Equal(TimeSpan.FromSeconds(2.5), step.Finished - step.Started);
    }

    [Fact]
    public void NoSeMuestranClavesDentroDeDireccionesNiCadenasDeConexion()
    {
        var args = McpSteps.Args("db", "query", Input(new
        {
            url = "postgres://ana:SuperClave1@db.local:5432/ventas",
            connection = "Server=db;Database=ventas;Password=Otra Clave;Trusted_Connection=False",
            pwd = "x", pin = "1234",
        }));
        Assert.Equal(["postgres://ana:•••@db.local:5432/ventas", "Server=db;Database=ventas;Password=•••;Trusted_Connection=False"], args.Select(a => a.Value));
    }

    [Fact]
    public void UnaSiglaNoSePasaAMinuscula()
    {
        var (dir, _) = Editor(new() { ["pdf"] = new("PDF a texto", null), ["voz"] = new("Generar la voz", null) });
        using var _ = dir;
        McpSteps.Label("tutorial-editor", "pdf");
        Until(() => McpToolCatalog.Tool("tutorial-editor", "pdf") is not null);
        Assert.Equal("PDF a texto", McpSteps.Label("tutorial-editor", "pdf").Done);
        Assert.Equal("generar la voz", McpSteps.Label("tutorial-editor", "voz").Done);
    }

    [Fact]
    public void SeJuntanPorServidorYParteNoPorElNombreQueSeVe()
    {
        Assert.NotEqual(McpSteps.GroupKey("claude_ai_Slack", "send"), McpSteps.GroupKey("Slack", "send"));
        Assert.NotEqual(McpSteps.GroupKey("claupet-canvas", "canvas_edit"), McpSteps.GroupKey("claupet-canvas", "plan_update"));
        Assert.Equal(McpSteps.GroupKey("claupet-canvas", "canvas_edit"), McpSteps.GroupKey("claupet-canvas", "canvas_read"));
    }

    static List<string> Texts(Avalonia.Controls.Control root) => [.. root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")];

    static void Changed(TerminalPane pane, TerminalPane.Tab tab, List<AgentBlock> changed) =>
        typeof(TerminalPane).GetMethod("OnChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(pane, [tab, changed]);
}
