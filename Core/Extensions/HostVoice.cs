using System.Text;

namespace Claupet;

/// <summary>
/// La voz para las extensiones (voice/speak, voice/listen, voice/synthesize, voice/transcribe y audio/play): los idiomas
/// de la voz de Claupet (Supertonic 3), que Whisper también entiende, un nombre de archivo seguro y los WAV (guardar lo
/// dicho y leer el de una extensión).
/// </summary>
static class HostVoice
{
    /// <summary>Los 31 idiomas de Supertonic 3 (la voz de Claupet), por su código ISO 639-1, según su ficha de modelo.</summary>
    public static readonly string[] Languages =
    [
        "en", "ko", "ja", "ar", "bg", "cs", "da", "de", "el", "es", "et", "fi", "fr", "hi", "hr", "hu",
        "id", "it", "lt", "lv", "nl", "pl", "pt", "ro", "ru", "sk", "sl", "sv", "tr", "uk", "vi",
    ];

    /// <summary>Los idiomas que declaran las extensiones de texto a voz encendidas. Lo pone la app.</summary>
    public static Func<IEnumerable<string>>? Extra { get; set; }

    /// <summary>Lo que se puede decir: los de la voz de Claupet y los de las extensiones de texto a voz (VoiceRouting).</summary>
    public static IReadOnlyList<string> Spoken => [.. Languages.Concat(Extra?.Invoke() ?? []).Distinct()];

    /// <summary>
    /// El idioma pedido, si es uno de Spoken (sin mayúsculas ni región: «pt-BR» es «pt»); sin pedir ninguno, el de la
    /// app. Otro idioma no se acepta: ninguna voz lo hablaría bien.
    /// </summary>
    public static string Language(string? asked)
    {
        if (string.IsNullOrWhiteSpace(asked)) return L.Language;
        var code = VoiceRouting.Base(asked);
        var spoken = Spoken;
        return spoken.Contains(code)
            ? code
            : throw new ArgumentException(L.T("Idioma no disponible: «{0}». La voz de Claupet habla {1}.", asked, string.Join(", ", spoken)));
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

    /// <summary>Un WAV de más de esto no se lee (10 minutos estéreo a 48 kHz en 32 bits caben).</summary>
    const long MaxWavBytes = 256L << 20;

    /// <summary>
    /// Un WAV (PCM de 8, 16, 24 o 32 bits, o flotante de 32; de 1 a 8 canales; de 8 a 192 kHz) en un canal, con muestras de
    /// -1 a 1, y su frecuencia. Lanza InvalidDataException si no es un WAV que se entienda o si dura más de maxSeconds.
    /// </summary>
    public static (float[] Samples, int Rate) ReadWav(string path, int maxSeconds)
    {
        var name = Path.GetFileName(path);
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxWavBytes) throw new InvalidDataException(L.T("«{0}» es demasiado grande para leerlo.", name));
        using var r = new BinaryReader(stream, Encoding.ASCII);
        var head = r.ReadBytes(12);
        if (head.Length < 12 || Encoding.ASCII.GetString(head, 0, 4) != "RIFF" || Encoding.ASCII.GetString(head, 8, 4) != "WAVE")
            throw new InvalidDataException(L.T("«{0}» no es un WAV.", name));
        int format = 0, channels = 0, rate = 0, bits = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            var id = Encoding.ASCII.GetString(r.ReadBytes(4));
            var size = r.ReadUInt32();
            var next = stream.Position + size + (size & 1);
            if (id == "fmt " && size >= 16)
            {
                format = r.ReadUInt16();
                channels = r.ReadUInt16();
                rate = r.ReadInt32();
                r.ReadInt32();
                r.ReadUInt16();
                bits = r.ReadUInt16();
                // WAVE_FORMAT_EXTENSIBLE: el formato de verdad son los primeros 2 bytes del subformato.
                if (format == 0xFFFE && size >= 40)
                {
                    r.ReadBytes(8);
                    format = r.ReadUInt16();
                }
            }
            else if (id == "data")
            {
                var pcm = format == 1 && bits is 8 or 16 or 24 or 32;
                var flt = format == 3 && bits == 32;
                if (!(pcm || flt) || channels is < 1 or > 8 || rate is < 8000 or > 192_000)
                    throw new InvalidDataException(L.T("«{0}» no es un WAV que Claupet sepa leer (PCM o flotante, de 8 a 192 kHz).", name));
                var bytes = (int)Math.Min(size, stream.Length - stream.Position);
                var frame = channels * bits / 8;
                var frames = bytes / frame;
                if (frames > (long)maxSeconds * rate)
                    throw new InvalidDataException(maxSeconds % 60 == 0
                        ? L.T("«{0}» dura más de {1} minutos.", name, maxSeconds / 60)
                        : L.T("«{0}» dura más de {1} segundos.", name, maxSeconds));
                var data = r.ReadBytes(frames * frame);
                var samples = new float[frames];
                var at = 0;
                for (var i = 0; i < frames; i++)
                {
                    double sum = 0;
                    for (var c = 0; c < channels; c++)
                    {
                        sum += bits switch
                        {
                            8 => (data[at] - 128) / 128.0,
                            16 => BitConverter.ToInt16(data, at) / 32768.0,
                            24 => ((data[at] | data[at + 1] << 8 | (sbyte)data[at + 2] << 16)) / 8388608.0,
                            _ when flt => BitConverter.ToSingle(data, at),
                            _ => BitConverter.ToInt32(data, at) / 2147483648.0,
                        };
                        at += bits / 8;
                    }
                    samples[i] = (float)Math.Clamp(sum / channels, -1, 1);
                }
                return (samples, rate);
            }
            if (next > stream.Length) break;
            stream.Position = next;
        }
        throw new InvalidDataException(L.T("«{0}» no es un WAV que Claupet sepa leer (PCM o flotante, de 8 a 192 kHz).", name));
    }

    /// <summary>
    /// Lo que oye Whisper: 16 kHz, un canal, 16 bits. Al bajar la frecuencia, cada muestra es el promedio de las que cubre
    /// (así no se cuelan los agudos como ruido); al subirla, se interpola.
    /// </summary>
    public static short[] ToPcm16k(float[] samples, int rate)
    {
        const int target = 16000;
        if (samples.Length == 0 || rate <= 0) return [];
        var count = (int)((long)samples.Length * target / rate);
        var pcm = new short[count];
        var step = rate / (double)target;
        for (var i = 0; i < count; i++)
        {
            double value;
            if (step > 1)
            {
                var from = (int)(i * step);
                var to = Math.Min(samples.Length, Math.Max(from + 1, (int)((i + 1) * step)));
                double sum = 0;
                for (var j = from; j < to; j++) sum += samples[j];
                value = sum / (to - from);
            }
            else
            {
                var at = i * step;
                var j = (int)at;
                var next = Math.Min(j + 1, samples.Length - 1);
                value = samples[j] + (samples[next] - samples[j]) * (at - j);
            }
            pcm[i] = (short)Math.Round(Math.Clamp(value, -1, 1) * short.MaxValue);
        }
        return pcm;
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
