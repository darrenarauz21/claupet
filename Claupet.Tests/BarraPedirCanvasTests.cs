using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Border = Avalonia.Controls.Border;
using Control = Avalonia.Controls.Control;
using Grid = Avalonia.Controls.Grid;
using TextBlock = Avalonia.Controls.TextBlock;
using TextBox = Avalonia.Controls.TextBox;
using ToolTip = Avalonia.Controls.ToolTip;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// La barra para pedir de la mesa de Canvas: con una pantalla de nombre largo, la caja no se angosta hasta partir su
/// texto de ayuda, la etiqueta de la pantalla termina en «…» con el nombre en su tooltip, el aviso de canvas listo no se
/// monta encima de la barra y, con la ventana angosta, todo sigue adentro.
/// </summary>
public class BarraPedirCanvasTests
{
    const string Screen = "Tarjetas y animaciones en vivo para el tablero principal";

    static CanvasOp Insert(string kind, string content, string? title = null) => new("insert", Kind: kind, Content: content, Title: title);

    [Theory]
    [InlineData(true, 900)]
    [InlineData(false, 900)]
    [InlineData(true, 520)]
    [InlineData(false, 520)]
    public void La_barra_no_se_rompe_con_un_nombre_largo_ni_con_el_aviso(bool dark, double width) => Headless.Run(() =>
    {
        if (!CanvasLivePage.Available) return; // la mesa vive en WebView2 (Windows)
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var doc = store.Create("Landing", "Claude Code", [Insert("markdown", "Notas"), Insert("html", "<h1>Hola</h1>", Screen)]);
        // La sesión ya respondió: su tarjeta va arriba de la barra.
        var agent = new TerminalAgent(new AgentOptions(dir.Path), _ => { });
        agent.Transcript.Ask(CanvasDesk.Prompt(doc, doc.Section("s2"), null, null, "Más grande"));
        agent.Transcript.Apply("""{"type":"assistant","message":{"id":"m1","content":[{"type":"text","text":"Listo: el título quedó más grande."}]}}""");
        agent.Transcript.Apply("""{"type":"result","subtype":"success","is_error":false,"duration_ms":1200}""");
        var session = new CanvasSession(agent, "Claude Code", dir.Path, "mesa de diseño");
        var sessions = new CanvasSessions(() => [session], _ => null, _ => { });
        var ink = Ink.For(dark);
        var terminal = new TerminalPane();
        terminal.SetInk(ink);
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), store, sessions: sessions);
        pane.SetInk(ink);

        // Como en la Console: el aviso de canvas listo va abajo a la derecha, sobre Canvas.
        var notices = new CanvasNotices(ink, _ => ("Sesión 2", false), () => null, _ => { });
        var root = new Grid { Background = ink.Window };
        root.Children.Add(pane);
        root.Children.Add(notices);
        notices.Dodge(pane, root, () => true);
        var window = new Window { Width = width, Height = 640, Content = root };
        window.Show();
        Headless.Frame(window);
        pane.EnterMesa();
        notices.Offer(new CanvasOpenRequest("otro", "k1", "Claude Code"), "Informe de uso");
        Headless.Frame(window);
        Headless.Frame(window);

        var placeholderText = L.T("Pídale un ajuste a la IA…");
        var input = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Watermark == placeholderText);
        var composer = input.GetVisualAncestors().OfType<Border>().First(b => b.CornerRadius.TopLeft == 24);
        var bar = Rect(composer, window);
        var tag = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == Screen);
        var card = Rect((Control)notices.Children[0], window);

        // Toda la barra adentro de la ventana, con su margen.
        Assert.True(bar.X >= 0 && bar.Right <= width, $"La barra se sale: {bar}");
        // La caja conserva su ancho y su ayuda va en una sola línea.
        Assert.True(input.Bounds.Width >= 150, $"La caja quedó de {input.Bounds.Width:0} px");
        var placeholder = input.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Placeholder" && t.Text == placeholderText);
        Assert.Equal(1, placeholder.TextLayout.TextLines.Count);
        // La etiqueta de la pantalla se acorta con «…» y dice el nombre entero en su tooltip.
        Assert.True(tag.Bounds.Width <= 160.5, $"La etiqueta mide {tag.Bounds.Width:0} px");
        var tip = tag.GetVisualAncestors().OfType<Control>().Select(ToolTip.GetTip).OfType<string>().First();
        Assert.Contains(Screen, tip);
        // El aviso no tapa la barra (ni sus tarjetas) y la página de la mesa le abre su hueco.
        Assert.False(card.Intersects(bar), $"El aviso {card} tapa la barra {bar}");
        Assert.False(card.Intersects(Rect(composer.GetVisualParent<Avalonia.Controls.StackPanel>()!, window)), "El aviso tapa la tarjeta de la sesión");
        Assert.Contains(notices, pane.Overlays);

        pane.Close();
        window.Close();
        Dispatcher.UIThread.RunJobs();
    });

    static Rect Rect(Control control, Visual to) =>
        new(control.TranslatePoint(default, to)!.Value, control.Bounds.Size);
}
