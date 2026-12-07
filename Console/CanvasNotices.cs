namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// Los avisos de un canvas listo, abajo a la derecha de la Console: «Sesión 3 terminó de trabajar en este canvas», con
/// «Ver canvas» y «Cerrar». Reemplazan el salto a Canvas que hacía la Console cuando un agente creaba o pedía mostrar un
/// canvas, que sacaba a la persona de lo que estaba haciendo. Si la sesión que lo pidió sigue en su turno, el aviso espera
/// a que termine; si no se sabe cuál fue (un agente de fuera de la Terminal), sale enseguida. Uno por canvas: un pedido
/// nuevo del mismo canvas reemplaza al anterior. Del canvas que ya se está mirando no se avisa.
/// </summary>
sealed class CanvasNotices : StackPanel
{
    /// <summary>Más avisos a la vez se ven como ruido: se va el más viejo.</summary>
    const int Max = 4;

    readonly Func<string, (string Title, bool Busy)?> _session;
    readonly Func<string?> _viewing;
    readonly Action<string> _open;
    readonly List<(CanvasOpenRequest Request, string Title)> _waiting = [];
    readonly List<Notice> _shown = [];
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    Ink _ink;

    /// <summary>Un aviso a la vista: de qué canvas, qué dice y su tarjeta.</summary>
    sealed record Notice(string Id, string Title, string Detail, Border Card);

    /// <summary>
    /// session: por la clave de una sesión, el título de su pestaña y si sigue en su turno (null si no es de esta Console);
    /// viewing: el canvas que se mira ahora (null si no se está en Canvas); open: mostrar ese canvas.
    /// </summary>
    public CanvasNotices(Ink ink, Func<string, (string Title, bool Busy)?> session, Func<string?> viewing, Action<string> open)
    {
        _ink = ink;
        _session = session;
        _viewing = viewing;
        _open = open;
        Spacing = 10;
        Width = 340;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(0, 0, 24, 24);
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>Los textos de los avisos a la vista (para las pruebas y la accesibilidad).</summary>
    internal IReadOnlyList<(string Id, string Title, string Detail)> Shown => [.. _shown.Select(n => (n.Id, n.Title, n.Detail))];

    /// <summary>Los que esperan a que su sesión termine el turno.</summary>
    internal int Waiting => _waiting.Count;

    /// <summary>Un agente pidió mostrar un canvas: se avisa ahora o cuando su sesión termine el turno.</summary>
    public void Offer(CanvasOpenRequest request, string title)
    {
        _waiting.RemoveAll(w => w.Request.Id == request.Id);
        if (request.Session is { } key && _session(key) is { Busy: true })
        {
            _waiting.Add((request, title));
            _timer.Start();
            return;
        }
        Show(request, title);
    }

    /// <summary>Mira las sesiones que tenían avisos esperando: las que terminaron (o se cerraron) los muestran.</summary>
    internal void Tick()
    {
        foreach (var (request, title) in _waiting.ToList())
        {
            if (request.Session is { } key && _session(key) is { Busy: true }) continue;
            _waiting.Remove((request, title));
            Show(request, title);
        }
        if (_waiting.Count == 0) _timer.Stop();
    }

    /// <summary>Se está mirando ese canvas: su aviso ya no hace falta.</summary>
    public void Seen(string? id)
    {
        if (id is null) return;
        foreach (var notice in _shown.Where(n => n.Id == id).ToList()) Remove(notice);
    }

    public void SetInk(Ink ink)
    {
        if (ReferenceEquals(ink, _ink)) return;
        _ink = ink;
        foreach (var notice in _shown.ToList())
        {
            var index = _shown.IndexOf(notice);
            var card = Card(notice.Id, notice.Title, notice.Detail);
            _shown[index] = notice with { Card = card };
            Children[index] = card;
        }
    }

    void Show(CanvasOpenRequest request, string title)
    {
        if (_viewing() == request.Id) return;
        var session = request.Session is { } key ? _session(key) : null;
        var detail = session is { } s
            ? L.T("«{0}» terminó de trabajar en este canvas.", s.Title)
            : L.T("{0} lo dejó listo.", request.Author ?? L.T("Un agente"));
        foreach (var old in _shown.Where(n => n.Id == request.Id).ToList()) Remove(old);
        while (_shown.Count >= Max) Remove(_shown[0]);
        var notice = new Notice(request.Id, title, detail, Card(request.Id, title, detail));
        _shown.Add(notice);
        Children.Add(notice.Card);
    }

    void Remove(Notice notice)
    {
        _shown.Remove(notice);
        Children.Remove(notice.Card);
    }

    /// <summary>La tarjeta: el ícono de canvas, su título, quién lo terminó y los dos botones.</summary>
    Border Card(string id, string title, string detail)
    {
        var icon = new Viewbox
        {
            Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0),
            Child = new Path { Data = Geometry.Parse(CanvasIcons.Canvas), Stroke = _ink.Accent, StrokeThickness = 1.6, Width = 24, Height = 24, Stretch = Stretch.None },
        };
        var texts = new StackPanel { Spacing = 3 };
        texts.Children.Add(new TextBlock { Text = title, FontFamily = Ink.Display, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = _ink.Text, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        texts.Children.Add(new TextBlock { Text = detail, FontFamily = Ink.Sans, FontSize = 12.5, Foreground = _ink.Secondary, TextWrapping = TextWrapping.Wrap });
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
        top.Children.Add(icon);
        Grid.SetColumn(texts, 1);
        top.Children.Add(texts);

        Border? card = null;
        void Close()
        {
            if (_shown.FirstOrDefault(n => n.Card == card) is { } notice) Remove(notice);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Button(L.T("Cerrar"), _ink.Pill, _ink.Text, Close));
        buttons.Children.Add(Button(L.T("Ver canvas"), _ink.Accent, _ink.Dark ? new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x13)) : Brushes.White, () =>
        {
            Close();
            _open(id);
        }));
        card = new Border
        {
            Child = new StackPanel { Spacing = 12, Children = { top, buttons } },
            Padding = new Thickness(16, 14),
            CornerRadius = new CornerRadius(14),
            Background = _ink.Raised,
            BorderBrush = _ink.Hairline,
            BorderThickness = new Thickness(1),
            BoxShadow = BoxShadows.Parse(_ink.Dark ? "0 10 28 0 #40000000" : "0 10 28 0 #22000000"),
        };
        Ui.AutomationName(card, $"{title}. {detail}");
        return card;
    }

    static Border Button(string text, IBrush background, IBrush foreground, Action onClick)
    {
        var button = Ui.Press(Ui.Text(text, 12.5, foreground, FontWeight.SemiBold), onClick, (b, on) => b.Opacity = on ? 0.88 : 1, text);
        button.Background = background;
        button.Height = 30;
        button.Padding = new Thickness(12, 0);
        button.CornerRadius = new CornerRadius(999);
        return button;
    }
}
