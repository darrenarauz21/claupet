namespace Claupet;

using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// La voz de la pizarra, que es de la bandeja (otro proceso): el micrófono de la barra para pedir y la voz que lee la
/// explicación por pasos (la página espera a que termine para pasar al siguiente). El micrófono es uno solo
/// (ConsoleLink.BoardVoice) para las dos barras: la de la página de la pizarra (lo oído vuelve a su caja) y la de Avalonia,
/// la de la mesa (lo oído queda en su caja, sin enviarse). Sin la bandeja, el micrófono avisa y la página lee con la voz
/// del sistema.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>Le manda un mensaje a la bandeja; false si no está conectada. Lo pone la ventana de la Console.</summary>
    public Func<ConsoleMessage, bool>? ToTray { get; set; }

    /// <summary>Lo que se está diciendo: el id que puso la página y de qué página es.</summary>
    readonly Dictionary<string, string> _saying = [];

    /// <summary>Un id de la página: corto, de letras, números y guiones.</summary>
    static bool IsPageId(string? id) => id is { Length: > 0 and <= 40 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>
    /// A qué barra vuelve lo oído: la de la página de la pizarra, o la de Avalonia (la de la mesa, o la de una pizarra que
    /// no tiene su página).
    /// </summary>
    internal enum MicTarget { Page, Bar }

    /// <summary>A qué barra va lo oído esta vez: la fija quien empieza a escuchar; mientras escucha, otro toque solo termina.</summary>
    MicTarget _micTarget = MicTarget.Page;
    /// <summary>La bandeja dijo que escucha (o que lo pasa a texto), hasta que llega lo oído o se apaga.</summary>
    bool _micActive;
    /// <summary>El micrófono de la barra de Avalonia: escucha o lo pasa a texto (el botón se marca).</summary>
    bool _barListening;
    /// <summary>Lo que dice encima de la barra de Avalonia: cómo va, lo que entiende o un aviso. Null: nada.</summary>
    string? _barMicNote;

    /// <summary>El micrófono de una barra: empieza a escuchar o, si ya escuchaba, termina.</summary>
    void Listen(MicTarget target)
    {
        if (!_micActive) _micTarget = target;
        if (target == MicTarget.Bar && _barMicNote is not null && !_barListening) BarMic(false, null);
        if (ToTray?.Invoke(new ConsoleMessage { Type = ConsoleLink.ChatMic, Key = ConsoleLink.BoardVoice }) == true) return;
        var note = L.T("El micrófono es de Claupet en la bandeja, y no está abierto.");
        if (target == MicTarget.Bar) BarMic(false, note);
        else PostMic(ConsoleLink.VoiceOff, note: note);
    }

    /// <summary>
    /// Cómo va el micrófono de la pizarra (ConsoleLink.ChatVoice con la clave de la pizarra): a la barra que lo pidió (la
    /// de la página o la de Avalonia).
    /// </summary>
    public void Voice(ConsoleMessage message)
    {
        _micActive = message.Token is ConsoleLink.VoiceListening or ConsoleLink.VoicePartial or ConsoleLink.VoiceConverting;
        if (_micTarget == MicTarget.Bar)
        {
            BarVoice(message);
            return;
        }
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

    /// <summary>
    /// El micrófono de la barra de Avalonia, como el del Chat: mientras escucha, encima de la barra se ve cómo va y lo que
    /// entiende; lo oído se suma al final de la caja, sin enviarse (se revisa y se envía con Intro).
    /// </summary>
    void BarVoice(ConsoleMessage message)
    {
        switch (message.Token)
        {
            case ConsoleLink.VoiceListening:
                BarMic(true, message.Value is { Length: > 0 } how ? L.T("Escuchando… {0}", how) : L.T("Escuchando…"));
                break;
            case ConsoleLink.VoicePartial when message.Value is { Length: > 0 } partial:
                BarMic(true, $"«{partial.Trim()}»");
                break;
            case ConsoleLink.VoicePartial:
                break;
            case ConsoleLink.VoiceConverting:
                BarMic(true, L.T("Pasando a texto…"));
                break;
            case ConsoleLink.VoiceHeard when message.Value is { Length: > 0 } heard:
                BarMic(false, null);
                var before = _askInput.Text?.TrimEnd() ?? "";
                var text = before.Length == 0 ? heard.Trim() : before + " " + heard.Trim();
                _askInput.Text = text;
                _askInput.CaretIndex = text.Length;
                Dispatcher.UIThread.Post(() =>
                {
                    _askInput.Focus();
                    _askInput.CaretIndex = _askInput.Text?.Length ?? 0;
                }, DispatcherPriority.Background);
                break;
            case ConsoleLink.VoiceHeard:
                BarMic(false, L.T("No se entendió nada. Pruebe otra vez, más cerca del micrófono."));
                break;
            default:
                BarMic(false, message.Value is { Length: > 0 } why ? why : null);
                break;
        }
    }

    /// <summary>Se cortó la conexión con la bandeja: si escuchaba, ya no va a contestar (el micrófono vuelve a quedar quieto).</summary>
    public void VoiceLost()
    {
        if (!_micActive) return;
        _micActive = false;
        if (_micTarget == MicTarget.Bar) BarMic(false, null);
        else PostMic(ConsoleLink.VoiceOff);
    }

    /// <summary>Cómo va el micrófono de la barra de Avalonia y lo que dice encima; la barra se rehace para mostrarlo.</summary>
    void BarMic(bool listening, string? note)
    {
        _barListening = listening;
        _barMicNote = note;
        RenderAsk();
    }

    /// <summary>Lo que dice el micrófono encima de la barra de Avalonia: cómo va (con el micrófono) o un aviso.</summary>
    Control BarMicNote(string note)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        var icon = Ui.Icon(_barListening ? Icons.Mic : Icons.Warn, _barListening ? _ink.Accent : _ink.Secondary, 13);
        icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);
        var text = Ui.Text(note, 12.5, _barListening ? _ink.Text : _ink.Secondary);
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxWidth = 540;
        text.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(text);
        return new Border
        {
            Background = _ink.Raised, BorderBrush = _ink.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(999),
            Padding = new Thickness(12, 6), HorizontalAlignment = HorizontalAlignment.Center, BoxShadow = Shadow(soft: true), Child = row,
        };
    }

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
