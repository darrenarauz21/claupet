namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// Lo de Ajustes › Canvas que cambia el panel (CanvasOptions). Con la pizarra y la mesa apagadas: los menús que crean o
/// insertan no las ofrecen (Offers), y una pizarra o una mesa que ya existe muestra el estado «apagada» con «Encender»
/// (ShowsBoardsOff, BoardsOffState y BoardOrOff), sin su página en vivo ni la barra para pedir.
/// </summary>
sealed partial class CanvasPane
{
    bool _boardsEnabled = true;

    /// <summary>
    /// La pizarra y la mesa de trabajo están encendidas (CanvasOptions.Boards). La Console lo pone al abrir y cada vez que
    /// cambia el ajuste; al cambiar, el panel se rehace (apagada, sale de la mesa; encendida, una mesa de trabajo la abre).
    /// </summary>
    public bool BoardsEnabled
    {
        get => _boardsEnabled;
        set
        {
            if (_boardsEnabled == value) return;
            _boardsEnabled = value;
            if (_pending) return; // todavía no se dibujó nada
            if (!value && _mesa) LeaveMesa();
            ForgetBlocks(); // las pizarras de adentro del documento cambian de vista
            Render(keepScroll: true);
            if (value) OpenDesk();
        }
    }

    /// <summary>Se tocó «Encender» en el aviso: la Console lo guarda en Ajustes › Canvas (el panel ya la encendió).</summary>
    public event Action? BoardsTurnedOn;

    /// <summary>Si se ofrece crear o insertar uno de ese tipo: el documento siempre; la pizarra y la mesa, si están encendidas.</summary>
    bool Offers(string type) => type == CanvasTypes.Document || BoardsEnabled;

    /// <summary>
    /// Lo que se ve es una pizarra o una mesa de trabajo (o la pizarra de un documento vista entera) y están apagadas: en
    /// su lugar va el estado «apagada».
    /// </summary>
    bool ShowsBoardsOff() => !BoardsEnabled && (_past ?? _doc) is { } doc
        && (CanvasTypes.Of(doc) is CanvasTypes.Board or CanvasTypes.Desk || _expanded is not null);

    /// <summary>
    /// Una pizarra dentro de un documento (suya o insertada): viva; sin página, su estado por causa o su imagen de solo
    /// lectura (BoardOffline); apagada, el aviso, que manda sobre lo de la página.
    /// </summary>
    Control BoardOrOff(string key, CanvasDoc target, CanvasSection section) =>
        BoardsEnabled ? LiveBoard(key, target, section) ?? BoardOffline(key, section) : BoardsOffState(compact: true);

    /// <summary>Enciende la pizarra y la mesa desde el aviso, sin ir a Ajustes.</summary>
    void TurnOnBoards()
    {
        BoardsEnabled = true;
        BoardsTurnedOn?.Invoke();
    }

    /// <summary>
    /// «La pizarra está apagada en Ajustes › Canvas» y «Encender»: centrado en todo el panel o, dentro de un documento
    /// (compact), en el lugar de la pizarra.
    /// </summary>
    Control BoardsOffState(bool compact = false)
    {
        var panel = new StackPanel
        {
            Spacing = compact ? 8 : 12, MaxWidth = 440, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = compact ? new Thickness(16, 24) : new Thickness(24, 110, 24, 24),
        };
        var desk = !compact && (_past ?? _doc) is { } doc && CanvasTypes.Of(doc) == CanvasTypes.Desk;
        var tile = TypeTile(desk ? CanvasTypes.Desk : CanvasTypes.Board, compact ? 40 : 64);
        tile.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(tile);
        var title = compact
            ? Ui.Text(L.T("La pizarra está apagada en Ajustes › Canvas"), 15, _ink.Text, FontWeight.SemiBold)
            : Ui.Text(L.T("La pizarra está apagada en Ajustes › Canvas"), 20, _ink.Text, FontWeight.SemiBold, Ink.Display);
        title.TextAlignment = TextAlignment.Center;
        title.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(title);
        var about = Ui.Text(L.T("La pizarra y la mesa de trabajo se apagaron juntas. Lo que tiene sigue guardado."), 13.5, _ink.Secondary);
        about.TextAlignment = TextAlignment.Center;
        about.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(about);
        var turnOn = Ui.Press(Ui.Text(L.T("Encender"), 13, Ink.On(_ink.Accent), FontWeight.Medium), TurnOnBoards, (b, on) => b.Opacity = on ? 0.9 : 1, L.T("Encender"));
        turnOn.Background = _ink.Accent;
        turnOn.CornerRadius = new CornerRadius(999);
        turnOn.Padding = new Thickness(16, 7);
        turnOn.HorizontalAlignment = HorizontalAlignment.Center;
        turnOn.Margin = new Thickness(0, 4, 0, 0);
        ToolTip.SetTip(turnOn, L.T("Encender"));
        panel.Children.Add(turnOn);
        return panel;
    }
}
