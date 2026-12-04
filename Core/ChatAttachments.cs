namespace Claupet;

/// <summary>
/// Los archivos adjuntos en el chat de Claupet Console: cómo quedan en la conversación y qué lee el asistente. El
/// asistente lee un archivo o una carpeta (AssistantRequest.File, con Read, Glob y Grep en ella): con varios, de una misma
/// carpeta, lee la carpeta y se le dice cuáles son.
/// </summary>
static class ChatAttachments
{
    /// <summary>Los que siguen existiendo, sin repetir.</summary>
    public static IReadOnlyList<string> Usable(IReadOnlyList<string>? files) =>
        files?.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? [];

    /// <summary>Lo que queda en la conversación: lo escrito y, debajo, los nombres de los adjuntos.</summary>
    public static string Turn(string text, IReadOnlyList<string> files)
    {
        if (files.Count == 0) return text;
        var names = files.Count == 1 ? L.T("Adjunto: {0}", Path.GetFileName(files[0])) : L.T("Adjuntos: {0}", Names(files));
        return text.Length > 0 ? text + "\n\n" + names : names;
    }

    /// <summary>Lo que lee el asistente: el archivo; con varios, su carpeta (si no son de la misma, el primero).</summary>
    public static string? Target(IReadOnlyList<string> files) => files.Count switch
    {
        0 => null,
        1 => files[0],
        _ => Folder(files) ?? files[0],
    };

    /// <summary>Lo que se le pide: con varios de una carpeta, cuáles son; lo escrito, debajo.</summary>
    public static string Prompt(string text, IReadOnlyList<string> files)
    {
        if (files.Count < 2 || Folder(files) is null) return text;
        var which = L.T("Mira estos archivos de la carpeta: {0}", Names(files));
        return text.Length > 0 ? which + "\n\n" + text : which;
    }

    /// <summary>La carpeta de todos, si es una sola; null si no.</summary>
    public static string? Folder(IReadOnlyList<string> files)
    {
        var folders = files.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return folders is [{ Length: > 0 } only] ? only : null;
    }

    static string Names(IReadOnlyList<string> files) => string.Join(", ", files.Select(Path.GetFileName));
}
