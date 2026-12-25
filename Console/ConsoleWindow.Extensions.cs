namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

/// <summary>
/// Las extensiones con pantalla en la Console: el botón de debajo de Ajustes, su box, las fijadas en el riel y la pantalla
/// de la que se abre (ExtensionScreenPane). Cuáles hay lo dice la bandeja con «estado».
/// </summary>
sealed partial class ConsoleWindow
{
    const string ExtensionsIcon = "M5.5,4 H9 A1.5,1.5 0 0 1 10.5,5.5 V9 A1.5,1.5 0 0 1 9,10.5 H5.5 A1.5,1.5 0 0 1 4,9 V5.5 A1.5,1.5 0 0 1 5.5,4 Z "
        + "M15,4 H18.5 A1.5,1.5 0 0 1 20,5.5 V9 A1.5,1.5 0 0 1 18.5,10.5 H15 A1.5,1.5 0 0 1 13.5,9 V5.5 A1.5,1.5 0 0 1 15,4 Z "
        + "M5.5,13.5 H9 A1.5,1.5 0 0 1 10.5,15 V18.5 A1.5,1.5 0 0 1 9,20 H5.5 A1.5,1.5 0 0 1 4,18.5 V15 A1.5,1.5 0 0 1 5.5,13.5 Z "
        + "M16.75,13.5 V20 M13.5,16.75 H20";

    IReadOnlyList<ExtensionScreen> _screens = [];
    /// <summary>Cuántas extensiones hay instaladas; null: la bandeja de este equipo no las carga y el botón no va.</summary>
    int? _extensionCount = 0;
    ExtensionScreenPane? _screenPane;
    /// <summary>La extensión que se ve, y dónde se estaba antes de abrirla (ahí se vuelve si se apaga o se quita).</summary>
    string? _screenId;
    Mode _beforeScreen;
    Popup? _box;

    List<string> PinnedScreens => _terminal.ProjectSettings.PinnedScreens;

    ExtensionScreenPane ScreenPane()
    {
        if (_screenPane is { } ready) return ready;
        var pane = _screenPane = new ExtensionScreenPane(PinnedScreens.Contains);
        pane.Asked += (id, request) => _client.Send(new ConsoleMessage { Type = ConsoleLink.Screen, Key = id, Value = request });
        pane.ReopenAsked += id => _client.Send(new ConsoleMessage { Type = ConsoleLink.ScreenReopen, Key = id });
        pane.LogAsked += id => _client.Send(new ConsoleMessage { Type = ConsoleLink.Action, Key = "ext-log:" + id });
        pane.PinToggled += TogglePin;
        pane.SettingsAsked += id => OpenSettings(ExtensionsPanel.DetailPage(id));
        return pane;
    }

    /// <summary>Llegó «estado»: las que hay ahora. Si la que se veía se apagó o se quitó, se vuelve a donde se estaba.</summary>
    void TakeScreens(ConsoleMessage state)
    {
        IReadOnlyList<ExtensionScreen> screens = state.Screens ?? [];
        if (_extensionCount == state.Extensions && _screens.SequenceEqual(screens)) return;
        (_screens, _extensionCount) = (screens, state.Extensions);
        CloseBox();
        if (_mode == Mode.Extension && _screens.All(s => s.Id != _screenId)) SetMode(_beforeScreen);
        else _rail.Child = Rail();
    }

    internal void OpenScreen(string id)
    {
        CloseBox();
        if (_mode == Mode.Extension && _screenId == id) return;
        if (_mode != Mode.Extension) _beforeScreen = _mode;
        _screenId = id;
        if (_mode != Mode.Extension) SetMode(Mode.Extension);
        else Render(rebuild: true);
    }

    /// <summary>La pantalla de la extensión elegida, en el espacio principal.</summary>
    void RenderScreen()
    {
        if (_screens.FirstOrDefault(s => s.Id == _screenId) is not { } screen) return;
        var pane = ScreenPane();
        pane.Show(screen, _ink);
        if (_main.Child != pane) _main.Child = pane;
    }

    void TogglePin(string id)
    {
        if (!PinnedScreens.Remove(id)) PinnedScreens.Add(id);
        _terminal.ProjectSettings.Save();
        PaintPins();
    }

    void OpenSettings(string page, bool? installed = null)
    {
        CloseBox();
        if (_pages.All(p => p.Id != page)) return;
        (_mode, _terminalSettings, _usageSettings, _section) = (Mode.Settings, false, false, page);
        _browserWide = false;
        Render(rebuild: true);
        _scroll.Offset = default;
        if (installed is { } only) _view.OpenMarket(only);
    }

    // ── El riel ─────────────────────────────────────────────────────────────────────────────

    readonly StackPanel _pins = new() { Spacing = 6 };
    Border? _boxButton;

    /// <summary>El botón «Extensiones» y, debajo de una línea, las fijadas y la que se ve.</summary>
    IEnumerable<Control> ExtensionButtons()
    {
        _boxButton = null;
        if (_extensionCount is null) yield break;
        _boxButton = (Border)RailButton(ExtensionsIcon, L.T("Extensiones"), false, ToggleBox);
        PaintBoxButton();
        _boxButton.PointerEntered += (_, _) => PaintBoxButton();
        _boxButton.PointerExited += (_, _) => PaintBoxButton();
        yield return _boxButton;
        PaintPins();
        (_pins.Parent as Panel)?.Children.Remove(_pins);
        yield return _pins;
    }

    void PaintBoxButton()
    {
        if (_boxButton is not { } button) return;
        var open = _box is not null;
        button.Background = open || button.IsPointerOver ? _ink.Pill : Brushes.Transparent;
        ((Avalonia.Controls.Shapes.Path)((Viewbox)button.Child!).Child!).Stroke = open ? _ink.Text : _ink.Secondary;
    }

    void PaintPins()
    {
        _pins.Children.Clear();
        var shown = PinnedScreens.Select(id => _screens.FirstOrDefault(s => s.Id == id)).OfType<ExtensionScreen>().ToList();
        if (_mode == Mode.Extension && _screens.FirstOrDefault(s => s.Id == _screenId) is { } current && !shown.Contains(current)) shown.Add(current);
        _pins.IsVisible = shown.Count > 0;
        if (shown.Count == 0) return;
        _pins.Children.Add(new Border { Width = 22, Height = 1, Background = _ink.Hairline, Margin = new Thickness(0, 4), HorizontalAlignment = HorizontalAlignment.Center });
        foreach (var screen in shown)
            _pins.Children.Add(RailButton(ExtensionBox.IconOf(screen), screen.Name, _mode == Mode.Extension && _screenId == screen.Id, () => OpenScreen(screen.Id)));
    }

    // ── El box ──────────────────────────────────────────────────────────────────────────────

    internal ExtensionBox? Box => (_box?.Child as Decorator)?.Child as ExtensionBox;

    internal void ToggleBox()
    {
        if (_box is not null)
        {
            CloseBox();
            return;
        }
        if (_boxButton is not { } button || Ui.Host(this) is not { } host) return;
        var box = new ExtensionBox(_ink, _screens, _extensionCount ?? 0, PinnedScreens.Contains);
        box.Opened += screen => OpenScreen(screen.Id);
        box.PinToggled += TogglePin;
        box.Manage += installed => OpenSettings(ExtensionsPanel.PageId, installed);
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            CloseBox();
            button.Focus();
        };
        // Al lado del botón: empieza 100 más arriba que él y a 2 del riel.
        var popup = _box = new Popup
        {
            PlacementTarget = button,
            Placement = PlacementMode.RightEdgeAlignedTop,
            HorizontalOffset = 13,
            VerticalOffset = -100,
            IsLightDismissEnabled = true,
            // Los demás botones del riel responden con el box abierto (y lo cierran).
            OverlayInputPassThroughElement = _rail,
            ShouldUseOverlayLayer = true,
            Child = new Decorator { Child = box },
        };
        popup.Closed += (_, _) =>
        {
            host.Children.Remove(popup);
            if (_box == popup) _box = null;
            _canvas.Cover(box, false);
            PaintBoxButton();
        };
        host.Children.Add(popup);
        popup.IsOpen = true;
        PaintBoxButton();
        _canvas.Cover(box, true);
        Dispatcher.UIThread.Post(() =>
        {
            _canvas.Refit(); // ya tiene su lugar
            // La sombra sale del box: lo que lo envuelve dentro de su capa no la corta.
            foreach (var around in box.GetVisualAncestors().TakeWhile(a => a is not Canvas)) around.ClipToBounds = false;
            box.Enter();
        }, DispatcherPriority.Background);
    }

    void CloseBox()
    {
        if (_box is { } box) box.IsOpen = false;
    }
}
