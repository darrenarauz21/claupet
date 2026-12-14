using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>Lo que se entendió del final de lo que imprime un comando: el porcentaje (si lo dijo), su última línea y lo que falta.</summary>
sealed record ParsedProgress(double? Percent, string? Line, string? Remaining);

/// <summary>
/// Saca el avance de lo que imprime un comando, sin que el comando sepa de Claupet: las barras de descarga (tqdm de
/// Hugging Face, pip, npm), un porcentaje («Descargando 45 %»), una cuenta («Escena 12/25», «[3/10]», «1.7G/4.3G») o
/// «step 3 of 10». Lee solo el final de la salida; con varias líneas, vale la última que dice cuánto va. Un número solo
/// cuenta si la línea habla de avance (una barra, una palabra como download, escena o step, corchetes o tamaños): así
/// «CPU 45%» o «Coverage 80%» de un servidor o de las pruebas no se toman por avance.
/// </summary>
static partial class ProgressParser
{
    const int TailBytes = 16 * 1024, LookBack = 12, MaxLine = 200;

    /// <summary>Una línea limpia y si traía una barra dibujada.</summary>
    readonly record struct Line(string Text, bool Bar);

    /// <summary>El avance del final de un texto; null si está vacío.</summary>
    public static ParsedProgress? Parse(string text)
    {
        var lines = Lines(text);
        if (lines.Count == 0) return null;
        var last = lines[^1].Text;
        for (var i = lines.Count - 1; i >= Math.Max(0, lines.Count - LookBack); i--)
            if (Measure(lines[i]) is { } percent) return new(percent, last, RemainingOf(lines[i].Text));
        return new(null, last, null);
    }

    /// <summary>El avance del final de un archivo de salida (lo que escribe un comando en segundo plano); null si no se pudo leer.</summary>
    public static ParsedProgress? ReadTail(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, stream.Length - TailBytes);
            stream.Seek(start, SeekOrigin.Begin);
            var buffer = new byte[TailBytes];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            var text = Encoding.UTF8.GetString(buffer, 0, read);
            // Empezó a leer a mitad de una línea: esa no cuenta.
            if (start > 0 && text.IndexOfAny(['\n', '\r']) is var cut and >= 0) text = text[(cut + 1)..];
            return Parse(text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// <summary>
    /// El archivo donde Claude Code guarda lo que imprime un comando en segundo plano, leído de lo que devolvió su paso
    /// («Output is being written to: …\claude\…\tasks\&lt;id&gt;.output»); null si no lo dice. Solo una ruta local con esa
    /// forma: nunca una de red ni de dispositivo (\\servidor\…, \\.\…), que se abriría cada 2 segundos.
    /// </summary>
    public static string? CommandOutput(string? stepOutput)
    {
        if (stepOutput is null || OutputPath().Match(stepOutput) is not { Success: true } match) return null;
        var path = match.Groups["path"].Value.Trim();
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return null;
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !TaskFile().IsMatch(parts[^1]) || parts[^2] != "tasks" || parts.Any(p => p is "." or "..")) return null;
        return parts[..^2].Any(p => p.StartsWith("claude", StringComparison.OrdinalIgnoreCase)) ? path : null;
    }

    /// <summary>Las líneas con algo, sin colores ni barras dibujadas; cada vuelta de carro (las barras que se reescriben) es otra línea.</summary>
    static List<Line> Lines(string text)
    {
        var lines = new List<Line>();
        foreach (var raw in Ansi().Replace(text, "").Split(['\r', '\n']))
        {
            var clean = new StringBuilder(raw.Length);
            var bar = false;
            foreach (var c in raw)
            {
                if (c is >= '\u2500' and <= '\u259F') bar = true; // las barras de tqdm, pip y rich
                else if (c == '\t') clean.Append(' ');
                else if (!char.IsControl(c)) clean.Append(c);
            }
            var line = clean.ToString();
            bar = bar || AsciiBar().IsMatch(line);
            line = Spaces().Replace(EmptyBar().Replace(line, " "), " ").Trim();
            if (line.Length > 0) lines.Add(new(line.Length <= MaxLine ? line : line[..(MaxLine - 1)] + "…", bar));
        }
        return lines;
    }

    /// <summary>Cuánto va según esa línea (0 a 100), o null: primero un porcentaje; si no, una cuenta.</summary>
    static double? Measure(Line line)
    {
        var text = line.Text;
        // La línea habla de avance: una barra o una palabra de avance.
        var context = line.Bar || Words().IsMatch(text);
        foreach (Match m in Percent().Matches(text))
        {
            if (Number(m.Groups["n"].Value.Replace(',', '.')) is not { } value || value > 100) continue;
            // «CPU 45%», «Coverage 80%», «acc 85%»: un porcentaje de otra cosa.
            if (NotProgress().IsMatch(text[Math.Max(0, m.Index - 16)..m.Index])) continue;
            if (context || Bare(text, m)) return value;
        }
        foreach (Match m in Fraction().Matches(text))
        {
            if (Number(m.Groups["a"].Value) is not { } done || Number(m.Groups["b"].Value) is not { } total) continue;
            var (ua, ub) = (m.Groups["ua"].Value, m.Groups["ub"].Value);
            var bracketed = m.Index > 0 && text[m.Index - 1] is '[' or '(' && m.Index + m.Length < text.Length && text[m.Index + m.Length] is ']' or ')';
            if (!(context || bracketed || ua.Length + ub.Length > 0 || Bare(text, m))) continue;
            done *= Scale(ua.Length > 0 ? ua : ub);
            total *= Scale(ub.Length > 0 ? ub : ua);
            if (total > 0 && done <= total) return Math.Round(done * 100 / total, 1);
        }
        foreach (Match m in Of().Matches(text))
            if ((context || Bare(text, m)) && Number(m.Groups["a"].Value) is { } done && Number(m.Groups["b"].Value) is { } total && total > 0 && done <= total)
                return Math.Round(done * 100 / total, 1);
        return null;
    }

    /// <summary>La línea es casi solo el número («45%», «[3/10]»): fuera de él quedan a lo sumo tres letras.</summary>
    static bool Bare(string text, Match m) => text.Remove(m.Index, m.Length).Count(char.IsLetter) <= 3;

    static string? RemainingOf(string line) =>
        Tqdm().Match(line) is { Success: true } tqdm ? tqdm.Groups["left"].Value
        : Eta().Match(line) is { Success: true } eta ? eta.Groups["left"].Value
        : null;

    static double? Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    /// <summary>k, M, G o T (también KiB, MB…); sin unidad, 1.</summary>
    static double Scale(string unit) => unit.Length == 0 ? 1 : char.ToUpperInvariant(unit[0]) switch
    {
        'K' => 1e3,
        'M' => 1e6,
        'G' => 1e9,
        'T' => 1e12,
        _ => 1,
    };

    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]|\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|\x1B[@-Z\\-_]")]
    private static partial Regex Ansi();

    /// <summary>Una barra hecha con letras: «[#####     ]», «[=====>   ]» o el «%|» de tqdm.</summary>
    [GeneratedRegex(@"#{3,}|={3,}>?|%\|")]
    private static partial Regex AsciiBar();

    [GeneratedRegex(@"\|\s*\|")]
    private static partial Regex EmptyBar();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    /// <summary>Palabras que dicen que la línea es de avance, en inglés y en español.</summary>
    [GeneratedRegex(@"\b(?:progress|download\w*|upload\w*|fetch\w*|pull\w*|extract\w*|unpack\w*|install\w*|copy\w*|copied|sync\w*|transfer\w*|eta|complete[d]?|remaining|step|steps|epoch|batch|frame|frames|scene|item|items|file|files|chunk|chunks|layer|layers|page|pages|row|rows|record|records|task|tasks|test|tests|avance|progreso|descarg\w*|subiend\w*|copiand\w*|instaland\w*|generand\w*|procesand\w*|extrayend\w*|paso|pasos|escena|escenas|archivo|archivos|página|páginas|fila|filas|registro|registros|tarea|tareas|prueba|pruebas|faltan|restante)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    /// <summary>Lo que va justo antes de un porcentaje que no es avance (el uso de algo, una métrica).</summary>
    [GeneratedRegex(@"\b(?:cpu|gpu|mem|memory|memoria|ram|swap|disk|disco|battery|bater[ií]a|coverage|cobertura|acc|accuracy|precision|precisión|load|carga|usage|uso|used|usado)\W*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotProgress();

    [GeneratedRegex(@"(?<![\d.,])(?<n>\d{1,3}(?:[.,]\d+)?)\s?%")]
    private static partial Regex Percent();

    /// <summary>12/25, [3/10], 1.7G/4.3G, 1.2/4.3 MB. No una fecha (2026/12/14) ni una ruta.</summary>
    [GeneratedRegex(@"(?<![\w./:\\-])(?<a>\d+(?:\.\d+)?)\s?(?<ua>[kKMGT]i?B?|B)?\s?/\s?(?<b>\d+(?:\.\d+)?)\s?(?<ub>[kKMGT]i?B?|B)?(?![\w/\\]|\.\d)")]
    private static partial Regex Fraction();

    [GeneratedRegex(@"(?<![\w.])(?<a>\d+)\s+(?:of|de)\s+(?<b>\d+)(?![\w.])", RegexOptions.IgnoreCase)]
    private static partial Regex Of();

    /// <summary>tqdm: [transcurrido&lt;lo que falta, …].</summary>
    [GeneratedRegex(@"\[\d+:\d{2}(?::\d{2})?<(?<left>\d+:\d{2}(?::\d{2})?)")]
    private static partial Regex Tqdm();

    [GeneratedRegex(@"\beta\s+(?<left>\d+:\d{2}(?::\d{2})?)", RegexOptions.IgnoreCase)]
    private static partial Regex Eta();

    [GeneratedRegex(@"Output is being written to:\s*(?<path>.+?\.output)(?=\.?\s|\.?$)")]
    private static partial Regex OutputPath();

    /// <summary>El nombre que da Claude Code al archivo de salida de una tarea: su id y «.output».</summary>
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}\.output$")]
    private static partial Regex TaskFile();
}
