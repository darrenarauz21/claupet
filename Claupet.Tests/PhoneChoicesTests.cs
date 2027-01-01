using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Cambiar desde el teléfono el modelo, el esfuerzo, los permisos y los especialistas de una sesión abierta.</summary>
[Collection("Especialistas")]
public sealed class PhoneChoicesTests : IDisposable
{
    const string Init = """{"type":"system","subtype":"init","session_id":"s","model":"claude-opus-5-5","permissionMode":"default"}""";

    readonly TempDir _dir = new();
    readonly (string Folder, Func<IReadOnlyList<Specialist>> Extensions) _before = (Specialists.Folder, Specialists.FromExtensions);
    readonly List<Process> _processes = [];

    public PhoneChoicesTests()
    {
        Specialists.Folder = _dir["especialistas"];
        Specialists.FromExtensions = () => [];
        Specialists.Save(new Specialist { Id = "aaaaaaaa1111", Name = "Revisor", Role = "Revisa", When = "Para revisar un diff", Model = "sonnet", Effort = "low" });
        Specialists.Save(new Specialist { Id = "bbbbbbbb2222", Name = "Tester", Role = "Escribe pruebas" });
    }

    public void Dispose()
    {
        (Specialists.Folder, Specialists.FromExtensions) = _before;
        // Sin Dispose: la pestaña todavía puede repintarse (llega lo de git) y pregunta si su proceso sigue abierto.
        foreach (var process in _processes) process.Kill();
        _dir.Dispose();
    }

    TerminalPane.Tab Tab(string kind = AgentKinds.Claude, Specialist? own = null) =>
        new(new TerminalAgent(new AgentOptions(_dir.Path, Model: "opus", Effort: "high", Kind: kind, Specialist: own), a => a()), "cuenta");

    /// <summary>Con un proceso que lee su entrada y no contesta: lo que diga el agente lo pone la prueba (Says).</summary>
    void Open(TerminalPane.Tab tab)
    {
        var process = Process.Start(new ProcessStartInfo("sort") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        _processes.Add(process);
        typeof(TerminalAgent).GetField("_process", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(tab.Agent, process);
        Assert.True(tab.Agent.Running);
    }

    static void Says(TerminalPane.Tab tab, string line)
    {
        var agent = typeof(TerminalAgent);
        ((ConcurrentQueue<string>)agent.GetField("_lines", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tab.Agent)!).Enqueue(line);
        agent.GetMethod("Drain", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(tab.Agent, null);
    }

    static PhoneOrder Order(TerminalPane.Tab tab, PhoneChange change) => new(1, tab.Key, Change: change);
    static PhoneChange Model(string id) => new("t1") { Model = id };
    static PhoneChange Effort(string id) => new("t1") { Effort = id };
    static PhoneChange Mode(string id, string phone = "t1", bool confirmed = true) => new(phone) { Mode = id, Confirmed = confirmed };
    static PhoneChange Team(params string[] ids) => new("t1") { Specialists = ids };

    static string Ask(TerminalPane pane, TerminalPane.Tab tab, PhoneChange change)
    {
        var asked = pane.FromPhoneAsync(Order(tab, change));
        Headless.Until(() => asked.IsCompleted);
        return asked.Result;
    }

    static PhoneSetup Setup(TerminalPane pane, TerminalPane.Tab tab) => pane.PhoneSessions().Single(s => s.Key == tab.Key).Setup!;

    static List<string> Ids(TerminalPane pane, string menu, string list) =>
        [.. pane.PhoneChoices["menus"]!.AsArray().Single(m => (string)m!["id"]! == menu)![list]!.AsArray().Select(o => (string)o!["id"]!)];

    [Fact]
    public void OfreceLoDeLaCajaUnaVezParaLasSesionesIguales() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var (one, two, other) = (Tab(), Tab(), Tab(AgentKinds.OpenCode));
        foreach (var tab in new[] { one, two, other }) pane.Add(tab);
        pane.ReadPhoneStart();
        Headless.Until(() => pane.PhoneSessions().Count == 3 && pane.PhoneChoices["specialists"]!.AsArray().Count == 2);

        var setup = Setup(pane, one);
        Assert.Equal(setup.Menu, Setup(pane, two).Menu);
        Assert.Equal(2, pane.PhoneChoices["menus"]!.AsArray().Count);
        Assert.Equal(("opus", "high", false), (setup.Model, setup.Effort, setup.Fixed));
        Assert.Equal(["", .. one.Agent.Driver.Models.Order()], Ids(pane, setup.Menu, "models").Order());
        Assert.Equal(one.Agent.Driver.Efforts, Ids(pane, setup.Menu, "efforts"));
        Assert.Equal(TerminalAgent.Modes, Ids(pane, setup.Menu, "modes")); // el de la sesión todavía no se sabe cuál es
        Assert.Equal(("Revisor", "Para revisar un diff"), ((string)pane.PhoneChoices["specialists"]![0]!["name"]!, (string)pane.PhoneChoices["specialists"]![0]!["about"]!));

        // OpenCode no tiene permisos que cambiar y todavía no dijo sus modelos: no se ofrece nada.
        var bare = Setup(pane, other);
        Assert.Null(bare.Mode);
        Assert.All(new[] { "models", "efforts", "modes" }, list => Assert.Empty(Ids(pane, bare.Menu, list)));

        // Sin cambios no se manda otra vez.
        var (sessions, choices) = (pane.PhoneSessions(), pane.PhoneChoices);
        Assert.Equal(sessions, pane.PhoneSessions());
        Assert.Same(choices, pane.PhoneChoices);
    });

    [Fact]
    public void EnPausaQuedaParaCuandoAbraYSeVeAlMomento() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var tab = Tab();
        tab.Agent.Transcript.Apply(Init);
        pane.Add(tab);
        tab.Agent.Pause();

        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Model("sonnet")));
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Effort("low")));
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Mode("plan")));
        var setup = Setup(pane, tab);
        Assert.Equal(("sonnet", "low", "plan"), (setup.Model, setup.Effort, setup.Mode));
        Assert.Equal(("sonnet", "low", "plan"), (tab.Agent.Options.Model, tab.Agent.Options.Effort, tab.Agent.Options.PermissionMode));

        // Al de la sesión: abre sin pedirle ninguno.
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Mode("sesion")));
        Assert.Null(tab.Agent.Options.PermissionMode);
        Assert.True(tab.FollowsSession);

        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Model("")));
        Assert.Null(tab.Agent.Options.Model);
        Assert.Equal("", Setup(pane, tab).Model);

        foreach (var wrong in new[] { Model("otro"), Effort("turbo"), Mode("bypassPermissions"), Team("no-está") })
            Assert.Equal(PhoneReply.TooLate, Ask(pane, tab, wrong));
        Assert.Equal(PhoneReply.AlreadyClosed, pane.FromPhoneAsync(new PhoneOrder(1, "otra", Change: Model("opus"))).Result);
    });

    [Fact]
    public void LoElegidoMientrasTrabajaValeAunqueElTurnoSigaConElDeAntes()
    {
        var tab = Tab();
        Open(tab);
        Says(tab, Init);
        tab.Agent.Transcript.Ask("algo largo");
        Assert.True(tab.Agent.SetModel("sonnet"));
        Assert.Equal("sonnet", tab.Agent.ModelChoice);
        const string Said = """{"type":"assistant","message":{"id":"m","model":"MODELO","content":[{"type":"text","text":"a"}]}}""";
        Says(tab, Said.Replace("MODELO", "claude-opus-5-5"));
        Assert.Equal("sonnet", tab.Agent.ModelChoice);

        Says(tab, """{"type":"result","subtype":"success","is_error":false,"num_turns":1}""");
        tab.Agent.Transcript.Ask("otra cosa");
        Says(tab, Said.Replace("MODELO", "claude-haiku-4-5-20251001"));
        Assert.Equal("claude-haiku-4-5-20251001", tab.Agent.Model); // lo que respondió de verdad

        // Claude Code dijo que no: vuelve a lo que había.
        Assert.True(tab.Agent.SetModel("opus"));
        Says(tab, """{"type":"control_response","response":{"subtype":"error","request_id":"1","error":"no"}}""");
        Assert.Equal("claude-haiku-4-5-20251001", tab.Agent.Model);
    }

    [Fact]
    public void LosPermisosEsperanAlAgenteYLaSesiónDiceQueFueUnTeléfono() => Headless.Run(() =>
    {
        var pane = new TerminalPane { PhoneModeLimit = TimeSpan.FromMilliseconds(200) };
        var tab = Tab();
        pane.Add(tab);
        Open(tab);
        Says(tab, Init);
        int Notices() => tab.Agent.Transcript.Blocks.Count(b => b.Kind == AgentBlockKind.Notice);

        // No contestó a tiempo, o dijo que no: no cambió nada.
        Assert.Equal(PhoneReply.Failed, Ask(pane, tab, Mode("auto")));
        var refused = pane.FromPhoneAsync(Order(tab, Mode("auto")));
        Says(tab, """{"type":"control_response","response":{"subtype":"error","request_id":"1","error":"no disponible"}}""");
        Headless.Until(() => refused.IsCompleted);
        Assert.Equal(PhoneReply.Failed, refused.Result);
        Assert.True(tab.FollowsSession);
        Assert.Equal(1, Notices()); // solo el error del agente

        var done = pane.FromPhoneAsync(Order(tab, Mode("acceptEdits")));
        Assert.False(done.IsCompleted);
        Says(tab, """{"type":"control_response","response":{"subtype":"success","request_id":"2","response":{"mode":"acceptEdits"}}}""");
        Headless.Until(() => done.IsCompleted);
        Assert.Equal(PhoneReply.Done, done.Result);
        Assert.Equal("acceptEdits", Setup(pane, tab).Mode);
        var said = tab.Agent.Transcript.Blocks[^1];
        Assert.Equal(AgentBlockKind.Notice, said.Kind);
        Assert.Contains(L.T("Desde un teléfono se cambiaron los permisos de esta sesión a «{0}».", L.T("acepta ediciones")), said.Text);
        Assert.Contains(L.T("Cambia los archivos del proyecto sin preguntar. Lo demás lo sigue preguntando."), said.Text);

        // Sigue vinculado: queda. Lo quitan: vuelve al de la sesión.
        pane.PhonesLeft(["t1", "t2"]);
        Assert.Equal("acceptEdits", Setup(pane, tab).Mode);
        pane.PhonesLeft(["t2"]);
        Assert.Equal(("sesion", "default"), (Setup(pane, tab).Mode, tab.Agent.PermissionMode));
    });

    [Fact]
    public void SiElAgenteNoContestaSeLePideVolverAlDeAntes() => Headless.Run(() =>
    {
        var pane = new TerminalPane { PhoneModeLimit = TimeSpan.FromMilliseconds(200) };
        var sent = new List<string>();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(_dir.Path), a => a()) { Wire = sent.Add }, "cuenta");
        pane.Add(tab);
        Says(tab, Init);

        Assert.Equal(PhoneReply.Failed, Ask(pane, tab, Mode("auto")));
        Assert.Equal("default", tab.Agent.PermissionMode); // no se guarda ni se ve el que no confirmó
        List<string> Modes() => [.. sent.Select(l => (string?)JsonNode.Parse(l)!["request"]?["mode"]).OfType<string>()];
        Assert.Equal(["auto", "default"], Modes());

        // Mientras se esperaba, la persona eligió otro en el equipo: ese queda.
        var asked = pane.FromPhoneAsync(Order(tab, Mode("auto")));
        tab.Agent.SetPermissionMode("plan");
        Headless.Until(() => asked.IsCompleted);
        Assert.Equal(PhoneReply.Failed, asked.Result);
        Assert.Equal("plan", tab.Agent.PermissionMode);
        Assert.Equal(["auto", "default", "auto", "plan"], Modes());
    });

    /// <summary>Dos cambios a la vez: el segundo se compararía con uno que el agente todavía no confirmó.</summary>
    [Fact]
    public void UnCambioDePermisosALaVezYContraElQueElAgenteConfirmó() => Headless.Run(() =>
    {
        var pane = new TerminalPane { PhoneModeLimit = TimeSpan.FromMilliseconds(300) };
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(_dir.Path), a => a()) { Wire = _ => { } }, "cuenta");
        pane.Add(tab);
        Says(tab, Init);

        var first = pane.FromPhoneAsync(Order(tab, Mode("auto")));
        Assert.Equal(PhoneReply.TooLate, Ask(pane, tab, Mode("acceptEdits", "t2", confirmed: false)));
        Assert.Equal(PhoneReply.TooLate, Ask(pane, tab, Mode("plan", "t2")));
        Headless.Until(() => first.IsCompleted);
        Assert.Equal(PhoneReply.Failed, first.Result);

        // En el equipo se eligió uno que el agente todavía no confirma: cuenta el más cuidadoso de los dos.
        tab.Agent.SetPermissionMode("auto");
        Assert.Equal(PhoneReply.TooLate, Ask(pane, tab, Mode("acceptEdits", confirmed: false)));
        Says(tab, """{"type":"system","subtype":"status","permissionMode":"auto"}""");
        var calmer = pane.FromPhoneAsync(Order(tab, Mode("acceptEdits", confirmed: false)));
        Says(tab, """{"type":"system","subtype":"status","permissionMode":"acceptEdits"}""");
        Headless.Until(() => calmer.IsCompleted);
        Assert.Equal(PhoneReply.Done, calmer.Result);
    });

    [Fact]
    public void SiElAgenteSeCierraSinContestarNoQuedaParaCuandoAbra() => Headless.Run(() =>
    {
        var pane = new TerminalPane { PhoneModeLimit = TimeSpan.FromMilliseconds(500) };
        var tab = Tab();
        pane.Add(tab);
        Open(tab);
        Says(tab, Init);
        var asked = pane.FromPhoneAsync(Order(tab, Mode("auto")));
        _processes[^1].Kill();
        Headless.Until(() => asked.IsCompleted);
        Assert.Equal(PhoneReply.Failed, asked.Result);
        Assert.Equal("default", tab.Agent.PermissionMode);
    });

    [Fact]
    public void SiQuitanElTeléfonoMientrasSeEsperaAlAgenteNoQuedaLoQuePidió() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var tab = Tab();
        pane.Add(tab);
        Open(tab);
        Says(tab, Init);

        var asked = pane.FromPhoneAsync(Order(tab, Mode("auto")));
        pane.PhonesLeft(["t2"]);
        Says(tab, """{"type":"control_response","response":{"subtype":"success","request_id":"2","response":{"mode":"auto"}}}""");
        Headless.Until(() => asked.IsCompleted);
        Assert.Equal(PhoneReply.Failed, asked.Result);
        Assert.Equal(("sesion", "default"), (Setup(pane, tab).Mode, tab.Agent.PermissionMode));
        Assert.DoesNotContain(tab.Agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Notice);
    });

    [Theory]
    [InlineData(AgentKinds.Claude, "default", "acceptEdits", true)]
    [InlineData(AgentKinds.Claude, "plan", "auto", true)]
    [InlineData(AgentKinds.Claude, "acceptEdits", "auto", true)]
    [InlineData(AgentKinds.Claude, "dontAsk", "acceptEdits", true)] // no se sabe cuánto deja de preguntar
    [InlineData(AgentKinds.Claude, null, "auto", true)]
    [InlineData(AgentKinds.Codex, "acceptEdits", "auto", true)]
    [InlineData(AgentKinds.Claude, "auto", "acceptEdits", false)]
    [InlineData(AgentKinds.Claude, "auto", "auto", false)]
    [InlineData(AgentKinds.Claude, "acceptEdits", "plan", false)]
    [InlineData(AgentKinds.Claude, "plan", "default", false)]
    [InlineData(AgentKinds.Claude, "bypassPermissions", "auto", false)]
    public void UnModoQueDejaDePreguntarMásPideQueLaPersonaLoConfirme(string kind, string? now, string asked, bool needs) => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(_dir.Path, PermissionMode: now, Kind: kind), a => a()), "cuenta");
        pane.Add(tab);
        var before = tab.Agent.PermissionMode;

        Assert.Equal(needs ? PhoneReply.TooLate : PhoneReply.Done, Ask(pane, tab, Mode(asked, confirmed: false)));
        Assert.Equal(needs ? before : asked, tab.Agent.PermissionMode);
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Mode(asked)));
        Assert.Equal(asked, tab.Agent.PermissionMode);
    });

    [Fact]
    public void LosDemásAgentesTambiénVanDeMenosAMás()
    {
        static List<int> Of(string kind, params string[] modes) => [.. modes.Select(m => TerminalPane.Freedom(kind, m))];
        Assert.Equal([0, 0, 1, 3], Of(AgentKinds.Gemini, "plan", "default", "autoEdit", "yolo"));
        Assert.Equal([0, 0, 3], Of(AgentKinds.Copilot, "agent", "plan", "autopilot"));
        Assert.Equal(0, TerminalPane.Freedom(AgentKinds.Claude, "uno-nuevo"));
    }

    [Fact]
    public void VolverAlDeLaSesiónTambiénLoPideSiPreguntaMenos() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var tab = Tab();
        tab.Agent.Transcript.Apply(Init.Replace("default", "auto"));
        pane.Add(tab);
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Mode("plan", confirmed: false)));
        Assert.Equal(PhoneReply.TooLate, Ask(pane, tab, Mode("sesion", confirmed: false)));
        Assert.Equal("plan", Setup(pane, tab).Mode);
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Mode("sesion")));
    });

    [Fact]
    public void LoQueLaPersonaEligióDespuésEnElEquipoNoSeToca() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var tab = Tab();
        pane.Add(tab);
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Mode("auto")));
        typeof(TerminalPane).GetMethod("ChooseMode", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, [tab, "auto"]);
        pane.PhonesLeft([]);
        Assert.Equal("auto", Setup(pane, tab).Mode);
    });

    [Theory]
    [InlineData(AgentKinds.Gemini, "yolo", false, false)]
    [InlineData(AgentKinds.Copilot, "autopilot", false, false)]
    [InlineData(AgentKinds.Claude, "bypassPermissions", false, false)]
    [InlineData(AgentKinds.Claude, "dontAsk", false, false)]
    [InlineData(AgentKinds.Claude, "uno-nuevo", false, false)]
    [InlineData(AgentKinds.Gemini, "default", true, false)]
    [InlineData(AgentKinds.Copilot, "plan", true, false)]
    [InlineData(AgentKinds.Gemini, "autoEdit", true, true)]
    [InlineData(AgentKinds.Claude, "acceptEdits", true, true)]
    [InlineData(AgentKinds.Claude, "auto", true, true)]
    [InlineData(AgentKinds.Codex, "auto", true, true)]
    public void SoloLosPermisosConocidosSePonenDesdeElTeléfonoYDicenQuéDejaDePreguntar(string kind, string mode, bool allowed, bool stops)
    {
        var known = TerminalPane.PhoneMode(kind, mode);
        Assert.Equal((allowed, stops), (known.Allowed, known.Stops is { Length: > 0 }));
    }

    [Fact]
    public void UnoOVariosEspecialistasComoEnLaCaja() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var tab = Tab();
        pane.Add(tab);

        // Trae su modelo y su esfuerzo, y al quitarlo vuelven los de antes.
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Team("aaaaaaaa1111")));
        var setup = Setup(pane, tab);
        Assert.Equal(["aaaaaaaa1111"], setup.Specialists);
        Assert.Equal(("sonnet", "low"), (setup.Model, setup.Effort));
        Assert.Equal(AgentBlockKind.Notice, tab.Agent.Transcript.Blocks[^1].Kind);

        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Team("aaaaaaaa1111", "bbbbbbbb2222")));
        Assert.Equal(["aaaaaaaa1111", "bbbbbbbb2222"], Setup(pane, tab).Specialists);
        Assert.Equal(2, tab.Team.Count);

        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Team()));
        setup = Setup(pane, tab);
        Assert.Empty(setup.Specialists);
        Assert.Equal(("opus", "high"), (setup.Model, setup.Effort));

        // La que se abrió como especialista no cambia.
        var fixedTab = Tab(own: Specialists.All().Single(s => s.Id == "bbbbbbbb2222"));
        pane.Add(fixedTab);
        Assert.True(Setup(pane, fixedTab).Fixed);
        Assert.Equal(["bbbbbbbb2222"], Setup(pane, fixedTab).Specialists);
        Assert.Equal(PhoneReply.TooLate, Ask(pane, fixedTab, Team("aaaaaaaa1111")));
    });

    [Fact]
    public void ElEsfuerzoQueElModeloNoAdmiteNoSeDicePuesto() => Headless.Run(() =>
    {
        static string One(string id, params string[] efforts) =>
            $$"""{"id":"{{id}}","model":"{{id}}","hidden":false,"isDefault":false,"supportedReasoningEfforts":[{{string.Join(",", efforts.Select(e => $$"""{"reasoningEffort":"{{e}}"}"""))}}]}""";
        var pane = new TerminalPane();
        var tab = Tab(AgentKinds.Codex);
        pane.Add(tab);
        Open(tab);
        _ = tab.Agent.Driver.Opening(tab.Agent.Options).ToList();
        Says(tab, """{"id":1,"result":{}}""");
        Says(tab, $$$"""{"id":2,"result":{"data":[{{{One("grande", "low", "high", "ultra")}}},{{{One("chico", "low", "high")}}}]}}""");

        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Model("grande")));
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Effort("ultra")));
        Assert.Equal(("grande", "ultra"), (Setup(pane, tab).Model, Setup(pane, tab).Effort));
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Model("chico")));
        Assert.Equal(("chico", null), (Setup(pane, tab).Model, Setup(pane, tab).Effort));
        Assert.Equal(PhoneReply.TooLate, Ask(pane, tab, Effort("ultra")));

        // Codex cambia los permisos con el próximo turno: queda anotado al momento.
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, Mode("plan")));
        Assert.Equal("plan", Setup(pane, tab).Mode);
        Assert.True((bool)pane.PhoneChoices["menus"]![0]!["mode_waits"]!);
    });
}
