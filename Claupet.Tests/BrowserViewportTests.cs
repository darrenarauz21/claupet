using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using A = Avalonia.Controls;
using Point = Avalonia.Point;

namespace Claupet.Tests;

/// <summary>
/// Los tamaños de pantalla del Navegador: los de la lista, lo que se escribe en «Otro…», girar y cómo se acomoda en el
/// panel (achicada lo justo para caber, en píxeles enteros, nunca menos que el mínimo de WebView2; recortada si el motor no
/// deja achicar) y el zoom que se le pide a cada motor. La vista web de verdad no se prueba aquí: solo la cuenta.
/// </summary>
public sealed class BrowserViewportTests
{
    [Fact]
    public void LosDeLaListaSonMovilTabletaYEscritorio()
    {
        Assert.Equal(
            [("phone", new DeviceSize(390, 844)), ("tablet", new DeviceSize(820, 1180)), ("desktop", new DeviceSize(1440, 900))],
            BrowserViewport.Presets);
        Assert.Equal("phone", BrowserViewport.PresetOf(new DeviceSize(390, 844)));
        Assert.Equal("phone", BrowserViewport.PresetOf(new DeviceSize(844, 390))); // girado, sigue siendo el móvil
        Assert.Equal("desktop", BrowserViewport.PresetOf(new DeviceSize(900, 1440)));
        Assert.Null(BrowserViewport.PresetOf(new DeviceSize(1280, 800)));
        Assert.Null(BrowserViewport.PresetOf(null));
    }

    [Fact]
    public void GirarCambiaElAnchoPorElAltoYDosVecesVuelve()
    {
        var phone = new DeviceSize(390, 844);
        Assert.Equal(new DeviceSize(844, 390), phone.Rotated());
        Assert.Equal(phone, phone.Rotated().Rotated());
        Assert.Equal("390 × 844", phone.ToString());
    }

    [Theory]
    [InlineData("1280 × 800", 1280, 800)]
    [InlineData("1280x800", 1280, 800)]
    [InlineData("1280 X 800", 1280, 800)]
    [InlineData("1280*800", 1280, 800)]
    [InlineData("1280 800", 1280, 800)]
    [InlineData("  390px × 844px ", 390, 844)]
    [InlineData("200 × 7680", 200, 7680)]
    public void SeLeeElAnchoPorElAlto(string text, int width, int height) =>
        Assert.Equal(new DeviceSize(width, height), BrowserViewport.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("grande")]
    [InlineData("1280")]
    [InlineData("1280 × 800 × 2")]
    [InlineData("-1280 × 800")]
    [InlineData("1280,5 × 800")]
    [InlineData("199 × 800")] // más chico que el mínimo
    [InlineData("1280 × 7681")] // más grande que el máximo
    [InlineData("1280 × 9999999")]
    public void LoQueNoEsUnTamanoNoSeUsa(string? text) => Assert.Null(BrowserViewport.Parse(text));

    [Fact]
    public void SiCabeSeVeATamanoReal()
    {
        var fit = BrowserViewport.Fit(new DeviceSize(390, 844), 900, 900, 1.5);
        Assert.Equal(new ViewportFit(390, 844, 1), fit);
        Assert.False(fit.Shrunk);
        Assert.False(BrowserViewport.Overflows(fit, 900, 900));
    }

    [Theory]
    [InlineData(1440, 900, 720, 2000, 0.5)] // no cabe a lo ancho
    [InlineData(390, 844, 1000, 422, 0.5)] // no cabe a lo alto
    public void SiNoCabeSeAchicaLoJusto(int width, int height, double areaWidth, double areaHeight, double zoom)
    {
        var fit = BrowserViewport.Fit(new DeviceSize(width, height), areaWidth, areaHeight, 1);
        Assert.Equal(zoom, fit.Zoom, 6);
        Assert.Equal(width * zoom, fit.Width, 6);
        Assert.Equal(height * zoom, fit.Height, 6);
        Assert.True(fit.Shrunk);
        Assert.False(BrowserViewport.Overflows(fit, areaWidth, areaHeight));
    }

    [Theory]
    [InlineData(999, 1.25)]
    [InlineData(1001, 1.5)]
    [InlineData(777, 1.75)]
    [InlineData(613.3, 2)]
    public void AchicadaMideUnAnchoDePixelesEnterosYCabe(double area, double pixelsPerDip)
    {
        var fit = BrowserViewport.Fit(new DeviceSize(1440, 900), area, 5000, pixelsPerDip);
        var pixels = fit.Width * pixelsPerDip;
        Assert.Equal(Math.Round(pixels), pixels, 6);
        Assert.True(fit.Width <= area);
        Assert.Equal(fit.Width / 1440, fit.Zoom, 9);
    }

    [Fact]
    public void NuncaMenosQueElMinimoDeWebView2YEntoncesSeDesplaza()
    {
        var desktop = new DeviceSize(1440, 900);
        var fit = BrowserViewport.Fit(desktop, 200, 200, 1);
        Assert.Equal(BrowserViewport.MinZoom, fit.Zoom);
        Assert.Equal(new ViewportFit(360, 225, 0.25), fit);
        Assert.True(BrowserViewport.Overflows(fit, 200, 200));

        // Una vista nativa que no se puede recortar (macOS, WebKitGTK) se achica lo que haga falta: siempre cabe.
        var native = BrowserViewport.Fit(desktop, 200, 200, 1, minZoom: 0);
        Assert.False(BrowserViewport.Overflows(native, 200, 200));
        Assert.Equal(200, native.Width, 6);
    }

    [Fact]
    public void SinLugarTodaviaSeVeATamanoReal()
    {
        Assert.Equal(new ViewportFit(390, 844, 1), BrowserViewport.Fit(new DeviceSize(390, 844), 0, 0, 1));
        Assert.Equal(new ViewportFit(390, 844, 1), BrowserViewport.Fit(new DeviceSize(390, 844), -24, 300, double.NaN));
    }

    [Fact]
    public void DondeNoSePuedeAchicarSeRecortaYLaPaginaVeMenos()
    {
        var desktop = new DeviceSize(1440, 900);
        var crop = BrowserViewport.Crop(desktop, 1000.7, 500);
        Assert.Equal(new ViewportFit(1000, 500, 1), crop);
        Assert.Equal(new DeviceSize(1000, 500), BrowserViewport.Seen(desktop, crop));

        // Si cabe, ve lo elegido; achicada también (el zoom no cambia lo que ve).
        Assert.Equal(desktop, BrowserViewport.Seen(desktop, BrowserViewport.Crop(desktop, 2000, 2000)));
        Assert.Equal(desktop, BrowserViewport.Seen(desktop, BrowserViewport.Fit(desktop, 720, 450, 1)));
    }

    [Theory]
    [InlineData(585, 390, 1.5, 1)] // a tamaño real en una pantalla al 150 %
    [InlineData(900, 1440, 1.25, 0.5)] // la mitad de los píxeles: la página sigue viendo 1440
    [InlineData(1950, 390, 2.5, 2)] // la Console con el texto más grande: la vista mide más
    [InlineData(390, 390, 0, 1)] // sin escala conocida, la de 100 %
    [InlineData(0, 390, 1, 1)] // sin ventana todavía, sin zoom
    public void ElZoomDeWebView2SaleDeLosPixelesYSuEscala(int pixels, int css, double raster, double zoom) =>
        Assert.Equal(zoom, BrowserViewport.ZoomForPixels(pixels, css, raster), 9);

    [Theory]
    [InlineData(1, 585, 390, 1.5)] // la página ve más ancho: se agranda el zoom
    [InlineData(1.5, 260, 390, 1)] // se pasó: vuelve
    [InlineData(1, 391, 390, 1)] // un píxel (el redondeo): queda
    [InlineData(1, 388, 390, 1)] // dos (una barra de desplazamiento angosta): queda
    [InlineData(1, 0, 390, 1)] // una medida sin sentido no cambia nada
    [InlineData(1, -5, 390, 1)]
    [InlineData(1, 99999, 390, BrowserViewport.CalibrationMax)] // nunca más que el tope
    [InlineData(1, 1, 390, 1 / BrowserViewport.CalibrationMax)]
    [InlineData(double.NaN, 390, 390, 1)]
    public void LaCorreccionDelZoomSaleDeLoQueVeLaPagina(double current, double seen, int wanted, double expected) =>
        Assert.Equal(expected, BrowserViewport.Calibrate(current, seen, wanted), 9);

    // ── La barra de la pestaña (sin vista web) ────────────────────────────────────────────

    [Fact]
    public void LaBarraMuestraElTamanoYGirarloLoCambia() => Headless.Run(() =>
    {
        var pane = new BrowserPane(new TerminalProjects(), () => null);
        pane.SetInk(Ink.For(true));
        var window = new A.Window { Width = 1100, Height = 700, Content = pane };
        window.Show();
        Headless.Frame(window);
        IEnumerable<A.Border> Buttons(string tip) => pane.GetVisualDescendants().OfType<A.Border>().Where(b => A.ToolTip.GetTip(b) as string == tip);
        IEnumerable<string?> Texts() => pane.GetLogicalDescendants().OfType<A.TextBlock>().Select(t => t.Text);

        // Ajustada al panel: el botón del tamaño, sin medidas ni girar.
        Assert.Single(Buttons(L.T("Tamaño de pantalla")));
        Assert.Empty(Buttons(L.T("Girar")));
        Assert.Null(pane.Device);

        pane.SetDevice(new DeviceSize(390, 844));
        Headless.Frame(window);
        Assert.Contains("390 × 844", Texts());
        var rotate = Buttons(L.T("Girar")).Single();
        var center = rotate.TranslatePoint(new Point(rotate.Bounds.Width / 2, rotate.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Headless.Frame(window);
        Assert.Equal(new DeviceSize(844, 390), pane.Device);
        Assert.Contains("844 × 390", Texts());

        // De vuelta a ajustar al panel: sin medidas.
        pane.SetDevice(null);
        Headless.Frame(window);
        Assert.DoesNotContain("844 × 390", Texts());
        Assert.Null(pane.Fitted);
        Assert.Empty(pane.GetVisualDescendants().OfType<A.NativeWebView>());
        window.Close();
    });

    [Fact]
    public void ElTamanoSeAcomodaAlLugarQueHay() => Headless.Run(() =>
    {
        var pane = new BrowserPane(new TerminalProjects(), () => null);
        var window = new A.Window { Width = 800, Height = 700, Content = pane };
        window.Show();
        Headless.Frame(window);
        pane.SetDevice(new DeviceSize(1440, 900));
        Headless.Frame(window);
        // Sin motor todavía se supone que se puede achicar: cabe en el ancho del panel, menos sus márgenes.
        var fit = Assert.IsType<ViewportFit>(pane.Fitted);
        Assert.True(fit.Shrunk);
        Assert.True(fit.Width < 800);

        // Más ancha, cabe a tamaño real.
        window.Width = 1700;
        window.Height = 1200;
        Headless.Frame(window);
        Assert.Equal(new ViewportFit(1440, 900, 1), pane.Fitted);
        window.Close();
    });
}
