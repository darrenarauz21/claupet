using System.Text.Json;

namespace Claupet.Tests;

/// <summary>
/// Las narraciones con la voz de Claupet para las extensiones (Claupet.exe --narrate): un WAV por texto y, al lado, sus
/// palabras con tiempo. Las palabras son las del texto, una por una, aunque Whisper oiga otra cosa.
/// </summary>
public sealed class NarrationTests
{
    static HeardWord W(string text, double start, double end) => new(text, start, end);

    [Fact]
    public void LasPalabrasOidasDanSuTiempoALasDelTexto()
    {
        var times = Narration.Align(["Hola,", "Claupet."], [W(" hola", 0.1, 0.4), W(" Claupet", 0.5, 1.0)], 1.2);
        Assert.Equal([(0.1, 0.4), (0.5, 1.0)], times);
    }

    [Fact]
    public void LasQueNoSeOyenSeRepartenElHuecoEntreLasVecinas()
    {
        // «2026» suena «dos mil veintiséis»: no coincide; ocupa el hueco entre «año» y «empieza».
        var times = Narration.Align(["El", "año", "2026", "empieza"],
            [W("el", 0, 0.2), W("año", 0.2, 0.5), W("dos", 0.6, 0.8), W("mil", 0.8, 1.0), W("veintiséis", 1.0, 1.6), W("empieza", 1.7, 2.2)], 2.4);
        Assert.Equal((0.5, 1.7), times[2]);
        Assert.Equal((1.7, 2.2), times[3]);
    }

    [Fact]
    public void SiWhisperEstiraLaAnteriorLaQueFaltaNoQuedaSinDuracion()
    {
        // Pasó con la voz real: «pantalla» hasta el final de la frase y «principal.» sin oír.
        var times = Narration.Align(["la", "pantalla", "principal."], [W("la", 0, 0.2), W("pantalla", 0.2, 1.0)], 1.0);
        Assert.Equal((0, 0.2), times[0]);
        Assert.True(times[2].End - times[2].Start > 0.2);
        Assert.Equal(1.0, times[2].End, 3);
        Assert.Equal(times[1].End, times[2].Start);
    }

    [Fact]
    public void SinNadaOidoSeRepartePorElLargo()
    {
        var times = Narration.Align(["uno", "seis"], [], 7);
        Assert.Equal((0, 3), times[0]);
        Assert.Equal((3, 7), times[1]);
    }

    [Fact]
    public void LosTiemposVanEnOrdenAunqueWhisperSeEquivoque()
    {
        var times = Narration.Align(["a", "b"], [W("a", 0.5, 1.0), W("b", 0.8, 0.9)], 2);
        Assert.True(times[1].Start >= times[0].End);
        Assert.True(times[1].End >= times[1].Start);
    }

    [Fact]
    public void LosTrabajosMalArmadosDicenPorQue()
    {
        using var dir = new TempDir();
        string Problem(string json)
        {
            var file = Path.Combine(dir.Path, "trabajos.json");
            File.WriteAllText(file, json);
            return Assert.Throws<InvalidDataException>(() => Narration.ReadJobs(file)).Message;
        }
        Assert.Contains("jobs", Problem("{}"));
        Assert.Contains("text", Problem("""{ "jobs": [ { "out": "C:/a.wav" } ] }"""));
        Assert.Contains(".wav", Problem("""{ "jobs": [ { "text": "hola", "out": "a.wav" } ] }"""));
        Assert.Contains("X9", Problem("""{ "voice": "X9", "jobs": [ { "text": "hola", "out": "C:/a.wav" } ] }"""));
        Assert.Contains("klingon", Problem("""{ "language": "klingon", "jobs": [ { "text": "hola", "out": "C:/a.wav" } ] }"""));
    }

    [Fact]
    public void CadaTrabajoDejaSuAudioYSusPalabrasConLasDelTexto()
    {
        using var dir = new TempDir();
        var output = Path.Combine(dir.Path, "audio", "escena-1.wav");
        File.WriteAllText(Path.Combine(dir.Path, "trabajos.json"), JsonSerializer.Serialize(new
        {
            voice = "M1", language = "es",
            jobs = new[] { new { text = "Primera frase del video.\n\nSegunda escena, con 2 frases. Aquí va la otra.", @out = output } },
        }));
        var jobs = Narration.ReadJobs(Path.Combine(dir.Path, "trabajos.json"));
        const int Rate = 1000;
        var spoken = new List<string>();
        // Cada frase dura un segundo; Whisper oye las palabras, salvo el número.
        float[] Speak(string text, string voice, string language) { spoken.Add($"{voice}/{language}/{text}"); return new float[Rate]; }
        IReadOnlyList<HeardWord> Hear(short[] pcm, string language)
        {
            var words = Narration.Words(spoken[^1].Split('/', 3)[2]).Where(w => w != "2").ToArray();
            return [.. words.Select((w, i) => W(w, i * 0.9 / words.Length, (i + 1) * 0.9 / words.Length))];
        }
        var report = new StringWriter();

        Assert.Equal(0, Narration.Run(jobs, Rate, Speak, Hear, report));

        Assert.Equal(["M1/es/Primera frase del video.", "M1/es/Segunda escena, con 2 frases.", "M1/es/Aquí va la otra."], spoken);
        var line = JsonDocument.Parse(report.ToString()).RootElement;
        Assert.Equal((1, 1, "whisper"), (line.GetProperty("done").GetInt32(), line.GetProperty("of").GetInt32(), line.GetProperty("alineado").GetString()));
        // Tres segundos de voz, la pausa entre párrafos y la de entre frases.
        var seconds = 3 + Narration.ParagraphPause + Narration.SentencePause;
        Assert.Equal(seconds, line.GetProperty("seconds").GetDouble(), 3);
        Assert.Equal(44 + (int)(seconds * Rate) * 2, new FileInfo(output).Length);

        var json = JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(output, ".json"))).RootElement;
        Assert.Equal("claupet", json.GetProperty("motor").GetString());
        var words = json.GetProperty("words").EnumerateArray().ToList();
        // Las mismas palabras que el texto, en orden (el editor las compara una por una).
        Assert.Equal(Narration.Words(jobs[0].Text), words.Select(w => w.GetProperty("text").GetString()));
        var starts = words.Select(w => w.GetProperty("start").GetDouble()).ToList();
        Assert.Equal(starts.Order(), starts);
        // La segunda escena empieza después de la pausa entre párrafos.
        Assert.Equal(1 + Narration.ParagraphPause, starts[4], 3);
    }

    [Fact]
    public void SinWhisperLasPalabrasSeEstiman()
    {
        using var dir = new TempDir();
        var output = Path.Combine(dir.Path, "a.wav");
        var job = new Narration.Job("Hola de nuevo.", output, Path.ChangeExtension(output, ".json"), "F4", "es");
        Assert.Equal(0, Narration.Run([job], 1000, (_, _, _) => new float[2000], null, new StringWriter()));
        var json = JsonDocument.Parse(File.ReadAllText(job.Json)).RootElement;
        Assert.Equal("estimado", json.GetProperty("alineado").GetString());
        Assert.Equal(3, json.GetProperty("words").GetArrayLength());
    }
}
