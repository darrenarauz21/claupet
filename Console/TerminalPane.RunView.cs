namespace Claupet;

using Avalonia.Controls;

/// <summary>
/// Los permisos de las corridas de especialistas, que trabajan en otro proceso (el que atiende las herramientas de la
/// sesión que los llamó):
/// - En su fila, arriba de la caja, la misma tarjeta de permiso que en una pestaña. Contestarla deja la respuesta junto al
///   diario (SpecialistRunner.Respond) y quien la corre se la pasa al agente en menos de un segundo.
/// - «Ver su sesión» mientras trabaja abre una pestaña que la mira en vivo: lee su conversación del .jsonl a medida que
///   crece, con el permiso que espera, sin abrir otro agente sobre ella. Al terminar, la pestaña sigue su conversación.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Para las pruebas: la pestaña que se ve.</summary>
    internal Tab? Current => _current;

    /// <summary>Las tarjetas de los permisos de las corridas, por el id del pedido: ya contestadas, siguen contestadas al redibujar.</summary>
    readonly Dictionary<string, AgentBlock> _runPermissions = [];

    /// <summary>Contesta el permiso que espera una corrida: va a su proceso y la tarjeta queda contestada.</summary>
    void AnswerRun(string runId, AgentBlock block, PermissionAnswer answer)
    {
        if (block.RequestId is not { } request || block.Answer is not null) return;
        SpecialistRunner.Respond(runId, request, answer);
        block.Answer = answer;
    }

    /// <summary>La tarjeta del permiso que espera la corrida, para su fila; null si no espera ninguno.</summary>
    Control? RunPermission(SpecialistRun run)
    {
        if (run.State != RunStates.Waiting || run.Pending is not { RequestId.Length: > 0 } pending) return null;
        if (!_runPermissions.TryGetValue(pending.RequestId, out var block))
        {
            if (pending.Block() is not { } made) return null;
            _runPermissions[pending.RequestId] = block = made;
        }
        var card = PermissionView(block, answer =>
        {
            AnswerRun(run.Id, block, answer);
            DrawRuns();
        });
        card.Margin = new Avalonia.Thickness(-6, 4, 0, 0);
        return card;
    }

    /// <summary>
    /// «Ver su sesión» de una corrida que sigue trabajando: una pestaña que la mira en vivo (la que ya la mire, o una nueva).
    /// Su agente no se abre hasta que el especialista termine: dos procesos sobre la misma conversación la partirían.
    /// </summary>
    void WatchRunTab(SpecialistRun run)
    {
        if (run.SessionId is not { } id) return;
        if (_tabs.FirstOrDefault(t => t.WatchRun == run.Id || (t.Shell is null && (t.Agent.Transcript.SessionId == id || t.Agent.Options.Resume == id))) is { } open)
        {
            Select(open);
            return;
        }
        var specialist = Specialists.All().FirstOrDefault(s => s.Id == run.Specialist);
        var agent = NewAgent(new AgentOptions(run.Folder, run.ConfigDir ?? specialist?.Account, specialist?.Model, specialist?.Effort, Resume: id, Specialist: specialist));
        var tab = new Tab(agent, specialist?.Name ?? run.Name) { WatchRun = run.Id };
        agent.Changed += changed => OnChanged(tab, changed);
        agent.Transcript.Notice(L.T("{0} sigue trabajando: esto se actualiza solo. Cuando termine, podrá seguir la conversación aquí.", run.Name));
        Add(tab);
        Follow(tab, run);
    }

    /// <summary>Lo nuevo de una corrida en las pestañas que la miran: su conversación, el permiso que espera y si ya terminó.</summary>
    void FollowWatched(SpecialistRun run)
    {
        foreach (var tab in _tabs.Where(t => t.WatchRun == run.Id).ToList()) Follow(tab, run);
    }

    void Follow(Tab tab, SpecialistRun run)
    {
        var transcript = tab.Agent.Transcript;
        var before = transcript.Blocks.Count;
        var offset = tab.WatchOffset;
        if (tab.WatchPath is null && run.SessionId is { } id)
            tab.WatchPath = ClaudeHistory.Find(run.ConfigDir ?? global::Claupet.Account.DefaultDir, run.Folder, id)?.Path;
        if (tab.WatchPath is { } path) tab.WatchOffset = ClaudeHistory.ReplayMore(path, transcript, tab.WatchOffset);
        // El permiso que espera no queda en el .jsonl: llega por el diario y se muestra con su tarjeta, contestable aquí.
        if (run.Pending is { RequestId.Length: > 0 } pending
            && !transcript.Blocks.Any(b => b.Kind == AgentBlockKind.Permission && b.RequestId == pending.RequestId))
        {
            transcript.Apply(pending.ControlRequest());
            if (transcript.Blocks.LastOrDefault(b => b.Kind == AgentBlockKind.Permission && b.RequestId == pending.RequestId) is { } asked)
                asked.Warning = pending.Warning;
        }
        var finished = RunStates.Finished(run.State);
        if (finished)
        {
            // Terminó: la pestaña deja de mirar y sigue la conversación con su propio agente (retomada, como cualquier otra).
            tab.WatchRun = null;
            transcript.Notice(L.T("{0} terminó: puede seguir la conversación aquí.", run.Name));
            tab.Agent.Start();
        }
        // Sin nada nuevo no se redibuja: se mira cada segundo, y rehacer la tarjeta mientras se aprieta un botón perdía el clic.
        if (!finished && tab.WatchOffset == offset && transcript.Blocks.Count == before) return;
        // Lo que cambió: lo nuevo y los últimos de antes (un paso que recién terminó).
        OnChanged(tab, [.. transcript.Blocks.Skip(Math.Max(0, before - 3))]);
    }
}
