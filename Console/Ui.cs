namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SD = System.Drawing;

/// <summary>Las piezas chicas de la Console: textos, lo que se toca, el chevrón y el ícono de Claupet.</summary>
static class Ui
{
    /// <summary>Lo que se ve en vez de cada letra en un campo secreto.</summary>
    public const char SecretChar = '•';

    public static readonly Cursor Hand = new(StandardCursorType.Hand);

    /// <summary>
    /// El panel de la ventana donde van las listas, tarjetas y menús que flotan: su contenido o, si va dentro del zoom del
    /// tamaño del texto (Ajustes › Apariencia; un Decorator), el panel de adentro, que se agranda con lo demás. null si la
    /// ventana no tiene ninguno.
    /// </summary>
    public static Panel? Host(Visual anchor) => TopLevel.GetTopLevel(anchor)?.Content switch
    {
        Panel panel => panel,
        Decorator { Child: Panel inner } => inner,
        _ => null,
    };

    /// <summary>
    /// Lo que está abierto en las capas de arriba de la ventana: los menús, las listas y los globos. Desde Avalonia 12 los
    /// Popup no van en OverlayLayer sino en una capa suya, que no es pública: se buscan en todas las del VisualLayerManager.
    /// </summary>
    public static IEnumerable<Control> Floating(Visual anchor) =>
        anchor.GetVisualAncestors().OfType<VisualLayerManager>().SelectMany(m => m.GetVisualChildren()).OfType<Canvas>()
            .Where(layer => layer is not AdornerLayer).SelectMany(layer => layer.Children).Where(child => child.IsVisible);

    /// <summary>Después de cada acomodo, si cambió lo que flota encima (covers) o su lugar, corre changed.</summary>
    public static void WatchCovers(Control owner, Func<IEnumerable<Control>> covers, Action changed)
    {
        List<(Control, Rect)> last = [];
        owner.LayoutUpdated += (_, _) =>
        {
            var now = covers().Select(c => (c, c.Bounds)).ToList();
            if (now.SequenceEqual(last)) return;
            last = now;
            changed();
        };
    }

    /// <summary>
    /// Un ícono de trazo: un path de 24×24 al tamaño pedido, con las puntas y las uniones redondeadas. fill: relleno en vez
    /// de trazo. Es el único de la Console: antes había una copia en cada vista.
    /// </summary>
    public static Viewbox Icon(string path, IBrush? brush, double size, double thickness = 1.7, bool fill = false) => new()
    {
        Width = size,
        Height = size,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(path),
            Stroke = fill ? null : brush,
            Fill = fill ? brush : null,
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Width = 24,
            Height = 24,
        },
    };

    /// <summary>
    /// Un botón de solo ícono con su nombre al pasar el mouse: el único de la Console; cada vista le pasa su medida y sus
    /// colores. color: el del ícono (Secondary); background: el fondo quieto (transparente); hover: el fondo al pasar el
    /// mouse (Pill); fade: al pasar el mouse baja la opacidad en vez de cambiar el fondo; still: no cambia al pasar el
    /// mouse (un botón ya marcado). Con Tag «solid» (un fondo de color puesto después) el fondo no cambia, y con Tag true
    /// queda con el de hover. glyphHover: el color del ícono al pasar el mouse (el mismo).
    /// </summary>
    public static Border IconButton(Ink ink, string path, string name, Action onClick, double size = 34, double glyph = 17,
        double thickness = 1.7, bool fill = false, IBrush? color = null, IBrush? background = null, IBrush? hover = null,
        double radius = 999, double? height = null, bool fade = false, bool still = false, IBrush? glyphHover = null)
    {
        var idle = background ?? Brushes.Transparent;
        var over = hover ?? ink.Pill;
        Action<Border, bool>? onHover = still ? null
            : fade ? (b, on) => b.Opacity = on ? 0.85 : 1
            : (b, on) =>
            {
                if (b.Tag is "solid") return;
                b.Background = on || b.Tag is true ? over : idle;
                if (glyphHover is not null && b.Child is Viewbox { Child: Avalonia.Controls.Shapes.Path glyphPath }) glyphPath.Stroke = on ? glyphHover : color ?? ink.Secondary;
            };
        var button = Press(Icon(path, color ?? ink.Secondary, glyph, thickness, fill), onClick, onHover, name);
        button.Width = size;
        button.Height = height ?? size;
        button.CornerRadius = new CornerRadius(radius);
        button.Background = idle;
        ToolTip.SetTip(button, name);
        return button;
    }

    /// <summary>Los dibujos de los botones de una ventana propia, en un cuadro de 12: minimizar, maximizar y cerrar.</summary>
    public const string MinimizeGlyph = "M2,6 L10,6";
    public const string MaximizeGlyph = "M3,2 L9,2 Q10,2 10,3 L10,9 Q10,10 9,10 L3,10 Q2,10 2,9 L2,3 Q2,2 3,2 Z";
    public const string CloseGlyph = "M2.5,2.5 L9.5,9.5 M9.5,2.5 L2.5,9.5";

    /// <summary>Un botón de la barra de una ventana propia (la Console, el Navegador aparte); el de cerrar se pone rojo.</summary>
    public static Border Caption(Ink ink, string path, string name, Action onClick, bool danger = false)
    {
        var icon = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(path),
            Stroke = ink.Secondary,
            StrokeThickness = 1,
            StrokeLineCap = PenLineCap.Round,
            Width = 12,
            Height = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var hoverBrush = danger ? new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)) : ink.Pill;
        var button = Press(icon, onClick, (b, on) =>
        {
            b.Background = on ? hoverBrush : Brushes.Transparent;
            icon.Stroke = on && danger ? Brushes.White : ink.Secondary;
        }, name);
        button.Width = 38;
        button.Height = 32;
        button.CornerRadius = new CornerRadius(8);
        button.Focusable = false;
        return button;
    }

    /// <summary>El mismo color con otra opacidad (de 0 a 1); un pincel que no es de un color, tal cual.</summary>
    public static IBrush Translucent(IBrush brush, double opacity) =>
        brush is ISolidColorBrush solid ? new SolidColorBrush(solid.Color, opacity) : brush;

    /// <summary>
    /// Un botón con texto en forma de píldora: el único de la Console; cada vista le pasa su medida. size: la letra;
    /// height y padding: el alto y el margen a los lados; fade: la opacidad al pasar el mouse (null: no cambia).
    /// </summary>
    public static Border Pill(string text, IBrush background, IBrush foreground, Action onClick, double size = 13, double height = 32,
        double padding = 14, double? fade = null)
    {
        var pill = Press(Text(text, size, foreground, FontWeight.SemiBold), onClick, fade is { } opacity ? (b, on) => b.Opacity = on ? opacity : 1 : null, text);
        pill.Background = background;
        pill.Height = height;
        pill.Padding = new Thickness(padding, 0);
        pill.CornerRadius = new CornerRadius(999);
        return pill;
    }

    /// <summary>
    /// Lo que se ve de un aviso breve (Canvas, Proyectos y el editor): una tarjeta redonda del tema con su ícono, si lo
    /// tiene, el texto y, si hay una acción («Deshacer»), su botón. Cada vista decide dónde va, cuándo aparece y cuándo se va.
    /// </summary>
    public static Border ToastBody(Ink ink, string text, string? icon = null, (string Label, Action Run)? action = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (icon is not null) row.Children.Add(Icon(icon, ink.Secondary, 14));
        var message = Text(text, 13, ink.Text);
        message.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(message);
        if (action is { } act)
        {
            var button = Pill(act.Label, ink.Pill, ink.Text, act.Run, height: 26, padding: 12);
            button.Margin = new Thickness(2, 0, 0, 0);
            row.Children.Add(button);
        }
        return new Card(ink, 999) { Child = row, Padding = action is null ? new Thickness(14, 7) : new Thickness(14, 4, 4, 4), MaxWidth = 520 };
    }

    public static TextBlock Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal, FontFamily? family = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush,
        FontWeight = weight,
        FontFamily = family ?? Ink.Sans,
        VerticalAlignment = VerticalAlignment.Center,
        // Si no cabe, termina en «…» en vez de salirse de su lugar (un nombre, una carpeta o una rama largos).
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>
    /// Algo que se toca con el mouse o con Enter/Espacio (con Tab se llega). hover recibe si el puntero
    /// está encima, para cambiar el fondo.
    /// </summary>
    public static Border Press(Control child, Action onClick, Action<Border, bool>? hover = null, string? name = null)
    {
        var border = new Border { Child = child, Cursor = Hand, Focusable = true, Background = Brushes.Transparent };
        if (name is not null) AutomationName(border, name);
        var pressed = false;
        border.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(border).Properties.IsLeftButtonPressed) return;
            pressed = true;
            e.Handled = true;
        };
        border.PointerReleased += (_, e) =>
        {
            if (!pressed) return;
            pressed = false;
            e.Handled = true;
            if (border.Bounds.WithX(0).WithY(0).Contains(e.GetPosition(border))) onClick();
        };
        border.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space)) return;
            e.Handled = true;
            onClick();
        };
        if (hover is not null)
        {
            border.PointerEntered += (_, _) => hover(border, true);
            border.PointerExited += (_, _) => hover(border, false);
        }
        return border;
    }

    /// <summary>
    /// Una caja de texto sin los fondos ni el marco de Fluent, que al enfocarla la pintan de negro y azul en cualquier
    /// tema: el fondo lo pone lo que la rodea, o background. Antes había una copia en cada vista.
    /// </summary>
    public static void Bare(Ink ink, TextBox box, IBrush? background = null)
    {
        foreach (var state in new[] { "", "PointerOver", "Focused" })
        {
            box.Resources["TextControlBackground" + state] = background ?? Brushes.Transparent;
            box.Resources["TextControlBorderBrush" + state] = Brushes.Transparent;
            box.Resources["TextControlForeground" + state] = ink.Text;
        }
        box.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
    }

    /// <summary>
    /// Un campo de búsqueda: la caja con la lupa encima, a la izquierda (el Padding de la caja le deja el lugar), y su texto
    /// de ayuda como nombre para el lector de pantalla. La caja puede venir de otro campo: al redibujar se pasa a este sin
    /// perder lo escrito. pill: la píldora de atrás, si la caja no pinta su fondo; size, left, thickness e icon: la lupa.
    /// </summary>
    public static Panel SearchField(Ink ink, TextBox box, IBrush? pill = null, double size = 13, double left = 10, double thickness = 1.8, string icon = Icons.Search)
    {
        if (box.Parent is Panel old) old.Children.Remove(box);
        if (box.PlaceholderText is { Length: > 0 } name) AutomationName(box, name);
        var lens = Icon(icon, ink.Tertiary, size, thickness);
        lens.HorizontalAlignment = HorizontalAlignment.Left;
        lens.Margin = new Thickness(left, 0, 0, 0);
        lens.IsHitTestVisible = false;
        var field = new Panel();
        if (pill is not null) field.Children.Add(new Border { Background = pill, CornerRadius = new CornerRadius(9) });
        field.Children.Add(box);
        field.Children.Add(lens);
        return field;
    }

    /// <summary>La cabeza de una paleta de búsqueda (Ctrl+K): la lupa grande y, al lado, la caja.</summary>
    public static Grid SearchHead(Ink ink, TextBox box)
    {
        if (box.Parent is Panel old) old.Children.Remove(box);
        var lens = Icon(Icons.Search, ink.Tertiary, 17, 1.9);
        lens.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(box, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(16, 13), Children = { lens, box } };
    }

    public static void AutomationName(Control control, string name) => Avalonia.Automation.AutomationProperties.SetName(control, name);

    /// <summary>
    /// La lista que mandó la bandeja, junto a lo que la pidió. Las opciones que terminan en «…» hacen algo en vez de
    /// elegir («Elegir otra carpeta…»): van separadas, abajo. reply: la elegida, o null si se cerró sin elegir.
    /// </summary>
    public static void ShowOptions(ConsoleMessage message, Control anchor, Ink ink, Action<string?> reply) =>
        DropList.Show(anchor, ink,
            (message.Options ?? []).Select(o => new DropList.Entry(o.Id, o.Label, Selected: o.Id == message.Value, Action: o.Label.EndsWith('…'), Danger: o.Danger)).ToList(),
            reply);

    public static Avalonia.Controls.Shapes.Path Chevron(IBrush brush) => new()
    {
        Data = Geometry.Parse("M3.25,4.9 L6.5,8.1 L9.75,4.9"),
        Stroke = brush,
        StrokeThickness = 1.6,
        StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round,
        Width = 13,
        Height = 13,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Los cuadritos del ícono de Claupet, recortados a lo que pinta.</summary>
    public static readonly (IBrush Brush, Rect Rect)[] Logo = LogoPixels();

    static (IBrush, Rect)[] LogoPixels()
    {
        var rects = new List<(SD.Color Color, Rect Rect)>();
        ClaupetLogo.Paint((color, x, y, w, h) => rects.Add((color, new Rect(x, y, w, h))));
        if (rects.Count == 0) return [];
        var left = rects.Min(r => r.Rect.Left);
        var top = rects.Min(r => r.Rect.Top);
        return rects.Select(r => ((IBrush)new SolidColorBrush(Color.FromArgb(r.Color.A, r.Color.R, r.Color.G, r.Color.B)),
            r.Rect.Translate(new Vector(-left, -top)))).ToArray();
    }

    static Size LogoSize => Logo.Length == 0 ? new Size(1, 1) : new Size(Logo.Max(h => h.Rect.Right), Logo.Max(h => h.Rect.Bottom));

    public static void PaintLogo(DrawingContext dc, Rect box)
    {
        var size = LogoSize;
        var unit = Math.Min(box.Width / size.Width, box.Height / size.Height);
        var x0 = box.X + (box.Width - size.Width * unit) / 2;
        var y0 = box.Y + (box.Height - size.Height * unit) / 2;
        using (dc.PushRenderOptions(new RenderOptions { EdgeMode = EdgeMode.Aliased }))
            foreach (var (brush, r) in Logo)
                dc.FillRectangle(brush, new Rect(x0 + r.X * unit, y0 + r.Y * unit, r.Width * unit, r.Height * unit));
    }

    /// <summary>El ícono de la ventana: el de Claupet.</summary>
    public static WindowIcon LogoIcon()
    {
        using var bmp = new RenderTargetBitmap(new PixelSize(64, 64), new Vector(96, 96));
        using (var dc = bmp.CreateDrawingContext()) PaintLogo(dc, new Rect(0, 0, 64, 64));
        var stream = new MemoryStream();
        bmp.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        return new WindowIcon(stream);
    }
}

/// <summary>El ícono de Claupet como logo, del tamaño que se le dé.</summary>
sealed class AppLogo : Control
{
    public override void Render(DrawingContext context) => Ui.PaintLogo(context, new Rect(Bounds.Size));
}
