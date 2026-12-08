using System.Diagnostics;

namespace Claupet;

/// <summary>Abre un archivo, una carpeta o una dirección web con el programa del sistema (Windows, macOS o Linux).</summary>
static class Shell
{
    public static void Open(string target)
    {
        try
        {
            var start = OperatingSystem.IsWindows() ? new ProcessStartInfo(target) { UseShellExecute = true }
                : new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { target }, UseShellExecute = false };
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { ErrorLog.Write(ex); }
    }

    /// <summary>Muestra el archivo o la carpeta en el Explorador de Windows o en el Finder, marcado; en Linux abre su carpeta.</summary>
    public static void Reveal(string path)
    {
        try
        {
            // explorer.exe quiere «/select,"ruta"» en un solo argumento, tal cual.
            var start = OperatingSystem.IsWindows() ? new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = false }
                : OperatingSystem.IsMacOS() ? new ProcessStartInfo("open") { ArgumentList = { "-R", path }, UseShellExecute = false }
                : new ProcessStartInfo("xdg-open") { ArgumentList = { Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? path }, UseShellExecute = false };
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { ErrorLog.Write(ex); }
    }
}
