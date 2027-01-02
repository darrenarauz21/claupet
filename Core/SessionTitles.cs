using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>
/// Los títulos cortos del historial («Terminal no abre pestañas») en vez del primer pedido tal cual. Si el agente ya
/// guardó uno, se usa ese; si no, lo escribe el asistente que esté elegido en Claupet (el de una extensión, el modelo
/// local o Claude), una sola vez por sesión: queda en historial-titulos.json. Mientras tanto se ve el pedido recortado.
/// </summary>
static partial class SessionTitles
{
    /// <summary>Hasta cuántos caracteres del pedido se mandan para titularlo.</summary>
    public const int PromptLimit = 600;
    const int MaxTitle = 60;

    /// <summary>Hasta cuántos caracteres tiene el nombre que le pone la persona a una sesión.</summary>
    public const int LongestName = 200;

    static readonly Lock Gate = new();
    static readonly Kept Written = new("historial-titulos.json"), Names = new("historial-nombres.json");

    public const string System =
        "Escribe un título corto (de 3 a 6 palabras) para una sesión de programación a partir del primer pedido de la persona. " +
        "En el mismo idioma del pedido, como un asunto: sin comillas, sin punto final, sin emojis y sin explicar nada. Responde solo el título.";

    /// <summary>El título que ya se escribió para esa sesión; null si todavía no hay.</summary>
    public static string? Cached(string id)
    {
        lock (Gate) return Written.Load().GetValueOrDefault(id);
    }

    /// <summary>Guarda el título de una sesión (lo de antes del archivo se respeta: otra ventana pudo agregar títulos).</summary>
    public static void Remember(string id, string title)
    {
        lock (Gate) Written.Put(id, title);
    }

    /// <summary>El nombre que la persona le puso a esa sesión; null si no le puso ninguno.</summary>
    public static string? GivenTo(string id)
    {
        lock (Gate) return Names.Load().GetValueOrDefault(id);
    }

    /// <summary>Guarda el nombre que le puso la persona; null, vuelve a su título.</summary>
    public static void Give(string id, string? name)
    {
        lock (Gate) Names.Put(id, name);
    }

    /// <summary>Un nombre escrito a mano, en una línea, sin caracteres que no se ven y sin pasarse de largo; null si no dice nada.</summary>
    public static string? Given(string? name) => Line(name, LongestName) is { Length: > 0 } line ? line : null;

    /// <summary>Un texto de otros en una línea, sin caracteres que no se ven y con lo que quepa.</summary>
    public static string Line(string? text, int longest)
    {
        text = string.Concat(Spaces().Replace(text ?? "", " ").EnumerateRunes().Where(r => !Hidden(r))).Trim();
        return text.Length <= longest ? text : text[..(char.IsHighSurrogate(text[longest - 1]) ? longest - 1 : longest)].TrimEnd();
    }

    /// <summary>Un archivo con un texto por sesión.</summary>
    sealed class Kept(string file)
    {
        Dictionary<string, string>? _all;

        public void Put(string id, string? text)
        {
            _all = null;
            var all = Load();
            if (text is not null) all[id] = text;
            else if (!all.Remove(id)) return;
            var path = DataFolder.In(file);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temp = path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(all));
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        public Dictionary<string, string> Load()
        {
            if (_all is not null) return _all;
            var path = DataFolder.In(file);
            try
            {
                if (File.Exists(path)) return _all = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            return _all = [];
        }
    }

    /// <summary>
    /// Mientras no hay título: el pedido sin las marcas de imagen, hasta el final de la primera frase y como mucho
    /// MaxTitle caracteres (cortado en una palabra), con mayúscula al comienzo.
    /// </summary>
    public static string Short(string prompt)
    {
        var text = ImageMark().Replace(prompt, " ");
        text = Spaces().Replace(text, " ").Trim();
        if (text.Length == 0) return prompt.Trim();
        var end = SentenceEnd().Match(text);
        if (end.Success && end.Index >= 12) text = text[..(end.Index + 1)].TrimEnd('.', ' ');
        if (text.Length > MaxTitle)
        {
            var cut = text.LastIndexOf(' ', MaxTitle);
            text = text[..(cut > MaxTitle / 2 ? cut : MaxTitle)].TrimEnd(',', ';', ':', ' ') + "…";
        }
        return char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
    }

    /// <summary>Lo que respondió el modelo, como título: su primera línea, sin comillas, «Título:», markdown ni punto final. null si no sirve.</summary>
    public static string? Clean(string? answer)
    {
        if (answer is null) return null;
        var line = answer.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (line is null) return null;
        line = TitleLabel().Replace(line, "");
        line = line.Trim(' ', '"', '\'', '«', '»', '“', '”', '*', '#', '`', '_').TrimEnd('.', ' ');
        line = Spaces().Replace(line, " ");
        if (line.Length < 2) return null;
        if (line.Length > MaxTitle)
        {
            var cut = line.LastIndexOf(' ', MaxTitle);
            line = line[..(cut > MaxTitle / 2 ? cut : MaxTitle)].TrimEnd(',', ';', ':', ' ') + "…";
        }
        return line;
    }

    /// <summary>
    /// Le pide el título al asistente elegido en Claupet: el de una extensión (Gemini, Codex, OpenRouter…), si no el
    /// modelo local (si está listo) y si no Claude (Haiku) o el agente que responde, salvo que las respuestas no deban salir del equipo
    /// (cloud = false). null si nadie pudo.
    /// </summary>
    public static async Task<string?> AskAsync(string prompt, IAssistantBrain? external, IAssistantBrain? local, bool cloud,
        Func<string, CancellationToken, Task<string?>> claude, CancellationToken cancel)
    {
        var text = prompt.Length > PromptLimit ? prompt[..PromptLimit] : prompt;
        var request = new BrainRequest(System, [new BrainMessage("user", text)], null);
        foreach (var brain in new[] { external, local })
        {
            if (brain is null) continue;
            try
            {
                if (Clean((await brain.RespondAsync(request, null, cancel)).Text) is { } title) return title;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
        }
        if (!cloud || external is not null) return null; // con una extensión elegida, Claude no se usa a escondidas
        try { return Clean(await claude(System + "\n\nPedido:\n" + text, cancel)); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return null; }
    }

    [GeneratedRegex(@"\[(?:Imagen|Image) #\d+\]", RegexOptions.IgnoreCase)]
    private static partial Regex ImageMark();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>
    /// No se ve o da vuelta al texto: de control, de formato (menos los que unen letras y emojis), sin asignar, y los de
    /// U+E0000 a U+E0FFF, con los que se puede esconder un texto entero.
    /// </summary>
    static bool Hidden(Rune rune) => rune == Rune.ReplacementChar || rune.Value >> 12 == 0xE0
        || rune.Value is not (0x200C or 0x200D) && Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned;
    [GeneratedRegex(@"[.?!](?:\s|$)")]
    private static partial Regex SentenceEnd();
    [GeneratedRegex(@"^(?:t[ií]tulo|title)\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex TitleLabel();
}
