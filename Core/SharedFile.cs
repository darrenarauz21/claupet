using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Claupet;

/// <summary>
/// Los archivos que leen y escriben varios procesos a la vez (la Console y el servidor MCP de cada sesión): los canvas y los
/// planes. Leer no impide que otro lo reemplace, reemplazarlo espera a quien lo tenga abierto, y leer y volver a escribir va
/// con un candado, para que dos cambios a la vez no se pisen.
/// </summary>
static class SharedFile
{
    /// <summary>
    /// Lee todo el texto dejando que otro lo escriba o lo reemplace mientras tanto. File.ReadAllText no lo deja: en Windows,
    /// quien guardaba justo entonces recibía «Access to the path is denied».
    /// </summary>
    public static string ReadAllText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Escribe en un archivo de al lado y lo pone en su lugar: quien lo lee nunca lo ve a medias. Si otro programa lo tiene
    /// abierto (un editor, el antivirus), insiste hasta 2 s; después sale el error de verdad y el archivo queda como estaba.
    /// Quien la llama tiene el candado: el nombre de al lado es siempre el mismo.
    /// </summary>
    public static void Replace(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        var until = DateTime.UtcNow.AddSeconds(2);
        while (true)
        {
            try
            {
                if (!RenameOver(temp, path)) File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow < until)
                {
                    Thread.Sleep(25);
                    continue;
                }
                try { File.Delete(temp); }
                catch (Exception left) when (left is IOException or UnauthorizedAccessException) { }
                throw;
            }
        }
    }

    /// <summary>
    /// En Windows, File.Move no reemplaza un archivo que otro está leyendo, aunque lo comparta, y File.Replace lo deja un
    /// instante sin existir (quien lo lee justo entonces cree que se borró). El cambio de nombre al estilo POSIX hace lo de
    /// Linux y macOS: de una vez, y quien ya lo leía termina con el de antes. False si no se pudo (otro sistema, un disco
    /// que no lo tiene, alguien que no lo comparte): queda File.Move.
    /// </summary>
    static bool RenameOver(string from, string to)
    {
        if (!OperatingSystem.IsWindows()) return false;
        const uint Delete = 0x00010000, Synchronize = 0x00100000, ShareAll = 7, OpenExisting = 3;
        const int RenameInfoEx = 22, ReplaceIfExists = 1, PosixSemantics = 2;
        using var file = CreateFileW(from, Delete | Synchronize, ShareAll, 0, OpenExisting, 0, 0);
        if (file.IsInvalid) return false;
        // FILE_RENAME_INFO: las opciones, la carpeta (ninguna), el largo del nombre en bytes y el nombre.
        var name = Encoding.Unicode.GetBytes(Path.GetFullPath(to));
        var (length, start) = (2 * IntPtr.Size, 2 * IntPtr.Size + 4);
        var info = new byte[start + name.Length + 2];
        BitConverter.TryWriteBytes(info, ReplaceIfExists | PosixSemantics);
        BitConverter.TryWriteBytes(info.AsSpan(length), name.Length);
        name.CopyTo(info, start);
        return SetFileInformationByHandle(file, RenameInfoEx, info, info.Length);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, byte[] info, int size);

    /// <summary>Cuánto se espera el candado (las pruebas que lo disputan a propósito lo alargan: con el equipo ocupado, tarda más).</summary>
    internal static TimeSpan LockWait { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Un candado entre procesos: un archivo abierto sin compartir. Si otro lo tiene, se espera (LockWait) y después sale
    /// una CanvasException con busy.
    /// </summary>
    public static T WithLock<T>(string path, Func<string> busy, Func<T> action)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var until = DateTime.UtcNow + LockWait;
        while (true)
        {
            FileStream? handle = null;
            try { handle = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (DateTime.UtcNow < until) { Thread.Sleep(25); continue; }
            catch (IOException) { throw new CanvasException(busy()); }
            using (handle) return action();
        }
    }
}
