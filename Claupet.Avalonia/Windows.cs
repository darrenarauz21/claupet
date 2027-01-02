using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Claupet;

/// <summary>Dónde van las ventanas: en macOS arriba a la derecha (bajo la barra de menús); en los demás, abajo.</summary>
static class Placement
{
    public static bool FromTop => OperatingSystem.IsMacOS();

    public static Screen? PrimaryScreen(TopLevel top) => top.Screens?.Primary ?? top.Screens?.All.FirstOrDefault();
}

/// <summary>La ventana que se abre desde la bandeja, sin marco, junto al ícono.</summary>
sealed class PopupWindow : Window
{
    public UsageView View { get; } = new();
    public bool HoldOpen { get; set; }
    public DateTime LastHidden { get; private set; }

    readonly Border _frame;
    Theme? _theme;

    public PopupWindow()
    {
        Title = "Claupet";
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        _frame = new Border { BorderThickness = new Thickness(1), Child = View };
        Content = _frame;

        Deactivated += (_, _) => { if (!HoldOpen) HidePopup(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) HidePopup(); };
        // Al cambiar de alto (otra vista, una sesión desplegada) se vuelve a pegar al borde.
        SizeChanged += (_, _) => { if (IsVisible) Reposition(); };
        Opened += (_, _) => { if (_theme is { } theme) WinStyles.Card(this, theme); };
    }

    public void ApplyTheme(Theme theme)
    {
        _theme = theme;
        View.Palette = theme;
        // En Windows 11 el borde (redondeado) lo dibuja el sistema, como en la app WinForms.
        _frame.BorderThickness = new Thickness(WinStyles.Rounded ? 0 : 1);
        _frame.BorderBrush = Gfx.B(theme.Border);
        Background = Gfx.B(theme.Background);
        WinStyles.Card(this, theme);
    }

    public void ShowNear()
    {
        Show();
        Reposition();
        Activate();
        View.UpdateAnimation();
    }

    public void HidePopup()
    {
        if (!IsVisible) return;
        Hide();
        LastHidden = DateTime.Now;
        View.UpdateAnimation();
    }

    void Reposition()
    {
        if (Placement.PrimaryScreen(this) is not { } screen) return;
        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        var width = (int)Math.Ceiling(Bounds.Width * scale);
        var height = (int)Math.Ceiling(Bounds.Height * scale);
        var margin = (int)(12 * scale);
        Position = Placement.FromTop
            ? new PixelPoint(area.Right - width - margin, area.Y + (int)(6 * scale))
            : new PixelPoint(area.Right - width - margin, area.Bottom - height - margin);
    }
}

/// <summary>Un aviso: entra desde el costado derecho sin quitar el foco, con la mascota según el caso.</summary>
sealed class ToastWindow : Window
{
    public const double ToastWidth = 344, ToastHeight = 88;
    const int Lifetime = 6000, ExitMs = 200;

    public event Action<ToastWindow>? Clicked;
    public event Action<ToastWindow>? Dismissed;
    /// <summary>La persona lo cerró con la ✕ (no se fue solo).</summary>
    public event Action<ToastWindow>? CloseClicked;
    public Notice Notice { get; private set; }

    /// <summary>Un permiso o una pregunta: se va solo cuando se respondió, donde sea (lo mira ToastStack.Sessions).</summary>
    public AnswerWatch? Watch { get; }

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly ToastView _view;
    long _last = Environment.TickCount64;
    long _remaining = Lifetime;
    long? _closingSince;
    PixelPoint _target;

    public ToastWindow(Notice notice, Theme theme)
    {
        Notice = notice;
        if (notice is { Kind: NoticeKind.Permission or NoticeKind.Question, SessionId: { } session })
            Watch = notice.Request is { } request
                ? new AnswerWatch(session, request.Tool, request.InputJson)
                : new AnswerWatch(session, notice.Kind == NoticeKind.Question ? "AskUserQuestion" : null);
        Title = "Claupet";
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = ToastWidth;
        Height = ToastHeight;
        WinStyles.Float(this);
        WinStyles.Card(this, theme); // sombra y, en Windows 11, esquinas redondeadas con su borde
        Opened += (_, _) => WinStyles.Card(this, theme);
        Background = Gfx.B(theme.Raised);
        _view = new ToastView(notice, theme);
        Content = new Border { BorderThickness = new Thickness(WinStyles.Rounded ? 0 : 1), BorderBrush = Gfx.B(theme.Border), Child = _view };
        _view.Clicked += () => { Clicked?.Invoke(this); Dismiss(); };
        _view.CloseClicked += () => { CloseClicked?.Invoke(this); Dismiss(); };
        _timer.Tick += (_, _) => Tick();
        // Cerrado de cualquier forma (también con CloseAll), el temporizador no sigue vivo.
        Closed += (_, _) => _timer.Stop();
    }

    // Antes de mostrarse, Avalonia aún no sabe la escala real: se usa la de la pantalla principal;
    // ya en pantalla, la de la ventana.
    double Scale => IsVisible ? RenderScaling : Placement.PrimaryScreen(this)?.Scaling ?? 1;
    public int PixelHeight => (int)Math.Ceiling(ToastHeight * Scale);
    int OffScreenX => (Placement.PrimaryScreen(this)?.WorkingArea.Right ?? 0) + 10;

    public void Present(PixelPoint target)
    {
        _target = target;
        Position = new PixelPoint(OffScreenX, target.Y);
        Show();
        _timer.Start();
    }

    public void MoveTo(PixelPoint target) => _target = target;

    public void Dismiss() => _closingSince ??= Environment.TickCount64;

    public bool Closing => _closingSince is not null;

    /// <summary>La misma alerta, con lo de ahora: cambia en su lugar.</summary>
    public void Update(Notice notice)
    {
        Notice = notice;
        _remaining = Lifetime;
        _view.Update(notice);
    }

    void Tick()
    {
        var now = Environment.TickCount64;
        var dt = now - _last;
        _last = now;

        if (_closingSince is { } since)
        {
            var k = Math.Min(1.0, (now - since) / (double)ExitMs);
            Position = new PixelPoint((int)(_target.X + (OffScreenX - _target.X) * k * k), Position.Y);
            if (k >= 1)
            {
                _timer.Stop();
                Dismissed?.Invoke(this);
                Close();
                return;
            }
        }
        else
        {
            var x = Position.X + (int)Math.Round((_target.X - Position.X) * Math.Min(1.0, dt / 260.0 * 3));
            var y = Position.Y + (int)Math.Round((_target.Y - Position.Y) * Math.Min(1.0, dt / 120.0));
            if (Math.Abs(_target.X - x) <= 1) x = _target.X;
            if (Math.Abs(_target.Y - y) <= 1) y = _target.Y;
            if (x != Position.X || y != Position.Y) Position = new PixelPoint(x, y);

            if (!Notice.Sticky && !_view.Hovered)
            {
                _remaining -= dt;
                if (_remaining <= 0) Dismiss();
            }
        }
        _view.Remaining = _closingSince is null && !Notice.Sticky ? Math.Clamp(_remaining / (double)Lifetime, 0, 1) : -1;
        _view.Refresh();
        // Quieto en su lugar y sin barra que avance (fijo o con el cursor encima), solo se mueve la mascota: basta mirar
        // cada 100 ms, que sus cuadros duran más.
        var still = _closingSince is null && Position == _target && (Notice.Sticky || _view.Hovered);
        _timer.Interval = TimeSpan.FromMilliseconds(still ? 100 : 33);
    }

    /// <summary>Lugar de cada aviso en la pila: abajo a la derecha (en macOS, arriba), el más nuevo junto al borde.</summary>
    public static PixelPoint Slot(TopLevel any, int index, int pixelHeight)
    {
        var screen = Placement.PrimaryScreen(any);
        var area = screen?.WorkingArea ?? new PixelRect(0, 0, 1280, 800);
        var scale = screen?.Scaling ?? 1;
        var width = (int)Math.Ceiling(ToastWidth * scale);
        var margin = (int)(12 * scale);
        var gap = (int)(8 * scale);
        var offset = index * (pixelHeight + gap);
        return Placement.FromTop
            ? new PixelPoint(area.Right - width - margin, area.Y + margin + offset)
            : new PixelPoint(area.Right - width - margin, area.Bottom - margin - pixelHeight - offset);
    }
}

sealed class ToastView(Notice notice, Theme theme) : Control
{
    public event Action? Clicked;
    public event Action? CloseClicked;
    public bool Hovered { get; private set; }
    public double Remaining { get; set; } = 1;

    readonly long _born = Environment.TickCount64;
    bool _hoverClose;
    (int Frame, int Bar) _shown = (-1, -1);

    public void Update(Notice now)
    {
        notice = now;
        InvalidateVisual();
    }

    /// <summary>Repinta solo si cambió el cuadro de la mascota o el largo de la barra, en pixeles.</summary>
    public void Refresh()
    {
        var born = Environment.TickCount64 - _born;
        var frame = Mascots.IsChibi ? ChibiSprite.FrameIndex(ChibiSprite.ForNotice(notice.Kind), born, Mascots.Skin) : (int)(born / 40);
        var shown = (frame, Remaining < 0 ? -1 : (int)(Bounds.Width * Remaining));
        if (shown == _shown) return;
        _shown = shown;
        InvalidateVisual();
    }

    Rect CloseBounds => new(Bounds.Width - 30, 6, 24, 24);

    public override void Render(DrawingContext dc)
    {
        var t = theme;
        dc.FillRectangle(Gfx.B(t.Raised), new Rect(Bounds.Size));
        var art = new Rect(12, (Bounds.Height - 64) / 2, 78, 64);
        var born = Environment.TickCount64 - _born;
        if (Mascots.Skin is { } skin)
        {
            // Asomado desde abajo, en todo el alto del aviso: de la cabeza al ruedo del hoodie.
            var column = new Rect(8, 0, 86, Bounds.Height);
            var chibiUnit = Math.Max(1, Math.Floor(column.Height / ChibiSprite.ToastRows));
            using (dc.PushClip(column))
                Gfx.Pixels(dc, column.X + (column.Width - ChibiSprite.Columns * chibiUnit) / 2, column.Bottom - ChibiSprite.HemRow * chibiUnit, chibiUnit,
                    fill => ChibiSprite.Paint(fill, ChibiSprite.ForNotice(notice.Kind), born, skin));
        }
        else
        {
            const double unit = 3;
            Gfx.Pixels(dc, art.X + (art.Width - ToastSprite.Columns * unit) / 2, art.Y + (art.Height - ToastSprite.Rows * unit) / 2, unit,
                fill => ToastSprite.Paint(fill, notice.Kind, born, t.Accent));
        }

        var x = art.Right + 12;
        var width = Bounds.Width - x - 34;
        var titleColor = notice.Kind switch
        {
            NoticeKind.Failed or NoticeKind.UsageCritical or NoticeKind.Closed or NoticeKind.AlertUrgent => t.Danger,
            NoticeKind.Question or NoticeKind.Permission or NoticeKind.UsageHigh or NoticeKind.Expired or NoticeKind.Retrying or NoticeKind.AlertWarning => t.Warn,
            NoticeKind.Reminder or NoticeKind.Extension or NoticeKind.AlertInfo => t.Accent,
            _ => t.Success,
        };
        var y = 15.0;
        Gfx.Write(dc, notice.Title, Gfx.ToastTitle, titleColor, new Rect(x, y, width, Gfx.ToastTitle.LineHeight));
        y += Gfx.ToastTitle.LineHeight + 2;
        Gfx.Write(dc, notice.Subtitle, Gfx.ToastBody, t.Text, new Rect(x, y, width, Gfx.ToastBody.LineHeight));
        y += Gfx.ToastBody.LineHeight + 2;
        Gfx.Write(dc, notice.Detail, Gfx.ToastSmall, t.Tertiary, new Rect(x, y, width + 20, Gfx.ToastSmall.LineHeight * 2), maxLines: 2);

        if (Hovered)
        {
            if (_hoverClose) Gfx.Fill(dc, t.Hover, CloseBounds, 6);
            Gfx.Icon(dc, Glyph.Close, t.Secondary, CloseBounds, 11);
        }
        if (Remaining >= 0)
            dc.FillRectangle(Gfx.B(t.Accent), new Rect(0, Bounds.Height - 2, Bounds.Width * Remaining, 2));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Hovered = true;
        _hoverClose = CloseBounds.Contains(e.GetPosition(this));
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hovered = _hoverClose = false;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        if (CloseBounds.Contains(e.GetPosition(this))) CloseClicked?.Invoke();
        else Clicked?.Invoke();
    }
}

/// <summary>Apila los avisos; como mucho cuatro a la vez.</summary>
sealed class ToastStack
{
    const int MaxVisible = 4;

    public event Action<Notice>? Clicked;
    public event Action? Shown;
    /// <summary>La persona lo cerró con la ✕.</summary>
    public event Action<Notice>? CloseClicked;

    readonly List<ToastWindow> _toasts = new();
    /// <summary>Las alertas que no caben: salen cuando se cierra otro, la que más espera primero.</summary>
    readonly List<Notice> _waiting = new();

    /// <summary>Los avisos abiertos (para esconderlos mientras se captura la pantalla).</summary>
    public IReadOnlyList<Window> Windows => _toasts;

    public void Show(Notice notice, Theme theme)
    {
        // La misma alerta con otra novedad: en su lugar, no otra al lado.
        if (notice.AlertId is { } alert)
        {
            _waiting.RemoveAll(n => n.AlertId == alert);
            if (_toasts.FirstOrDefault(t => t.Notice.AlertId == alert && !t.Closing) is { } same)
            {
                same.Update(notice);
                Shown?.Invoke();
                return;
            }
        }
        var open = _toasts.Where(t => !t.Closing).ToList();
        if (open.Count >= MaxVisible)
        {
            var leaves = Leaves([notice.Kind, .. open.Select(t => t.Notice.Kind)]);
            var left = leaves == 0 ? notice : open[leaves - 1].Notice;
            if (left is { Sticky: true, AlertId: not null }) _waiting.Add(left);
            if (leaves == 0) return;
            open[leaves - 1].Dismiss();
        }
        var toast = new ToastWindow(notice, theme);
        toast.Clicked += t => Clicked?.Invoke(t.Notice);
        toast.CloseClicked += t => CloseClicked?.Invoke(t.Notice);
        toast.Dismissed += t =>
        {
            _toasts.Remove(t);
            Layout();
            if (_waiting.Count == 0 || _toasts.Count(o => !o.Closing) >= MaxVisible) return;
            var next = _waiting[0];
            _waiting.RemoveAt(0);
            Show(next, theme);
        };
        _toasts.Insert(0, toast);
        toast.Present(ToastWindow.Slot(toast, 0, toast.PixelHeight));
        Layout();
        Shown?.Invoke();
    }

    /// <summary>
    /// Cuál se va cuando no caben (el primero es el nuevo; 0, no entra): el más viejo. Una alerta urgente solo le deja su lugar
    /// a lo que espera una respuesta, y lo que espera una respuesta no se lo deja a una urgente si ya hay otra a la vista, ni
    /// nunca a un aviso común.
    /// </summary>
    internal static int Leaves(IReadOnlyList<NoticeKind> kinds)
    {
        static bool Asks(NoticeKind kind) => kind is NoticeKind.Permission or NoticeKind.Question;
        int Oldest(Func<NoticeKind, bool> leaves)
        {
            for (var i = kinds.Count - 1; i > 0; i--)
                if (leaves(kinds[i])) return i;
            return 0;
        }
        var plain = Oldest(k => k != NoticeKind.AlertUrgent && !Asks(k));
        if (plain > 0) return plain;
        var urgent = Oldest(k => k == NoticeKind.AlertUrgent);
        if (Asks(kinds[0]) && urgent > 0) return urgent;
        return Asks(kinds[0]) || kinds[0] == NoticeKind.AlertUrgent && urgent == 0 ? Oldest(Asks) : 0;
    }

    /// <summary>Cómo van las alertas sin ver: las que se ven cambian en su lugar y se va la que ya no está (la vio en el teléfono).</summary>
    public void Alerts(IReadOnlyList<Notice> now)
    {
        Notice? Now(Notice shown) => now.FirstOrDefault(n => n.AlertId == shown.AlertId);
        foreach (var toast in _toasts.Where(t => t.Notice.AlertId is not null && !t.Closing).ToList())
        {
            if (Now(toast.Notice) is not { } alert) toast.Dismiss();
            else if (alert != toast.Notice) toast.Update(alert);
        }
        for (var i = _waiting.Count - 1; i >= 0; i--)
        {
            if (Now(_waiting[i]) is { } alert) _waiting[i] = alert;
            else _waiting.RemoveAt(i);
        }
    }

    /// <summary>Con cada lectura de las sesiones: se van los avisos de permisos y preguntas que ya se respondieron.</summary>
    public void Sessions(IReadOnlyList<SessionInfo> sessions)
    {
        foreach (var toast in _toasts.Where(t => t.Watch?.Answered(sessions) == true).ToList()) toast.Dismiss();
    }

    /// <summary>Hay un aviso que espera una respuesta: las sesiones se leen más seguido, para quitarlo apenas se responda.</summary>
    public bool Waiting => _toasts.Any(t => t.Watch is not null);

    /// <summary>Quita el aviso de ese pedido: se respondió en la isla o en el bloque de Claupet Terminal.</summary>
    public void Answered(ApprovalRequest request)
    {
        foreach (var toast in _toasts.Where(t => ReferenceEquals(t.Notice.Request, request)).ToList()) toast.Dismiss();
    }

    public void CloseAll()
    {
        foreach (var toast in _toasts.ToList()) toast.Close();
        _toasts.Clear();
        _waiting.Clear();
    }

    void Layout()
    {
        for (var i = 0; i < _toasts.Count; i++)
            _toasts[i].MoveTo(ToastWindow.Slot(_toasts[i], i, _toasts[i].PixelHeight));
    }
}

/// <summary>Diálogos sencillos (aviso, confirmar, pedir un texto) con el tema de la app.</summary>
static class Dialogs
{
    public static Task Info(string text, Theme theme) => Show(text, theme, [L.T("Aceptar")]);

    public static async Task<bool> Confirm(string text, Theme theme) => await Show(text, theme, [L.T("Sí"), L.T("No")]) == 0;

    public static async Task<string?> Ask(string title, string label, string value, Theme theme, bool secret = false, string? accept = null, string? cancel = null)
    {
        var box = new TextBox { Text = value, Width = 280, PasswordChar = secret ? Ui.SecretChar : default };
        var result = await Show(label, theme, [accept ?? L.T("Aceptar"), cancel ?? L.T("Cancelar")], box, title);
        var text = box.Text?.Trim();
        return result == 0 && !string.IsNullOrEmpty(text) ? text : null;
    }

    /// <summary>
    /// Una pregunta con varias respuestas: el Id elegido, o null si se cerró sin elegir. primary va resaltada, pero
    /// Enter no elige nada: una tecla suelta no da un permiso para siempre ni reinicia el equipo.
    /// </summary>
    public static async Task<string?> Choose(string text, Theme theme, IReadOnlyList<(string Id, string Label)> options, string primary)
    {
        var accent = Math.Max(0, options.ToList().FindIndex(o => o.Id == primary));
        var chosen = await Show(text, theme, options.Select(o => o.Label).ToArray(), accent: accent, enter: false);
        return chosen >= 0 ? options[chosen].Id : null;
    }

    /// <summary>accent: el botón resaltado; enter: si Enter lo elige (si no, ninguno es el de por defecto).</summary>
    static Task<int> Show(string text, Theme theme, string[] buttons, Control? extra = null, string title = "Claupet", int accent = 0, bool enter = true)
    {
        var done = new TaskCompletionSource<int>();
        var window = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Background = Gfx.B(theme.Background),
        };
        var panel = new StackPanel { Margin = new Thickness(22), Spacing = 14, MaxWidth = 460 };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Gfx.B(theme.Text) });
        if (extra is not null) panel.Children.Add(extra);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var button = new Button { Content = buttons[i], MinWidth = 84, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (i == accent) { button.Background = Gfx.B(theme.Accent); button.Foreground = Brushes.White; button.IsDefault = enter; }
            else if (enter) button.IsCancel = true;
            button.Click += (_, _) => { done.TrySetResult(index); window.Close(); };
            row.Children.Add(button);
        }
        panel.Children.Add(row);
        window.Content = panel;
        window.Closed += (_, _) => done.TrySetResult(-1);
        window.Show();
        window.Activate();
        return done.Task;
    }
}
