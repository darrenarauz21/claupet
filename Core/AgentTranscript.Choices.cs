namespace Claupet;

/// <summary>
/// Cuándo dijo el agente su modelo y sus permisos. Lo que se elige en Claupet vale hasta que diga algo después
/// (TerminalAgent.Model): así se ve en pausa, y mientras termina el turno que ya corría.
/// </summary>
sealed partial class AgentTranscript
{
    /// <summary>Los turnos que empezaron.</summary>
    internal int Turn { get; private set; }
    /// <summary>Cuántas veces dijo cada cosa, y cuántas dijo que no podía hacer lo que se le pidió.</summary>
    internal int ModelTold { get; private set; }
    internal int ModeTold { get; private set; }
    internal int Refused { get; private set; }
    /// <summary>En qué turno dijo el modelo la última vez.</summary>
    internal int ModelTurn { get; private set; }

    void SaysModel(string? model)
    {
        if (model is null) return;
        Model = model;
        ModelTold++;
        ModelTurn = Turn;
    }

    void SaysMode(string? mode)
    {
        if (mode is null) return;
        PermissionMode = mode;
        ModeTold++;
    }

    internal void Refuse() => Refused++;
}
