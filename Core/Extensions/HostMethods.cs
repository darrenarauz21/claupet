using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>
/// Un método de la API del anfitrión: su nombre, el permiso que pide (null: ninguno) y si es solo para extensiones (no
/// para la API local: necesita su carpeta, su canal o los archivos que eligió la persona).
/// </summary>
sealed record HostMethod(string Name, string? Permission, bool ExtensionOnly = false);

/// <summary>
/// La lista única de la API del anfitrión: de aquí salen los permisos que se comprueban, lo que es solo para extensiones,
/// las capacidades que se le dicen a cada extensión (initialize y host/info) y lo que se valida en «requires». La guía
/// (docs/extensiones/README.md) tiene la misma tabla y una prueba compara las dos.
/// </summary>
static class HostMethods
{
    public static readonly IReadOnlyList<HostMethod> All =
    [
        new("host/info", null),
        new("settings/get", null, ExtensionOnly: true),
        new("settings/set", null, ExtensionOnly: true),
        new("log", null, ExtensionOnly: true),
        new("pet/animate", ExtensionPermissions.Pet),
        new("pet/say", ExtensionPermissions.Pet),
        new("notice/show", ExtensionPermissions.Notices),
        new("island/card", ExtensionPermissions.Island),
        new("island/choose", ExtensionPermissions.Island),
        new("island/ask", ExtensionPermissions.Island),
        new("voice/speak", ExtensionPermissions.Voice),
        new("voice/stop", ExtensionPermissions.Voice),
        new("voice/voices", ExtensionPermissions.Voice),
        new("voice/synthesize", ExtensionPermissions.Voice, ExtensionOnly: true),
        new("voice/listen", ExtensionPermissions.Microphone, ExtensionOnly: true),
        new("voice/transcribe", null, ExtensionOnly: true),
        new("audio/play", ExtensionPermissions.Voice, ExtensionOnly: true),
        new("audio/stop", ExtensionPermissions.Voice, ExtensionOnly: true),
        // El permiso depende de la fuente: microphone o audio:system (PermissionFor).
        new("audio/subscribe", ExtensionPermissions.Microphone, ExtensionOnly: true),
        new("audio/unsubscribe", null, ExtensionOnly: true),
        new("files/pick", null, ExtensionOnly: true),
        new("claude/ask", ExtensionPermissions.Claude),
        new("assistant/ask", ExtensionPermissions.Assistant),
        new("sessions/list", ExtensionPermissions.Sessions),
        new("clipboard/read", ExtensionPermissions.Clipboard),
        new("clipboard/write", ExtensionPermissions.Clipboard),
    ];

    static readonly Dictionary<string, HostMethod> ByName = All.ToDictionary(m => m.Name, StringComparer.Ordinal);

    /// <summary>Cómo se escribe el nombre de un método (para «requires»): «log», «voice/speak», «audio/play»…</summary>
    static readonly Regex NamePattern = new(@"^[a-z][a-zA-Z]{0,31}(/[a-z][a-zA-Z]{0,31}){0,3}$", RegexOptions.CultureInvariant);

    public static HostMethod? Find(string name) => ByName.GetValueOrDefault(name);

    public static bool Known(string name) => ByName.ContainsKey(name);

    public static bool ValidName(string name) => NamePattern.IsMatch(name);

    /// <summary>
    /// El permiso que pide ese pedido: el de la lista o, en audio/subscribe, el de la fuente (source: system es
    /// audio:system). Para alguien que no es una extensión, no hay más que la lista.
    /// </summary>
    public static string? PermissionFor(string method, string? source) =>
        method == "audio/subscribe" && source == "system" ? ExtensionPermissions.SystemAudio : Find(method)?.Permission;

    /// <summary>Lo que puede pedir una extensión (todo) o un programa por la API local (sin lo que es solo para extensiones).</summary>
    public static IEnumerable<string> Available(bool extension) =>
        All.Where(m => extension || !m.ExtensionOnly).Select(m => m.Name);

    /// <summary>
    /// Lo que esta app sabe hacer, para que la extensión se adapte en vez de suponerlo por la versión: los métodos que puede
    /// pedir, los idiomas de la voz y los eventos (va en initialize y en host/info).
    /// </summary>
    public static JsonObject Capabilities(bool extension) => new()
    {
        ["methods"] = new JsonArray(Available(extension).Select(n => (JsonNode)n).ToArray()),
        ["languages"] = new JsonArray(HostVoice.Languages.Select(l => (JsonNode)l).ToArray()),
        ["events"] = new JsonArray(ExtensionManifest.EventNames.Select(e => (JsonNode)e).ToArray()),
    };

    /// <summary>Lo de «requires» que esta app no tiene (una extensión hecha para una versión más nueva).</summary>
    public static IReadOnlyList<string> Missing(IEnumerable<string> requires) => requires.Where(r => !Known(r)).ToList();
}
