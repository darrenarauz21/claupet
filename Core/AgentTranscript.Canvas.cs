using System.Text;

namespace Claupet;

/// <summary>Cómo va lo que un agente escribe en Canvas: llegando, entero (ya se aplica), aplicado, rechazado o cortado.</summary>
enum CanvasStreamState { Writing, Complete, Done, Failed, Cut }

/// <summary>
/// La entrada de canvas_create o canvas_edit de un paso, tal como llegó hasta ahora (un JSON a medias mientras se escribe).
/// Error: lo que respondió la herramienta si falló.
/// </summary>
sealed record CanvasStream(string StepId, string Tool, string Input, CanvasStreamState State, string? Error = null);

/// <summary>
/// Canvas en vivo: la entrada de las herramientas de Canvas que escriben (canvas_create y canvas_edit) se pasa a Canvas a
/// medida que el modelo la escribe (input_json_delta), para que se vea escribir. Solo la de los pasos que se vieron llegar
/// en vivo: al leer una sesión anterior no se avisa nada.
/// </summary>
sealed partial class AgentTranscript
{
    /// <summary>Cuándo se le pidió algo por última vez en esta sesión («Deshacer lo de…» en Canvas cubre desde ahí).</summary>
    public DateTimeOffset? LastAsk { get; private set; }

    /// <summary>Lo que un agente escribe en Canvas, a medida que llega. Se avisa en el hilo que lee los eventos.</summary>
    public event Action<CanvasStream>? CanvasInput;

    /// <summary>Hasta cuánto se junta la entrada de un paso de Canvas (una página HTML grande cabe de sobra).</summary>
    const int CanvasInputLimit = 4 * 1024 * 1024;

    sealed record CanvasStreamed(string StepId, string Tool, StringBuilder Input);

    /// <summary>Las entradas de Canvas que se están transmitiendo, por su parte del mensaje (como _streamingSteps).</summary>
    readonly Dictionary<string, CanvasStreamed> _canvasStreams = [];
    /// <summary>Los pasos de Canvas que se vieron llegar en vivo y todavía no tienen resultado: su herramienta.</summary>
    readonly Dictionary<string, string> _canvasLive = [];

    /// <summary>Empieza a llegar un paso: si es de Canvas, se junta su entrada.</summary>
    void CanvasStart(string key, string id, string? name)
    {
        if (CanvasDraft.ToolOf(name) is not { } tool) return;
        _canvasStreams[key] = new CanvasStreamed(id, tool, new StringBuilder());
        _canvasLive[id] = tool;
    }

    /// <summary>Un pedazo de la entrada de un paso de Canvas.</summary>
    void CanvasDelta(string key, string json)
    {
        if (!_canvasStreams.TryGetValue(key, out var streamed) || streamed.Input.Length > CanvasInputLimit) return;
        streamed.Input.Append(json);
        CanvasInput?.Invoke(new CanvasStream(streamed.StepId, streamed.Tool, streamed.Input.ToString(), CanvasStreamState.Writing));
    }

    /// <summary>Llegó el mensaje completo de un paso de Canvas que se vio llegar: su entrada entera, que ya se aplica.</summary>
    void CanvasComplete(string id, string input)
    {
        if (!_canvasLive.TryGetValue(id, out var tool)) return;
        foreach (var key in _canvasStreams.Where(p => p.Value.StepId == id).Select(p => p.Key).ToList()) _canvasStreams.Remove(key);
        CanvasInput?.Invoke(new CanvasStream(id, tool, input, CanvasStreamState.Complete));
    }

    /// <summary>El resultado de un paso de Canvas que se vio llegar: aplicado o rechazado (con lo que dijo la herramienta).</summary>
    void CanvasResult(string? id, bool failed, string text)
    {
        if (id is null || !_canvasLive.Remove(id, out var tool)) return;
        CanvasInput?.Invoke(new CanvasStream(id, tool, "", failed ? CanvasStreamState.Failed : CanvasStreamState.Done, failed ? text : null));
    }

    /// <summary>
    /// Se cortó la respuesta (o terminó el turno, o se detuvo) antes de que llegaran enteros: lo que se escribía no se
    /// aplica. by null: los de todos.
    /// </summary>
    void CanvasCut(string? by)
    {
        foreach (var (key, streamed) in _canvasStreams.ToList())
        {
            if (by is not null && !key.StartsWith(by + "|", StringComparison.Ordinal)) continue;
            _canvasStreams.Remove(key);
            if (_canvasLive.Remove(streamed.StepId))
                CanvasInput?.Invoke(new CanvasStream(streamed.StepId, streamed.Tool, "", CanvasStreamState.Cut));
        }
        // Al terminar el turno, los que llegaron enteros y nunca tuvieron resultado tampoco se aplicaron.
        if (by is not null) return;
        foreach (var (id, tool) in _canvasLive.ToList())
        {
            _canvasLive.Remove(id);
            CanvasInput?.Invoke(new CanvasStream(id, tool, "", CanvasStreamState.Cut));
        }
    }
}
