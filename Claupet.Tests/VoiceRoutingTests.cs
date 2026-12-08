namespace Claupet.Tests;

/// <summary>
/// Los motores de voz por idioma: una extensión de texto a voz o de voz a texto dice en «languages» qué idiomas maneja, y
/// VoiceRouting la usa solo en esos; en los demás sigue lo integrado (la voz de Claupet, la del sistema o Whisper).
/// </summary>
public sealed class VoiceRoutingTests
{
    static string Voice(string id, string provides = "\"text-to-speech\"", string? languages = null) => $$"""
        {
          "schema": 1, "id": "{{id}}", "name": "Voz", "version": "1.0.0",
          "provides": [{{provides}}],
          "runtime": { "type": "process", "program": "node", "args": ["{package}/main.js"] }
          {{(languages is null ? "" : $", \"languages\": [{languages}]")}}
        }
        """;

    static ExtensionManifest Parsed(string json)
    {
        var (manifest, errors) = ExtensionManifest.Parse(json);
        Assert.True(manifest is not null, string.Join("\n", errors));
        return manifest!;
    }

    [Fact]
    public void LosIdiomasSeLeenSinRegionNiRepetidos()
    {
        Assert.Equal(["zh", "pt", "ja"], Parsed(Voice("voz.china", languages: "\"zh\", \"pt-BR\", \"ja\"")).Languages);
        Assert.Empty(Parsed(Voice("voz.todas")).Languages); // sin «languages»: todos

        static IReadOnlyList<string> Errors(string json) => ExtensionManifest.Parse(json).Errors;
        Assert.Contains(Errors(Voice("voz.mala", languages: "\"chino\"")), e => e.Contains("chino"));
        Assert.Contains(Errors(Voice("voz.doble", languages: "\"zh\", \"zh-CN\"")), e => e.Contains("zh"));
        // Solo las de voz declaran idiomas.
        Assert.NotEmpty(Errors(Voice("voz.asistente", "\"assistant\"", "\"zh\"")));
        Assert.NotNull(Parsed(Voice("voz.oido", "\"speech-to-text\"", "\"zh\"")));
    }

    [Fact]
    public void ParaHablarVaLaElegidaEnSusIdiomasYEnLosDemasLaDeClaupet()
    {
        var china = Parsed(Voice("voz.china", languages: "\"zh\""));
        var todas = Parsed(Voice("voz.todas"));
        var espanola = Parsed(Voice("voz.espanola", languages: "\"es\""));
        static string? Speaker(string language, ExtensionManifest? chosen, params ExtensionManifest[] others) =>
            VoiceRouting.Speaker(chosen, others, m => m, language)?.Id;

        // La elegida, en lo que declara; en lo demás, la voz de Claupet (null) si lo habla.
        Assert.Equal("voz.china", Speaker("zh", china));
        Assert.Null(Speaker("es", china));
        Assert.Equal("voz.china", Speaker("zh-CN", china));

        // Una sin «languages» lo dice todo, como antes.
        Assert.Equal("voz.todas", Speaker("es", todas));
        Assert.Equal("voz.todas", Speaker("zh", todas));

        // Sin elegir ninguna: otra encendida que declare el idioma, solo si la voz de Claupet no lo habla.
        Assert.Equal("voz.china", Speaker("zh", null, espanola, china));
        Assert.Null(Speaker("es", null, espanola, china)); // el español lo habla la voz de Claupet
        Assert.Null(Speaker("zh", null, todas)); // una sin «languages» no se elige sola: la voz del sistema
        Assert.Equal("voz.china", Speaker("zh", espanola, china)); // la elegida no lo dice: la que sí
    }

    [Fact]
    public async Task LaAppUsaLaExtensionSoloEnLosIdiomasQueDeclara()
    {
        await using var f = new ManagerFixture();
        var files = new[] { ("main.js", Repo.File("docs/extensiones/ejemplos/node/main.js")) };
        await f.InstallAsync(Voice("voz.china", "\"text-to-speech\", \"speech-to-text\"", "\"zh\""), files,
            ExtensionSlots.TextToSpeech, ExtensionSlots.SpeechToText);
        Assert.NotNull(ExtensionProviders.TextToSpeech(f.Manager, "zh"));
        Assert.Null(ExtensionProviders.TextToSpeech(f.Manager, "es")); // la voz de Claupet
        Assert.NotNull(ExtensionProviders.SpeechToText(f.Manager, "zh"));
        Assert.Null(ExtensionProviders.SpeechToText(f.Manager, "es")); // Whisper
        Assert.Equal(["zh"], f.Manager.SpokenLanguages());
    }

    [Fact]
    public void ParaEscucharVaLaElegidaEnSusIdiomasYEnLosDemasWhisper()
    {
        var japonesa = Parsed(Voice("oido.japones", "\"speech-to-text\"", "\"ja\""));
        Assert.Equal("oido.japones", VoiceRouting.Listener(japonesa, m => m, "ja")?.Id);
        Assert.Null(VoiceRouting.Listener(japonesa, m => m, "es"));
        Assert.Null(VoiceRouting.Listener<ExtensionManifest>(null, m => m, "ja"));
        var todas = Parsed(Voice("oido.todo", "\"speech-to-text\""));
        Assert.Equal("oido.todo", VoiceRouting.Listener(todas, m => m, "fr")?.Id);
    }

    [Fact]
    public void LosIdiomasDeLaVozSeMuestranConSuNombre()
    {
        Assert.Contains("中文", ExtensionsPanel.VoiceLanguages(Parsed(Voice("voz.china", languages: "\"zh\""))));
        Assert.Equal(L.T("Todos"), ExtensionsPanel.VoiceLanguages(Parsed(Voice("voz.todas"))));
        Assert.Null(ExtensionsPanel.VoiceLanguages(Parsed(Voice("voz.asistente", "\"assistant\""))));
    }
}
