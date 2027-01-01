using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Lo elegido con una sesión de Claude Code abierta (modelo, esfuerzo, permisos, especialista) queda anotado al momento y con ello se retoma.</summary>
[Collection("Especialistas")]
public sealed class LoElegidoQuedaTests : IDisposable
{
    const string Init = """{"type":"system","subtype":"init","session_id":"@S","model":"claude-opus-5-5","permissionMode":"default"}""";

    readonly TempDir _dir = new();
    readonly string _session = Guid.NewGuid().ToString();
    readonly (string Folder, Func<IReadOnlyList<Specialist>> Extensions) _before = (Specialists.Folder, Specialists.FromExtensions);

    public LoElegidoQuedaTests()
    {
        Specialists.Folder = _dir["especialistas"];
        Specialists.FromExtensions = () => [];
        Specialists.Save(new Specialist { Id = "aaaaaaaa1111", Name = "Revisor", Role = "Revisa", Model = "haiku", Effort = "low" });
        var conversations = ClaudeHistory.ProjectDir(_dir.Path, _dir.Path);
        Directory.CreateDirectory(conversations);
        File.WriteAllText(Path.Combine(conversations, _session + ".jsonl"), "");
    }

    public void Dispose()
    {
        (Specialists.Folder, Specialists.FromExtensions) = _before;
        _dir.Dispose();
    }

    string Saved => _dir["pestanas.json"];

    (TerminalPane Pane, TerminalPane.Tab Tab) Open(List<string>? sent = null, string own = "default")
    {
        var pane = new TerminalPane { OpenTabsPath = Saved };
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(_dir.Path, ConfigDir: _dir.Path, Model: "opus", Effort: "high"), a => a()) { Wire = line => sent?.Add(line) }, "cuenta");
        pane.Add(tab);
        tab.Agent.Received(Init.Replace("@S", _session).Replace("\"default\"", $"\"{own}\""));
        return (pane, tab);
    }

    static void Call(TerminalPane pane, string method, params object?[] args) =>
        typeof(TerminalPane).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, args);

    static string Ask(TerminalPane pane, TerminalPane.Tab tab, PhoneChange change)
    {
        var asked = pane.FromPhoneAsync(new PhoneOrder(1, tab.Key, Change: change));
        if (change.Mode is { } mode)
            tab.Agent.Received($$"""{"type":"system","subtype":"status","permissionMode":"{{mode}}"}""");
        Headless.Until(() => asked.IsCompleted);
        return asked.Result;
    }

    (string? Model, string? Effort, string? Mode, string? Role) Noted()
    {
        var tab = JsonNode.Parse(File.ReadAllText(Saved))!["Tabs"]![0]!;
        return ((string?)tab["Model"], (string?)tab["Effort"], (string?)tab["Mode"], (string?)tab["Role"]);
    }

    /// <summary>La Console se cortó y volvió a abrir, con la sesión en pausa.</summary>
    (TerminalPane Pane, TerminalPane.Tab Tab) Restart()
    {
        var pane = new TerminalPane { OpenTabsPath = Saved };
        pane.RestoreOpen();
        Headless.Until(() => pane.PhoneSessions().Count == 1);
        var tabs = (System.Collections.IList)typeof(TerminalPane).GetField("_tabs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pane)!;
        Headless.Until(() => !(bool)typeof(TerminalPane).GetField("_restoring", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pane)!);
        return (pane, (TerminalPane.Tab)tabs[0]!);
    }

    [Fact]
    public void LoElegidoEnElTeléfonoQuedaAunqueLaConsoleSeCorte() => Headless.Run(() =>
    {
        var (pane, tab) = Open();
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Model = "sonnet" }));
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Effort = "low" }));
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Mode = "plan" }));
        Assert.Equal(("sonnet", "low", "plan", null), Noted());
        var options = Restart().Tab.Agent.Options;
        Assert.Equal((_session, "sonnet", "low", "plan"), (options.Resume, options.Model, options.Effort, options.PermissionMode));
    });

    [Fact]
    public void LoElegidoEnElEquipoTambién() => Headless.Run(() =>
    {
        var (pane, tab) = Open();
        Call(pane, "ChooseMode", tab, "acceptEdits");
        Assert.Equal("acceptEdits", Noted().Mode);
        Call(pane, "ChooseModel", tab, "sonnet");
        Call(pane, "ChooseEffort", tab, "max");
        Assert.Equal(("sonnet", "max", "acceptEdits", null), Noted());
        Call(pane, "ChooseModel", tab, null); // el de la cuenta
        Assert.Null(Noted().Model);
    });

    [Fact]
    public void ElModeloEscritoConSuComandoTambién() => Headless.Run(() =>
    {
        var (pane, tab) = Open();
        tab.Agent.Changed += changed => pane.OnChanged(tab, changed);
        tab.Agent.Send("/model sonnet");
        tab.Agent.Received("""{"type":"result","subtype":"success","is_error":false,"duration_ms":1,"num_turns":1,"total_cost_usd":0,"result":""}""");
        Assert.Equal("sonnet", Noted().Model);
    });

    [Fact]
    public void ElEspecialistaVuelveConLoQueSeEligióDespuésDeÉl() => Headless.Run(() =>
    {
        var (pane, tab) = Open();
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Specialists = ["aaaaaaaa1111"] }));
        Assert.Equal(("haiku", "low", null, "aaaaaaaa1111"), Noted());
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Model = "sonnet" }));
        Assert.Equal(("sonnet", "aaaaaaaa1111"), (Noted().Model, Noted().Role));
    });

    [Fact]
    public void ConOtraCuentaSigueConLoElegido() => Headless.Run(() =>
    {
        var (pane, tab) = Open();
        using var other = new TempDir();
        tab.Agent.SetModel("sonnet");
        tab.Agent.SetEffort("low");
        Call(pane, "ChooseMode", tab, "plan");
        var next = pane.OptionsWith(tab, new Account { Label = "otra", ConfigDir = other.Path }, _session);
        Assert.Equal((other.Path, "sonnet", "low", "plan", _session), (next.ConfigDir, next.Model, next.Effort, next.PermissionMode, next.Resume));
    });

    /// <summary>Los que puso un teléfono van aparte: al reabrir vuelven solo si sigue vinculado, y desvincularlo después también los quita.</summary>
    [Fact]
    public void LosPermisosQueSubióUnTeléfonoVuelvenSoloSiSigueVinculado() => Headless.Run(() =>
    {
        var (pane, tab) = Open();
        Call(pane, "ChooseMode", tab, "plan");
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Mode = "auto", Confirmed = true }));
        Assert.Equal("plan", Noted().Mode); // si no se llega a saber, los de antes
        var saved = File.ReadAllText(Saved);

        // Lo quitaron con la Console cerrada.
        var (gone, was) = Restart();
        Assert.Equal("plan", was.Agent.Options.PermissionMode);
        gone.PhonesLeft(["t2"]);
        Assert.Equal(("plan", null), (was.Agent.Options.PermissionMode, was.PhoneModeWas));
        Assert.DoesNotContain("auto", File.ReadAllText(Saved));

        // Sigue vinculado: vuelven, también si la Console se corta otra vez, y al quitarlo se van.
        File.WriteAllText(Saved, saved);
        var (stays, again) = Restart();
        stays.PhonesLeft(["t1", "t2"]);
        Assert.Equal("auto", again.Agent.Options.PermissionMode);
        (stays, again) = Restart();
        stays.PhonesLeft(["t1"]);
        Assert.Equal("auto", again.Agent.Options.PermissionMode);
        stays.PhonesLeft([]);
        Assert.Equal("plan", again.Agent.Options.PermissionMode);
        Assert.DoesNotContain("auto", File.ReadAllText(Saved));
    });

    /// <summary>Lo que confirmó el proceso que se cerró no vale más que lo elegido después.</summary>
    [Fact]
    public void AlRetomarUnaQueSeCerróNoVuelvenLosPermisosDeUnTeléfonoYaDesvinculado() => Headless.Run(() =>
    {
        var (pane, tab) = Open();
        Call(pane, "ChooseMode", tab, "acceptEdits");
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Mode = "auto", Confirmed = true }));
        tab.Agent.Closed(code: 1, problem: "");
        pane.PhonesLeft(["t2"]);
        Assert.Equal(PhoneReply.Done, pane.FromPhone(new PhoneOrder(1, tab.Key, Message: "m1", Text: "continúe")));
        Assert.Equal((_session, "acceptEdits"), (tab.Agent.Options.Resume, tab.Agent.Options.PermissionMode));
    });

    [Fact]
    public void AlRetomarUnaQueSeCerróValeLoQueLaPersonaEligióDespués() => Headless.Run(() =>
    {
        foreach (var (choice, mode) in new[] { ("default", "default"), ("sesion", null) })
        {
            var (pane, tab) = Open();
            tab.Agent.Received("""{"type":"system","subtype":"status","permissionMode":"auto"}""");
            tab.Agent.Closed(code: 1, problem: "");
            Call(pane, "ChooseMode", tab, choice);
            Call(pane, "ChooseModel", tab, "sonnet");
            Call(pane, "ChooseEffort", tab, "low");
            Assert.Equal(PhoneReply.Done, pane.FromPhone(new PhoneOrder(1, tab.Key, Message: "m1", Text: "continúe")));
            Assert.Equal((_session, mode, "sonnet", "low"), (tab.Agent.Options.Resume, tab.Agent.Options.PermissionMode, tab.Agent.Options.Model, tab.Agent.Options.Effort));
        }
        // El especialista trae los suyos.
        var (other, role) = Open();
        role.Agent.Closed(code: 1, problem: "");
        Assert.Equal(PhoneReply.Done, Ask(other, role, new("t1") { Specialists = ["aaaaaaaa1111"] }));
        Assert.Equal(PhoneReply.Done, other.FromPhone(new PhoneOrder(1, role.Key, Message: "m1", Text: "continúe")));
        Assert.Equal(("haiku", "low", "aaaaaaaa1111"), (role.Agent.Options.Model, role.Agent.Options.Effort, role.Role?.Id));
    });

    /// <summary>
    /// Al salir del plan, Claude Code vuelve al modo que tenía al entrar: al desvincular el teléfono que lo puso, ese tiene
    /// que ser el de antes, haya entrado solo, lo haya elegido la persona o ya estuviera en plan.
    /// </summary>
    [Theory]
    [InlineData("acceptEdits", "agente", "acceptEdits")]
    [InlineData(null, "agente", "default")]
    [InlineData("acceptEdits", "persona", "acceptEdits")]
    [InlineData("acceptEdits", "teléfono", "acceptEdits")]
    [InlineData("plan", "agente", "default")]
    [InlineData("plan", "nadie", "default")]
    public void AlSalirDelPlanNoVuelvenLosPermisosDeUnTeléfonoYaDesvinculado(string? before, string planned, string after) => Headless.Run(() =>
    {
        const string plan = """{"type":"system","subtype":"status","permissionMode":"plan"}""";
        var sent = new List<string>();
        var (pane, tab) = Open(sent);
        if (before is not null) Call(pane, "ChooseMode", tab, before);
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Mode = "auto", Confirmed = true }));
        if (planned == "persona") Call(pane, "ChooseMode", tab, "plan");
        if (planned == "teléfono") Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Mode = "plan" }));
        if (planned is "persona" or "agente") tab.Agent.Received(plan);
        sent.Clear();

        pane.PhonesLeft(["t2"]);

        var modes = sent.Select(l => JsonNode.Parse(l)!["request"]).Where(r => (string?)r?["subtype"] == "set_permission_mode").Select(r => (string)r!["mode"]!);
        Assert.Equal([after, "plan"], modes);
        Assert.Equal(("plan", null), (tab.Agent.PermissionMode, tab.PhoneMode));
        sent.Clear();
        pane.PhonesLeft([]);
        Assert.Empty(sent);
    });

    /// <summary>Un modo de la configuración que no se puede pedir: en vez de dejar el del teléfono, pregunta todo.</summary>
    [Fact]
    public void SiElDeAntesNoSePuedePedirPreguntaTodo() => Headless.Run(() =>
    {
        var (pane, tab) = Open(own: "dontAsk");
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Mode = "auto", Confirmed = true }));
        pane.PhonesLeft([]);
        Assert.Equal("default", tab.Agent.PermissionMode);
    });

    [Fact]
    public void LoQueEligeDespuésLaPersonaEsSuyo() => Headless.Run(() =>
    {
        var (pane, tab) = Open();
        Assert.Equal(PhoneReply.Done, Ask(pane, tab, new("t1") { Mode = "auto", Confirmed = true }));
        Assert.Null(Noted().Mode); // antes seguía a la sesión
        Call(pane, "ChooseMode", tab, "auto");
        Assert.Equal("auto", Noted().Mode);
        var (again, back) = Restart();
        again.PhonesLeft([]);
        Assert.Equal("auto", back.Agent.Options.PermissionMode);
    });
}
