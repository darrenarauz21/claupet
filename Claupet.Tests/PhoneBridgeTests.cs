using System.Text.Json;

namespace Claupet.Tests;

/// <summary>Lo que un teléfono vinculado ve y puede hacer: solo las sesiones abiertas en Claupet Terminal y sus permisos.</summary>
public sealed class PhoneBridgeTests
{
    const string Session = "0d5c6f0e-1111-4222-8333-944445555666";

    static readonly OpenSession Open = new("pestaña", Session, "Impuesto", PhoneStatus.Waiting)
    {
        Agent = AgentKinds.Claude, AgentName = "Claude Code", Model = "Opus", Effort = "alto", Project = "facturas", Branch = "main", Since = 1_790_000_000,
    };

    readonly List<(PendingApproval Item, PhoneChoice Choice, string? Reason, string Phone)> _answered = [];
    readonly List<string> _closed = [];
    readonly List<PhoneOrder> _orders = [];
    readonly PhoneBridge _bridge;

    public PhoneBridgeTests()
    {
        _bridge = new PhoneBridge((item, choice, reason, phone) => _answered.Add((item, choice, reason, phone)), _closed.Add, _orders.Add);
        _bridge.SetSessions([Open]);
    }

    static PendingApproval Permission(string session = Session, bool terminal = true, bool question = false, string tool = "Bash", string input = """{"command":"cargo test"}""") =>
        new(new ApprovalRequest(session, @"C:\repo", tool, "cargo test", input,
            question ? [new AskedQuestion("¿Cuál?", [("A", ""), ("B", "")], false)] : null) { FromTerminal = terminal }, "Impuesto");

    static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    static JsonElement Reply(string id, string choice) => Json($$"""{"type":"answer_permission","permission":"{{id}}","choice":{{choice}}}""");

    static JsonElement Close(string key) => Json($$"""{"type":"close_session","session":"{{key}}"}""");

    List<string> Shown() => [.. _bridge.State()["permissions"]!.AsArray().Select(p => (string)p!["id"]!)];

    [Fact]
    public void ElEstadoLlevaLasSesionesYSusPermisos()
    {
        var item = Permission();
        _bridge.SetPending([item]);

        Assert.Equal($$"""{"sessions":[{"id":"s","title":"Impuesto","status":"waiting","agent":"claude","agent_name":"Claude Code","model":"Opus","effort":"alto","project":"facturas","branch":"main","since":1790000000}],"permissions":[{"id":"{{item.Id}}","session":"s","text":"cargo test","expires":null}],"attachments":{"largest":20000000,"most":10,"side":2000}""" + "}",
            _bridge.State().ToJsonString().Replace("pesta\\u00F1a", "s"));
    }

    [Fact]
    public void LoQueCorreAparteVaConLaSesiónSoloSiHayAlgo()
    {
        _bridge.SetSessions([Open with { Status = PhoneStatus.Ready, Tasks = 2, TasksSince = 1_790_000_060 }, Open with { Key = "otra" }]);
        var sessions = _bridge.State()["sessions"]!.AsArray();
        Assert.Equal((PhoneStatus.Ready, 2, 1_790_000_060L), ((string)sessions[0]!["status"]!, (int)sessions[0]!["tasks"]!, (long)sessions[0]!["tasks_since"]!));
        Assert.Null(sessions[1]!["tasks"]);
    }

    [Fact]
    public async Task SoloSeVeYSeContestaLoQueClaupetTerminalEspera()
    {
        var detached = Permission();
        detached.Detached = true;
        PendingApproval[] others = [Permission(session: "otra"), Permission(terminal: false), Permission(question: true), detached];
        _bridge.SetPending(others);

        Assert.Empty(Shown());
        foreach (var item in others) Assert.Equal(PhoneReply.TooLate, await _bridge.Handle("t1", Reply(item.Id, """{"type":"allow_once"}""")));
        Assert.Empty(_answered);
    }

    [Fact]
    public async Task ContestaElPermisoQueSePidióYNoElQueLlegóDespués()
    {
        var first = Permission();
        var second = Permission();
        _bridge.SetPending([first, second]);

        Assert.Equal(PhoneReply.Done, await _bridge.Handle("t1", Reply(second.Id, """{"type":"deny","reason":"Mejor sin red"}""")));
        Assert.Equal((second, PhoneChoice.Deny, "Mejor sin red", "t1"), Assert.Single(_answered));

        // Se contestó en el equipo mientras el teléfono decidía.
        _bridge.SetPending([second]);
        Assert.Equal(PhoneReply.TooLate, await _bridge.Handle("t1", Reply(first.Id, """{"type":"allow_once"}""")));
        Assert.Single(_answered);
    }

    [Fact]
    public async Task LoQueNoConoceNoPermiteNada()
    {
        var item = Permission();
        _bridge.SetPending([item]);

        foreach (var request in new[] { Reply(item.Id, """{"type":"allow_forever"}"""), Reply(item.Id, "true"), Json("""{"type":"answer_permission"}"""), Json("""{"type":"send_message"}"""), Json("7") })
            Assert.Equal(PhoneReply.NotSupported, await _bridge.Handle("t1", request));
        Assert.Empty(_answered);
    }

    [Fact]
    public async Task CerrarEsperaAQueLaConsoleCierreYSePideUnaVez()
    {
        var first = _bridge.Handle("t1", Close(Open.Key));
        var second = _bridge.Handle("t2", Close(Open.Key));
        Assert.False(first.IsCompleted);
        Assert.Equal([Open.Key], _closed);

        _bridge.SetSessions([]);
        _bridge.Closed(Open.Key);

        Assert.Equal(PhoneReply.Done, await first.WaitAsync(Espera.Tope));
        Assert.Equal(PhoneReply.Done, await second.WaitAsync(Espera.Tope));
        Assert.Equal(PhoneReply.AlreadyClosed, await _bridge.Handle("t1", Close(Open.Key)));
        Assert.Equal([Open.Key], _closed);
    }

    [Fact]
    public async Task ElNombreNuevoLoPoneLaConsole()
    {
        var rename = _bridge.Handle("t1", Json("""{"type":"rename_session","session":"pestaña","title":""}"""));
        var order = Assert.Single(_orders);
        Assert.Equal(new PhoneOrder(1, Open.Key, Name: ""), order); // vacío: el automático
        Assert.Equal(order, ConsoleLink.Decode(ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.PhoneOrdered, Order = order }))!.Order);
        _bridge.Ordered(1, PhoneReply.Done);
        Assert.Equal(PhoneReply.Done, await rename.WaitAsync(Espera.Tope));
        Assert.Equal(PhoneReply.NotSupported, await _bridge.Handle("t1", Json("""{"type":"rename_session","session":"pestaña"}""")));
    }

    [Fact]
    public async Task EnviarYaYQuitarUnMensajeQueEsperaLosHaceLaConsole()
    {
        _ = _bridge.Handle("t1", Json("""{"type":"send_now","session":"pestaña","item":"7"}"""));
        _ = _bridge.Handle("t1", Json("""{"type":"send_now","session":"pestaña","item":"7","cut":true}"""));
        _ = _bridge.Handle("t1", Json("""{"type":"remove_message","session":"pestaña","item":"8"}"""));
        Assert.Equal([new PhoneOrder(1, Open.Key, Waiting: new PhoneWaiting("7")), new PhoneOrder(2, Open.Key, Waiting: new PhoneWaiting("7", Cut: true)),
            new PhoneOrder(3, Open.Key, Waiting: new PhoneWaiting("8", Remove: true))], _orders);
        foreach (var order in _orders)
            Assert.Equal(order, ConsoleLink.Decode(ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.PhoneOrdered, Order = order }))!.Order);
        Assert.Equal(PhoneReply.NotSupported, await _bridge.Handle("t1", Json("""{"type":"send_now","session":"pestaña"}""")));
    }

    [Fact]
    public async Task EscribirYDetenerLosHaceLaConsoleYSeEsperaLoQueDiga()
    {
        var send = _bridge.Handle("t1", Json("""{"type":"send_message","session":"pestaña","message":"m-1","text":"Agregue una prueba"}"""));
        var stop = _bridge.Handle("t1", Json("""{"type":"stop_turn","session":"pestaña"}"""));
        Assert.False(send.IsCompleted || stop.IsCompleted);
        Assert.Equal([new PhoneOrder(1, Open.Key, "m-1", "Agregue una prueba"), new PhoneOrder(2, Open.Key)], _orders);

        _bridge.Ordered(2, PhoneReply.Done);
        _bridge.Ordered(1, PhoneReply.Failed);
        _bridge.Ordered(1, PhoneReply.Done); // ya se contestó
        Assert.Equal(PhoneReply.Done, await stop.WaitAsync(Espera.Tope));
        Assert.Equal(PhoneReply.Failed, await send.WaitAsync(Espera.Tope));

        Assert.Equal(PhoneReply.AlreadyClosed, await _bridge.Handle("t1", Json("""{"type":"stop_turn","session":"otra"}""")));
        Assert.Equal(2, _orders.Count);
    }

    [Fact]
    public async Task AbrirUnaPideOtraAbiertaYSaberConQué()
    {
        var request = Json("""{"type":"open_session","message":"m-1","agent":"claude","project":"p1","branch":"main","model":null,"effort":"high","text":"Corrija el redondeo"}""");
        // La Console de antes no dice con qué se puede empezar.
        Assert.Equal(PhoneReply.NotSupported, await _bridge.Handle("t1", request));
        Assert.Null(_bridge.State()["start"]);

        var start = new System.Text.Json.Nodes.JsonObject { ["recent"] = new System.Text.Json.Nodes.JsonArray("Hola") };
        _bridge.SetSessions([], start);
        Assert.Equal(PhoneReply.AlreadyClosed, await _bridge.Handle("t1", request));
        Assert.Empty(_orders);

        _bridge.SetSessions([Open with { OpenedBy = "m-0" }], start);
        Assert.Equal("Hola", (string?)_bridge.State()["start"]!["recent"]![0]);
        Assert.Equal("m-0", (string?)_bridge.State()["sessions"]![0]!["opened_by"]);
        Assert.NotNull(_bridge.State()["start"]); // se puede leer más de una vez
        var opening = _bridge.Handle("t1", request);
        var order = Assert.Single(_orders);
        Assert.Equal(new PhoneOrder(order.Token, "", "m-1", "Corrija el redondeo", new PhoneOpening("claude", "p1", "main", null, "high")), order);
        Assert.Equal(order, ConsoleLink.Decode(ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.PhoneOrdered, Order = order }))!.Order);
        _bridge.Ordered(order.Token, PhoneReply.Done);
        Assert.Equal(PhoneReply.Done, await opening.WaitAsync(Espera.Tope));
    }

    [Fact]
    public async Task UnPlanYUnCanvasSeCambianConUnaSesiónAbierta()
    {
        var move = Json("""{"type":"move_task","plan":"p1","task":"t1","from":"doing","to":"done"}""");
        var comment = Json("""{"type":"comment","message":"m-1","canvas":"c1","section":"s1","text":"Más corto"}""");
        // La Console de antes no dice cuáles hay.
        Assert.Equal(PhoneReply.NotSupported, await _bridge.Handle("t1", move));
        Assert.Equal(PhoneReply.NotSupported, await _bridge.Handle("t1", comment));
        Assert.Null(_bridge.State()["plans"]);

        _bridge.SetSheets([new System.Text.Json.Nodes.JsonObject { ["id"] = "p1" }], []);
        Assert.Equal("""[{"id":"p1"}]""", _bridge.State()["plans"]!.ToJsonString());
        Assert.Equal("[]", _bridge.State()["canvases"]!.ToJsonString());
        Assert.Equal(PhoneReply.NotSupported, await _bridge.Handle("t1", Json("""{"type":"move_task","plan":"p1","task":7}""")));

        _bridge.SetSessions([]);
        Assert.Equal(PhoneReply.AlreadyClosed, await _bridge.Handle("t1", move));
        Assert.Empty(_orders);

        _bridge.SetSessions([Open]);
        var (moving, commenting) = (_bridge.Handle("t1", move), _bridge.Handle("t1", comment));
        Assert.Equal([new PhoneOrder(_orders[0].Token, "", Move: new PhoneMove("p1", "t1", "doing", "done")),
            new PhoneOrder(_orders[1].Token, "", "m-1", "Más corto", Comment: new PhoneComment("c1", "s1"))], _orders);
        foreach (var order in _orders)
            Assert.Equal(order, ConsoleLink.Decode(ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.PhoneOrdered, Order = order }))!.Order);
        _bridge.Ordered(_orders[1].Token, PhoneReply.Done);
        _bridge.Ordered(_orders[0].Token, PhoneReply.TooLate);
        Assert.Equal(PhoneReply.TooLate, await moving.WaitAsync(Espera.Tope));
        Assert.Equal(PhoneReply.Done, await commenting.WaitAsync(Espera.Tope));
    }

    [Fact]
    public async Task LoAdjuntoVaConSuMensajeALaConsole()
    {
        PhoneFile[] files = [new("a/1.jpg", "Foto 1.jpg", "image/jpeg"), new("a/2.pdf", "2.pdf")];
        var writing = _bridge.Handle("t1", Json("""{"type":"send_message","session":"pestaña","message":"m-1","text":"","attachments":["x","y"]}"""), files);
        var order = Assert.Single(_orders);
        Assert.Equal(new PhoneOrder(order.Token, "pestaña", "m-1", "", Files: files), order);
        var heard = ConsoleLink.Decode(ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.PhoneOrdered, Order = order }))!.Order!;
        Assert.Equal("", heard.Text); // vacío, pero un mensaje: no es detener el turno
        Assert.Equal(files, heard.Files);
        _bridge.Ordered(order.Token, PhoneReply.Done);
        Assert.Equal(PhoneReply.Done, await writing.WaitAsync(Espera.Tope));

        _bridge.SetSessions([Open with { NoImages = true }]);
        Assert.True((bool)_bridge.State()["sessions"]![0]!["no_images"]!);
    }

    [Fact]
    public void LaConversaciónYLosPedidosVanPorElCanal()
    {
        var order = new PhoneOrder(7, "s", "m-1", "Hola");
        Assert.Equal(order, ConsoleLink.Decode(ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.PhoneOrdered, Order = order }))!.Order);

        var talk = PhoneTalk.Of([new AgentBlock { Kind = AgentBlockKind.Say, Text = "Año\nnuevo" }]);
        var line = ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.PhoneTalk, Key = "s", Talk = talk });
        Assert.DoesNotContain('\n', line);
        Assert.Equal(talk.ToJsonString(), ConsoleLink.Decode(line)!.Talk!.ToJsonString());
    }

    [Theory]
    [InlineData("Bash", """{"command":"rm -rf x","description":"Limpia"}""", "rm -rf x")]
    [InlineData("Bash", """{"command":"curl x","dangerouslyDisableSandbox":true}""", "curl x\n\ndangerouslyDisableSandbox: true")]
    [InlineData("Edit", """{"file_path":"C:/repo/a.cs","old_string":"a","new_string":"b\nc"}""", "Edit\nC:/repo/a.cs\n\nold_string: a\n\nnew_string:\nb\nc")]
    [InlineData("mcp__pc__run", """{"command":"ls","host":"prod"}""", "mcp__pc__run\nls\n\nhost: prod")]
    [InlineData("mcp__db__run", """{"sql":"delete from t","limit":5}""", "mcp__db__run\n{\"sql\":\"delete from t\",\"limit\":5}")]
    [InlineData("Grep", "[]", "Grep\n[]")]
    public void ElTextoDiceQuéSeVaAPermitir(string tool, string input, string text) =>
        Assert.Equal(text, PhoneBridge.Text(Permission(tool: tool, input: input).Request));

    [Theory]
    [InlineData("Edit", "{}")]
    [InlineData("Bash", """{"command":" ","description":"Limpia"}""")]
    [InlineData("Write", """{"file_path":"","content":"a"}""")]
    public void LoQueNoSePuedeMostrarNoSePermiteDesdeElTeléfono(string tool, string input)
    {
        _bridge.SetPending([Permission(tool: tool, input: input)]);
        Assert.True((bool?)Assert.Single(_bridge.State()["permissions"]!.AsArray())!["cut"]);
    }

    [Fact]
    public void PermitirEnLaSesiónValeSoloParaLoMismo()
    {
        static string Key(string input, string tool = "Edit", string session = Session) => Approvals.SameKey(Permission(session, tool: tool, input: input).Request);
        const string Edit = """{"file_path":"a.cs","old_string":"a","new_string":"b"}""";

        Assert.Equal(Key(Edit), Key("""{ "file_path": "a.cs", "old_string": "a", "new_string": "b" }"""));
        Assert.NotEqual(Key(Edit), Key("""{"file_path":"a.cs","old_string":"a","new_string":"otra"}"""));
        Assert.NotEqual(Key(Edit), Key(Edit, "Write"));
        Assert.NotEqual(Key(Edit), Key(Edit, session: "otra"));
        // Lo que Claude Code cuenta de un comando cambia cada vez; el comando es el mismo.
        Assert.Equal(Key("""{"command":"ls","description":"Lista"}""", "Bash"), Key("""{"command":"ls","description":"Ver la carpeta"}""", "Bash"));
        Assert.NotEqual(Key("""{"command":"ls"}""", "Bash"), Key("""{"command":"ls","dangerouslyDisableSandbox":true}""", "Bash"));
    }

    [Fact]
    public void SiempreEnLaIslaValeParaElArchivoOParaLoMismoEntero()
    {
        static string Key(string input, string tool = "Edit", string session = Session) => Approvals.AlwaysKey(Permission(session, tool: tool, input: input).Request);

        Assert.Equal(Key("""{"file_path":"a.cs","new_string":"b"}"""), Key("""{"file_path":"a.cs","new_string":"otra"}"""));
        Assert.NotEqual(Key("""{"file_path":"a.cs"}"""), Key("""{"file_path":"b.cs"}"""));
        Assert.NotEqual(Key("""{"file_path":"a.cs"}"""), Key("""{"file_path":"a.cs"}""", session: "otra"));
        Assert.NotEqual(Key("""{"file_path":"a.cs"}"""), Key("""{"file_path":"a.cs"}""", "Write"));
        Assert.NotEqual(Key("""{"command":"ls"}""", "Bash"), Key("""{"command":"ls","dangerouslyDisableSandbox":true}""", "Bash"));
        // El resumen de estas dos se recorta igual: lo que cambia va después.
        var start = new string('x', 400);
        Assert.NotEqual(Key($$"""{"body":"{{start}}1"}""", "mcp__a__b"), Key($$"""{"body":"{{start}}2"}""", "mcp__a__b"));
    }

    [Fact]
    public void LasSesionesVanDeLaConsoleALaBandeja()
    {
        var setup = new PhoneSetup("m", "", null, "sesion", "el de la sesión", ["a", "b"], false);
        var sent = new ConsoleMessage { Type = ConsoleLink.PhoneSessions, Sessions = [Open, new("b", null, "Nueva", PhoneStatus.Ready) { Setup = setup }], Choices = new() { ["menus"] = new System.Text.Json.Nodes.JsonArray() } };
        var received = ConsoleLink.Decode(ConsoleLink.Encode(sent))!;
        Assert.NotNull(received.Choices!["menus"]);

        Assert.Equal(sent.Sessions, received.Sessions);
        // Una bandeja de antes no lo manda: no hay teléfonos.
        Assert.False(ConsoleLink.Decode("""{"Type":"estado"}""")!.Phone);
    }

    [Fact]
    public async Task LoQueSeEligeEnUnaSesiónLoHaceLaConsole()
    {
        var choices = new System.Text.Json.Nodes.JsonObject { ["menus"] = new System.Text.Json.Nodes.JsonArray("m"), ["specialists"] = new System.Text.Json.Nodes.JsonArray() };
        _bridge.SetSessions([Open with { Setup = new PhoneSetup("m", "opus", null, "plan", "solo planifica", ["a"], true) }], null, choices);
        var state = _bridge.State();
        Assert.Equal("""{"menu":"m","model":"opus","effort":null,"mode":"plan","mode_name":"solo planifica","specialists":["a"],"fixed":true}""", state["sessions"]![0]!["setup"]!.ToJsonString());
        Assert.Equal("""["m"]""", state["menus"]!.ToJsonString());
        Assert.Equal("[]", state["specialists"]!.ToJsonString());

        foreach (var (request, wanted) in new (string, PhoneChange)[]
        {
            ("""{"type":"choose_model","session":"pestaña","model":""}""", new("t1") { Model = "" }),
            ("""{"type":"choose_effort","session":"pestaña","effort":"high"}""", new("t1") { Effort = "high" }),
            ("""{"type":"choose_mode","session":"pestaña","mode":"plan"}""", new("t1") { Mode = "plan" }),
            ("""{"type":"choose_mode","session":"pestaña","mode":"auto","confirmed":true}""", new("t1") { Mode = "auto", Confirmed = true }),
            ("""{"type":"choose_mode","session":"pestaña","mode":"auto","confirmed":"true"}""", new("t1") { Mode = "auto" }),
            ("""{"type":"choose_mode","session":"pestaña","mode":"auto","confirmed":null}""", new("t1") { Mode = "auto" }),
            ("""{"type":"choose_specialists","session":"pestaña","specialists":["a","b"]}""", new("t1") { Specialists = ["a", "b"] }),
        })
        {
            var asked = _bridge.Handle("t1", Json(request));
            var order = ConsoleLink.Decode(ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.PhoneOrdered, Order = _orders[^1] }))!.Order!;
            Assert.Equal(Open.Key, order.Session);
            Assert.Equal((wanted.Phone, wanted.Model, wanted.Effort, wanted.Mode, wanted.Confirmed), (order.Change!.Phone, order.Change.Model, order.Change.Effort, order.Change.Mode, order.Change.Confirmed));
            Assert.Equal(wanted.Specialists, order.Change.Specialists);
            _bridge.Ordered(order.Token, PhoneReply.Done);
            Assert.Equal(PhoneReply.Done, await asked.WaitAsync(Espera.Tope));
        }
        Assert.Equal(PhoneReply.NotSupported, await _bridge.Handle("t1", Json("""{"type":"choose_specialists","session":"pestaña","specialists":"a"}""")));
        Assert.Equal(PhoneReply.AlreadyClosed, await _bridge.Handle("t1", Json("""{"type":"choose_mode","session":"otra","mode":"plan"}""")));
    }

    [Fact]
    public void ElMotivoLlegaAlAgente()
    {
        Assert.Contains("Mejor sin red", Approvals.Deny(" Mejor sin red "));
        Assert.Equal(Approvals.Deny(), Approvals.Deny("  "));
    }

    [Fact]
    public async Task LosTemasNoPidenUnaSesiónAbierta()
    {
        var request = Json("""{"type":"delete_theme","theme":"mar"}""");
        Assert.Equal(PhoneReply.NotSupported, await _bridge.Handle("t1", request));
        _bridge.Themes = asked => asked.GetProperty("theme").GetString()!;
        _bridge.SetSessions([]);
        Assert.Equal("mar", await _bridge.Handle("t1", request));
        Assert.Equal("mar", await _bridge.Handle("t1", Json("""{"type":"rename_theme","theme":"mar","name":"Océano"}""")));
    }
}
