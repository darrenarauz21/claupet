using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Brushes = Avalonia.Media.Brushes;
using Control = Avalonia.Controls.Control;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using Panel = Avalonia.Controls.Panel;

namespace Claupet.Tests;

/// <summary>El hueco que deja una página viva tiene la forma de lo que flota encima, no la de su rectángulo.</summary>
public sealed class OverlayShapesTests
{
    static Border Surface(double height, double radius) => new() { Height = height, CornerRadius = new CornerRadius(radius), Background = Brushes.Black, Child = new TextBlock { Text = "x" } };

    static List<OverlayShape> Shapes(Control cover)
    {
        var page = new Border();
        var window = new Window { Width = 400, Height = 300, Content = new Panel { Children = { page, cover } } };
        window.Show();
        Headless.Frame(window);
        try { return OverlayShapes.Of(cover, page).ToList(); }
        finally { window.Close(); }
    }

    [Fact]
    public void La_barra_y_su_tarjeta_van_cada_una_con_sus_esquinas() => Headless.Run(() =>
    {
        var cover = new Border
        {
            Width = 200, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20, 30, 0, 0),
            Child = new StackPanel { Spacing = 8, Children = { Surface(60, 14), Surface(40, 999) } },
        };
        // Entre las dos se ve la página; una esquina de 999 es media altura.
        Assert.Equal([new(new Rect(20, 30, 200, 60), 14), new(new Rect(20, 98, 200, 40), 20)], Shapes(cover));
    });

    [Fact]
    public void Un_fondo_transparente_no_hace_hueco_y_un_texto_suelto_si() => Headless.Run(() =>
    {
        Assert.Empty(Shapes(new Border { Background = Brushes.Transparent, Width = 50, Height = 50 }));
        Assert.Equal(0, Assert.Single(Shapes(new StackPanel { Children = { new TextBlock { Text = "78 %" } } })).Radius);
        Assert.Empty(Shapes(new Border { Background = Brushes.Black, Width = 50, Height = 50, IsVisible = false }));
    });

    [Fact]
    public void Con_el_zoom_crecen_la_superficie_y_su_radio() => Headless.Run(() =>
    {
        var cover = new LayoutTransformControl
        {
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, LayoutTransform = new ScaleTransform(1.5, 1.5),
            Child = new Border { Width = 100, Height = 40, CornerRadius = new CornerRadius(10), Background = Brushes.Black },
        };
        var shape = Assert.Single(Shapes(cover));
        Assert.Equal((150, 60, 15), ((int)Math.Round(shape.Area.Width), (int)Math.Round(shape.Area.Height), (int)Math.Round(shape.Radius)));
    });
}
