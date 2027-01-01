using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>
/// Cómo se ve una herramienta MCP en la Terminal: el nombre del servidor (o de la parte de Claupet), su ícono y su color
/// (claves que la vista traduce), y qué hace mientras corre y al terminar, en minúscula como los demás verbos.
/// </summary>
sealed record McpLabel(string Server, string Icon, string Tint, string Running, string Done);

/// <summary>
/// Los pasos MCP («mcp__servidor__herramienta», como los nombran Claude Code y Codex) con nombre legible y sus datos.
/// Las herramientas de Claupet (claupet-canvas) y de los contratos tienen nombre propio en cada idioma; las de una
/// extensión toman el title o el comienzo de la descripción que da su servidor (McpToolCatalog); las demás, su nombre en
/// palabras. Los datos van como pares clave y valor, sin nada que parezca una clave secreta.
/// </summary>
static partial class McpSteps
{
    public const string Prefix = "mcp__";
    public const int MaxArgs = 8, MaxValue = 120, MaxChip = 40, MaxChips = 3;

    /// <summary>El servidor y la herramienta de un paso MCP; null si no es uno.</summary>
    public static (string Server, string Tool)? Parse(string? tool)
    {
        if (tool is null || !tool.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var rest = tool[Prefix.Length..];
        var cut = rest.IndexOf("__", StringComparison.Ordinal);
        return cut > 0 && cut + 2 < rest.Length ? (rest[..cut], rest[(cut + 2)..]) : null;
    }

    // Las partes de Claupet y los contratos: su nombre, ícono y color.
    const string Canvas = "canvas", Plans = "plan", Specialists = "specialist", Sessions = "session", Board = "board", Whiteboard = "whiteboard", Progress = "progress", AlertPart = "alert", Contracts = "contracts";

    /// <summary>Las herramientas propias: de qué parte son y qué hacen (claves en español; L.T las traduce).</summary>
    static readonly Dictionary<string, (string Part, string Running, string Done)> Known = new()
    {
        ["claupet-canvas/canvas_list"] = (Canvas, "viendo los canvas", "vio los canvas"),
        ["claupet-canvas/canvas_read"] = (Canvas, "leyendo el canvas", "leyó el canvas"),
        ["claupet-canvas/canvas_create"] = (Canvas, "creando un canvas", "creó un canvas"),
        ["claupet-canvas/canvas_edit"] = (Canvas, "editando el canvas", "editó el canvas"),
        ["claupet-canvas/canvas_export"] = (Canvas, "exportando el canvas", "exportó el canvas"),
        ["claupet-canvas/canvas_open"] = (Canvas, "avisando que el canvas está listo", "avisó que el canvas está listo"),
        ["claupet-canvas/plan_list"] = (Plans, "viendo los planes", "vio los planes"),
        ["claupet-canvas/plan_read"] = (Plans, "leyendo el plan", "leyó el plan"),
        ["claupet-canvas/plan_create"] = (Plans, "creando un plan", "creó un plan"),
        ["claupet-canvas/plan_update"] = (Plans, "actualizando el plan", "actualizó el plan"),
        ["claupet-canvas/specialist_list"] = (Specialists, "viendo los especialistas", "vio los especialistas"),
        ["claupet-canvas/specialist_ask"] = (Specialists, "pidiéndole a un especialista", "le pidió a un especialista"),
        ["claupet-canvas/specialist_status"] = (Specialists, "viendo cómo va el especialista", "vio cómo va el especialista"),
        ["claupet-canvas/session_list"] = (Sessions, "viendo las otras sesiones", "vio las otras sesiones"),
        ["claupet-canvas/session_read"] = (Sessions, "leyendo otra sesión", "leyó otra sesión"),
        ["claupet-canvas/session_send"] = (Sessions, "escribiéndole a otra sesión", "le escribió a otra sesión"),
        ["claupet-canvas/board_read"] = (Board, "leyendo la pizarra del proyecto", "leyó la pizarra del proyecto"),
        ["claupet-canvas/board_add"] = (Board, "anotando en la pizarra del proyecto", "anotó en la pizarra del proyecto"),
        // La pizarra de dibujo de Canvas (Core/Canvas/BoardTools.cs): otra cosa que la pizarra del proyecto.
        ["claupet-canvas/board_view"] = (Whiteboard, "mirando la pizarra", "miró la pizarra"),
        ["claupet-canvas/board_screenshot"] = (Whiteboard, "capturando la pizarra", "capturó la pizarra"),
        ["claupet-canvas/board_draw"] = (Whiteboard, "dibujando en la pizarra", "dibujó en la pizarra"),
        ["claupet-canvas/board_edit"] = (Whiteboard, "cambiando la pizarra", "cambió la pizarra"),
        ["claupet-canvas/board_present"] = (Whiteboard, "preparando la explicación", "preparó la explicación"),
        ["claupet-canvas/progress_update"] = (Progress, "publicando el avance", "publicó el avance"),
        ["claupet-canvas/alert_send"] = (AlertPart, "mandando una alerta", "mandó una alerta"),
        ["contratos/contract_list"] = (Contracts, "viendo los contratos", "vio los contratos"),
        ["contratos/contract_search"] = (Contracts, "buscando en los contratos", "buscó en los contratos"),
        ["contratos/contract_read"] = (Contracts, "leyendo el contrato", "leyó el contrato"),
    };

    /// <summary>De qué parte de Claupet es una herramienta propia (claupet-canvas o los contratos); null si no es una.</summary>
    static string? PartOf(string server, string tool) =>
        Known.TryGetValue(server + "/" + tool, out var known) ? known.Part
        : server == "contratos" ? Contracts
        : server != CanvasMcp.Name ? null
        : tool.Split('_')[0] switch
        {
            "plan" => Plans,
            "specialist" => Specialists,
            "session" => Sessions,
            "board" => Board,
            "progress" => Progress,
            "alert" => AlertPart,
            _ => Canvas,
        };

    /// <summary>
    /// Con qué pasos va junto: los del mismo servidor (y, en Claupet, de la misma parte). Por el servidor y no por el
    /// nombre que se ve: dos servidores con el mismo nombre no se juntan. Sin leer el disco ni preguntar nada.
    /// </summary>
    public static string GroupKey(string server, string tool) => PartOf(server, tool) is { } part ? server + "/" + part : server;

    /// <summary>El nombre, el ícono, el color y el verbo de un paso MCP.</summary>
    public static McpLabel Label(string server, string tool)
    {
        if (Known.TryGetValue(server + "/" + tool, out var known))
            return new(PartName(known.Part), known.Part, known.Part, L.T(known.Running), L.T(known.Done));
        // El resto de claupet-canvas o de los contratos (una herramienta nueva): con el nombre de su parte.
        if (PartOf(server, tool) is { } part)
        {
            var words = Humanize(tool).ToLowerInvariant();
            return new(PartName(part), part, part, words, words);
        }
        var info = McpToolCatalog.Tool(server, tool);
        var name = info?.Title is { Length: > 0 } title ? title : Head(info?.Description) ?? Humanize(tool);
        // En minúscula como los demás verbos (la vista la sube), salvo una sigla o un nombre propio («PDF a texto»).
        name = name.Length > 1 && char.IsLower(name[1]) ? char.ToLowerInvariant(name[0]) + name[1..] : name;
        return McpToolCatalog.ServerName(server) is { } extension
            ? new(extension, "plug", "extension", name, name)
            : new(Humanize(server.StartsWith("claude_ai_", StringComparison.Ordinal) ? server["claude_ai_".Length..] : server), "plug", "other", name, name);
    }

    static string PartName(string part) => part switch
    {
        Canvas => "Canvas",
        Plans => L.T("Planes"),
        Specialists => L.T("Especialistas"),
        Sessions => L.T("Sesiones"),
        Board => L.T("Pizarra del proyecto"),
        Whiteboard => L.T("Pizarra"),
        Progress => L.T("Avance"),
        AlertPart => L.T("Alertas"),
        _ => L.T("Contratos"),
    };

    /// <summary>
    /// El comienzo de una descripción como nombre: hasta el primer punto, coma, paréntesis o dos puntos («Genera la voz
    /// (audio/…)» → «Genera la voz»). Null si queda largo (no es un nombre) o vacío.
    /// </summary>
    internal static string? Head(string? description)
    {
        if (description is null) return null;
        var text = description.ReplaceLineEndings(" ").Trim();
        var cut = text.IndexOfAny(['.', ',', '(', ':', ';']);
        var head = (cut >= 0 ? text[..cut] : text).Trim();
        return head.Length is > 0 and <= 40 ? head : null;
    }

    /// <summary>«voice_generate» → «Voice generate»; «getJiraIssue» → «Get jira issue».</summary>
    internal static string Humanize(string name)
    {
        var spaced = Camel().Replace(name, "$1 $2").Replace('_', ' ').Replace('-', ' ');
        spaced = string.Join(' ', spaced.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        return spaced.Length > 0 ? char.ToUpperInvariant(spaced[0]) + spaced[1..] : name;
    }

    // ── Los datos de un paso ────────────────────────────────────────────────────────────────

    /// <summary>Las claves que dicen sobre qué trabaja, en el orden en que se prefieren para las etiquetas.</summary>
    static readonly string[] Preferred =
        ["title", "titulo", "name", "nombre", "specialist", "project", "proyecto", "scene", "escena", "voice_id", "voice", "format",
         "query", "path", "file", "file_path", "id", "ids", "clip", "text", "message", "task"];

    /// <summary>
    /// Los datos de la entrada de un paso MCP, como pares clave y valor (cada valor en una línea y recortado), primero
    /// los que dicen sobre qué trabaja. Sin claves que parezcan secretas ni sus valores.
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Args(string server, string tool, JsonElement input)
    {
        var list = new List<KeyValuePair<string, string>>();
        if (input.ValueKind != JsonValueKind.Object) return list;
        foreach (var property in input.EnumerateObject())
        {
            if (IsSecret(property.Name) || Value(server, tool, property.Name, property.Value) is not { Length: > 0 } value || LooksLikeToken(value)) continue;
            // Una dirección con usuario y clave («postgres://ana:clave@host»): la clave no se muestra.
            // Lo mismo en una cadena de conexión («…;Password=clave;»).
            list.Add(new(property.Name, PasswordSetting().Replace(UrlPassword().Replace(value, "${user}:•••@"), "${key}•••")));
        }
        return [.. list.OrderBy(p => Array.IndexOf(Preferred, p.Key) is var i and >= 0 ? i : Preferred.Length).Take(MaxArgs)];
    }

    /// <summary>Hasta tres datos cortos para las etiquetas del paso.</summary>
    public static IReadOnlyList<string> Chips(IReadOnlyList<KeyValuePair<string, string>> args) =>
        [.. args.Where(a => a.Key is not ("text" or "message" or "task") || a.Value.Length <= MaxChip)
            .Select(a => a.Value.Length <= MaxChip ? a.Value : a.Value[..(MaxChip - 1)] + "…").Distinct().Take(MaxChips)];

    /// <summary>El valor de un dato en una línea: un texto, un número, una lista corta o cuántos son.</summary>
    static string? Value(string server, string tool, string key, JsonElement value)
    {
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => L.T("sí"),
            JsonValueKind.False => L.T("no"),
            JsonValueKind.Array when value.EnumerateArray().All(v => v.ValueKind is JsonValueKind.String or JsonValueKind.Number) && value.GetArrayLength() <= 6 =>
                string.Join(", ", value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText())),
            JsonValueKind.Array => value.GetArrayLength() == 1 ? L.T("1 elemento") : L.T("{0} elementos", value.GetArrayLength()),
            _ => null,
        };
        if (text is null) return null;
        // Lo propio de Claupet, con lo que la persona reconoce: el canvas por su título, los cambios contados, el porcentaje.
        if (server == CanvasMcp.Name)
        {
            if (key == "id" && tool.StartsWith("canvas_", StringComparison.Ordinal) && CanvasTitle(text) is { } canvas) text = "«" + canvas + "»";
            else if (key == "id" && tool is "session_read" or "session_send" && SessionShare.Read(text)?.Title is { Length: > 0 } session) text = "«" + session + "»";
            else if (key == "ops" && value.ValueKind == JsonValueKind.Array) text = value.GetArrayLength() == 1 ? L.T("1 cambio") : L.T("{0} cambios", value.GetArrayLength());
            else if (key == "percent" && tool == "progress_update" && double.TryParse(text.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
                text = "≈ " + Math.Round(percent).ToString(CultureInfo.InvariantCulture) + " %";
        }
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length <= MaxValue ? text : text[..(MaxValue - 1)] + "…";
    }

    static string? CanvasTitle(string id)
    {
        try { return CanvasStore.Default.Load(id)?.Title is { Length: > 0 } title ? title : null; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; } // un id que no es de un canvas
    }

    [GeneratedRegex("([a-z0-9])([A-Z])")]
    private static partial Regex Camel();

    /// <summary>
    /// Una clave que guarda algo secreto: «key» sola o al final de apiKey, access_key, private-key…; o con token, secret,
    /// password, auth, credential, cookie o bearer. «issueIdOrKey» o «keyword» no lo son.
    /// </summary>
    internal static bool IsSecret(string name)
    {
        var flat = new string([.. name.Where(char.IsLetterOrDigit)]).ToLowerInvariant();
        return flat is "key" or "pwd" or "pass" or "passcode" or "pin" or "otp" or "dsn" or "jwt" or "sig" or "signature"
            || SecretKey().IsMatch(flat) || SecretWord().IsMatch(flat);
    }

    /// <summary>El usuario y la clave dentro de una dirección: «esquema://usuario:clave@».</summary>
    [GeneratedRegex(@"(?<user>[a-z][a-z0-9+.\-]*://[^/\s:@]+):[^/\s@]+@", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPassword();

    /// <summary>Una clave dentro de una cadena de conexión: «Password=…» o «Pwd=…», hasta el punto y coma.</summary>
    [GeneratedRegex(@"(?<key>\b(?:password|pwd)\s*=\s*)[^;]+", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordSetting();

    /// <summary>
    /// Un valor con forma de clave o de token: 32 o más caracteres seguidos (sin espacios, puntos ni barras), con números y
    /// letras, y mayúsculas mezcladas o todo hexadecimal. Un nombre de archivo largo («guion_del_video_final_2026.md») no.
    /// </summary>
    internal static bool LooksLikeToken(string value) =>
        value.Length >= 32 && TokenShape().IsMatch(value) && value.Any(char.IsAsciiDigit) && value.Any(char.IsAsciiLetter)
        && ((value.Any(char.IsAsciiLetterUpper) && value.Any(char.IsAsciiLetterLower)) || value.All(c => char.IsAsciiHexDigit(c) || c == '-'));

    [GeneratedRegex("(api|access|private|secret|client|auth|signing|encryption|master|session|license)key$")]
    private static partial Regex SecretKey();

    [GeneratedRegex("token|secret|password|passwd|passphrase|authorization|^auth|credential|cookie|bearer")]
    private static partial Regex SecretWord();

    [GeneratedRegex(@"^[A-Za-z0-9_\-+=]+$")]
    private static partial Regex TokenShape();
}
