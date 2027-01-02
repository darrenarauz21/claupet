using System.Reflection;
using Avalonia;
using Avalonia.VisualTree;
using Control = Avalonia.Controls.Control;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using StackPanel = Avalonia.Controls.StackPanel;
using TextBlock = Avalonia.Controls.TextBlock;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>Una conversación larga se abre con sus últimos bloques, y los de antes se dibujan al subir.</summary>
public class ConversacionPorTramosTests
{
    static T Field<T>(TerminalPane pane, string name) => (T)typeof(TerminalPane).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pane)!;

    static void In(double height, Action<AgentTranscript> fill, Action<TerminalPane, Window, ScrollViewer, StackPanel> body) => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta");
        fill(tab.Agent.Transcript);
        var pane = new TerminalPane();
        var window = new Window { Width = 1000, Height = height, Content = pane };
        window.Show();
        try
        {
            pane.Add(tab);
            Headless.Frame(window);
            body(pane, window, Field<ScrollViewer>(pane, "_scroll"), Field<StackPanel>(pane, "_blocks"));
        }
        finally { pane.CloseAll(); window.Close(); }
    });

    static Action<AgentTranscript> Asks(int count) => t => { for (var i = 0; i < count; i++) t.Ask($"pedido {i}"); };

    static bool AtBottom(ScrollViewer s) => s.Offset.Y >= s.Extent.Height - s.Viewport.Height - 1;
    static string[] Texts(Window window) => [.. window.GetVisualDescendants().OfType<TextBlock>().Where(b => b.IsEffectivelyVisible).Select(b => b.Text ?? "")];
    static string Earlier(int count) => L.T("Ver los {0} bloques anteriores", count);

    [Fact]
    public void AbreConLosUltimosYPorElFinal() => In(500, Asks(200), (_, window, scroll, blocks) =>
    {
        Assert.Equal(TerminalPane.BlockBatch + 1, blocks.Children.Count); // y el botón
        Assert.Contains("pedido 199", Texts(window));
        Assert.DoesNotContain("pedido 0", Texts(window));
        Assert.Contains(Earlier(200 - TerminalPane.BlockBatch), Texts(window));
        Assert.True(AtBottom(scroll));
    });

    [Fact]
    public void AlSubirSeDibujanLosDeAntesSinMoverLoQueSeLee() => In(500, Asks(200), (_, window, scroll, blocks) =>
    {
        var first = (Control)blocks.Children[1];
        scroll.Offset = scroll.Offset.WithY(100);
        window.UpdateLayout();
        var before = first.TranslatePoint(default, scroll)!.Value.Y;
        Headless.Frame(window);
        Assert.Equal(2 * TerminalPane.BlockBatch + 1, blocks.Children.Count);
        Assert.Same(first, blocks.Children[TerminalPane.BlockBatch + 1]); // los que estaban no se rehacen
        Assert.Equal(before, first.TranslatePoint(default, scroll)!.Value.Y, 1);
        Assert.Contains(Earlier(200 - 2 * TerminalPane.BlockBatch), Texts(window));
    });

    [Fact]
    public void SubiendoSeLlegaAlPrimero() => In(500, Asks(200), (pane, window, scroll, blocks) =>
    {
        for (var i = 0; i < 10; i++)
        {
            scroll.Offset = default;
            Headless.Frame(window);
        }
        Assert.Equal(200, blocks.Children.Count);
        Assert.Null(Field<Control?>(pane, "_earlier"));
        Assert.Equal([.. Enumerable.Range(0, 200).Select(i => $"pedido {i}")], Texts(window).Where(x => x.StartsWith("pedido ")));
    });

    [Fact]
    public void EnUnaVentanaAltaLosBloquesLlenanLaVista() => In(3000, Asks(200), (_, _, scroll, blocks) =>
    {
        Assert.True(blocks.Children.Count > TerminalPane.BlockBatch + 1);
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
        Assert.True(AtBottom(scroll));
    });

    [Fact]
    public void AlAgrandarLaVentanaTambien() => In(500, Asks(200), (_, window, scroll, _) =>
    {
        window.Height = 3000;
        Headless.Frame(window);
        Headless.Frame(window);
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
    });

    [Fact]
    public void UnaCortaSeVeEnteraYSinBoton() => In(500, Asks(10), (pane, _, _, blocks) =>
    {
        Assert.Equal(10, blocks.Children.Count);
        Assert.Null(Field<Control?>(pane, "_earlier"));
    });

    /// <summary>Un grupo de pasos MCP que empieza antes de lo dibujado: al ver el resto, es un solo grupo y no dos.</summary>
    [Fact]
    public void UnGrupoDePasosCortadoSeVuelveAUnir() => In(500, t =>
    {
        t.Ask("busca todo");
        for (var i = 0; i < 60; i++)
        {
            t.Apply($$$"""{"type":"assistant","message":{"id":"m{{{i}}}","content":[{"type":"tool_use","id":"s{{{i}}}","name":"mcp__datos__buscar","input":{"q":"{{{i}}}"}}]}}""");
            t.Apply($$$"""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"s{{{i}}}","content":"listo"}]}}""");
        }
        t.Ask("sigue");
    }, (pane, _, _, _) =>
    {
        var blocks = Field<List<TerminalPane.Tab>>(pane, "_tabs")[0].Agent.Transcript.Blocks;
        var steps = blocks.Where(b => b.Kind == AgentBlockKind.Step).ToList();
        Assert.Equal(60, steps.Count);
        // El grupo resumido no llena la vista: los de antes se dibujan solos, y queda visible solo su encabezado.
        Assert.Equal(steps[0], Assert.Single(steps, pane.BlockShown));
    });
}
