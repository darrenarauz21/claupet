namespace Claupet;

using Avalonia;

/// <summary>Dónde va el Navegador de la Console: al lado de la sección, debajo de ella o en su propia ventana.</summary>
enum BrowserPlace { Beside, Below, Window }

/// <summary>
/// Las medidas del Navegador, sin ventana (así se prueban solas): su ancho al lado de la sección, su alto debajo de ella
/// y dónde abre la ventana aparte. En una ventana angosta (o baja), donde no caben los mínimos de los dos, se reparten el
/// espacio a la mitad: ninguno queda sin lugar.
/// </summary>
static class BrowserLayout
{
    /// <summary>Lo que le queda, como mínimo, a la sección al lado del Navegador.</summary>
    public const double SectionBeside = 320;
    /// <summary>Lo que le queda, como mínimo, a la sección encima del Navegador.</summary>
    public const double SectionAbove = 180;

    /// <summary>El ancho al lado de la sección: el pedido, sin quitarle a la sección lo suyo. available: el ancho para los dos.</summary>
    public static double BesideWidth(double wanted, double available) =>
        Share(wanted, available, TerminalProjects.BrowserMin, TerminalProjects.BrowserMax, SectionBeside);

    /// <summary>El alto debajo de la sección: el pedido, sin quitarle a la sección lo suyo. available: el alto para los dos.</summary>
    public static double BelowHeight(double wanted, double available) =>
        Share(wanted, available, TerminalProjects.BrowserMinHeight, TerminalProjects.BrowserMaxHeight, SectionAbove);

    static double Share(double wanted, double available, double min, double max, double section)
    {
        if (available <= 0) return Math.Clamp(wanted, min, max); // todavía sin acomodar
        var least = Math.Min(min, available / 2);
        var most = Math.Max(least, Math.Min(max, available - section));
        return Math.Clamp(wanted, least, most);
    }

    /// <summary>La posición guardada (beside, below o window); otra cosa, al lado.</summary>
    public static BrowserPlace Parse(string? name) => name switch
    {
        "below" => BrowserPlace.Below,
        "window" => BrowserPlace.Window,
        _ => BrowserPlace.Beside,
    };

    public static string Name(BrowserPlace place) => place switch
    {
        BrowserPlace.Below => "below",
        BrowserPlace.Window => "window",
        _ => "beside",
    };

    /// <summary>Dónde vuelve dentro de la Console («Volver al panel»): al lado o abajo, nunca a la ventana.</summary>
    public static BrowserPlace Docked(string? name) => Parse(name) == BrowserPlace.Below ? BrowserPlace.Below : BrowserPlace.Beside;

    /// <summary>
    /// La franja de arriba de la ventana (su barra, por donde se toma para moverla) y lo que tiene que verse de ella en
    /// alguna pantalla para poder tomarla.
    /// </summary>
    const int BandHeight = 40, GrabWidth = 120, GrabHeight = 16;

    /// <summary>
    /// Dónde abre la ventana aparte (en píxeles de la pantalla): donde quedó, si su franja de arriba se ve en alguna de las
    /// pantallas (screens: sus áreas de trabajo). Si no (ese monitor ya no está o cambió la disposición), en la primera de
    /// la lista, centrada y achicada para que quepa. Sin pantallas, como quedó.
    /// </summary>
    public static PixelRect OnScreen(PixelRect saved, IReadOnlyList<PixelRect> screens)
    {
        if (screens.Count == 0) return saved;
        var band = new PixelRect(saved.X, saved.Y, saved.Width, Math.Min(saved.Height, BandHeight));
        foreach (var screen in screens)
        {
            var seen = screen.Intersect(band);
            if (seen.Width >= Math.Min(GrabWidth, band.Width) && seen.Height >= Math.Min(GrabHeight, band.Height)) return saved;
        }
        var area = screens[0];
        var width = Math.Min(saved.Width, area.Width);
        var height = Math.Min(saved.Height, area.Height);
        return new PixelRect(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
    }
}
