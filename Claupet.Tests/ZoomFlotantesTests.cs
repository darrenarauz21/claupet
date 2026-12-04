using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Button = Avalonia.Controls.Button;
using Panel = Avalonia.Controls.Panel;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Con el tamaño del texto (Ajustes › Apariencia), Claupet Console va dentro de un zoom (LayoutTransformControl): las
/// listas para elegir y las confirmaciones tienen que seguir abriéndose. Antes buscaban un panel como contenido de la
/// ventana, no lo encontraban y no se abría ninguna lista (la letra no se podía cambiar) y las confirmaciones se daban
/// por aceptadas sin preguntar.
/// </summary>
public sealed class ZoomFlotantesTests
{
    static (Window Window, Grid Root, Button Anchor) Zoomed()
    {
        var anchor = new Button { Content = "Letra", Width = 120, Height = 32 };
        var root = new Grid { Children = { anchor } };
        var window = new Window
        {
            Width = 900,
            Height = 600,
            Content = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(1.25, 1.25) },
        };
        window.Show();
        Headless.Frame(window);
        return (window, root, anchor);
    }

    [Fact]
    public void ElPanelDeLasFlotantesEsElDeAdentroDelZoom() => Headless.Run(() =>
    {
        var (window, root, anchor) = Zoomed();
        try
        {
            Assert.Same(root, Ui.Host(anchor));
            // Sin zoom, el contenido mismo.
            var plain = new Window { Content = new Panel() };
            plain.Show();
            Assert.Same(plain.Content, Ui.Host((Panel)plain.Content!));
            plain.Close();
        }
        finally { window.Close(); }
    });

    [Fact]
    public void LaListaSeAbreDentroDelZoom() => Headless.Run(() =>
    {
        var (window, root, anchor) = Zoomed();
        try
        {
            var replies = new List<string?>();
            DropList.Show(anchor, Ink.For(true), [new("", "La del tema", Selected: true), new("Arial", "Arial")], replies.Add);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(replies); // antes respondía null enseguida, sin abrirse
            var popup = Assert.Single(root.Children.OfType<Popup>());
            Assert.True(popup.IsOpen);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void LaConfirmacionEsperaLaRespuestaDentroDelZoom() => Headless.Run(() =>
    {
        var (window, _, anchor) = Zoomed();
        try
        {
            var answer = ConfirmCard.Ask(anchor, Ink.For(true), "¿Borrar?", "No se puede deshacer.", "Borrar", "Cancelar");
            Dispatcher.UIThread.RunJobs();
            Assert.False(answer.IsCompleted); // antes daba «sí» sin preguntar
            Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "¿Borrar?");
        }
        finally { window.Close(); }
    });
}
