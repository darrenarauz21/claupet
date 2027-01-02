namespace Claupet;

/// <summary>
/// Lo que se mira de una pestaña de agente para pausarla sola: si se puede retomar después (con su conversación
/// guardada), si su proceso corre, si trabaja o espera una respuesta de la persona, si se ve, si dejó tareas en segundo
/// plano, especialistas corriendo, algo programado o mensajes de otras sesiones por entregar, y desde cuándo está quieta
/// (terminó su turno, dejó de verse o le escribieron: lo último de eso).
/// </summary>
readonly record struct IdleTab(bool Resumable, bool Running, bool Busy, bool AwaitingAnswer, bool Visible,
    int BackgroundTasks, bool SpecialistsRunning, bool MessagesWaiting, DateTimeOffset QuietSince)
{
    /// <summary>Dejó algo programado que BackgroundTasks no cuenta (SessionHibernation.Scheduled).</summary>
    public bool Scheduled { get; init; }

    /// <summary>
    /// Las tareas en segundo plano contadas una por una (AgentTranscript.TrackedTasks: task_started hasta su aviso de fin,
    /// y los Agent o Task con run_in_background): la otra fuente, además de BackgroundTasks. Retiene con cualquiera de las dos.
    /// </summary>
    public int TrackedTasks { get; init; }

    /// <summary>Otro agente avisó que dejó algo corriendo aparte (IAgentDriver.LeftRunning).</summary>
    public bool LeftRunning { get; init; }
}

/// <summary>
/// Pausar las sesiones quietas (Ajustes › Terminal): cada agente abierto ocupa memoria aunque no haga nada. Una
/// pestaña que terminó su turno, no se ve y nadie tocó en un rato cierra su proceso y queda en pausa, como las que vuelven
/// al abrir la Console; al volver a ella se retoma con su conversación (TerminalPane.Idle.cs). Tampoco se pausa la que sirve una
/// página abierta en el Navegador (LocalServers): eso lo mira la Terminal aparte, porque hay que leer el sistema.
/// </summary>
static class SessionHibernation
{
    public const int DefaultMinutes = 30;
    public const int MinMinutes = 1;
    public const int MaxMinutes = 24 * 60;

    /// <summary>Las esperas que se ofrecen en Ajustes, de 1 minuto a 24 horas.</summary>
    public static readonly int[] Choices = [1, 5, 15, 30, 60, 120, 240, 480, 1440];

    /// <summary>Una espera dentro del rango (un archivo editado a mano puede traer cualquier cosa).</summary>
    public static int Clamp(int minutes) => Math.Clamp(minutes, MinMinutes, MaxMinutes);

    /// <summary>
    /// Si ya se puede pausar: se retoma después, corre, no trabaja ni espera a la persona, no se ve, no dejó nada
    /// corriendo (en ninguna de las dos cuentas de tareas en segundo plano), programado ni mensajes por entregar, y lleva
    /// quieta al menos after.
    /// </summary>
    public static bool Due(IdleTab tab, DateTimeOffset now, TimeSpan after) =>
        tab.Resumable && tab.Running && !tab.Busy && !tab.AwaitingAnswer && !tab.Visible && tab.BackgroundTasks == 0
        && tab.TrackedTasks == 0 && !tab.SpecialistsRunning && !tab.MessagesWaiting && !tab.Scheduled && !tab.LeftRunning && now - tab.QuietSince >= after;

    /// <summary>
    /// Si la sesión dejó algo vivo que su lista de tareas en segundo plano no cuenta y que se perdería al cerrar el proceso:
    /// tareas programadas con CronCreate que no borró con CronDelete (/loop con intervalo fijo las usa), un Monitor que no
    /// detuvo con TaskStop, o un ScheduleWakeup en su último turno (/loop sin intervalo: se despierta sola). Se mira por los
    /// pasos de la conversación: lo que no pasó por ella (una tarea programada desde otra sesión) no se ve.
    /// </summary>
    public static bool Scheduled(IReadOnlyList<AgentBlock> blocks)
    {
        var crons = 0;
        var monitors = 0;
        var previousDone = -1;
        var lastDone = -1;
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (block.Kind == AgentBlockKind.Done)
            {
                previousDone = lastDone;
                lastDone = i;
                continue;
            }
            if (block.Kind != AgentBlockKind.Step || block.State == StepState.Denied) continue;
            switch (block.Tool)
            {
                case "CronCreate": crons++; break;
                case "CronDelete": crons = Math.Max(0, crons - 1); break;
                case "Monitor": monitors++; break;
                case "TaskStop": monitors = Math.Max(0, monitors - 1); break;
            }
        }
        if (crons > 0 || monitors > 0) return true;
        // El último turno (desde que cerró el anterior) pidió despertarse más tarde: con el proceso cerrado no llegaría.
        for (var i = previousDone + 1; i < blocks.Count; i++)
            if (blocks[i] is { Kind: AgentBlockKind.Step, Tool: "ScheduleWakeup" } wake && wake.State != StepState.Denied) return true;
        return false;
    }
}
