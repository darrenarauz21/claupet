namespace Claupet;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

/// <summary>Las imágenes (PNG, JPG, GIF, BMP, WebP, ICO) se ven en el editor, centradas y a su tamaño (o achicadas si no caben).</summary>
sealed partial class EditorPane
{
    readonly Border _imageView = new() { IsVisible = false, ClipToBounds = true };
    Bitmap? _bitmap;

    void ShowImage(EditorDoc doc)
    {
        var old = _bitmap;
        _bitmap = null;
        try { _bitmap = new Bitmap(doc.Path!); }
        catch (Exception ex) { ErrorLog.Write(ex); }
        if (_bitmap is { } bitmap)
        {
            doc.Pixels = bitmap.PixelSize;
            var image = new Image
            {
                Source = bitmap,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            // El marco suave deja ver los bordes de una imagen con transparencia sin teñirla.
            _imageView.Child = new Border
            {
                Child = image,
                Margin = new Thickness(32),
                Padding = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Background = _ink.Pill,
                ClipToBounds = true,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        else
        {
            var text = Ui.Text(L.T("No se pudo mostrar «{0}».", doc.Title), 13, _ink.Tertiary);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.VerticalAlignment = VerticalAlignment.Center;
            _imageView.Child = text;
        }
        _imageView.IsVisible = true;
        old?.Dispose();
    }

    static string Bytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => string.Format(CultureInfo.CurrentCulture, "{0:0.#} KB", bytes / 1024.0),
        _ => string.Format(CultureInfo.CurrentCulture, "{0:0.#} MB", bytes / (1024.0 * 1024)),
    };
}
