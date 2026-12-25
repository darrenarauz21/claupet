namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// El ícono de puntos de la cabecera mueve el panel: al arrastrarlo aparecen dos franjas, a la izquierda y a la derecha
/// de la ventana, y el panel se muda a la que se suelta. Un clic sin arrastrar lo pasa al otro lado.
/// </summary>
sealed partial class EditorFiles
{
    /// <summary>El ancho de cada franja donde se suelta el panel.</summary>
    const double ZoneWidth = 110;
    /// <summary>Cuánto hay que mover el puntero para que sea arrastrar y no un clic.</summary>
    const double DragStart = 6;

    Border PlaceGrip()
    {
        var name = L.T("Mover el panel: arrástrelo o haga clic para pasarlo al otro lado");
        var grip = new Border
        {
            Child = Ui.Icon(Icons.Grip, _ink.Tertiary, 15),
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.SizeAll),
        };
        ToolTip.SetTip(grip, name);
        Ui.AutomationName(grip, name);
        grip.PointerEntered += (_, _) => grip.Background = _ink.Pill;
        grip.PointerExited += (_, _) => grip.Background = Brushes.Transparent;

        Panel? host = null;
        Point? from = null;
        (Border Left, Border Right)? zones = null;
        bool? toRight = null;
        void End()
        {
            from = null;
            if (zones is { } shown && host is not null)
            {
                host.Children.Remove(shown.Left);
                host.Children.Remove(shown.Right);
            }
            zones = null;
        }
        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed || Ui.Host(grip) is not { } panel) return;
            host = panel;
            from = e.GetPosition(host);
            toRight = null;
            e.Pointer.Capture(grip);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (from is not { } start || host is null) return;
            var at = e.GetPosition(host);
            if (zones is null)
            {
                if (Math.Abs(at.X - start.X) + Math.Abs(at.Y - start.Y) < DragStart) return;
                zones = (Zone(L.T("A la izquierda"), HorizontalAlignment.Left), Zone(L.T("A la derecha"), HorizontalAlignment.Right));
                host.Children.Add(zones.Value.Left);
                host.Children.Add(zones.Value.Right);
            }
            toRight = at.X <= ZoneWidth ? false : at.X >= host.Bounds.Width - ZoneWidth ? true : null;
            PaintZone(zones.Value.Left, toRight == false);
            PaintZone(zones.Value.Right, toRight == true);
        };
        grip.PointerReleased += (_, e) =>
        {
            if (from is null) return;
            var dragged = zones is not null;
            e.Pointer.Capture(null);
            End();
            if (!dragged) OnRight = !OnRight;
            else if (toRight is { } right) OnRight = right;
        };
        grip.PointerCaptureLost += (_, _) => End();
        return grip;
    }

    /// <summary>Una franja de la ventana donde se puede soltar el panel.</summary>
    Border Zone(string text, HorizontalAlignment side)
    {
        var label = Ui.Text(text, 13, _ink.Text, FontWeight.SemiBold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        var zone = new Border
        {
            Child = label,
            Width = ZoneWidth,
            HorizontalAlignment = side,
            Margin = new Thickness(8),
            CornerRadius = new CornerRadius(14),
            BorderBrush = _ink.Accent,
            BorderThickness = new Thickness(1.5),
            IsHitTestVisible = false,
            ZIndex = 100,
        };
        PaintZone(zone, hot: false);
        return zone;
    }

    void PaintZone(Border zone, bool hot) => zone.Background = Ui.Translucent(_ink.Accent, hot ? 0.3 : 0.1);
}
