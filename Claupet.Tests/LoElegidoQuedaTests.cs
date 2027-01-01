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

    (TerminalPane Pane, TerminalPane.Tab Tab) Open()
    {
        var pane = new TerminalPane { OpenTabsPath = Saved };
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(_dir.Path, ConfigDir: _dir.Path, Model: "opus", Effort: "high"), a => a()) { Wire = _ => { } }, "cuenta");
        pane.Add(tab);
        tab.Agent.Received(Init.Replace("@S", _session));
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
