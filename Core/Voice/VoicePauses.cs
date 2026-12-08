namespace Claupet;

/// <summary>
/// Cuánto silencio espera el micrófono, sin mantener la tecla, para dar por terminada la frase (Ajustes › Asistente ›
/// Espera al callar). Corta para quien habla de corrido; larga para quien hace pausas al pensar.
/// </summary>
static class VoicePauses
{
    public const string Short = "corta", Normal = "normal", Long = "larga";

    static readonly (string Id, int Ms)[] All = [(Short, 1000), (Normal, 1800), (Long, 2600)];

    /// <summary>Los milisegundos de esa espera; una que no existe es la normal.</summary>
    public static int Ms(string? id) => All.FirstOrDefault(p => p.Id == id) is { Id: not null } p ? p.Ms : All[1].Ms;

    public static string Label(string? id) => (All.Any(p => p.Id == id) ? id : Normal) switch
    {
        Short => L.T("Corta (1 s)"),
        Long => L.T("Larga (2,6 s)"),
        _ => L.T("Normal (1,8 s)"),
    };

    public static IEnumerable<(string Id, string Label)> Choices() => All.Select(p => (p.Id, Label(p.Id)));
}
