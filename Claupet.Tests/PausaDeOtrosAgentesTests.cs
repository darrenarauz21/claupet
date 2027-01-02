using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>
/// La pausa de las sesiones quietas con Codex, Gemini CLI y OpenCode: solo si su conversación se puede retomar y no dejaron
/// nada corriendo, que se sabe por lo que avisan y por los procesos que abrieron. Al volver, lo de antes no se repite.
/// </summary>
public sealed class PausaDeOtrosAgentesTests
{
    sealed class Session : IDisposable
    {
        public readonly TempDir Dir = new();
        public readonly List<JsonNode> Sent = [];
        public readonly TerminalAgent Agent;
        public readonly TerminalPane.Tab Tab;
        public readonly TerminalPane Pane = new();

        public Session(string kind, bool asks = true, string capabilities = """{"loadSession":true,"_meta":{"opencode/child-session-updates":true}}""")
        {
            Agent = new TerminalAgent(new AgentOptions(Dir.Path, Kind: kind), a => a()) { Wire = line => Sent.Add(JsonNode.Parse(line)!) };
            Tab = new TerminalPane.Tab(Agent, "x");
            Agent.Changed += changed => Pane.OnChanged(Tab, changed);
            Pane.Add(Tab);
            Open();
            if (kind == AgentKinds.Codex)
            {
                Result("{}");
                Result("""{"data":[{"id":"g1"}]}""");
                Result("""{"thread":{"id":"s1"},"model":"g1"}""");
            }
            else
            {
                Result($$"""{"protocolVersion":1,"agentCapabilities":{{capabilities}}}""");
                Result("""{"sessionId":"s1"}""");
            }
            if (!asks) return;
            Agent.Send("arregla el login");
            if (kind == AgentKinds.Codex)
            {
                Result("""{"turn":{"id":"t1"}}""");
                Notify("turn/started", """{"threadId":"s1","turn":{"id":"t1"}}""");
            }
        }

        public void Open() => Sent.AddRange(Agent.Driver.Opening(Agent.Options).Select(l => JsonNode.Parse(l)!));
        public void Result(string result) => Agent.Received("{\"id\":" + Sent.Last(s => s["id"] is not null)["id"]!.ToJsonString() + ",\"result\":" + result + "}");
        public void Notify(string method, string p) => Agent.Received("{\"jsonrpc\":\"2.0\",\"method\":\"" + method + "\",\"params\":" + p + "}");
        public void Update(string update) => Notify("session/update", "{\"sessionId\":\"s1\",\"update\":" + update + "}");
        public void EndTurn()
        {
            if (Agent.Options.Kind == AgentKinds.Codex) Notify("turn/completed", """{"threadId":"s1","turn":{"id":"t1","status":"completed"}}""");
            else Result("""{"stopReason":"end_turn"}""");
        }

        /// <summary>Se pausaría ya, si hace rato que está quieta y no se ve.</summary>
        public bool Due => SessionHibernation.Due(Pane.IdleOf(Tab) with { Visible = false }, DateTimeOffset.Now.AddHours(1), TimeSpan.FromMinutes(30));
        public void Dispose() => Dir.Dispose();
    }

    [Theory]
    [InlineData(AgentKinds.Codex, true)]
    [InlineData(AgentKinds.Gemini, true)]
    [InlineData(AgentKinds.OpenCode, true)]
    [InlineData(AgentKinds.Copilot, false)] // no está comprobado que avise de sus subagentes
    public void SePausaConElTurnoTerminado(string kind, bool pauses) => Headless.Run(() =>
    {
        using var s = new Session(kind);
        Assert.False(s.Due);
        s.EndTurn();
        Assert.Equal(pauses, s.Due);
    });

    [Fact]
    public void SinPedidosOSinSaberRetomarNoSePausa() => Headless.Run(() =>
    {
        using var empty = new Session(AgentKinds.OpenCode, asks: false);
        Assert.False(empty.Due);
        using var old = new Session(AgentKinds.Gemini, capabilities: "{}");
        old.EndTurn();
        Assert.False(old.Due);
    });

    [Fact]
    public void UnSubagenteDeOpenCodeLaRetieneYSusPasosSeSiguenViendo() => Headless.Run(() =>
    {
        using var s = new Session(AgentKinds.OpenCode);
        Assert.True((bool?)s.Sent[0]["params"]!["clientCapabilities"]!["_meta"]!["opencode/child-session-updates"]);
        void Child(string more) => s.Notify("opencode/session/child_update", "{\"rootSessionId\":\"s1\",\"childSessionId\":\"c1\"," + more + "}");
        Child("""
            "type":"status","status":"created"
            """);
        Child("""
            "type":"status","status":"running"
            """);
        s.EndTurn();
        Assert.False(s.Due);
        Child("""
            "type":"update","update":{"sessionUpdate":"tool_call","toolCallId":"c1:1","kind":"execute","title":"npm test","rawInput":{"command":"npm test"}}
            """);
        Assert.Contains(s.Agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Step && b.Text == "npm test");
        Child("""
            "type":"status","status":"completed"
            """);
        Assert.True(s.Due);
    });

    [Fact]
    public void LoQueSeLanzaAparteSinAvisarCuándoTerminaLaRetiene() => Headless.Run(() =>
    {
        using var s = new Session(AgentKinds.Gemini, capabilities: """{"loadSession":true}""");
        s.Update("""{"sessionUpdate":"tool_call","toolCallId":"1","kind":"execute","title":"npm run dev","rawInput":{"command":"npm run dev","is_background":true}}""");
        Assert.NotNull(s.Agent.CommandsSince); // de un comando se mira su proceso
        Assert.False(s.Agent.Driver.LeftRunning);
        s.Update("""{"sessionUpdate":"tool_call","toolCallId":"2","kind":"think","title":"subagente","rawInput":{"run_in_background":true}}""");
        s.EndTurn();
        Assert.False(s.Due);
    });

    [Fact]
    public void LasTerminalesYLosSubagentesDeCodexLaRetienen() => Headless.Run(() =>
    {
        using var s = new Session(AgentKinds.Codex);
        s.Notify("item/started", """{"threadId":"s1","item":{"type":"commandExecution","id":"c1","command":"npm run dev","status":"inProgress"}}""");
        s.Notify("turn/started", """{"threadId":"otro","turn":{"id":"x"}}""");
        s.EndTurn();
        Assert.False(s.Due);
        s.Notify("item/completed", """{"threadId":"s1","item":{"type":"commandExecution","id":"c1","command":"npm run dev","status":"completed","exitCode":0}}""");
        Assert.False(s.Due); // queda el subagente
        s.Notify("turn/completed", """{"threadId":"otro","turn":{"id":"x","status":"completed"}}""");
        Assert.True(s.Due);
    });

    [Theory]
    [InlineData(AgentKinds.Codex)]
    [InlineData(AgentKinds.OpenCode)]
    public void AlVolverSigueLaMismaYNoRepiteLoDeAntes(string kind) => Headless.Run(() =>
    {
        using var s = new Session(kind);
        s.EndTurn();
        s.Agent.Ended = true; // su proceso se cerró
        s.Sent.Clear();
        s.Pane.Reopen(s.Tab);
        Assert.True(s.Agent.Running);
        s.Open();
        Assert.Equal(("s1", true), (s.Agent.Options.Resume, s.Agent.Options.ResumeOnly));
        if (kind == AgentKinds.Codex)
        {
            s.Result("{}");
            s.Result("""{"data":[{"id":"g1"}]}""");
            Assert.Equal("thread/resume", (string?)s.Sent[^1]["method"]);
            s.Result("""{"thread":{"id":"s1","turns":[{"items":[{"type":"userMessage","id":"u","content":[{"type":"text","text":"arregla el login"}]}]}]},"model":"g1"}""");
        }
        else
        {
            s.Result("""{"protocolVersion":1,"agentCapabilities":{"loadSession":true}}""");
            Assert.Equal("session/load", (string?)s.Sent[^1]["method"]);
            s.Update("""{"sessionUpdate":"user_message_chunk","content":{"type":"text","text":"arregla el login"}}""");
            s.Result("{}");
        }
        Assert.Single(s.Agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Ask);
        Assert.True(s.Agent.Driver.InSession);
        s.Agent.Send("sigue");
        Assert.Equal(2, s.Agent.Transcript.Blocks.Count(b => b.Kind == AgentBlockKind.Ask));
    });

    [Fact]
    public void ConLoDeAntesALaVistaPrefiereNoPedirQueLoRepita() => Headless.Run(() =>
    {
        using var s = new Session(AgentKinds.OpenCode, capabilities: """{"loadSession":true,"sessionCapabilities":{"resume":{}}}""");
        s.EndTurn();
        s.Agent.Ended = true;
        s.Pane.Reopen(s.Tab);
        s.Open();
        s.Result("""{"protocolVersion":1,"agentCapabilities":{"loadSession":true,"sessionCapabilities":{"resume":{}}}}""");
        Assert.Equal("session/resume", (string?)s.Sent[^1]["method"]);
    });

    [Fact]
    public void SoloCuentanLosProcesosAbiertosDesdeEntonces()
    {
        var before = DateTimeOffset.Now.AddSeconds(-2);
        using var child = Process.Start(new ProcessStartInfo(OperatingSystem.IsWindows() ? "ping" : "sleep", OperatingSystem.IsWindows() ? "-n 30 127.0.0.1" : "30")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            var me = Environment.ProcessId;
            Assert.Contains(me, ProcessTree.StillRunning([(me, before)]));
            Assert.Empty(ProcessTree.StillRunning([(me, DateTimeOffset.Now.AddMinutes(1))]));
            Assert.Empty(ProcessTree.StillRunning([(child.Id, before)])); // solo la consola de Windows
        }
        finally { child.Kill(); }
    }
}
