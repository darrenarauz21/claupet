using System.Text.Json;

namespace Claupet.Tests;

/// <summary>
/// Los comandos de barra («/») de cada agente: se leen de la sesión (Claude Code en el init y en commands_changed; los
/// agentes de ACP en available_commands_update), se guardan por agente y la caja los ofrece al escribir «/».
/// </summary>
public sealed class AgentCommandsTests
{
    [Fact]
    public void LeeNombresYDescripcionesSinRepetir()
    {
        using var doc = JsonDocument.Parse("""
            ["clear", "/model", {"name":"compact","description":"Resume la conversación"}, {"name":"model","description":"Cambia de modelo"}, "", {"name":"oculto","isHidden":true}, {"name":"interno","userInvocable":false}]
            """);
        var list = AgentCommands.Parse(doc.RootElement);
        Assert.Equal(["clear", "model", "compact"], list.Select(c => c.Name));
        Assert.Equal("Cambia de modelo", list[1].Description);
        Assert.Equal("Resume la conversación", list[2].Description);
    }

    [Fact]
    public void LaSesionDeClaudeGuardaSusComandos()
    {
        var transcript = new AgentTranscript();
        var driver = new ClaudeDriver(transcript);
        driver.Apply("""{"type":"system","subtype":"init","session_id":"s-1","model":"claude-opus-5-5","slash_commands":["compact","model","proyecto:revisar"]}""", []);
        Assert.Equal(["compact", "model", "proyecto:revisar"], driver.Commands.Select(c => c.Name));
        Assert.Equal(["compact", "model", "proyecto:revisar"], AgentCommands.Known(AgentKinds.Claude).Select(c => c.Name));

        // A mitad de la sesión avisa que cambiaron: la lista nueva reemplaza la de antes, con lo que dice de cada uno.
        driver.Apply("""{"type":"system","subtype":"commands_changed","commands":[{"name":"nuevo","description":"Hace otra cosa"}]}""", []);
        Assert.Equal(["nuevo"], driver.Commands.Select(c => c.Name));
        Assert.Equal("Hace otra cosa", Assert.Single(driver.Commands).Description);
    }

    [Fact]
    public void UnAgenteAcpAnunciaSusComandos()
    {
        var transcript = new AgentTranscript();
        var driver = new AcpDriver(AgentKinds.Gemini, transcript);
        driver.Apply("""{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"s-1","update":{"sessionUpdate":"available_commands_update","availableCommands":[{"name":"context","description":"Show context window token usage"},{"name":"memory"}]}}}""", []);
        Assert.Equal(["context", "memory"], driver.Commands.Select(c => c.Name));
        Assert.Equal("Show context window token usage", driver.Commands[0].Description);
    }

    [Fact]
    public void GuardaYLeePorAgente()
    {
        var path = Path.Combine(Path.GetTempPath(), "claupet-pruebas", Guid.NewGuid().ToString("N"), "comandos-agentes.json");
        AgentCommands.Save(path, new Dictionary<string, IReadOnlyList<AgentCommand>>
        {
            [AgentKinds.Claude] = [new("compact")],
            [AgentKinds.Gemini] = [new("context", "Show context window token usage")],
        });
        var all = AgentCommands.Load(path)!;
        Assert.Equal(["compact"], all[AgentKinds.Claude].Select(c => c.Name));
        Assert.Null(all[AgentKinds.Claude][0].Description);
        Assert.Equal("Show context window token usage", Assert.Single(all[AgentKinds.Gemini]).Description);
    }

    [Fact]
    public void EnLaCajaLaBarraMuestraLosComandosYLoElige() => Headless.Run(() =>
    {
        AgentCommands.Learn(AgentKinds.Claude, [new("compact", "Resume la conversación"), new("model", "Cambia de modelo")]);
        var pane = new TerminalPane();
        // Angosta: la caja se acomoda apilada y no mide el texto con la letra del sistema (que en headless no está cargada).
        var window = new Avalonia.Controls.Window { Width = 520, Height = 800, Content = pane };
        window.Show();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(Path.GetTempPath()), a => a()), "cuenta");
        pane.Add(tab);
        Headless.Frame(window);
        var input = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(pane).OfType<Avalonia.Controls.TextBox>().First(t => t.AcceptsReturn);
        try
        {
            // «/comp» ofrece /compact (el del agente) y no /clear ni /model; Intro lo elige y deja el nombre con un espacio.
            input.Text = "/comp";
            input.CaretIndex = input.Text.Length;
            Headless.Frame(window);
            Assert.Contains("/compact", pane.MentionChoices);
            Assert.DoesNotContain("/clear", pane.MentionChoices);
            Assert.DoesNotContain("/model", pane.MentionChoices);
            input.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter, Source = input });
            Assert.Equal("/compact ", input.Text);
            Assert.Empty(pane.MentionChoices);

            // También están los de Claupet.
            input.Text = "/n";
            input.CaretIndex = input.Text.Length;
            Assert.Contains("/new", pane.MentionChoices);

            // Ya con argumentos, el nombre del comando terminó: la lista se cierra.
            input.Text = "/model son";
            input.CaretIndex = input.Text.Length;
            Assert.Empty(pane.MentionChoices);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void ElComandoDeUnaExtensionLoContestaEllaYNoElAgente() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var window = new Avalonia.Controls.Window { Width = 520, Height = 800, Content = pane };
        window.Show();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(Path.GetTempPath()), a => a()), "cuenta");
        pane.Add(tab);
        Headless.Frame(window);
        var input = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(pane).OfType<Avalonia.Controls.TextBox>().First(t => t.AcceptsReturn);
        try
        {
            var asked = new List<(string Id, string Text)>();
            pane.AskExtension = (id, text) => { asked.Add((id, text)); return true; };
            pane.ExtensionCommands = [new("boveda", "Cuántas claves hay")];
            input.Text = "/bov";
            input.CaretIndex = input.Text.Length;
            Assert.Contains("/boveda", pane.MentionChoices);

            tab.Agent.Transcript.Ask("algo largo"); // el agente trabaja: su turno sigue
            Assert.True(pane.Command(tab, "/boveda hoy"));
            Assert.Equal("/boveda hoy", Assert.Single(asked).Text);
            pane.ExtensionAnswered(asked[0].Id, "La Bóveda tiene 2 entradas.");
            Assert.Equal((AgentBlockKind.Notice, "La Bóveda tiene 2 entradas."), (tab.Agent.Transcript.Blocks[^1].Kind, tab.Agent.Transcript.Blocks[^1].Text));
            Assert.True(tab.Agent.Transcript.Busy);

            // El de nadie va al agente; y si la bandeja se cierra, no queda esperando.
            Assert.False(pane.Command(tab, "/compact"));
            Assert.True(pane.Command(tab, "/boveda"));
            pane.ExtensionsLost();
            Assert.Equal(AgentBlockKind.Notice, tab.Agent.Transcript.Blocks[^1].Kind);
            Assert.False(pane.Command(tab, "/boveda"));
        }
        finally { window.Close(); }
    });
}
