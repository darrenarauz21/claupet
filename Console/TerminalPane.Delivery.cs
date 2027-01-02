using Avalonia.Threading;
using Border = Avalonia.Controls.Border;

namespace Claupet;

/// <summary>
/// Un pedido escrito mientras el agente trabaja: si espera, si ya lo leyó, y enviarlo ya o quitarlo desde su bloque. Ctrl+Intro
/// envía lo de la caja sin esperar; con la caja vacía, lo que ya esperaba.
/// </summary>
sealed partial class TerminalPane
{
    static string? DeliveryText(AgentBlock ask) => ask.Delivery switch
    {
        Delivery.Waiting => L.T("En espera"),
        Delivery.Sending => L.T("Enviando…"),
        Delivery.Unread => L.T("Sin leer"),
        _ => null,
    };

    IEnumerable<Border> DeliveryTools(AgentBlock ask)
    {
        if (ask.Delivery != Delivery.Waiting || _current is not { } tab) yield break;
        yield return Tool(Icons.Send, L.T("Enviar ahora (Ctrl+Intro)"), () => _ = SendNowAsync(tab, ask));
        yield return Tool(Icons.Close, L.T("Quitar el mensaje"), () =>
        {
            tab.Agent.Withdraw(ask);
            FocusInput();
        });
    }

    async Task SendNowAsync(Tab tab, AgentBlock ask)
    {
        if (tab.Agent.Driver.SendNowCuts && !await ConfirmCard.Ask(this, _ink, L.T("¿Enviar ahora?"),
            L.T("{0} no puede leerlo sin cortar lo que está haciendo. Lo que corre en segundo plano sigue.", tab.Agent.Driver.Name),
            L.T("Cortar y enviar"), L.T("Esperar"))) return;
        tab.Agent.SendNow(ask);
        if (tab == _current) FocusInput();
    }

    /// <summary>Lo que se pidió enviar sin esperar: hasta que el agente dice que lo tiene en espera, no hay qué adelantar.</summary>
    void Hurry(Tab tab, AgentBlock? ask)
    {
        if (ask is not { Late: true }) return;
        if (ask.Delivery == Delivery.Waiting) _ = SendNowAsync(tab, ask);
        else if (ask.Delivery is null) tab.Hurried.Add(ask);
    }

    void SendHurried(Tab tab, IReadOnlyList<AgentBlock> changed)
    {
        foreach (var ask in changed.Where(a => a.Delivery is not null && tab.Hurried.Remove(a)).ToList())
            Dispatcher.UIThread.Post(() => Hurry(tab, ask));
    }

    /// <summary>Con la caja vacía: el último que espera, y con él los de antes.</summary>
    void HurryWaiting()
    {
        if (_current is { Shell: null } tab && tab.Agent.Transcript.Blocks.LastOrDefault(b => b.Delivery == Delivery.Waiting) is { } ask)
            _ = SendNowAsync(tab, ask);
    }
}
