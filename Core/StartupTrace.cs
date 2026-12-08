using System.Diagnostics;
using System.Globalization;

namespace Claupet;

/// <summary>
/// Marcas de tiempo del arranque, para medirlo (herramientas/medir_arranque.py). Solo escriben si la variable
/// CLAUPET_STARTUP_TRACE trae la ruta de un archivo; sin ella no hacen nada. Cada línea es «marca, tabulación,
/// milisegundos desde que empezó el proceso», así cuenta también lo que tarda .NET antes de llegar a Main.
/// </summary>
static class StartupTrace
{
    public const string Variable = "CLAUPET_STARTUP_TRACE";

    static readonly string? TraceFile = Environment.GetEnvironmentVariable(Variable);
    static readonly Lock Gate = new();

    public static bool Enabled => TraceFile is not null;

    public static void Mark(string name)
    {
        if (TraceFile is null) return;
        try
        {
            var elapsed = DateTime.Now - Process.GetCurrentProcess().StartTime;
            var line = string.Create(CultureInfo.InvariantCulture, $"{name}\t{elapsed.TotalMilliseconds:F0}\n");
            lock (Gate) File.AppendAllText(TraceFile, line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }
}
