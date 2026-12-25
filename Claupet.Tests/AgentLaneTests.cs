using System.Reflection;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Lo que hace un subagente (Task o Agent) va a su carril, debajo del paso que lo delegó: antes se mezclaba con la
/// respuesta de la sesión, le cerraba lo que estaba escribiendo y le cambiaba el modelo y el contexto.
/// </summary>
public sealed class AgentLaneTests
{
    static AgentTranscript Delegated()
    {
        var t = new AgentTranscript();
        t.Apply("""{"type":"system","subtype":"init","cwd":"C:\\proyecto","session_id":"s-1","model":"claude-opus-5-5","permissionMode":"default"}""");
        t.Ask("revisa el proyecto");
        t.Apply("""{"type":"assistant","message":{"id":"m1","model":"claude-opus-5-5","usage":{"input_tokens":5000},"content":[{"type":"tool_use","id":"task-1","name":"Agent","input":{"description":"Buscar los tests","prompt":"..."}}]}}""");
        return t;
    }

    [Fact]
    public void LoDelSubagenteVaASuCarril()
    {
        var t = Delegated();
        t.Apply("""{"type":"assistant","parent_tool_use_id":"task-1","message":{"id":"sub-1","model":"claude-haiku-5-5","usage":{"input_tokens":90000},"content":[{"type":"text","text":"Busco."},{"type":"tool_use","id":"g-1","name":"Grep","input":{"pattern":"Fact"}}]}}""");
        t.Apply("""{"type":"user","parent_tool_use_id":"task-1","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"g-1","content":"12 archivos"}]}}""");

        var lane = t.Lane("task-1").ToList();
        Assert.Equal([AgentBlockKind.Say, AgentBlockKind.Step], lane.Select(b => b.Kind));
        Assert.Equal(StepState.Done, lane[1].State);
        Assert.Equal("Fact", lane[1].Text);
        // La conversación principal solo tiene lo pedido y el paso que delegó.
        Assert.Equal([AgentBlockKind.Ask, AgentBlockKind.Step], t.Blocks.Where(b => b.Parent is null).Select(b => b.Kind));
        Assert.Same(t.StepById("task-1"), t.Blocks[1]);
        // El modelo y el contexto siguen siendo los de la sesión.
        Assert.Equal("claude-opus-5-5", t.Model);
        Assert.Equal(5000, t.ContextUsed);
    }

    [Fact]
    public void ElSubagenteNoCortaLoQueEscribeLaSesion()
    {
        var t = Delegated();
        // La sesión escribe mientras el subagente trabaja (los dos transmiten a la vez).
        t.Apply("""{"type":"stream_event","event":{"type":"message_start","message":{"id":"m2"}}}""");
        t.Apply("""{"type":"stream_event","event":{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}}""");
        t.Apply("""{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Mientras tanto "}}}""");
        t.Apply("""{"type":"stream_event","parent_tool_use_id":"task-1","event":{"type":"message_start","message":{"id":"sub-2"}}}""");
        t.Apply("""{"type":"stream_event","parent_tool_use_id":"task-1","event":{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}}""");
        t.Apply("""{"type":"stream_event","parent_tool_use_id":"task-1","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"leo los tests"}}}""");
        t.Apply("""{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"sigo yo."}}}""");

        var main = t.Blocks.Last(b => b.Kind == AgentBlockKind.Say && b.Parent is null);
        var sub = Assert.Single(t.Lane("task-1"));
        Assert.True(main.Open);
        Assert.Equal("Mientras tanto sigo yo.", main.Text);
        Assert.Equal("leo los tests", sub.Text);
        Assert.Equal("sub-2:0", sub.Id);

        // Al terminar el turno se cierra todo, también lo del subagente.
        t.Apply("""{"type":"result","subtype":"success","is_error":false,"duration_ms":10,"num_turns":2,"total_cost_usd":0.01}""");
        Assert.False(main.Open);
        Assert.False(sub.Open);
    }

    [Fact]
    public void UnSubagenteConMuchosPasosNoDejaVaciaLaSesion() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta");
        var t = tab.Agent.Transcript;
        t.Ask("revisa el proyecto");
        t.Apply("""{"type":"assistant","message":{"id":"m1","content":[{"type":"tool_use","id":"task-1","name":"Agent","input":{"description":"Buscar los tests"}}]}}""");
        void SubStep(int i) => t.Apply($$$"""{"type":"assistant","parent_tool_use_id":"task-1","message":{"id":"sub-{{{i}}}","content":[{"type":"tool_use","id":"g-{{{i}}}","name":"Grep","input":{"pattern":"p{{{i}}}"}}]}}""");
        // Más pasos del subagente que los bloques que se dibujan de una vez (antes contaban y dejaban fuera al paso padre).
        for (var i = 0; i < 200; i++) SubStep(i);
        var pane = new TerminalPane();
        var window = new Window { Width = 1200, Height = 800, Content = pane };
        window.Show();
        pane.Add(tab);
        Headless.Frame(window);
        string[] Shown() => [.. window.GetVisualDescendants().OfType<TextBlock>().Where(b => b.IsEffectivelyVisible).Select(b => b.Text ?? "")];
        try
        {
            Assert.Contains("revisa el proyecto", Shown());
            Assert.Contains("Buscar los tests", Shown());
            // Sin bloques sueltos de antes, no hay «Ver los N bloques anteriores» (el «Ver los N pasos» del carril sí).
            var earlier = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(L.T("Ver los {0} bloques anteriores", 999)).Replace("999", @"\d+") + "$");
            Assert.DoesNotContain(Shown(), x => earlier.IsMatch(x));

            // Siguen llegando pasos con la sesión al final: recortar los de arriba tampoco saca al paso padre.
            for (var i = 200; i < 320; i++)
            {
                var changed = t.Apply($$$"""{"type":"assistant","parent_tool_use_id":"task-1","message":{"id":"sub-{{{i}}}","content":[{"type":"tool_use","id":"g-{{{i}}}","name":"Grep","input":{"pattern":"p{{{i}}}"}}]}}""");
                typeof(TerminalPane).GetMethod("OnChanged", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, [tab, changed]);
            }
            Headless.Frame(window);
            Assert.Contains("revisa el proyecto", Shown());
            Assert.Contains("Buscar los tests", Shown());
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    [Fact]
    public void LaVentanaCuentaSoloLosBloquesSueltos()
    {
        var t = Delegated();
        for (var i = 0; i < 10; i++)
            t.Apply($$$"""{"type":"assistant","parent_tool_use_id":"task-1","message":{"id":"sub-{{{i}}}","content":[{"type":"tool_use","id":"g-{{{i}}}","name":"Grep","input":{"pattern":"p{{{i}}}"}}]}}""");
        // Sueltos: lo pedido (0) y el paso que delegó (1); los 10 del subagente van después y no cuentan.
        Assert.Equal(0, TerminalPane.StartFor(t.Blocks, 2));
        Assert.Equal(1, TerminalPane.StartFor(t.Blocks, 1));
        Assert.Equal(0, TerminalPane.StartFor(t.Blocks, 150)); // menos que la ventana: desde el principio
        Assert.Equal(0, TerminalPane.StartFor(t.Blocks, 1, end: 1)); // hacia atrás desde el paso: lo pedido
    }

    [Fact]
    public void LaTerminalMuestraElCarrilDebajoDelPasoQueDelego() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta");
        var t = tab.Agent.Transcript;
        t.Ask("revisa el proyecto");
        t.Apply("""{"type":"assistant","message":{"id":"m1","content":[{"type":"tool_use","id":"task-1","name":"Agent","input":{"description":"Buscar los tests"}}]}}""");
        t.Apply("""{"type":"assistant","parent_tool_use_id":"task-1","message":{"id":"sub-1","content":[{"type":"text","text":"Texto del subagente"},{"type":"tool_use","id":"g-1","name":"Grep","input":{"pattern":"Fact"}}]}}""");
        var pane = new TerminalPane();
        var window = new Window { Width = 1200, Height = 800, Content = pane };
        window.Show();
        pane.Add(tab);
        Headless.Frame(window);
        string[] Shown() => [.. window.GetVisualDescendants().OfType<TextBlock>().Where(b => b.IsEffectivelyVisible).Select(b => b.Text ?? "")];
        try
        {
            Assert.Contains("Buscar los tests", Shown());
            Assert.Contains("Fact", Shown()); // el paso del subagente, en su carril
            Assert.Contains(L.T("1 paso"), Shown());
            Assert.DoesNotContain(Shown(), x => x.Contains("Texto del subagente")); // no se mezcla con la respuesta

            // Llega otro paso del subagente: se redibuja el carril, no aparece suelto en la conversación.
            var changed = t.Apply("""{"type":"assistant","parent_tool_use_id":"task-1","message":{"id":"sub-2","content":[{"type":"tool_use","id":"r-1","name":"Read","input":{"file_path":"C:/otro/Pruebas.cs"}}]}}""");
            typeof(TerminalPane).GetMethod("OnChanged", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, [tab, changed]);
            Headless.Frame(window);
            Assert.Contains(L.T("{0} pasos", 2), Shown());
            Assert.Single(Shown(), x => x == L.T("Delegó"));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    [Fact]
    public void LaCapsulaJuntaLoQueCorreEnTodasLasPestanas() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var a = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), x => x()), "cuenta");
        var b = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), x => x()), "cuenta");
        var pane = new TerminalPane();
        var window = new Window { Width = 1200, Height = 800, Content = pane };
        window.Show();
        pane.Add(a);
        pane.Add(b);
        Headless.Frame(window);
        var onChanged = typeof(TerminalPane).GetMethod("OnChanged", BindingFlags.NonPublic | BindingFlags.Instance)!;
        try
        {
            Assert.Null(pane.InFlightShown); // nada corre: no se ve

            // La otra pestaña (no la que se mira) dejó una tarea en segundo plano, y hay una corrida de especialista.
            var changed = a.Agent.Transcript.Apply("""{"type":"system","subtype":"background_tasks_changed","tasks":[{"id":"t1"}]}""");
            onChanged.Invoke(pane, [a, changed]);
            pane.Track(new SpecialistRun { Id = "20261211-090000-aaaaaa", Name = "Tester", From = a.Agent.Driver.CanvasKey,
                State = RunStates.Working, Started = DateTimeOffset.Now, Steps = ["Bash: dotnet test"], Folder = dir.Path });
            Headless.Frame(window);
            Assert.Equal(L.T("{0} en curso", 2), pane.InFlightShown);
            var items = pane.InFlight();
            Assert.Equal([L.T("1 tarea en segundo plano"), "Bash: dotnet test"], items.Select(i => i.Detail));
            Assert.Same(a, items[0].Tab);

            // Termina la corrida y la tarea: la cápsula se va.
            pane.Track(new SpecialistRun { Id = "20261211-090000-aaaaaa", Name = "Tester", From = a.Agent.Driver.CanvasKey,
                State = RunStates.Done, Started = DateTimeOffset.Now, Ended = DateTimeOffset.Now, Folder = dir.Path });
            changed = a.Agent.Transcript.Apply("""{"type":"system","subtype":"background_tasks_changed","tasks":[]}""");
            onChanged.Invoke(pane, [a, changed]);
            Assert.Null(pane.InFlightShown);
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });
}
