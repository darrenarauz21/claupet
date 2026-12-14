using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Claupet;

namespace Claupet.Tests;

/// <summary>El avance de un comando en segundo plano también se ve en el chat, debajo de su paso, y se mueve solo.</summary>
public sealed class AvanceEnChatTests
{
    static void Launch(AgentTranscript t, string step, string task, string command, string file)
    {
        t.Apply(JsonSerializer.Serialize(new { type = "assistant", message = new { id = "m-" + task, content = new object[] { new { type = "tool_use", id = step, name = "Bash", input = new { command, run_in_background = true } } } } }));
        t.Apply(JsonSerializer.Serialize(new { type = "system", subtype = "task_started", task_id = task, tool_use_id = step, description = command, is_backgrounded = true, task_type = "local_bash" }));
        t.Apply(JsonSerializer.Serialize(new
        {
            type = "user",
            message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = step, content = $"Command running in background with ID: {task}. Output is being written to: {file}. You will be notified when it completes." } } },
        }));
    }

    static List<string> Texts(Avalonia.Controls.Control root) => [.. root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")];

    static void Until(Window window, Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done() && DateTime.UtcNow < deadline)
        {
            Headless.Frame(window);
            Thread.Sleep(20);
        }
        Headless.Frame(window);
        Assert.True(done());
    }

    [Fact]
    public void ElPasoDelComandoMuestraSuPorcentajeYLoQueFaltaYSeMueveSolo() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane();
        var window = new Window { Width = 1000, Height = 700, Content = pane };
        window.Show();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta-de-prueba");
        pane.Add(tab);
        var read = typeof(TerminalPane).GetMethod("ReadStepProgress", BindingFlags.NonPublic | BindingFlags.Instance)!;
        try
        {
            var output = dir.Write("claude/s1/tasks/bx1.output", "model.safetensors:  50%|█████     | 2.1G/4.3G [00:30<00:30, 70MB/s]\r");
            Launch(tab.Agent.Transcript, "toolu_bx1", "bx1", "python descargar.py", output);
            // Otro que no dice cuánto va: sin barra.
            Launch(tab.Agent.Transcript, "toolu_bx2", "bx2", "npm run dev", dir.Write("claude/s1/tasks/bx2.output", "Servidor en el puerto 5173\n"));
            pane.Select(tab);
            Until(window, () => pane.StepProgressShown("toolu_bx1")?.Percent == 50);
            Until(window, () => Texts(pane).Contains("50 %"));
            Assert.Contains(L.T("faltan {0}", "00:30"), Texts(pane));
            Assert.Null(pane.StepProgressShown("toolu_bx2"));

            // Sigue: se mueve en el mismo lugar.
            File.WriteAllText(output, "model.safetensors:  80%|████████  | 3.4G/4.3G [00:48<00:12, 70MB/s]\r");
            read.Invoke(pane, null);
            Until(window, () => Texts(pane).Contains("80 %"));
            if (Environment.GetEnvironmentVariable("CLAUPET_CAPTURA") is { Length: > 0 } capture)
                Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window)?.Save(capture);

            // Termina: su paso deja la barra.
            var changed = tab.Agent.Transcript.Apply("""{"type":"system","subtype":"task_notification","task_id":"bx1","tool_use_id":"toolu_bx1","status":"completed","summary":"listo"}""");
            typeof(TerminalPane).GetMethod("OnChanged", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, [tab, changed]);
            Headless.Frame(window);
            Assert.DoesNotContain("80 %", Texts(pane));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });
}
