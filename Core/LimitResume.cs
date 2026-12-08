namespace Claupet;

/// <summary>
/// Seguir cuando se reinicia el límite (Ajustes › Terminal): si un turno se cortó por el límite de uso de la cuenta y se
/// sabe a qué hora se reinicia, a esa hora se le pide al agente que siga (TerminalPane.Idle.cs). Aquí, lo que no depende
/// de la interfaz: cuándo pedirlo y cómo reconocer el aviso de límite en el texto con que Claude Code cierra el turno.
/// </summary>
static class LimitResume
{
    /// <summary>El pedido que se le manda al agente. Los pedidos de Claupet al agente van en inglés.</summary>
    public const string Prompt = "Continue where you left off.";

    /// <summary>Se pide un poco después del reinicio, para no llegar antes por la diferencia entre relojes.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromMinutes(1);

    /// <summary>Más lejos que esto no se programa (un límite semanal, por ejemplo): la persona decide.</summary>
    public static readonly TimeSpan Horizon = TimeSpan.FromHours(24);

    /// <summary>
    /// Cuándo pedirle que siga: un poco después del reinicio, si se sabe la hora, todavía no pasó y faltan menos de 24 horas.
    /// Null si no se programa.
    /// </summary>
    public static DateTimeOffset? When(DateTimeOffset? resetsAt, DateTimeOffset now) =>
        resetsAt is { } at && at > now && at - now < Horizon ? at + Margin : null;

    /// <summary>
    /// El texto es el aviso de límite de uso de la cuenta («Claude AI usage limit reached», «You've hit your limit»…), no
    /// un error pasajero de la API («rate limit» a secas) ni el del contexto («Context limit reached · /compact»): «limit
    /// reached» solo cuenta con la hora del reinicio después de la barra («…|1760000000»). Los otros avisos de límite los
    /// reconoce el rechazo que manda Claude Code (rate_limit_event, error «rate_limit»), no el texto. Solo se mira en un
    /// turno que falló o en un mensaje que no respondió ningún modelo: una respuesta normal puede hablar de límites.
    /// </summary>
    public static bool IsLimitText(string? text) =>
        text is { Length: > 0 } && (text.Contains("usage limit", StringComparison.OrdinalIgnoreCase)
            || text.Contains("hit your limit", StringComparison.OrdinalIgnoreCase)
            || text.Contains("limit reached", StringComparison.OrdinalIgnoreCase) && ResetIn(text) is not null);

    /// <summary>
    /// La hora de reinicio que trae el aviso con el formato de Claude Code «…usage limit reached|1760000000» (segundos desde
    /// 1970 después de la barra). Null si no la trae.
    /// </summary>
    public static DateTimeOffset? ResetIn(string? text)
    {
        var bar = text?.LastIndexOf('|') ?? -1;
        if (text is null || bar < 0) return null;
        var digits = new string(text[(bar + 1)..].Trim().TakeWhile(char.IsAsciiDigit).ToArray());
        return long.TryParse(digits, out var value) ? FromEpoch(value) : null;
    }

    /// <summary>Un instante en segundos desde 1970 (o en milisegundos, si es tan grande que solo puede serlo). Null si no es válido.</summary>
    public static DateTimeOffset? FromEpoch(double value)
    {
        if (value <= 0 || double.IsNaN(value) || double.IsInfinity(value)) return null;
        var seconds = value > 1e11 ? value / 1000 : value;
        return seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds() ? null : DateTimeOffset.FromUnixTimeSeconds((long)seconds);
    }
}
