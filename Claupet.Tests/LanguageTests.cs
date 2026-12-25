using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Claupet.Tests;

/// <summary>
/// Los idiomas de la app: cada uno trae su archivo dentro del ejecutable, con las mismas frases que el inglés y los mismos
/// huecos ({0}, {1:N0}…), y sin elegir ninguno se usa el del sistema si la app lo tiene.
/// </summary>
public sealed class LanguageTests
{
    static Dictionary<string, string> Table(string id)
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream($"idiomas/{id}.json");
        Assert.True(stream is not null, $"falta idiomas/{id}.json dentro del ejecutable");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream!)!;
    }

    /// <summary>El número de cada hueco; su formato puede cambiar con el idioma («d 'de' MMMM» y «MMMM d»).</summary>
    static readonly Regex Hole = new(@"\{\d+(?=[:,}])");

    static string[] Holes(string text) => Hole.Matches(text).Select(m => m.Value).Order(StringComparer.Ordinal).ToArray();

    public static TheoryData<string> Translated() => new(L.Choices.Select(c => c.Id).Where(id => id != "es"));

    [Theory]
    [MemberData(nameof(Translated))]
    public void CadaIdiomaTraduceLoMismoQueElInglesConSusHuecos(string id)
    {
        var english = Table("en");
        var table = Table(id);
        Assert.Empty(english.Keys.Except(table.Keys)); // nada sin traducir
        Assert.Empty(table.Keys.Except(english.Keys)); // nada de más
        foreach (var (key, text) in table)
        {
            Assert.False(string.IsNullOrWhiteSpace(text), $"{id}: «{key}» está vacía");
            Assert.True(Holes(key).SequenceEqual(Holes(text)), $"{id}: «{key}» cambió sus huecos: «{text}»");
        }
    }

    /// <summary>
    /// Una frase repetida en un archivo de idioma: al leerlo gana la última, así que la de arriba sobra y confunde al
    /// traducir (dos uniones de ramas que agregan la misma frase la dejan dos veces).
    /// </summary>
    [Theory]
    [MemberData(nameof(Translated))]
    public void NingunIdiomaRepiteUnaFrase(string id)
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream($"idiomas/{id}.json");
        Assert.NotNull(stream);
        using var document = JsonDocument.Parse(stream!);
        var repeated = document.RootElement.EnumerateObject().GroupBy(p => p.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(repeated.Count == 0, $"{id}: frases repetidas: {string.Join(" | ", repeated)}");
    }

    /// <summary>Los estados de una tarea que el modelo escribe de vuelta: Plan los entiende en español o en inglés, no traducidos.</summary>
    static readonly (string Spanish, string English)[] PlanStates =
        [("«hecho»", "done"), ("«revision»", "review"), ("«bloqueado»", "blocked"), ("«en-curso»", "in-progress")];

    static readonly Regex ToolName = new(@"\b[a-z]+(?:_[a-z]+)+\b");

    [Theory]
    [MemberData(nameof(Translated))]
    public void LoQueElModeloEscribeDeVueltaNoSeTraduce(string id)
    {
        var english = Table("en");
        foreach (var (key, text) in Table(id))
        {
            // Las herramientas (plan_update, canvas_edit…) se llaman igual en todos los idiomas.
            foreach (var tool in ToolName.Matches(english[key]).Select(m => m.Value))
                Assert.True(text.Contains(tool, StringComparison.Ordinal), $"{id}: «{key}» perdió {tool}: «{text}»");
            foreach (var (spanish, inEnglish) in PlanStates.Where(s => key.Contains(s.Spanish, StringComparison.Ordinal)))
                Assert.True(text.Contains(spanish.Trim('«', '»'), StringComparison.Ordinal) || text.Contains(inEnglish, StringComparison.Ordinal),
                    $"{id}: «{key}» tradujo el estado {spanish}: «{text}»");
        }
    }

    public static TheoryData<string> All() => new(L.Choices.Select(c => c.Id));

    [Theory]
    [MemberData(nameof(All))]
    public void CadaIdiomaTraeSusTerminosConLasMismasSecciones(string id)
    {
        static string[] Sections(string text) =>
            text.Split('\n').Select(l => l.Trim()).Where(l => Regex.IsMatch(l, @"^\d+\. ")).Select(l => l.Split('.')[0]).ToArray();
        var text = Terms.Read(id);
        Assert.False(string.IsNullOrWhiteSpace(text), $"faltan los términos en {id}");
        Assert.Equal(Sections(Terms.Read("es")!), Sections(text!));
        Assert.Contains("github.com/darrenarauz21/claupet", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("es", "es")]
    [InlineData("en", "en")]
    [InlineData("pt", "pt-BR")]
    [InlineData("fr", "fr")]
    [InlineData("de", "de")]
    [InlineData("ja", "ja")]
    [InlineData("zh", "zh-CN")]
    [InlineData("ko", "en")] // uno que ipwho.is no tiene
    public void LaCiudadSePideEnElIdiomaQueIpwhoTiene(string language, string expected) =>
        Assert.Equal(expected, WeatherService.IpWhoLanguage(language));

    [Theory]
    [InlineData(null, "es-PA", "es")]
    [InlineData(null, "pt-BR", "pt")]
    [InlineData(null, "pt-PT", "pt")]
    [InlineData(null, "fr-CA", "fr")]
    [InlineData(null, "de-AT", "de")]
    [InlineData(null, "ja-JP", "ja")]
    [InlineData(null, "zh-CN", "zh")]
    [InlineData(null, "ko-KR", "en")] // sin el suyo, inglés
    [InlineData("de", "es-PA", "de")] // lo elegido manda
    [InlineData("xx", "fr-FR", "fr")] // uno que ya no existe: el del sistema
    public void SinElegirSeUsaElDelSistemaSiLaAppLoTiene(string? saved, string system, string expected) =>
        Assert.Equal(expected, L.Resolve(saved, CultureInfo.GetCultureInfo(system)));
}
