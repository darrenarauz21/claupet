namespace Claupet;

using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;

/// <summary>
/// La pantalla de una extensión en el espacio principal de la Console: arriba, su teja, su nombre, fijarla y sus ajustes;
/// debajo, su página (una página viva que no sale a internet). Lo que la página pide va a la bandeja, que es quien tiene
/// abierta la extensión. Si la extensión o la página no responden, se dice y se puede reabrir.
/// </summary>
sealed class ExtensionScreenPane : DockPanel
{
    /// <summary>El origen de las páginas de las extensiones: ninguno de verdad (.example no existe en internet).</summary>
    const string Host = "screen.claupet.example";

    readonly Border _head = new() { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(20, 14) };
    readonly Border _body = new();
    readonly Func<string, bool> _pinned;
    Ink _ink = Ink.For(dark: true);
    ExtensionScreen? _screen;
    ICanvasLivePage? _page;
    /// <summary>De qué es la página que se ve: la extensión con su versión, el tema y el idioma.</summary>
    (ExtensionScreen Screen, Ink Ink, string Language)? _shown;
    bool _down;

    /// <summary>Algo que pide la página: la extensión y el pedido, para la bandeja.</summary>
    public event Action<string, string>? Asked;
    public event Action<string>? PinToggled, SettingsAsked, LogAsked;
    /// <summary>«Reabrir»: la bandeja detiene la extensión y avisa con Reopened.</summary>
    public event Action<string>? ReopenAsked;

    public ExtensionScreenPane(Func<string, bool> pinned)
    {
        _pinned = pinned;
        SetDock(_head, Dock.Top);
        Children.Add(_head);
        Children.Add(_body);
        Ui.WatchCovers(this, Covers, () => _page?.Refit());
    }

    public string? Current => _screen?.Id;
    internal bool Down => _down;
    internal ICanvasLivePage? Page => _page;

    /// <summary>Muestra la pantalla de esa extensión. Si es la misma que se ve, su página sigue como está.</summary>
    public void Show(ExtensionScreen screen, Ink ink)
    {
        var other = _screen?.Id != screen.Id;
        if (other) _down = false;
        (_screen, _ink) = (screen, ink);
        if (other) Enter(_head);
        Head();
        if (_down) Fallen();
        else if (_shown != (screen, ink, L.Language)) Load();
    }

    /// <summary>La Console perdió la bandeja, o se dejó de ver esta pantalla: la próxima vez empieza de nuevo.</summary>
    public void Reset()
    {
        (_screen, _page, _shown, _down) = (null, null, null, false);
        _body.Child = null;
    }

    /// <summary>Lo que contestó la extensión a su página.</summary>
    public void Answered(string id, string reply)
    {
        if (id != _screen?.Id || _down) return;
        using var doc = JsonDocument.Parse(reply);
        if (doc.RootElement.TryGetProperty("down", out var down) && down.ValueKind == JsonValueKind.True) Fall();
        else _page?.Post(reply);
    }

    /// <summary>La bandeja ya la detuvo: se vuelve a abrir desde cero.</summary>
    public void Reopened(string id)
    {
        if (id != _screen?.Id || !_down) return;
        _down = false;
        Load();
    }

    void Load()
    {
        if (_screen is not { } screen) return;
        _shown = (screen, _ink, L.Language);
        if (!CanvasLive.Available)
        {
            _page = null;
            _body.Child = Message(L.T("Aquí no se puede ver"), L.T("Falta el motor web del sistema (WebView2 en Windows)."));
            return;
        }
        string file, html;
        try
        {
            if (new FileInfo(screen.Page).Length > ScreenSpec.MaxPage) throw new IOException(L.T("La página pesa demasiado."));
            html = ExtensionScreens.Page(File.ReadAllText(screen.Page), L.Language, _ink.Dark, Theme(_ink));
            var folder = DataFolder.In("pantallas", screen.Id);
            Directory.CreateDirectory(folder);
            file = System.IO.Path.Combine(folder, "pantalla.html");
            File.WriteAllText(file, html, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
            Fall();
            return;
        }
        var page = CanvasLive.Create(file, html, 0, (_ink.Surface as ISolidColorBrush)?.Color ?? Colors.Transparent, Covers, fill: true, host: Host, watchReady: true);
        page.BottomRadius = 13; // el de la tarjeta donde va, por dentro de su línea
        page.Message += message =>
        {
            if (_page == page && Json.Str(message, "t") == "call") Asked?.Invoke(screen.Id, message.GetRawText());
        };
        void Lost() { if (_page == page) Fall(); }
        page.Failed += Lost;
        page.PageFailed += Lost;
        _page = page;
        _body.Child = page.View;
    }

    void Fall()
    {
        (_down, _page, _shown) = (true, null, null);
        Fallen();
    }

    void Fallen()
    {
        var id = _screen!.Id;
        Enter(_body.Child = Message(L.T("{0} no responde", _screen.Name), L.T("Sus datos están a salvo. Puede volver a abrirla."),
            Button(L.T("Ver el registro"), _ink.Pill, _ink.Secondary, FontWeight.Normal, () => LogAsked?.Invoke(id)),
            Button(L.T("Reabrir"), _ink.Accent, Ink.On(_ink.Accent), FontWeight.SemiBold, () => ReopenAsked?.Invoke(id))));
    }

    /// <summary>Entra como en el diseño: .18 s, desde la izquierda. La página, que va en su propia ventana, trae la suya.</summary>
    static void Enter(Control part)
    {
        part.Transitions = null;
        part.Opacity = 0;
        part.RenderTransform = TransformOperations.Parse("translateX(-6px) scale(0.98)");
        Dispatcher.UIThread.Post(() =>
        {
            var (time, easing) = (TimeSpan.FromMilliseconds(180), new SplineEasing(0.25, 0.1, 0.25, 1));
            part.Transitions =
            [
                new DoubleTransition { Property = OpacityProperty, Duration = time, Easing = easing },
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = time, Easing = easing },
            ];
            part.Opacity = 1;
            part.RenderTransform = TransformOperations.Parse("translateX(0px) scale(1)");
        }, DispatcherPriority.Background);
    }

    static TextBlock Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal)
    {
        var block = Ui.Text(text, size, brush, weight);
        block.LineHeight = size * ExtensionBox.Leading;
        return block;
    }

    Control Message(string title, string text, params Control[] buttons)
    {
        var about = Text(text, 14, _ink.Secondary);
        about.TextWrapping = TextWrapping.Wrap;
        about.TextAlignment = TextAlignment.Center;
        var panel = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(30),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Text(title, 16, _ink.Text, FontWeight.Bold), about },
        };
        panel.Children[0].HorizontalAlignment = HorizontalAlignment.Center;
        if (buttons.Length == 0) return panel;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.AddRange(buttons);
        panel.Children.Add(row);
        return panel;
    }

    static Border Button(string text, IBrush background, IBrush foreground, FontWeight weight, Action onClick)
    {
        var button = Ui.Press(Text(text, 14, foreground, weight), onClick, name: text);
        button.Background = background;
        button.CornerRadius = new CornerRadius(10);
        button.Padding = new Thickness(14, 8);
        return button;
    }

    void Head()
    {
        var screen = _screen!;
        var title = Ui.Text(screen.Name, 15, _ink.Text, FontWeight.Bold);
        var pinned = _pinned(screen.Id);
        var pin = Ui.IconButton(_ink, ExtensionBox.PinIcon, pinned ? L.T("Quitar de la barra") : L.T("Fijar en la barra"), () =>
        {
            PinToggled?.Invoke(screen.Id);
            Head();
        }, glyph: 19, color: pinned ? _ink.Accent : _ink.Secondary, radius: 10, glyphHover: pinned ? null : _ink.Text);
        var settings = Ui.IconButton(_ink, ConsoleWindow.SettingsIcon, L.T("Ajustes de la extensión"), () => SettingsAsked?.Invoke(screen.Id), glyph: 19, radius: 10, glyphHover: _ink.Text);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 12, Children = { ExtensionBox.Tile(screen, 32, 9, 18), title, pin, settings } };
        for (var i = 1; i < 4; i++) Grid.SetColumn(row.Children[i], i);
        _head.BorderBrush = _ink.Hairline;
        _head.Child = row;
    }

    /// <summary>Lo que flota en la ventana (el box, un menú, una pregunta, los avisos): la página, que va en su propia ventana, le deja el hueco.</summary>
    IEnumerable<Control> Covers()
    {
        foreach (var child in Ui.Floating(this)) yield return child;
        if (Ui.Host(this) is { } host)
            foreach (var child in host.Children)
                if (child.IsVisible && !child.IsVisualAncestorOf(this)) yield return child;
    }

    /// <summary>Los colores y la letra de la Console, con los nombres que usa la página (--claupet-…).</summary>
    static Dictionary<string, string> Theme(Ink ink)
    {
        static string Css(IBrush brush)
        {
            var c = (brush as ISolidColorBrush)?.Color ?? Colors.Gray;
            return $"#{c.R:x2}{c.G:x2}{c.B:x2}{c.A:x2}";
        }
        return new()
        {
            ["window"] = Css(ink.Window), ["surface"] = Css(ink.Surface), ["raised"] = Css(ink.Raised), ["pill"] = Css(ink.Pill), ["line"] = Css(ink.Hairline),
            ["text"] = Css(ink.Text), ["secondary"] = Css(ink.Secondary), ["tertiary"] = Css(ink.Tertiary),
            ["accent"] = Css(ink.Accent), ["on-accent"] = Css(Ink.On(ink.Accent)), ["warn"] = Css(ink.Warn), ["danger"] = Css(ink.Danger), ["ok"] = Css(ink.String),
            ["font"] = string.Join(",", Ink.Sans.FamilyNames.Select(n => $"'{n.Replace("'", "").Replace("<", "")}'")) + ",sans-serif",
        };
    }
}
