using System.Reflection;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Lo que Claude Code deja en segundo plano se ve: qué es, cómo va y en qué terminó, en el paso que lo lanzó, en la
/// cápsula de lo que corre y, si no se está mirando esa pestaña, con un aviso. Antes solo se contaba cuántas había.
/// </summary>
public sealed class SegundoPlanoTests
{
    const string Launch = """{"type":"assistant","message":{"id":"m1","content":[{"type":"tool_use","id":"task-1","name":"Agent","input":{"description":"Revisar los tests","run_in_background":true}}]}}""";
    const string Launched = """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"task-1","content":"Async agent launched successfully."}]}}""";
    const string Started = """{"type":"system","subtype":"task_started","task_id":"t-1","tool_use_id":"task-1","description":"Revisar los tests","task_type":"local_agent","is_backgrounded":true}""";
    const string Progress = """{"type":"system","subtype":"task_progress","task_id":"t-1","tool_use_id":"task-1","description":"Searching for Assert","usage":{"total_tokens":1200,"tool_uses":3,"duration_ms":4000},"last_tool_name":"Grep"}""";
    const string Finished = """{"type":"system","subtype":"task_notification","task_id":"t-1","tool_use_id":"task-1","status":"completed","summary":"Faltan dos pruebas del login.","output_file":""}""";

    [Fact]
    public void LaTareaSeSigueDesdeQueEmpiezaHastaQueTermina()
    {
        var t = new AgentTranscript();
        t.Ask("revisa");
        t.Apply(Launch);
        t.Apply(Launched);
        t.Apply(Started);
        var changed = t.Apply(Progress);
        var task = Assert.Single(t.Tasks);
        Assert.True(task.Background);
        Assert.Equal((StepState.Running, "Grep", 3), (task.State, task.LastTool, task.ToolUses));
        Assert.Same(t.TaskOf("task-1"), task);
        Assert.Contains(t.StepById("task-1"), changed); // su paso se vuelve a dibujar
        Assert.Empty(t.TakeFinished());

        t.Apply(Finished);
        Assert.Equal(StepState.Done, task.State);
        Assert.Equal("Faltan dos pruebas del login.", task.Summary);
        Assert.Same(task, Assert.Single(t.TakeFinished()));
        Assert.Empty(t.TakeFinished()); // se avisa una vez
    }

    [Fact]
    public void LaQueSaleDeLaListaSinAvisoTermino()
    {
        var t = new AgentTranscript();
        t.Apply("""{"type":"system","subtype":"background_tasks_changed","tasks":[{"task_id":"b-1","task_type":"local_bash","description":"npm run dev","tool_use_id":"bash-1"}]}""");
        var task = Assert.Single(t.Tasks);
        Assert.Equal((true, StepState.Running, "npm run dev"), (task.Background, task.State, task.Description));
        t.Apply("""{"type":"system","subtype":"background_tasks_changed","tasks":[]}""");
        Assert.Equal(StepState.Done, task.State);
        Assert.Equal(0, t.BackgroundTasks);
    }

    [Fact]
    public void ElAvisoDeClaupetLlegaALaBandejaPorLosEventos()
    {
        var detector = new NoticeDetector();
        detector.HookEvents(); // la primera lectura fija desde dónde
        NoticeDetector.Post("Terminó en segundo plano", "Revisar los tests", "Faltan dos pruebas.", "s-1");
        NoticeDetector.Post("Falló en segundo plano", "npm run dev", "Salió con 1.", failed: true);
        var notices = detector.HookEvents();
        Assert.Equal([NoticeKind.Done, NoticeKind.Failed], notices.Select(n => n.Kind));
        Assert.Equal(("Terminó en segundo plano", "Revisar los tests", "Faltan dos pruebas.", "s-1"),
            (notices[0].Title, notices[0].Subtitle, notices[0].Detail, notices[0].SessionId));
    }

    [Fact]
    public void ElPasoSigueGirandoYAlTerminarSeAvisaSiNoSeLaMira() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var a = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), x => x()), "cuenta");
        var b = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), x => x()), "cuenta");
        var t = a.Agent.Transcript;
        t.Ask("revisa");
        t.Apply(Launch);
        t.Apply(Launched);
        t.Apply(Started);
        t.Apply(Progress);
        var pane = new TerminalPane();
        var posted = new List<(string Title, string Subtitle, bool Failed)>();
        pane.PostNotice = (title, subtitle, _, _, failed) => posted.Add((title, subtitle, failed));
        var window = new Window { Width = 1200, Height = 800, Content = pane };
        window.Show();
        pane.Add(a);
        Headless.Frame(window);
        string[] Shown() => [.. window.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible).Select(x => x.Text ?? "")];
        var onChanged = typeof(TerminalPane).GetMethod("OnChanged", BindingFlags.NonPublic | BindingFlags.Instance)!;
        try
        {
            // Su paso ya respondió («la lancé»), pero la tarea sigue: se ve cómo va.
            Assert.Contains(string.Join(" · ", L.T("en segundo plano"), L.T("{0} herramientas", 3), AgentSteps.Verb("Grep")), Shown());
            Assert.Contains(pane.InFlight(), i => i.Title == "Revisar los tests");

            // Se pasa a otra pestaña y termina: se avisa qué terminó.
            pane.Add(b);
            Headless.Frame(window);
            onChanged.Invoke(pane, [a, t.Apply(Finished)]);
            Assert.Equal([(L.T("Terminó en segundo plano"), "Revisar los tests", false)], posted);
            Assert.DoesNotContain(pane.InFlight(), i => i.Title == "Revisar los tests");
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });
}
