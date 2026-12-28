using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Application = Avalonia.Application;
using Color = System.Drawing.Color;
using Point = Avalonia.Point;
using TextBox = Avalonia.Controls.TextBox;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// El texto de ayuda de los campos («Buscar»…): Avalonia lo pinta a media opacidad; en Claupet va con el gris terciario
/// entero, igual en todos, y se lee en claro y en oscuro.
/// </summary>
public sealed class TextoDeAyudaTests
{
    static Color Solid(IBrush? brush)
    {
        var c = Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
        return Color.FromArgb(c.A, c.R, c.G, c.B);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VaConElGrisTerciarioEnteroConYSinElFoco(bool dark) => Headless.Run(() =>
    {
        var ink = Ink.For(dark);
        // Un campo cualquiera, sin nada propio: lo pone lo común.
        var box = new TextBox { PlaceholderText = "Buscar" };
        var window = new Window { Width = 300, Height = 120, Content = new StackPanel { Children = { new Avalonia.Controls.Button(), box } } };
        window.Styles.Add(new HintStyle());
        Themes.Paint(window.Resources, ink);
        window.Show();
        Headless.Frame(window);
        var hint = box.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Placeholder");
        void Check()
        {
            Assert.Equal(1, hint.Opacity);
            Assert.Equal(Solid(ink.Tertiary), Solid(hint.Foreground));
        }
        Check();
        window.MouseMove(box.TranslatePoint(new Point(20, 10), window)!.Value);
        Headless.Frame(window);
        Check();
        box.Focus();
        Headless.Frame(window);
        Assert.True(box.IsFocused);
        Check();
        window.Close();
    });

    /// <summary>El mínimo que Claupet le pide a este gris en los temas (CustomThemes.Fix): 3:1, sobre todo lo que lleva un campo.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeLeeSobreLosFondosDeLosCampos(bool dark)
    {
        var ink = Ink.Of(null, dark);
        foreach (var under in new[] { ink.Window, ink.Surface, ink.Raised, ink.Pill })
            Assert.True(CustomThemes.Ratio(Solid(ink.Tertiary), Solid(under)) >= 3, $"{Solid(under)}: {CustomThemes.Ratio(Solid(ink.Tertiary), Solid(under)):0.00}");
    }

    [Fact]
    public void LoLlevanLaConsoleYLaBandeja() => Headless.Run(() =>
    {
        foreach (var app in new Application[] { new ConsoleApplication(), new App() })
        {
            app.Initialize();
            Assert.Single(app.Styles.OfType<HintStyle>());
        }
    });
}
