namespace Claupet;

using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;

/// <summary>
/// El box de extensiones: las encendidas que tienen pantalla en una cuadrícula, con su buscador, la chincheta para fijarlas
/// en la barra de la izquierda y, al pie, lo de buscar más y administrarlas. Lo abre el botón de debajo de Ajustes
/// (ConsoleWindow.Extensions).
/// </summary>
sealed class ExtensionBox : Border
{
    const double Inside = 14;
    /// <summary>El alto de línea de todo lo de aquí, como en el diseño.</summary>
    internal const double Leading = 1.45;
    const string AddIcon = "M12,5 V19 M5,12 H19";
    const string FindIcon = "M17,11 A6,6 0 1 1 5,11 A6,6 0 1 1 17,11 Z M20,20 L15.5,15.5";
    internal const string PinIcon = "M9,4 H15 L14,10 L17,13 H7 L10,10 Z M12,13 V20";

    readonly Ink _ink;
    readonly IReadOnlyList<ExtensionScreen> _screens;
    readonly Func<string, bool> _pinned;
    readonly Border _cells = new();
    readonly TextBox? _search;

    public event Action<ExtensionScreen>? Opened;
    /// <summary>Se tocó su chincheta: fijarla o quitarla.</summary>
    public event Action<string>? PinToggled;
    /// <summary>«Buscar más extensiones» (false) o «Administrar» (true).</summary>
    public event Action<bool>? Manage;

    public ExtensionBox(Ink ink, IReadOnlyList<ExtensionScreen> screens, int installed, Func<string, bool> pinned)
    {
        _ink = ink;
        _screens = screens;
        _pinned = pinned;
        Width = 372;
        Background = ink.Raised;
        BorderBrush = ink.Hairline;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(16);
        BoxShadow = BoxShadows.Parse(ink.Dark ? "0 18 50 0 #80000000" : "0 18 50 0 #2E000000");
        Focusable = true;
        // Entra desde el botón: .16 s, como en el diseño.
        Opacity = 0;
        RenderTransformOrigin = new RelativePoint(0, 40, RelativeUnit.Absolute);
        RenderTransform = TransformOperations.Parse("translateX(-6px) scale(0.98)");
        var (time, easing) = (TimeSpan.FromMilliseconds(160), new SplineEasing(0.2, 0.8, 0.2, 1));
        Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = time, Easing = easing },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = time, Easing = easing },
        ];
        Ui.AutomationName(this, L.T("Extensiones"));

        var body = new StackPanel();
        if (screens.Count == 0)
        {
            var note = Note(L.T("Aquí van sus extensiones con pantalla"), L.T("Las que tiene instaladas trabajan sin una."));
            body.Children.Add(new Border { Margin = new Thickness(Inside, Inside, Inside, 0), Child = note });
        }
        else
        {
            _search = SearchField(out var field);
            var inside = new StackPanel { Margin = new Thickness(Inside, Inside, Inside, 0), Children = { field, _cells } };
            body.Children.Add(inside);
            Fill();
        }
        body.Children.Add(Foot(installed));
        Child = body;
    }

    /// <summary>Ya está en su lugar: entra y el teclado queda en el buscador.</summary>
    public void Enter()
    {
        Opacity = 1;
        RenderTransform = TransformOperations.Parse("translateX(0px) scale(1)");
        if (_search is { } search) search.Focus();
        else Focus();
    }

    internal string Query { get => _search?.Text ?? ""; set { if (_search is { } search) search.Text = value; } }

    TextBox SearchField(out Border field)
    {
        var input = new TextBox
        {
            PlaceholderText = L.T("Buscar extensión"),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = Ink.Sans,
            FontSize = 14,
            Foreground = _ink.Text,
            CaretBrush = _ink.Text,
            MinHeight = 0,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        input.Resources["TextControlPlaceholderForeground"] = input.Resources["TextControlPlaceholderForegroundPointerOver"]
            = input.Resources["TextControlPlaceholderForegroundFocused"] = _ink.Tertiary;
        // Avalonia lo pinta a media opacidad: así sale con el mismo tono que la lupa.
        input.TemplateApplied += (_, e) => { if (e.NameScope.Find<TextBlock>("PART_Placeholder") is { } placeholder) placeholder.Opacity = 1; };
        input.Resources["TextControlBackgroundPointerOver"] = input.Resources["TextControlBackgroundFocused"] = Brushes.Transparent;
        input.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        Ui.AutomationName(input, L.T("Buscar extensión"));
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 9, Children = { Ui.Icon(FindIcon, _ink.Tertiary, 19) } };
        Grid.SetColumn(input, 1);
        row.Children.Add(input);
        var box = field = new Border
        {
            Height = 38,
            Padding = new Thickness(11, 0),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = _ink.Hairline,
            Background = _ink.Surface,
            Child = row,
        };
        input.GotFocus += (_, _) => box.BorderBrush = _ink.Accent;
        input.LostFocus += (_, _) => box.BorderBrush = _ink.Hairline;
        input.TextChanged += (_, _) => Fill();
        return input;
    }

    /// <summary>Las que coinciden con lo buscado, de a tres por fila.</summary>
    void Fill()
    {
        var query = Query.Trim();
        var found = _screens.Where(s => s.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        _cells.Margin = found.Count == 0 ? default : new Thickness(0, 12, 0, 10);
        if (found.Count == 0)
        {
            _cells.Child = Note(L.T("Ninguna se llama así"), L.T("Puede que no la tenga instalada."));
            return;
        }
        var grid = new UniformGrid { Columns = 3, ColumnSpacing = 4, RowSpacing = 4 };
        foreach (var screen in found) grid.Children.Add(Cell(screen));
        _cells.Child = new ScrollViewer { Content = grid, MaxHeight = 340, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    Control Cell(ExtensionScreen screen)
    {
        var name = Ui.Text(screen.Name, 12.5, _ink.Text);
        name.TextWrapping = TextWrapping.Wrap;
        name.TextAlignment = TextAlignment.Center;
        name.LineHeight = 16.25;
        name.MaxLines = 3;
        var app = Ui.Press(new StackPanel { Spacing = 8, Children = { Tile(screen, 44, 12, 23), name } }, () => Opened?.Invoke(screen), name: screen.Name);
        app.Padding = new Thickness(6, 12, 6, 10);
        app.CornerRadius = new CornerRadius(12);

        var pinned = _pinned(screen.Id);
        var label = pinned ? L.T("Quitar de la barra") : L.T("Fijar en la barra");
        var pin = Ui.IconButton(_ink, PinIcon, label, () =>
        {
            PinToggled?.Invoke(screen.Id);
            Fill();
        }, size: 26, glyph: 15, color: pinned ? _ink.Accent : _ink.Tertiary, hover: _ink.Track, radius: 8, glyphHover: pinned ? null : _ink.Text);
        Ui.AutomationName(pin, label + ": " + screen.Name);
        pin.HorizontalAlignment = HorizontalAlignment.Right;
        pin.VerticalAlignment = VerticalAlignment.Top;
        pin.Margin = new Thickness(0, 6, 6, 0);

        var cell = new Panel { Background = Brushes.Transparent, Children = { app, pin } };
        void Paint()
        {
            app.Background = cell.IsPointerOver || app.IsFocused ? _ink.Pill : Brushes.Transparent;
            pin.Opacity = pinned || cell.IsPointerOver || pin.IsFocused ? 1 : 0;
        }
        cell.PropertyChanged += (_, e) => { if (e.Property == IsPointerOverProperty) Paint(); };
        foreach (var part in new[] { app, pin })
        {
            part.GotFocus += (_, _) => Paint();
            part.LostFocus += (_, _) => Paint();
        }
        Paint();
        return cell;
    }

    /// <summary>La teja de una extensión: su ícono sobre su color o, si no los trae, los que le tocan por su id.</summary>
    public static Border Tile(ExtensionScreen screen, double size, double radius, double glyph)
    {
        var tint = ExtensionMarket.Tint(screen.Id);
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(radius),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = screen.Color is { } color ? new SolidColorBrush(Color.Parse(color)) : new SolidColorBrush(tint, 0.18),
            Child = Ui.Icon(IconOf(screen), new SolidColorBrush(screen.IconColor is { } ink ? Color.Parse(ink) : tint), glyph),
        };
    }

    /// <summary>Los trazos de su ícono; los de una extensión cualquiera si no trae o no se entienden.</summary>
    public static string IconOf(ExtensionScreen screen)
    {
        if (screen.Icon is not { } icon) return Icons.Bolt;
        try
        {
            Geometry.Parse(icon);
            return icon;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return Icons.Bolt; }
    }

    Control Note(string title, string text)
    {
        var first = Ui.Text(title, 14, _ink.Text, FontWeight.Bold);
        var second = Ui.Text(text, 14, _ink.Secondary);
        foreach (var line in new[] { first, second })
        {
            line.TextWrapping = TextWrapping.Wrap;
            line.TextAlignment = TextAlignment.Center;
            line.LineHeight = line.FontSize * Leading;
        }
        return new StackPanel { Spacing = 4, Margin = new Thickness(14, 20, 14, 22), Children = { first, second } };
    }

    Control Foot(int installed)
    {
        var count = installed == 1 ? L.T("1 instalada") : L.T("{0} instaladas", installed);
        if (_screens.Count > 0) count += ", " + L.T("{0} con pantalla", _screens.Count);
        return new Border
        {
            BorderBrush = _ink.Hairline,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(6),
            Child = new StackPanel
            {
                Children =
                {
                    FootRow(AddIcon, L.T("Buscar más extensiones"), null, () => Manage?.Invoke(false)),
                    FootRow(ConsoleWindow.SettingsIcon, L.T("Administrar"), count, () => Manage?.Invoke(true)),
                },
            },
        };
    }

    Border FootRow(string icon, string text, string? side, Action onClick)
    {
        var glyph = Ui.Icon(icon, _ink.Secondary, 19);
        var label = Ui.Text(text, 14, _ink.Secondary);
        label.LineHeight = label.FontSize * Leading;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 10, Children = { glyph, label } };
        Grid.SetColumn(label, 1);
        if (side is not null)
        {
            var note = Ui.Text(side, 11.7, _ink.Tertiary);
            note.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(note, 2);
            row.Children.Add(note);
        }
        var button = Ui.Press(row, onClick, (b, on) =>
        {
            b.Background = on ? _ink.Pill : Brushes.Transparent;
            label.Foreground = on ? _ink.Text : _ink.Secondary;
            ((Avalonia.Controls.Shapes.Path)glyph.Child!).Stroke = label.Foreground;
        }, text);
        button.Padding = new Thickness(10, 9);
        button.CornerRadius = new CornerRadius(10);
        return button;
    }
}
