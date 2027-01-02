using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>Los agentes que la Terminal abre en bloques.</summary>
static class AgentKinds
{
    public const string Claude = "claude", Codex = "codex", Gemini = "gemini", Copilot = "copilot", OpenCode = "opencode";

    public static readonly string[] All = [Claude, Codex, Gemini, Copilot, OpenCode];

    public static string Label(string kind) => kind switch
    {
        Codex => "Codex",
        Gemini => "Gemini CLI",
        Copilot => "Copilot CLI",
        OpenCode => "OpenCode",
        _ => "Claude Code",
    };

    /// <summary>Los agentes instalados en este equipo, Claude Code primero (se busca una vez por llamada).</summary>
    public static IReadOnlyList<string> Available()
    {
        var list = new List<string>();
        if (Assistant.FindClaude() is not null) list.Add(Claude);
        if (CodexDriver.Find() is not null) list.Add(Codex);
        if (AcpDriver.Find(Gemini) is not null) list.Add(Gemini);
        if (AcpDriver.Find(Copilot) is not null) list.Add(Copilot);
        if (AcpDriver.Find(OpenCode) is not null) list.Add(OpenCode);
        return list;
    }

    /// <summary>Cómo habla la sesión con ese agente (uno nuevo por sesión: guarda el estado del protocolo).</summary>
    public static IAgentDriver Driver(string kind, AgentTranscript transcript) => kind switch
    {
        Codex => new CodexDriver(transcript),
        Gemini or Copilot or OpenCode => new AcpDriver(kind, transcript),
        _ => new ClaudeDriver(transcript),
    };
}

/// <summary>
/// Cómo habla una sesión de la Terminal con un agente: qué proceso abre, qué le escribe y cómo lee lo que responde. No
/// abre procesos ni escribe: devuelve las líneas que TerminalAgent escribe por la entrada del agente, así se prueba con
/// líneas. Lo que lee lo vuelca en la transcripción (bloques), igual para todos los agentes.
/// </summary>
/// <summary>Una imagen pegada en la caja de un agente: su tipo (image/png…) y sus bytes en base64.</summary>
sealed record AgentImage(string MediaType, string Base64)
{
    /// <summary>Dónde está, si ya es un archivo.</summary>
    public string? Saved { get; init; }

    /// <summary>La imagen guardada en un archivo temporal (para los agentes que la reciben por su ruta, como Codex).</summary>
    public string SaveTemp()
    {
        if (Saved is { } saved) return saved;
        var dir = Path.Combine(Path.GetTempPath(), "Claupet", "imagenes");
        Directory.CreateDirectory(dir);
        var extension = MediaType switch { "image/jpeg" => ".jpg", "image/gif" => ".gif", "image/webp" => ".webp", _ => ".png" };
        var path = Path.Combine(dir, Guid.NewGuid().ToString("N") + extension);
        File.WriteAllBytes(path, Convert.FromBase64String(Base64));
        return path;
    }
}

interface IAgentDriver
{
    /// <summary>El nombre del agente para los avisos («No encontré {0}»).</summary>
    string Name { get; }

    /// <summary>El proceso del agente para esas opciones, o null si no está instalado.</summary>
    ProcessStartInfo? Start(AgentOptions options);

    /// <summary>Lo que se le escribe apenas abre (initialize, la sesión nueva…).</summary>
    IEnumerable<string> Opening(AgentOptions options);

    /// <summary>Lee una línea de su salida: cambia la transcripción y puede dejar líneas para contestarle (replies).</summary>
    IReadOnlyList<AgentBlock> Apply(string line, List<string> replies);

    /// <summary>Un pedido de la persona (el bloque Ask ya lo puso TerminalAgent). Si la sesión aún no está lista, se guarda.</summary>
    /// <summary>Un pedido, con las imágenes pegadas.</summary>
    IEnumerable<string> Prompt(string text, IReadOnlyList<AgentImage>? images = null, AgentBlock? ask = null);

    /// <summary>Que lea ya un pedido que espera (y los de antes, en orden), sin aguardar a que termine el turno.</summary>
    IEnumerable<string> SendNow(AgentBlock ask);

    /// <summary>Ahora mismo, SendNow cortaría lo que el agente hace.</summary>
    bool SendNowCuts { get; }

    /// <summary>Quita un pedido que espera. Sale de la sesión cuando se sabe que el agente no lo leyó.</summary>
    IEnumerable<string> Withdraw(AgentBlock ask);

    /// <summary>El agente ve las imágenes. Si no, le llega dónde está cada una, como con cualquier otro archivo.</summary>
    bool SeesImages => true;

    IEnumerable<string> SetModel(string? model);
    IEnumerable<string> SetEffort(string effort);
    IEnumerable<string> SetMode(string mode);
    IEnumerable<string> Interrupt();

    /// <summary>Le dice al agente cómo se llama la sesión; null si el agente no guarda nombres o todavía no puede.</summary>
    IEnumerable<string>? Rename(string title) => null;

    IEnumerable<string> Answer(AgentBlock permission, PermissionAnswer answer);
    IEnumerable<string> Answer(AgentBlock permission, IReadOnlyDictionary<string, IReadOnlyList<string>> picks);

    /// <summary>La respuesta de la isla (formato del hook) a ese permiso: qué se respondió y qué escribirle; null si no se entiende.</summary>
    (PermissionAnswer Answer, IEnumerable<string> Lines)? FromIsland(AgentBlock permission, string reply);

    /// <summary>Los modelos, esfuerzos y modos que se pueden elegir (los de ACP o app-server llegan al abrir).</summary>
    IReadOnlyList<string> Models { get; }
    IReadOnlyList<string> Efforts { get; }
    IReadOnlyList<string> Modes { get; }

    /// <summary>El esfuerzo que el agente dice tener (por ACP, el currentValue de thought_level); null si no lo dice.</summary>
    string? AnnouncedEffort => null;

    /// <summary>Los comandos de barra («/») que ofrece el agente: los últimos que dijo o, si aún no habló, los guardados.</summary>
    IReadOnlyList<AgentCommand> Commands { get; }

    /// <summary>El agente ya dio la sesión (nueva o retomada).</summary>
    bool InSession => true;

    /// <summary>Guardó la conversación de ahora y sabe retomarla: su proceso se puede cerrar y abrir de nuevo. La de Claude Code se mira en su archivo.</summary>
    bool Resumable => false;

    /// <summary>Se sabe cuándo deja algo corriendo aparte. Si no, no se pausa sola: se perdería sin aviso.</summary>
    bool TellsBackground => true;

    /// <summary>Dejó algo corriendo aparte (un subagente, una terminal) que el agente avisa; los procesos se miran por su lado (ProcessTree.StillRunning).</summary>
    bool LeftRunning => false;

    /// <summary>Por qué no pudo retomar la conversación con AgentOptions.ResumeOnly; null si pudo o si todavía no se sabe.</summary>
    string? CannotResume => null;

    /// <summary>La clave de esta sesión para Claupet Canvas (CanvasAgentModel): con ella cada cambio lleva el modelo.</summary>
    string CanvasKey { get; }
}

/// <summary>Lo que comparten los agentes que no son Claude Code.</summary>
static class AgentDriver
{
    /// <summary>La decisión de la isla (hookSpecificOutput.decision.behavior): permitir o rechazar; null si no se entiende.</summary>
    public static PermissionAnswer? IslandDecision(string reply)
    {
        try
        {
            return (string?)JsonNode.Parse(reply)?["hookSpecificOutput"]?["decision"]?["behavior"] switch
            {
                "allow" => PermissionAnswer.Allow,
                "deny" => PermissionAnswer.Deny,
                _ => null,
            };
        }
        catch (Exception) { return null; }
    }

    /// <summary>Un programa en el PATH (en Windows, con sus extensiones: .exe, .cmd…).</summary>
    public static string? OnPath(string name)
    {
        var extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [""];
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var extension in extensions)
            {
                var file = Path.Combine(folder.Trim('"'), name + extension.ToLowerInvariant());
                if (File.Exists(file)) return file;
            }
        return null;
    }
}

/// <summary>Claude Code en modo estructurado (stream-json por la entrada y la salida, permisos por stdio).</summary>
sealed class ClaudeDriver(AgentTranscript transcript) : IAgentDriver
{
    int _requests;
    IReadOnlyList<ClaudeModel>? _learned;

    public string Name => "Claude Code";
    public string CanvasKey { get; } = CanvasAgentModel.NewKey();
    /// <summary>Los que ofrece esta sesión; antes de que Claude Code responda, los últimos que dijo.</summary>
    public IReadOnlyList<string> Models => ClaudeModels.Choices(transcript.Offered ?? ClaudeModels.Known);
    public IReadOnlyList<string> Efforts => Launcher.Efforts;
    public IReadOnlyList<string> Modes => TerminalAgent.Modes;

    IReadOnlyList<AgentCommand> _commands = AgentCommands.Known(AgentKinds.Claude);
    public IReadOnlyList<AgentCommand> Commands => _commands;

    /// <summary>
    /// Los especialistas que esta sesión recibió como subagentes propios al abrir (--agents): con @ o por su cuenta, los usa
    /// sin salir de la sesión. Una sesión que ya es un especialista no los recibe.
    /// </summary>
    public IReadOnlyList<(string Name, Specialist Specialist)> Subagents { get; private set; } = [];

    public ProcessStartInfo? Start(AgentOptions options)
    {
        if (Assistant.FindClaude() is not { } claude) return null;
        Subagents = options.Specialist is null ? Specialists.Subagents(Specialists.All()) : [];
        List<string> agents = Specialists.SubagentsFile(Subagents) is { } file ? ["--agents", file] : [];
        if (agents.Count == 0) Subagents = [];
        // Con Claupet Canvas (MCP): la sesión puede crear y editar canvas que se ven en vivo en la Console.
        var start = Assistant.ClaudeStart(claude, options.ConfigDir, [.. TerminalAgent.Arguments(options), .. CanvasMcp.ClaudeArguments(options.Folder, options.Specialist, CanvasKey), .. agents]);
        // El hook de permisos de Claupet se aparta: la sesión pregunta en su bloque (y en la isla).
        start.Environment[Approvals.TerminalVariable] = "1";
        // La clave de la sesión, para lo que corre el agente: cpt progress la usa para mostrar el avance en esta sesión.
        start.Environment[ProgressBoard.SessionVariable] = CanvasKey;
        return start;
    }

    public IEnumerable<string> Opening(AgentOptions options) => [AgentProtocol.Initialize(NextId())];
    public IReadOnlyList<AgentBlock> Apply(string line, List<string> replies)
    {
        var changed = transcript.Apply(line);
        // Pudo empezar otro comando antes de que leyera lo que se le envió ya.
        _hurried.RemoveAll(a => a.Delivery != Delivery.Sending);
        if (_hurried.Count > 0) replies.AddRange(FreeIt());
        // Lo que ofrece Claude Code queda para los menús de toda la app (y para la próxima vez que se abra).
        if (transcript.Offered is { } offered && !ReferenceEquals(offered, _learned))
        {
            _learned = offered;
            ClaudeModels.Learn(offered);
        }
        // Los comandos de barra, igual: se guardan para que la lista de / siga ahí en la próxima sesión.
        if (transcript.Commands is { Count: > 0 } commands && !ReferenceEquals(commands, _commands))
            _commands = AgentCommands.Learn(AgentKinds.Claude, commands);
        return changed;
    }

    public IEnumerable<string> Prompt(string text, IReadOnlyList<AgentImage>? images = null, AgentBlock? ask = null)
    {
        if (ask is null) return [AgentProtocol.UserMessage(text, images)];
        var uuid = Guid.NewGuid().ToString();
        transcript.Sent(uuid, ask);
        return [AgentProtocol.UserMessage(text, images, uuid)];
    }

    /// <summary>Lo que se envió ya y todavía no leyó.</summary>
    readonly List<AgentBlock> _hurried = [];
    /// <summary>Los pasos que ya se le pidió pasar a segundo plano.</summary>
    readonly HashSet<string> _freed = [];

    public bool SendNowCuts => transcript.Stuck;

    /// <summary>
    /// Claude Code lee lo que espera entre un paso y otro: solo un comando o un subagente largo lo demora. Ese pasa a segundo
    /// plano, sin cortarse, y lo lee enseguida. Si espera algo que no puede dejar, se corta el turno.
    /// </summary>
    public IEnumerable<string> SendNow(AgentBlock ask)
    {
        if (transcript.SentAs(ask) is not { } uuid) return [];
        var cut = SendNowCuts;
        foreach (var earlier in transcript.Blocks.TakeWhile(b => b != ask).Append(ask).Where(b => b.Delivery == Delivery.Waiting).ToList())
        {
            transcript.Deliver(earlier, Delivery.Sending);
            _hurried.Add(earlier);
        }
        return cut ? [AgentProtocol.InterruptFor(NextId(), uuid)] : FreeIt();
    }

    IEnumerable<string> FreeIt() => transcript.Waited().Where(_freed.Add).Select(step => AgentProtocol.Background(AgentProtocol.Quiet + NextId(), step)).ToList();

    public IEnumerable<string> Withdraw(AgentBlock ask)
    {
        if (transcript.SentAs(ask) is not { } uuid || transcript.IsWithdrawing(ask)) return [];
        var id = AgentProtocol.Quiet + NextId();
        transcript.Withdrawing(id, ask);
        return [AgentProtocol.CancelMessage(id, uuid)];
    }

    public IEnumerable<string> SetModel(string? model) =>
        model is not null && !Launcher.IsValid(model) ? [] : [AgentProtocol.SetModel(NextId(), model)];

    public IEnumerable<string> SetEffort(string effort) => Launcher.Efforts.Contains(effort) ? [AgentProtocol.SetEffort(NextId(), effort)] : [];
    public IEnumerable<string> SetMode(string mode) => TerminalAgent.Modes.Contains(mode) ? [AgentProtocol.SetPermissionMode(NextId(), mode)] : [];
    public IEnumerable<string> Interrupt() => [AgentProtocol.Interrupt(NextId())];
    public IEnumerable<string>? Rename(string title) => transcript.SessionId is null ? null : [AgentProtocol.RenameSession(AgentProtocol.Quiet + NextId(), title)];
    public IEnumerable<string> Answer(AgentBlock permission, PermissionAnswer answer) => [AgentProtocol.Answer(permission, answer)];
    public IEnumerable<string> Answer(AgentBlock permission, IReadOnlyDictionary<string, IReadOnlyList<string>> picks) => [AgentProtocol.Answer(permission, picks)];

    public (PermissionAnswer Answer, IEnumerable<string> Lines)? FromIsland(AgentBlock permission, string reply) =>
        AgentProtocol.FromIsland(permission, reply) is { } answer ? (answer.Answer, [answer.Line]) : null;

    string NextId() => $"claupet-{Interlocked.Increment(ref _requests)}";
}
