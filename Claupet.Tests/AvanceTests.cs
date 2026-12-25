using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Claupet;

namespace Claupet.Tests;

/// <summary>
/// La pestaña Avance: el porcentaje que se lee de lo que imprime un comando, el tablero que comparten la bandeja, el
/// servidor MCP y cpt, la herramienta progress_update, «cpt progress» y la vista en el panel de la Terminal.
/// </summary>
public sealed class AvanceTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 14, 15, 0, 0, TimeSpan.FromHours(-5));

    // ── Lo que imprime un comando ───────────────────────────────────────────────────────────

    [Fact]
    public void LaBarraDeTqdmDaElPorcentajeYLoQueFalta()
    {
        // Hugging Face reescribe la misma línea con \r: vale la última.
        var text = "model.safetensors:  10%|█         | 430M/4.30G [00:02<00:20, 190MB/s]\r" +
                   "model.safetensors:  40%|████      | 1.72G/4.30G [00:10<00:15, 170MB/s]";
        var parsed = ProgressParser.Parse(text)!;
        Assert.Equal(40, parsed.Percent);
        Assert.Equal("00:15", parsed.Remaining);
        Assert.Equal("model.safetensors: 40% 1.72G/4.30G [00:10<00:15, 170MB/s]", parsed.Line); // sin la barra dibujada
    }

    [Theory]
    [InlineData("   ━━━━━━━━━━━━━━━━━━━━━━━━ 1.2/4.0 MB 2.1 MB/s eta 0:00:02", 30.0, "0:00:02")]
    [InlineData("Escena 3/25: generando audio", 12.0, null)]
    [InlineData("[12/25] compilando módulo", 48.0, null)]
    [InlineData("Step 3 of 10", 30.0, null)]
    [InlineData("escena 1 de 4", 25.0, null)]
    [InlineData("\u001b[32mDescargando 45,5 %\u001b[0m", 45.5, null)]
    [InlineData("Downloading layer 500M/2G", 25.0, null)]
    public void EntiendeLasFormasComunesDeDecirCuantoVa(string line, double percent, string? remaining)
    {
        var parsed = ProgressParser.Parse(line)!;
        Assert.Equal(percent, parsed.Percent);
        Assert.Equal(remaining, parsed.Remaining);
    }

    [Theory]
    [InlineData("Build 2026/12/14 listo")]
    [InlineData("ver docs/1/2 y src/a")]
    [InlineData("relación 16/9")]
    [InlineData("1000% más rápido")]
    [InlineData("Servidor escuchando en http://127.0.0.1:5173/")]
    public void UnaFechaUnaRutaOUnNumeroSueltoNoSonAvance(string line) => Assert.Null(ProgressParser.Parse(line)!.Percent);

    [Theory]
    [InlineData("Coverage 80%")]
    [InlineData("CPU 45% · RAM 2 GB")]
    [InlineData("disk 95% full")]
    [InlineData("Memory: 73 %")]
    [InlineData("Elija 3 de 10 opciones")]
    [InlineData("cache hit rate 40%")]
    public void UnPorcentajeDeOtraCosaNoEsAvance(string line) => Assert.Null(ProgressParser.Parse(line)!.Percent);

    [Fact]
    public void EnUnEntrenamientoValeLaCuentaDeEpocasYNoLaPrecision() =>
        Assert.Equal(30, ProgressParser.Parse("epoch 3/10 loss 0.41 acc 85%")!.Percent);

    [Fact]
    public void SiLaUltimaLineaNoDiceCuantoVaValeLaAnteriorQueLoDijo()
    {
        var parsed = ProgressParser.Parse("Descargando 60%\nGuardando el archivo…\n")!;
        Assert.Equal(60, parsed.Percent);
        Assert.Equal("Guardando el archivo…", parsed.Line);
        Assert.Null(ProgressParser.Parse("solo texto\nsin números")!.Percent);
        Assert.Null(ProgressParser.Parse("\n \r\n"));
    }

    [Fact]
    public void LeeSoloElFinalDeUnaSalidaLarga()
    {
        using var dir = new TempDir();
        var junk = new StringBuilder();
        for (var i = 0; i < 3000; i++) junk.Append("línea de registro número ").Append(i).Append(" 99%\n");
        var file = dir.Write("tasks/bx1.output", junk + "Escena 2/4\n");
        Assert.Equal(50, ProgressParser.ReadTail(file)!.Percent);
        Assert.Null(ProgressParser.ReadTail(dir["tasks/no-existe.output"]));
    }

    [Fact]
    public void SabeDondeEscribeClaudeCodeLaSalidaDeUnComandoEnSegundoPlano()
    {
        const string result = @"Command running in background with ID: b98l994y8. Output is being written to: C:\Users\Ana María\AppData\Local\Temp\claude\f7e8\b9d7\tasks\b98l994y8.output. You will be notified when it completes.";
        Assert.Equal(@"C:\Users\Ana María\AppData\Local\Temp\claude\f7e8\b9d7\tasks\b98l994y8.output", ProgressParser.CommandOutput(result));
        if (!OperatingSystem.IsWindows())
            Assert.Equal("/tmp/claude/x/tasks/a1.output", ProgressParser.CommandOutput("Output is being written to: /tmp/claude/x/tasks/a1.output"));
        Assert.Null(ProgressParser.CommandOutput("Command running in background with ID: bx1"));
        Assert.Null(ProgressParser.CommandOutput("Output is being written to: tasks/a1.output.")); // relativa: no
        Assert.Null(ProgressParser.CommandOutput(null));
        // Nunca una ruta de red ni de dispositivo (se abriría cada 2 s), ni una que no sea la carpeta de tareas de Claude Code.
        foreach (var path in new[]
        {
            @"\\atacante\share\claude\x\tasks\a1.output", @"//atacante/share/claude/x/tasks/a1.output", @"\\.\pipe\claude\tasks\a1.output",
            @"\\?\C:\Temp\claude\x\tasks\a1.output", @"C:\Users\Ana\Documents\tasks\a1.output", @"C:\Temp\claude\x\otros\a1.output",
            @"C:\Temp\claude\..\..\Windows\tasks\a1.output", @"C:\Temp\claude\x\tasks\a b.output",
        })
            Assert.Null(ProgressParser.CommandOutput($"Output is being written to: {path}. You will be notified."));
    }

    [Fact]
    public void UnArchivoFueraDeRangoSeAcotaAlLeerlo()
    {
        using var dir = new TempDir();
        dir.Write("agent-roto.json", """{"id":"agent-roto","title":"Roto","percent":150,"state":"rara","stages":[{"text":"x","state":"otra"},null],"started":"2026-12-14T15:00:00-05:00","updated":"2026-12-14T15:00:00-05:00"}""");
        var entry = ProgressBoard.Read("agent-roto", dir.Path)!;
        Assert.Equal((100.0, ProgressStates.Running), (entry.Percent, entry.State));
        Assert.Equal([ProgressStates.Pending], entry.Stages.Select(s => s.State));
    }

    [Fact]
    public void SeReemplazaAunqueOtroProcesoLoEsteLeyendo()
    {
        using var dir = new TempDir();
        ProgressBoard.Save(new ProgressEntry { Id = "download-x", Title = "X", Percent = 10, Started = Now, Updated = Now }, dir.Path);
        // Así lo abre la Console al leer: compartiendo escritura y borrado.
        using (new FileStream(dir["download-x.json"], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            ProgressBoard.Save(new ProgressEntry { Id = "download-x", Title = "X", Percent = 100, State = ProgressStates.Done, Started = Now, Updated = Now }, dir.Path);
        Assert.Equal(ProgressStates.Done, ProgressBoard.Read("download-x", dir.Path)!.State);
    }

    // ── El tablero ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ElTableroGuardaRecortaYLeeCadaTrabajo()
    {
        using var dir = new TempDir();
        var id = ProgressBoard.KeyFor(ProgressSources.Agent, "abc123", "Audio con Qwen3");
        Assert.Equal(id, ProgressBoard.KeyFor(ProgressSources.Agent, "abc123", "  audio con qwen3 ")); // el mismo título, el mismo trabajo
        Assert.NotEqual(id, ProgressBoard.KeyFor(ProgressSources.Agent, "otra", "Audio con Qwen3"));
        Assert.True(ProgressBoard.IsKey(id));
        Assert.False(ProgressBoard.IsKey("../afuera"));

        ProgressBoard.Save(new ProgressEntry
        {
            Id = id, Title = "Audio con Qwen3", Percent = 140, Detail = new string('x', 500), Started = Now, Updated = Now,
            Stages = [new() { Text = "Modelos", State = "done" }, new() { Text = "Escena 02", State = "running" }, new() { Text = "Escena 06", State = "rara" }, new() { Text = " " }],
        }, dir.Path);
        var read = ProgressBoard.Read(id, dir.Path)!;
        Assert.Equal(100, read.Percent);
        Assert.Equal(ProgressBoard.MaxDetail, read.Detail!.Length);
        Assert.Equal(["done", "running", "pending"], read.Stages.Select(s => s.State));
        Assert.Throws<ArgumentException>(() => ProgressBoard.Save(new ProgressEntry { Id = "../x" }, dir.Path));
    }

    [Fact]
    public void LoTerminadoSeVaSoloYLoHuerfanoQuedaDetenido()
    {
        using var dir = new TempDir();
        ProgressEntry Entry(string id, string state, TimeSpan ago, int pid = 0, double minutes = 0) => new()
        {
            Id = id, Title = id, State = state, Pid = pid, Started = Now - ago - TimeSpan.FromMinutes(minutes), Updated = Now - ago,
        };
        ProgressBoard.Save(Entry("en-curso-viejo", ProgressStates.Running, TimeSpan.FromMinutes(5), minutes: 30), dir.Path);
        ProgressBoard.Save(Entry("en-curso-nuevo", ProgressStates.Running, TimeSpan.FromMinutes(1)), dir.Path);
        ProgressBoard.Save(Entry("termino-recien", ProgressStates.Done, TimeSpan.FromMinutes(3)), dir.Path);
        ProgressBoard.Save(Entry("termino-hace-rato", ProgressStates.Done, TimeSpan.FromMinutes(20)), dir.Path);
        ProgressBoard.Save(Entry("callado", ProgressStates.Running, TimeSpan.FromHours(13)), dir.Path);
        ProgressBoard.Save(Entry("sin-proceso", ProgressStates.Running, TimeSpan.FromMinutes(1), pid: int.MaxValue), dir.Path);
        ProgressBoard.Save(Entry("con-este-proceso", ProgressStates.Running, TimeSpan.FromMinutes(2), pid: Environment.ProcessId), dir.Path);

        var list = ProgressBoard.List(Now, dir.Path);
        // En curso primero (del más viejo), después lo terminado (lo más reciente primero).
        Assert.Equal(["en-curso-viejo", "con-este-proceso", "en-curso-nuevo", "sin-proceso", "termino-recien"], list.Select(e => e.Id));
        Assert.Equal(ProgressStates.Stopped, list.Single(e => e.Id == "sin-proceso").State);
        Assert.Null(ProgressBoard.Read("termino-hace-rato", dir.Path)); // se borró
        Assert.Null(ProgressBoard.Read("callado", dir.Path));
        Assert.Equal(ProgressStates.Stopped, ProgressBoard.Read("sin-proceso", dir.Path)!.State);
    }

    [Fact]
    public void UnaDescargaNoEscribeConCadaPedazoYAlTerminarQuedaEnCien()
    {
        using var dir = new TempDir();
        var clock = Now;
        var tracker = ProgressTracker.Start("download-prueba", "Modelo local", "Qwen3.5 4B", dir.Path, () => clock);
        Assert.Equal(0, ProgressBoard.Read("download-prueba", dir.Path)!.Percent);

        tracker.Report(0.2); // menos de medio segundo después: no escribe
        Assert.Equal(0, ProgressBoard.Read("download-prueba", dir.Path)!.Percent);
        clock = clock.AddSeconds(1);
        tracker.Report(0.25);
        var entry = ProgressBoard.Read("download-prueba", dir.Path)!;
        Assert.Equal(25, entry.Percent);
        Assert.Equal(ProgressSources.Download, entry.Source);
        Assert.Equal(Environment.ProcessId, entry.Pid);

        tracker.Finish(ProgressStates.Done);
        clock = clock.AddSeconds(1);
        tracker.Report(0.3); // ya terminó: no cambia
        entry = ProgressBoard.Read("download-prueba", dir.Path)!;
        Assert.Equal(ProgressStates.Done, entry.State);
        Assert.Equal(100, entry.Percent);

        var failed = ProgressTracker.Start("download-otra", "Voz de Claupet", folder: dir.Path, clock: () => clock);
        failed.Finish(ProgressStates.Failed, "el servidor no respondió");
        Assert.Equal("el servidor no respondió", ProgressBoard.Read("download-otra", dir.Path)!.Detail);
    }

    // ── progress_update ─────────────────────────────────────────────────────────────────────

    static JsonElement Args(object value) => JsonSerializer.SerializeToElement(value);

    [Fact]
    public void ElAgentePublicaSuEstimacionPorEtapasYLaActualizaConElMismoTitulo()
    {
        using var dir = new TempDir();
        const string session = "0123456789abcdef";
        var reply = ProgressTools.Run("progress_update", Args(new
        {
            title = "Audio con Qwen3", percent = 40, detail = "escena 02, unos 10 min cada una", remaining = "25 min",
            stages = new object[] { new { text = "Descargar modelos", state = "done" }, new { text = "Escena 02", state = "running" }, new { text = "Escena 06" } },
        }), session, @"C:\proyecto", Now, dir.Path);
        Assert.Contains("40%", reply);
        var id = ProgressBoard.KeyFor(ProgressSources.Agent, session, "Audio con Qwen3");
        var entry = ProgressBoard.Read(id, dir.Path)!;
        Assert.Equal((40.0, session, ProgressSources.Agent, "25 min"), (entry.Percent, entry.Session, entry.Source, entry.Remaining));
        Assert.Equal(["done", "running", "pending"], entry.Stages.Select(s => s.State));

        // La misma tarea más tarde: se actualiza (no se duplica) y guarda cuándo empezó.
        ProgressTools.Run("progress_update", Args(new { title = "Audio con Qwen3", percent = "70%" }), session, @"C:\proyecto", Now.AddMinutes(20), dir.Path);
        entry = ProgressBoard.Read(id, dir.Path)!;
        Assert.Equal((70.0, Now, "escena 02, unos 10 min cada una"), (entry.Percent, entry.Started, entry.Detail));
        Assert.Single(ProgressBoard.List(Now.AddMinutes(20), dir.Path));

        Assert.Contains("done", ProgressTools.Run("progress_update", Args(new { title = "Audio con Qwen3", state = "done" }), session, @"C:\proyecto", Now.AddMinutes(30), dir.Path));
        entry = ProgressBoard.Read(id, dir.Path)!;
        Assert.Equal((ProgressStates.Done, 100.0, (string?)null), (entry.State, entry.Percent, entry.Remaining));
        // Terminó sin mandar las etapas: ninguna queda en curso.
        Assert.Equal(["done", "done", "done"], entry.Stages.Select(s => s.State));
        ProgressTools.Run("progress_update", Args(new { title = "Video", percent = 30, stages = new object[] { new { text = "A", state = "done" }, new { text = "B", state = "running" }, new { text = "C" } } }),
            session, @"C:\proyecto", Now, dir.Path);
        ProgressTools.Run("progress_update", Args(new { title = "Video", state = "failed" }), session, @"C:\proyecto", Now, dir.Path);
        var failed = ProgressBoard.Read(ProgressBoard.KeyFor(ProgressSources.Agent, session, "Video"), dir.Path)!;
        Assert.Equal(30, failed.Percent); // hasta donde llegó
        Assert.Equal(["done", "failed", "pending"], failed.Stages.Select(s => s.State));
        Assert.Throws<CanvasException>(() => ProgressTools.Run("progress_update", Args(new { percent = 3 }), session, @"C:\proyecto", Now, dir.Path));
    }

    [Fact]
    public void ElServidorMcpOfreceProgressUpdateSinPreguntar()
    {
        Assert.Contains("progress_update", CanvasMcp.SafeTools);
        using var dir = new TempDir();
        var server = new CanvasMcp.Server(new CanvasStore(dir.Path), "Claude Code", dir.Path, "fedcba9876543210");
        var title = "Prueba MCP " + Guid.NewGuid().ToString("N");
        var reply = server.Handle(JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "progress_update", arguments = new { title, percent = 12 } },
        }))!;
        Assert.Contains("12%", reply);
        var entry = ProgressBoard.Read(ProgressBoard.KeyFor(ProgressSources.Agent, "fedcba9876543210", title))!;
        Assert.Equal(("fedcba9876543210", Environment.ProcessId), (entry.Session, entry.Pid));
        ProgressBoard.Remove(entry.Id);
    }

    // ── cpt progress ────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("40", 40.0)]
    [InlineData("40%", 40.0)]
    [InlineData("12.5", 12.5)]
    [InlineData("3/25", 12.0)]
    [InlineData("150", null)]
    [InlineData("5/0", null)]
    [InlineData("a/b", null)]
    [InlineData("mucho", null)]
    public void CptEntiendeElAvanceComoNumeroPorcentajeOCuenta(string value, double? percent) => Assert.Equal(percent, CptCli.Amount(value));

    [Fact]
    public void UnScriptInformaSuAvanceConCpt()
    {
        using var dir = new TempDir();
        var title = "Render " + Guid.NewGuid().ToString("N")[..8];
        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(0, CptCli.Run(["progress", title, "3/25", "escena", "3", "--lang", "es"], output, error, dir.Path));
        Assert.Contains("12 %", output.ToString());
        var session = Environment.GetEnvironmentVariable(ProgressBoard.SessionVariable) is { } key && SessionShare.IsKey(key) ? key : null;
        var id = ProgressBoard.KeyFor(ProgressSources.Script, session ?? dir.Path, title);
        var entry = ProgressBoard.Read(id)!;
        Assert.Equal((12.0, "escena 3", ProgressSources.Script, 0), (entry.Percent, entry.Detail, entry.Source, entry.Pid));

        Assert.Equal(0, CptCli.Run(["avance", title, "done", "--json"], output, error, dir.Path));
        Assert.Equal(ProgressStates.Done, ProgressBoard.Read(id)!.State);
        Assert.Equal(2, CptCli.Run(["progress", title, "mucho"], output, error, dir.Path)); // no se entiende: uso incorrecto
        Assert.Equal(2, CptCli.Run(["progress", title], output, error, dir.Path));
        Assert.Equal(0, CptCli.Run(["progress", title, "clear"], output, error, dir.Path));
        Assert.Null(ProgressBoard.Read(id));
    }

    // ── La vista ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void LaPestanaAvanceJuntaLoQueInformaElAgenteYLosComandosConPorcentaje() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane();
        pane.ProjectSettings.PanelOpen = true;
        pane.ProjectSettings.PanelTab = "avance";
        var window = new Window { Width = 1400, Height = 900, Content = pane };
        window.Show();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta-de-prueba");
        pane.Add(tab);
        var key = tab.Agent.Driver.CanvasKey;
        var estimate = ProgressBoard.KeyFor(ProgressSources.Agent, key, "Audio con Qwen3");
        try
        {
            // Lo que informó el agente de esta sesión.
            ProgressBoard.Save(new ProgressEntry
            {
                Id = estimate, Title = "Audio con Qwen3", Percent = 40, Source = ProgressSources.Agent, Session = key,
                Started = DateTimeOffset.Now, Updated = DateTimeOffset.Now, Stages = [new() { Text = "Escena 02", State = "running" }],
            });
            // Un comando en segundo plano que imprime su barra, y otro que no dice cuánto va (ese no sale).
            var output = dir.Write("claude/s1/tasks/bx1.output", "Fetching 2 files:  50%|█████     | 1/2 [00:30<00:30, 30.0s/it]\r");
            dir.Write("claude/s1/tasks/bx2.output", "Servidor escuchando en el puerto 5173\n");
            var t = tab.Agent.Transcript;
            foreach (var (step, task, file, command) in new[] { ("toolu_bx1", "bx1", output, "python descargar.py"), ("toolu_bx2", "bx2", dir["claude/s1/tasks/bx2.output"], "npm run dev") })
            {
                t.Apply($$$"""{"type":"assistant","message":{"id":"m-{{{task}}}","content":[{"type":"tool_use","id":"{{{step}}}","name":"Bash","input":{"command":"{{{command}}}","run_in_background":true}}]}}""");
                t.Apply($$$"""{"type":"system","subtype":"task_started","task_id":"{{{task}}}","tool_use_id":"{{{step}}}","description":"{{{command}}}","is_backgrounded":true,"task_type":"local_bash"}""");
                t.Apply(JsonSerializer.Serialize(new
                {
                    type = "user",
                    message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = step, content = $"Command running in background with ID: {task}. Output is being written to: {file}. You will be notified when it completes." } } },
                }));
            }
            pane.Select(tab);

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (pane.ProgressShown.Count < 2 && DateTime.UtcNow < deadline)
            {
                Headless.Frame(window);
                Thread.Sleep(20);
            }
            var shown = pane.ProgressShown.Where(i => i.Tab == tab).ToList();
            Assert.Equal([("python descargar.py", 50.0, ProgressSources.Command), ("Audio con Qwen3", 40.0, ProgressSources.Agent)],
                shown.Select(i => (i.Title, i.Percent ?? -1, i.Source)));
            Assert.Equal("00:30", shown[0].Remaining);
            Assert.Equal("Escena 02", shown[1].Stages.Single().Text);
        }
        finally
        {
            ProgressBoard.Remove(estimate);
            pane.CloseAll();
            window.Close();
        }
    });
}
