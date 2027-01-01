using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>
/// Un archivo que un teléfono adjuntó, ya en el disco (claupet-link lo recibe, le pone un nombre suyo y después lo borra): dónde
/// está, cómo se llamaba allá, solo para mostrarlo, y su tipo (image/png…) si es una imagen de las que ven los agentes.
/// </summary>
sealed record PhoneFile(string Path, string Name, string? Image = null);

/// <summary>
/// Lo que un mensaje del teléfono lleva adjunto, listo para el agente como si se adjuntara en la caja: las imágenes, lo que se ve
/// en el pedido (sus marcas y los nombres), la nota con dónde está lo demás, que la persona no ve, y cómo se llama cada uno.
/// </summary>
sealed record PhoneAttached(IReadOnlyList<AgentImage> Images, string Marks, string? Note, IReadOnlyList<string> Names)
{
    /// <summary>Dónde está cada uno.</summary>
    public IReadOnlyList<string> Paths { get; init; } = [];
}

static partial class PhoneFiles
{
    /// <summary>Cuántos caben en un mensaje, y el lado más largo de una imagen: los agentes no ven más que eso.</summary>
    const int Most = 10, Side = 2000;

    /// <summary>Lo más largo que puede ser el nombre de un archivo.</summary>
    const int LongestName = 255;

    /// <summary>Donde los guarda claupet-link.</summary>
    static string Folder => DataFolder.In("telefonos", "adjuntos");

    /// <summary>Lo que cabe en un mensaje, para los teléfonos: lo mismo que en la caja.</summary>
    public static JsonObject Limits() => new() { ["largest"] = PastedImages.MaxBytes, ["most"] = Most, ["side"] = Side };

    /// <summary>Los que trae un pedido de claupet-link; ninguno si es uno de antes.</summary>
    public static IReadOnlyList<PhoneFile>? Read(JsonElement parameters) =>
        parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array && files.GetArrayLength() > 0
            ? [.. files.EnumerateArray().Select(f => Json.Str(f, "path") is { } path && Json.Str(f, "name") is { } name ? new PhoneFile(path, name, Json.Str(f, "image"))
                : throw new JsonRpcException(JsonRpcException.InvalidParams, "files"))]
            : null;

    /// <summary>
    /// Lanza IOException o UnauthorizedAccessException si uno ya no se puede leer, si no está suelto en su carpeta (folder; sin
    /// ella, la de claupet-link) o si no cabe.
    /// </summary>
    public static async Task<PhoneAttached?> LoadAsync(IReadOnlyList<PhoneFile>? files, string? folder = null)
    {
        if (files is not { Count: > 0 }) return null;
        if (files.Count > Most) throw new IOException($"{files.Count} > {Most}");
        files = [.. files.Select(f => f with { Path = Checked(f.Path, folder ?? Folder), Name = SessionTitles.Line(f.Name, LongestName) })];
        var images = new List<AgentImage>();
        var marks = new List<string>();
        var others = new List<string>();
        foreach (var file in files)
        {
            if (file.Image is { } type)
            {
                images.Add(new AgentImage(type, Convert.ToBase64String(await File.ReadAllBytesAsync(file.Path))) { Saved = file.Path });
                marks.Add($"[Imagen #{images.Count}]");
            }
            else
            {
                marks.Add(Shown(file));
                // Como JSON: el nombre lo puso otra persona y no puede pasar por parte de la nota.
                others.Add($"- {JsonSerializer.Serialize(file.Name)}: {JsonSerializer.Serialize(file.Path)}");
            }
        }
        var note = others.Count == 0 ? null
            : $"\n\n<{Workspace.Tag}>\nFiles the user attached to this message from their phone (name and where each one is, as JSON strings; read them from there and call them by their name):\n{string.Join('\n', others)}\n</{Workspace.Tag}>";
        return new PhoneAttached(images, string.Join(' ', marks), note, [.. files.Select(f => f.Name)]) { Paths = [.. files.Select(f => f.Path)] };
    }

    /// <summary>
    /// Borra lo que iba con un mensaje que se quitó sin que el agente lo leyera. Lo que no esté en la carpeta donde claupet-link
    /// los guarda no se toca; lo que no se pueda borrar lo borra él después.
    /// </summary>
    public static void Forget(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
            try
            {
                if (Inside(path, Folder) is { } file) File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
    }

    /// <summary>La ruta entera, si está suelto en esa carpeta; null si no.</summary>
    static string? Inside(string path, string folder)
    {
        if (!Path.IsPathFullyQualified(path) || path.Contains('\0')) return null;
        var file = Path.GetFullPath(path);
        return string.Equals(Path.GetDirectoryName(file), Path.GetFullPath(folder), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ? file : null;
    }

    static string Checked(string path, string folder)
    {
        if (Inside(path, folder) is not { } file || new DirectoryInfo(folder).LinkTarget is not null) throw new IOException(path);
        var info = new FileInfo(file);
        if (!info.Exists) throw new FileNotFoundException(null, file);
        return info.LinkTarget is null && info.Length <= PastedImages.MaxBytes ? file : throw new IOException(file);
    }

    /// <summary>
    /// El nombre, dentro del pedido. Lo puso cualquiera: sin lo que el agente tomaría por un comando («/» o «!», al empezar), por
    /// otro archivo («@») o por una nota de Claupet.
    /// </summary>
    static string Shown(PhoneFile file) =>
        string.IsNullOrWhiteSpace(file.Name) ? Path.GetFileName(file.Path) : Telling().Replace(file.Name, "_");

    [GeneratedRegex(@"[<>/\\]|(?<!\S)@|^!")]
    private static partial Regex Telling();
}
