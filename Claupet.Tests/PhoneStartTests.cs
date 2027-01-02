using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Empezar una sesión desde el teléfono: lo que se le ofrece y lo que hace Claupet Console cuando la pide.</summary>
public sealed class PhoneStartTests
{
    static TerminalPane.Tab Tab(string folder) => new(new TerminalAgent(new AgentOptions(folder), a => a()), "cuenta");

    static void Git(string folder, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    static string Repo(TempDir dir)
    {
        var repo = Path.GetDirectoryName(dir.Write("tienda/a.txt", "a"))!;
        Git(repo, "init", "-q", "-b", "main");
        Git(repo, "add", ".");
        Git(repo, "-c", "user.email=p@p", "-c", "user.name=p", "commit", "-q", "-m", "inicio");
        Git(repo, "branch", "otra");
        return repo;
    }

    static string Text(JsonNode? node) => (string)node!;

    [Fact]
    public void SeOfreceLoDeLaPestañaNuevaSinDecirDóndeEstáNada()
    {
        var (one, two) = (Path.Combine("C:", "a", "tienda"), Path.Combine("C:", "b", "tienda"));
        var recents = new TerminalRecents { Kind = "agente:" + AgentKinds.Codex, Model = "opus", Effort = "high" };
        var start = TerminalPane.PhoneStartOf([AgentKinds.Claude, AgentKinds.Codex], recents, [(one, ["main"]), (two, [])], ["Hola"]);

        // El último que se usó, primero. Los otros agentes no eligen modelo al empezar.
        Assert.Equal([AgentKinds.Codex, AgentKinds.Claude], start["agents"]!.AsArray().Select(a => Text(a!["id"])));
        Assert.Null(start["agents"]![0]!["models"]);
        var claude = start["agents"]![1]!;
        Assert.Equal(("opus", "high"), (Text(claude["model"]), Text(claude["effort"])));
        Assert.Equal("", Text(claude["models"]![0]!["id"]));
        Assert.Contains(claude["efforts"]!.AsArray(), e => Text(e!["id"]) == "high" && Text(e["name"]) == L.T("alto"));

        Assert.Equal(["tienda (a)", "tienda (b)"], start["projects"]!.AsArray().Select(p => Text(p!["name"])));
        Assert.Equal([PhoneId.Of(one), PhoneId.Of(two)], start["projects"]!.AsArray().Select(p => Text(p!["id"])));
        Assert.Equal("main", Text(start["projects"]![0]!["branches"]![0]));
        Assert.DoesNotContain(System.Text.Json.JsonSerializer.Serialize(one).Trim('"'), start.ToJsonString());
        Assert.Equal("Hola", Text(start["recent"]![0]));
    }

    [Fact]
    public void AbreEnSuPropioWorktreeSinCambiarLaPestañaQueSeMira() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var repo = Repo(dir);
        var launched = new List<string>();
        var pane = new TerminalPane { PhoneAgents = () => [AgentKinds.Claude], Launch = agent => launched.Add(agent.Options.Folder) };
        var opening = new PhoneOpening(AgentKinds.Claude, PhoneId.Of(repo), "otra", null, "high");
        string Ask(string message, PhoneOpening with, string text = "Corrija el redondeo") => pane.FromPhone(new PhoneOrder(1, "", message, text, with));

        Assert.Equal(PhoneReply.AlreadyClosed, Ask("m-0", opening)); // no hay ninguna abierta
        var mine = Tab(repo);
        pane.Add(mine);

        pane.ReadPhoneStart();
        Headless.Until(() => pane.PhoneStart["projects"]!.AsArray().Count > 0);
        Assert.Equal(["main", "otra"], pane.PhoneStart["projects"]![0]!["branches"]!.AsArray().Select(Text).Order());

        foreach (var wrong in new[] { opening with { Agent = "otro" }, opening with { Project = "no" }, opening with { Branch = "no-está" }, opening with { Branch = "--force" }, opening with { Model = "--x" }, opening with { Effort = "todo" } })
            Assert.Equal(PhoneReply.Failed, Ask("m-1", wrong));
        Assert.Equal(PhoneReply.Failed, Ask("m-1", opening, ""));
        Assert.Single(pane.PhoneSessions());

        Assert.Equal(PhoneReply.Done, Ask("m-1", opening));
        Assert.Equal(PhoneReply.Done, Ask("m-1", opening)); // lo mandó otra vez
        Headless.Until(() => launched.Count > 0, 30);
        var opened = Assert.Single(pane.PhoneSessions(), s => s.OpenedBy == "m-1");
        Assert.Equal(2, pane.PhoneSessions().Count);
        Assert.Equal(("tienda", L.T("alto")), (opened.Project, opened.Effort));
        Assert.NotEqual(repo, Assert.Single(launched));
        Assert.True(SessionWorktrees.IsSession(launched[0]));
        Assert.Same(mine, pane.Current);
    });

    [Fact]
    public void DosProyectosConElMismoNombreNoSeJuntanEnElTeléfono() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane { PhoneAgents = () => [AgentKinds.Codex], Launch = _ => { } };
        foreach (var where in new[] { "uno", "dos" }) pane.Add(Tab(Path.GetDirectoryName(dir.Write($"{where}/tienda/a.txt", "a"))!));
        Assert.Equal(["tienda", "tienda"], pane.PhoneSessions().Select(s => s.Project)); // todavía no se leyeron

        pane.ReadPhoneStart();
        Headless.Until(() => pane.PhoneStart["projects"]!.AsArray().Count > 1);
        Assert.Equal(["tienda (uno)", "tienda (dos)"], pane.PhoneSessions().Select(s => s.Project));
    });

    [Fact]
    public void SinGitAbreEnLaCarpetaYLoEscritoNoSePierdeSiElAgenteNoArranca() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var folder = Path.GetDirectoryName(dir.Write("apuntes/a.txt", "a"))!;
        var pane = new TerminalPane { PhoneAgents = () => [AgentKinds.Codex], Launch = _ => { } };
        pane.Add(Tab(folder));
        var talks = new List<string>();
        pane.TalkChanged += (_, talk) => talks.Add(talk.ToJsonString());

        Assert.Equal(PhoneReply.Done, pane.FromPhone(new PhoneOrder(1, "", "m-1", "Ordene las notas", new PhoneOpening(AgentKinds.Codex, PhoneId.Of(folder)))));
        var opened = Assert.Single(pane.PhoneSessions(), s => s.OpenedBy == "m-1");
        Assert.Equal((AgentKinds.Codex, "apuntes", PhoneStatus.Ready), (opened.Agent, opened.Project, opened.Status));
        pane.Watch([opened.Key]);
        Assert.Contains("Ordene las notas", Assert.Single(talks));
        Assert.Contains("m-1", talks[0]);

        // Solo con un adjunto, sin nada escrito.
        var attached = new PhoneAttached([], "notas.pdf", "la nota", ["notas.pdf"]);
        Assert.Equal(PhoneReply.Done, pane.FromPhone(new PhoneOrder(2, "", "m-2", "", new PhoneOpening(AgentKinds.Codex, PhoneId.Of(folder))), attached));
        pane.Watch([Assert.Single(pane.PhoneSessions(), s => s.OpenedBy == "m-2").Key]);
        Assert.Contains("\"names\":[\"notas.pdf\"]", talks[1]);
        Assert.DoesNotContain("la nota", talks[1]);

        // Un comando no lee lo adjunto: no se abre.
        pane.ExtensionCommands = [new("boveda", "Cuántas claves hay")];
        foreach (var command in new[] { "/clear", "/boveda" })
            Assert.Equal(PhoneReply.NotSupported, pane.FromPhone(new PhoneOrder(3, "", "m-3", command, new PhoneOpening(AgentKinds.Codex, PhoneId.Of(folder))), attached));
        Assert.DoesNotContain(pane.PhoneSessions(), s => s.OpenedBy == "m-3");
    });
}
