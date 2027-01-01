namespace Claupet.Tests;

/// <summary>Las sesiones que Claupet Console les cuenta a los teléfonos, y la que uno pide cerrar.</summary>
public sealed class PhoneSessionsTests
{
    static TerminalPane.Tab Tab() => new(new TerminalAgent(new AgentOptions(Path.GetTempPath()), a => a()), "cuenta");

    [Fact]
    public void SeVenLasDeAgentesYSeCierraLaQueSePide() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var window = new Avalonia.Controls.Window { Width = 520, Height = 800, Content = pane };
        window.Show();
        try
        {
            var (first, second) = (Tab(), Tab());
            pane.Add(first);
            pane.Add(second);
            Headless.Frame(window);
            Assert.Equal([first.Key, second.Key], pane.PhoneSessions().Select(s => s.Key));
            Assert.All(pane.PhoneSessions(), s => Assert.Equal((null, PhoneStatus.Ready), (s.Session, s.Status)));

            var told = 0;
            pane.SessionsChanged += () => told++;
            first.Agent.Transcript.Ask("algo largo");
            // Cualquier cambio de la conversación avisa: aquí, el de un comando de una extensión.
            pane.AskExtension = (_, _) => true;
            pane.ExtensionCommands = [new("boveda", "Cuántas claves hay")];
            Assert.True(pane.Command(first, "/boveda"));
            Assert.Equal([PhoneStatus.Working, PhoneStatus.Ready], pane.PhoneSessions().Select(s => s.Status));
            Assert.True(told > 0);

            var tabs = 0;
            pane.TabsChanged += () => tabs++;
            pane.CloseFromPhone(first.Key);
            Assert.Equal(second.Key, Assert.Single(pane.PhoneSessions()).Key);
            Assert.Equal(1, tabs);

            pane.CloseFromPhone(first.Key); // ya no estaba
            Assert.Equal(1, tabs);
            Assert.Single(pane.PhoneSessions());
        }
        finally { window.Close(); }
    });

    [Fact]
    public void DiceQuéAgenteDóndeYDesdeCuándo() => Headless.Run(() =>
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_790_000_000);
        var pane = new TerminalPane { Clock = () => now };
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(Path.GetTempPath(), Model: "opus", Effort: "high"), a => a()), "cuenta");
        pane.Add(tab);
        OpenSession Seen() => Assert.Single(pane.PhoneSessions());

        var first = Seen();
        Assert.Equal((AgentKinds.Claude, "Claude Code", Format.ModelChoice("opus"), L.T("alto")), (first.Agent, first.AgentName, first.Model, first.Effort));
        Assert.Equal(Path.GetFileName(Path.GetTempPath().TrimEnd('\\', '/')), first.Project);

        // La hora es la del cambio, no la de cada vez que se cuenta.
        now += TimeSpan.FromMinutes(1);
        Assert.Equal(first, Seen());
        tab.Agent.Transcript.Ask("algo largo");
        Assert.Equal((PhoneStatus.Working, now.ToUnixTimeSeconds()), (Seen().Status, Seen().Since));
        now += TimeSpan.FromMinutes(1);
        Assert.Equal(1_790_000_060, Seen().Since);
    });

    /// <summary>Terminó su turno con dos subagentes trabajando: el teléfono sabe cuántos quedan y, al terminar cada uno, al momento.</summary>
    [Fact]
    public void DiceCuántasTareasSiguenVivasYAvisaAlTerminarCadaUna() => Headless.Run(() =>
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_790_000_000);
        var pane = new TerminalPane { Clock = () => now };
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(Path.GetTempPath()), a => a()) { Wire = _ => { } }, "cuenta");
        pane.Add(tab);
        tab.Agent.Changed += changed => pane.OnChanged(tab, changed);
        // Como ConsoleWindow: con cada aviso, la lista.
        var told = new List<(string Status, int Tasks, long? Since)>();
        pane.SessionsChanged += () =>
        {
            var s = Assert.Single(pane.PhoneSessions());
            if (told.LastOrDefault() != (s.Status, s.Tasks, s.TasksSince)) told.Add((s.Status, s.Tasks, s.TasksSince));
        };
        void Task(string id, string subtype, string more = "") =>
            tab.Agent.Received($$"""{"type":"system","subtype":"{{subtype}}","task_id":"{{id}}","tool_use_id":"toolu_{{id}}"{{more}}}""");

        tab.Agent.Send("Revise los dos módulos");
        Task("a", "task_started");
        now += TimeSpan.FromSeconds(30);
        Task("b", "task_started");
        tab.Agent.Received("""{"type":"result","subtype":"success","is_error":false,"result":"Quedan trabajando."}""");
        Assert.Equal((PhoneStatus.Ready, 2, 1_790_000_000L), told[^1]);

        Task("a", "task_notification", ""","status":"completed" """);
        Assert.Equal((PhoneStatus.Ready, 1, 1_790_000_030L), told[^1]);
        Task("b", "task_notification", ""","status":"failed" """);
        Assert.Equal((PhoneStatus.Ready, 0, null), told[^1]);

        // Una cuyo aviso de fin nunca llega deja de contar sola.
        Task("c", "task_started");
        now += AgentTranscript.ForgetTasksAfter;
        pane.CheckIdle();
        Assert.Equal((PhoneStatus.Ready, 0, null), told[^1]);
    });

    [Fact]
    public void SoloSeCuentaLoQueSeDiceEnLaSesiónQueMiranLosTeléfonos() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var window = new Avalonia.Controls.Window { Width = 520, Height = 800, Content = pane };
        window.Show();
        try
        {
            var (seen, other) = (Tab(), Tab());
            pane.Add(seen);
            pane.Add(other);
            pane.AskExtension = (_, _) => true;
            pane.ExtensionCommands = [new("boveda", "Cuántas claves hay")];
            var told = new List<(string Key, int Items)>();
            pane.TalkChanged += (key, talk) => told.Add((key, talk["items"]!.AsArray().Count));

            pane.Watch([seen.Key, "ya-no-está"]);
            Assert.Equal([(seen.Key, 0)], told); // lo último, al momento

            Assert.True(pane.Command(seen, "/boveda"));
            Assert.True(pane.Command(seen, "/boveda"));
            Assert.True(pane.Command(other, "/boveda"));
            Headless.Until(() => told.Count > 1);
            Assert.Equal([(seen.Key, 0), (seen.Key, 2)], told); // los dos cambios, juntos

            pane.Watch([]);
            Assert.True(pane.Command(seen, "/boveda"));
            Thread.Sleep(TerminalPane.TalkEvery * 2);
            Headless.Frame(window);
            Assert.Equal(2, told.Count);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void LoQuePideUnTeléfonoSeHaceUnaVez() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var tab = Tab();
        pane.Add(tab);
        pane.AskExtension = (_, _) => true;
        pane.ExtensionCommands = [new("boveda", "Cuántas claves hay")];
        string Write(string message, string text) => pane.FromPhone(new PhoneOrder(1, tab.Key, message, text));
        List<string?> Written() => [.. tab.Agent.Transcript.Blocks.Where(b => b.Kind == AgentBlockKind.Ask).Select(b => b.Message)];

        Assert.Equal(PhoneReply.AlreadyClosed, pane.FromPhone(new PhoneOrder(1, "otra", "m", "Hola")));
        Assert.Equal(PhoneReply.Failed, Write("m-0", "Hola")); // el agente no está abierto
        Assert.Empty(Written());

        Assert.Equal(PhoneReply.Failed, Write("m-0", ""));

        Assert.Equal(PhoneReply.Done, Write("m-1", "/boveda"));
        Assert.Equal(PhoneReply.Done, Write("m-1", "/boveda"));
        Assert.Equal(["m-1"], Written());

        // Abre algo en esta ventana: se dice, y no se abre nada.
        Assert.Equal(PhoneReply.Done, Write("m-2", "/clear"));
        Assert.Equal(["m-1", "m-2"], Written());
        Assert.Equal(AgentBlockKind.Notice, tab.Agent.Transcript.Blocks[^1].Kind);
        Assert.Single(pane.PhoneSessions());

        // Con adjuntos, que nadie leería: no se hace, y el teléfono se queda con todo.
        var blocks = tab.Agent.Transcript.Blocks.Count;
        pane.AskExtension = (_, _) => throw new InvalidOperationException();
        foreach (var command in new[] { "/clear", "/new", "/resume", "/RESUME", "/boveda", "/boveda ayer" })
            Assert.Equal(PhoneReply.NotSupported, pane.FromPhone(new PhoneOrder(1, tab.Key, "m-3", command), new PhoneAttached([], "acta.pdf", null, ["acta.pdf"])));
        Assert.Equal(blocks, tab.Agent.Transcript.Blocks.Count);

        Assert.Equal(PhoneReply.Done, pane.FromPhone(new PhoneOrder(1, tab.Key))); // no hay turno que detener
    });
}
