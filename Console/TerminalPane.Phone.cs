namespace Claupet;

/// <summary>
/// Lo que los teléfonos vinculados ven de la Terminal: sus sesiones de agente abiertas. No están las terminales de comandos
/// ni la pestaña que solo mira a un especialista, que no se pueden atender desde el teléfono.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Puede haber cambiado la lista de sesiones, el título de una o cómo va: con lo mismo que se repinta la lista.</summary>
    public event Action? SessionsChanged;

    public IReadOnlyList<OpenSession> PhoneSessions() => [.. _tabs.Where(OnPhone).Select(t =>
        new OpenSession(t.Key, t.Agent.Transcript.SessionId, Title(t), PhoneStatusOf(t)))];

    static bool OnPhone(Tab tab) => tab.Shell is null && tab.WatchRun is null;

    static string PhoneStatusOf(Tab tab) =>
        tab.Agent.Paused ? PhoneStatus.Paused
        : Waiting(tab.Agent.Transcript) ? PhoneStatus.Waiting
        : tab.Agent.Transcript.Busy ? PhoneStatus.Working
        : PhoneStatus.Ready;

    /// <summary>
    /// Un teléfono pidió cerrarla. La pregunta («se detiene», «queda sin contestar»…) ya se hizo allá: aquí no se repite.
    /// Si ya no estaba, no hay nada que hacer.
    /// </summary>
    public void CloseFromPhone(string key)
    {
        if (_tabs.FirstOrDefault(t => t.Key == key && OnPhone(t)) is { } tab) CloseTab(tab);
    }
}
