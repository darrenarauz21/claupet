using System.Text.Json;

namespace Claupet;

/// <summary>Por qué un turno terminó sin que la persona lo detuviera ni el agente lo acabara. Unknown: se cerró sin decirlo.</summary>
enum TurnStop { UsageLimit, SignedOut, Failed, Unknown }

/// <summary>Una sesión que se detuvo sola. Sale de los códigos con que lo dice cada agente; su texto solo se mira si no trae ninguno.</summary>
sealed partial class AgentTranscript
{
    TurnStop? _stopped;
    /// <summary>La persona pidió cortar el turno en curso: su final no es una falla, aunque el agente no diga por qué terminó.</summary>
    bool _interrupted;
    /// <summary>El código de error del último mensaje de Claude Code («authentication_failed»…); null si respondió un modelo.</summary>
    string? _claudeError;
    /// <summary>Por qué falló el turno de Codex, según su aviso de error.</summary>
    TurnStop? _codexStop;

    /// <summary>Por qué se detuvo sola; null si trabaja, si terminó bien o si la detuvo la persona.</summary>
    public TurnStop? Stopped => Busy ? null : _stopped;

    internal void Interrupting() => _interrupted = true;

    /// <summary>Terminó el turno; null, no se detuvo sola.</summary>
    internal void EndedWith(TurnStop? why)
    {
        _stopped = _interrupted && why != TurnStop.UsageLimit ? null : why;
        _interrupted = false;
        _claudeError = null;
        _codexStop = null;
    }

    TurnStop? ClaudeStop(JsonElement result, bool failed) =>
        LimitHit ? TurnStop.UsageLimit
        : !failed && _claudeError is null || Json.Str(result, "terminal_reason")?.StartsWith("aborted_", StringComparison.Ordinal) == true ? null
        : _claudeError is "authentication_failed" or "oauth_org_not_allowed" ? TurnStop.SignedOut
        : TurnStop.Failed;

    /// <summary>codexErrorInfo: un nombre, o un objeto con ese nombre y el estado HTTP. Los topes de gasto no dicen cuándo se reinician.</summary>
    static TurnStop CodexStop(JsonElement error)
    {
        var info = error.TryGetProperty("codexErrorInfo", out var i) ? i : default;
        var name = info.ValueKind == JsonValueKind.String ? info.GetString() : null;
        if (CodexLimitError(error) || name?.EndsWith("SpendLimitExceeded", StringComparison.Ordinal) == true) return TurnStop.UsageLimit;
        if (name == "unauthorized") return TurnStop.SignedOut;
        if (info.ValueKind == JsonValueKind.Object)
            return info.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.Object && Json.Num(p.Value, "httpStatusCode") == 401) ? TurnStop.SignedOut : TurnStop.Failed;
        return name is null or "other" ? StopSaid(Json.Str(error, "message")) : TurnStop.Failed;
    }

    /// <summary>Lo que se entiende de un error que no trae código.</summary>
    static TurnStop StopSaid(string? message) =>
        LimitResume.IsLimitText(message) ? TurnStop.UsageLimit
        : AgentAsk.Classify(message) == AskProblem.SignIn ? TurnStop.SignedOut : TurnStop.Failed;
}
