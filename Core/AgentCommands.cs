using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>Un comando de barra («/») que ofrece un agente en su sesión: su nombre (sin la barra) y qué hace, si lo dice.</summary>
sealed record AgentCommand(string Name, string? Description = null);

/// <summary>
/// Los comandos de barra de cada agente, leídos de la propia sesión: Claude Code los trae al abrir (system init,
/// «slash_commands») y avisa si cambian («commands_changed»); los agentes de ACP, con «available_commands_update». Se
/// guardan para la próxima vez, como los modelos: la lista sigue al agente aunque todavía no haya hablado.
/// </summary>
static class AgentCommands
{
    static readonly object Gate = new();
    static Dictionary<string, IReadOnlyList<AgentCommand>>? _known;

    static string FilePath => DataFolder.In("comandos-agentes.json");

    /// <summary>Lo último que dijo ese agente (una lista vacía si nunca dijo nada).</summary>
    public static IReadOnlyList<AgentCommand> Known(string kind)
    {
        lock (Gate) return All().TryGetValue(kind, out var list) ? list : [];
    }

    /// <summary>Lo que dijo la sesión: si cambió, se usa desde ya y se guarda para la próxima vez. Devuelve la lista ya fusionada.</summary>
    public static IReadOnlyList<AgentCommand> Learn(string kind, IReadOnlyList<AgentCommand> commands)
    {
        if (commands.Count == 0) return commands;
        lock (Gate)
        {
            var all = All();
            var merged = Merge(commands, all.TryGetValue(kind, out var known) ? known : []);
            if (merged.Count == 0) return merged;
            if (all.TryGetValue(kind, out var before) && before.SequenceEqual(merged)) return merged;
            all[kind] = merged;
            Save(FilePath, all);
            return merged;
        }
    }

    /// <summary>La lista de comandos de un aviso del agente. Cada uno puede venir solo con su nombre o con nombre y descripción.</summary>
    public static IReadOnlyList<AgentCommand> Parse(JsonElement commands)
    {
        if (commands.ValueKind != JsonValueKind.Array) return [];
        var list = new List<AgentCommand>();
        foreach (var item in commands.EnumerateArray())
        {
            string? name = item.ValueKind == JsonValueKind.String ? item.GetString() : Json.Str(item, "name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            // Los que el agente no deja escribir a la persona no van en la lista.
            if (item.ValueKind == JsonValueKind.Object
                && ((item.TryGetProperty("isHidden", out var hidden) && hidden.ValueKind == JsonValueKind.True)
                    || (item.TryGetProperty("userInvocable", out var invocable) && invocable.ValueKind == JsonValueKind.False))) continue;
            name = name.Trim().TrimStart('/');
            if (name.Length == 0) continue;
            var description = item.ValueKind == JsonValueKind.Object ? Json.Str(item, "description") : null;
            description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
            var known = list.FindIndex(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (known >= 0)
            {
                // Repetido: si esta vez trae la descripción, se queda con ella.
                if (list[known].Description is null && description is not null) list[known] = list[known] with { Description = description };
                continue;
            }
            list.Add(new AgentCommand(name, description));
        }
        return list;
    }

    /// <summary>Los de ahora, pero con la descripción que ya se sabía de los que llegan sin ella (el init solo manda el nombre).</summary>
    static IReadOnlyList<AgentCommand> Merge(IReadOnlyList<AgentCommand> commands, IReadOnlyList<AgentCommand> known)
    {
        var previous = known.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        return [.. commands.Select(c => c.Description is null && previous.TryGetValue(c.Name, out var before) && before.Description is { } description
            ? c with { Description = description } : c)];
    }

    static Dictionary<string, IReadOnlyList<AgentCommand>> All() => _known ??= Load(FilePath) ?? [];

    internal static Dictionary<string, IReadOnlyList<AgentCommand>>? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var all = new Dictionary<string, IReadOnlyList<AgentCommand>>(StringComparer.OrdinalIgnoreCase);
            foreach (var agent in doc.RootElement.EnumerateObject())
                if (agent.Value.ValueKind == JsonValueKind.Array && Parse(agent.Value) is { Count: > 0 } list)
                    all[agent.Name] = list;
            return all;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    internal static void Save(string path, IReadOnlyDictionary<string, IReadOnlyList<AgentCommand>> all)
    {
        try
        {
            var root = new JsonObject();
            foreach (var (kind, commands) in all)
            {
                var array = new JsonArray();
                foreach (var command in commands)
                    array.Add(new JsonObject { ["name"] = command.Name, ["description"] = command.Description });
                root[kind] = array;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
