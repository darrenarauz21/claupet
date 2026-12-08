using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// Pone y quita los hooks de esta app en el settings.json de una carpeta de Claude Code, sin tocar el
/// resto del archivo: Notification (avisos de permisos) y PermissionRequest (permisos y preguntas
/// respondidos desde la isla, que espera hasta 120 s). Antes de cambiarlo guarda un respaldo junto a él.
/// </summary>
static class HookInstaller
{
    public enum State { Missing, Installed, Outdated, Unreadable }

    static readonly JsonDocumentOptions ReadOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };
    static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Claupet.exe --hook: corre como hook de Claude Code (el aviso de permisos; con --permission, la isla).</summary>
    public const string HookFlag = "--hook", PermissionFlag = "--permission";

    /// <summary>
    /// El nombre de antes de --permission. Queda en el settings.json de quien instaló el hook con una versión anterior: la
    /// app lo sigue aceptando y lo da por instalado (no pide configurarlo otra vez).
    /// </summary>
    public const string LegacyPermissionFlag = "--permiso";

    public static string Command(string exePath) => $"\"{exePath}\" {HookFlag}";

    /// <summary>El hook de los permisos y las preguntas en la isla.</summary>
    public static string ApprovalsCommand(string exePath) => $"\"{exePath}\" {HookFlag} {PermissionFlag}";

    /// <summary>El mismo hook, como lo instalaban las versiones anteriores.</summary>
    static string LegacyApprovalsCommand(string exePath) => $"\"{exePath}\" {HookFlag} {LegacyPermissionFlag}";

    /// <summary>Los argumentos piden el hook de los permisos en la isla (con el nombre de ahora o el de antes).</summary>
    public static bool IsApprovals(string[] args) => args.Contains(PermissionFlag) || args.Contains(LegacyPermissionFlag);

    /// <summary>
    /// El evento que Claude Code le pasa al hook, que siempre llega en UTF-8. Console.In no sirve: en Windows, la app
    /// (sin consola) lo lee con la página de códigos del sistema y «¿Qué · menú» llega como «Â¿QuÃ© Â· menÃº».
    /// </summary>
    public static string ReadEvent(Stream input)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false));
        return reader.ReadToEnd();
    }

    const string ApprovalsEvent = "PermissionRequest";

    /// <summary>Lo mismo que Status, para el hook de los permisos en la isla.</summary>
    public static State ApprovalsStatus(string configDir, string exePath)
    {
        var path = SettingsPath(configDir);
        if (!File.Exists(path)) return State.Missing;
        try
        {
            var commands = OurCommands(Parse(File.ReadAllText(path)), ApprovalsEvent).ToList();
            if (commands.Count == 0) return State.Missing;
            return commands.Any(c => string.Equals(c, ApprovalsCommand(exePath), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c, LegacyApprovalsCommand(exePath), StringComparison.OrdinalIgnoreCase))
                ? State.Installed : State.Outdated;
        }
        catch (Exception) { return State.Unreadable; }
    }

    /// <summary>Deja un único hook de permisos de la app apuntando a este .exe, con 120 s para que la persona responda.</summary>
    public static string? InstallApprovals(string configDir, string exePath) => Edit(configDir, root =>
    {
        RemoveOurs(root, ApprovalsEvent);
        if (root["hooks"] is not JsonObject hooks) root["hooks"] = hooks = new JsonObject();
        if (hooks[ApprovalsEvent] is not JsonArray groups) hooks[ApprovalsEvent] = groups = new JsonArray();
        groups.Add(new JsonObject
        {
            ["hooks"] = new JsonArray(new JsonObject
            {
                ["type"] = "command", ["command"] = ApprovalsCommand(exePath), ["timeout"] = Approvals.DecisionSeconds + 10,
            }),
        });
    });

    public static string SettingsPath(string configDir) => Path.Combine(configDir, "settings.json");

    /// <summary>Carpetas de Claude Code donde puede ir el hook: las de las cuentas y las ~/.claude* que existan.</summary>
    public static List<string> ConfigDirs(IEnumerable<string> accounts)
    {
        var dirs = accounts.ToList();
        try
        {
            dirs.AddRange(Directory.EnumerateDirectories(Account.Home, ".claude*")
                .Where(d => Directory.Exists(Path.Combine(d, "projects")) || Directory.Exists(Path.Combine(d, "sessions"))
                    || File.Exists(Path.Combine(d, "settings.json"))));
        }
        catch (Exception) { }
        return dirs.Select(Account.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(d => d).ToList();
    }

    /// <summary>Installed: apunta a este .exe. Outdated: hay un hook de la app, pero a otra ruta.</summary>
    public static State Status(string configDir, string exePath)
    {
        var path = SettingsPath(configDir);
        if (!File.Exists(path)) return State.Missing;
        try
        {
            var commands = OurCommands(Parse(File.ReadAllText(path)), "Notification").ToList();
            if (commands.Count == 0) return State.Missing;
            return commands.Any(c => string.Equals(c, Command(exePath), StringComparison.OrdinalIgnoreCase))
                ? State.Installed : State.Outdated;
        }
        catch (Exception) { return State.Unreadable; }
    }

    /// <summary>Deja un único hook de la app apuntando a este .exe (corrige uno viejo si lo hay).</summary>
    public static string? Install(string configDir, string exePath) => Edit(configDir, root =>
    {
        RemoveOurs(root, "Notification");
        if (root["hooks"] is not JsonObject hooks) root["hooks"] = hooks = new JsonObject();
        if (hooks["Notification"] is not JsonArray groups) hooks["Notification"] = groups = new JsonArray();
        groups.Add(new JsonObject
        {
            ["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = Command(exePath) }),
        });
    });

    /// <summary>Quita solo el hook de los permisos en la isla.</summary>
    public static string? UninstallApprovals(string configDir) =>
        File.Exists(SettingsPath(configDir)) ? Edit(configDir, root => RemoveOurs(root, ApprovalsEvent)) : null;

    /// <summary>Quita los dos hooks de la app (avisos y permisos en la isla).</summary>
    public static string? Uninstall(string configDir) =>
        File.Exists(SettingsPath(configDir)) ? Edit(configDir, root => { RemoveOurs(root, "Notification"); RemoveOurs(root, ApprovalsEvent); }) : null;

    /// <summary>Aplica el cambio con respaldo y escritura atómica. Devuelve la ruta del respaldo.</summary>
    static string? Edit(string configDir, Action<JsonObject> change)
    {
        var path = SettingsPath(configDir);
        var exists = File.Exists(path);
        var root = (exists ? Parse(File.ReadAllText(path)) : new JsonObject()) as JsonObject
            ?? throw new InvalidDataException(L.T("settings.json no contiene un objeto JSON."));

        change(root);
        var output = root.ToJsonString(WriteOptions);
        Parse(output); // si el resultado no es JSON válido, no se escribe nada

        string? backup = null;
        if (exists)
        {
            backup = $"{path}.respaldo-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(path, backup, overwrite: true);
        }
        Directory.CreateDirectory(configDir);
        var temp = path + ".tmp";
        File.WriteAllText(temp, output + Environment.NewLine);
        File.Move(temp, path, overwrite: true);
        return backup;
    }

    static void RemoveOurs(JsonObject root, string hookEvent)
    {
        if (root["hooks"] is not JsonObject hooks || hooks[hookEvent] is not JsonArray groups) return;
        for (var i = groups.Count - 1; i >= 0; i--)
        {
            if (groups[i]?["hooks"] is not JsonArray list) continue;
            for (var j = list.Count - 1; j >= 0; j--)
                if (IsOurs(list[j])) list.RemoveAt(j);
            if (list.Count == 0) groups.RemoveAt(i);
        }
        if (groups.Count == 0) hooks.Remove(hookEvent);
        if (hooks.Count == 0) root.Remove("hooks");
    }

    static IEnumerable<string> OurCommands(JsonNode? root, string hookEvent)
    {
        if (root?["hooks"]?[hookEvent] is not JsonArray groups) yield break;
        foreach (var group in groups)
            if (group?["hooks"] is JsonArray list)
                foreach (var hook in list)
                    if (IsOurs(hook)) yield return CommandOf(hook)!;
    }

    static bool IsOurs(JsonNode? hook) =>
        CommandOf(hook) is { } command
        && NamesApp(command)
        && command.Contains("--hook", StringComparison.Ordinal);

    /// <summary>
    /// El texto nombra el .exe de la app. También el nombre de antes de Claupet (ClaudeUsageTray): así sus
    /// hooks salen como Outdated y el asistente los apunta al .exe nuevo.
    /// </summary>
    public static bool NamesApp(string text) =>
        text.Contains("Claupet", StringComparison.OrdinalIgnoreCase)
        || text.Contains("ClaudeUsageTray", StringComparison.OrdinalIgnoreCase);

    static string? CommandOf(JsonNode? hook) =>
        hook?["command"] is JsonValue value && value.TryGetValue<string>(out var command) ? command : null;

    static JsonNode? Parse(string text) => JsonNode.Parse(text, documentOptions: ReadOptions);
}
