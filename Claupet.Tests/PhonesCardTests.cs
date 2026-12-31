using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Control = Avalonia.Controls.Control;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>Ajustes › Teléfonos: cada paso con sus textos y sus botones, como en la maqueta.</summary>
public sealed class PhonesCardTests
{
    static readonly PhoneRow Pixel = new("t1", "Pixel 9", "Vinculado hoy"), Other = new("t2", "iPhone de prueba", "Vinculado el 12 de diciembre");
    static readonly Ink Dark = Ink.For(true);
    static readonly string[] Words = ["faro", "mango", "tejado", "río"];

    internal static PhonesView View(string step, params PhoneRow[] phones) => step switch
    {
        PhoneStep.Code => new(step, phones, "claupet:1:" + new string('a', 52) + ":" + new string('b', 26), "48271936", DateTimeOffset.Now.AddSeconds(118.5).ToUnixTimeMilliseconds()),
        PhoneStep.Words or PhoneStep.Waiting => new(step, phones, Name: "Pixel 9", Words: Words),
        PhoneStep.Paired => new(step, phones, Name: "Pixel 9", Words: Words, New: "t1"),
        _ => new(step, phones),
    };

    static (Window Window, PhonesCard Card, List<string> Asked) Open(PhonesView view, double width = 700)
    {
        var asked = new List<string>();
        var card = new PhonesCard((key, _) => asked.Add(key)) { Width = width };
        card.Show(view, Dark);
        var window = new Window { Width = 900, Height = 900, Content = new Grid { Children = { card } } };
        window.Show();
        Headless.Frame(window);
        return (window, card, asked);
    }

    static List<string> Texts(Control root) => [.. root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")];

    static Border Named(Control root, string name) => root.GetVisualDescendants().OfType<Border>().Single(b => b.Focusable && AutomationProperties.GetName(b) == name);

    static void Enter(Control control) => control.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = control });

    [Theory]
    [InlineData(PhoneStep.Idle, "Vincular un teléfono", "Mostrar código=phone-show")]
    [InlineData(PhoneStep.Preparing, "Preparando el código…", "")]
    [InlineData(PhoneStep.Code, "Escanee este código con su teléfono", "Ocultar=phone-hide")]
    [InlineData(PhoneStep.Words, "¿Ve las mismas palabras en Pixel 9?", "Coinciden=phone-accept|No coinciden=phone-reject")]
    [InlineData(PhoneStep.Waiting, "Acepte también en Pixel 9", "Cancelar=phone-hide")]
    [InlineData(PhoneStep.Paired, "Pixel 9 está vinculado", "Listo=phone-hide")]
    [InlineData(PhoneStep.Expired, "Este código venció", "Mostrar otro=phone-show|Cerrar=phone-hide")]
    [InlineData(PhoneStep.Mismatch, "No se vinculó nada", "Mostrar otro=phone-show|Cerrar=phone-hide")]
    [InlineData(PhoneStep.Failed, "No se completó el vínculo", "Mostrar otro=phone-show|Cerrar=phone-hide")]
    [InlineData(PhoneStep.Error, "No se pudo mostrar el código", "Intentar otra vez=phone-show|Cerrar=phone-hide")]
    public void CadaPasoTieneSuTextoYSusBotones(string step, string text, string buttons) => Headless.Run(() =>
    {
        var (window, card, asked) = Open(View(step));
        try
        {
            Assert.Contains(text, Texts(card));
            var expected = buttons.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(b => b.Split('=')).ToList();
            Assert.Equal(expected.Count, card.GetVisualDescendants().OfType<Border>().Count(b => b.Focusable));
            foreach (var button in expected) Enter(Named(card, button[0]));
            Assert.Equal(expected.Select(b => b[1]), asked);
            if (step is PhoneStep.Words or PhoneStep.Waiting) Assert.Equal(Words, Texts(card).Where(Words.Contains));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void ElCódigoVenceALaVistaYUnAvisoIgualNoLoRehace() => Headless.Run(() =>
    {
        var view = View(PhoneStep.Code);
        var (window, card, _) = Open(view with { Digits = null });
        try
        {
            Assert.Contains(Texts(card), t => t.StartsWith("Vence en 1:5", StringComparison.Ordinal));
            Assert.DoesNotContain("O escriba estas 8 cifras:", Texts(card));
            var qr = card.GetVisualDescendants().OfType<QrView>().Single();
            card.Show(view, Dark);
            Assert.Equal("48271936", string.Concat(Texts(card).Where(t => t.Length == 1)));
            card.Show(view with { Phones = [] }, Dark);
            Assert.Same(qr, card.GetVisualDescendants().OfType<QrView>().Single());
            card.Show(view with { Qr = "claupet:1:a:c", Until = DateTimeOffset.Now.AddMinutes(-1).ToUnixTimeMilliseconds() }, Dark);
            Assert.Contains("Vence en 0:00", Texts(card));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void ConElTecladoElFocoNoCaeEnCoinciden() => Headless.Run(() =>
    {
        var (window, card, asked) = Open(View(PhoneStep.Code));
        try
        {
            Named(card, "Ocultar").Focus();
            card.Show(View(PhoneStep.Words), Dark);
            Headless.Until(() => Named(card, "No coinciden").IsFocused);
            Assert.Empty(asked);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void QuitarPreguntaAntes() => Headless.Run(() =>
    {
        var (window, card, asked) = Open(View(PhoneStep.Idle, Pixel, Other));
        try
        {
            Assert.Contains("Vincular otro teléfono", Texts(card));
            var root = (Control)window.Content!;
            Enter(Named(card, "Quitar Pixel 9"));
            Headless.Frame(window);
            Assert.Contains("¿Quitar Pixel 9?", Texts(root));
            Enter(Named(root, "Cancelar"));
            Headless.Frame(window);
            Assert.Empty(asked);

            Enter(Named(card, "Quitar iPhone de prueba"));
            Headless.Frame(window);
            Enter(Named(root, "Quitar"));
            Headless.Until(() => asked.Count > 0);
            Assert.Equal(["phone-remove:t2"], asked);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void LoQueNoSeGuardóAlQuitarloSeVeAunqueNoQuedeNinguno() => Headless.Run(() =>
    {
        var (window, card, asked) = Open(View(PhoneStep.Idle) with { Unsaved = Pixel });
        try
        {
            Assert.Contains("No se pudo quitar del todo Pixel 9", Texts(card));
            Enter(Named(card, "Intentar otra vez"));
            Assert.Equal(["phone-remove:t1"], asked);
            card.Show(View(PhoneStep.Idle), Dark);
            Assert.DoesNotContain("No se pudo quitar del todo Pixel 9", Texts(card));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void AlEntrarNadaParpadea() => Headless.Run(() =>
    {
        var (window, card, _) = Open(View(PhoneStep.Words));
        try
        {
            // El resorte se pasa de su sitio, pero la opacidad no: por encima de 1 da la vuelta y se borra un instante.
            var words = card.GetVisualDescendants().OfType<Border>().Where(b => b.Child is StackPanel { Children: [TextBlock, TextBlock { FontSize: 18 }] }).ToList();
            Assert.Equal(4, words.Count);
            var most = 0d;
            Headless.Until(() =>
            {
                window.CaptureRenderedFrame()?.Dispose();
                most = Math.Max(most, words.Max(w => w.Opacity));
                return words.All(w => w.Opacity >= 1 && !w.IsAnimating(Visual.OpacityProperty));
            });
            Assert.Equal(1, most);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void LosCuadrosDelCódigoSonLosDeUnQr()
    {
        var cells = QrView.Cells("claupet:1:prueba:prueba");
        var size = cells.GetLength(0);
        Assert.Equal(1, size % 4); // 17 + 4 por versión: sin el margen
        // Los tres ojos en su esquina, con su aro claro, y ninguno en la cuarta.
        foreach (var (y, x) in new[] { (0, 0), (0, size - 7), (size - 7, 0) })
        {
            for (var i = 0; i < 7; i++) Assert.True(cells[y, x + i] && cells[y + 6, x + i] && cells[y + i, x] && cells[y + i, x + 6]);
            Assert.True(cells[y + 3, x + 3] && !cells[y + 1, x + 3]);
        }
    }
}
