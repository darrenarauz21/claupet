using System.Globalization;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>Un tamaño de pantalla del Navegador: el ancho y el alto que ve la página, en píxeles CSS.</summary>
readonly record struct DeviceSize(int Width, int Height)
{
    /// <summary>El mismo tamaño girado (vertical u horizontal).</summary>
    public DeviceSize Rotated() => new(Height, Width);

    /// <summary>«390 × 844».</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Width} × {Height}");
}

/// <summary>
/// Cómo queda un tamaño de pantalla en el panel: el tamaño de la vista (en DIP del panel) y la escala con que se ve la
/// página (1: a tamaño real; 0,5: la vista mide la mitad y la página sigue viendo el ancho elegido).
/// </summary>
readonly record struct ViewportFit(double Width, double Height, double Zoom)
{
    /// <summary>Se achicó para caber en el panel.</summary>
    public bool Shrunk => Zoom < 0.9995;
}

/// <summary>
/// Los tamaños de pantalla del Navegador (Móvil, Tableta, Escritorio u otro escrito a mano) y cómo se acomodan en el
/// panel. Son ajustes de la interfaz, como los tamaños del escritorio de Canvas: no son datos de negocio.
/// </summary>
static partial class BrowserViewport
{
    /// <summary>Lo más chico y lo más grande que se acepta escrito a mano (por lado).</summary>
    public const int Min = 200, Max = 7680;

    /// <summary>
    /// El zoom más chico de WebView2 (el de Chromium): por debajo, la página no se achica más y el área se desplaza. Es
    /// también el de cuando Avalonia dibuja la página (WPE), para que se pueda leer.
    /// </summary>
    public const double MinZoom = 0.25;

    /// <summary>Los de siempre, en vertical (el de escritorio, en horizontal). El id va en el menú.</summary>
    public static readonly (string Id, DeviceSize Size)[] Presets =
    [
        ("phone", new DeviceSize(390, 844)),
        ("tablet", new DeviceSize(820, 1180)),
        ("desktop", new DeviceSize(1440, 900)),
    ];

    /// <summary>El de la lista con ese tamaño, en cualquiera de los dos sentidos; null si es otro.</summary>
    public static string? PresetOf(DeviceSize? size)
    {
        if (size is not { } s) return null;
        foreach (var (id, preset) in Presets)
            if (preset == s || preset == s.Rotated()) return id;
        return null;
    }

    /// <summary>«1280 × 800», «1280x800», «1280 X 800», «1280*800» o «1280 800», con «px» o sin él.</summary>
    [GeneratedRegex(@"^\s*(\d{1,6})\s*(?:px)?\s*(?:[x×X*]|\s)\s*(\d{1,6})\s*(?:px)?\s*$")]
    private static partial Regex Typed();

    /// <summary>Lo escrito en «Otro…»: el tamaño, o null si no lo es o un lado queda fuera de Min a Max.</summary>
    public static DeviceSize? Parse(string? text)
    {
        if (Typed().Match(text ?? "") is not { Success: true } match) return null;
        if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var height)) return null;
        return width is >= Min and <= Max && height is >= Min and <= Max ? new DeviceSize(width, height) : null;
    }

    /// <summary>
    /// Cómo se ve ese tamaño en un área de width × height (en DIP del panel): si cabe, tal cual; si no, achicado lo justo,
    /// nunca menos de minZoom (entonces no cabe y el área se desplaza: Overflows). pixelsPerDip: los píxeles de la pantalla
    /// por DIP del panel (la escala de la pantalla por el tamaño del texto de la Console). El zoom se ajusta para que el
    /// ancho caiga en píxeles enteros, así la página ve justo el ancho elegido. Sin área todavía (sin acomodar), tal cual.
    /// </summary>
    public static ViewportFit Fit(DeviceSize size, double width, double height, double pixelsPerDip, double minZoom = MinZoom)
    {
        if (!(pixelsPerDip > 0)) pixelsPerDip = 1;
        if (!(width > 0) || !(height > 0)) return new ViewportFit(size.Width, size.Height, 1);
        var zoom = Math.Min(1, Math.Min(width / size.Width, height / size.Height));
        if (zoom < 1)
        {
            var pixels = Math.Max(1, Math.Floor(size.Width * zoom * pixelsPerDip + 1e-9));
            zoom = Math.Max(pixels / (size.Width * pixelsPerDip), minZoom);
        }
        return new ViewportFit(size.Width * zoom, size.Height * zoom, zoom);
    }

    /// <summary>Ni achicada cabe en el área (con medio DIP de tolerancia por el redondeo).</summary>
    public static bool Overflows(ViewportFit fit, double width, double height) =>
        width > 0 && height > 0 && (fit.Width > width + 0.5 || fit.Height > height + 0.5);

    /// <summary>
    /// Donde el motor no deja achicar la página: la vista a tamaño real, recortada a lo que cabe (la página ve menos que lo
    /// elegido, Seen). Una vista nativa no se puede desplazar dentro del panel sin taparlo.
    /// </summary>
    public static ViewportFit Crop(DeviceSize size, double width, double height) =>
        !(width > 0) || !(height > 0)
            ? new ViewportFit(size.Width, size.Height, 1)
            : new ViewportFit(Math.Min(size.Width, Math.Floor(width)), Math.Min(size.Height, Math.Floor(height)), 1);

    /// <summary>Lo que ve la página con ese acomodo (en píxeles CSS): el tamaño elegido o, recortado, lo que entró.</summary>
    public static DeviceSize Seen(DeviceSize size, ViewportFit fit) =>
        fit.Shrunk ? size : new DeviceSize((int)Math.Min(size.Width, Math.Round(fit.Width)), (int)Math.Min(size.Height, Math.Round(fit.Height)));

    /// <summary>
    /// El zoom de WebView2 para que la página vea cssWidth en una vista de pixels de ancho: WebView2 dibuja cada píxel CSS
    /// con su escala (RasterizationScale) por el zoom, así que el zoom es pixels / (cssWidth × raster).
    /// </summary>
    public static double ZoomForPixels(int pixels, int cssWidth, double raster)
    {
        if (!(raster > 0)) raster = 1;
        return pixels <= 0 || cssWidth <= 0 ? 1 : pixels / (cssWidth * raster);
    }

    /// <summary>Lo más que se corrige el zoom medido (por las dos puntas): más allá, lo que se midió no es creíble.</summary>
    public const double CalibrationMax = 4;

    /// <summary>
    /// La corrección del zoom (macOS y WebKitGTK) después de medir el ancho que ve la página (seen) con el elegido (wanted):
    /// si ve más, hay que agrandar (el zoom divide el ancho). Con hasta 2 píxeles de diferencia (el redondeo, una barra de
    /// desplazamiento) queda como está; una medida sin sentido (cero, negativa) no cambia nada.
    /// </summary>
    public static double Calibrate(double current, double seen, int wanted)
    {
        if (!(current > 0) || !double.IsFinite(current)) current = 1;
        if (!(seen > 0) || !double.IsFinite(seen) || wanted <= 0 || Math.Abs(seen - wanted) <= 2) return current;
        return Math.Clamp(current * seen / wanted, 1 / CalibrationMax, CalibrationMax);
    }
}
