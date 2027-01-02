using System.Collections;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>
/// Al volver a abrir la Console, las pestañas de Codex, Gemini CLI, Copilot CLI y OpenCode siguen su misma conversación, con
/// el modelo, el esfuerzo y los permisos que tenían. Si no se puede, la pestaña lo dice y no abre otra por su cuenta.
/// </summary>
public sealed class RetomarOtrosAgentesTests : IDisposable
{
    readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    string Saved => _dir["pestanas.json"];

    JsonObject Noted(string kind, string? session, string draft = "", string? name = null) => new()
    {
        ["Folder"] = _dir.Path, ["Kind"] = kind, ["Model"] = "m2", ["Effort"] = "high", ["Mode"] = "plan", ["Session"] = session, ["Draft"] = draft, ["Name"] = name,
    };

    static List<TerminalPane.Tab> Tabs(TerminalPane pane) =>
        [.. ((IList)typeof(TerminalPane).GetField("_tabs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pane)!).Cast<TerminalPane.Tab>()];

    static void Call(TerminalPane pane, string method, params object?[] args) =>
        typeof(TerminalPane).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, args);

    TerminalPane Restore(params JsonObject[] tabs)
    {
        File.WriteAllText(Saved, new JsonObject { ["Tabs"] = new JsonArray([.. tabs]), ["Current"] = tabs.Length - 1 }.ToJsonString());
        return Restart();
    }

    TerminalPane Restart()
    {
        var pane = new TerminalPane { OpenTabsPath = Saved };
        pane.RestoreOpen();
        Headless.Until(() => Tabs(pane).Count > 0 && !(bool)typeof(TerminalPane).GetField("_restoring", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pane)!);
        return pane;
    }

    [Theory]
    [InlineData(AgentKinds.Codex)]
    [InlineData(AgentKinds.Gemini)]
    [InlineData(AgentKinds.Copilot)]
    [InlineData(AgentKinds.OpenCode)]
    public void VuelveEnPausaConSuConversaciónYLoQueTenía(string kind) => Headless.Run(() =>
    {
        var tab = Assert.Single(Tabs(Restore(Noted(kind, "s1", "sigo con esto"))));
        Assert.True(tab.Agent.Paused);
        Assert.Equal(("s1", "m2", "high", "plan"), (tab.Agent.Options.Resume, tab.Agent.Options.Model, tab.Agent.Options.Effort, tab.Agent.Options.PermissionMode));
        Assert.Equal("sigo con esto", tab.Draft);
    });

    // ── Con el agente contestando ─────────────────────────────────────────────────────────

    const string Init = """{"protocolVersion":1,"agentCapabilities":{"loadSession":true}}""";
    static string Result(int id, string result) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":" + result + "}";
    static string Error(int id, string message) => "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"error\":{\"code\":-32602,\"message\":\"" + message + "\"}}";
    static string Update(string update) => "{\"jsonrpc\":\"2.0\",\"method\":\"session/update\",\"params\":{\"sessionId\":\"s1\",\"update\":" + update + "}}";

    static string Options(string model, string efforts) =>
        $$"""{"configOptions":[{"id":"model","category":"model","type":"select","currentValue":"{{model}}","options":[{"value":"m1"},{"value":"m2"}]},{"id":"mode","category":"mode","type":"select","currentValue":"build","options":[{"value":"build"},{"value":"plan"}]}{{efforts}}]}""";
    const string Efforts = """,{"id":"effort","category":"thought_level","type":"select","currentValue":"default","options":[{"value":"default"},{"value":"high"}]}""";

    /// <summary>Una pestaña en pausa con la conversación «s1»; lo que se le escribe al agente queda en Sent.</summary>
    (TerminalPane Pane, TerminalPane.Tab Tab, List<JsonNode> Sent) Paused(string kind)
    {
        var sent = new List<JsonNode>();
        var pane = new TerminalPane { OpenTabsPath = Saved };
        var options = new AgentOptions(_dir.Path, null, "m2", "high", "plan", kind, "s1") { ResumeOnly = true };
        var tab = new TerminalPane.Tab(new TerminalAgent(options, a => a()) { Wire = line => sent.Add(JsonNode.Parse(line)!) }, "x");
        tab.Agent.Changed += changed => pane.OnChanged(tab, changed);
        pane.Add(tab);
        tab.Agent.Pause();
        return (pane, tab, sent);
    }

    static void Resume(TerminalPane pane, TerminalPane.Tab tab, List<JsonNode> sent)
    {
        pane.Reopen(tab);
        sent.AddRange(tab.Agent.Driver.Opening(tab.Agent.Options).Select(l => JsonNode.Parse(l)!));
    }

    static Avalonia.Controls.Grid Bar(TerminalPane pane) =>
        (Avalonia.Controls.Grid)typeof(TerminalPane).GetField("_ended", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pane)!;

    [Fact]
    public void AlRetomarPideLaMismaConversaciónYVuelveAPonerLoElegido() => Headless.Run(() =>
    {
        var (pane, tab, sent) = Paused(AgentKinds.OpenCode);
        Resume(pane, tab, sent);
        tab.Agent.Received(Result(1, Init));
        Assert.Equal(("session/load", "s1"), ((string?)sent[^1]["method"], (string?)sent[^1]["params"]!["sessionId"]));
        tab.Agent.Received(Update("""{"sessionUpdate":"user_message_chunk","content":{"type":"text","text":"arregla el login\n<@T>nota de Claupet</@T>"}}""".Replace("@T", Workspace.Tag)));
        // Los esfuerzos de m1 no traen «high»: aparece al pasar a m2.
        tab.Agent.Received(Result(2, Options("m1", "")));
        string[] Asked() => [.. sent.Where(s => (string?)s["method"] == "session/set_config_option").Select(s => $"{s["params"]!["configId"]}={s["params"]!["value"]}")];
        Assert.Equal(["model=m2", "mode=plan"], Asked());
        tab.Agent.Received(Result(3, Options("m2", Efforts)));
        Assert.Equal(["model=m2", "mode=plan", "effort=high"], Asked());
        Assert.True(tab.Agent.Running);
        Assert.Equal("arregla el login", tab.Agent.Transcript.Blocks[0].Text);
        Assert.DoesNotContain(sent, s => (string?)s["method"] == "session/new");
    });

    [Theory]
    [InlineData(AgentKinds.OpenCode)]
    [InlineData(AgentKinds.Codex)]
    public void SiNoSePuedeLoDiceConservaLoEscritoYNoAbreOtra(string kind) => Headless.Run(() =>
    {
        var (pane, tab, sent) = Paused(kind);
        var box = (Avalonia.Controls.TextBox)typeof(TerminalPane).GetField("_input", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pane)!;
        box.Text = "sigo con esto";
        void Fail(int from)
        {
            tab.Agent.Received(Result(from, kind == AgentKinds.Codex ? "{}" : Init));
            if (kind == AgentKinds.Codex) tab.Agent.Received(Result(++from, """{"data":[]}"""));
            tab.Agent.Received(Error(from + 1, "session not found"));
        }
        Resume(pane, tab, sent);
        Fail(1);
        Assert.True(tab.Agent.Paused);
        Assert.Contains("session not found", tab.Agent.ResumeProblem);
        Assert.Contains(tab.Agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Notice && b.Text.Contains("session not found"));
        Assert.DoesNotContain(sent, s => (string?)s["method"] is "session/new" or "thread/start");
        Assert.Equal("sigo con esto", box.Text);
        Assert.Equal(3, Bar(pane).Children.Count); // lo que pasó, «Abrir una nueva» y «Retomar la sesión»
        // La conversación sigue anotada: si fue algo pasajero, se retoma.
        Call(pane, "SaveOpen");
        Assert.Equal("s1", (string?)JsonNode.Parse(File.ReadAllText(Saved))!["Tabs"]![0]!["Session"]);

        sent.Clear();
        Resume(pane, tab, sent);
        Assert.Null(tab.Agent.ResumeProblem);
        Assert.Equal(2, Bar(pane).Children.Count);
        Assert.Equal("initialize", (string?)sent[0]["method"]);
    });

    [Fact]
    public void UnAgenteQueNoSabeRetomarLoDice() => Headless.Run(() =>
    {
        var (pane, tab, sent) = Paused(AgentKinds.Gemini);
        Resume(pane, tab, sent);
        tab.Agent.Received(Result(1, """{"protocolVersion":1,"agentCapabilities":{}}"""));
        Assert.Equal(L.T("{0} no sabe retomar conversaciones", "Gemini CLI"), tab.Agent.ResumeProblem);
        Assert.Single(sent);
    });

    [Fact]
    public void SiElAgenteSeCierraAntesDeAbrirLaVuelveALaPausa() => Headless.Run(() =>
    {
        var (pane, tab, sent) = Paused(AgentKinds.Copilot);
        Resume(pane, tab, sent);
        tab.Agent.Closed(1, "boom\nmás");
        Assert.True(tab.Agent.Paused);
        Assert.Equal("boom", tab.Agent.ResumeProblem);
    });

    [Fact]
    public void LoElegidoConLaSesiónAbiertaQuedaAnotadoYSinPedidosNoHayAQuéVolver() => Headless.Run(() =>
    {
        var pane = new TerminalPane { OpenTabsPath = Saved };
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(_dir.Path, Kind: AgentKinds.OpenCode), a => a()) { Wire = _ => { } }, "x");
        tab.Agent.Changed += changed => pane.OnChanged(tab, changed);
        pane.Add(tab);
        foreach (var _ in tab.Agent.Driver.Opening(tab.Agent.Options)) { }
        tab.Agent.Received(Result(1, Init));
        tab.Agent.Received(Result(2, Options("m1", Efforts).Insert(1, "\"sessionId\":\"s9\",")));
        JsonNode Seen() => JsonNode.Parse(File.ReadAllText(Saved))!["Tabs"]![0]!;
        Assert.Null((string?)Seen()["Session"]);

        tab.Agent.Send("arregla el login");
        Assert.Equal(("s9", "arregla el login"), ((string?)Seen()["Session"], (string?)Seen()["Title"]));
        Call(pane, "ChooseModel", tab, "m2");
        Call(pane, "ChooseMode", tab, "plan");
        Call(pane, "ChooseEffort", tab, "high");
        Assert.Equal(("m2", "plan", "high"), ((string?)Seen()["Model"], (string?)Seen()["Mode"], (string?)Seen()["Effort"]));
        // «/model» es un comando de Claude Code: en otro agente es un pedido más.
        tab.Agent.Send("/model sonnet");
        Assert.Equal("m2", tab.Agent.ChosenModel);
    });

    [Fact]
    public void LaMismaConversaciónNoVuelveEnDosPestañas() => Headless.Run(() =>
    {
        var tabs = Tabs(Restore(Noted(AgentKinds.Codex, "s1", "uno"), Noted(AgentKinds.Codex, "s2"), Noted(AgentKinds.Codex, "s1", "dos"), Noted(AgentKinds.Codex, null), Noted(AgentKinds.Codex, null)));
        Assert.Equal(["s1", "s2", null, null], tabs.Select(t => t.Agent.Options.Resume));
        Assert.Equal("uno\ndos", tabs[0].Draft);
    });
}
