using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// El modelo, el esfuerzo, los permisos y los especialistas de una sesión abierta, desde el teléfono: los que tiene, los que
/// se pueden elegir (los mismos de su caja) y cambiarlos.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Lo que se espera a que el agente diga que cambió sus permisos.</summary>
    internal TimeSpan PhoneModeLimit { get; init; } = TimeSpan.FromSeconds(5);

    JsonArray _phoneSpecialists = [];

    /// <summary>
    /// Lo que se puede elegir en las sesiones de la última PhoneSessions, con las palabras del protocolo del teléfono: una
    /// lista por cada menú distinto (menus) y los especialistas. Es otro objeto solo si cambió algo.
    /// </summary>
    public JsonObject PhoneChoices { get; private set; } = new() { ["menus"] = new JsonArray(), ["specialists"] = new JsonArray() };

    void KeepPhoneChoices(IEnumerable<JsonObject> menus)
    {
        var choices = new JsonObject { ["menus"] = new JsonArray([.. menus]), ["specialists"] = _phoneSpecialists.DeepClone() };
        if (!JsonNode.DeepEquals(choices, PhoneChoices)) PhoneChoices = choices;
    }

    static JsonArray PhoneSpecialistsOf(IEnumerable<Specialist> all) =>
        new([.. all.Select(s => new JsonObject { ["id"] = s.Id, ["name"] = s.Name, ["about"] = s.Purpose })]);

    /// <summary>El esfuerzo elegido, si el modelo de la sesión lo admite (en Codex depende de él): si no, el agente no lo usa.</summary>
    static string? PhoneEffort(TerminalAgent agent) => agent.Effort is { } effort && agent.Driver.Efforts.Contains(effort) ? effort : null;

    /// <summary>Lo que tiene puesto. Su menú queda en menus, una sola vez para las que ofrecen lo mismo.</summary>
    static PhoneSetup PhoneSetupOf(Tab tab, Dictionary<string, JsonObject> menus)
    {
        var agent = tab.Agent;
        var models = agent.Driver.Models;
        var menu = new JsonObject
        {
            ["models"] = PhoneNamed(models.Count == 0 ? [] : ModelFamilies(models.Prepend("")).SelectMany(g => g.Models), Format.ModelChoice),
            ["efforts"] = PhoneNamed(agent.Driver.Efforts, EffortLabel),
            ["modes"] = new JsonArray([.. PhoneModes(tab).Select(m => new JsonObject { ["id"] = m.Id, ["name"] = m.Name, ["stops"] = m.Stops })]),
            // Codex los cambia con el próximo turno; los demás, al momento.
            ["mode_waits"] = agent.Options.Kind == AgentKinds.Codex,
        };
        var id = PhoneId.Of(menu.ToJsonString());
        menu["id"] = id;
        menus.TryAdd(id, menu);
        var own = agent.Options.Specialist;
        var modes = HasModes(agent);
        return new PhoneSetup(id, agent.ModelChoice ?? "", PhoneEffort(agent), modes ? ModeChoice(tab) : null, modes ? ModeText(tab) : "",
            own is not null ? [own.Id] : [.. Chosen(tab).Select(s => s.Id)], own is not null);
    }

    /// <summary>
    /// Los permisos que se pueden poner desde el teléfono en esa sesión y qué deja de preguntar cada uno (Stops; null,
    /// sigue preguntando). Son los de la caja, menos los que PhoneMode no conoce.
    /// </summary>
    static IEnumerable<(string Id, string Name, string? Stops)> PhoneModes(Tab tab)
    {
        var agent = tab.Agent;
        if (!HasModes(agent)) yield break;
        var kind = agent.Options.Kind;
        // El de la sesión, solo si ya se sabe cuál es.
        if (kind == AgentKinds.Claude && agent.Transcript.SessionMode is { } own && PhoneMode(kind, own) is { Allowed: true } session)
            yield return (SessionModeChoice, L.T("el de la sesión"), session.Stops);
        foreach (var mode in agent.Driver.Modes)
            if (PhoneMode(kind, mode) is { Allowed: true } known)
                yield return (mode, ModeLabel(mode), known.Stops);
    }

    /// <summary>
    /// Un modo que no está aquí solo se pone en el equipo: uno nuevo, o los que lo permiten todo sin nada que lo frene («yolo»
    /// de Gemini CLI, «autopilot» de Copilot CLI, «bypassPermissions» de Claude Code). El automático de Claude Code tiene su
    /// propio revisor, y el de Codex no sale de la carpeta del proyecto.
    /// </summary>
    internal static (bool Allowed, string? Stops) PhoneMode(string kind, string mode) => (kind, mode) switch
    {
        (_, "default" or "agent" or "plan") => (true, null),
        (AgentKinds.Claude, "acceptEdits") or (AgentKinds.Gemini, "autoEdit") =>
            (true, L.T("Cambia los archivos del proyecto sin preguntar. Lo demás lo sigue preguntando.")),
        (AgentKinds.Claude, "auto") =>
            (true, L.T("Cambia archivos y ejecuta comandos sin preguntar. Claude Code revisa cada acción y detiene las que le parecen riesgosas.")),
        (AgentKinds.Codex, "acceptEdits") =>
            (true, L.T("Cambia archivos y ejecuta comandos dentro del proyecto sin preguntar. Para salir de él, pregunta.")),
        (AgentKinds.Codex, "auto") =>
            (true, L.T("Nunca pregunta. Cambia archivos y ejecuta comandos dentro del proyecto, y lo que no puede hacer ahí, no lo hace.")),
        _ => (false, null),
    };

    /// <summary>
    /// Cuánto deja de preguntar, de menos a más, para saber si un cambio pide que la persona lo confirme (PhoneChange.Confirmed).
    /// Uno que no está aquí vale como si lo preguntara todo: pasar de él a otro que no, también lo pide.
    /// </summary>
    internal static int Freedom(string kind, string? mode) => (kind, mode) switch
    {
        (_, "acceptEdits" or "autoEdit") => 1,
        (_, "auto") => 2,
        (AgentKinds.Gemini, "yolo") or (AgentKinds.Copilot, "autopilot") or (AgentKinds.Claude, "bypassPermissions") => 3,
        _ => 0,
    };

    /// <summary>El de ahora. Si se eligió otro y el agente todavía no lo confirma, el que más pregunta de los dos.</summary>
    static int FreedomNow(TerminalAgent agent)
    {
        var (kind, chosen) = (agent.Options.Kind, Freedom(agent.Options.Kind, agent.PermissionMode));
        return agent.Running ? Math.Min(chosen, Freedom(kind, agent.Transcript.PermissionMode)) : chosen;
    }

    /// <summary>Lo mismo que elegirlo en la caja de esa pestaña, que puede no ser la que se ve.</summary>
    async Task<string> ChangeFromPhoneAsync(Tab tab, PhoneChange change)
    {
        var agent = tab.Agent;
        var said = agent.Transcript.Blocks.Count;
        if (change.Model is { } model)
        {
            if (model.Length > 0 && !agent.Driver.Models.Contains(model)) return PhoneReply.TooLate;
            if (!agent.SetModel(model.Length == 0 ? null : model)) return PhoneReply.Failed;
        }
        else if (change.Effort is { } effort)
        {
            if (!agent.SetEffort(effort)) return PhoneReply.TooLate;
        }
        else if (change.Specialists is { } ids)
        {
            var all = Specialists.All();
            var picked = ids.Distinct().Select(id => all.FirstOrDefault(s => s.Id == id)).OfType<Specialist>().ToList();
            if (agent.Options.Specialist is not null || picked.Count != ids.Distinct().Count()) return PhoneReply.TooLate;
            ChooseTeam(tab, picked);
        }
        else if (change.Mode is { } mode)
        {
            var offered = PhoneModes(tab).FirstOrDefault(m => m.Id == mode);
            // Uno a la vez: el segundo se compararía con uno que el agente todavía no confirmó.
            if (offered.Id is null || tab.PhoneModeChanging) return PhoneReply.TooLate;
            // Dejaría de preguntar y la persona no lo sabía: que lo decida.
            if (!change.Confirmed && Freedom(agent.Options.Kind, ModeFor(agent, mode) ?? agent.Transcript.SessionMode) > FreedomNow(agent))
                return PhoneReply.TooLate;
            var (before, left) = (tab.PhoneMode?.Before ?? ModeChoice(tab), _left);
            tab.PhoneModeChanging = true;
            bool changed;
            try { changed = await agent.SetPermissionModeAsync(ModeFor(agent, mode), PhoneModeLimit); }
            finally { tab.PhoneModeChanging = false; }
            if (!changed)
            {
                SaveOpen(); // mientras se esperaba pudo anotarse el que no quedó
                return PhoneReply.Failed;
            }
            if (_left != left && _left?.Contains(change.Phone) == false) // lo quitaron mientras se esperaba al agente
            {
                BackTo(tab, before);
                return PhoneReply.Failed;
            }
            tab.FollowsSession = mode == SessionModeChoice;
            tab.PhoneMode = offered.Stops is null ? UnderPlan(tab, mode) : new(change.Phone, mode, before);
            tab.PhoneModeWas = null;
            agent.Announce(string.Join(" ", new[] { L.T("Desde un teléfono se cambiaron los permisos de esta sesión a «{0}».", offered.Name), offered.Stops }.OfType<string>()));
        }
        else return PhoneReply.NotSupported;
        PhoneChanged(tab, said);
        return PhoneReply.Done;
    }

    /// <summary>Lo que se ve de la pestaña, con lo que se dijo en ella desde entonces.</summary>
    void PhoneChanged(Tab tab, int said)
    {
        if (!_tabs.Contains(tab)) return;
        SaveOpen();
        OnChanged(tab, [.. tab.Agent.Transcript.Blocks.Skip(said)]);
        if (tab == _current && !_creating)
        {
            _paintModel?.Invoke();
            _paintRole?.Invoke();
        }
        SessionsChanged?.Invoke();
    }

    /// <summary>Los de la última PhonesLeft.</summary>
    IReadOnlyList<string>? _left;

    /// <summary>Vuelven los permisos que le tenía puestos un teléfono, si se sabe que sigue vinculado. Sin saberlo todavía, esperan.</summary>
    void RestorePhoneMode(Tab tab)
    {
        if (tab.PhoneModeWas is not { } put || _left is not { } left) return;
        tab.PhoneModeWas = null;
        if (left.Contains(put.Phone) && ModeChoice(tab) == put.Before && PhoneModes(tab).Any(m => m.Id == put.Mode && m.Stops is not null))
        {
            tab.FollowsSession = false;
            tab.Agent.SetPermissionMode(put.Mode);
            tab.PhoneMode = put;
        }
        if (_tabs.Contains(tab)) PhoneChanged(tab, tab.Agent.Transcript.Blocks.Count);
    }

    /// <summary>
    /// Lo que puso un teléfono sigue debajo del plan: al salir de él, Claude Code vuelve a ese modo. Así, si se desvincula
    /// mientras tanto, se sabe que hay que quitarlo. Con cualquier otro modo ya no cuenta.
    /// </summary>
    static PhoneModePut? UnderPlan(Tab tab, string choice) =>
        choice != "plan" || tab.Agent.Options.Kind != AgentKinds.Claude || tab.PhoneMode is not { } put ? null
            : put.Mode == SessionModeChoice && tab.Agent.Transcript.SessionMode is { } own ? put with { Mode = own } : put;

    /// <summary>Los permisos de antes de que un teléfono los cambiara. En plan sigue el plan, y al salir de él valen esos.</summary>
    void BackTo(Tab tab, string before)
    {
        var planning = UnderPlan(tab, tab.Agent.PermissionMode ?? "") is not null && before != "plan";
        tab.FollowsSession = !planning && before == SessionModeChoice;
        tab.PhoneMode = tab.PhoneModeWas = null;
        tab.Agent.BackToMode(ModeFor(tab.Agent, before));
        SaveOpen();
        SessionsChanged?.Invoke();
    }

    /// <summary>
    /// Los teléfonos que siguen vinculados, al abrir la Console y cuando cambian: los permisos que dejó puestos uno que ya no
    /// está vuelven a los de antes.
    /// </summary>
    public void PhonesLeft(IReadOnlyList<string> phones)
    {
        _left = phones;
        foreach (var tab in _tabs.ToList()) RestorePhoneMode(tab);
        foreach (var tab in _tabs.ToList())
        {
            if (tab.PhoneMode is not { } put || phones.Contains(put.Phone)) continue;
            var planning = UnderPlan(tab, tab.Agent.PermissionMode ?? "") is not null;
            if (!planning && ModeChoice(tab) != put.Mode) // ya se cambió de nuevo
            {
                tab.PhoneMode = null;
                continue;
            }
            var said = tab.Agent.Transcript.Blocks.Count;
            BackTo(tab, put.Before);
            var back = put.Before == SessionModeChoice ? L.T("el de la sesión") : ModeLabel(put.Before);
            tab.Agent.Announce(planning && put.Before != "plan"
                ? L.T("El teléfono que cambió los permisos de esta sesión ya no está vinculado: al salir del plan vuelven a «{0}».", back)
                : L.T("El teléfono que cambió los permisos de esta sesión ya no está vinculado: vuelven a «{0}».", back));
            PhoneChanged(tab, said);
        }
    }
}
