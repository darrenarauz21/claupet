using System.Drawing;
using Microsoft.Win32;

namespace Claupet;

/// <summary>
/// Marfil y gris cálido, con el acento de la paleta elegida en Ajustes (Arena, el color de Claupet, por defecto).
/// El acento pinta barras, interruptores, enlaces y la mascota.
/// </summary>
sealed record Theme
{
    public required bool Dark { get; init; }
    public required Color Background { get; init; }
    public required Color Raised { get; init; }
    public required Color Hover { get; init; }
    public required Color Border { get; init; }
    public required Color Text { get; init; }
    public required Color Secondary { get; init; }
    public required Color Tertiary { get; init; }
    public required Color Track { get; init; }
    public required Color Accent { get; init; }
    public required Color Danger { get; init; }
    public required Color Success { get; init; }
    public required Color Warn { get; init; }

    public static readonly Theme Light = new()
    {
        Dark = false,
        Background = Hex(0xFAF9F5), Raised = Hex(0xFFFFFF), Hover = Hex(0xF0EEE6), Border = Hex(0xE3E0D6),
        Text = Hex(0x1F1E1D), Secondary = Hex(0x5E5D59), Tertiary = Hex(0x8F8D86), Track = Hex(0xEAE7DE),
        Accent = Hex(0xA86F55), Danger = Hex(0xC6473B), Success = Hex(0x5E7A3A), Warn = Hex(0xB7791F),
    };

    public static readonly Theme DarkTheme = new()
    {
        Dark = true,
        Background = Hex(0x262624), Raised = Hex(0x343432), Hover = Hex(0x2E2E2C), Border = Hex(0x3D3D3A),
        Text = Hex(0xF5F4EF), Secondary = Hex(0xBFBDB5), Tertiary = Hex(0x8C8A83), Track = Hex(0x3A3936),
        Accent = Hex(0xBA8165), Danger = Hex(0xE0695C), Success = Hex(0x8FA46C), Warn = Hex(0xE0A84B),
    };

    /// <summary>Paletas del acento, cada una con su tono para el modo claro y para el oscuro.</summary>
    public static readonly (string Id, string Label, Color Light, Color Dark)[] Palettes =
    [
        ("arena", L.T("Arena"), Hex(0xA86F55), Hex(0xBA8165)),
        ("atardecer", L.T("Atardecer"), Hex(0xB35E78), Hex(0xD96C86)),
        ("terracota", L.T("Terracota"), Hex(0xD97757), Hex(0xD97757)),
        ("oceano", L.T("Océano"), Hex(0x2F7FC1), Hex(0x5BA3E0)),
        ("bosque", L.T("Bosque"), Hex(0x3F8A57), Hex(0x6DB283)),
        ("lavanda", L.T("Lavanda"), Hex(0x7E62C4), Hex(0xA48BE0)),
        ("rosa", L.T("Rosa"), Hex(0xC4507F), Hex(0xE07CA4)),
        ("grafito", L.T("Grafito"), Hex(0x6E6C66), Hex(0xA8A69E)),
    ];

    /// <summary>La paleta elegida (Id de Palettes); si no existe, la primera.</summary>
    public static string SelectedPalette { get; set; } = "arena";

    /// <summary>El tema propio elegido (su id en temas/); null: ninguno, y manda la paleta.</summary>
    public static string? SelectedCustom { get; set; }

    /// <summary>Sigue el modo de las aplicaciones de Windows.</summary>
    public static Theme Current
    {
        get
        {
            try
            {
                if (!OperatingSystem.IsWindows()) return ForDark(false);
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return ForDark(key?.GetValue("AppsUseLightTheme") is int light && light == 0);
            }
            catch (Exception) { return ForDark(false); }
        }
    }

    public static Theme ForDark(bool dark)
    {
        if (CustomThemes.Selected is { } custom)
        {
            var c = dark ? custom.Dark : custom.Light;
            return (dark ? DarkTheme : Light) with
            {
                Background = c.Background, Raised = c.Raised, Hover = c.Hover, Border = c.Border, Text = c.Text,
                Secondary = c.Secondary, Tertiary = c.Tertiary, Track = c.Track, Accent = c.Accent, Danger = c.Danger,
                Success = c.Success, Warn = c.Warn,
            };
        }
        return (dark ? DarkTheme : Light) with { Accent = PaletteAccent(dark) };
    }

    /// <summary>El acento de la paleta elegida, aunque mande un tema propio (el punto de color de la fila «Color»).</summary>
    public static Color PaletteAccent(bool dark)
    {
        var palette = Palettes.FirstOrDefault(p => p.Id == SelectedPalette);
        if (palette.Id is null) palette = Palettes[0];
        return dark ? palette.Dark : palette.Light;
    }

    public static string PaletteLabel(string id) => Palettes.FirstOrDefault(p => p.Id == id).Label ?? Palettes[0].Label;

    /// <summary>Lo que se elige en «Color»: solo las paletas (los temas propios van aparte, en sus tarjetas).</summary>
    public static IEnumerable<(string Id, string Label)> PaletteChoices() => Palettes.Select(p => (p.Id, p.Label));

    /// <summary>Lo que la mascota sabe poner por su nombre: las paletas y los temas propios («tema:&lt;id&gt;»).</summary>
    public static IEnumerable<(string Id, string Label)> Choices() =>
        PaletteChoices().Concat(CustomThemes.All().Select(t => (t.PaletteId, t.Name)));

    public Color For(double percent, string? severity = null) =>
        severity is "critical" or "exceeded" or "blocked" || percent >= 90 ? Danger : Accent;

    static Color Hex(int rgb) => Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
}
