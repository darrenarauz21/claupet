namespace Claupet;

/// <summary>Un pedido que espera en Claupet a que su agente lo reciba (Codex y los de ACP no los encolan).</summary>
sealed class QueuedAsk(long order, string text, IReadOnlyList<AgentImage>? images, AgentBlock? ask)
{
    /// <summary>El lugar en que se escribió: si el agente lo devuelve, vuelve a ese lugar.</summary>
    public long Order { get; } = order;
    /// <summary>Con el que el agente dice que lo leyó, si lo dice.</summary>
    public string Id { get; } = Guid.NewGuid().ToString();
    public string Text { get; } = text;
    public IReadOnlyList<AgentImage>? Images { get; } = images;
    public AgentBlock? Ask { get; } = ask;
    /// <summary>La persona pidió enviarlo ya, sin esperar a que termine el turno.</summary>
    public bool Now { get; set; }
}

/// <summary>Los pedidos que esperan, siempre en el orden en que se escribieron.</summary>
sealed class AskQueue
{
    readonly List<QueuedAsk> _asks = [];
    long _count;

    public QueuedAsk? First => _asks.Count > 0 ? _asks[0] : null;

    public void Add(string text, IReadOnlyList<AgentImage>? images, AgentBlock? ask) => _asks.Add(new QueuedAsk(++_count, text, images, ask));

    public QueuedAsk? Take()
    {
        if (First is not { } first) return null;
        _asks.RemoveAt(0);
        return first;
    }

    /// <summary>El agente no lo tomó: a su lugar.</summary>
    public void PutBack(QueuedAsk ask)
    {
        var at = _asks.FindIndex(a => a.Order > ask.Order);
        _asks.Insert(at < 0 ? _asks.Count : at, ask);
    }

    /// <summary>Ese pedido va ya, y con él los de antes: se leen en orden.</summary>
    public void Hurry(AgentBlock ask)
    {
        if (_asks.FirstOrDefault(a => a.Ask == ask) is not { } last) return;
        foreach (var queued in _asks.Where(a => a.Order <= last.Order)) queued.Now = true;
    }

    public bool Remove(AgentBlock ask) => _asks.RemoveAll(a => a.Ask == ask) > 0;

    /// <summary>Ya no van a salir: los saca y los devuelve.</summary>
    public IReadOnlyList<QueuedAsk> Clear()
    {
        var gone = _asks.ToList();
        _asks.Clear();
        return gone;
    }

    public IReadOnlyList<QueuedAsk> All => _asks;
}
