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
}
