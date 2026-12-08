namespace Claupet;

/// <summary>
/// Quién dice y quién escucha cada idioma. Para hablar va primero la extensión elegida en la ranura «text-to-speech»
/// si dice ese idioma; si no, la voz de Claupet (Supertonic) si lo habla; después otra extensión encendida que lo
/// declare en «languages» y, al final, la voz del sistema. Para escuchar, la elegida en «speech-to-text» si lo
/// entiende; si no, Whisper, que entiende todos. Una extensión sin «languages» dice o entiende todos: así siguen
/// funcionando las de antes, que reemplazaban a lo integrado en todo.
/// </summary>
static class VoiceRouting
{
    /// <summary>El idioma sin región ni mayúsculas: «pt-BR» es «pt».</summary>
    public static string Base(string language) => language.Trim().ToLowerInvariant().Split('-', '_')[0];

    /// <summary>Lo dice o lo entiende: lo declara en «languages» o no declara ninguno.</summary>
    public static bool Handles(ExtensionManifest manifest, string language) =>
        manifest.Languages.Count == 0 || manifest.Languages.Contains(Base(language));

    /// <summary>
    /// La extensión que dice ese idioma; null: lo integrado (la voz de Claupet si lo habla, si no la del sistema).
    /// chosen: la de la ranura; others: las demás encendidas con «text-to-speech», en el orden en que se instalaron.
    /// </summary>
    public static T? Speaker<T>(T? chosen, IEnumerable<T> others, Func<T, ExtensionManifest> manifest, string language) where T : class
    {
        if (chosen is not null && Handles(manifest(chosen), language)) return chosen;
        if (HostVoice.Languages.Contains(Base(language))) return null;
        return others.FirstOrDefault(e => !ReferenceEquals(e, chosen) && manifest(e).Languages.Contains(Base(language)));
    }

    /// <summary>La extensión que entiende ese idioma; null: Whisper.</summary>
    public static T? Listener<T>(T? chosen, Func<T, ExtensionManifest> manifest, string language) where T : class =>
        chosen is not null && Handles(manifest(chosen), language) ? chosen : null;
}
