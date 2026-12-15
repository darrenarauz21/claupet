namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// La Terminal dentro del editor, abajo o a la derecha (Ctrl+ñ la muestra o la oculta). Es la misma Terminal de la
/// Console, con las mismas sesiones: la Console la pone aquí con HoldTerminal y se la lleva al volver a su vista. Arriba
/// van las sesiones (TerminalTabs) y los botones de cambiarla de lugar, abrirla en su pestaña y ocultarla; su borde se
/// arrastra para cambiar el tamaño. Dónde va y cuánto mide se recuerdan.
/// </summary>
sealed partial class EditorPane
{
    /// <summary>Entre cuánto se puede arrastrar: el alto abajo y el ancho a la derecha.</summary>
    public const double DockMinHeight = 140, DockMaxHeight = 640, DockMinWidth = 300, DockMaxWidth = 820;
    /// <summary>Lo que mide la primera vez: el alto abajo y el ancho a la derecha.</summary>
    public const double DockHeight = 260, DockWidth = 460;
    /// <summary>El grosor del borde que se arrastra.</summary>
    const double DockGripSize = 6;

    /// <summary>El texto (con lo que flota) y, al lado o debajo, la Terminal.</summary>
    readonly Grid _middle = new();
    readonly Border _dock = new() { ClipToBounds = true };
    readonly Border _dockHost = new();
    readonly Grid _dockHead = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 38, Margin = new Thickness(10, 0, 8, 0) };
    readonly ScrollViewer _dockTabs = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly Border _dockGrip = new() { Background = Brushes.Transparent, ZIndex = 1 };

    /// <summary>Las sesiones de la Terminal como pestañas (TerminalPane.DockTabs); las pone la Console.</summary>
    public Control? TerminalTabs
    {
        get => _dockTabs.Content as Control;
        set => _dockTabs.Content = value;
    }
    /// <summary>Se mostró o se ocultó la Terminal: la Console la pone aquí o se la lleva.</summary>
    public event Action? TerminalChanged;
    /// <summary>«Abrir en la pestaña de la Terminal»: la Console pasa a su vista, con la misma sesión.</summary>
    public event Action? TerminalOpened;

    public bool TerminalShown => Files.State.TerminalOpen;

    void BuildDock()
    {
        var inner = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        inner.Children.Add(_dockHead);
        Grid.SetRow(_dockHost, 1);
        inner.Children.Add(_dockHost);
        _dock.Child = inner;
        _middle.Children.Add(_body);
        _middle.Children.Add(_dockGrip);
        _middle.Children.Add(_dock);
        DragDock();
    }

    /// <summary>Pone la Terminal (la de la Console) en su lugar; si estaba en otro, sale de ahí.</summary>
    public void HoldTerminal(Control terminal)
    {
        if (_dockHost.Child == terminal) return;
        switch (terminal.Parent)
        {
            case Decorator holder: holder.Child = null; break;
            case Panel panel: panel.Children.Remove(terminal); break;
        }
        _dockHost.Child = terminal;
    }

    /// <summary>La suelta, para que la Console la ponga en su vista.</summary>
    public void ReleaseTerminal() => _dockHost.Child = null;

    /// <summary>Ctrl+ñ: la muestra o la oculta.</summary>
    public void ToggleTerminal()
    {
        Files.State.TerminalOpen = !Files.State.TerminalOpen;
        Files.State.Save();
        ArrangeDock();
        TerminalChanged?.Invoke();
    }

    void PlaceTerminal(bool right)
    {
        Files.State.TerminalRight = right;
        Files.State.TerminalOpen = true;
        Files.State.Save();
        ArrangeDock();
        TerminalChanged?.Invoke();
    }

    /// <summary>El texto y la Terminal según dónde va y cuánto mide (o el texto solo, si está oculta).</summary>
    void ArrangeDock()
    {
        var state = Files.State;
        var open = state.TerminalOpen;
        var right = state.TerminalRight;
        var size = right ? Math.Clamp(state.TerminalWidth, DockMinWidth, DockMaxWidth) : Math.Clamp(state.TerminalHeight, DockMinHeight, DockMaxHeight);
        _middle.RowDefinitions.Clear();
        _middle.ColumnDefinitions.Clear();
        var lengths = new[] { new GridLength(1, GridUnitType.Star), new GridLength(open ? DockGripSize : 0), new GridLength(open ? size : 0) };
        if (right) foreach (var length in lengths) _middle.ColumnDefinitions.Add(new ColumnDefinition(length));
        else foreach (var length in lengths) _middle.RowDefinitions.Add(new RowDefinition(length));
        Control[] parts = [_body, _dockGrip, _dock];
        for (var i = 0; i < parts.Length; i++)
        {
            Grid.SetRow(parts[i], right ? 0 : i);
            Grid.SetColumn(parts[i], right ? i : 0);
        }
        _dock.IsVisible = _dockGrip.IsVisible = open;
        _dock.BorderBrush = _ink.Hairline;
        _dock.BorderThickness = right ? new Thickness(1, 0, 0, 0) : new Thickness(0, 1, 0, 0);
        _dockGrip.Cursor = new Cursor(right ? StandardCursorType.SizeWestEast : StandardCursorType.SizeNorthSouth);
        RenderDockHead();
    }

    void RenderDockHead()
    {
        _dockHead.Children.Clear();
        _dockHead.Children.Add(_dockTabs);
        var right = Files.State.TerminalRight;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(Small(right ? Icons.DockBottom : Icons.DockRight, right ? L.T("Terminal abajo") : L.T("Terminal a la derecha"), () => PlaceTerminal(!right), 14));
        buttons.Children.Add(Small(Icons.External, L.T("Abrir en la pestaña de la Terminal"), () => TerminalOpened?.Invoke(), 14));
        buttons.Children.Add(Small(Icons.Minus, L.T("Ocultar la Terminal · Ctrl+ñ"), ToggleTerminal, 14));
        Grid.SetColumn(buttons, 1);
        _dockHead.Children.Add(buttons);
    }

    /// <summary>Arrastrar el borde cambia el alto (abajo) o el ancho (a la derecha); al soltar, se guarda.</summary>
    void DragDock()
    {
        double? from = null;
        double size = 0;
        _dockGrip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_dockGrip).Properties.IsLeftButtonPressed) return;
            var right = Files.State.TerminalRight;
            from = right ? e.GetPosition(_middle).X : e.GetPosition(_middle).Y;
            size = right ? _middle.ColumnDefinitions[2].Width.Value : _middle.RowDefinitions[2].Height.Value;
            e.Pointer.Capture(_dockGrip);
            e.Handled = true;
        };
        _dockGrip.PointerMoved += (_, e) =>
        {
            if (from is not { } start) return;
            var state = Files.State;
            // La Terminal está después del borde: llevarlo hacia el texto la agranda.
            if (state.TerminalRight)
            {
                state.TerminalWidth = Math.Clamp(size - (e.GetPosition(_middle).X - start), DockMinWidth, DockMaxWidth);
                _middle.ColumnDefinitions[2].Width = new GridLength(state.TerminalWidth);
            }
            else
            {
                state.TerminalHeight = Math.Clamp(size - (e.GetPosition(_middle).Y - start), DockMinHeight, DockMaxHeight);
                _middle.RowDefinitions[2].Height = new GridLength(state.TerminalHeight);
            }
        };
        _dockGrip.PointerReleased += (_, e) =>
        {
            if (from is null) return;
            from = null;
            e.Pointer.Capture(null);
            Files.State.Save();
        };
    }
}
