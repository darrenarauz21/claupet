namespace Claupet;

using Avalonia.Controls;
using Avalonia.Media;

/// <summary>
/// Canvas en vivo, lo que no se escribe letra a letra: una tabla CSV suma filas a medida que cierran, y un diagrama o un
/// plan muestran el texto que llega hasta que se pueden leer completos; desde ahí se dibujan (a lo más cada 1,2 s) y queda
/// el último dibujo mientras lo nuevo no se pueda leer.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>Lo que se ve de una sección que no es texto mientras llega; null si se ve como texto (con su cursor).</summary>
    Control? LiveDrawing(LiveHost live, string text)
    {
        var source = CanvasLiveMarks.Strip(text);
        switch (live.Kind)
        {
            case CanvasKinds.Data when (live.Language ?? "").Equals("csv", StringComparison.OrdinalIgnoreCase):
                // Solo las filas que ya cerraron (con su salto de línea).
                var cut = source.LastIndexOf('\n');
                return cut <= 0 ? null : CsvGrid(source[..cut]);
            case CanvasKinds.Diagram or CanvasKinds.Plan:
                if ((live.Drawn is null || Clock() - live.DrawnAt >= TimeSpan.FromSeconds(1.2)) && Readable(live.Kind, source) is { } readable && readable != live.Drawn)
                {
                    live.Drawn = readable;
                    live.DrawnAt = Clock();
                    Redraw(live, live.Kind == CanvasKinds.Plan ? PlanSection(readable, "summary") : Diagram(readable, animate: false));
                }
                return live.DrawnView is { Children.Count: > 0 } view ? Detach(view) : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// El dibujo nuevo de un diagrama o un plan que llega aparece sobre el anterior en 180 ms (ease-out) y el anterior se
    /// quita (s6: «el mismo fundido de 180 ms»; Canvas lo dibuja en Avalonia, así que sí admite transparencia). Sin
    /// animaciones, cambia de una vez.
    /// </summary>
    void Redraw(LiveHost live, Control? drawing)
    {
        if (drawing is null) return;
        var view = live.DrawnView ??= new Grid { Tag = "drawing" };
        if (!TerminalPane.Animate || view.Children.Count == 0)
        {
            view.Children.Clear();
            view.Children.Add(drawing);
            return;
        }
        drawing.Opacity = 0;
        drawing.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }];
        view.Children.Add(drawing);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => drawing.Opacity = 1, Avalonia.Threading.DispatcherPriority.Background);
        // El anterior se quita cuando el nuevo ya apareció (lo hace el reloj de la escritura: SettleDrawings).
        live.DrawnSwap = Clock() + TimeSpan.FromMilliseconds(180);
    }

    /// <summary>Quita los dibujos anteriores que ya quedaron tapados por el nuevo (180 ms después de que empezó a aparecer).</summary>
    void SettleDrawings(DateTime now)
    {
        foreach (var live in _liveHosts.Values)
            if (live.DrawnView is { Children.Count: > 1 } view && now >= live.DrawnSwap)
                view.Children.RemoveRange(0, view.Children.Count - 1);
    }

    /// <summary>
    /// Lo que ya se puede leer completo de un diagrama o un plan: un plan, su JSON entero; un flujo, hasta su último renglón
    /// cerrado. Null si todavía nada.
    /// </summary>
    string? Readable(string kind, string source)
    {
        if (kind == CanvasKinds.Plan) return PlanPanel.TryParse(source) is not null ? source : null;
        var cut = source.LastIndexOf('\n');
        return cut > 0 && Diagram(source[..cut], animate: false) is not null ? source[..cut] : null;
    }

    /// <summary>
    /// Cuándo se le pidió algo por última vez a la sesión de la Terminal de ese agente (la más reciente si hay varias), o
    /// null si no es de la Terminal: entonces cuentan sus cambios seguidos.
    /// </summary>
    DateTimeOffset? LastAsk(string author) =>
        new[] { AskedAt(author) }
            .Concat((_sessions?.List() ?? []).Where(s => s.Name == author).Select(s => s.Agent.Transcript.LastAsk))
            .Max();
}

/// <summary>El color de cada especialista por su nombre (el de su ficha), leído de vez en cuando y no en cada dibujo.</summary>
static class SpecialistColors
{
    static Dictionary<string, Color> _known = new(StringComparer.OrdinalIgnoreCase);
    static DateTime _read;

    public static Color? Of(string name)
    {
        if (DateTime.UtcNow - _read > TimeSpan.FromSeconds(10))
        {
            _read = DateTime.UtcNow;
            var known = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var s in Specialists.All())
                    if (s.Name is { Length: > 0 } n && Color.TryParse(s.Color, out var c)) known.TryAdd(n, c);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
            _known = known;
        }
        return _known.TryGetValue(name, out var color) ? color : null;
    }
}
