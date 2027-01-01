using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Border = Avalonia.Controls.Border;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;
using Panel = Avalonia.Controls.Panel;

namespace Claupet.Tests;

/// <summary>Las preguntas que repiten el texto y las que llegan mal formadas, en el bloque, en la isla y en el teléfono.</summary>
public sealed class PreguntasDelAgenteTests
{
    static string Asks(string text, string options, string id = "") => $$"""{"id":"{{id}}","header":"","question":"{{text}}","options":[{{string.Join(",", options.Split('|').Select(o => $$"""{"label":"{{o}}"}"""))}}]}""";

    /// <summary>Dos iguales, y una que se llama como se le diría a la segunda.</summary>
    static readonly string Repeated = $"[{Asks("¿Cuál?", "Rojo|Azul", "a")},{Asks("¿Cuál?", "Pera|Uva", "b")},{Asks("¿Cuál? (2)", "Sol|Luna", "c")}]";

    readonly List<JsonNode> _sent = [];

    TerminalAgent Codex()
    {
        var agent = new TerminalAgent(new AgentOptions(Path.GetTempPath(), Kind: AgentKinds.Codex), a => a()) { Wire = line => _sent.Add(JsonNode.Parse(line)!) };
        agent.Received($$$"""{"method":"item/tool/requestUserInput","id":7,"params":{"threadId":"t","turnId":"u","itemId":"i","questions":{{{Repeated}}}}}""");
        return agent;
    }

    static AgentBlock Question(TerminalAgent agent) => agent.Transcript.Blocks.Single(b => b.Kind == AgentBlockKind.Permission);

    /// <summary>Lo que recibe Codex, que reconoce cada pregunta por su id.</summary>
    string Answered() => string.Join(" ", _sent.Last(l => (int?)l["id"] == 7)["result"]!["answers"]!.AsObject().Select(a => $"{a.Key}={a.Value!["answers"]![0]}"));

    [Fact]
    public void EnElBloqueCadaRespuestaVuelveASuPregunta() => Headless.Run(() =>
    {
        var agent = Codex();
        var pane = new TerminalPane();
        pane.SetInk(Ink.For(true));
        var tab = new TerminalPane.Tab(agent, "cuenta");
        pane.Add(tab);
        pane.Select(tab);
        var window = new Window { Width = 1000, Height = 900, Content = new Panel { Children = { pane } } };
        window.Show();
        try
        {
            Headless.Frame(window);
            void Press(string name)
            {
                window.GetVisualDescendants().OfType<Border>().First(b => AutomationProperties.GetName(b) == name)
                    .RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Headless.Frame(window);
            }
            foreach (var option in new[] { "Azul", "Pera", "Luna" })
            {
                Assert.Null(Question(agent).Answer);
                Press(option);
                Press(L.T("Responder"));
            }
            Assert.Equal("a=Azul b=Pera c=Luna", Answered());
            pane.OnChanged(tab, [Question(agent)]);
            Headless.Frame(window);
            var shown = window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text).ToList();
            Assert.All(new[] { "→ Azul", "→ Pera", "→ Luna" }, answer => Assert.Contains(answer, shown));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    });

    [Fact]
    public void DesdeLaIslaTambién()
    {
        var agent = Codex();
        var request = Approvals.Parse(AgentProtocol.IslandRequest(Question(agent), "s", "/repo"))!;
        Assert.Equal(3, request.Questions!.Select(q => q.Key).Distinct().Count());
        var picks = request.Questions!.Zip(["Azul", "Pera", "Luna"]).ToDictionary(q => q.First.Key, q => (IReadOnlyList<string>)[q.Second]);
        foreach (var line in agent.Driver.FromIsland(Question(agent), Approvals.Answer(request, picks))!.Value.Lines) _sent.Add(JsonNode.Parse(line)!);
        Assert.Equal("a=Azul b=Pera c=Luna", Answered());
    }

    [Fact]
    public void YDesdeElTeléfonoPorSuLugar()
    {
        var agent = Codex();
        var request = Approvals.Parse(AgentProtocol.IslandRequest(Question(agent), "s", "/repo"))!;
        using var picked = JsonDocument.Parse("""[{"options":[1]},{"options":[0]},{"options":[],"other":"Nube"}]""");
        agent.Answer(Question(agent), PhoneQuestions.Picks(PhoneQuestions.Answerable(request)!, picked.RootElement)!);
        Assert.Equal("a=Azul b=Pera c=Nube", Answered());
    }

    [Fact]
    public void AClaudeCodeLeLleganTodasLasRespuestas()
    {
        // Las recibe por el texto de la pregunta. Él mismo no deja preguntar dos veces lo mismo; si llegara, no se pierde ninguna.
        var transcript = new AgentTranscript();
        transcript.Apply($$$"""{"type":"control_request","request_id":"r","request":{"subtype":"can_use_tool","tool_name":"AskUserQuestion","input":{"questions":{{{Repeated}}}},"tool_use_id":"tu"}}""");
        var block = transcript.Blocks[^1];
        var picks = block.Questions!.Zip(["Azul", "Pera", "Luna"]).ToDictionary(q => q.First.Key, q => (IReadOnlyList<string>)[q.Second]);
        var answers = JsonNode.Parse(AgentProtocol.Answer(block, picks))!["response"]!["response"]!["updatedInput"]!["answers"]!.AsObject();
        Assert.Equal("Azul", (string?)answers["¿Cuál?"]);
        Assert.Equal("Luna", (string?)answers["¿Cuál? (2)"]);
        Assert.Equal(["Azul", "Pera", "Luna"], answers.Select(a => (string?)a.Value));
    }

    [Theory]
    [InlineData("""["¿Seguimos?"]""")]
    [InlineData("[null]")]
    [InlineData("[[]]")]
    [InlineData("""[{"question":"¿Seguimos?","options":["Sí","No"]}]""")]
    [InlineData("""[{"question":"¿Seguimos?","options":[{"label":"Sí"},{"label":"No"}]},7]""")]
    [InlineData("""[{"question":7,"options":{}}]""")]
    public void UnaListaMalFormadaNoRompeNadaYNoSeContestaAMedias(string questions)
    {
        var input = $$"""{"questions":{{questions}}}""";
        var request = Approvals.Parse($$"""{"hook_event_name":"PermissionRequest","session_id":"s","tool_name":"AskUserQuestion","tool_input":{{input}}}""")!;
        Assert.Null(request.Questions);
        Assert.True(PhoneQuestions.Is(request));
        Assert.True((bool?)PhoneQuestions.Of(request)["cut"]);

        var transcript = new AgentTranscript();
        transcript.Apply($$$"""{"type":"control_request","request_id":"r","request":{"subtype":"can_use_tool","tool_name":"AskUserQuestion","input":{{{input}}},"tool_use_id":"tu"}}""");
        Assert.Equal(("r", null), (transcript.Blocks[^1].RequestId, transcript.Blocks[^1].Questions)); // sigue ahí, para rechazarla

        var agent = new TerminalAgent(new AgentOptions(Path.GetTempPath(), Kind: AgentKinds.Codex), a => a()) { Wire = _ => { } };
        agent.Received($$$"""{"method":"item/tool/requestUserInput","id":7,"params":{"itemId":"i","questions":{{{questions}}}}}""");
        Assert.Null(Question(agent).Questions);
    }
}
