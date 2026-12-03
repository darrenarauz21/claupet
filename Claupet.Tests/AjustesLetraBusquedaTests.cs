using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Border = Avalonia.Controls.Border;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Ajustes sin secciones repetidas (Respuestas dentro de Asistente, Sistema dentro de General, la mascota entera en
/// Mascota), con la letra y el tamaño del texto de la Console en Apariencia y la búsqueda a la vista.
/// </summary>
public sealed class AjustesLetraBusquedaTests
{
    static readonly SettingsState Full = new() { Chat = true, Island = true, Mic = true, ReadAloud = true, DesktopMascot = true };

    [Fact]
    public void LoRepetidoQuedaEnUnSoloLugar()
    {
        var pages = SettingsPages.Build(Full);
        Assert.Equal(["general", "avisos", "apariencia", "mascota", "asistente", "extensiones", "isla", "cuentas", "skills"], pages.Select(p => p.Id));
        // La mascota, entera en Mascota: cuál es y su tamaño, antes de lo que hace.
        Assert.DoesNotContain(pages.Single(p => p.Id == "apariencia").Rows, r => r.Key is "mascot" or "size");
        Assert.Equal(["mascot", "size", "desk"], pages.Single(p => p.Id == "mascota").Rows.Take(3).Select(r => r.Key));
        // Respuestas, dentro de Asistente y solo en la Console (los ajustes rápidos de la bandeja quedan igual).
        var assistant = pages.Single(p => p.Id == "asistente").Rows;
        Assert.Contains(assistant, r => r is { Key: "answerpreset", Place: RowPlace.Console });
        Assert.Contains(assistant, r => r is { Key: "city", Place: RowPlace.Console });
        // Sistema, al final de General.
        var general = pages.Single(p => p.Id == "general").Rows;
        Assert.Contains(general, r => r.Key == "diag");
        Assert.Contains(general, r => r.Key == "updates");
        Assert.True(general.ToList().FindIndex(r => r.Key == "language") < general.ToList().FindIndex(r => r.Key == "diag"));
    }

    [Theory]
    [InlineData("respuestas", "asistente")]
    [InlineData("sistema", "general")]
    [InlineData("isla", "isla")]
    [InlineData("general", "general")]
    public void LosEnlacesDeAntesSiguenLlegando(string id, string section) => Assert.Equal(section, SettingsPages.Section(id));

    [Fact]
    public void LaLetraYElTamanoVanEnAparienciaAntesDeLosTemas()
    {
        var looks = new SettingsPage("apariencia", "Apariencia", "", "Apariencia",
        [
            SettingsPages.Choice("Color", "palette", "Claupet"),
            SettingsPages.Caption(L.T("Temas")),
            new SettingsRow(RowKind.Input, "Tema nuevo", "tema-crear"),
        ]);
        var other = new SettingsPage("avisos", "Avisos", "", "Avisos", [SettingsPages.Switch("Sonido", "sound", true)]);
        var pages = new ConsoleText { Font = "Georgia", Scale = 1.1 }.With([looks, other]);

        var rows = pages[0].Rows;
        var font = rows.ToList().FindIndex(r => r.Key == ConsoleText.FontKey);
        Assert.True(font > 0 && font < rows.ToList().FindIndex(r => r.Text == L.T("Temas")));
        Assert.Equal("Georgia", rows[font].Value);
        Assert.Equal(L.T("{0} %", 110), rows.Single(r => r.Key == ConsoleText.ScaleKey).Value);
        Assert.All(rows.Where(r => r.Key.StartsWith("console-", StringComparison.Ordinal)), r => Assert.Equal(RowPlace.Console, r.Place));
        Assert.Same(other, pages[1]);
        // Sin letra elegida, la del tema; y la búsqueda de Ajustes las encuentra.
        Assert.Equal(L.T("La del tema"), new ConsoleText().With([looks])[0].Rows.Single(r => r.Key == ConsoleText.FontKey).Value);
        Assert.Contains(ConsoleSearch.Settings(pages), h => h.Name == L.T("Tamaño"));
    }

    [Fact]
    public void LaLetraYElTamanoSeGuardan()
    {
        var file = DataFolder.In("console-texto.json");
        try
        {
            new ConsoleText { Font = "Georgia", Scale = 1.25 }.Save();
            var read = ConsoleText.Load();
            Assert.Equal(("Georgia", 1.25), (read.Font, read.Scale));
            // Un tamaño tocado a mano queda en el más cercano.
            File.WriteAllText(file, """{"Font":"","Scale":1.4}""");
            read = ConsoleText.Load();
            Assert.Equal(((string?)null, 1.25), (read.Font, read.Scale));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void LaBusquedaSeAbreEncimaDelCampo() => Headless.Run(() =>
    {
        var field = new Border { Width = 186, Height = 36, Margin = new Thickness(80, 70, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var palette = new SearchPalette();
        var root = new Grid { Children = { field, palette } };
        var window = new Window { Width = 1000, Height = 700, Content = root };
        window.Show();
        Headless.Frame(window);
        try
        {
            palette.Open(Ink.For(true), "Buscar en Ajustes", [new SearchPick("", "Idioma", "General", () => { })], field);
            Dispatcher.UIThread.RunJobs();
            Headless.Frame(window);
            var card = Assert.IsType<Border>(palette.Child);
            Assert.Equal(HorizontalAlignment.Left, card.HorizontalAlignment);
            Assert.Equal(new Thickness(74, 64, 20, 20), card.Margin);
            Assert.True(card.Bounds.Width >= 460);

            // Sin campo (Ctrl+Shift+K), arriba y al centro, como siempre.
            palette.Close();
            palette.Open(Ink.For(true), "Buscar en Claupet", []);
            Assert.Equal(HorizontalAlignment.Center, card.HorizontalAlignment);
        }
        finally { window.Close(); }
    });
}
