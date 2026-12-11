namespace Claupet;

/// <summary>
/// El compactado de la conversación, igual con cualquier agente: cuando el agente resume la conversación para que quepa
/// en el contexto, se ve como un paso («Compactando la conversación», girando) y al terminar dice de cuánto a cuánto
/// bajó. Claude Code avisa al empezar y al terminar; Codex, con su ítem; un agente que no avisa (ACP) se nota porque el
/// contexto usado cae de golpe. Antes no se veía nada: la barra seguía en 97 % mientras el agente resumía.
/// </summary>
sealed partial class AgentTranscript
{
    /// <summary>El nombre del paso de compactado (no es una herramienta del agente).</summary>
    internal const string CompactTool = "claupet:compact";

    /// <summary>Cuánto del contexto tiene que haber estado lleno, y cuánto tiene que caer, para contar como compactado sin aviso.</summary>
    const double SilentFullAt = 0.5, SilentDropTo = 0.5;

    AgentBlock? _compact;
    int _compacts;
    /// <summary>Terminó un compactado sin saber cuánto quedó: lo dice el próximo uso que llegue.</summary>
    bool _compactAwaitsAfter;
    long _compactBefore;

    /// <summary>El agente está resumiendo la conversación ahora.</summary>
    public bool Compacting => _compact is { State: StepState.Running };

    /// <summary>Empezó a compactar (el aviso puede repetirse mientras dura: cuenta una vez).</summary>
    internal void CompactStarted(List<AgentBlock> changed)
    {
        if (Compacting) return;
        Close(changed);
        _compactBefore = ContextUsed;
        _compact = Add(new AgentBlock
        {
            Kind = AgentBlockKind.Step,
            Id = $"compact:{++_compacts}",
            Tool = CompactTool,
            State = StepState.Running,
            Text = ContextUsed > 0 ? L.T("{0:N0} tokens", ContextUsed) : "",
        }, changed);
    }

    /// <summary>
    /// Terminó de compactar: antes y después en tokens (0 si no se sabe). Si no se vio empezar, el paso aparece ya hecho.
    /// </summary>
    internal void CompactEnded(long before, long after, bool failed, List<AgentBlock> changed)
    {
        if (!Compacting) CompactStarted(changed);
        var step = _compact!;
        if (before <= 0) before = _compactBefore;
        step.State = failed ? StepState.Failed : StepState.Done;
        if (failed) step.Output = L.T("No se pudo compactar la conversación.");
        else if (after > 0) ContextUsed = after;
        _compactAwaitsAfter = !failed && after <= 0;
        _compactBefore = before;
        step.Text = Span(before, failed ? 0 : after);
        Touch(step, changed);
    }

    /// <summary>
    /// El contexto usado que informa un agente que no avisa cuando compacta: si estaba lleno y cae de golpe, compactó. Si
    /// un compactado esperaba saber cuánto quedó, este es el número.
    /// </summary>
    internal void ContextFrom(long used, List<AgentBlock> changed)
    {
        if (used <= 0) return;
        var before = ContextUsed;
        ContextUsed = used;
        if (_compactAwaitsAfter && _compact is { } done)
        {
            _compactAwaitsAfter = false;
            done.Text = Span(_compactBefore, used);
            Touch(done, changed);
            return;
        }
        if (Compacting || ContextWindow <= 0) return;
        if (before >= ContextWindow * SilentFullAt && used <= before * SilentDropTo)
        {
            CompactEnded(before, used, failed: false, changed);
            _compactAwaitsAfter = false;
        }
    }

    /// <summary>Terminó el turno con un compactado sin cerrar (no llegó su fin): ya no está corriendo.</summary>
    void EndCompact(List<AgentBlock> changed)
    {
        if (!Compacting) return;
        _compact!.State = StepState.Done;
        Touch(_compact, changed);
    }

    static string Span(long before, long after) =>
        before > 0 && after > 0 ? L.T("{0:N0} → {1:N0} tokens", before, after)
        : before > 0 ? L.T("{0:N0} tokens", before)
        : "";
}
