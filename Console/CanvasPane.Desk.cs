namespace Claupet;

using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;

/// <summary>
/// La mesa de diseño: las pantallas del canvas (sus secciones HTML y SVG) en una mesa que se mueve y se acerca
/// (CanvasDesk, en una CanvasLivePage que ocupa todo), y encima, flotando sin mover nada, el chat con la sesión ligada:
/// se le pide un ajuste (a una pantalla o a un elemento señalado) y el agente lo hace con canvas_edit sin salir de aquí.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>Se abrió o se cerró la mesa: la Console esconde o vuelve a mostrar la lista de canvas.</summary>
    public event Action<bool>? MesaChanged;

    readonly CanvasSessions? _sessions;
    readonly Grid _deskArea = new() { IsVisible = false };
    bool _mesa, _rail = true, _picking;
    ICanvasLivePage? _desk;
    string? _deskDoc, _deskSel;
    int _deskVersion, _deskWidth = 1280;
    string _deskView = "desk";
    double _deskZoom = 1;
    TextBlock? _zoomText;
    (string Id, string Element, string Path)? _picked;
    /// <summary>La sesión ligada a cada canvas (mientras la Console está abierta).</summary>
    readonly Dictionary<string, TerminalAgent> _linkedSession = [];
    /// <summary>La pantalla que el agente está cambiando por un pedido del chat (brilla en la mesa).</summary>
    string? _busyScreen;

    public bool InMesa => _mesa;

    void InitDesk()
    {
        Grid.SetRow(_deskArea, 1);
        // Las sesiones que se abren o se cierran cambian la barra de pedir (a quién se le pide).
        if (_sessions is not null) _sessions.Changed += () => { if (_mesa || FullBoard() is not null) RenderAsk(); };
    }

    /// <summary>
    /// Abre la mesa con las pantallas del canvas que se ve (una mesa de trabajo, aunque todavía no tenga ninguna). Sin
    /// página viva no se abre: la mesa de trabajo se ve como documento, con el motivo arriba (DeskOffline).
    /// </summary>
    public void EnterMesa()
    {
        EnsureLoaded();
        if (_doc is not { } doc || !CanMesa(doc) || !LiveOn) return;
        SaveEditing();
        LeavePast();
        if (_history) ToggleHistory();
        _mesa = true;
        _deskOff = false; // al volver a abrir la mesa, su página se intenta de nuevo
        _deskSel = CanvasDesk.Screens(doc).FirstOrDefault()?.Id;
        MesaChanged?.Invoke(true);
        Render();
    }

    /// <summary>Si la mesa tiene qué mostrar: pantallas, o es una mesa de trabajo (vacía, invita a agregar la primera).</summary>
    static bool CanMesa(CanvasDoc doc) => CanvasDesk.HasScreens(doc) || CanvasTypes.Of(doc) == CanvasTypes.Desk;

    /// <summary>Lo que va en la mesa en vez de su página: sin pantallas, qué es y cómo se empieza; sin sus archivos, el motivo.</summary>
    Control? _deskEmpty;

    public void LeaveMesa()
    {
        if (!_mesa) return;
        _mesa = false;
        DropDesk();
        MesaChanged?.Invoke(false);
        Render();
    }

    void DropDesk()
    {
        if (_desk is { } desk) _deskArea.Children.Remove(desk.View);
        _desk = null;
        _deskDoc = null;
        _picking = false;
        _picked = null;
        _busyScreen = null;
    }

    /// <summary>¿Se ve la mesa ahora? (si el canvas ya no tiene pantallas o no hay WebView2, vuelve al documento)</summary>
    bool ShowingMesa()
    {
        if (!_mesa) return false;
        if (_doc is { } doc && _past is null && LiveOn && CanMesa(doc)) return true;
        _mesa = false;
        DropDesk();
        Dispatcher.UIThread.Post(() => MesaChanged?.Invoke(false));
        return false;
    }

    void RenderDesk(CanvasDoc doc)
    {
        if (_deskEmpty is not null) _deskArea.Children.Remove(_deskEmpty);
        _deskEmpty = null;
        if (!CanvasDesk.HasScreens(doc))
        {
            DropDesk();
            _deskEmpty = DeskEmpty();
            _deskArea.Children.Insert(0, _deskEmpty);
            RenderAsk();
            return;
        }
        if (_deskSel is null || doc.Section(_deskSel) is not { } s || !CanvasDesk.IsScreen(s)) _deskSel = CanvasDesk.Screens(doc).First().Id;
        if (_deskOff)
        {
            // La página se cayó o no estuvo lista a tiempo: la mesa sigue abierta, con su estado y «Reintentar».
            DropDesk();
            _deskEmpty = DeskState(LiveIssue.PageFailed, RetryDesk);
            _deskArea.Children.Insert(0, _deskEmpty);
            RenderAsk();
            return;
        }
        if (_desk is null || _deskDoc != doc.Id)
        {
            DropDesk();
            if (CreateDesk(doc) is not { } page)
            {
                // Sin sus archivos no queda un lugar vacío: el motivo, con «Reintentar».
                _deskEmpty = DeskState(LiveIssue.Files);
                _deskArea.Children.Insert(0, _deskEmpty);
                RenderAsk();
                return;
            }
            _desk = page;
            _deskDoc = doc.Id;
            _deskVersion = doc.Version;
            _deskArea.Children.Insert(0, page.View);
        }
        else if (_deskVersion != doc.Version)
        {
            _deskVersion = doc.Version;
            _desk.Post(CanvasDesk.Update(doc));
        }
        RenderAsk();
    }

    /// <summary>Una mesa de trabajo sin pantallas: qué es, y agregar la primera o pedírsela a la IA.</summary>
    Control DeskEmpty()
    {
        var panel = new StackPanel { Spacing = 12, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var tile = TypeTile(CanvasTypes.Desk, 64);
        tile.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(tile);
        var title = Ui.Text(L.T("Mesa de trabajo vacía"), 20, _ink.Text, FontWeight.SemiBold, Ink.Display);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(title);
        var about = Ui.Text(L.T("Aquí se ven las pantallas HTML y SVG lado a lado, para diseñar y comparar. Agregue la primera o pídasela a la IA."), 13.5, _ink.Secondary);
        about.TextWrapping = TextWrapping.Wrap;
        about.TextAlignment = TextAlignment.Center;
        panel.Children.Add(about);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        var add = Ui.Press(Ui.Text(L.T("Agregar una pantalla"), 13, Ink.On(_ink.Accent), FontWeight.SemiBold),
            () => AddSection(CanvasKinds.Html, _doc?.Sections.LastOrDefault()?.Id), (b, on) => b.Opacity = on ? 0.9 : 1, L.T("Agregar una pantalla"));
        add.Background = _ink.Accent;
        add.Padding = new Thickness(16, 8);
        add.CornerRadius = new CornerRadius(999);
        buttons.Children.Add(add);
        Border? ask = null;
        ask = Ui.Press(Ui.Text(L.T("Pedir a la IA"), 13, _ink.Text, FontWeight.Medium), () => AskShortcut(ask!), (b, on) => b.Background = on ? _ink.Hairline : _ink.Pill, L.T("Pedir a la IA"));
        ask.Background = _ink.Pill;
        ask.Padding = new Thickness(16, 8);
        ask.CornerRadius = new CornerRadius(999);
        buttons.Children.Add(ask);
        panel.Children.Add(buttons);
        Enter(panel, 0);
        return new Border { Background = _ink.Surface, Child = panel };
    }

    ICanvasLivePage? CreateDesk(CanvasDoc doc)
    {
        var html = CanvasDesk.Page(doc, DeskTheme(), _deskSel);
        string file;
        try
        {
            var dir = System.IO.Path.Combine(_store.Root, "vista");
            Directory.CreateDirectory(dir);
            file = System.IO.Path.Combine(dir, $"{doc.Id}-mesa.html");
            File.WriteAllText(file, html, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
            return null;
        }
        var page = CanvasLive.Create(file, html, 0, PageBackground(), () => _overlaysOn, fill: true, watchReady: true);
        page.Message += OnDeskMessage;
        page.Failed += LiveFailed;
        page.PageFailed += () => DeskPageFailed(page);
        return page;
    }

    /// <summary>Los colores de la mesa: los del tema, con los puntitos un poco más claros (u oscuros) que el fondo.</summary>
    CanvasDesk.Theme DeskTheme()
    {
        static string Css(IBrush brush, double alpha = 1)
        {
            var c = (brush as ISolidColorBrush)?.Color ?? Avalonia.Media.Colors.Gray;
            return FormattableString.Invariant($"rgba({c.R},{c.G},{c.B},{Math.Round(c.A / 255.0 * alpha, 3)})");
        }
        return new CanvasDesk.Theme(Css(_ink.Surface), Css(_ink.Raised), Css(_ink.Raised), Css(_ink.Pill), Css(_ink.Hairline), Css(_ink.Text),
            Css(_ink.Secondary), Css(_ink.Tertiary), Css(_ink.Accent), Css(_ink.Text, _ink.Dark ? 0.17 : 0.2), _ink.Dark);
    }

    void PostDesk(object message)
    {
        if (_desk is { } desk) desk.Post(JsonSerializer.Serialize(message));
    }

    void OnDeskMessage(JsonElement m)
    {
        if (_doc is not { } doc) return;
        string? Str(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        switch (Str("t"))
        {
            case "ready":
                // Si la página se volvió a cargar, puede traer pantallas viejas: van las de ahora y lo elegido.
                _desk?.Post(CanvasDesk.Update(doc));
                if (!_rail) PostDesk(new { t = "rail", on = false });
                if (_deskView != "desk") PostDesk(new { t = "view", v = _deskView });
                if (_busyScreen is { } busy) PostDesk(new { t = "busy", id = busy, on = true });
                break;
            case "sel" when Str("id") is { } id && doc.Section(id) is not null:
                _deskSel = id;
                if (m.TryGetProperty("w", out var w) && w.TryGetInt32(out var width)) _deskWidth = width;
                _bar.Child = Bar();
                RenderAsk();
                break;
            case "zoom" when m.TryGetProperty("z", out var z) && z.TryGetDouble(out var zoom):
                _deskZoom = zoom;
                if (_zoomText is not null) _zoomText.Text = FormattableString.Invariant($"{Math.Round(zoom * 100)}%");
                break;
            case "picking":
                _picking = m.TryGetProperty("on", out var on) && on.ValueKind == JsonValueKind.True;
                RenderAsk();
                break;
            case "pick" when Str("id") is { } id && doc.Section(id) is not null:
                _picking = false;
                _picked = (id, Str("el") ?? "", Str("path") ?? "");
                _deskSel = id;
                RenderAsk();
                Dispatcher.UIThread.Post(() => _askInput.Focus(), DispatcherPriority.Background);
                break;
            case "key" when Str("k") == "j":
                Dispatcher.UIThread.Post(() => _askInput.Focus(), DispatcherPriority.Background);
                break;
        }
    }

    // ── La barra de la mesa ─────────────────────────────────────────────────────────────

    Control MesaBar(CanvasDoc doc)
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*,Auto"), Height = 56, Margin = new Thickness(12, 0, 14, 0) };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        // Una mesa de trabajo no tiene documento al que volver (quedaba uno vacío): en su lugar, la lista de canvas, que la
        // mesa esconde al abrirse.
        if (CanvasTypes.Of(doc) == CanvasTypes.Desk) left.Children.Add(IconButton(Icons.Canvas, L.T("Lista"), () => ListToggled?.Invoke()));
        else left.Children.Add(IconButton(Icons.Back, L.T("Volver al documento"), LeaveMesa));
        left.Children.Add(IconButton(Icons.Side, L.T("Pantallas"), () =>
        {
            _rail = !_rail;
            PostDesk(new { t = "rail", on = _rail });
            _bar.Child = Bar();
        }, on: _rail));
        var title = Ui.Text(doc.Title, 15, _ink.Text, FontWeight.SemiBold, Ink.Display);
        title.Margin = new Thickness(8, 0, 6, 0);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.MaxWidth = 300;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        left.Children.Add(title);
        _versionPill = new Border
        {
            Background = _ink.Pill,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(8, 1),
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = RelativePoint.Center,
            Child = Ui.Text("v" + doc.Version, 11.5, _ink.Tertiary),
        };
        left.Children.Add(_versionPill);
        bar.Children.Add(left);

        var center = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var device = Array.IndexOf(CanvasDesk.Widths, _deskWidth);
        center.Children.Add(Pills(
            [(Icons.Desktop, L.T("Escritorio")), (Icons.Tablet, L.T("Tableta")), (Icons.Phone, L.T("Móvil"))], device, i =>
            {
                _deskWidth = CanvasDesk.Widths[i];
                PostDesk(new { t = "device", w = _deskWidth });
            }));
        center.Children.Add(new Border { Width = 1, Height = 20, Background = _ink.Hairline, Margin = new Thickness(2, 0) });
        var zoom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        zoom.Children.Add(IconButton(Icons.Minus, L.T("Alejar"), () => PostDesk(new { t = "zoom", f = 0.8 }), size: 30, glyph: 15));
        _zoomText = Ui.Text(FormattableString.Invariant($"{Math.Round(_deskZoom * 100)}%"), 12.5, _ink.Secondary);
        _zoomText.HorizontalAlignment = HorizontalAlignment.Center;
        var fit = Ui.Press(_zoomText, () => PostDesk(new { t = "fit" }), (b, hover) => b.Background = hover ? _ink.Pill : Brushes.Transparent, L.T("Ajustar todo") + " · Shift+1");
        fit.Width = 50;
        fit.Padding = new Thickness(0, 4);
        fit.CornerRadius = new CornerRadius(7);
        ToolTip.SetTip(fit, L.T("Ajustar todo") + " · Shift+1");
        zoom.Children.Add(fit);
        zoom.Children.Add(IconButton(Icons.Plus, L.T("Acercar"), () => PostDesk(new { t = "zoom", f = 1.25 }), size: 30, glyph: 15));
        center.Children.Add(zoom);
        Grid.SetColumn(center, 2);
        bar.Children.Add(center);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        string[] views = ["desk", "split", "code"];
        right.Children.Add(Pills([(Icons.Eye, L.T("Mesa")), (Icons.Split, L.T("Mesa y código")), (Icons.Code, L.T("Código"))],
            Array.IndexOf(views, _deskView), i =>
            {
                _deskView = views[i];
                PostDesk(new { t = "view", v = _deskView });
            }));
        right.Children.Add(new Border { Width = 6 });
        right.Children.Add(IconButton(Icons.Play, L.T("Ver en el navegador"), () => Preview(doc, _deskSel is { } id ? doc.Section(id) : null)));
        Border? export = null;
        export = IconButton(Icons.Export, L.T("Exportar"), () => ExportPopup(export!));
        right.Children.Add(export);
        Grid.SetColumn(right, 4);
        bar.Children.Add(right);
        PaintBarLine();
        return bar;
    }

    /// <summary>Botones de solo ícono en una píldora, con una perilla que se desliza al elegido (-1: ninguno).</summary>
    Control Pills(IReadOnlyList<(string Icon, string Name)> items, int current, Action<int> pick)
    {
        const double W = 32;
        var host = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        host.Children.Add(new Border { Background = _ink.Pill, CornerRadius = new CornerRadius(999) });
        var knob = new Border
        {
            Width = W, Height = 26, Margin = new Thickness(3), CornerRadius = new CornerRadius(999), Background = _ink.Raised,
            HorizontalAlignment = HorizontalAlignment.Left, BoxShadow = Shadow(soft: true), Opacity = current < 0 ? 0 : 1,
            RenderTransform = TransformOperations.Parse(FormattableString.Invariant($"translateX({Math.Max(0, current) * W}px)")),
            Transitions =
            [
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(280), Easing = new Avalonia.Animation.Easings.CubicEaseOut() },
                new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(160) },
            ],
        };
        host.Children.Add(knob);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(3) };
        var glyphs = new List<Viewbox>();
        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            var glyph = Ui.Icon(items[i].Icon, i == current ? _ink.Text : _ink.Tertiary, 15);
            glyphs.Add(glyph);
            var button = Ui.Press(glyph, () =>
            {
                knob.Opacity = 1;
                knob.RenderTransform = TransformOperations.Parse(FormattableString.Invariant($"translateX({index * W}px)"));
                for (var g = 0; g < glyphs.Count; g++) ((Path)glyphs[g].Child!).Stroke = g == index ? _ink.Text : _ink.Tertiary;
                pick(index);
            }, null, items[i].Name);
            button.Width = W;
            button.Height = 26;
            button.Background = Brushes.Transparent;
            ToolTip.SetTip(button, items[i].Name);
            row.Children.Add(button);
        }
        host.Children.Add(row);
        return host;
    }

    // ── La sesión ligada ────────────────────────────────────────────────────────────────

    void RefitPages()
    {
        foreach (var page in _live.Values) page.Refit();
        _desk?.Refit();
    }

    /// <summary>
    /// La sesión ligada al canvas: la elegida, o una de su proyecto (no la de otro: el pedido le llegaría a quien trabaja en
    /// otra cosa). Un canvas sin proyecto toma la primera que corre. Sin ninguna, al enviar se abre una en su carpeta.
    /// </summary>
    CanvasSession? Linked()
    {
        if (_sessions is null || _doc is not { } doc) return null;
        var all = _sessions.List();
        if (_linkedSession.TryGetValue(doc.Id, out var agent) && all.FirstOrDefault(s => s.Agent == agent) is { } chosen) return chosen;
        var pick = doc.Folder is { Length: > 0 } f ? all.FirstOrDefault(s => TerminalPane.SameProject(s.Folder, f)) : all.FirstOrDefault();
        if (pick is not null) _linkedSession[doc.Id] = pick.Agent;
        return pick;
    }

    static string StepName(AgentBlock block) => block.Tool switch
    {
        null => L.T("Paso"),
        var t when t.Contains("canvas_edit", StringComparison.OrdinalIgnoreCase) => L.T("Editando el canvas"),
        var t when t.Contains("canvas_read", StringComparison.OrdinalIgnoreCase) => L.T("Leyendo el canvas"),
        var t when t.Contains("board_draw", StringComparison.OrdinalIgnoreCase) => L.T("Dibujando"),
        var t when t.Contains("board_edit", StringComparison.OrdinalIgnoreCase) => L.T("Cambiando la pizarra"),
        var t when t.Contains("board_view", StringComparison.OrdinalIgnoreCase) => L.T("Mirando la pizarra"),
        var t when t.Contains("board_screenshot", StringComparison.OrdinalIgnoreCase) => L.T("Mirando la pizarra"),
        var t when t.Contains("board_present", StringComparison.OrdinalIgnoreCase) => L.T("Preparando la explicación"),
        var t => t.StartsWith("mcp__", StringComparison.Ordinal) ? t.Split("__").Last() : t,
    };

    /// <summary>Un arco que gira (un paso que corre).</summary>
    Control Spinner()
    {
        var arc = Ui.Icon(Icons.Arc, _ink.Accent, 13, 2.4);
        var turn = new RotateTransform();
        arc.RenderTransformOrigin = RelativePoint.Center;
        arc.RenderTransform = turn;
        if (!TerminalPane.Animate) return arc;
        Loop(arc, new Animation
        {
            Duration = TimeSpan.FromSeconds(0.8),
            IterationCount = IterationCount.Infinite,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Avalonia.Styling.Setter(RotateTransform.AngleProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Avalonia.Styling.Setter(RotateTransform.AngleProperty, 360d) } },
            },
        });
        return arc;
    }

    /// <summary>
    /// Corre una animación sin fin mientras host está en pantalla. Sus fotogramas cambian la transformación que ya tiene
    /// (RotateTransform, TranslateTransform): Avalonia la busca en host.RenderTransform.
    /// </summary>
    static void Loop(Control host, Animation animation)
    {
        var stop = new CancellationTokenSource();
        host.AttachedToVisualTree += (_, _) => _ = animation.RunAsync(host, stop.Token);
        host.DetachedFromVisualTree += (_, _) => { stop.Cancel(); stop = new CancellationTokenSource(); };
    }
}
