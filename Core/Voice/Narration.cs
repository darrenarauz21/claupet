using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>Una palabra que Whisper oyó, con su inicio y su fin en segundos.</summary>
sealed record HeardWord(string Text, double Start, double End);

/// <summary>
/// Narraciones con la voz de Claupet para las extensiones (Claupet.exe --narrate trabajos.json): cada texto como WAV y,
/// al lado, un JSON con sus palabras y el tiempo de cada una. Las palabras son las del texto, una por una (lo que espera
/// un editor que corta por palabra); Whisper dice dónde cae cada una y las que no reconoce se reparten entre las vecinas.
/// Sin el modelo de Whisper, el tiempo de cada frase se reparte por el largo de sus palabras.
/// Corre en su propio proceso: no hace falta la bandeja abierta ni la API local.
/// </summary>
static class Narration
{
    /// <summary>El silencio entre párrafos (un párrafo es una escena) y entre frases de un mismo párrafo.</summary>
    public const double ParagraphPause = 0.6, SentencePause = 0.12;

    /// <summary>Lo mínimo que dura una palabra que Whisper no ubicó, en segundos.</summary>
    const double MinWord = 0.12;

    /// <summary>El modo de Claupet.exe que las hace.</summary>
    public const string Flag = "--narrate";

    /// <summary>El JSON con sangría y las tildes como tales (lo lee también una persona).</summary>
    static readonly JsonSerializerOptions Readable = new()
    {
        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>La línea que se escribe cuando no se pudo empezar.</summary>
    public static string Error(string message) => new JsonObject { ["error"] = message }.ToJsonString();

    /// <summary>Un trabajo: el texto, dónde va el WAV, dónde su JSON (si no, junto al WAV) y la voz.</summary>
    public sealed record Job(string Text, string Out, string Json, string Voice, string Language);

    /// <summary>
    /// Lee el archivo de trabajos: { "voice": "F4", "language": "es", "jobs": [ { "text": "…", "out": "C:/…/escena.wav",
    /// "json": "…" } ] }. voice y language valen para todos, salvo que un trabajo diga otro. Lanza
    /// InvalidDataException con el motivo si algo no sirve.
    /// </summary>
    public static List<Job> ReadJobs(string file)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(File.ReadAllText(file)).RootElement; }
        catch (Exception ex) when (ex is JsonException or IOException) { throw new InvalidDataException($"No pude leer «{file}»: {ex.Message}"); }
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("jobs", out var list) || list.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Falta la lista «jobs».");
        var jobs = new List<Job>();
        foreach (var item in list.EnumerateArray())
        {
            var n = jobs.Count + 1;
            var text = Json.Str(item, "text") ?? "";
            if (text.Trim().Length == 0) throw new InvalidDataException($"El trabajo {n} no tiene «text».");
            var output = Json.Str(item, "out") ?? "";
            if (!Path.IsPathFullyQualified(output) || !output.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"El trabajo {n}: «out» debe ser una ruta completa terminada en .wav.");
            var json = Json.Str(item, "json") ?? Path.ChangeExtension(output, ".json");
            if (!Path.IsPathFullyQualified(json)) throw new InvalidDataException($"El trabajo {n}: «json» debe ser una ruta completa.");
            var voice = Json.Str(item, "voice") ?? Json.Str(root, "voice") ?? ClaupetVoices.Female;
            if (!ClaupetVoices.IsClaupet(voice)) throw new InvalidDataException($"El trabajo {n}: la voz «{voice}» no existe (F4 o M1).");
            string language;
            try { language = HostVoice.Language(Json.Str(item, "language") ?? Json.Str(root, "language")); }
            catch (ArgumentException ex) { throw new InvalidDataException($"El trabajo {n}: {ex.Message}"); }
            jobs.Add(new Job(text, output, json, voice, language));
        }
        if (jobs.Count == 0) throw new InvalidDataException("La lista «jobs» está vacía.");
        return jobs;
    }

    /// <summary>Los párrafos del texto (separados por una línea en blanco).</summary>
    public static string[] Paragraphs(string text) =>
        [.. Regex.Split(text.Trim(), @"\n\s*\n+").Select(p => p.Trim()).Where(p => p.Length > 0)];

    /// <summary>Las palabras de un texto como las cuenta el editor: lo que hay entre espacios.</summary>
    public static string[] Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Para comparar palabras: sin mayúsculas, sin tildes y sin signos.</summary>
    public static string Normalize(string word)
    {
        var plain = new StringBuilder();
        foreach (var c in word.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) plain.Append(c);
        return plain.ToString();
    }

    /// <summary>
    /// El inicio y el fin (en segundos, dentro de una frase que dura duration) de cada palabra del texto. heard: lo que
    /// oyó Whisper; las palabras que coinciden (en orden) toman su tiempo y las demás se reparten, por su largo, el hueco
    /// entre las que sí. Sin nada oído, toda la frase se reparte así.
    /// </summary>
    public static (double Start, double End)[] Align(IReadOnlyList<string> words, IReadOnlyList<HeardWord> heard, double duration)
    {
        var times = new (double Start, double End)[words.Count];
        var matched = new bool[words.Count];
        var a = words.Select(Normalize).ToArray();
        var b = heard.Select(h => Normalize(h.Text)).ToArray();
        // La subsecuencia común más larga: qué palabra del texto es cuál de las oídas.
        var lcs = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
            for (var j = b.Length - 1; j >= 0; j--)
                lcs[i, j] = a[i].Length > 0 && a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        for (int i = 0, j = 0; i < a.Length && j < b.Length;)
        {
            if (a[i].Length > 0 && a[i] == b[j])
            {
                var start = Math.Clamp(heard[j].Start, 0, duration);
                times[i] = (start, Math.Clamp(Math.Max(heard[j].End, start), start, duration));
                matched[i] = true;
                i++; j++;
            }
            else if (lcs[i + 1, j] >= lcs[i, j + 1]) i++;
            else j++;
        }
        // Los huecos: entre el fin de la anterior que coincidió (o 0) y el inicio de la siguiente (o el final).
        for (var i = 0; i < words.Count;)
        {
            if (matched[i]) { i++; continue; }
            var end = i;
            while (end < words.Count && !matched[end]) end++;
            var to = end < words.Count ? times[end].Start : duration;
            // Si el hueco no alcanza (Whisper estiró la anterior hasta donde empieza la otra), se reparte también la anterior.
            var first = i;
            while (first > 0 && to - times[first - 1].End < MinWord * (end - first)) first--;
            var from = first > 0 ? times[first - 1].End : 0;
            if (to < from) to = from;
            var weights = Enumerable.Range(first, end - first).Select(k => Math.Max(1, a[k].Length)).ToArray();
            var total = (double)weights.Sum();
            var at = from;
            for (var k = first; k < end; k++)
            {
                var length = (to - from) * weights[k - first] / total;
                times[k] = (at, at + length);
                at += length;
            }
            i = end;
        }
        // En orden y sin pisarse: una palabra no empieza antes de que termine la anterior.
        for (var i = 1; i < times.Length; i++)
            if (times[i].Start < times[i - 1].End)
                times[i] = (times[i - 1].End, Math.Max(times[i].End, times[i - 1].End));
        return times;
    }

    /// <summary>El JSON de una narración: { texto, duracion, motor, voz, idioma, alineado, words: [{ text, start, end }] }.</summary>
    public static JsonObject Describe(Job job, double seconds, IEnumerable<(string Text, double Start, double End)> words, bool whisper)
    {
        static double R(double x) => Math.Round(x, 3);
        return new JsonObject
        {
            ["texto"] = job.Text,
            ["duracion"] = R(seconds),
            ["motor"] = "claupet",
            ["voz"] = job.Voice,
            ["idioma"] = job.Language,
            ["alineado"] = whisper ? "whisper" : "estimado",
            ["words"] = new JsonArray([.. words.Select(w => (JsonNode)new JsonObject { ["text"] = w.Text, ["start"] = R(w.Start), ["end"] = R(w.End) })]),
        };
    }

    /// <summary>
    /// Hace los trabajos en orden y escribe, por cada uno, una línea JSON a report: { done, of, out, json, seconds,
    /// alineado } o { error }. speak: la voz (texto, voz, idioma → muestras); hear: Whisper (muestras de 16 kHz, idioma →
    /// palabras), null si no está. Devuelve el código de salida.
    /// </summary>
    public static int Run(IReadOnlyList<Job> jobs, int rate, Func<string, string, string, float[]> speak,
        Func<short[], string, IReadOnlyList<HeardWord>>? hear, TextWriter report)
    {
        var done = 0;
        foreach (var job in jobs)
        {
            try
            {
                var samples = new List<float>();
                var words = new List<(string, double, double)>();
                var paragraphs = Paragraphs(job.Text);
                for (var p = 0; p < paragraphs.Length; p++)
                {
                    if (p > 0) samples.AddRange(new float[(int)(ParagraphPause * rate)]);
                    var sentences = Supertonic.Chunks(paragraphs[p]);
                    for (var s = 0; s < sentences.Count; s++)
                    {
                        if (s > 0) samples.AddRange(new float[(int)(SentencePause * rate)]);
                        var offset = samples.Count / (double)rate;
                        var audio = speak(sentences[s], job.Voice, job.Language);
                        var seconds = audio.Length / (double)rate;
                        var heard = hear is null ? [] : hear(new PcmResampler(rate).Push(audio), job.Language);
                        var said = Words(sentences[s]);
                        var times = Align(said, heard, seconds);
                        for (var k = 0; k < said.Length; k++) words.Add((said[k], offset + times[k].Start, offset + times[k].End));
                        samples.AddRange(audio);
                    }
                }
                Directory.CreateDirectory(Path.GetDirectoryName(job.Out)!);
                Directory.CreateDirectory(Path.GetDirectoryName(job.Json)!);
                HostVoice.WriteWav(job.Out, [.. samples], rate);
                var total = samples.Count / (double)rate;
                File.WriteAllText(job.Json, Describe(job, total, words, hear is not null).ToJsonString(Readable));
                done++;
                report.WriteLine(new JsonObject
                {
                    ["done"] = done, ["of"] = jobs.Count, ["out"] = job.Out, ["json"] = job.Json,
                    ["seconds"] = Math.Round(total, 3), ["alineado"] = hear is null ? "estimado" : "whisper",
                }.ToJsonString());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                report.WriteLine(Error($"{Path.GetFileName(job.Out)}: {ex.Message}"));
                return 1;
            }
            report.Flush();
        }
        return 0;
    }
}
