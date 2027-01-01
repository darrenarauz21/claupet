using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Contestar desde el teléfono lo que pregunta un agente: lo que ve, lo que vuelve y quién llegó primero.</summary>
public sealed class PhoneQuestionsTests
{
    const string Session = "0d5c6f0e-1111-4222-8333-944445555666";
    const string Two = """{"questions":[{"question":"¿Color?","header":"Color","options":[{"label":"Rojo","description":"","preview":"+--+\n|  |"},{"label":"Azul","description":"El del mar"}],"multiSelect":false},{"question":"¿Frutas?","header":"Frutas","options":[{"label":"Pera","description":""},{"label":"Uva","description":""}],"multiSelect":true}]}""";

    static readonly OpenSession Open = new("tab", Session, "Impuesto", PhoneStatus.Waiting);

    readonly List<PendingApproval> _replied = [];
    readonly List<PhoneOrder> _orders = [];
    readonly PhoneBridge _bridge;

    public PhoneQuestionsTests()
    {
        _bridge = new PhoneBridge((_, _, _, _) => Assert.Fail("Se contestó un permiso"), _ => { }, _orders.Add, _replied.Add);
        _bridge.SetSessions([Open]);
    }

    /// <summary>Como llega a la bandeja: por el mismo texto que Claupet Terminal manda a la isla.</summary>
    static PendingApproval Asked(string input = Two, string? asking = "b-1", bool terminal = true, string tool = "AskUserQuestion")
    {
        var hook = new JsonObject
        {
            ["hook_event_name"] = "PermissionRequest", ["session_id"] = Session, ["cwd"] = "/repo", ["tool_name"] = tool,
            ["tool_input"] = JsonNode.Parse(input), [Approvals.TerminalField] = terminal,
        };
        if (asking is not null) hook[Approvals.AskingField] = asking;
        return new(Approvals.Parse(hook.ToJsonString())!, "Impuesto");
    }

    static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    static JsonElement Reply(string id, string picked) => Json($$"""{"type":"answer_question","question":"{{id}}","message":"m-1","picked":{{picked}}}""");

    JsonNode Shown() => Assert.Single(_bridge.State()["questions"]!.AsArray())!;

    [Fact]
    public void VaConTodoLoQueSePregunta()
    {
        var item = Asked();
        _bridge.SetPending([item]);

        var expected = JsonNode.Parse($$"""
            {"questions":[
              {"title":"Color","text":"¿Color?","many":false,"options":[{"label":"Rojo","detail":"","preview":"+--+\n|  |"},{"label":"Azul","detail":"El del mar"}]},
              {"title":"Frutas","text":"¿Frutas?","many":true,"options":[{"label":"Pera","detail":""},{"label":"Uva","detail":""}]}],
             "id":"{{item.Id}}","session":"tab"}
            """);
        Assert.True(JsonNode.DeepEquals(expected, Shown()), Shown().ToJsonString());
        Assert.Empty(_bridge.State()["permissions"]!.AsArray());

        _bridge.SetPending([]);
        Assert.Null(_bridge.State()["questions"]); // sin preguntas, el estado es el de siempre
    }

    [Theory]
    [InlineData("""{"questions":[{"question":"¿Seguimos?","options":[{"label":"Sí"}]}]}""", "b-1")] // una sola opción: la isla tampoco la muestra
    [InlineData("""{"questions":[{"question":"¿Seguimos?","options":[{"label":"Sí"},{"label":"No"}]},{"question":"¿Seguimos?","options":[{"label":"A"},{"label":"B"}]}]}""", "b-1")] // no se sabría cuál es cuál
    [InlineData("""{"questions":[{"question":"¿Seguimos?","options":[{"label":"Sí"},{"label":"No"}]}]}""", null)] // una Claupet Console de antes
    public async Task LaQueNoSePuedeContestarDesdeElTeléfonoLoDice(string input, string? asking)
    {
        var item = Asked(input, asking);
        _bridge.SetPending([item]);

        Assert.True((bool?)Shown()["cut"]);
        var question = Assert.Single(Shown()["questions"]!.AsArray())!;
        Assert.StartsWith("¿Seguimos?", (string?)question["text"]);
        Assert.Null(question["options"]);
        Assert.Empty(_bridge.State()["permissions"]!.AsArray()); // nunca se ofrece como un permiso
        Assert.Equal(PhoneReply.SeeOnComputer, await _bridge.Handle("t1", Reply(item.Id, """[{"options":[0]}]""")));
        Assert.Empty(_orders);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"questions":"no"}""")]
    public void LaQueNoSeEntiendeSoloAvisa(string input)
    {
        _bridge.SetPending([Asked(input)]);
        Assert.True((bool?)Shown()["cut"]);
    }

    [Fact]
    public async Task UnPermisoYUnaPreguntaNuncaSeContestanPorLaOtraVía()
    {
        var (question, permission) = (Asked(), Asked("""{"command":"ls"}""", tool: "Bash"));
        _bridge.SetPending([question, permission]);

        Assert.Equal(question.Id, (string?)Shown()["id"]);
        Assert.Equal(permission.Id, (string?)Assert.Single(_bridge.State()["permissions"]!.AsArray())!["id"]);
        Assert.Equal(PhoneReply.TooLate, await _bridge.Handle("t1", Reply(permission.Id, """[{"options":[0]}]""")));
        Assert.Equal(PhoneReply.TooLate, await _bridge.Handle("t1", Json($$$"""{"type":"answer_permission","permission":"{{{question.Id}}}","choice":{"type":"allow_once"}}""")));
        Assert.Empty(_orders);
    }

    [Fact]
    public async Task LaDeUnaSesiónAbiertaFueraDeClaupetSeContestaEnElEquipo()
    {
        var item = Asked(terminal: false);
        _bridge.SetPending([item]);
        Assert.Null(_bridge.State()["questions"]);
        Assert.Equal(PhoneReply.TooLate, await _bridge.Handle("t1", Reply(item.Id, """[{"options":[0]},{"options":[0]}]""")));
    }

    [Theory]
    [InlineData(PhoneReply.Done, true)]
    [InlineData(PhoneReply.TooLate, true)] // se adelantaron en el equipo
    [InlineData(PhoneReply.Failed, false)]
    public async Task LaContestaLaConsoleYSeEsperaLoQueDiga(string said, bool gone)
    {
        var item = Asked();
        _bridge.SetPending([item]);
        var reply = _bridge.Handle("t1", Reply(item.Id, """[{"options":[1],"other":null},{"options":[0,1],"other":" Mango "}]"""));
        Assert.False(reply.IsCompleted);

        var order = Assert.Single(_orders);
        var received = ConsoleLink.Decode(ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.PhoneOrdered, Order = order }))!.Order!;
        Assert.Equal(("tab", "b-1", null), (received.Session, received.Answer!.Asking, received.Text));
        Assert.Equal(["Azul"], received.Answer.Picks["¿Color?"]);
        Assert.Equal(["Pera", "Uva", "Mango"], received.Answer.Picks["¿Frutas?"]);

        _bridge.Ordered(order.Token, said);
        Assert.Equal(said, await reply.WaitAsync(Espera.Tope));
        Assert.Equal(gone ? [item] : [], _replied);
    }

    [Theory]
    [InlineData("""[{"options":[0]}]""")] // falta una
    [InlineData("""[{"options":[0]},{"options":[]}]""")]
    [InlineData("""[{"options":[2]},{"options":[0]}]""")] // no la ofrecía
    [InlineData("""[{"options":[-1]},{"options":[0]}]""")]
    [InlineData("""[{"options":[0,1]},{"options":[0]}]""")] // era una sola
    [InlineData("""[{"options":[0],"other":"Verde"},{"options":[0]}]""")]
    [InlineData("""[{"options":[],"other":"  "},{"options":[0]}]""")]
    [InlineData("""[{"options":["Rojo"]},{"options":[0]}]""")]
    [InlineData("""[7,{"options":[0]}]""")]
    [InlineData("true")]
    public async Task LaQueNoContestaTodoNoLlegaAlAgente(string picked)
    {
        var item = Asked();
        _bridge.SetPending([item]);
        Assert.Equal(PhoneReply.Failed, await _bridge.Handle("t1", Reply(item.Id, picked)));
        Assert.Empty(_orders);
        Assert.Empty(_replied);
    }

    // ── En la Console ───────────────────────────────────────────────────────────────────────

    /// <summary>Un agente abierto: repite lo que se le escribe.</summary>
    static Process Run(TerminalAgent agent)
    {
        var start = OperatingSystem.IsWindows() ? new ProcessStartInfo("findstr", "\"^\"") : new ProcessStartInfo("cat");
        (start.CreateNoWindow, start.UseShellExecute, start.RedirectStandardInput, start.RedirectStandardOutput) = (true, false, true, true);
        var process = Process.Start(start)!;
        typeof(TerminalAgent).GetField("_process", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(agent, process);
        return process;
    }

    static void Ask(TerminalAgent agent, string request) =>
        agent.Transcript.Apply($$$"""{"type":"control_request","request_id":"{{{request}}}","request":{"subtype":"can_use_tool","tool_name":"AskUserQuestion","input":{{{Two}}},"tool_use_id":"tu-{{{request}}}"}}""");

    [Fact]
    public void ContestarDesdeElTeléfonoEsContestarEnElBloqueYValeLaPrimera() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(Path.GetTempPath()), a => a()), "cuenta");
        pane.Add(tab);
        Ask(tab.Agent, "r-1");
        Ask(tab.Agent, "r-2");
        var (first, second) = (tab.Agent.Transcript.Blocks[^2], tab.Agent.Transcript.Blocks[^1]);
        Assert.NotEqual(first.Asking, second.Asking);

        static Dictionary<string, IReadOnlyList<string>> Picks(string color) => new() { ["¿Color?"] = [color], ["¿Frutas?"] = ["Uva"] };
        string Answer(string asking, string color) => pane.FromPhone(new PhoneOrder(1, tab.Key, Answer: new PhoneAnswer(asking, Picks(color))));

        Assert.Equal(PhoneReply.Failed, Answer(first.Asking, "Azul")); // el agente no está abierto
        Assert.Null(first.Answer);

        var process = Run(tab.Agent);
        try
        {
            Assert.Equal(PhoneReply.TooLate, Answer("otra", "Azul"));
            Assert.Equal(PhoneReply.Done, Answer(first.Asking, "Azul"));
            Assert.Equal((PermissionAnswer.Allow, "Azul"), (first.Answer, first.Picks!["¿Color?"][0]));
            Assert.Null(second.Answer); // la que llegó después sigue esperando

            // En el equipo se adelantaron con la segunda: lo del teléfono no la cambia.
            tab.Agent.Answer(second, Picks("Rojo"));
            Assert.Equal(PhoneReply.TooLate, Answer(second.Asking, "Azul"));
            Assert.Equal("Rojo", second.Picks!["¿Color?"][0]);

            process.StandardInput.Close();
            var written = process.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(["r-1", "r-2"], written.Select(l => (string?)JsonNode.Parse(l)!["response"]!["request_id"]));
        }
        finally
        {
            pane.CloseAll(); // cierra también el proceso
        }
    });

    [Fact]
    public void UnPermisoNoSeContestaComoUnaPregunta() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(Path.GetTempPath()), a => a()), "cuenta");
        pane.Add(tab);
        tab.Agent.Transcript.Apply("""{"type":"control_request","request_id":"r-1","request":{"subtype":"can_use_tool","tool_name":"Bash","input":{"command":"ls"},"tool_use_id":"tu1"}}""");
        var permission = tab.Agent.Transcript.Blocks[^1];
        Assert.Equal(PhoneReply.TooLate, pane.FromPhone(new PhoneOrder(1, tab.Key, Answer: new PhoneAnswer(permission.Asking, new Dictionary<string, IReadOnlyList<string>>()))));
        Assert.Null(permission.Answer);
    });

    [Fact]
    public void NiLaDeOtraSesiónNiLaQueElAgenteYaNoEsperaSeContestan() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        TerminalPane.Tab Tab()
        {
            var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(Path.GetTempPath()), a => a()) { Wire = _ => { } }, "cuenta");
            pane.Add(tab);
            Ask(tab.Agent, "r-1");
            return tab;
        }
        var (one, two) = (Tab(), Tab());
        var question = two.Agent.Transcript.Blocks[^1];
        var picks = new Dictionary<string, IReadOnlyList<string>> { ["¿Color?"] = ["Azul"], ["¿Frutas?"] = ["Uva"] };
        string Answer(TerminalPane.Tab tab) => pane.FromPhone(new PhoneOrder(1, tab.Key, Answer: new PhoneAnswer(question.Asking, picks)));

        Assert.Equal(PhoneReply.TooLate, Answer(one));
        Assert.Null(question.Answer);

        two.Agent.Received("""{"type":"control_cancel_request","request_id":"r-1"}"""); // se cortó el turno
        Assert.Equal(PhoneReply.TooLate, Answer(two));
        Assert.Equal(PermissionAnswer.Deny, question.Answer);
        Assert.Null(question.Picks);
    });

    [Fact]
    public void LoQuePreguntaCadaAgenteLlegaIgualALaBandeja()
    {
        var transcript = new AgentTranscript();
        transcript.Apply($$$"""{"type":"control_request","request_id":"r-1","request":{"subtype":"can_use_tool","tool_name":"AskUserQuestion","input":{{{Two}}},"tool_use_id":"tu1"}}""");
        var block = transcript.Blocks[^1];
        var request = Approvals.Parse(AgentProtocol.IslandRequest(block, Session, "/repo"))!;
        Assert.Equal(block.Asking, request.Asking);
        Assert.Equal(["Color", "Frutas"], PhoneQuestions.Answerable(request)!.Select(q => q.Header));
        // El hook de Claude Code no dice en qué bloque espera: no hay ninguno.
        Assert.Null(Approvals.Parse($$$"""{"hook_event_name":"PermissionRequest","session_id":"s","tool_name":"AskUserQuestion","tool_input":{{{Two}}}}""")!.Asking);
    }
}
