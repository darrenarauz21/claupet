using System.Globalization;
using System.Text.Json;

namespace Claupet;

/// <summary>
/// Los idiomas de la app. El texto en español del código es la clave: L.T("Actualizar") da su traducción
/// en el idioma elegido (Core/Idiomas/&lt;id&gt;.json, dentro del ejecutable) o el mismo texto si es español o si
/// falta. Para otro idioma basta otro archivo, una entrada en Choices y su formato en Cultures. El idioma se fija al
/// abrir la app (Program llama a Use antes que nada); al cambiarlo en Ajustes, la app se reinicia.
/// </summary>
static class L
{
    /// <summary>Cada idioma por su código ISO 639-1 (el mismo que usan la voz, Whisper y las extensiones) y su nombre en ese idioma.</summary>
    public static readonly (string Id, string Label)[] Choices =
    [
        ("es", "Español"), ("en", "English"), ("pt", "Português (Brasil)"), ("fr", "Français"), ("de", "Deutsch"),
        ("ja", "日本語"), ("zh", "简体中文"),
    ];

    /// <summary>Las fechas, horas y números de cada idioma cuando no es el del sistema.</summary>
    static readonly Dictionary<string, string> Cultures = new()
    {
        ["es"] = "es", ["en"] = "en-US", ["pt"] = "pt-BR", ["fr"] = "fr-FR", ["de"] = "de-DE", ["ja"] = "ja-JP", ["zh"] = "zh-CN",
    };

    static Dictionary<string, string> _table = new();

    /// <summary>El código del idioma elegido (uno de Choices).</summary>
    public static string Language { get; private set; } = "es";

    public static bool IsSpanish => Language == "es";

    /// <summary>El nombre del idioma elegido, en su idioma.</summary>
    public static string Label => Choices.First(c => c.Id == Language).Label;

    /// <summary>El guardado en Ajustes o, sin elegir, el del sistema si la app lo tiene; si no, inglés.</summary>
    public static string Resolve(string? saved) => Resolve(saved, CultureInfo.CurrentUICulture);

    internal static string Resolve(string? saved, CultureInfo system)
    {
        if (Choices.Any(c => c.Id == saved)) return saved!;
        var code = system.TwoLetterISOLanguageName;
        return Choices.Any(c => c.Id == code) ? code : "en";
    }

    public static void Use(string? saved)
    {
        Language = Resolve(saved);
        _table = IsSpanish ? new() : Load(Language);
        // Fechas, horas y números en el idioma elegido; si es el del sistema, con sus formatos (12 o 24 h).
        var culture = CultureInfo.CurrentCulture.TwoLetterISOLanguageName == Language
            ? CultureInfo.CurrentCulture
            : CultureInfo.GetCultureInfo(Cultures[Language]);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    static Dictionary<string, string> Load(string language)
    {
        try
        {
            using var stream = typeof(L).Assembly.GetManifestResourceStream($"idiomas/{language}.json");
            return stream is null ? new() : JsonSerializer.Deserialize(stream, CompactJson.Default.DictionaryStringString) ?? new();
        }
        catch (Exception) { return new(); }
    }

    /// <summary>El texto en el idioma elegido.</summary>
    public static string T(string text) => _table.TryGetValue(text, out var translated) ? translated : text;

    /// <summary>
    /// El texto en cada idioma de la app (el español y sus traducciones, sin repetir): para reconocer algo que se guardó con
    /// otro idioma elegido. Lee los archivos de idioma cada vez: no es para algo que se llame seguido.
    /// </summary>
    public static IReadOnlyList<string> InEveryLanguage(string text) =>
        [.. Choices.Select(c => c.Id == "es" ? text : Load(c.Id).GetValueOrDefault(text, text)).Distinct(StringComparer.Ordinal)];

    /// <summary>Con valores, como string.Format: L.T("Reinicia en {0} min", minutos).</summary>
    public static string T(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(format), args);
}
