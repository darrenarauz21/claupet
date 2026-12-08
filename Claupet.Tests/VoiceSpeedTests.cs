namespace Claupet.Tests;

/// <summary>
/// Que la voz responda antes: la respuesta se corta en frases mientras llega (SpeechFeed), la espera al callar se elige
/// (VoicePauses) y cada pregunta por voz deja cuánto tardó cada etapa (VoiceTimings).
/// </summary>
public sealed class VoiceSpeedTests
{
    static List<string> Feed(params string[] pieces)
    {
        var feed = new SpeechFeed();
        var said = new List<string>();
        foreach (var piece in pieces) said.AddRange(feed.Push(piece));
        said.AddRange(feed.Flush());
        return said;
    }

    [Fact]
    public void LaRespuestaSaleFraseAFraseMientrasLlega()
    {
        var feed = new SpeechFeed();
        Assert.Empty(feed.Push("Hoy en Madrid hace bastante sol"));
        // La frase está completa cuando llega el espacio después del punto.
        Assert.Equal(["Hoy en Madrid hace bastante sol y unos 18 grados."], feed.Push(" y unos 18 grados. Mañana"));
        Assert.True(feed.Spoke);
        Assert.Equal(["Mañana llueve <laugh> así que lleva paraguas."], feed.Push(" llueve <laugh> así que lleva paraguas.").Concat(feed.Flush()));
    }

    [Fact]
    public void NoSeCortaEnNumerosNiEnFrasesMuyCortas()
    {
        // «3.5» no corta; «Sí.» es muy corta y se junta con la siguiente.
        Assert.Equal(["Sí. La versión 3.5 trae el modo oscuro y la isla nueva."], Feed("Sí. La versión 3.5 trae ", "el modo oscuro y la isla nueva."));
    }

    [Fact]
    public void ConUnaMarcaNoSeLeeMientrasLlega()
    {
        var feed = new SpeechFeed();
        Assert.Empty(feed.Push("  [ACCION] {\"accion\": \"volumen\"}\nListo, ya subí el volumen. "));
        Assert.True(feed.Off);
        Assert.Empty(feed.Flush());
        Assert.False(feed.Spoke);
    }

    [Fact]
    public void ElCodigoNoSeLee()
    {
        Assert.Equal(["Así se imprime un saludo en Python:", "Con eso ya aparece en la consola."],
            Feed("Así se imprime un saludo en Python:\n```py\nprint('hola')\n", "```\nCon eso ya aparece en la consola."));
    }

    [Fact]
    public void EnJaponesYChinoSeCortaAntes()
    {
        Assert.Equal(["今日はとても良い天気です。", "明日は雨が降ります。"], Feed("今日はとても良い天気です。明日は雨が降ります。"));
    }

    [Fact]
    public void LaEsperaAlCallarSeElige()
    {
        Assert.Equal(1000, VoicePauses.Ms(VoicePauses.Short));
        Assert.Equal(1800, VoicePauses.Ms(VoicePauses.Normal));
        Assert.Equal(2600, VoicePauses.Ms(VoicePauses.Long));
        Assert.Equal(1800, VoicePauses.Ms("otra")); // una que ya no existe: la normal
        Assert.Equal(3, VoicePauses.Choices().Count());
    }

    [Fact]
    public void CadaPreguntaPorVozDejaCuantoTardoCadaEtapa()
    {
        using var dir = new TempDir();
        var (clock, path) = (VoiceTimings.Clock, VoiceTimings.LogPath);
        try
        {
            long now = 0;
            VoiceTimings.Clock = () => now;
            VoiceTimings.LogPath = dir["tiempos-voz.log"];

            VoiceTimings.Mark(VoiceTimings.Text); // sin empezar con el micrófono no cuenta
            VoiceTimings.End();
            Assert.False(File.Exists(VoiceTimings.LogPath));

            VoiceTimings.Begin(1000);
            now = 1200; VoiceTimings.Mark(VoiceTimings.Text);
            now = 3000; VoiceTimings.Mark(VoiceTimings.FirstWord);
            now = 3100; VoiceTimings.Mark(VoiceTimings.FirstWord); // la primera vez es la que cuenta
            now = 3900; VoiceTimings.Mark(VoiceTimings.Voice);
            VoiceTimings.End();
            var line = Assert.Single(VoiceTimings.Last(10));
            Assert.EndsWith("espera al callar 1000 ms · texto 1200 ms · primera palabra 3000 ms · voz 3900 ms", line);

            VoiceTimings.Begin(1800);
            VoiceTimings.Cancel(); // no se entendió nada: no deja línea
            VoiceTimings.End();
            Assert.Single(VoiceTimings.Last(10));
        }
        finally { (VoiceTimings.Clock, VoiceTimings.LogPath) = (clock, path); }
    }
}
