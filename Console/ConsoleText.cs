namespace Claupet;

using System.Text.Json;

/// <summary>
/// La letra y el tamaño del texto de Claupet Console (Ajustes › Apariencia). Son de la Console, no de la bandeja: se
/// guardan aparte (console-texto.json) y sus filas las suma la Console a Apariencia. La letra va delante de la del tema
/// (Ink.ChosenFont); el tamaño agranda la ventana entera, como el zoom de un navegador (el texto tiene tamaños fijos en
/// cientos de lugares: agrandar solo el texto quedaba disparejo).
/// </summary>
sealed class ConsoleText
{
    /// <summary>La familia elegida; null: la del tema.</summary>
    public string? Font { get; set; }

    /// <summary>Cuánto se agranda (1: como viene); uno de Scales.</summary>
    public double Scale { get; set; } = 1;

    public static readonly double[] Scales = [0.9, 1, 1.1, 1.25];

    /// <summary>Las claves de sus filas: las atiende la Console (no van a la bandeja).</summary>
    public const string FontKey = "console-letra", ScaleKey = "console-tamano";

    static string FilePath => DataFolder.In("console-texto.json");

    public static ConsoleText Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize(File.ReadAllText(FilePath), CompactJson.Default.ConsoleText) is { } saved)
            {
                saved.Scale = Nearest(saved.Scale);
                if (saved.Font is { Length: 0 }) saved.Font = null;
                return saved;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new ConsoleText();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, CompactJson.Default.ConsoleText));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
    }

    /// <summary>El de Scales más cercano (un archivo tocado a mano no deja un tamaño raro).</summary>
    public static double Nearest(double scale) => Scales.MinBy(s => Math.Abs(s - scale));

    public static string ScaleLabel(double scale) => L.T("{0} %", Math.Round(scale * 100));

    public string FontLabel => Font ?? L.T("La del tema");

    /// <summary>
    /// Las secciones con la letra y el tamaño en Apariencia, antes de los temas (o al final, si no hay temas): así también
    /// las encuentra la búsqueda de Ajustes.
    /// </summary>
    public IReadOnlyList<SettingsPage> With(IReadOnlyList<SettingsPage> pages) => pages.Select(page =>
    {
        if (page.Id != Page) return page;
        var rows = page.Rows.ToList();
        var themes = rows.FindIndex(r => r.Kind == RowKind.Caption && r.Text == L.T("Temas"));
        rows.InsertRange(themes < 0 ? rows.Count : themes,
        [
            SettingsPages.Caption(L.T("Texto")),
            SettingsPages.Choice(L.T("Letra"), FontKey, FontLabel) with { Place = RowPlace.Console },
            SettingsPages.Choice(L.T("Tamaño"), ScaleKey, ScaleLabel(Scale)) with { Place = RowPlace.Console },
            SettingsPages.Note(L.T("Para toda Claupet Console: el tamaño agranda también los íconos. La Terminal tiene su propia letra para el código.")) with
            {
                Place = RowPlace.Console,
            },
        ]);
        return page with { Rows = rows };
    }).ToList();

    /// <summary>La sección donde van (SettingsPages.LooksPage).</summary>
    public const string Page = "apariencia";
}
