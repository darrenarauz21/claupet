using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Claupet;

/// <summary>Una superficie de lo que flota sobre una página viva: dónde queda (relativa a la página) y el radio de sus esquinas.</summary>
readonly record struct OverlayShape(Rect Area, double Radius)
{
    /// <summary>Con qué se pinta su contorno, para suavizarlo sobre la página; null si no es de un color liso y opaco.</summary>
    public OverlayPaint? Paint { get; init; }

    /// <summary>El control que la pinta: si cambia de color, hay que volver a dibujar su contorno.</summary>
    public Visual? Source { get; init; }
}

/// <summary>El fondo, la línea del borde (ya mezclada con el fondo) y su grosor.</summary>
readonly record struct OverlayPaint(Color Fill, Color Line, double Thickness);

/// <summary>
/// La forma de lo que flota sobre una página viva: la página, que va en una ventana aparte, deja un hueco igual y así no se
/// ve un borde oscuro en las esquinas redondeadas ni entre una tarjeta y la siguiente.
/// </summary>
static class OverlayShapes
{
    /// <summary>
    /// Las superficies pintadas de ese control: la suya o, si no tiene fondo, las de lo que lleva dentro. Lo que se dibuja sin
    /// fondo (un texto, un ícono) va con su rectángulo. Vacío si no se ve o no toca la página.
    /// </summary>
    public static IEnumerable<OverlayShape> Of(Control cover, Visual page)
    {
        if (!cover.IsEffectivelyVisible || cover.GetVisualParent() is not { } parent || parent.TransformToVisual(page) is not { } toPage) yield break;
        // Bounds y no la transformación: lo que entra subiendo se mide donde va a quedar.
        var place = Matrix.CreateTranslation(cover.Bounds.X, cover.Bounds.Y) * toPage;
        var limits = new Rect(cover.Bounds.Size);
        foreach (var (visual, radius) in Painted(cover))
        {
            var inCover = visual == cover ? limits : PlaceIn(visual, cover);
            // Lo que se sale de una lista que se desplaza no se ve.
            var area = inCover.Intersect(limits).TransformToAABB(place);
            if (area.Width <= 0 || area.Height <= 0) continue;
            // Con el zoom de la Console, el radio crece lo mismo que la superficie.
            var zoom = visual.Bounds.Width > 0 ? inCover.TransformToAABB(place).Width / visual.Bounds.Width : 1;
            yield return new OverlayShape(area, Math.Min(radius * zoom, Math.Min(area.Width, area.Height) / 2))
            {
                Paint = PaintOf(visual) is { } paint ? paint with { Thickness = paint.Thickness * zoom } : null,
                Source = visual,
            };
        }
    }

    /// <summary>Su lugar en cover, sin su propia animación de entrada; la del zoom (LayoutTransformControl) sí cuenta: es su tamaño.</summary>
    static Rect PlaceIn(Visual visual, Visual cover)
    {
        if (visual.GetVisualParent() is not { } holder) return default;
        if (holder is LayoutTransformControl) return visual.TransformToVisual(cover) is { } whole ? new Rect(visual.Bounds.Size).TransformToAABB(whole) : default;
        return holder.TransformToVisual(cover) is { } up ? visual.Bounds.TransformToAABB(up) : default;
    }

    static OverlayPaint? PaintOf(Visual visual)
    {
        var (background, line, thickness, corners) = visual switch
        {
            Border b => (b.Background, b.BorderBrush, b.BorderThickness, b.CornerRadius),
            ContentPresenter p => (p.Background, p.BorderBrush, p.BorderThickness, p.CornerRadius),
            _ => (null, null, default, default),
        };
        if (background is not ISolidColorBrush { Color.A: 255, Opacity: 1 } fill || !corners.IsUniform) return null;
        if (line is not ISolidColorBrush stroke || !thickness.IsUniform || thickness.Left <= 0) return new OverlayPaint(fill.Color, fill.Color, 0);
        var (over, under, alpha) = (stroke.Color, fill.Color, stroke.Color.A / 255.0 * stroke.Opacity);
        byte Mix(byte top, byte bottom) => (byte)Math.Round(bottom + (top - bottom) * alpha);
        return new OverlayPaint(under, Color.FromRgb(Mix(over.R, under.R), Mix(over.G, under.G), Mix(over.B, under.B)), thickness.Left);
    }

    static IEnumerable<(Visual Visual, double Radius)> Painted(Visual visual)
    {
        if (!visual.IsVisible || visual.Bounds.Width <= 0 || visual.Bounds.Height <= 0) yield break;
        var (background, corners) = visual switch
        {
            Border b => (b.Background, b.CornerRadius),
            ContentPresenter p => (p.Background, p.CornerRadius),
            Panel p => (p.Background, default),
            _ => ((IBrush?)null, default(CornerRadius)),
        };
        if (background is not null && background is not ISolidColorBrush { Color.A: 0 })
        {
            // Con esquinas distintas, la menor: el hueco nunca corta la superficie.
            yield return (visual, Math.Min(Math.Min(corners.TopLeft, corners.TopRight), Math.Min(corners.BottomLeft, corners.BottomRight)));
            yield break;
        }
        var children = visual.GetVisualChildren().ToList();
        if (children.Count == 0 && visual is not (Panel or Decorator or ContentPresenter)) yield return (visual, 0);
        foreach (var child in children)
            foreach (var found in Painted(child)) yield return found;
    }
}
