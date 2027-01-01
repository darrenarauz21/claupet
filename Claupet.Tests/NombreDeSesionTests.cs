using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Border = Avalonia.Controls.Border;
using Dock = Avalonia.Controls.Dock;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;
using TextBox = Avalonia.Controls.TextBox;
using Panel = Avalonia.Controls.Panel;

namespace Claupet.Tests;

/// <summary>El nombre que se le pone a mano a una sesión: en la lista, en su agente, en el historial y al volver a abrirla.</summary>
public sealed class NombreDeSesionTests
{
    readonly List<JsonNode> _sent = [];

    TerminalAgent Agent(string kind = AgentKinds.Claude, string? folder = null) =>
        new(new AgentOptions(folder ?? Path.GetTempPath(), Kind: kind), a => a()) { Wire = line => _sent.Add(JsonNode.Parse(line)!) };

    static void Init(TerminalAgent agent, string session = "s-1") =>
        agent.Received(new JsonObject { ["type"] = "system", ["subtype"] = "init", ["session_id"] = session }.ToJsonString());

    static void Titled(TerminalAgent agent, string title) =>
        agent.Received(new JsonObject { ["type"] = "system", ["subtype"] = "session_title_changed", ["title"] = title }.ToJsonString());

    string?[] Told() => [.. _sent.Where(l => (string?)l["request"]?["subtype"] == "rename_session").Select(l => (string?)l["request"]!["title"])];

    [Fact]
    public void ClaudeCodeLoSabeApenasTieneSesiónYUnaSolaVez()
    {
        var agent = Agent();
        agent.Rename("  Arreglo\n del   login ");
        Assert.Equal("Arreglo del login", agent.Name);
        Assert.Empty(Told()); // todavía no hay sesión a la cual ponérselo
        Assert.True(agent.NameUntold);

        agent.Send("Arregle el login");
        Init(agent);
        Titled(agent, "Arreglo del login"); // su eco
        Init(agent);
        Assert.Equal(["Arreglo del login"], Told());
        Assert.Equal(("Arreglo del login", false), (agent.Name, agent.NameUntold));
    }

    [Fact]
    public void RenameDeClaudeCodeValeYElÚltimoGana()
    {
        var agent = Agent();
        agent.Send("Arregle el login");
        Init(agent);
        Titled(agent, "Desde la consola");
        Assert.Equal("Desde la consola", agent.Name);

        // Dos cambios seguidos: el eco del primero no pisa al segundo.
        agent.Rename("Uno");
        agent.Rename("Dos");
        Titled(agent, "Uno");
        Assert.Equal("Dos", agent.Name);
        Titled(agent, "Dos");
        Titled(agent, "Tres");
        Assert.Equal("Tres", agent.Name);
        Assert.Equal(["Uno", "Dos"], Told());
    }

    [Fact]
    public void VacíoVuelveAlAutomáticoTambiénEnClaudeCode()
    {
        var agent = Agent();
        agent.Send("Arregle el login");
        Init(agent);
        agent.Rename("Login");
        agent.Rename("   ");
        Assert.Null(agent.Name);
        // No acepta un nombre vacío: se le dice el primer pedido, y ese no cuenta como puesto a mano.
        Assert.Equal(["Login", "Arregle el login"], Told());
        Titled(agent, "Login");
        Titled(agent, "Arregle el login");
        Assert.Null(agent.Name);
    }

    [Fact]
    public void UnClaudeCodeViejoNoLoConoceYNoSeAvisa()
    {
        var agent = Agent();
        agent.Send("Hola");
        Init(agent);
        agent.Rename("Login");
        var id = (string?)_sent[^1]["request_id"];
        agent.Received(new JsonObject
        {
            ["type"] = "control_response",
            ["response"] = new JsonObject { ["subtype"] = "error", ["request_id"] = id, ["error"] = "Unsupported control request subtype" },
        }.ToJsonString());
        Assert.DoesNotContain(agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Notice);
        Assert.Equal("Login", agent.Name);
    }

    [Fact]
    public void CodexLoGuardaEnSuHiloCuandoYaTieneUnTurno()
    {
        var agent = Agent(AgentKinds.Codex);
        void Reply(string method, JsonObject result) =>
            agent.Received(new JsonObject { ["id"] = _sent.Last(l => (string?)l["method"] == method)["id"]!.DeepClone(), ["result"] = result }.ToJsonString());
        void Tell(string method, JsonObject p) => agent.Received(new JsonObject { ["method"] = method, ["params"] = p }.ToJsonString());
        foreach (var line in agent.Driver.Opening(agent.Options)) _sent.Add(JsonNode.Parse(line)!);
        Reply("initialize", []);
        Reply("model/list", new JsonObject { ["data"] = new JsonArray() });
        Reply("thread/start", new JsonObject { ["thread"] = new JsonObject { ["id"] = "t-1" } });
        agent.Rename("Pagos");
        Assert.DoesNotContain(_sent, l => (string?)l["method"] == "thread/name/set");

        agent.Send("Revise los pagos");
        Tell("turn/started", new JsonObject { ["threadId"] = "t-1", ["turn"] = new JsonObject { ["id"] = "u-1" } });
        var set = Assert.Single(_sent, l => (string?)l["method"] == "thread/name/set");
        Assert.Equal(("t-1", "Pagos"), ((string?)set["params"]!["threadId"], (string?)set["params"]!["name"]));
        Tell("thread/name/updated", new JsonObject { ["threadId"] = "t-1", ["threadName"] = "Pagos" });
        Tell("thread/name/updated", new JsonObject { ["threadId"] = "t-1", ["threadName"] = "Otro" });
        Assert.Equal("Otro", agent.Name);

        // Si no lo toma, la sesión sigue igual.
        agent.Rename("Más");
        agent.Received(new JsonObject { ["id"] = _sent[^1]["id"]!.DeepClone(), ["error"] = new JsonObject { ["message"] = "unknown method" } }.ToJsonString());
        Assert.DoesNotContain(agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Notice);
    }

    [Fact]
    public void LaConversaciónDeClaudeCodeTraeElNombre()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, Guid.NewGuid() + ".jsonl");
        const string Ask = """{"type":"user","message":{"role":"user","content":"Arregle el login"}}""";
        string Custom(string title) => new JsonObject { ["type"] = "custom-title", ["customTitle"] = title }.ToJsonString();
        string? Read(string? saved, bool untold, params string[] lines)
        {
            File.WriteAllLines(path, [Ask, .. lines]);
            var agent = Agent();
            ClaudeHistory.Replay(path, agent.Transcript);
            agent.RestoreName(saved, untold);
            return agent.Name;
        }

        Assert.Null(Read(null, false));
        Assert.Equal("Dos", Read("Uno", false, Custom("Uno"), Custom("Dos"))); // se cambió fuera de Claupet
        Assert.Equal("Tres", Read("Tres", true, Custom("Uno"))); // se cambió en pausa: Claude Code todavía no lo sabe
        Assert.Null(Read(null, true, Custom("Uno")));
        Assert.Equal("Uno", Read("Uno", false));
        Assert.Null(Read(null, false, Custom("Uno"), Custom("Arregle el login"))); // volvió al automático
    }

    [Fact]
    public void ElHistorialYLasOtrasSesionesLaVenConSuNombre()
    {
        var id = Guid.NewGuid().ToString();
        Assert.Null(SessionTitles.GivenTo(id));
        SessionTitles.Give(id, "Mi nombre");
        SessionTitles.Remember(id, "El del asistente");
        Assert.Equal(("Mi nombre", "El del asistente"), (SessionTitles.GivenTo(id), SessionTitles.Cached(id)));
        SessionTitles.Give(id, null);
        Assert.Null(SessionTitles.GivenTo(id));

        Assert.Null(SessionTitles.Given(" \n "));
        Assert.Equal("Arreglo 👩‍💻 gpj.exe", SessionTitles.Given("Arreglo\n👩‍💻\u0007 \u202egpj.exe")); // nada que no se vea ni que le dé vuelta a lo demás
        Assert.Equal(SessionTitles.LongestName, SessionTitles.Given(new string('a', 500))!.Length);
        Assert.Equal(SessionTitles.LongestName - 1, SessionTitles.Given(new string('a', SessionTitles.LongestName - 1) + "😀")!.Length);

        var transcript = new AgentTranscript();
        transcript.Ask("Arregle el login");
        Assert.Equal("Mi nombre", SessionShare.CardOf("aaaa1111bbbb2222", "Codex", new AgentOptions(Path.GetTempPath()), transcript, [], "Mi nombre").Title);
    }

    [Fact]
    public void LaBandejaMuestraElNombreYNoElTítuloDeClaudeCode()
    {
        using var account = new TempDir();
        var folder = Path.Combine(account.Path, "repo");
        var id = Guid.NewGuid().ToString();
        var project = Directory.CreateDirectory(ClaudeHistory.ProjectDir(account.Path, folder)).FullName;
        File.WriteAllLines(Path.Combine(project, id + ".jsonl"),
        [
            """{"type":"ai-title","aiTitle":"Saludo"}""", """{"type":"custom-title","customTitle":"Mi sesión"}""", """{"type":"ai-title","aiTitle":"Saludo"}""",
        ]);
        Directory.CreateDirectory(Path.Combine(account.Path, "sessions"));
        File.WriteAllText(Path.Combine(account.Path, "sessions", Environment.ProcessId + ".json"),
            new JsonObject { ["pid"] = Environment.ProcessId, ["sessionId"] = id, ["cwd"] = folder, ["status"] = "idle" }.ToJsonString());
        Assert.Equal("Mi sesión", Assert.Single(new SessionMonitor().Scan([new Account { ConfigDir = account.Path }])).DisplayTitle);
    }

    // ── La lista ────────────────────────────────────────────────────────────────────────────

    static TerminalPane.Tab Tab(TerminalAgent agent) => new(agent, "cuenta");

    static TextBox Box(Window window) => window.GetVisualDescendants().OfType<TextBox>().Single(b => b.IsEffectivelyVisible && b.MaxLength == SessionTitles.LongestName);

    static bool Naming(Window window) => window.GetVisualDescendants().OfType<TextBox>().Any(b => b.MaxLength == SessionTitles.LongestName);

    static void Key(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        Headless.Frame(window);
    }

    void InList(Action<TerminalPane, Window, TerminalPane.Tab, TerminalPane.Tab> test) => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane { OpenTabsPath = Path.Combine(dir.Path, "pestanas.json") };
        pane.SetInk(Ink.For(true));
        var body = new DockPanel();
        var list = new Border { Width = 260, Child = pane.List };
        DockPanel.SetDock(list, Dock.Left);
        body.Children.Add(list);
        body.Children.Add(pane);
        var window = new Window { Width = 1100, Height = 800, Content = new Panel { Children = { body } } };
        window.Show();
        try
        {
            var (first, second) = (Tab(Agent(folder: dir.Path)), Tab(Agent(folder: dir.Path)));
            foreach (var tab in new[] { first, second })
            {
                pane.Add(tab);
                tab.Agent.Changed += changed => pane.OnChanged(tab, changed);
            }
            first.Agent.Send("Arregle el login");
            Headless.Frame(window);
            test(pane, window, first, second);
        }
        finally
        {
            pane.CloseAll();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    });

    static string Title(TerminalPane pane, TerminalPane.Tab tab) => pane.PhoneSessions().Single(s => s.Key == tab.Key).Title;

    [Fact]
    public void SeEscribeEnSuFilaIntroGuardaYEscNo() => InList((pane, window, first, second) =>
    {
        pane.Select(first);
        Headless.Frame(window);
        Key(window, PhysicalKey.F2);
        var box = Box(window);
        Assert.True(box.IsFocused);
        Assert.Equal(("Arregle el login", "Arregle el login"), (box.Text, box.SelectedText));
        box.Text = "Login";

        // Una sesión que trabaja rehace la lista: lo que se escribe sigue ahí, con su foco.
        second.Agent.Send("Otra cosa");
        Headless.Frame(window);
        Assert.Same(box, Box(window));
        Assert.True(box.IsFocused);
        Assert.Equal("Login", box.Text);

        Key(window, PhysicalKey.Enter);
        Assert.False(Naming(window));
        Assert.Equal("Login", Title(pane, first));
        first.Agent.Send("Y ahora el registro"); // un pedido nuevo no lo cambia
        Assert.Equal("Login", Title(pane, first));

        Key(window, PhysicalKey.F2);
        Box(window).Text = "Otro";
        Key(window, PhysicalKey.Escape);
        Assert.False(Naming(window));
        Assert.Equal("Login", Title(pane, first));

        Key(window, PhysicalKey.F2);
        Box(window).Text = "";
        Key(window, PhysicalKey.Enter);
        Assert.Equal("Arregle el login", Title(pane, first));
        Assert.Null(first.Agent.Name);

        // Intro sin cambiar nada deja el automático.
        Key(window, PhysicalKey.F2);
        Key(window, PhysicalKey.Enter);
        Assert.Null(first.Agent.Name);
    });

    [Fact]
    public void ElClicDerechoTieneElMenúYTocarAfueraGuarda() => InList((pane, window, first, second) =>
    {
        pane.Select(second);
        Headless.Frame(window);
        var row = pane.List.GetVisualDescendants().OfType<Border>().First(b => b.ContextMenu is null && Avalonia.Automation.AutomationProperties.GetName(b) == "Arregle el login");
        row.RaiseEvent(new ContextRequestedEventArgs());
        Headless.Frame(window);
        var entry = window.GetVisualDescendants().OfType<Border>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == L.T("Cambiar el nombre · F2"));
        entry.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
        Headless.Frame(window);
        Box(window).Text = "Login";
        pane.FocusInput();
        Headless.Frame(window);
        Assert.False(Naming(window));
        Assert.Equal("Login", Title(pane, first)); // la de la fila, no la que se ve
    });

    [Fact]
    public void ConSoloÍconosSeEscribeEnUnaTarjeta() => InList((pane, window, first, _) =>
    {
        pane.Select(first);
        pane.IconsOnly = true;
        try
        {
            Headless.Frame(window);
            pane.FocusInput();
            Key(window, PhysicalKey.F2);
            var box = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Text == "Arregle el login");
            box.Text = "Login";
            Key(window, PhysicalKey.Enter);
            Assert.Equal("Login", Title(pane, first));
        }
        finally { pane.IconsOnly = false; }
    });

    [Fact]
    public void UnTeléfonoTambiénLoCambiaYElHistorialLoSabe() => InList((pane, _, first, _) =>
    {
        var session = Guid.NewGuid().ToString();
        Init(first.Agent, session);
        var told = 0;
        pane.SessionsChanged += () => told++;
        Assert.Equal(PhoneReply.Done, pane.FromPhone(new PhoneOrder(1, first.Key, Name: "Login")));
        Assert.True(told > 0);
        Assert.Equal(("Login", "Login"), (Title(pane, first), SessionTitles.GivenTo(session)));
        Titled(first.Agent, "Login");
        Titled(first.Agent, "Desde /rename");
        Assert.Equal(("Desde /rename", "Desde /rename"), (Title(pane, first), SessionTitles.GivenTo(session)));
        pane.FromPhone(new PhoneOrder(1, first.Key, Name: ""));
        Assert.Equal("Arregle el login", Title(pane, first));
        Assert.Null(SessionTitles.GivenTo(session));
        Assert.Equal(PhoneReply.AlreadyClosed, pane.FromPhone(new PhoneOrder(1, "otra", Name: "x")));
    });

    [Fact]
    public void ElNombreVuelveConLaPestaña() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var saved = Path.Combine(dir.Path, "pestanas.json");
        object Saved(string kind, string name) => new
        {
            Folder = dir.Path, Kind = kind, ConfigDir = (string?)null, Model = (string?)null, Effort = (string?)null,
            Mode = (string?)null, Session = (string?)null, Shell = (string?)null, Distro = (string?)null, Draft = "", Name = name,
        };
        File.WriteAllText(saved, JsonSerializer.Serialize(new { Tabs = new[] { Saved(AgentKinds.Claude, "Login"), Saved(AgentKinds.OpenCode, "Pagos") }, Current = 0 }));
        string?[] Names() => [.. JsonDocument.Parse(File.ReadAllText(saved)).RootElement.GetProperty("Tabs").EnumerateArray()
            .Select(t => t.TryGetProperty("Name", out var n) ? n.GetString() : null)];
        var pane = new TerminalPane { OpenTabsPath = saved };
        pane.SetInk(Ink.For(true));
        try
        {
            pane.RestoreOpen();
            Headless.Until(() => pane.PhoneSessions().Count == 2 && pane.PhoneSessions().All(s => s.Status == PhoneStatus.Paused));
            Assert.Equal(["Login", "Pagos"], pane.PhoneSessions().Select(s => s.Title));
            // En pausa también se cambia, y queda anotado sin cerrar la Console.
            Assert.Equal(PhoneReply.Done, pane.FromPhone(new PhoneOrder(1, pane.PhoneSessions()[1].Key, Name: "Cobros")));
            Assert.Equal(["Login", "Cobros"], Names());
        }
        finally
        {
            pane.CloseAll();
            Dispatcher.UIThread.RunJobs();
        }
    });
}
