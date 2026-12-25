namespace Claupet;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

/// <summary>Las cuentas del visor: cuánto se ve la imagen y dónde queda al acercar, alejar o moverla.</summary>
static class ZoomMath
{
    public const double Min = 0.05;
    public const double Max = 8;
    public const double Step = 1.25;
    /// <summary>El aire alrededor de la imagen ajustada a la vista.</summary>
    public const double Margin = 24;

    /// <summary>La escala para que la imagen entera quepa en la vista; una imagen chica no se agranda.</summary>
    public static double Fit(Size image, Size view)
    {
        if (image.Width <= 0 || image.Height <= 0) return 1;
        var width = Math.Max(1, view.Width - 2 * Margin);
        var height = Math.Max(1, view.Height - 2 * Margin);
        return Math.Clamp(Math.Min(1, Math.Min(width / image.Width, height / image.Height)), Min, Max);
    }

    /// <summary>La nueva escala y posición al acercar o alejar: el punto bajo el mouse queda donde estaba.</summary>
    public static (double Scale, Point Offset) ZoomAt(double scale, Point offset, Point at, double factor)
    {
        var next = Math.Clamp(scale * factor, Min, Max);
        var ratio = next / scale;
        return (next, new Point(at.X - (at.X - offset.X) * ratio, at.Y - (at.Y - offset.Y) * ratio));
    }

    /// <summary>
    /// Dónde puede quedar la imagen: centrada en el eje en que cabe; en el que no cabe, sin dejar un hueco entre su borde y
    /// el de la vista.
    /// </summary>
    public static Point Clamp(Point offset, Size image, double scale, Size view)
    {
        static double Axis(double at, double size, double room) =>
            size <= room ? (room - size) / 2 : Math.Clamp(at, room - size, 0);
        return new Point(Axis(offset.X, image.Width * scale, view.Width), Axis(offset.Y, image.Height * scale, view.Height));
    }
}

/// <summary>
/// Una imagen a pantalla completa sobre su vista, para mirarla de cerca: entra ajustada; la rueda acerca y aleja hacia el
/// mouse, arrastrar la mueve y el doble clic pasa de ajustada a su tamaño real. Esc, la X o un clic fuera de la imagen la
/// cierran. La imagen es de quien la abre: el visor no la libera.
/// </summary>
sealed class ImageZoomView : Grid
{
    readonly Size _size;
    readonly Canvas _stage = new() { ClipToBounds = true, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll) };
    readonly Image _image;
    readonly TextBlock _percent;
    double _scale = 1;
    Point _offset;
    /// <summary>Sigue ajustada a la vista (al cambiar su tamaño, se vuelve a ajustar) hasta que la persona acerca o mueve.</summary>
    bool _fitted = true;
    Point? _drag;
    Point _dragFrom;
    bool _moved;

    public event Action? Closed;

    public double Scale => _scale;
    public Point Offset => _offset;
    public bool Fitted => _fitted;

    public ImageZoomView(Ink ink, Bitmap bitmap, string? file = null)
    {
        _size = bitmap.Size;
        Focusable = true;
        Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x0E, 0x0E, 0x10));
        _image = new Image { Source = bitmap, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.HighQuality);
        _stage.Children.Add(_image);
        // Debajo de la barra de botones, para que no tape el borde de arriba de la imagen.
        _stage.Margin = new Thickness(0, 58, 0, 0);
        Children.Add(_stage);
        // Un clic en la franja de la barra, fuera de los botones, también cierra.
        PointerPressed += (_, e) => { if (e.Source == this) { Close(); e.Handled = true; } };

        _percent = Ui.Text("100 %", 12.5, ink.Text);
        _percent.VerticalAlignment = VerticalAlignment.Center;
        _percent.TextAlignment = TextAlignment.Center;
        _percent.MinWidth = 52;
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        tools.Children.Add(Ui.IconButton(ink, Icons.Minus, L.T("Alejar") + " · -", () => ZoomCenter(1 / ZoomMath.Step), 30, 14));
        tools.Children.Add(_percent);
        tools.Children.Add(Ui.IconButton(ink, Icons.Plus, L.T("Acercar") + " · +", () => ZoomCenter(ZoomMath.Step), 30, 14));
        tools.Children.Add(Ui.IconButton(ink, Icons.Expand, L.T("Ajustar a la vista") + " · 0", FitToView, 30, 14));
        tools.Children.Add(Ui.Pill("1:1", ink.Pill, ink.Text, ActualSize, height: 26, padding: 10));
        if (file is not null)
            tools.Children.Add(Ui.IconButton(ink, Icons.External, L.T("Abrir con el visor del sistema"), () => Shell.Open(file), 30, 14));
        tools.Children.Add(Ui.IconButton(ink, Icons.Close, L.T("Cerrar") + " · Esc", Close, 30, 14));
        foreach (var child in tools.Children) child.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(new Card(ink, 999)
        {
            Child = tools,
            Padding = new Thickness(6, 4),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 14, 0, 0),
        });

        _stage.SizeChanged += (_, _) => { if (_fitted) FitToView(); else Place(); };
        _stage.PointerWheelChanged += (_, e) =>
        {
            Zoom(Math.Pow(ZoomMath.Step, e.Delta.Y), e.GetPosition(_stage));
            e.Handled = true;
        };
        _stage.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_stage).Properties.IsLeftButtonPressed) return;
            var at = e.GetPosition(_stage);
            if (e.ClickCount == 2)
            {
                if (_fitted) Zoom(1 / _scale, at); else FitToView();
                _drag = null;
            }
            else
            {
                _drag = _dragFrom = at;
                _moved = false;
                e.Pointer.Capture(_stage);
            }
            e.Handled = true;
        };
        _stage.PointerMoved += (_, e) =>
        {
            if (_drag is not { } last) return;
            var at = e.GetPosition(_stage);
            if (!_moved && Math.Abs(at.X - _dragFrom.X) + Math.Abs(at.Y - _dragFrom.Y) < 4) return;
            _moved = true;
            _fitted = false;
            _offset += at - last;
            _drag = at;
            Place();
        };
        _stage.PointerReleased += (_, e) =>
        {
            if (_drag is null) return;
            _drag = null;
            e.Pointer.Capture(null);
            // Un clic (sin arrastrar) fuera de la imagen la cierra, como en un visor de fotos.
            if (!_moved && !OnImage(e.GetPosition(_stage))) Close();
        };
        KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Escape: Close(); break;
                case Key.Add or Key.OemPlus: ZoomCenter(ZoomMath.Step); break;
                case Key.Subtract or Key.OemMinus: ZoomCenter(1 / ZoomMath.Step); break;
                case Key.D0 or Key.NumPad0: FitToView(); break;
                case Key.D1 or Key.NumPad1: ActualSize(); break;
                default: return;
            }
            e.Handled = true;
        };
    }

    Size View => _stage.Bounds.Size;

    bool OnImage(Point at) =>
        new Rect(_offset, new Size(_size.Width * _scale, _size.Height * _scale)).Contains(at);

    public void FitToView()
    {
        if (View.Width <= 0) return;
        _scale = ZoomMath.Fit(_size, View);
        _fitted = true;
        Place();
    }

    public void ActualSize() => Zoom(1 / _scale, new Point(View.Width / 2, View.Height / 2));

    public void ZoomCenter(double factor) => Zoom(factor, new Point(View.Width / 2, View.Height / 2));

    public void Zoom(double factor, Point at)
    {
        (_scale, _offset) = ZoomMath.ZoomAt(_scale, _offset, at, factor);
        _fitted = false;
        Place();
    }

    void Place()
    {
        _offset = ZoomMath.Clamp(_offset, _size, _scale, View);
        _image.Width = _size.Width * _scale;
        _image.Height = _size.Height * _scale;
        Canvas.SetLeft(_image, _offset.X);
        Canvas.SetTop(_image, _offset.Y);
        _percent.Text = string.Format(CultureInfo.CurrentCulture, "{0:0} %", _scale * 100);
    }

    public void Close() => Closed?.Invoke();
}
