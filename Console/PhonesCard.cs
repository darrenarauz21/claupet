namespace Claupet;

using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;

/// <summary>
/// Ajustes › Teléfonos: vincular uno, paso a paso en la misma tarjeta (el código, las cuatro palabras, la espera y cómo
/// terminó), y la lista de los vinculados. Lo que pasa lo decide la bandeja (PhonePairing); aquí se dibuja y se pide.
/// </summary>
sealed class PhonesCard : StackPanel
{
    /// <summary>Con menos ancho, el código va arriba y lo demás abajo.</summary>
    const double Beside = 540;
    /// <summary>Lo que le queda al código cuando la cuenta se pone del color de cuidado.</summary>
    static readonly TimeSpan AlmostGone = TimeSpan.FromSeconds(20);

    const string PhoneIcon = "M9.3,2.8 h5.4 a3,3 0 0 1 3,3 v12.4 a3,3 0 0 1 -3,3 H9.3 a3,3 0 0 1 -3,-3 V5.8 a3,3 0 0 1 3,-3 Z";
    const string ComputerIcon = "M6,4 H18 a3,3 0 0 1 3,3 V13.6 a3,3 0 0 1 -3,3 H6 a3,3 0 0 1 -3,-3 V7 a3,3 0 0 1 3,-3 Z M8.6,20.4 H15.4";

    /// <summary>La papelera de la maqueta: del mismo trazo que el teléfono de su fila.</summary>
    const string TrashIcon = "M4.6,6.8 h14.8 M9.4,6.6 V5 a1.6,1.6 0 0 1 1.6,-1.6 h2 A1.6,1.6 0 0 1 14.6,5 v1.6 M6.6,7 l0.8,11 a2.6,2.6 0 0 0 2.6,2.4 h4 a2.6,2.6 0 0 0 2.6,-2.4 l0.8,-11";

    readonly Action<string, string?> _act;
    readonly StackPanel _step = new();
    readonly StackPanel _list = new();
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(250) };
    Ink _ink = null!;
    PhonesView? _view;
    string _stepKey = "", _listKey = "";
    Grid? _code;
    Control? _aside;
    StackPanel? _typed;
    Action? _tick;

    public PhonesCard(Action<string, string?> act)
    {
        _act = act;
        Children.Add(_step);
        Children.Add(_list);
        AutomationProperties.SetLiveSetting(_step, AutomationLiveSetting.Polite);
        _clock.Tick += (_, _) => _tick?.Invoke();
        AttachedToVisualTree += (_, _) => _clock.IsEnabled = _tick is not null;
        DetachedFromVisualTree += (_, _) => _clock.Stop();
        SizeChanged += (_, _) => PlaceCode();
    }

    /// <summary>Rehace solo lo que cambió: otro aviso de la bandeja no corta una animación ni quita el foco.</summary>
    public void Show(PhonesView view, Ink ink)
    {
        var repaint = !ReferenceEquals(ink, _ink);
        _ink = ink;
        _view = view;
        var step = string.Join('\n', view.Step, view.Qr, view.Name, string.Join(' ', view.Words ?? []), view.Phones.Count > 0);
        if (repaint || step != _stepKey)
        {
            _stepKey = step;
            var focused = _step.IsKeyboardFocusWithin;
            _step.Children.Clear();
            (_tick, _code, _aside, _typed) = (null, null, null, null);
            var (content, first) = Step(view);
            _step.Children.Add(new Card(ink, 16) { Child = content, Padding = new Thickness(16, 4), Margin = new Thickness(0, 24, 0, 0) });
            _clock.IsEnabled = _tick is not null && TopLevel.GetTopLevel(this) is not null;
            PlaceCode();
            // Con el teclado, el foco sigue en la tarjeta en vez de perderse con el paso anterior.
            if (focused && first is not null) Dispatcher.UIThread.Post(() => first.Focus(), DispatcherPriority.Loaded);
        }
        // Llegan un momento después que el código: aparecen sin rehacerlo.
        if (view.Digits is { } digits && _typed is { IsVisible: false } typed)
        {
            typed.Children.Add(Paragraph(L.T("O escriba estas 8 cifras:")));
            typed.Children.Add(Digits(digits));
            typed.IsVisible = true;
        }
        var list = string.Join('\n', view.Phones.Select(p => $"{p.Id} {p.Name} {p.Since}").Append(view.New ?? "").Append(view.Unsaved?.Id ?? ""));
        if (!repaint && list == _listKey) return;
        _listKey = list;
        _list.Children.Clear();
        if (view.Unsaved is { } unsaved)
        {
            var again = Button(L.T("Intentar otra vez"), SettingsPages.PhoneRemoveKey + unsaved.Id);
            _list.Children.Add(new Card(_ink, 16)
            {
                Child = Row(L.T("No se pudo quitar del todo {0}", unsaved.Name), L.T("Podría volver a entrar al reiniciar Claupet."), again),
                Padding = new Thickness(16, 4),
                Margin = new Thickness(0, 12, 0, 0),
            });
        }
        if (view.Phones.Count > 0) List(view);
    }

    /// <summary>Lo que va en la tarjeta y a dónde pasa el foco: nunca a «Coinciden», que un Intro de más aceptaría.</summary>
    (Control Content, Control? First) Step(PhonesView view)
    {
        switch (view.Step)
        {
            case PhoneStep.Preparing:
                return (Row(PhoneTitle(view), L.T("Preparando el código…"), Spinner()), null);
            case PhoneStep.Code when view.Qr is { } qr:
                var hide = Button(L.T("Ocultar"), SettingsPages.PhoneHideKey);
                return (Code(view, qr, hide), hide);
            case PhoneStep.Words:
                var no = Button(L.T("No coinciden"), SettingsPages.PhoneRejectKey);
                return (Body([Wire(false), Texts(L.T("¿Ve las mismas palabras en {0}?", view.Name),
                    L.T("Mírelas en la pantalla del teléfono, en el mismo orden. Así se asegura de que nadie esté en medio.")),
                    Words(view.Words ?? [], enter: true), Buttons(Button(L.T("Coinciden"), SettingsPages.PhoneAcceptKey, main: true), no)]), no);
            case PhoneStep.Waiting:
                var cancel = Button(L.T("Cancelar"), SettingsPages.PhoneHideKey);
                return (Body([Wire(false), Texts(L.T("Acepte también en {0}", view.Name), L.T("Compare allá estas mismas palabras y toque «Coinciden». Sin eso no se vincula.")),
                    Words(view.Words ?? [], enter: false), Buttons(cancel)]), cancel);
            case PhoneStep.Paired:
                var done = Button(L.T("Listo"), SettingsPages.PhoneHideKey, main: true);
                return (Body([Wire(true), Texts(L.T("{0} está vinculado", view.Name), L.T("Ya ve las sesiones abiertas de Claupet Terminal y puede contestar sus permisos.")), Buttons(done)]), done);
            case PhoneStep.Expired:
                return Ended(L.T("Este código venció"), L.T("Cada código sirve dos minutos, para que nadie más lo use después."), L.T("Mostrar otro"));
            case PhoneStep.Mismatch:
                return Ended(L.T("No se vinculó nada"),
                    L.T("Si las palabras son distintas, puede haber otro teléfono haciéndose pasar por el suyo. Muestre un código nuevo y escanéelo en persona."), L.T("Mostrar otro"));
            case PhoneStep.Failed:
                return Ended(L.T("No se completó el vínculo"),
                    L.T("El teléfono cerró la app, se cortó la conexión o eligió «No coinciden». Muestre otro código para intentarlo de nuevo."), L.T("Mostrar otro"));
            case PhoneStep.Error:
                return Ended(L.T("No se pudo mostrar el código"), L.T("La parte de Claupet que habla con los teléfonos no respondió. Lo demás sigue funcionando."), L.T("Intentar otra vez"));
            default:
                var show = Button(L.T("Mostrar código"), SettingsPages.PhoneShowKey, main: true);
                return (Row(PhoneTitle(view), L.T("Necesita la app de Claupet en el teléfono."), show), show);
        }
    }

    static string PhoneTitle(PhonesView view) => view.Phones.Count > 0 ? L.T("Vincular otro teléfono") : L.T("Vincular un teléfono");

    (Control, Control?) Ended(string title, string text, string again)
    {
        var retry = Button(again, SettingsPages.PhoneShowKey, main: true);
        return (Body([Texts(title, text), Buttons(retry, Button(L.T("Cerrar"), SettingsPages.PhoneHideKey))]), retry);
    }

    // ── El código ───────────────────────────────────────────────────────────────────────────

    Grid Code(PhonesView view, string qr, Control hide)
    {
        var side = new StackPanel { Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
        side.Children.Add(Title(L.T("Escanee este código con su teléfono")));
        var link = view.Phones.Count > 0 ? L.T("Toque «Vincular otro equipo» y apunte aquí.") : L.T("Toque «Escanear el código» y apunte aquí.");
        side.Children.Add(new StackPanel { Spacing = 3, Children = { Paragraph("1. " + L.T("Abra Claupet en el teléfono.")), Paragraph("2. " + link) } });
        _typed = new StackPanel { Spacing = 7, IsVisible = false };
        side.Children.Add(_typed);
        side.Children.Add(Countdown(DateTimeOffset.FromUnixTimeMilliseconds(view.Until)));
        side.Children.Add(Ui.Text(L.T("No envíe este código a nadie."), 13, _ink.Secondary));
        hide.HorizontalAlignment = HorizontalAlignment.Left;
        side.Children.Add(hide);
        var box = new Border
        {
            Width = 212,
            Height = 212,
            Background = Brushes.White,
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(26),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new QrView(qr),
        };
        Ui.AutomationName(box, L.T("Código para escanear"));
        _aside = side;
        _code = new Grid { Margin = new Thickness(4, 18), Children = { box, side } };
        Motion.Enter(_code, 8, 380);
        return _code;
    }

    void PlaceCode()
    {
        if (_code is not { } code || _aside is not { } side) return;
        var beside = Bounds.Width == 0 || Bounds.Width >= Beside;
        code.ColumnDefinitions = new ColumnDefinitions(beside ? "Auto,*" : "*");
        code.RowDefinitions = new RowDefinitions(beside ? "Auto" : "Auto,Auto");
        code.ColumnSpacing = beside ? 26 : 0;
        code.RowSpacing = beside ? 0 : 26;
        Grid.SetColumn(side, beside ? 1 : 0);
        Grid.SetRow(side, beside ? 0 : 1);
    }

    StackPanel Digits(string digits)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        Ui.AutomationName(row, digits.Insert(digits.Length / 2, " "));
        for (var i = 0; i < digits.Length; i++)
        {
            var digit = new Border
            {
                Background = _ink.Pill,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 6),
                Margin = new Thickness(i == digits.Length / 2 ? 10 : 0, 0, 0, 0), // en dos grupos, como se dictan
                Child = Ui.Text(digits[i].ToString(), 23, _ink.Text, FontWeight.SemiBold, Ink.Mono),
            };
            Motion.Enter(digit, -10, 400, 180 + i * 35, Spring);
            row.Children.Add(digit);
        }
        return row;
    }

    /// <summary>«Vence en 1:48», con un aro que se vacía.</summary>
    StackPanel Countdown(DateTimeOffset until)
    {
        var track = new Ellipse { Width = 17, Height = 17, Stroke = _ink.Track, StrokeThickness = 2.4 };
        var left = new Arc { Width = 17, Height = 17, StrokeThickness = 2.4, StrokeLineCap = PenLineCap.Round, StartAngle = -90 };
        var text = Ui.Text("", 13, _ink.Tertiary);
        _tick = () =>
        {
            var remaining = until - DateTimeOffset.Now;
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            var seconds = (int)Math.Ceiling(remaining.TotalSeconds);
            text.Text = L.T("Vence en {0}", $"{seconds / 60}:{seconds % 60:00}");
            left.SweepAngle = 360 * Math.Min(1, remaining / PhonePairing.Life);
            var hurry = remaining <= AlmostGone;
            text.Foreground = hurry ? _ink.Danger : _ink.Tertiary;
            left.Stroke = hurry ? _ink.Danger : _ink.Accent;
        };
        _tick();
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 9,
            Children = { new Panel { VerticalAlignment = VerticalAlignment.Center, Children = { track, left } }, text },
        };
    }

    // ── Las palabras ────────────────────────────────────────────────────────────────────────

    Control Words(IReadOnlyList<string> words, bool enter)
    {
        var grid = new Avalonia.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(-4) };
        grid.SizeChanged += (_, e) => grid.Columns = e.NewSize.Width < 420 ? 2 : 4;
        for (var i = 0; i < words.Count; i++)
        {
            var word = new Border
            {
                Background = _ink.Surface,
                BorderBrush = _ink.Hairline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 13),
                Margin = new Thickness(4),
                Child = new StackPanel { Children = { Lines(Ui.Text((i + 1).ToString(), 12, _ink.Tertiary)), Lines(Ui.Text(words[i], 18, _ink.Text, FontWeight.SemiBold)) } },
            };
            if (enter) Motion.Enter(word, -10, 420, 120 + i * 90, Spring);
            grid.Children.Add(word);
        }
        return grid;
    }

    /// <summary>El equipo y el teléfono con un hilo: hasta la mitad mientras falta uno; entero y verde al vincularse.</summary>
    Control Wire(bool joined)
    {
        const double length = 118, middle = 7;
        var color = joined ? _ink.Text : _ink.Secondary;
        var line = new Rectangle
        {
            Height = 2, Width = joined && !Motion.On ? length : length / 2, RadiusX = 1, RadiusY = 1,
            Fill = joined ? _ink.String : _ink.Accent,
            [Canvas.TopProperty] = middle - 1,
        };
        var wire = new Canvas
        {
            Width = length,
            Height = middle * 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new Rectangle { Height = 2, Width = length, RadiusX = 1, RadiusY = 1, Fill = _ink.Track, [Canvas.TopProperty] = middle - 1 }, line },
        };
        if (joined)
        {
            line.Transitions = [new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(500), Easing = new SplineEasing(0.2, 0.8, 0.2, 1) }];
            line.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => line.Width = length, DispatcherPriority.Render);
        }
        else if (Motion.On)
        {
            var dot = new Ellipse { Width = 6.8, Height = 6.8, Fill = _ink.Accent, [Canvas.TopProperty] = middle - 3.4 };
            Motion.Loop(dot, new Animation
            {
                Duration = TimeSpan.FromMilliseconds(1500),
                PlaybackDirection = PlaybackDirection.Alternate,
                Easing = new SineEaseInOut(),
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(TranslateTransform.XProperty, length / 2) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(TranslateTransform.XProperty, length - 6.8) } },
                },
            });
            wire.Children.Add(dot);
        }
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Children = { Drawing(ComputerIcon, 10.3, color, 38, 1.4), wire, Drawing(PhoneIcon, 17, color, 38, 1.4) },
        };
    }

    // ── La lista ────────────────────────────────────────────────────────────────────────────

    void List(PhonesView view)
    {
        _list.Children.Add(new TextBlock
        {
            Text = L.T("Vinculados"), FontSize = 12.5, FontWeight = FontWeight.Medium, FontFamily = Ink.Sans, Foreground = _ink.Tertiary,
            Margin = new Thickness(4, 26, 0, 8),
        });
        var rows = new StackPanel();
        foreach (var phone in view.Phones)
        {
            var remove = Ui.IconButton(_ink, TrashIcon, L.T("Quitar {0}", phone.Name), () => _ = AskRemoveAsync(phone), glyph: 20, thickness: 1.8, color: _ink.Tertiary, glyphHover: _ink.Danger);
            var row = new Panel();
            if (phone.Id == view.New && Motion.On) row.Children.Add(Highlight());
            row.Children.Add(Row(phone.Name, phone.Since, remove));
            rows.Children.Add(rows.Children.Count == 0 ? row : new Border { BorderBrush = _ink.Hairline, BorderThickness = new Thickness(0, 1, 0, 0), Child = row });
        }
        _list.Children.Add(new Card(_ink, 16) { Child = rows, Padding = new Thickness(16, 4) });
        var note = Paragraph(L.T("Con un teléfono vinculado, cerrar esta ventana deja Claupet en segundo plano. Para cerrarlo, use «Salir» en su ícono de la bandeja."));
        note.Foreground = _ink.Tertiary;
        note.FontSize = 13.5;
        Lines(note);
        note.MaxWidth = double.PositiveInfinity;
        note.Margin = new Thickness(4, 12, 4, 0);
        _list.Children.Add(note);
    }

    /// <summary>El recién vinculado se ilumina un momento.</summary>
    Border Highlight()
    {
        var glow = new Border { Background = Ui.Translucent(_ink.Accent, 0.22), CornerRadius = new CornerRadius(10), Margin = new Thickness(-8, 2), Opacity = 0 };
        glow.AttachedToVisualTree += (_, _) => _ = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(1600),
            Easing = new CubicEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 1d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 0d) } },
            },
        }.RunAsync(glow);
        return glow;
    }

    async Task AskRemoveAsync(PhoneRow phone)
    {
        if (await ConfirmCard.Ask(this, _ink, L.T("¿Quitar {0}?", phone.Name),
            L.T("Este teléfono ya no verá sus sesiones. Lo que permitió «en esta sesión» se volverá a preguntar."), L.T("Quitar"), L.T("Cancelar")))
            _act(SettingsPages.PhoneRemoveKey + phone.Id, null);
    }

    // ── Las piezas ──────────────────────────────────────────────────────────────────────────

    /// <summary>Se pasa un poco y vuelve, como el resorte de la maqueta.</summary>
    static Easing Spring => new SplineEasing(0.3, 1.35, 0.5, 1);

    static StackPanel Body(IEnumerable<Control> parts)
    {
        var body = new StackPanel { Spacing = 18, Margin = new Thickness(4, 18) };
        body.Children.AddRange(parts);
        Motion.Enter(body, 8, 380);
        return body;
    }

    /// <summary>El teléfono, un título con su aclaración y algo a la derecha.</summary>
    Grid Row(string title, string detail, Control right)
    {
        var name = Lines(Ui.Text(title, 14, _ink.Text));
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var small = Lines(Ui.Text(detail, 12.5, _ink.Tertiary));
        small.TextWrapping = TextWrapping.Wrap;
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, small } };
        right.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12, MinHeight = 38, Margin = new Thickness(0, 9) };
        row.Children.Add(Drawing(PhoneIcon, 17, _ink.Text, 20, 1.8));
        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        Grid.SetColumn(right, 2);
        row.Children.Add(right);
        return row;
    }

    /// <summary>Un ícono de trazo con su punto macizo, como los de la app del teléfono.</summary>
    static Control Drawing(string path, double dot, IBrush brush, double size, double thickness) => new Panel
    {
        Width = size,
        Height = size,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            Ui.Icon(path, brush, size, thickness),
            Ui.Icon(FormattableString.Invariant($"M10.4,{dot} a1.6,1.6 0 1 0 3.2,0 a1.6,1.6 0 1 0 -3.2,0 Z"), brush, size, fill: true),
        },
    };

    /// <summary>El interlineado de la maqueta.</summary>
    static TextBlock Lines(TextBlock text)
    {
        text.LineHeight = Math.Round(text.FontSize * 1.45);
        return text;
    }

    TextBlock Title(string text)
    {
        var title = Lines(Ui.Text(text, 16, _ink.Text, FontWeight.SemiBold));
        title.TextWrapping = TextWrapping.Wrap;
        return title;
    }

    TextBlock Paragraph(string text)
    {
        var paragraph = Lines(Ui.Text(text, 14, _ink.Secondary));
        paragraph.TextWrapping = TextWrapping.Wrap;
        paragraph.MaxWidth = 440;
        paragraph.HorizontalAlignment = HorizontalAlignment.Left;
        return paragraph;
    }

    StackPanel Texts(string title, string text) => new() { Children = { Title(title), Paragraph(text) } };

    static WrapPanel Buttons(params Control[] buttons)
    {
        var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        row.Children.AddRange(buttons);
        return row;
    }

    Border Button(string text, string key, bool main = false)
    {
        var button = Ui.Pill(text, main ? _ink.Accent : _ink.Pill, main ? Ink.On(_ink.Accent) : _ink.Text, () => _act(key, null), 14, 34, 16, 0.88);
        if (!Motion.On) return button;
        // Se hunde un poco al tocarlo.
        button.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(120) }];
        void Sink(bool down) => button.RenderTransform = down ? TransformOperations.Parse("scale(0.96)") : TransformOperations.Identity;
        button.AddHandler(PointerPressedEvent, (_, _) => Sink(true), RoutingStrategies.Bubble, handledEventsToo: true);
        button.AddHandler(PointerReleasedEvent, (_, _) => Sink(false), RoutingStrategies.Bubble, handledEventsToo: true);
        button.PointerCaptureLost += (_, _) => Sink(false);
        return button;
    }

    Control Spinner()
    {
        var ring = new Panel
        {
            Width = 22,
            Height = 22,
            Children =
            {
                new Ellipse { Stroke = _ink.Track, StrokeThickness = 2.6 },
                new Arc { Stroke = _ink.Accent, StrokeThickness = 2.6, StrokeLineCap = PenLineCap.Round, StartAngle = -135, SweepAngle = 90 },
            },
        };
        Motion.Loop(ring, new Animation
        {
            Duration = TimeSpan.FromMilliseconds(800),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(RotateTransform.AngleProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(RotateTransform.AngleProperty, 360d) } },
            },
        });
        return ring;
    }
}

/// <summary>El código QR: sus cuadros aparecen en diagonal, desde arriba a la izquierda.</summary>
sealed class QrView : Control
{
    /// <summary>Lo que tarda cada cuadro en crecer y lo que espera el siguiente de la diagonal, en milisegundos.</summary>
    const double Grow = 340, Wave = 7;
    static readonly IBrush Dark = new ImmutableSolidColorBrush(Color.FromRgb(0x1F, 0x1E, 0x1D));

    readonly bool[,] _cells;
    readonly int _size;
    double _elapsed;
    TimeSpan? _start;

    public QrView(string text)
    {
        _cells = Cells(text);
        _size = _cells.GetLength(0);
        _elapsed = Motion.On ? 0 : double.MaxValue;
        AttachedToVisualTree += (_, _) => Next();
    }

    /// <summary>Los cuadros oscuros, sin el margen blanco (lo pone quien lo muestra).</summary>
    internal static bool[,] Cells(string text)
    {
        using var data = QRCoder.QRCodeGenerator.GenerateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        const int quiet = 4; // QRCoder ya incluye el margen
        var size = data.ModuleMatrix.Count - quiet * 2;
        var cells = new bool[size, size];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++) cells[y, x] = data.ModuleMatrix[y + quiet][x + quiet];
        return cells;
    }

    void Next()
    {
        if (_elapsed >= Grow + Wave * _size * 2 || TopLevel.GetTopLevel(this) is not { } top) return;
        top.RequestAnimationFrame(now =>
        {
            _start ??= now;
            _elapsed = (now - _start.Value).TotalMilliseconds;
            InvalidateVisual();
            Next();
        });
    }

    public override void Render(DrawingContext context)
    {
        var cell = Math.Min(Bounds.Width, Bounds.Height) / _size;
        // Ya quieto, cada borde cae en un píxel: sin líneas claras entre dos cuadros, que estorban a la cámara.
        var scale = (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) * (this.TransformToVisual(TopLevel.GetTopLevel(this) ?? (Visual)this)?.M11 ?? 1);
        double Snap(double at) => Math.Round(at * scale) / scale;
        for (var y = 0; y < _size; y++)
            for (var x = 0; x < _size; x++)
            {
                if (!_cells[y, x]) continue;
                var t = Math.Clamp((_elapsed - (x + y) * Wave) / Grow, 0, 1);
                if (t == 0) continue;
                if (t == 1)
                {
                    context.FillRectangle(Dark, new Rect(new Point(Snap(x * cell), Snap(y * cell)), new Point(Snap((x + 1) * cell), Snap((y + 1) * cell))));
                    continue;
                }
                var side = cell * (0.2 + 0.8 * (1 - Math.Pow(1 - t, 3)));
                context.FillRectangle(Dark, new Rect((x + 0.5) * cell - side / 2, (y + 0.5) * cell - side / 2, side, side));
            }
    }
}
