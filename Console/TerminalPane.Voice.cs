namespace Claupet;

using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

/// <summary>
/// El micrófono de la caja de la Terminal: el mismo de la bandeja que usa el Chat (ConsoleLink.ChatMic y ChatVoice), con
/// la clave de la pestaña (ConsoleLink.TerminalVoice), así que lo oído vuelve a esa pestaña. Mientras escucha, encima de
/// lo escrito se ve lo que va entendiendo (lo escrito antes, atenuado), la onda con el nivel real y el tiempo; el botón
/// queda rojo, con su anillo. Al terminar, lo dicho se suma al final de la caja, sin enviarse. Esc cancela
/// (ConsoleLink.ChatMicCancel). Si no entendió nada o falta algo (el micrófono en Ajustes, la bandeja), lo dice debajo
/// de lo escrito, sin taparlo.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>
    /// Le pide a la bandeja empezar o terminar de escuchar (ConsoleLink.ChatMic) o cancelar (ChatMicCancel), con la clave
    /// de la pestaña. false: no hay bandeja a quién pedírselo.
    /// </summary>
    public Func<string, string, bool>? AskVoice { get; set; }

    enum Dictation { Off, Listening, Converting }

    Dictation _dictation;
    /// <summary>La pestaña para la que se escucha (o se pasa a texto).</summary>
    Tab? _dictating;
    readonly Stopwatch _dictationWatch = new();
    DispatcherTimer? _dictationClock, _voiceNoteTimer;
    CancellationTokenSource? _voiceMotion;
    /// <summary>Los últimos niveles del micrófono, de la barra más vieja a la más nueva.</summary>
    readonly float[] _levels = new float[WaveBars];
    const int WaveBars = 16;

    // Lo que se ve, de la caja que está armada.
    Grid? _voiceLine;
    Border? _voiceDot;
    Run? _voicePrev, _voiceNow;
    StackPanel? _voiceWave;
    TextBlock? _voiceTime;
    Grid? _voiceNoteRow;
    TextBlock? _voiceNoteText;
    Border? _mic;
    Viewbox? _micIcon, _micStop;
    Border[] _micRings = [];
    bool _micHover;
    /// <summary>Lo que dice la línea del dictado (lo escrito antes y lo último oído): si la vista se rehace mientras se dicta, vuelve.</summary>
    string _voicePrevText = "", _voiceNowText = "";
    bool _voiceNowHeard;

    /// <summary>Se dicta para la pestaña que se ve.</summary>
    bool DictatingHere => _dictation != Dictation.Off && _dictating is not null && _dictating == _current && !_creating && _current.Shell is null;

    static string VoiceKey(Tab tab) => ConsoleLink.TerminalVoice + tab.Agent.Driver.CanvasKey;

    // ── Lo que llega de la bandeja ──────────────────────────────────────────────────────────

    /// <summary>Cómo va la voz que pidió el micrófono de una pestaña (ConsoleLink.ChatVoice con su clave).</summary>
    public void Voice(ConsoleMessage message)
    {
        if (_tabs.FirstOrDefault(t => t.Shell is null && VoiceKey(t) == message.Key) is not { } tab) return;
        var here = tab == _current && !_creating;
        switch (message.Token)
        {
            case ConsoleLink.VoiceListening:
                // Se cambió de pestaña antes de que empezara: no hay dónde mostrarlo.
                if (!here)
                {
                    AskVoice?.Invoke(ConsoleLink.ChatMicCancel, VoiceKey(tab));
                    return;
                }
                StartDictation(tab, message.Value);
                break;
            case ConsoleLink.VoiceLevel when here && _dictation == Dictation.Listening
                && float.TryParse(message.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var level):
                PushLevel(level);
                break;
            case ConsoleLink.VoicePartial when here && message.Value is { Length: > 0 } partial:
                VoiceText(null, partial.Trim(), heard: true);
                break;
            case ConsoleLink.VoiceConverting:
                _dictation = Dictation.Converting;
                _dictating = tab;
                PaintDictation();
                break;
            case ConsoleLink.VoiceHeard when message.Value is { Length: > 0 } heard:
                EndDictation(tab);
                if (here)
                {
                    var current = _input.Text?.TrimEnd() ?? "";
                    var text = current.Length == 0 ? heard.Trim() : current + " " + heard.Trim();
                    _input.Text = text;
                    _input.CaretIndex = text.Length;
                    _input.Focus();
                }
                // Terminó de pasarlo a texto con otra pestaña a la vista: queda en el borrador de la que lo pidió.
                else tab.Draft = tab.Draft.TrimEnd() is { Length: > 0 } before ? before + " " + heard.Trim() : heard.Trim();
                break;
            case ConsoleLink.VoiceHeard:
                EndDictation(tab);
                if (here) ShowVoiceNote(L.T("No se entendió nada. Pruebe otra vez, más cerca del micrófono."), stays: false);
                break;
            case ConsoleLink.VoiceOff:
                EndDictation(tab);
                if (here && message.Value is { Length: > 0 } why) ShowVoiceNote(why, stays: true);
                break;
        }
    }

    /// <summary>Se cortó la conexión con la bandeja: si escuchaba, ya no va a contestar.</summary>
    public void VoiceLost()
    {
        if (_dictating is { } tab) EndDictation(tab);
    }

    void ToggleVoice(Tab tab)
    {
        if (_dictation == Dictation.Converting) return;
        HideVoiceNote();
        if (AskVoice?.Invoke(ConsoleLink.ChatMic, VoiceKey(tab)) != true)
            ShowVoiceNote(L.T("Para dictar hace falta Claupet abierto en la bandeja."), stays: false);
    }

    void CancelVoice()
    {
        if (_dictating is { } tab) AskVoice?.Invoke(ConsoleLink.ChatMicCancel, VoiceKey(tab));
    }

    void StartDictation(Tab tab, string? how)
    {
        _dictation = Dictation.Listening;
        _dictating = tab;
        HideVoiceNote();
        var before = _input.Text?.TrimEnd() ?? "";
        VoiceText(before.Length == 0 ? "" : (before.Length > 120 ? "…" + before[^120..] : before) + " ",
            how is { Length: > 0 } ? L.T("Escuchando… {0}", how) : L.T("Escuchando…"), heard: false);
        Array.Clear(_levels);
        PushLevel(0);
        _dictationWatch.Restart();
        PaintDictation();
    }

    void EndDictation(Tab tab)
    {
        if (_dictating is not null && _dictating != tab) return;
        _dictation = Dictation.Off;
        _dictating = null;
        _dictationWatch.Stop();
        PaintDictation();
    }

    // ── Cómo se ve ──────────────────────────────────────────────────────────────────────────

    /// <summary>Lo escrito, la línea de lo que entiende, el micrófono y la flecha, según cómo va el dictado.</summary>
    void PaintDictation()
    {
        var active = DictatingHere;
        var listening = active && _dictation == Dictation.Listening;
        // La caja sigue en su lugar (con el foco, para que Esc llegue), invisible y sin dejar escribir.
        _input.Opacity = active ? 0 : 1;
        _input.IsReadOnly = active;
        if (_voiceLine is not null) _voiceLine.IsVisible = active;
        foreach (var part in new Control?[] { _voiceDot, _voiceWave, _voiceTime })
            if (part is not null) part.IsVisible = listening;
        if (active && !listening) VoiceText(null, L.T("Pasando a texto…"), heard: false);
        if (listening)
        {
            Tick();
            _dictationClock ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Tick());
            _dictationClock.Start();
        }
        else _dictationClock?.Stop();
        Motion(listening);
        PaintMic();
        PaintSend();
    }

    /// <summary>Lo que dice la línea del dictado: lo escrito antes (null: el que ya tenía) y lo que entiende o cómo va.</summary>
    void VoiceText(string? before, string now, bool heard)
    {
        if (before is not null) _voicePrevText = before;
        (_voiceNowText, _voiceNowHeard) = (now, heard);
        if (_voicePrev is { } prev) prev.Text = _voicePrevText;
        if (_voiceNow is { } run)
        {
            run.Text = now;
            run.Foreground = heard ? _ink.Text : _ink.Secondary;
        }
    }

    void Tick()
    {
        var seconds = (int)_dictationWatch.Elapsed.TotalSeconds;
        if (_voiceTime is { } time) time.Text = $"{seconds / 60}:{seconds % 60:00}";
    }

    void PaintMic()
    {
        if (_mic is not { } mic || _micIcon is null || _micStop is null) return;
        var listening = DictatingHere && _dictation == Dictation.Listening;
        var converting = DictatingHere && _dictation == Dictation.Converting;
        mic.Background = listening ? Ui.Translucent(_ink.Danger, 0.14) : _micHover && !converting ? _ink.Pill : Brushes.Transparent;
        _micIcon.IsVisible = !listening;
        _micStop.IsVisible = listening;
        Stroke(_micIcon, _micHover && !converting ? _ink.Text : _ink.Secondary);
        mic.Opacity = converting ? 0.45 : 1;
        mic.IsHitTestVisible = !converting;
        var name = listening ? L.T("Terminar (Esc cancela)") : converting ? L.T("Pasando a texto…") : L.T("Hablar");
        Ui.AutomationName(mic, name);
        ToolTip.SetTip(mic, name);
    }

    /// <summary>El nivel nuevo entra por la derecha de la onda.</summary>
    void PushLevel(float level)
    {
        Array.Copy(_levels, 1, _levels, 0, WaveBars - 1);
        _levels[^1] = Math.Clamp(level, 0, 1);
        if (_voiceWave is null) return;
        for (var i = 0; i < WaveBars && i < _voiceWave.Children.Count; i++)
            if (_voiceWave.Children[i].RenderTransform is ScaleTransform scale)
                scale.ScaleY = 0.17 + 0.83 * Math.Min(1, _levels[i] * 2.2);
    }

    /// <summary>El anillo del micrófono y el punto que late, solo mientras escucha (y con las animaciones encendidas).</summary>
    void Motion(bool on)
    {
        _voiceMotion?.Cancel();
        _voiceMotion = null;
        foreach (var ring in _micRings) ring.IsVisible = false;
        if (_voiceDot is { } still) still.Opacity = 1;
        if (!on || _micRings.Length == 0) return;
        if (!Animate)
        {
            _micRings[0].IsVisible = true;
            _micRings[0].Opacity = 0.35;
            return;
        }
        var run = _voiceMotion = new CancellationTokenSource();
        for (var i = 0; i < _micRings.Length; i++)
        {
            _micRings[i].IsVisible = true;
            _ = RingAnimation(800 * i).RunAsync(_micRings[i], run.Token);
        }
        if (_voiceDot is { } dot)
            _ = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(1200),
                IterationCount = IterationCount.Infinite,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                    new KeyFrame { Cue = new Cue(0.5), Setters = { new Setter(Visual.OpacityProperty, 0.25) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                },
            }.RunAsync(dot, run.Token);
    }

    /// <summary>Un anillo que crece desde el botón y se apaga (Avalonia lo aplica a su ScaleTransform).</summary>
    static Animation RingAnimation(int delay) => new()
    {
        Duration = TimeSpan.FromMilliseconds(1600),
        Delay = TimeSpan.FromMilliseconds(delay),
        IterationCount = IterationCount.Infinite,
        Easing = new CubicEaseOut(),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1d), new Setter(ScaleTransform.ScaleYProperty, 1d), new Setter(Visual.OpacityProperty, 0.6) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.6), new Setter(ScaleTransform.ScaleYProperty, 1.6), new Setter(Visual.OpacityProperty, 0d) } },
        },
    };

    void ShowVoiceNote(string text, bool stays)
    {
        if (_voiceNoteRow is null || _voiceNoteText is null) return;
        _voiceNoteText.Text = text;
        _voiceNoteRow.IsVisible = true;
        _voiceNoteTimer?.Stop();
        if (stays) return;
        _voiceNoteTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(4), DispatcherPriority.Background, (_, _) => HideVoiceNote());
        _voiceNoteTimer.Start();
    }

    void HideVoiceNote()
    {
        _voiceNoteTimer?.Stop();
        if (_voiceNoteRow is not null) _voiceNoteRow.IsVisible = false;
    }

    // ── Las piezas (se arman con cada caja) ─────────────────────────────────────────────────

    /// <summary>La línea que va encima de lo escrito mientras se dicta: el punto, lo que entiende, la onda y el tiempo.</summary>
    Control VoiceLine()
    {
        // Todo alineado con la primera línea (en un renglón de 28): con lo escrito antes en varias líneas, el punto, la onda
        // y el tiempo no quedan a media altura.
        _voiceDot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = _ink.Danger, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 0, 0) };
        // Si se dictaba (la vista se rehizo: el panel, el tema), lo que decía vuelve.
        var dictating = _dictation != Dictation.Off;
        _voicePrev = new Run { Text = dictating ? _voicePrevText : "", Foreground = _ink.Secondary };
        _voiceNow = new Run { Text = dictating ? _voiceNowText : "", Foreground = dictating && _voiceNowHeard ? _ink.Text : _ink.Secondary };
        var heard = new TextBlock
        {
            FontFamily = Ink.Sans,
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 180,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 0, 0),
            Inlines = [_voicePrev, _voiceNow],
        };
        _voiceWave = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Height = 22, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) };
        for (var i = 0; i < WaveBars; i++)
        {
            var scale = new ScaleTransform(1, 0.17);
            if (Animate) scale.Transitions = [new DoubleTransition { Property = ScaleTransform.ScaleYProperty, Duration = TimeSpan.FromMilliseconds(90) }];
            _voiceWave.Children.Add(new Border
            {
                Width = 3,
                Height = 18,
                CornerRadius = new CornerRadius(1.5),
                Background = _ink.Danger,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = scale,
                RenderTransformOrigin = RelativePoint.Center,
            });
        }
        PushLevel(0);
        _voiceTime = Ui.Text("0:00", 12.5, _ink.Text);
        _voiceTime.VerticalAlignment = VerticalAlignment.Top;
        _voiceTime.Margin = new Thickness(0, 5, 0, 0);
        // Del alto de un renglón de lo escrito y arriba: con varias líneas escritas (invisibles debajo) no queda a media altura.
        var line = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"),
            ColumnSpacing = 10,
            MinHeight = LineHeight,
            Margin = new Thickness(4, 2),
            VerticalAlignment = VerticalAlignment.Top,
            IsVisible = false,
        };
        Grid.SetColumn(heard, 1);
        Grid.SetColumn(_voiceWave, 2);
        Grid.SetColumn(_voiceTime, 3);
        line.Children.Add(_voiceDot);
        line.Children.Add(heard);
        line.Children.Add(_voiceWave);
        line.Children.Add(_voiceTime);
        _voiceLine = line;
        return line;
    }

    /// <summary>El aviso de la voz, en su propia línea debajo de lo escrito (no lo tapa).</summary>
    Control VoiceNoteRow()
    {
        _voiceNoteTimer?.Stop();
        _voiceNoteText = Ui.Text("", 12, _ink.Secondary);
        _voiceNoteText.TextWrapping = TextWrapping.Wrap;
        _voiceNoteText.TextTrimming = TextTrimming.None;
        var icon = Ui.Icon(Icons.Warn, _ink.Warn, 13, 1.8);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 2, 0, 0);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6, Margin = new Thickness(4, 2, 4, 0), IsVisible = false };
        Grid.SetColumn(_voiceNoteText, 1);
        row.Children.Add(icon);
        row.Children.Add(_voiceNoteText);
        _voiceNoteRow = row;
        return row;
    }

    /// <summary>El micrófono de la barra, de 30 como la flecha, con sus dos anillos (escondidos hasta que escucha).</summary>
    Control MicButton(Tab tab)
    {
        _micHover = false;
        _micIcon = Ui.Icon(Icons.Mic, _ink.Secondary, 16, 1.8);
        _micStop = Ui.Icon(Icons.Stop, _ink.Danger, 16, 1.8, fill: true);
        _micRings = [Ring(), Ring()];
        var face = new Panel { Width = 30, Height = 30 };
        foreach (var ring in _micRings) face.Children.Add(ring);
        face.Children.Add(_micIcon);
        face.Children.Add(_micStop);
        _mic = Ui.Press(face, () => ToggleVoice(tab), (_, on) =>
        {
            _micHover = on;
            PaintMic();
        });
        _mic.Width = 30;
        _mic.Height = 30;
        _mic.CornerRadius = new CornerRadius(9);
        _mic.VerticalAlignment = VerticalAlignment.Center;
        PaintMic();
        return _mic;
    }

    Border Ring() => new()
    {
        Width = 30,
        Height = 30,
        CornerRadius = new CornerRadius(9),
        BorderThickness = new Thickness(1.5),
        BorderBrush = _ink.Danger,
        IsHitTestVisible = false,
        IsVisible = false,
        RenderTransform = new ScaleTransform(1, 1),
        RenderTransformOrigin = RelativePoint.Center,
    };
}
