using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Border = Avalonia.Controls.Border;
using Control = Avalonia.Controls.Control;
using TextBlock = Avalonia.Controls.TextBlock;
using Window = Avalonia.Controls.Window;
using Point = Avalonia.Point;

namespace Claupet.Tests;

/// <summary>
/// La lista de la Terminal en «Solo íconos»: cada pestaña con su cara (las letras de su título y el sello de su agente),
/// cada proyecto con su ficha de iniciales y color, y el estado que se ve de lejos (le necesita, trabajando, falló,
/// terminó sin verla, cerrada).
/// </summary>
public sealed class ListaIconosTests
{
    [Theory]
    [InlineData("Revisa los permisos del instalador", "Re")]
    [InlineData("la lista de íconos está pálida", "Li")]
    [InlineData("/leer el archivo", "Le")]
    [InlineData("¿Qué hora es?", "Qu")]
    [InlineData("  PLEASE fix the build", "Fi")]
    [InlineData("éxito total", "Éx")]
    [InlineData("a", "A")]
    [InlineData("", null)]
    [InlineData("¿?!", null)]
    public void LaCaraSonLasPrimerasLetrasDeLoQuePidio(string title, string? expected) =>
        Assert.Equal(expected, TerminalPane.Monogram(title));

    [Theory]
    [InlineData("C:\\repos\\claudeUsageTray", "CU")]
    [InlineData("C:\\repos\\claupet-extensions\\", "CE")]
    [InlineData("/home/ana/orbit", "OR")]
    [InlineData("C:\\ecarcheck\\ecarcheckapi", "EC")]
    [InlineData("C:\\x\\y", "Y")]
    public void ElProyectoSeVeConSusIniciales(string folder, string expected) =>
        Assert.Equal(expected, TerminalPane.ProjectInitials(folder));

    [Fact]
    public void CadaProyectoTieneSiempreSuColor()
    {
        var palette = Specialist.Colors.Select(Avalonia.Media.Color.Parse).ToList();
        var color = TerminalPane.ProjectColor("C:\\repos\\claudeUsageTray");
        Assert.Contains(color, palette);
        Assert.Equal(color, TerminalPane.ProjectColor("c:\\REPOS\\claudeusagetray\\")); // la misma carpeta escrita de otra forma
        // Seis proyectos distintos no caen todos en el mismo color.
        var several = new[] { "orbit", "reporteria", "cooperativa", "ecarcheckapi", "claudeUsageTray", "sisged-api" }
            .Select(n => TerminalPane.ProjectColor("C:\\Users\\x\\Documents\\" + n)).Distinct().Count();
        Assert.True(several >= 3, $"{several} colores");
    }

    const string Result = """{"type":"result","subtype":"success","is_error":false,"num_turns":1,"total_cost_usd":0.01}""";
    const string Failed = """{"type":"result","subtype":"error_during_execution","is_error":true,"num_turns":1,"result":"Se cortó la conexión"}""";
    const string Answer = """{"type":"assistant","message":{"id":"m1","model":"claude-opus-5-5","content":[{"type":"text","text":"Listo."}]}}""";
    const string Permission = """{"type":"control_request","request_id":"r-1","request":{"subtype":"can_use_tool","tool_name":"Write","input":{"file_path":"C:\\p\\a.txt","content":"x"},"tool_use_id":"tu1"}}""";

    [Fact]
    public void ElEstadoQueImportaPrimero()
    {
        var t = new AgentTranscript();
        Assert.Equal(TerminalPane.TabMood.Closed, TerminalPane.MoodOf(t, running: false, unseen: false));
        Assert.Equal(TerminalPane.TabMood.Idle, TerminalPane.MoodOf(t, running: true, unseen: false));
        t.Ask("Escribe el archivo");
        Assert.Equal(TerminalPane.TabMood.Working, TerminalPane.MoodOf(t, true, false));
        t.Apply(Permission);
        // Le necesita va antes que todo, aunque siga en su turno o esté marcada sin ver.
        Assert.Equal(TerminalPane.TabMood.Needs, TerminalPane.MoodOf(t, true, true));

        var done = new AgentTranscript();
        done.Ask("Revisa");
        done.Apply(Answer);
        done.Apply(Result);
        Assert.Equal(TerminalPane.TabMood.Idle, TerminalPane.MoodOf(done, true, false));
        Assert.Equal(TerminalPane.TabMood.Unseen, TerminalPane.MoodOf(done, true, true));
        Assert.Equal(TerminalPane.TabMood.Closed, TerminalPane.MoodOf(done, false, true));

        var failed = new AgentTranscript();
        failed.Ask("Compila");
        failed.Apply(Failed);
        Assert.Equal(TerminalPane.TabMood.Failed, TerminalPane.MoodOf(failed, true, true));
        failed.Ask("Otra vez"); // un pedido nuevo deja atrás el error
        Assert.Equal(TerminalPane.TabMood.Working, TerminalPane.MoodOf(failed, true, false));

        var background = new AgentTranscript();
        background.Ask("Corre la Puerta en segundo plano");
        background.Apply("""{"type":"system","subtype":"background_tasks_changed","tasks":[{"id":"bash_1"}]}""");
        background.Apply(Answer);
        background.Apply(Result);
        Assert.Equal(TerminalPane.TabMood.Background, TerminalPane.MoodOf(background, true, false));
    }

    // ── La lista dibujada ───────────────────────────────────────────────────────────────────

    static TerminalPane.Tab Tab(string folder, string? ask = null, string kind = AgentKinds.Claude)
    {
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(folder, Kind: kind), a => a()), "Personal");
        if (ask is not null) tab.Agent.Transcript.Ask(ask);
        return tab;
    }

    static IEnumerable<string> Texts(Control root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");

    [Fact]
    public void LaListaMuestraCarasFichasYEstados() => Headless.Run(() =>
    {
        var claupet = Path.Combine(Path.GetTempPath(), "claupet-iconos", "claudeUsageTray");
        var orbit = Path.Combine(Path.GetTempPath(), "claupet-iconos", "orbit");
        var pane = new TerminalPane();
        // Como en la Console: la lista va en su columna, al lado de la Terminal.
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("80,*") };
        grid.Children.Add(pane.List);
        Grid.SetColumn(pane, 1);
        grid.Children.Add(pane);
        var window = new Window { Width = 900, Height = 700, Content = grid };
        window.Show();
        try
        {
            pane.IconsOnly = true;
            var revisa = Tab(claupet, "Revisa los permisos del instalador");
            var pide = Tab(claupet, "Escribe la nota");
            pide.Agent.Transcript.Apply(Permission);
            var cerrada = Tab(orbit, "Ordena los imports");
            cerrada.Agent.Transcript.Apply(Answer);
            cerrada.Agent.Transcript.Apply(Result);
            var otra = Tab(orbit, "Documenta la API", AgentKinds.Codex);
            var nueva = Tab(orbit);
            pane.Add(revisa);
            pane.Add(pide);
            pane.Add(cerrada);
            pane.Add(otra);
            pane.Add(nueva);
            Headless.Frame(window);
            var list = pane.List;
            var texts = Texts(list).ToList();

            // Las fichas de los proyectos y las caras de las pestañas: ya no son todas el mismo asterisco.
            Assert.Contains("CU", texts);
            Assert.Contains("OR", texts);
            Assert.Contains("Re", texts);
            Assert.Contains("!", texts);                     // la que pide un permiso, entera en ámbar
            Assert.Contains("✻", texts);                     // la recién abierta, sin título: la marca de su agente
            Assert.Equal(1, texts.Count(t => t == "!"));

            // Claude Code es el de siempre: no lleva sello. Solo la recién abierta muestra su marca, como cara.
            Assert.Equal(1, texts.Count(t => t == "✻"));
            Assert.Contains("cx", texts);                    // otro agente sí lleva su sello

            // Sin línea de color al costado de cada proyecto.
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<Border>(), b => b.Width == 2);

            // La cerrada queda con su contorno y las letras tenues, sin bajarle la opacidad a todo.
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<Control>(), c => c.Opacity < 1);
            var closedFace = list.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Or");
            var closedBadge = closedFace.FindAncestorOfType<Border>()!;
            Assert.Equal(new Avalonia.Thickness(1.5), closedBadge.BorderThickness);
            Assert.Equal(Avalonia.Media.Colors.Transparent, ((Avalonia.Media.ISolidColorBrush)closedBadge.Background!).Color);

            // «Trabajando» (las dos que acaban de pedir algo) es un trazo con la forma del ícono, que no se sale de su celda.
            var traces = list.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Rectangle>().Where(r => r.StrokeDashArray is { Count: 2 }).ToList();
            Assert.Equal(2, traces.Count);
            Assert.All(traces, t => Assert.True(t.Bounds.Width <= 44 && t.Bounds.Height <= 44, $"{t.Bounds}"));
            Assert.DoesNotContain(list.GetVisualDescendants(), v => v is Avalonia.Controls.Shapes.Ellipse);

            // La abierta (la última que se agregó) se marca con un fondo suave, sin franjas de color.
            Assert.DoesNotContain(list.GetVisualDescendants().OfType<Border>(), b => b.Width == 3 && b.Height == 22);
            var marked = list.GetVisualDescendants().OfType<Border>()
                .Where(b => b.CornerRadius == new Avalonia.CornerRadius(10) && b.Background is Avalonia.Media.ISolidColorBrush { Color.A: > 0 })
                .ToList();
            Assert.Single(marked);

            // Plegar un proyecto desde su ficha: sus pestañas se van, y la ficha avisa que adentro hay una que le necesita.
            var chip = list.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "CU");
            Click(window, chip);
            texts = Texts(pane.List).ToList();
            Assert.DoesNotContain("Re", texts);
            Assert.DoesNotContain("!", texts);
            Assert.Contains(pane.List.GetVisualDescendants().OfType<Border>(), b => b.Width == 10 && b.Height == 10);
            Click(window, pane.List.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "CU"));
            Assert.Contains("Re", Texts(pane.List));

            // Abrirla quita la marca de «terminó sin verla».
            revisa.Unseen = true;
            pane.Select(revisa);
            Assert.False(revisa.Unseen);
        }
        finally
        {
            pane.IconsOnly = false;
            pane.CloseAll();
            window.Close();
        }
    });

    static void Click(Window window, Control control)
    {
        Headless.Frame(window);
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(point, MouseButton.Left);
        Headless.Frame(window);
    }
}
