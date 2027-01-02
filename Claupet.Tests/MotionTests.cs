using Avalonia.Animation;
using Avalonia.Controls.Shapes;
using Avalonia.Styling;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;
using Panel = Avalonia.Controls.Panel;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>Lo que se repite sin fin corre solo mientras se ve, y vuelve a correr al volver a la pantalla.</summary>
public class MotionTests
{
    static void In(Action<Window, Panel> body) => Headless.Run(() =>
    {
        var animate = TerminalPane.Animate;
        var box = new Panel();
        var window = new Window { Width = 200, Height = 100, Content = box };
        window.Show();
        try { body(window, box); }
        finally { TerminalPane.Animate = animate; window.Close(); }
    });

    /// <summary>Si el trazo cambia durante un segundo. Con Until: el reloj de las animaciones es un temporizador.</summary>
    static bool Moves(Rectangle line)
    {
        var seen = new HashSet<double>();
        var deadline = DateTime.UtcNow.AddSeconds(1);
        Headless.Until(() =>
        {
            seen.Add(line.StrokeDashOffset);
            return seen.Count > 4 || DateTime.UtcNow > deadline;
        });
        return seen.Count > 4;
    }

    static Animation Dashes() => new()
    {
        Duration = TimeSpan.FromMilliseconds(400),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Shape.StrokeDashOffsetProperty, 0d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Shape.StrokeDashOffsetProperty, -6d) } },
        },
    };

    [Fact]
    public void LaFlechaDelCanvasVuelveACorrerAlVolverAVerse() => In((window, box) =>
    {
        TerminalPane.Animate = true;
        var line = new Rectangle { Width = 50, Height = 20 };
        CanvasPane.Flow(line);
        if (!Motion.On) return; // Windows con «Efectos de animación» apagado: no corre, y está bien
        box.Children.Add(line);
        Assert.True(Moves(line));
        box.Children.Clear();
        Headless.Frame(window);
        Assert.False(Moves(line));
        box.Children.Add(line);
        Assert.True(Moves(line));
    });

    [Fact]
    public void ConLasAnimacionesApagadasNoCorre() => In((window, box) =>
    {
        TerminalPane.Animate = false;
        var line = new Rectangle { Width = 50, Height = 20 };
        CanvasPane.Flow(line);
        box.Children.Add(line);
        Assert.False(Moves(line));
    });

    [Fact]
    public void LoQueYaEstaEnPantallaEmpiezaEnseguida() => In((window, box) =>
    {
        var line = new Rectangle { Width = 50, Height = 20 };
        box.Children.Add(line);
        Headless.Frame(window);
        Motion.Repeat(line, Dashes());
        Assert.True(Moves(line));
    });
}
