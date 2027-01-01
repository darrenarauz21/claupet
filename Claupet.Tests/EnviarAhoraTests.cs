using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Border = Avalonia.Controls.Border;
using Panel = Avalonia.Controls.Panel;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;
using TextBlock = Avalonia.Controls.TextBlock;

namespace Claupet.Tests;

/// <summary>
/// Un pedido escrito mientras el agente trabaja: si espera, si ya lo leyó, enviarlo ya y quitarlo. Cada agente con lo que
/// contesta de verdad (Claude Code 2.1.358, codex-cli 0.179.0, opencode 2.2.7; los demás, por ACP sin sumar al turno).
/// </summary>
public sealed class EnviarAhoraTests
{
    readonly List<JsonNode> _sent = [];
    readonly List<AgentBlock> _told = [];

    TerminalAgent Agent(string kind = AgentKinds.Claude)
    {
        var agent = new TerminalAgent(new AgentOptions(Path.GetTempPath(), Kind: kind), a => a()) { Wire = line => _sent.Add(JsonNode.Parse(line)!) };
        agent.Changed += _told.AddRange;
        return agent;
    }

    static void Tell(TerminalAgent agent, string json) => agent.Received(json);

    static string[] Asks(TerminalAgent agent) =>
        [.. agent.Transcript.Blocks.Where(b => b.Kind == AgentBlockKind.Ask).Select(b => b.Text + (b.Delivery is { } d ? ":" + d : ""))];

    // ── Claude Code ─────────────────────────────────────────────────────────────────────────

    JsonNode User(string text) => _sent.Last(l => (string?)l["type"] == "user" && l["message"]!["content"]!.ToString() == text);
    JsonNode[] Controls(string subtype) => [.. _sent.Where(l => (string?)l["request"]?["subtype"] == subtype)];

    void Cycle(TerminalAgent agent, string text, string state) =>
        Tell(agent, new JsonObject { ["type"] = "command_lifecycle", ["command_uuid"] = (string?)User(text)["uuid"], ["state"] = state }.ToJsonString());

    static void Step(TerminalAgent agent, string id, string tool, string? parent = null) => Tell(agent, new JsonObject
    {
        ["type"] = "assistant", ["parent_tool_use_id"] = parent,
        ["message"] = new JsonObject { ["id"] = "m-" + id, ["content"] = new JsonArray(new JsonObject { ["type"] = "tool_use", ["id"] = id, ["name"] = tool, ["input"] = new JsonObject { ["command"] = "make" } }) },
    }.ToJsonString());

    static void Started(TerminalAgent agent, string task, string step, bool aside = false) =>
        Tell(agent, $$"""{"type":"system","subtype":"task_started","task_id":"{{task}}","tool_use_id":"{{step}}","description":"make","is_backgrounded":{{(aside ? "true" : "false")}}}""");

    static void Result(TerminalAgent agent) => Tell(agent, """{"type":"result","subtype":"success","is_error":false}""");

    /// <summary>Un turno de Claude Code en marcha y esos pedidos en espera.</summary>
    TerminalAgent Claude(params string[] waiting)
    {
        var agent = Agent();
        agent.Send("uno");
        Cycle(agent, "uno", "queued");
        Cycle(agent, "uno", "started");
        foreach (var text in waiting)
        {
            agent.Send(text);
            Cycle(agent, text, "queued");
        }
        return agent;
    }

    static AgentBlock Ask(TerminalAgent agent, string text) => agent.Transcript.Blocks.Last(b => b.Kind == AgentBlockKind.Ask && b.Text == text);

    [Fact]
    public void ClaudeCodeDiceCuándoLoLeyóYElPrimeroNoEspera()
    {
        var agent = Claude("dos");
        Assert.Equal(["uno", "dos:Waiting"], Asks(agent));
        _told.Clear();
        Cycle(agent, "dos", "started"); // entre un paso y otro, en el mismo turno
        Assert.Equal(["uno", "dos:Read"], Asks(agent));
        Assert.Contains(Ask(agent, "dos"), _told);
        Cycle(agent, "dos", "cancelled"); // se cortó el turno después: ya lo había leído
        Assert.Equal(["uno", "dos:Read"], Asks(agent));
    }

    [Fact]
    public void UnClaudeCodeQueNoLoCuentaQuedaComoAntes()
    {
        var agent = Agent();
        agent.Send("uno");
        agent.Send("dos");
        Assert.Equal(["uno", "dos"], Asks(agent));
        Assert.False(agent.SendNow(Ask(agent, "dos")));
        Assert.False(agent.Withdraw(Ask(agent, "dos")));
        Assert.Equal(2, _sent.Count);
    }

    [Fact]
    public void EnviarAhoraPasaElComandoLargoASegundoPlanoSinCortarlo()
    {
        var agent = Claude("dos", "tres", "cuatro");
        Step(agent, "s1", "Bash");
        Started(agent, "t1", "s1");
        Step(agent, "s2", "Bash");
        Started(agent, "t2", "s2", aside: true); // este ya va aparte
        Assert.False(agent.Driver.SendNowCuts);

        Assert.True(agent.SendNow(Ask(agent, "tres")));
        Assert.Equal(["uno", "dos:Sending", "tres:Sending", "cuatro:Waiting"], Asks(agent)); // los de antes van con él
        Assert.Equal("s1", (string?)Assert.Single(Controls("background_tasks"))["request"]!["tool_use_id"]);
        Assert.Empty(Controls("interrupt"));
        Assert.False(agent.SendNow(Ask(agent, "tres"))); // dos veces no

        // Antes de leerlo alcanzó a empezar otro comando: también espera.
        Step(agent, "s3", "Bash");
        Started(agent, "t3", "s3");
        Started(agent, "t3", "s3");
        Assert.Equal(["s1", "s3"], Controls("background_tasks").Select(c => (string)c["request"]!["tool_use_id"]!));

        foreach (var text in new[] { "dos", "tres" }) Cycle(agent, text, "started");
        Step(agent, "s4", "Bash");
        Started(agent, "t4", "s4"); // ya lo leyó: lo que sigue no se toca
        Assert.Equal(2, Controls("background_tasks").Length);
        Assert.Equal(["uno", "dos:Read", "tres:Read", "cuatro:Waiting"], Asks(agent));
    }

    [Fact]
    public void UnSubagenteTambiénYLoQueCorreDentroDeÉlNo()
    {
        var agent = Claude("dos");
        Step(agent, "a1", "Agent");
        Started(agent, "t1", "a1");
        Step(agent, "b1", "Bash", parent: "a1");
        Started(agent, "t2", "b1");
        agent.SendNow(Ask(agent, "dos"));
        Assert.Equal("a1", (string?)Assert.Single(Controls("background_tasks"))["request"]!["tool_use_id"]);
    }

    [Fact]
    public void ConUnPermisoSinContestarSeCortaYElPermisoSeCierra()
    {
        var agent = Claude("dos");
        Tell(agent, """{"type":"control_request","request_id":"p1","request":{"subtype":"can_use_tool","tool_name":"Write","input":{"file_path":"a.txt"},"tool_use_id":"w1"}}""");
        Assert.True(agent.Driver.SendNowCuts);
        Assert.True(agent.SendNow(Ask(agent, "dos")));
        var cut = Assert.Single(Controls("interrupt"))["request"]!;
        Assert.True((bool)cut["send_now"]!);
        Assert.Equal((string?)User("dos")["uuid"], (string?)cut["message_uuid"]);

        Tell(agent, """{"type":"control_cancel_request","request_id":"p1"}""");
        Assert.Equal(PermissionAnswer.Deny, agent.Transcript.Blocks.Single(b => b.Kind == AgentBlockKind.Permission).Answer);
        Result(agent);
        Cycle(agent, "uno", "cancelled");
        Cycle(agent, "dos", "started");
        Assert.Equal(["uno", "dos:Read"], Asks(agent));
        Assert.False(agent.Driver.SendNowCuts);
    }

    [Fact]
    public void UnaHerramientaDeUnServidorMcpTambiénSeCorta()
    {
        var agent = Claude("dos");
        Step(agent, "s1", "mcp__canvas__canvas_read");
        Assert.True(agent.Driver.SendNowCuts);
    }

    [Fact]
    public void QuitarloSoloLoSacaSiNoLoLeyó()
    {
        var agent = Claude("dos", "tres");
        Assert.True(agent.Withdraw(Ask(agent, "dos")));
        agent.Withdraw(Ask(agent, "dos")); // otra vez antes de que conteste: no se repite
        var order = Assert.Single(Controls("cancel_async_message"));
        Assert.Equal((string?)User("dos")["uuid"], (string?)order["request"]!["message_uuid"]);
        Assert.Contains("dos:Waiting", Asks(agent)); // sigue hasta que conteste
        Cycle(agent, "dos", "cancelled");
        Assert.Equal(["uno", "tres:Waiting"], Asks(agent));

        // Justo lo leyó: no se quita, y no queda ningún aviso.
        agent.Withdraw(Ask(agent, "tres"));
        Cycle(agent, "tres", "started");
        Tell(agent, new JsonObject
        {
            ["type"] = "control_response",
            ["response"] = new JsonObject
            {
                ["subtype"] = "success", ["request_id"] = (string?)Controls("cancel_async_message")[^1]["request_id"],
                ["response"] = new JsonObject { ["cancelled"] = false },
            },
        }.ToJsonString());
        Assert.Equal(["uno", "tres:Read"], Asks(agent));
        Assert.DoesNotContain(agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Notice);
    }

    [Fact]
    public void SiClaudeCodeLoDescartaODejaDeCorrerQuedaSinLeer()
    {
        var agent = Claude("dos", "tres", "cuatro");
        Cycle(agent, "dos", "cancelled");
        Cycle(agent, "tres", "started");
        agent.Transcript.NotRead();
        Assert.Equal(["uno", "dos:Unread", "tres:Read", "cuatro:Unread"], Asks(agent));
    }

    // ── Codex ───────────────────────────────────────────────────────────────────────────────

    JsonNode[] Calls(string method) => [.. _sent.Where(l => (string?)l["method"] == method)];
    static string Said(JsonNode call) => (string)(call["params"]!["input"] ?? call["params"]!["prompt"])!.AsArray()[^1]!["text"]!;
    string[] Turns() => [.. Calls("turn/start").Select(Said)];
    string[] Steers() => [.. Calls("turn/steer").Select(Said)];

    void Reply(TerminalAgent agent, string method, JsonObject result) =>
        Tell(agent, new JsonObject { ["id"] = Calls(method)[^1]["id"]!.DeepClone(), ["result"] = result }.ToJsonString());
    void Refuse(TerminalAgent agent, string method, string message) =>
        Tell(agent, new JsonObject { ["id"] = Calls(method)[^1]["id"]!.DeepClone(), ["error"] = new JsonObject { ["code"] = -32600, ["message"] = message } }.ToJsonString());

    static void Turn(TerminalAgent agent, string what, string turn) =>
        Tell(agent, new JsonObject
        {
            ["method"] = "turn/" + what,
            ["params"] = new JsonObject { ["threadId"] = "t-1", ["turn"] = new JsonObject { ["id"] = turn, ["status"] = what == "started" ? "inProgress" : "completed" } },
        }.ToJsonString());

    /// <summary>Codex lee el pedido de esa llamada.</summary>
    static void Echo(TerminalAgent agent, JsonNode call, string turn) => Tell(agent, new JsonObject
    {
        ["method"] = "item/started",
        ["params"] = new JsonObject
        {
            ["threadId"] = "t-1", ["turnId"] = turn,
            ["item"] = new JsonObject { ["type"] = "userMessage", ["id"] = "i", ["clientId"] = (string?)call["params"]!["clientUserMessageId"], ["content"] = new JsonArray() },
        },
    }.ToJsonString());

    void Open(TerminalAgent agent)
    {
        foreach (var line in agent.Driver.Opening(agent.Options)) _sent.Add(JsonNode.Parse(line)!);
        Reply(agent, "initialize", []);
        Reply(agent, "model/list", new JsonObject { ["data"] = new JsonArray() });
        Reply(agent, "thread/start", new JsonObject { ["thread"] = new JsonObject { ["id"] = "t-1" } });
    }

    TerminalAgent Codex(params string[] waiting)
    {
        var agent = Agent(AgentKinds.Codex);
        Open(agent);
        agent.Send("uno");
        Turn(agent, "started", "u-1");
        Echo(agent, Calls("turn/start")[^1], "u-1");
        foreach (var text in waiting) agent.Send(text);
        return agent;
    }

    [Fact]
    public void EnCodexEsperaElFinalDelTurnoOSeSumaSinCortar()
    {
        var agent = Codex("dos", "tres", "cuatro");
        Assert.Equal(["uno", "dos:Waiting", "tres:Waiting", "cuatro:Waiting"], Asks(agent));
        Assert.False(agent.Driver.SendNowCuts);
        Assert.True(agent.SendNow(Ask(agent, "tres")));
        Assert.Equal(["uno", "dos:Sending", "tres:Sending", "cuatro:Waiting"], Asks(agent));
        Assert.Equal(["dos"], Steers()); // de a uno, en orden
        Assert.Equal(("t-1", "u-1"), ((string?)Calls("turn/steer")[0]["params"]!["threadId"], (string?)Calls("turn/steer")[0]["params"]!["expectedTurnId"]));
        Reply(agent, "turn/steer", new JsonObject { ["turnId"] = "u-1" });
        Assert.Equal(["dos", "tres"], Steers());
        Echo(agent, Calls("turn/steer")[1], "u-1"); // lo lee antes de contestar que lo sumó
        Reply(agent, "turn/steer", new JsonObject { ["turnId"] = "u-1" });
        Echo(agent, Calls("turn/steer")[0], "u-1");
        Assert.Equal(["uno", "dos:Read", "tres:Read", "cuatro:Waiting"], Asks(agent));

        Turn(agent, "completed", "u-1");
        Assert.Equal(["uno", "cuatro"], Turns()); // nada se repite
        Turn(agent, "started", "u-2");
        Assert.Equal(["uno", "dos:Read", "tres:Read", "cuatro:Read"], Asks(agent));
        Assert.Empty(Calls("turn/interrupt"));
    }

    [Fact]
    public void SiElTurnoDeCodexTerminaJustoAlEnviarSaleEnElSiguiente()
    {
        var agent = Codex("dos", "tres");
        agent.SendNow(Ask(agent, "dos"));
        Turn(agent, "completed", "u-1");
        Assert.Equal(["uno"], Turns()); // «dos» está en camino: «tres» no se le adelanta
        Refuse(agent, "turn/steer", "no active turn to steer");
        Assert.Equal(["uno", "dos"], Turns());
        Turn(agent, "started", "u-2");
        Assert.Equal(["uno", "dos:Read", "tres:Waiting"], Asks(agent));
        Assert.DoesNotContain(agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Notice);
    }

    [Fact]
    public void LoQueCodexAceptóYNoAlcanzóALeerSaleEnElSiguiente()
    {
        var agent = Codex("dos", "tres");
        agent.SendNow(Ask(agent, "dos"));
        Reply(agent, "turn/steer", new JsonObject { ["turnId"] = "u-1" });
        Turn(agent, "completed", "u-1");
        Assert.Equal(["uno", "dos"], Turns());

        // Lo mismo si la respuesta llega después del final.
        Turn(agent, "started", "u-2");
        agent.SendNow(Ask(agent, "tres"));
        Turn(agent, "completed", "u-2");
        Reply(agent, "turn/steer", new JsonObject { ["turnId"] = "u-2" });
        Assert.Equal(["uno", "dos", "tres"], Turns());
    }

    [Fact]
    public void UnTurnoDeCodexAlQueNoSeLeSumaNadaLosDejaEsperando()
    {
        var agent = Codex("dos", "tres");
        agent.SendNow(Ask(agent, "tres"));
        Refuse(agent, "turn/steer", "cannot steer this turn");
        Assert.Equal(["uno", "dos:Waiting", "tres:Waiting"], Asks(agent));
        Assert.Single(Steers());
        Turn(agent, "completed", "u-1");
        Assert.Equal(["uno", "dos"], Turns());
    }

    [Fact]
    public void EnCodexSePuedeAntesDeQueElTurnoTengaId()
    {
        var agent = Agent(AgentKinds.Codex);
        Open(agent);
        agent.Send("uno");
        agent.Send("dos");
        agent.SendNow(Ask(agent, "dos"));
        Assert.Empty(Steers());
        Reply(agent, "turn/start", new JsonObject { ["turn"] = new JsonObject { ["id"] = "u-1" } });
        Assert.Equal(["dos"], Steers());
    }

    [Fact]
    public void QuitarEnCodexLoSacaDeLaCola()
    {
        var agent = Codex("dos", "tres");
        Assert.True(agent.Withdraw(Ask(agent, "dos")));
        Assert.Equal(["uno", "tres:Waiting"], Asks(agent));
        Turn(agent, "completed", "u-1");
        Assert.Equal(["uno", "tres"], Turns());
        Assert.False(agent.Withdraw(Ask(agent, "tres"))); // ya salió
    }

    [Fact]
    public void SiCodexNoAbreLoQueEsperabaQuedaSinLeer()
    {
        var agent = Agent(AgentKinds.Codex);
        foreach (var line in agent.Driver.Opening(agent.Options)) _sent.Add(JsonNode.Parse(line)!);
        agent.Send("uno");
        agent.Send("dos");
        Assert.Equal(["uno", "dos:Waiting"], Asks(agent));
        Refuse(agent, "initialize", "no");
        Assert.Equal(["uno:Unread", "dos:Unread"], Asks(agent));
    }

    // ── OpenCode, Gemini CLI y Copilot CLI ──────────────────────────────────────────────────

    string[] Prompts() => [.. Calls("session/prompt").Select(c => string.Join("+", c["params"]!["prompt"]!.AsArray().Select(p => (string?)p!["text"])))];

    TerminalAgent Acp(string kind, params string[] waiting)
    {
        var agent = Agent(kind);
        foreach (var line in agent.Driver.Opening(agent.Options)) _sent.Add(JsonNode.Parse(line)!);
        Reply(agent, "initialize", kind == AgentKinds.OpenCode
            ? new JsonObject { ["protocolVersion"] = 1, ["_meta"] = new JsonObject { ["steering"] = new JsonObject { ["supported"] = true } } }
            : new JsonObject { ["protocolVersion"] = 1 });
        Reply(agent, "session/new", new JsonObject { ["sessionId"] = "s-1" });
        agent.Send("uno");
        foreach (var text in waiting) agent.Send(text);
        return agent;
    }

    static void Chunk(TerminalAgent agent) =>
        Tell(agent, """{"method":"session/update","params":{"sessionId":"s-1","update":{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"Listo"}}}}""");

    void Ends(TerminalAgent agent, string reason = "end_turn") => Reply(agent, "session/prompt", new JsonObject { ["stopReason"] = reason });

    [Fact]
    public void OpenCodeLoSumaAlTurnoYNoDiceSiLoLeyó()
    {
        var agent = Acp(AgentKinds.OpenCode, "dos", "tres");
        Assert.False(agent.Driver.SendNowCuts);
        agent.SendNow(Ask(agent, "tres"));
        Assert.Equal(["dos"], Calls("_session/steering").Select(Said));
        Reply(agent, "_session/steering", new JsonObject { ["outcome"] = "injected" });
        Reply(agent, "_session/steering", new JsonObject { ["outcome"] = "injected" });
        Assert.Equal(["dos", "tres"], Calls("_session/steering").Select(Said));
        Assert.Equal(["uno", "dos:Sending", "tres:Sending"], Asks(agent));
        Ends(agent);
        Assert.Equal(["uno", "dos", "tres"], Asks(agent));
        Assert.Equal(["uno"], Prompts());
        Assert.Empty(Calls("session/cancel"));
    }

    [Fact]
    public void SiElTurnoDeOpenCodeTerminaJustoAlEnviarSaleEnElSiguiente()
    {
        var agent = Acp(AgentKinds.OpenCode, "dos", "tres");
        agent.SendNow(Ask(agent, "tres"));
        Ends(agent);
        Assert.Equal(["uno"], Prompts());
        Reply(agent, "_session/steering", new JsonObject { ["outcome"] = "promptRequired", ["reason"] = "noRunningTurn" });
        Assert.Equal(["uno", "dos+tres"], Prompts()); // los dos iban ya: juntos y en orden
        Chunk(agent);
        Assert.Equal(["uno", "dos:Read", "tres:Read"], Asks(agent));
    }

    [Fact]
    public void SiOpenCodeNoLoTomaSigueEsperando()
    {
        var agent = Acp(AgentKinds.OpenCode, "dos");
        agent.SendNow(Ask(agent, "dos"));
        Refuse(agent, "_session/steering", "Method not found");
        Assert.Equal(["uno", "dos:Waiting"], Asks(agent));
        Assert.DoesNotContain(agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Notice);
        Ends(agent);
        Assert.Equal(["uno", "dos"], Prompts());
    }

    [Theory]
    [InlineData(AgentKinds.Gemini)]
    [InlineData(AgentKinds.Copilot)]
    public void LosDemásCortanElTurnoYLoLeenEnseguida(string kind)
    {
        var agent = Acp(kind, "dos", "tres", "cuatro");
        Assert.True(agent.Driver.SendNowCuts);
        agent.SendNow(Ask(agent, "tres"));
        Assert.Single(Calls("session/cancel"));
        Assert.Equal(["uno"], Prompts()); // hasta que el turno termine
        Ends(agent, "cancelled");
        Assert.Equal(["uno", "dos+tres"], Prompts());
        Assert.Equal(["uno", "dos:Sending", "tres:Sending", "cuatro:Waiting"], Asks(agent));
        Chunk(agent);
        Ends(agent);
        Assert.Equal(["uno", "dos+tres", "cuatro"], Prompts());
        Assert.Single(Calls("session/cancel"));
    }

    [Fact]
    public void UnComandoDeBarraVaSoloYUnPedidoQueFallaQuedaSinLeer()
    {
        var agent = Acp(AgentKinds.Gemini, "/compress", "tres");
        agent.SendNow(Ask(agent, "tres"));
        Ends(agent, "cancelled");
        Assert.Equal(["uno", "/compress"], Prompts());
        Refuse(agent, "session/prompt", "no");
        Assert.Equal(["uno", "/compress", "tres"], Prompts());
        Assert.Equal(["uno", "/compress:Unread", "tres:Sending"], Asks(agent));
    }

    // ── La Terminal y el teléfono ───────────────────────────────────────────────────────────

    /// <summary>La Terminal con una sesión en un turno y «dos» en espera.</summary>
    void InPane(string kind, Action<TerminalPane, Window, TerminalPane.Tab> test) => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane { OpenTabsPath = Path.Combine(dir.Path, "pestanas.json") };
        pane.SetInk(Ink.For(true));
        var window = new Window { Width = 1000, Height = 700, Content = new Panel { Children = { pane } } };
        window.Show();
        try
        {
            var agent = kind == AgentKinds.Codex ? Codex() : Acp(kind);
            var tab = new TerminalPane.Tab(agent, "cuenta");
            pane.Add(tab);
            agent.Changed += changed => pane.OnChanged(tab, changed);
            pane.Select(tab);
            agent.Send("dos");
            Headless.Frame(window);
            test(pane, window, tab);
        }
        finally
        {
            pane.CloseAll();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    });

    static Border? Button(Window window, string name) =>
        window.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => AutomationProperties.GetName(b) == name);
    static void Press(Window window, string name)
    {
        Button(window, name)!.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Headless.Frame(window);
    }
    static bool Shows(Window window, string text) => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text);

    [Fact]
    public void SuBloqueDiceQueEsperaYLoEnvíaOLoQuita() => InPane(AgentKinds.Codex, (pane, window, tab) =>
    {
        Assert.True(Shows(window, L.T("En espera")));
        tab.Agent.Send("tres");
        Headless.Frame(window);
        Press(window, L.T("Enviar ahora (Ctrl+Intro)")); // el de «dos», el primero
        Assert.Equal(["dos"], Steers());
        Assert.True(Shows(window, L.T("Enviando…")));
        Press(window, L.T("Quitar el mensaje")); // ya solo lo tiene «tres»
        Assert.Equal(["uno", "dos:Sending"], Asks(tab.Agent));
        Assert.Null(Button(window, L.T("Quitar el mensaje")));
        Assert.False(Shows(window, L.T("En espera")));
    });

    [Fact]
    public void CtrlIntroEnvíaSinEsperarYConLaCajaVacíaLoQueEsperaba() => InPane(AgentKinds.Codex, (pane, window, tab) =>
    {
        void CtrlEnter()
        {
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Headless.Frame(window);
        }
        pane.FocusInput();
        Headless.Frame(window);
        CtrlEnter();
        Assert.Equal(["dos"], Steers());
        Reply(tab.Agent, "turn/steer", new JsonObject { ["turnId"] = "u-1" });

        window.KeyTextInput("tres");
        CtrlEnter();
        Assert.Equal(["dos", "tres"], Steers());
        Reply(tab.Agent, "turn/steer", new JsonObject { ["turnId"] = "u-1" });
        window.KeyTextInput("cuatro");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(["dos", "tres"], Steers()); // Intro solo, como siempre
        Assert.EndsWith("cuatro:Waiting", Asks(tab.Agent)[^1]);
    });

    [Fact]
    public void SiCortaLoQueHaceSePreguntaAntes() => InPane(AgentKinds.Gemini, (pane, window, tab) =>
    {
        Press(window, L.T("Enviar ahora (Ctrl+Intro)"));
        Assert.Empty(Calls("session/cancel"));
        Press(window, L.T("Esperar"));
        Assert.Empty(Calls("session/cancel"));
        Assert.Equal(["uno", "dos:Waiting"], Asks(tab.Agent));
        Press(window, L.T("Enviar ahora (Ctrl+Intro)"));
        Press(window, L.T("Cortar y enviar"));
        Assert.Single(Calls("session/cancel"));
    });

    static JsonNode? DeliveryOf(AgentBlock ask, TerminalAgent agent) => PhoneTalk.Of(agent.Transcript, true, DateTimeOffset.UnixEpoch, agent.Driver.SendNowCuts)["items"]!
        .AsArray().Single(i => (string?)i!["id"] == PhoneTalk.IdOf(ask))!["what"]!["delivery"];

    [Fact]
    public void ElTeléfonoLoSabeLoEnvíaYLoQuita() => InPane(AgentKinds.Gemini, (pane, _, tab) =>
    {
        string Order(AgentBlock ask, bool remove = false, bool cut = false) =>
            pane.FromPhone(new PhoneOrder(1, tab.Key, Waiting: new PhoneWaiting(PhoneTalk.IdOf(ask), remove, cut)));
        var (one, two) = (Ask(tab.Agent, "uno"), Ask(tab.Agent, "dos"));
        Assert.Null(DeliveryOf(one, tab.Agent));
        Assert.Equal("""{"state":"waiting","interrupts":true}""", DeliveryOf(two, tab.Agent)!.ToJsonString());

        Assert.Equal(PhoneReply.TooLate, Order(two)); // cortaría, y no lo sabía
        Assert.Empty(Calls("session/cancel"));
        Assert.Equal(PhoneReply.Done, Order(two, cut: true));
        Assert.Equal(PhoneReply.Done, Order(two)); // la repite porque no supo
        Assert.Single(Calls("session/cancel"));
        Assert.Equal("""{"state":"sending","interrupts":false}""", DeliveryOf(two, tab.Agent)!.ToJsonString());
        Assert.Equal(PhoneReply.TooLate, Order(two, remove: true));

        var three = tab.Agent.Send("tres")!;
        Assert.Equal(PhoneReply.Done, Order(three, remove: true));
        Assert.Equal(PhoneReply.Done, Order(three, remove: true)); // ya no estaba
        Assert.Equal(PhoneReply.TooLate, Order(three, cut: true));
        Assert.Equal(PhoneReply.TooLate, Order(one));
        Assert.Equal(["uno", "dos:Sending"], Asks(tab.Agent));
    });

    // ── Con lo que adjuntó un teléfono ──────────────────────────────────────────────────────

    const string Folder = "adjuntos-de-prueba";
    static readonly PhoneAttached Files = new([new AgentImage("image/png", "Zm90bw==") { Saved = Path.Combine(Folder, "0a.png") }], "[Imagen #1] acta.pdf", "<nota de acta.pdf>", ["Foto.png", "acta.pdf"]);

    static string Write(TerminalPane pane, TerminalPane.Tab tab, string text) =>
        pane.FromPhone(new PhoneOrder(1, tab.Key, "m-" + text, text), Files);

    static string Order(TerminalPane pane, TerminalPane.Tab tab, AgentBlock ask, bool remove = false) =>
        pane.FromPhone(new PhoneOrder(1, tab.Key, Waiting: new PhoneWaiting(PhoneTalk.IdOf(ask), remove, Cut: true)));

    [Fact]
    public void EnCodexLoAdjuntoVaConSuPedidoAlEnviarloYaYNoSaleSiSeQuita() => InPane(AgentKinds.Codex, (pane, _, tab) =>
    {
        Assert.Equal(PhoneReply.Done, Write(pane, tab, "tres"));
        Assert.Equal(PhoneReply.Done, Write(pane, tab, "cuatro"));
        var (three, four) = (tab.Agent.Transcript.Blocks.Single(b => b.Message == "m-tres"), tab.Agent.Transcript.Blocks.Single(b => b.Message == "m-cuatro"));
        Assert.Equal("waiting", (string?)DeliveryOf(three, tab.Agent)!["state"]);
        Assert.Equal(PhoneReply.Done, Order(pane, tab, four, remove: true));
        Assert.Equal(PhoneReply.Done, Order(pane, tab, three));
        Reply(tab.Agent, "turn/steer", new JsonObject { ["turnId"] = "u-1" }); // «dos», que esperaba antes

        var input = Calls("turn/steer")[^1]["params"]!["input"]!.AsArray();
        Assert.Equal(("localImage", Path.Combine(Folder, "0a.png")), ((string?)input[0]!["type"], (string?)input[0]!["path"]));
        Assert.Equal("tres\n[Imagen #1] acta.pdf<nota de acta.pdf>", (string?)input[1]!["text"]);
        Turn(tab.Agent, "completed", "u-1");
        Assert.DoesNotContain(_sent, l => l.ToJsonString().Contains("cuatro"));
    });

    [Theory]
    [InlineData(AgentKinds.OpenCode)] // se suma al turno
    [InlineData(AgentKinds.Gemini)] // se corta el turno
    public void PorAcpTambién(string kind) => InPane(kind, (pane, _, tab) =>
    {
        Assert.Equal(PhoneReply.Done, Write(pane, tab, "tres"));
        Assert.Equal(PhoneReply.Done, Write(pane, tab, "cuatro"));
        Assert.Equal(PhoneReply.Done, Order(pane, tab, tab.Agent.Transcript.Blocks.Single(b => b.Message == "m-cuatro"), remove: true));
        Assert.Equal(PhoneReply.Done, Order(pane, tab, tab.Agent.Transcript.Blocks.Single(b => b.Message == "m-tres")));
        if (kind == AgentKinds.OpenCode) Reply(tab.Agent, "_session/steering", new JsonObject { ["outcome"] = "injected" });
        else Ends(tab.Agent, "cancelled");

        var sent = Calls(kind == AgentKinds.OpenCode ? "_session/steering" : "session/prompt")[^1];
        // No dijo que ve imágenes: le llega dónde está.
        Assert.Contains("[Imagen #1]: " + Path.Combine(Folder, "0a.png"), Said(sent));
        Assert.StartsWith("tres\n[Imagen #1] acta.pdf<nota de acta.pdf>", Said(sent));
        Ends(tab.Agent);
        Assert.DoesNotContain(_sent, l => l.ToJsonString().Contains("cuatro"));
    });

    [Fact]
    public void UnClaudeCodeLoRecibeEnteroDesdeElPrincipio()
    {
        var agent = Claude();
        var ask = agent.Send("dos", Files.Images, Files.Note)!;
        var uuid = (string?)_sent[^1]["uuid"];
        Assert.Contains("Zm90bw==", _sent[^1].ToJsonString());
        Tell(agent, new JsonObject { ["type"] = "command_lifecycle", ["command_uuid"] = uuid, ["state"] = "queued" }.ToJsonString());
        Assert.True(agent.Withdraw(ask));
        Assert.Contains(uuid!, _sent[^1].ToJsonString()); // se quita el mismo mensaje, con todo lo suyo
    }

    /// <summary>Un archivo como los que deja claupet-link, con un nombre de ningún otro.</summary>
    static string Received(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".pdf");
        File.WriteAllText(path, "pdf");
        return path;
    }

    static string Received() => Received(DataFolder.In("telefonos", "adjuntos"));

    static AgentBlock WithFiles(AgentBlock ask, params string[] paths)
    {
        ask.Files = paths;
        return ask;
    }

    [Fact]
    public void QuitadoSinLeerSeBorranSusArchivosYSoloEsos() => InPane(AgentKinds.Codex, (pane, _, tab) =>
    {
        using var dir = new TempDir();
        var (one, two, other, outside, deeper) = (Received(), Received(), Received(), Received(dir.Path), Received(DataFolder.In("telefonos", "adjuntos", "otra")));
        void Write(string text, params string[] paths) => Assert.Equal(PhoneReply.Done, pane.FromPhone(new PhoneOrder(1, tab.Key, "m-" + text, text), Files with { Paths = paths }));
        Write("tres", one, two, outside, deeper, Path.Combine(DataFolder.In("telefonos", "adjuntos"), "ya-no-está.pdf"), DataFolder.In("telefonos", "adjuntos", "..", "..", Path.GetFileName(outside)));
        Write("cuatro", other);
        Assert.True(File.Exists(one));

        Assert.Equal(PhoneReply.Done, Order(pane, tab, Ask(tab.Agent, "tres\n" + Files.Marks), remove: true));
        Assert.Equal([false, false, true, true, true], new[] { one, two, other, outside, deeper }.Select(File.Exists));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // lo leyó antes de que llegara el pedido de quitarlo
    public void ConClaudeCodeSoloSeBorranCuandoDiceQueLoQuitó(bool cancelled)
    {
        var agent = Claude("dos");
        var file = Received();
        WithFiles(Ask(agent, "dos"), file);
        Assert.True(agent.Withdraw(Ask(agent, "dos")));
        Assert.True(File.Exists(file)); // todavía no lo dijo

        if (!cancelled) Cycle(agent, "dos", "started");
        Tell(agent, new JsonObject
        {
            ["type"] = "control_response",
            ["response"] = new JsonObject { ["subtype"] = "success", ["request_id"] = (string?)_sent[^1]["request_id"], ["response"] = new JsonObject { ["cancelled"] = cancelled } },
        }.ToJsonString());
        Assert.Equal(!cancelled, File.Exists(file));
        Assert.Equal(cancelled ? ["uno"] : ["uno", "dos:Read"], Asks(agent));
    }
}
