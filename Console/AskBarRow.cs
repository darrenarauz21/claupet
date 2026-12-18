namespace Claupet;

using Avalonia;
using Avalonia.Controls;

/// <summary>
/// La fila de la barra para pedir de Canvas: a quién se le pide, lo que viaja con el pedido (puede no haber), la caja, el
/// micrófono y enviar. La caja nunca baja de su ancho mínimo: si no cabe todo, primero se acorta lo que viaja (su etiqueta
/// termina en «…») y, si aun así no alcanza, la caja baja a su propia fila con el micrófono y enviar.
/// </summary>
sealed class AskBarRow : Panel
{
    /// <summary>Lo que viaja con el pedido no se acorta a menos de esto: más angosto ya no se lee.</summary>
    const double ExtrasMin = 96;
    const double RowGap = 6;

    readonly Control _lead, _input, _mic, _send;
    readonly Control? _extras;

    public AskBarRow(Control lead, Control? extras, Control input, Control mic, Control send)
    {
        (_lead, _extras, _input, _mic, _send) = (lead, extras, input, mic, send);
        Children.Add(lead);
        if (extras is not null) Children.Add(extras);
        Children.Add(input);
        Children.Add(mic);
        Children.Add(send);
    }

    /// <summary>Si la caja bajó a su propia fila (la barra es muy angosta para todo en una).</summary>
    internal bool Wrapped { get; private set; }

    double W(Control? c) => c?.DesiredSize.Width ?? 0;
    double H(Control? c) => c?.DesiredSize.Height ?? 0;

    protected override Size MeasureOverride(Size available)
    {
        var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
        _lead.Measure(free);
        _mic.Measure(free);
        _send.Measure(free);
        _extras?.Measure(free);
        var lead = W(_lead);
        var tail = W(_mic) + W(_send);
        var inputMin = _input.MinWidth + _input.Margin.Left + _input.Margin.Right;
        var width = available.Width;
        Wrapped = false;
        if (double.IsFinite(width) && width - lead - W(_extras) - tail < inputMin)
        {
            var budget = width - lead - tail - inputMin;
            if (_extras is not null && budget >= ExtrasMin) _extras.Measure(new Size(budget, available.Height));
            else Wrapped = true;
        }
        if (Wrapped)
        {
            _extras?.Measure(new Size(Math.Max(0, width - lead), available.Height));
            _input.Measure(new Size(Math.Max(0, width - tail), available.Height));
            var top = Math.Max(H(_lead), H(_extras));
            var bottom = Math.Max(H(_input), Math.Max(H(_mic), H(_send)));
            return new Size(width, top + RowGap + bottom);
        }
        var used = lead + W(_extras) + tail;
        _input.Measure(new Size(double.IsFinite(width) ? Math.Max(0, width - used) : double.PositiveInfinity, available.Height));
        var height = Math.Max(Math.Max(H(_lead), H(_extras)), Math.Max(H(_input), Math.Max(H(_mic), H(_send))));
        return new Size(double.IsFinite(width) ? width : used + W(_input), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        // Cada pieza se acomoda sola en el alto de su fila: a quién y lo que viaja, al centro; el micrófono y enviar, abajo.
        var x = 0.0;
        void Put(Control? c, double width, double y, double height)
        {
            if (c is null) return;
            c.Arrange(new Rect(x, y, Math.Max(0, width), height));
            x += Math.Max(0, width);
        }
        if (Wrapped)
        {
            var top = Math.Max(H(_lead), H(_extras));
            Put(_lead, W(_lead), 0, top);
            Put(_extras, Math.Min(W(_extras), final.Width - W(_lead)), 0, top);
            x = 0;
            var y = top + RowGap;
            var bottom = final.Height - y;
            Put(_input, final.Width - W(_mic) - W(_send), y, bottom);
            Put(_mic, W(_mic), y, bottom);
            Put(_send, W(_send), y, bottom);
            return final;
        }
        Put(_lead, W(_lead), 0, final.Height);
        Put(_extras, W(_extras), 0, final.Height);
        Put(_input, final.Width - x - W(_mic) - W(_send), 0, final.Height);
        Put(_mic, W(_mic), 0, final.Height);
        Put(_send, W(_send), 0, final.Height);
        return final;
    }
}
