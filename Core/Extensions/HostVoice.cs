using System.Text;

namespace Claupet;

/// <summary>
/// La voz para las extensiones (voice/speak, voice/listen y voice/synthesize): los idiomas de la voz de Claupet
/// (Supertonic 3), que Whisper también entiende, un nombre de archivo seguro y lo dicho guardado como WAV.
/// </summary>
static class HostVoice
{
    /// <summary>Los 31 idiomas de Supertonic 3 (la voz de Claupet), por su código ISO 639-1, según su ficha de modelo.</summary>
    public static readonly string[] Languages =
    [
        "en", "ko", "ja", "ar", "bg", "cs", "da", "de", "el", "es", "et", "fi", "fr", "hi", "hr", "hu",
        "id", "it", "lt", "lv", "nl", "pl", "pt", "ro", "ru", "sk", "sl", "sv", "tr", "uk", "vi",
    ];

    /// <summary>
    /// El idioma pedido, si es uno de Languages (sin mayúsculas ni región: «pt-BR» es «pt»); sin pedir ninguno, el de la
    /// app. Otro idioma no se acepta: la voz no lo hablaría bien.
    /// </summary>
    public static string Language(string? asked)
    {
        if (string.IsNullOrWhiteSpace(asked)) return L.Language;
        var code = asked.Trim().ToLowerInvariant().Split('-', '_')[0];
        return Languages.Contains(code)
            ? code
            : throw new ArgumentException(L.T("Idioma no disponible: «{0}». La voz de Claupet habla {1}.", asked, string.Join(", ", Languages)));
    }

    /// <summary>Un nombre de archivo seguro (letras, cifras, guiones y puntos, hasta 60), sin ruta; null si no queda nada.</summary>
    public static string? FileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var safe = new string(name.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').Take(60).ToArray()).Trim('.');
        return safe.Length > 0 ? safe : null;
    }

    /// <summary>Lo dicho como WAV de 16 bits y un canal, a su frecuencia (la voz de Claupet sale a 44,1 kHz).</summary>
    public static void WriteWav(string path, float[] samples, int rate)
    {
        using var w = new BinaryWriter(File.Create(path), Encoding.ASCII);
        w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples.Length * 2);
        foreach (var s in samples) w.Write((short)Math.Round(Math.Clamp(s, -1f, 1f) * short.MaxValue));
    }
}

/// <summary>
/// Lo que oye el micrófono mientras una extensión escucha (voice/listen), en trozos de 100 ms a 16 kHz. Termina cuando la
/// persona se calla después de hablar (silenceMs), si no empieza a hablar en waitMs, o al llegar a maxMs. Con los mismos
/// umbrales que el micrófono de Claupet (Transcriber): un golpe o el micrófono al abrirse no cuentan como voz.
/// </summary>
sealed class ListenBuffer(int maxMs, int silenceMs, int waitMs = 8000)
{
    readonly List<short> _pcm = [];
    readonly object _gate = new();
    int _ms, _quietMs, _loud;

    /// <summary>La persona habló (no fue solo ruido).</summary>
    public bool Spoke { get; private set; }

    public bool Done { get; private set; }

    public double Seconds { get { lock (_gate) return _pcm.Count / 16000.0; } }

    public short[] Pcm { get { lock (_gate) return [.. _pcm]; } }

    /// <summary>Suma un trozo; true si ya terminó (los que llegan después se ignoran). Llega del hilo del audio.</summary>
    public bool Add(short[] chunk)
    {
        lock (_gate)
        {
            if (Done) return true;
            _pcm.AddRange(chunk);
            var ms = chunk.Length * 1000 / 16000;
            _ms += ms;
            if (Rms(chunk) > Transcriber.QuietLevel)
            {
                _quietMs = 0;
                Spoke |= ++_loud >= Transcriber.VoiceChunks;
            }
            else _quietMs += ms;
            Done = _ms >= maxMs || (Spoke ? _quietMs >= silenceMs : _ms >= waitMs);
            return Done;
        }
    }

    static double Rms(short[] chunk)
    {
        if (chunk.Length == 0) return 0;
        double sum = 0;
        foreach (var s in chunk) sum += (double)s * s;
        return Math.Sqrt(sum / chunk.Length);
    }
}
