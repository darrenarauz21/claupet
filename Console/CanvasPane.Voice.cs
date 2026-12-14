namespace Claupet;

using System.Text.Json;

/// <summary>
/// La voz de la pizarra, que es de la bandeja (otro proceso): el micrófono de la barra para pedir (lo oído vuelve a la
/// caja de la página) y la voz que lee la explicación por pasos (la página espera a que termine para pasar al siguiente).
/// Sin la bandeja, el micrófono avisa y la página lee con la voz del sistema.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>Le manda un mensaje a la bandeja; false si no está conectada. Lo pone la ventana de la Console.</summary>
    public Func<ConsoleMessage, bool>? ToTray { get; set; }

    /// <summary>Lo que se está diciendo: el id que puso la página y de qué página es.</summary>
    readonly Dictionary<string, string> _saying = [];

    /// <summary>Un id de la página: corto, de letras, números y guiones.</summary>
    static bool IsPageId(string? id) => id is { Length: > 0 and <= 40 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>El micrófono de la barra: empieza a escuchar o, si ya escuchaba, termina.</summary>
    void Listen()
    {
        if (ToTray?.Invoke(new ConsoleMessage { Type = ConsoleLink.ChatMic, Key = ConsoleLink.BoardVoice }) == true) return;
        PostMic(ConsoleLink.VoiceOff, note: L.T("El micrófono es de Claupet en la bandeja, y no está abierto."));
    }

    /// <summary>Cómo va el micrófono de la pizarra (ConsoleLink.ChatVoice con la clave de la pizarra): a la barra de la página.</summary>
    public void Voice(ConsoleMessage message)
    {
        switch (message.Token)
        {
            case ConsoleLink.VoiceHeard when message.Value is { Length: > 0 } heard:
                PostMic(ConsoleLink.VoiceHeard, heard.Trim());
                break;
            case ConsoleLink.VoiceHeard:
                PostMic(ConsoleLink.VoiceOff, note: L.T("No se entendió nada. Pruebe otra vez, más cerca del micrófono."));
                break;
            case ConsoleLink.VoiceListening:
                PostMic(ConsoleLink.VoiceListening, note: message.Value is { Length: > 0 } how ? L.T("Escuchando… {0}", how) : L.T("Escuchando…"));
                break;
            case ConsoleLink.VoicePartial:
                PostMic(ConsoleLink.VoicePartial, message.Value);
                break;
            case ConsoleLink.VoiceConverting:
                PostMic(ConsoleLink.VoiceConverting, note: L.T("Pasando a texto…"));
                break;
            default:
                PostMic(ConsoleLink.VoiceOff, note: message.Value);
                break;
        }
    }

    /// <summary>A la barra de la página: state (ConsoleLink.Voice*), text (lo que va entendiendo o lo oído) y note (un aviso).</summary>
    void PostMic(int state, string? text = null, string? note = null) =>
        FullPage()?.Post(JsonSerializer.Serialize(new { t = "mic", state, text, note }));

    /// <summary>La página pide decir un paso: a la bandeja; sin ella, la página lo dice con la voz del sistema.</summary>
    void Say(string key, string? id, string? text)
    {
        if (!IsPageId(id) || text?.Trim() is not { Length: > 0 } said || !_live.TryGetValue(key, out var page)) return;
        if (ToTray?.Invoke(new ConsoleMessage { Type = ConsoleLink.Say, Key = id, Value = said.Length > 2000 ? said[..2000] : said }) == true)
            _saying[id!] = key;
        else page.Post(JsonSerializer.Serialize(new { t = "said", id, ok = false }));
    }

    /// <summary>La bandeja terminó de decirlo: la página pasa al paso siguiente.</summary>
    public void Said(string id)
    {
        if (_saying.Remove(id, out var key) && _live.TryGetValue(key, out var page))
            page.Post(JsonSerializer.Serialize(new { t = "said", id, ok = true }));
    }

    /// <summary>Corta lo que se esté diciendo (la página pausó, cambió de paso o salió).</summary>
    void StopSaying()
    {
        if (_saying.Count == 0) return;
        _saying.Clear();
        ToTray?.Invoke(new ConsoleMessage { Type = ConsoleLink.SayStop });
    }
}
