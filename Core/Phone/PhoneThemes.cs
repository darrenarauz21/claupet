using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>El tema que pide un teléfono, con el id que le puso al pedido. Lo que no elige va como en Ajustes.</summary>
sealed record PhoneWish(string Message, string Text, ThemeChoice Choice);

/// <summary>
/// Los temas para el teléfono: la galería entera (cada tema como se exporta), con qué se puede crear uno y cómo va el que se
/// está creando, lo haya pedido quien lo haya pedido. Se publican aparte del estado y solo mientras algún teléfono los mira.
/// Corre en el hilo de la interfaz de la bandeja, que es quien los crea, los renombra y los borra.
/// </summary>
/// <param name="create">Empieza a crear uno.</param>
/// <param name="cancel">Detiene el que se está creando.</param>
/// <param name="delete">Borra uno; false si no se pudo.</param>
/// <param name="rename">Le cambia el nombre a uno; false si no se pudo.</param>
sealed class PhoneThemes(AppSettings settings, Action<PhoneWish> create, Action cancel, Func<string, bool> delete, Func<string, string, bool> rename)
{
    /// <summary>En qué va, con las palabras del protocolo.</summary>
    public const string Asking = "asking", AskingAgain = "asking_again", Done = "done", Failed = "failed", Cancelled = "cancelled";

    sealed record Making(string? Message, long Since, string AgentName, string Stage = Asking, string? Telling = null, string? Theme = null)
    {
        public bool Going => Stage is Asking or AskingAgain;
    }

    /// <summary>El último: queda al terminar, para decir cómo salió.</summary>
    Making? _making;
    readonly Dictionary<string, IReadOnlyList<AgentModel>> _models = [];

    /// <summary>Se empieza a crear uno; message es el id de quien lo pidió desde un teléfono.</summary>
    public void Begin(string? message, string agent, DateTimeOffset now) => _making = new(message, now.ToUnixTimeSeconds(), AgentKinds.Label(agent));

    /// <summary>Se le está preguntando a ese agente (again: otra vez, su respuesta no servía).</summary>
    public void Ask(string agent, bool again)
    {
        if (_making is { Going: true } making) _making = making with { AgentName = AgentKinds.Label(agent), Stage = again ? AskingAgain : Asking };
    }

    /// <summary>Cómo salió. Sin tema ni error, se canceló.</summary>
    public void End(ThemeResult result)
    {
        if (_making is not { } making) return;
        _making = making with
        {
            Stage = result.Theme is not null ? Done : result.Error is not null ? Failed : Cancelled,
            Telling = result.Error ?? result.Note, Theme = result.Theme?.Id,
        };
    }

    /// <summary>Lee los modelos de cada agente instalado. Tarda la primera vez: solo cuando un teléfono va a elegir.</summary>
    public async Task LoadModelsAsync()
    {
        foreach (var kind in AgentAsk.Installed()) _models[kind] = await AgentAsk.ModelsAsync(kind);
    }

    /// <summary>Lo que se publica con gallery.publish.</summary>
    public JsonObject Gallery() => new()
    {
        ["themes"] = new JsonArray([.. CustomThemes.All().Select(t => new JsonObject { ["id"] = t.Id, ["file"] = CustomThemes.ToJson(t) })]),
        ["worn"] = settings.CustomTheme,
        ["palette"] = settings.Palette,
        ["can_rename"] = true,
    };

    /// <summary>Lo que se publica con maker.publish. Con el asistente de una extensión (provider) no hay agente que elegir.</summary>
    public JsonObject Maker(string? provider)
    {
        var agents = provider is null ? AgentAsk.Order(settings) : [];
        return new JsonObject
        {
            ["agents"] = new JsonArray([.. agents.Select(kind => new JsonObject
            {
                ["id"] = kind, ["name"] = AgentKinds.Label(kind),
                ["models"] = Named(_models.GetValueOrDefault(kind, []).Select(m => (m.Id, m.Label))),
                // Vacío: el que corresponde a la calidad.
                ["model"] = kind == (settings.ThemeAgent ?? agents[0]) ? settings.ThemeModel ?? "" : "",
            })]),
            ["qualities"] = Named(provider is null ? CustomThemes.Qualities.Select(q => (q.Id, L.T(q.Label))) : []),
            ["agent"] = provider is null ? settings.ThemeAgent ?? "" : "",
            ["quality"] = CustomThemes.Quality(settings.ThemeQuality).Id,
            ["takes_usage"] = true,
            ["making"] = _making is not { } making ? null : new JsonObject
            {
                ["message"] = making.Message, ["stage"] = making.Stage, ["agent_name"] = provider ?? making.AgentName, ["since"] = making.Since,
                ["telling"] = making.Telling, ["theme"] = making.Theme,
            },
        };
    }

    static JsonArray Named(IEnumerable<(string Id, string Name)> all) => new([.. all.Select(n => new JsonObject { ["id"] = n.Id, ["name"] = n.Name })]);

    /// <summary>
    /// Ese modelo es uno de los que se le ofrecieron al teléfono para ese agente (Maker): los que dice el agente o el que ya
    /// está elegido en Ajustes. Uno que no salió de aquí no se acepta, aunque parezca un nombre de modelo.
    /// </summary>
    bool Offered(string? agent, string model)
    {
        var used = settings.ThemeAgent ?? AgentAsk.Order(settings).FirstOrDefault();
        return AgentAsk.ValidModel(model) && (agent ?? used) is { } kind
            && (_models.GetValueOrDefault(kind, []).Any(m => m.Id == model) || kind == used && model == settings.ThemeModel);
    }

    /// <summary>Lo que pide un teléfono (PhoneReply). Crear contesta al empezar: cómo va se sabe por lo que se publica.</summary>
    public string Handle(JsonElement request)
    {
        switch (Json.Str(request, "type"))
        {
            case "create_theme" when Json.Str(request, "message") is { } message && Json.Str(request, "text")?.Trim() is { Length: > 0 } text:
                // Uno a la vez en este equipo, se pida donde se pida.
                if (_making is { Going: true }) return PhoneReply.TooLate;
                var (agent, model, quality) = (Json.Str(request, "agent"), Json.Str(request, "model"), Json.Str(request, "quality"));
                var usual = ThemeChoice.Of(settings);
                if (agent is not null && !AgentAsk.Installed().Contains(agent) || model is not null && !Offered(agent, model)
                    || quality is not null && CustomThemes.Qualities.All(q => q.Id != quality)) return PhoneReply.Failed;
                // El modelo es de un agente: con otro, vuelve al que corresponde a la calidad.
                create(new(message, text, new(agent ?? usual.Agent, model ?? (agent is null || agent == usual.Agent ? usual.Model : null), quality ?? usual.Quality)));
                return PhoneReply.Done;
            case "cancel_theme" when Json.Str(request, "message") is { } message:
                if (_making is not { Going: true } || _making.Message != message) return PhoneReply.TooLate;
                cancel();
                return PhoneReply.Done;
            case "delete_theme" when Json.Str(request, "theme") is { } theme:
                // El que lleva puesto este equipo se cambia aquí: desde el teléfono no se le quita.
                if (CustomThemes.Load(theme) is not { } found || found.Id == settings.CustomTheme) return PhoneReply.TooLate;
                return delete(found.Id) ? PhoneReply.Done : PhoneReply.Failed;
            case "rename_theme" when Json.Str(request, "theme") is { } theme && Json.Str(request, "name") is { } name:
                if (CustomThemes.Load(theme) is not { } named) return PhoneReply.TooLate;
                return rename(named.Id, name) ? PhoneReply.Done : PhoneReply.Failed;
            default: return PhoneReply.NotSupported;
        }
    }
}
