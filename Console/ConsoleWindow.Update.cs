namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// La cápsula de la versión nueva en la barra de arriba (UpdateBanner, la manda la bandeja con el estado). No se mueve,
/// no suena y no tapa nada: se queda hasta que se use o se cierre. Su botón hace lo de la fila de Ajustes › Sistema
/// (bajarla con permiso, cancelar o reiniciar) y la ✕ la cierra hasta que Claupet se inicie de nuevo (eso lo recuerda la
/// bandeja, no la Console: cerrar y abrir la Console no la trae de vuelta).
/// </summary>
sealed partial class ConsoleWindow
{
    UpdateBanner? _update;

    /// <summary>Llegó el estado: si la cápsula cambió, se rehace la barra de arriba (sin rehacer lo demás).</summary>
    void ShowUpdate(UpdateBanner? update, bool rebuilding)
    {
        if (update == _update) return;
        _update = update;
        if (!rebuilding) _header.Child = Header();
    }

    Control? UpdatePill()
    {
        if (_update is not { } update) return null;
        // Lista para instalar, en verde (el del éxito, que en la Console pinta las cadenas del código); si no, el acento.
        var tone = update.Step == UpdateStep.Ready ? _ink.String : _ink.Accent;
        var color = tone is ISolidColorBrush { Color: var c } ? c : Colors.Gray;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = tone, VerticalAlignment = VerticalAlignment.Center });
        if (update.Step == UpdateStep.Downloading)
        {
            row.Children.Add(Ui.Text(L.T("Descargando Claupet {0}", update.Version), 12, _ink.Secondary));
            var percent = Math.Clamp(update.Percent, 0, 100);
            row.Children.Add(new Border
            {
                Width = 90, Height = 4, CornerRadius = new CornerRadius(2), Background = _ink.Track, ClipToBounds = true,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Border { Width = 90 * percent / 100.0, Background = tone, HorizontalAlignment = HorizontalAlignment.Left },
            });
            row.Children.Add(Ui.Text(percent + " %", 12, _ink.Secondary));
        }
        else
        {
            var text = Ui.Text("", 12, _ink.Secondary);
            text.Inlines = new InlineCollection
            {
                new Run("Claupet " + update.Version) { Foreground = _ink.Text, FontWeight = FontWeight.SemiBold },
                new Run(" " + (update.Step == UpdateStep.Ready ? L.T("está lista") : L.T("está disponible"))),
            };
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
        }

        var label = Ui.Text(update.Action, 12, tone, FontWeight.SemiBold);
        var action = Ui.Press(label, () => _client.Send(new ConsoleMessage { Type = ConsoleLink.Action, Key = ConsoleLink.UpdateAct }),
            (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, update.Action);
        action.Padding = new Thickness(8, 3);
        action.CornerRadius = new CornerRadius(10);
        action.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(action);

        var cross = new Path
        {
            Data = Geometry.Parse("M2.5,2.5 L9.5,9.5 M9.5,2.5 L2.5,9.5"), Stroke = _ink.Tertiary, StrokeThickness = 1.2,
            StrokeLineCap = PenLineCap.Round, Width = 12, Height = 12,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var close = Ui.Press(cross, CloseUpdate, (b, on) =>
        {
            b.Background = on ? _ink.Pill : Brushes.Transparent;
            cross.Stroke = on ? _ink.Text : _ink.Tertiary;
        }, L.T("Cerrar"));
        close.Width = close.Height = 22;
        close.CornerRadius = new CornerRadius(11);
        close.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(close);

        return new Border
        {
            Child = row,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10, 0, 3, 0),
            Background = new SolidColorBrush(Color.FromArgb(0x24, color.R, color.G, color.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x59, color.R, color.G, color.B)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 10, 0),
        };
    }

    /// <summary>La ✕: se va enseguida y la bandeja recuerda que se cerró.</summary>
    void CloseUpdate()
    {
        _update = null;
        _header.Child = Header();
        _client.Send(new ConsoleMessage { Type = ConsoleLink.Action, Key = ConsoleLink.UpdateClose });
    }
}
