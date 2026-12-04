using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Point = Avalonia.Point;
using Control = Avalonia.Controls.Control;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// El menú del modelo y el esfuerzo de la caja de la Terminal, con Claupet Console dentro del zoom del tamaño del texto:
/// antes buscaba un panel como contenido de la ventana, no lo encontraba y no se abría. Y en una pestaña en pausa, el
/// esfuerzo elegido queda en la caja.
/// </summary>
public sealed class MenuModeloZoomTests
{
    [Fact]
    public void ElMenuDelEsfuerzoSeAbreDentroDelZoomYCambiaLaCaja() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane();
        pane.SetInk(Ink.For(true));
        var root = new Grid { Children = { pane } };
        var window = new Window
        {
            Width = 1200,
            Height = 800,
            Content = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(1.1, 1.1) },
        };
        window.Show();
        try
        {
            var agent = new TerminalAgent(new AgentOptions(dir.Path, Model: "opus", Effort: "xhigh"), _ => { });
            agent.Pause();
            pane.Add(new TerminalPane.Tab(agent, "cuenta"));
            Dispatcher.UIThread.RunJobs();
            Headless.Frame(window);

            TextBlock Chip() => pane.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text?.EndsWith(L.T("muy alto")) == true || t.Text?.EndsWith(L.T("bajo")) == true);
            void Click(Visual target)
            {
                var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Headless.Frame(window);
            }

            Click(Chip());
            var popup = Assert.Single(root.Children.OfType<Popup>());
            Assert.True(popup.IsOpen);
            var menu = (Control)popup.Child!;
            Assert.Contains(menu.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == L.T("Esfuerzo"));

            // Bajo: en la pausa queda en la caja (y en lo que abrirá al retomarla).
            Click(menu.GetLogicalDescendants().OfType<TextBlock>().First(t => t.Text == L.T("bajo")));
            Assert.Equal("low", agent.Options.Effort);
            Assert.EndsWith(L.T("bajo"), Chip().Text);
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });
}
