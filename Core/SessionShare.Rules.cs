using System.Diagnostics;

namespace Claupet;

/// <summary>La clave de sesión y si un proceso sigue vivo, aparte para que cpt (Claupet.Cli) la enlace sin el resto de SessionShare.</summary>
static partial class SessionShare
{
    /// <summary>Una clave es la de CanvasAgentModel.NewKey (hexadecimal): nada que salga de la carpeta.</summary>
    public static bool IsKey(string? key) => key is { Length: > 0 and <= 32 } && key.All(char.IsAsciiHexDigit);

    internal static bool Alive(int pid)
    {
        if (pid == Environment.ProcessId) return true;
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception) { return false; }
    }
}
