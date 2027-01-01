using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Una sesión que se detuvo sola: el límite de uso, una falla, la sesión del agente sin iniciar. Con las palabras del protocolo del teléfono.</summary>
public sealed class SesionDetenidaTests
{
    const long Resets = 1793470000;
    const string Init = """{"type":"system","subtype":"init","session_id":"s","model":"claude-haiku-5-5","permissionMode":"default"}""";
    const string Limit = """{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":1793470000,"rateLimitType":"five_hour"}}""";

    static string Result(string text, bool failed, string more = "") =>
        $$"""{"type":"result","subtype":"success","is_error":{{(failed ? "true" : "false")}},"duration_ms":10,"num_turns":1,"total_cost_usd":0,"result":"{{text}}"{{more}}}""";

    static string Local(string text, string error) =>
        $$"""{"type":"assistant","message":{"id":"m9","model":"<synthetic>","content":[{"type":"text","text":"{{text}}"}]},"error":"{{error}}"}""";

    static AgentTranscript Claude(params string[] lines)
    {
        var t = new AgentTranscript();
        t.Apply(Init);
        t.Ask("sigue");
        foreach (var line in lines) t.Apply(line);
        return t;
    }

    [Fact]
    public void ElLímiteDeClaudeCodeDiceCuándoPuedeSeguirYSeQuitaAlVolverATrabajar()
    {
        var t = Claude(Limit, Local("You've hit your limit", "rate_limit"), Result("You've hit your limit", failed: true));
        Assert.Equal(new PhoneStop("usage_limit", Resets), PhoneStop.Of(t));

        t.Ask(LimitResume.Prompt);
        Assert.Null(PhoneStop.Of(t));
        t.Apply(Result("Listo.", failed: false));
        Assert.Null(PhoneStop.Of(t));
    }

    [Fact]
    public void UnTurnoQueElAgenteEmpiezaSoloTambiénLoQuita()
    {
        var t = Claude(Result("API Error: Connection error.", failed: true));
        Assert.Equal("failed", PhoneStop.Of(t)?.Reason);
        t.Apply("""{"type":"assistant","message":{"id":"m1","model":"claude-haiku-5-5","content":[{"type":"text","text":"Ya terminó la tarea."}]}}""");
        Assert.Null(PhoneStop.Of(t));
        t.Apply(Result("Listo.", failed: false));
        Assert.Null(PhoneStop.Of(t));
    }

    [Fact]
    public void SinHoraDeReinicioNoSeInventaNinguna() =>
        Assert.Equal(new PhoneStop("usage_limit", null), PhoneStop.Of(Claude(Local("You've hit your limit", "rate_limit"), Result("You've hit your limit", failed: true))));

    [Theory]
    [InlineData("authentication_failed", "signed_out")]
    [InlineData("oauth_org_not_allowed", "signed_out")]
    [InlineData("server_error", "failed")]
    [InlineData("billing_error", "failed")]
    [InlineData("uno_nuevo", "failed")]
    public void LaFallaDeClaudeCodeSeSabePorSuCódigo(string error, string reason) =>
        Assert.Equal(new PhoneStop(reason, null), PhoneStop.Of(Claude(Local("Algo que escribe el agente", error), Result("Algo que escribe el agente", failed: true))));

    [Fact]
    public void LoQueDetieneLaPersonaNoEsQueSeDetuvoSola()
    {
        Assert.Null(PhoneStop.Of(Claude(Result("", failed: true, ""","terminal_reason":"aborted_tools" """))));

        var sent = new List<string>();
        var agent = new TerminalAgent(new AgentOptions(Path.GetTempPath()), a => a()) { Wire = sent.Add };
        agent.Received(Init);
        agent.Send("algo largo");
        agent.Interrupt();
        agent.Received(Result("", failed: true)); // una versión que no dice por qué terminó
        Assert.Null(PhoneStop.Of(agent.Transcript));
        agent.Send("otra cosa");
        agent.Received(Result("API Error", failed: true));
        Assert.Equal("failed", PhoneStop.Of(agent.Transcript)?.Reason);
    }

    [Fact]
    public void LoLeídoDeAntesNoEstáDetenido()
    {
        var t = Claude(Result("API Error", failed: true));
        t.EndReplay("s");
        Assert.Null(PhoneStop.Of(t));
    }

    [Theory]
    [InlineData("failed", "\"usageLimitExceeded\"", "usage_limit")]
    [InlineData("failed", "\"organizationSpendLimitExceeded\"", "usage_limit")]
    [InlineData("failed", "\"unauthorized\"", "signed_out")]
    [InlineData("failed", """{"httpConnectionFailed":{"httpStatusCode":401}}""", "signed_out")]
    [InlineData("failed", """{"responseStreamDisconnected":{"httpStatusCode":null}}""", "failed")]
    [InlineData("failed", "\"serverOverloaded\"", "failed")]
    [InlineData("failed", "\"other\"", "failed")]
    [InlineData("interrupted", null, null)]
    [InlineData("completed", null, null)]
    public void CodexLoDiceEnSuCierre(string status, string? info, string? reason)
    {
        var t = new AgentTranscript();
        t.Ask("sigue");
        var error = info is null ? "null" : $$"""{"message":"Algo","codexErrorInfo":{{info}}}""";
        t.CodexNotification("turn/completed", Json($$$"""{"turn":{"id":"1","status":"{{{status}}}","durationMs":5,"error":{{{error}}}}}"""), []);
        Assert.Equal(reason, PhoneStop.Of(t)?.Reason);
        Assert.Null(PhoneStop.Of(t)?.Until);
    }

    [Fact]
    public void CodexSinCódigoSeReconoceQueFaltaIniciarSesión()
    {
        var t = new AgentTranscript();
        t.Ask("sigue");
        t.CodexNotification("turn/completed", Json("""{"turn":{"id":"1","status":"failed","error":{"message":"workspace routing discovery unauthorized (401)","codexErrorInfo":"other"}}}"""), []);
        Assert.Equal("signed_out", PhoneStop.Of(t)?.Reason);
    }

    [Theory]
    [InlineData("end_turn", null)]
    [InlineData("cancelled", null)]
    [InlineData("refusal", "failed")]
    [InlineData("max_tokens", "failed")]
    public void LosDeAcpLoDicenConElFinalDelTurno(string stop, string? reason)
    {
        var (t, d) = Acp();
        d.Apply($$$"""{"jsonrpc":"2.0","id":3,"result":{"stopReason":"{{{stop}}}"}}""", []);
        Assert.False(t.Busy);
        Assert.Equal(reason, PhoneStop.Of(t)?.Reason);
    }

    [Theory]
    [InlineData("""{"code":-32000,"message":"Authentication required"}""", "signed_out")]
    [InlineData("""{"code":-32603,"message":"Internal error"}""", "failed")]
    [InlineData("""{"code":-32603,"message":"Usage limit reached for this account"}""", "usage_limit")]
    public void LosDeAcpTambiénPorSuError(string error, string reason)
    {
        var (t, d) = Acp();
        d.Apply($$"""{"jsonrpc":"2.0","id":3,"error":{{error}}}""", []);
        Assert.Equal(new PhoneStop(reason, null), PhoneStop.Of(t));
    }

    [Fact]
    public void AlTeléfonoLlegaConLaSesiónYSinNadaDeLoQueDijoElAgente() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(Path.GetTempPath()), a => a()) { Wire = _ => { } }, "cuenta");
        pane.Add(tab);
        tab.Agent.Changed += changed => pane.OnChanged(tab, changed);
        var bridge = new PhoneBridge((_, _, _, _) => { }, _ => { }, _ => { });
        pane.SessionsChanged += () => bridge.SetSessions(pane.PhoneSessions());
        JsonObject Seen() => bridge.State()["sessions"]![0]!.AsObject();

        tab.Agent.Received(Init);
        tab.Agent.Send("sigue");
        Assert.False(Seen().ContainsKey("stopped"));
        tab.Agent.Received(Limit);
        tab.Agent.Received(Result("secreto del agente: usage limit", failed: true));
        Assert.Equal("""{"reason":"usage_limit","until":1793470000}""", Seen()["stopped"]!.ToJsonString());
        Assert.DoesNotContain("secreto", bridge.State().ToJsonString());

        tab.Agent.Send("continúe");
        Assert.False(Seen().ContainsKey("stopped"));
        tab.Agent.Received(Result("API Error", failed: true));
        Assert.Equal("""{"reason":"failed"}""", Seen()["stopped"]!.ToJsonString());
    });

    /// <summary>Su proceso se cerró: escribirle desde el teléfono la retoma en la misma pestaña, con su conversación.</summary>
    [Fact]
    public void SiSuProcesoSeCerróEscribirleLaRetoma() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var id = Guid.NewGuid().ToString();
        var sent = new List<string>();
        var pane = new TerminalPane();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path, ConfigDir: dir.Path, Model: "opus"), a => a()) { Wire = sent.Add }, "cuenta");
        pane.Add(tab);
        tab.Agent.Received(Init.Replace("\"s\"", $"\"{id}\""));
        tab.Agent.SetModel("sonnet");
        tab.Agent.Send("sigue");
        tab.Agent.Closed(code: 1, problem: "");
        Assert.Equal(new PhoneStop("unknown", null), Assert.Single(pane.PhoneSessions()).Stopped);

        // Sin su conversación guardada no se puede: el teléfono lo sabe.
        PhoneOrder Write(string message) => new(1, tab.Key, Message: message, Text: "continúe");
        Assert.Equal(PhoneReply.Failed, pane.FromPhone(Write("m1")));

        var saved = ClaudeHistory.ProjectDir(dir.Path, dir.Path);
        Directory.CreateDirectory(saved);
        File.WriteAllText(Path.Combine(saved, id + ".jsonl"), "");
        Assert.Equal(PhoneReply.Done, pane.FromPhone(Write("m2")));
        Assert.Equal((id, "sonnet"), (tab.Agent.Options.Resume, tab.Agent.Options.Model));
        Assert.Equal((tab.Key, PhoneStatus.Working, null), (pane.PhoneSessions()[0].Key, pane.PhoneSessions()[0].Status, pane.PhoneSessions()[0].Stopped));
    });

    [Fact]
    public void ElProcesoQueSeCierraSinTurnoODetenidoPorLaPersonaNoSeDetuvoSolo()
    {
        TerminalAgent Agent() => new(new AgentOptions(Path.GetTempPath()), a => a()) { Wire = _ => { } };
        var quiet = Agent();
        quiet.Closed(code: 1, problem: "algo");
        Assert.Null(PhoneStop.Of(quiet.Transcript));

        var stopped = Agent();
        stopped.Send("sigue");
        stopped.Stop();
        stopped.Closed(code: -1, problem: "");
        Assert.Null(PhoneStop.Of(stopped.Transcript));

        var failed = Agent();
        failed.Send("sigue");
        failed.Closed(code: 1, problem: "secreto");
        Assert.Equal(new PhoneStop("failed", null), PhoneStop.Of(failed.Transcript));
    }

    static System.Text.Json.JsonElement Json(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;

    /// <summary>Gemini CLI con su sesión abierta y un turno en curso (su pedido, el 3).</summary>
    static (AgentTranscript, AcpDriver) Acp()
    {
        var t = new AgentTranscript();
        var d = new AcpDriver(AgentKinds.Gemini, t);
        _ = d.Opening(new AgentOptions(Path.GetTempPath(), Kind: AgentKinds.Gemini)).ToList();
        d.Apply("""{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":1}}""", []);
        d.Apply("""{"jsonrpc":"2.0","id":2,"result":{"sessionId":"s-1"}}""", []);
        t.Ask("hola");
        _ = d.Prompt("hola").ToList();
        return (t, d);
    }
}
