using System.Globalization;

namespace Claupet;

/// <summary>
/// Cuánto tarda cada etapa de una pregunta por voz, contado desde que el micrófono deja de grabar: pasar a texto
/// (Whisper), la primera palabra de la respuesta, la respuesta completa y cuando la voz empieza a sonar. Cada
/// pregunta deja una línea en tiempos-voz.log (las últimas Kept), con la espera al callar que había elegida. Solo
/// cuenta lo que empezó con el micrófono: una pregunta escrita no deja línea.
/// </summary>
static class VoiceTimings
{
    public const string Text = "texto", FirstWord = "primera palabra", Answer = "respuesta", Voice = "voz";
    public const int Kept = 200;

    static readonly object Gate = new();
    static long _start;
    static int _pauseMs;
    static List<(string Stage, long Ms)>? _marks;

    /// <summary>El reloj en milisegundos; las pruebas ponen el suyo.</summary>
    public static Func<long> Clock { get; set; } = () => Environment.TickCount64;

    /// <summary>Dónde se guarda; las pruebas ponen el suyo.</summary>
    public static string LogPath { get; set; } = DataFolder.In("tiempos-voz.log");

    /// <summary>El micrófono dejó de grabar: empieza a contar una pregunta (pauseMs: la espera al callar elegida).</summary>
    public static void Begin(int pauseMs)
    {
        lock (Gate)
        {
            _start = Clock();
            _pauseMs = pauseMs;
            _marks = [];
        }
    }

    /// <summary>Llegó a esa etapa (la primera vez cuenta).</summary>
    public static void Mark(string stage)
    {
        lock (Gate)
        {
            if (_marks is null || _marks.Any(m => m.Stage == stage)) return;
            _marks.Add((stage, Clock() - _start));
        }
    }

    /// <summary>Se canceló o no se entendió nada: no deja línea.</summary>
    public static void Cancel()
    {
        lock (Gate) _marks = null;
    }

    /// <summary>Terminó: guarda su línea (si estaba contando).</summary>
    public static void End()
    {
        string line;
        lock (Gate)
        {
            if (_marks is null) return;
            line = Line(DateTime.Now, _pauseMs, _marks);
            _marks = null;
        }
        try
        {
            var lines = File.Exists(LogPath) ? File.ReadAllLines(LogPath).ToList() : [];
            lines.Add(line);
            File.WriteAllLines(LogPath, lines.TakeLast(Kept));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
    }

    /// <summary>«2026-12-08 21:40:01 · espera al callar 1800 ms · texto 1450 ms · …», cada etapa desde que dejó de grabar.</summary>
    internal static string Line(DateTime at, int pauseMs, IEnumerable<(string Stage, long Ms)> marks) =>
        string.Join(" · ", new[] { at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), $"espera al callar {pauseMs} ms" }
            .Concat(marks.Select(m => $"{m.Stage} {m.Ms} ms")));

    /// <summary>Las últimas líneas, para el diagnóstico.</summary>
    public static IReadOnlyList<string> Last(int count)
    {
        try { return File.Exists(LogPath) ? File.ReadAllLines(LogPath).TakeLast(count).ToList() : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
}
