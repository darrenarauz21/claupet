using System.Text.Json;

namespace Claupet;

/// <summary>Qué pasó con un pedido escrito mientras el agente trabajaba. Sale de lo que dice el agente; sin eso, no se dice nada.</summary>
enum Delivery
{
    /// <summary>Espera: se puede enviar ya o quitar.</summary>
    Waiting,
    /// <summary>El agente ya lo tiene y lo lee en cuanto pueda: no se puede quitar.</summary>
    Sending,
    Read,
    /// <summary>El agente se cerró o lo descartó sin leerlo.</summary>
    Unread,
}

sealed partial class AgentTranscript
{
    /// <summary>Los pedidos a Claude Code que todavía no leyó, por el uuid con que se mandaron.</summary>
    readonly Dictionary<string, AgentBlock> _unread = [];
    /// <summary>Los que se le pidió quitar y no contestó, por el id del pedido.</summary>
    readonly Dictionary<string, AgentBlock> _withdrawing = [];
    readonly List<AgentBlock> _delivered = [];

    /// <summary>Los pedidos que cambiaron de estado desde la última vez que se preguntó.</summary>
    internal IReadOnlyList<AgentBlock> TakeDelivered()
    {
        if (_delivered.Count == 0) return [];
        var changed = _delivered.Where(_blocks.Contains).ToList();
        _delivered.Clear();
        return changed;
    }

    internal void Deliver(AgentBlock? ask, Delivery? state)
    {
        if (ask is null || ask.Delivery == state) return;
        ask.Delivery = state;
        if (!_delivered.Contains(ask)) _delivered.Add(ask);
    }

    /// <summary>La persona quitó un pedido que el agente no leyó.</summary>
    internal void Withdraw(AgentBlock ask)
    {
        _blocks.Remove(ask);
        if (ask.Files is { } files) PhoneFiles.Forget(files);
    }

    /// <summary>El agente ya no va a leer lo que esperaba.</summary>
    internal void NotRead()
    {
        foreach (var ask in _blocks.Where(b => b.Delivery is Delivery.Waiting or Delivery.Sending).ToList()) Deliver(ask, Delivery.Unread);
        _unread.Clear();
        _withdrawing.Clear();
    }

    // ── Claude Code ─────────────────────────────────────────────────────────────────────────

    internal void Sent(string uuid, AgentBlock ask) => _unread[uuid] = ask;

    internal string? SentAs(AgentBlock ask) => _unread.FirstOrDefault(s => s.Value == ask).Key;

    internal void Withdrawing(string request, AgentBlock ask) => _withdrawing[request] = ask;

    internal bool IsWithdrawing(AgentBlock ask) => _withdrawing.ContainsValue(ask);

    /// <summary>Cómo va un pedido: «queued» al recibirlo y «started» cuando lo lee, también entre un paso y otro del mismo turno.</summary>
    void Lifecycle(JsonElement r)
    {
        if (Json.Str(r, "command_uuid") is not { } uuid || !_unread.TryGetValue(uuid, out var ask)) return;
        switch (Json.Str(r, "state"))
        {
            case "queued":
                if (ask.Late && ask.Delivery is null) Deliver(ask, Delivery.Waiting);
                break;
            case "started" or "completed":
                _unread.Remove(uuid);
                if (ask.Delivery is not null) Deliver(ask, Delivery.Read);
                break;
            case "cancelled":
                _unread.Remove(uuid);
                if (IsWithdrawing(ask)) Withdraw(ask);
                else Deliver(ask, Delivery.Unread);
                break;
        }
    }

    /// <summary>Contestó si lo quitó. Si ya lo había tomado, sigue como va: su estado lo dice el pedido mismo.</summary>
    bool WithdrawReply(JsonElement response)
    {
        if (Json.Str(response, "request_id") is not { } id || !_withdrawing.Remove(id, out var ask)) return false;
        if (response.TryGetProperty("response", out var body) && body.ValueKind == JsonValueKind.Object
            && body.TryGetProperty("cancelled", out var cancelled) && cancelled.ValueKind == JsonValueKind.True) Withdraw(ask);
        return true;
    }

    /// <summary>
    /// Los pasos de la sesión que Claude Code puede pasar a segundo plano: un comando o un subagente que corre y al que espera.
    /// </summary>
    internal IEnumerable<string> Waited() =>
        _tasks.Values.Where(t => !t.Background && t.State == StepState.Running && StepById(t.StepId) is { Parent: null }).Select(t => t.StepId!);

    /// <summary>Espera algo que no puede dejar para después: un permiso, una pregunta o una herramienta de un servidor MCP.</summary>
    internal bool Stuck => Busy && _blocks.Any(b => b.Parent is null
        && (b is { Kind: AgentBlockKind.Permission, Answer: null }
            || b is { Kind: AgentBlockKind.Step, State: StepState.Running } && b.Tool?.StartsWith("mcp__", StringComparison.Ordinal) == true));
}
