using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Panel = Avalonia.Controls.Panel;
using TextBox = Avalonia.Controls.TextBox;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Al abrir Claupet Console, las pestañas de la última vez vuelven en pausa: con lo de antes, pero sin abrir ningún agente
/// (abrirlos todos juntos la ponía lenta). Se retoman como una sesión que terminó.
/// </summary>
public sealed class TerminalPausaTests
{
    [Fact]
    public void PausarNoAbreElAgente()
    {
        using var dir = new TempDir();
        var agent = new TerminalAgent(new AgentOptions(dir.Path), _ => { });
        agent.Pause();
        Assert.True(agent.Paused);
        Assert.True(agent.Ended); // se ve como una que terminó: con «Retomar la sesión»
        Assert.False(agent.Running);
        Assert.Null(agent.ProcessId);
        agent.Dispose();
    }

    [Fact]
    public void EnPausaElModeloElEsfuerzoYElModoQuedanParaCuandoAbra()
    {
        using var dir = new TempDir();
        var agent = new TerminalAgent(new AgentOptions(dir.Path, Model: "opus", Effort: "xhigh"), _ => { });
        agent.Pause();
        agent.SetEffort("low");
        agent.SetModel("sonnet");
        agent.SetPermissionMode("plan");
        // Antes se perdían (solo valían con el agente abierto): la caja seguía diciendo «muy alto».
        Assert.Equal("low", agent.Effort);
        Assert.Equal(("sonnet", "low", "plan"), (agent.Options.Model, agent.Options.Effort, agent.Options.PermissionMode));
        var args = TerminalAgent.Arguments(agent.Options);
        Assert.Equal("low", args[args.IndexOf("--effort") + 1]);
        Assert.Equal("sonnet", args[args.IndexOf("--model") + 1]);
        Assert.Equal("plan", args[args.IndexOf("--permission-mode") + 1]);
        // Lo que no es un esfuerzo o un modo del agente no cambia nada.
        agent.SetEffort("turbo");
        agent.SetPermissionMode("todo");
        Assert.Equal(("low", "plan"), (agent.Effort, agent.Options.PermissionMode));
        agent.Dispose();
    }

    /// <summary>
    /// Una conversación de antes dice con qué modelo y qué permisos respondió. Lo que se elige en pausa es lo que se ve, lo
    /// que se anota para la próxima vez y con lo que se retoma: antes, lo de la conversación lo tapaba.
    /// </summary>
    [Fact]
    public void LoElegidoEnPausaSeVeAunqueLaConversaciónDigaOtraCosa() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var saved = Path.Combine(dir.Path, "pestanas.json");
        var pane = new TerminalPane { OpenTabsPath = saved };
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta");
        tab.Agent.Transcript.Apply("""{"type":"system","subtype":"init","session_id":"s","model":"claude-opus-5-5","permissionMode":"default"}""");
        pane.Add(tab);
        tab.Agent.Pause();
        tab.FollowsSession = false;
        Assert.Equal(Format.ModelChoice("claude-opus-5-5"), Assert.Single(pane.PhoneSessions()).Model);

        tab.Agent.SetModel("sonnet");
        tab.Agent.SetPermissionMode("plan");
        Assert.Equal(Format.ModelChoice("sonnet"), Assert.Single(pane.PhoneSessions()).Model);
        typeof(TerminalPane).GetMethod("SaveOpen", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, null);
        var noted = JsonDocument.Parse(File.ReadAllText(saved)).RootElement.GetProperty("Tabs")[0];
        Assert.Equal(("sonnet", "plan"), (noted.GetProperty("Model").GetString(), noted.GetProperty("Mode").GetString()));
    });

    [Fact]
    public void LasPestanasDeLaUltimaVezVuelvenEnPausa() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        // Un archivo propio: el de la carpeta de datos lo reescriben las otras pruebas de la Terminal al cerrarse.
        var saved = Path.Combine(dir.Path, "pestanas.json");
        File.WriteAllText(saved, JsonSerializer.Serialize(new
        {
            Tabs = new[]
            {
                new { Folder = dir.Path, Kind = AgentKinds.Claude, ConfigDir = (string?)null, Model = (string?)null, Effort = (string?)null,
                    Mode = (string?)null, Session = (string?)null, Shell = (string?)null, Distro = (string?)null, Draft = "sigo con esto" },
            },
            Current = 0,
        }));
        var pane = new TerminalPane { OpenTabsPath = saved };
        pane.SetInk(Ink.For(true));
        var window = new Window { Width = 1200, Height = 900, Content = new Panel { Children = { pane } } };
        window.Show();
        try
        {
            pane.RestoreOpen();
            var tabs = (System.Collections.IList)typeof(TerminalPane).GetField("_tabs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pane)!;
            // Hasta 10 s: con todas las pruebas corriendo a la vez, abrirla puede tardar más que sola.
            for (var i = 0; i < 1000 && tabs.Count == 0; i++)
            {
                Thread.Sleep(10);
                Dispatcher.UIThread.RunJobs();
            }
            Headless.Frame(window);
            var tab = Assert.IsType<TerminalPane.Tab>(Assert.Single(tabs));
            Assert.True(tab.Agent.Paused);
            Assert.False(tab.Agent.Running); // ningún Claude Code abierto
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                t => t.IsEffectivelyVisible && t.Text == L.T("En pausa desde que se cerró Claupet Console: lo que escriba no llega hasta retomarla."));
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == L.T("Abrir de nuevo"));
            Assert.Contains(window.GetVisualDescendants().OfType<TextBox>(), t => t.Text == "sigo con esto");
        }
        finally
        {
            pane.CloseAll();
            window.Close();
            Dispatcher.UIThread.RunJobs();
            File.Delete(saved);
        }
    });

    /// <summary>
    /// Desvincular un proyecto y cerrar una pestaña se anotan enseguida, sin esperar a que la Console se cierre bien. Antes
    /// solo se anotaban al cerrarla: si se cerraba de otra forma (el equipo se apagó, una actualización), al volver
    /// aparecían otra vez las pestañas cerradas y, con ellas, los proyectos desvinculados.
    /// </summary>
    [Fact]
    public void DesvincularYCerrarSeAnotanSinCerrarLaConsole() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var alfa = Directory.CreateDirectory(Path.Combine(dir.Path, "alfa")).FullName;
        var beta = Directory.CreateDirectory(Path.Combine(dir.Path, "beta")).FullName;
        var saved = Path.Combine(dir.Path, "pestanas.json");
        object Tab(string folder) => new
        {
            Folder = folder, Kind = AgentKinds.Claude, ConfigDir = (string?)null, Model = (string?)null, Effort = (string?)null,
            Mode = (string?)null, Session = (string?)null, Shell = (string?)null, Distro = (string?)null, Draft = "",
        };
        File.WriteAllText(saved, JsonSerializer.Serialize(new { Tabs = new[] { Tab(alfa), Tab(alfa), Tab(beta) }, Current = 0 }));
        var pane = new TerminalPane { OpenTabsPath = saved };
        pane.SetInk(Ink.For(true));
        var window = new Window { Width = 1200, Height = 900, Content = new Panel { Children = { pane } } };
        window.Show();
        var tabs = (System.Collections.IList)typeof(TerminalPane).GetField("_tabs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pane)!;
        string[] Folders() => [.. JsonDocument.Parse(File.ReadAllText(saved)).RootElement.GetProperty("Tabs").EnumerateArray().Select(t => t.GetProperty("Folder").GetString()!)];
        void WaitFor(Func<bool> done)
        {
            for (var i = 0; i < 1000 && !done(); i++)
            {
                Thread.Sleep(10);
                Dispatcher.UIThread.RunJobs();
            }
        }
        try
        {
            pane.RestoreOpen();
            WaitFor(() => tabs.Count == 3);
            Assert.Equal(3, tabs.Count);

            typeof(TerminalPane).GetMethod("UnlinkNow", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, [beta]);
            WaitFor(() => Folders().Length == 2);
            Assert.Equal([alfa, alfa], Folders());

            typeof(TerminalPane).GetMethod("CloseTab", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, [tabs[0]]);
            WaitFor(() => Folders().Length == 1);
            Assert.Equal([alfa], Folders());
        }
        finally
        {
            pane.CloseAll();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
        // Al cerrar, queda lo último (no una lista vacía por los avisos que lleguen después).
        Assert.Equal([alfa], Folders());
    });
}
