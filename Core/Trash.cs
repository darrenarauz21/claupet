using System.Runtime.Versioning;
using System.Text;

namespace Claupet;

/// <summary>Algo que se mandó a la Papelera: dónde estaba y dónde quedó (para devolverlo con Deshacer).</summary>
sealed record TrashItem(string Original, string Stored, string? Info);

/// <summary>
/// Manda archivos y carpetas a la Papelera del sistema, nunca los borra del todo, y los devuelve con Deshacer. Windows:
/// la Papelera de Windows (y su $I…, que dice de dónde vino cada cosa). Linux: la de freedesktop
/// (~/.local/share/Trash, la de Nautilus y Dolphin). macOS: ~/.Trash.
/// </summary>
static class Trash
{
    /// <summary>En las pruebas, otra carpeta en vez de la Papelera de verdad (como en Linux: files e info).</summary>
    internal static string? FolderForTests { get; set; }

    /// <summary>Lo manda a la Papelera. IOException con el motivo si no se pudo (y entonces no se borró nada).</summary>
    public static TrashItem Send(string path)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!File.Exists(path) && !Directory.Exists(path)) throw new IOException(L.T("«{0}» ya no está.", Path.GetFileName(path)));
        if (FolderForTests is null && OperatingSystem.IsWindows()) return SendWindows(path);
        if (FolderForTests is null && OperatingSystem.IsMacOS()) return SendTo(path, Path.Combine(Home, ".Trash"), info: null);
        var root = FolderForTests ?? Path.Combine(Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } data ? data : Path.Combine(Home, ".local", "share"), "Trash");
        return SendTo(path, Path.Combine(root, "files"), Path.Combine(root, "info"));
    }

    /// <summary>Lo devuelve a donde estaba. IOException si ya hay algo ahí o la Papelera ya no lo tiene.</summary>
    public static void Restore(TrashItem item)
    {
        if (File.Exists(item.Original) || Directory.Exists(item.Original))
            throw new IOException(L.T("Ya hay otro «{0}» en ese lugar.", Path.GetFileName(item.Original)));
        Directory.CreateDirectory(Path.GetDirectoryName(item.Original)!);
        if (Directory.Exists(item.Stored)) Directory.Move(item.Stored, item.Original);
        else if (File.Exists(item.Stored)) File.Move(item.Stored, item.Original);
        else throw new IOException(L.T("«{0}» ya no está en la Papelera.", Path.GetFileName(item.Original)));
        if (item.Info is { } info) try { File.Delete(info); } catch (IOException) { }
    }

    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Linux y macOS: se mueve con un nombre que no choque y, en freedesktop, su .trashinfo con la ruta y la fecha.</summary>
    static TrashItem SendTo(string path, string files, string? info)
    {
        Directory.CreateDirectory(files);
        if (info is not null) Directory.CreateDirectory(info);
        var name = Path.GetFileName(path);
        var stored = Path.Combine(files, name);
        for (var n = 2; File.Exists(stored) || Directory.Exists(stored) || (info is not null && File.Exists(Path.Combine(info, Path.GetFileName(stored) + ".trashinfo"))); n++)
            stored = Path.Combine(files, $"{Path.GetFileNameWithoutExtension(name)} {n}{Path.GetExtension(name)}");
        string? infoFile = null;
        if (info is not null)
        {
            infoFile = Path.Combine(info, Path.GetFileName(stored) + ".trashinfo");
            File.WriteAllText(infoFile, $"[Trash Info]\nPath={Uri.EscapeDataString(path).Replace("%2F", "/")}\nDeletionDate={DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n", new UTF8Encoding(false));
        }
        try
        {
            if (Directory.Exists(path)) Directory.Move(path, stored);
            else File.Move(path, stored);
        }
        catch (IOException ex)
        {
            // Otro disco: mover a la Papelera no se puede, y borrar del todo no se hace sin preguntar.
            if (infoFile is not null) try { File.Delete(infoFile); } catch (IOException) { }
            throw new IOException(L.T("No se pudo mandar a la Papelera: {0}", ex.Message), ex);
        }
        return new TrashItem(path, stored, infoFile);
    }

    [SupportedOSPlatform("windows")]
    static TrashItem SendWindows(string path)
    {
        var since = DateTime.UtcNow.AddSeconds(-2);
        try
        {
            if (Directory.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception ex) when (ex is OperationCanceledException or UnauthorizedAccessException)
        {
            throw new IOException(L.T("No se pudo mandar a la Papelera: {0}", ex.Message), ex);
        }
        // Dónde lo dejó Windows: el $I… más nuevo que dice venir de esa ruta; su $R… es lo que se devuelve.
        var found = FindInRecycleBin(path, since);
        return found ?? new TrashItem(path, "", null);
    }

    [SupportedOSPlatform("windows")]
    static TrashItem? FindInRecycleBin(string path, DateTime since)
    {
        try
        {
            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
            if (sid is null || Path.GetPathRoot(path) is not { Length: > 0 } drive) return null;
            var bin = Path.Combine(drive, "$Recycle.Bin", sid);
            if (!Directory.Exists(bin)) return null;
            return new DirectoryInfo(bin).EnumerateFiles("$I*")
                .Where(f => f.LastWriteTimeUtc >= since)
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Where(f => string.Equals(OriginalFromInfo(File.ReadAllBytes(f.FullName)), path, StringComparison.OrdinalIgnoreCase))
                .Select(f => new TrashItem(path, Path.Combine(bin, "$R" + f.Name[2..]), f.FullName))
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// La ruta original en un $I… de la Papelera de Windows. Versión 2 (Windows 10 y 11): 8 bytes de versión, 8 del
    /// tamaño, 8 de la fecha, 4 con el largo (en caracteres, con el 0 final) y la ruta en UTF-16. Versión 1: la ruta en
    /// 520 bytes fijos desde el byte 24.
    /// </summary>
    internal static string? OriginalFromInfo(byte[] data)
    {
        if (data.Length < 28) return null;
        var version = BitConverter.ToInt64(data, 0);
        string text;
        if (version == 2)
        {
            var chars = BitConverter.ToInt32(data, 24);
            if (chars <= 0 || 28 + chars * 2 > data.Length) return null;
            text = Encoding.Unicode.GetString(data, 28, chars * 2);
        }
        else if (version == 1 && data.Length >= 24 + 2) text = Encoding.Unicode.GetString(data, 24, Math.Min(520, data.Length - 24));
        else return null;
        var end = text.IndexOf('\0');
        return end >= 0 ? text[..end] : text;
    }
}
