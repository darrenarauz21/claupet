using System.Text;

namespace Claupet;

/// <summary>
/// Los archivos soltados o adjuntos cuando responde otro agente (AgentBrain), que no tiene herramientas: Claupet los lee y
/// se los entrega. De uno de texto va el contenido; una imagen o un PDF los adjunta el propio agente al mensaje (AgentAsk), y
/// de una carpeta van los nombres y su LÉEME. Así el agente ve eso y nada más del equipo.
/// </summary>
static class AgentFiles
{
    static readonly string[] Images = [".png", ".jpg", ".jpeg", ".webp", ".gif"];
    /// <summary>Lo que aceptan todos: más grande, el servicio lo rechaza.</summary>
    public const long MaxBytes = 10_000_000;
    /// <summary>Cuánto texto va en total, entre todos.</summary>
    const int MaxText = 200_000;
    const int MaxNames = 300, MaxDepth = 3, MaxReadme = 20_000;
    /// <summary>Carpetas de cosas generadas o descargadas: no dicen de qué se trata y llenarían la lista.</summary>
    static readonly string[] Noise = ["node_modules", "bin", "obj", "dist", "build", "target", "venv", "__pycache__"];

    public static bool IsImage(string path) => Images.Contains(Path.GetExtension(path).ToLowerInvariant());
    public static bool IsPdf(string path) => Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Las imágenes, todos. Un PDF, Gemini CLI y OpenCode (si su modelo no los lee, se lo dice para que avise). Codex no los
    /// acepta y Copilot CLI le pasa al modelo solo la ruta, que sin herramientas no puede abrir.
    /// </summary>
    public static bool Attaches(string kind, string path) => IsImage(path) || (IsPdf(path) && kind is (AgentKinds.Gemini or AgentKinds.OpenCode));

    /// <summary>El texto para el mensaje y lo que se adjunta; Error, si alguno no se puede leer (para mostrar).</summary>
    public static (string Text, IReadOnlyList<string> Attached, string? Error) Read(string kind, IReadOnlyList<string> files)
    {
        var (text, attached, left) = (new StringBuilder(), new List<string>(), MaxText);
        var name = AgentKinds.Label(kind);
        foreach (var file in files)
        {
            if (text.Length > 0) text.Append("\n\n");
            if (Directory.Exists(file))
            {
                text.Append(L.T("Mira esta carpeta: {0}", file)).Append("\n\n").Append(Folder(file));
                continue;
            }
            text.Append(L.T("Mira este archivo: {0}", file));
            if (IsImage(file) || IsPdf(file))
            {
                if (!Attaches(kind, file)) return ("", [], L.T("{0} no puede leer archivos PDF. Elija otro agente en Ajustes › Asistente.", name));
                if (Size(file) is not (> 0 and <= MaxBytes)) return ("", [], L.T("No se pudo leer «{0}»: está vacío o pasa de {1} MB.", Path.GetFileName(file), MaxBytes / 1_000_000));
                attached.Add(file);
                text.Append("\n\n").Append(L.T("(va adjunto a este mensaje)"));
                continue;
            }
            if (Assistant.TextFile(file) is not { } content || (left -= content.Length) < 0)
                return ("", [], L.T("{0} puede leer imágenes y archivos de texto de hasta 200 KB en total: «{1}» no entra.", name, Path.GetFileName(file)));
            text.Append("\n\n").Append(content);
        }
        return (text.ToString(), attached, null);
    }

    static long Size(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Los nombres de una carpeta, por niveles, y su LÉEME. Sin lo oculto ni los enlaces: no se sale de ella.</summary>
    internal static string Folder(string root)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        var (names, more, readme) = (new List<string>(), false, (string?)null);
        var pending = new Queue<(DirectoryInfo Folder, int Depth)>([(new DirectoryInfo(root), 1)]);
        while (pending.Count > 0 && !more)
        {
            var (folder, depth) = pending.Dequeue();
            List<FileSystemInfo> entries;
            try { entries = [.. folder.EnumerateFileSystemInfos("*", options).Where(e => e.Name[0] != '.').Take(5_000).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)]; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var entry in entries)
            {
                if (names.Count == MaxNames) { more = true; break; }
                var relative = Path.GetRelativePath(root, entry.FullName).Replace('\\', '/');
                if (entry is DirectoryInfo inner)
                {
                    names.Add(relative + "/");
                    if (depth < MaxDepth && !Noise.Contains(entry.Name.ToLowerInvariant())) pending.Enqueue((inner, depth + 1));
                    continue;
                }
                names.Add($"{relative} ({Math.Max(1, ((FileInfo)entry).Length / 1024)} KB)");
                if (depth == 1 && readme is null && Path.GetFileNameWithoutExtension(entry.Name).Equals("readme", StringComparison.OrdinalIgnoreCase)) readme = entry.FullName;
            }
        }
        var text = new StringBuilder(L.T("De esta carpeta solo ves los nombres, no el contenido de sus archivos:")).Append('\n');
        text.Append(names.Count == 0 ? L.T("(vacía)") : string.Join("\n", names));
        if (more) text.Append("\n…");
        if (readme is not null && Assistant.TextFile(readme) is { Length: > 0 } about)
            text.Append("\n\n").Append(Path.GetFileName(readme)).Append(":\n").Append(about.Length > MaxReadme ? about[..MaxReadme] + "…" : about);
        return text.ToString();
    }
}
