using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Bitmap = Avalonia.Media.Imaging.Bitmap;
using Control = Avalonia.Controls.Control;
using Image = Avalonia.Controls.Image;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;
using Point = Avalonia.Point;
using Size = Avalonia.Size;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Las imágenes de Canvas se amplían: un clic las abre en un visor sobre el panel, que entra ajustado a la vista, acerca
/// con la rueda hacia el mouse y se cierra con Esc. Antes solo se veían achicadas (alto máximo 520) y no había cómo
/// mirarlas de cerca.
/// </summary>
public sealed class CanvasImagenZoomTests
{
    [Fact]
    public void AjustadaCabeEnteraYUnaImagenChicaNoSeAgranda()
    {
        var view = new Size(1000, 800);
        var tall = ZoomMath.Fit(new Size(400, 3000), view);
        Assert.Equal((800 - 2 * ZoomMath.Margin) / 3000, tall, 6);
        Assert.Equal(1, ZoomMath.Fit(new Size(200, 100), view));
    }

    [Fact]
    public void AlAcercarElPuntoBajoElMouseNoSeMueve()
    {
        var at = new Point(300, 200);
        var (scale, offset) = ZoomMath.ZoomAt(0.5, new Point(100, 50), at, 2);
        Assert.Equal(1, scale);
        // El pixel de la imagen bajo el mouse: (at - offset) / escala, antes y después.
        Assert.Equal((at.X - 100) / 0.5, (at.X - offset.X) / scale, 6);
        Assert.Equal((at.Y - 50) / 0.5, (at.Y - offset.Y) / scale, 6);
        Assert.Equal(ZoomMath.Max, ZoomMath.ZoomAt(7, default, at, 10).Scale);
        Assert.Equal(ZoomMath.Min, ZoomMath.ZoomAt(0.06, default, at, 0.1).Scale);
    }

    [Fact]
    public void LaImagenQueCabeQuedaCentradaYLaGrandeNoDejaHueco()
    {
        var view = new Size(1000, 800);
        Assert.Equal(new Point(400, 300), ZoomMath.Clamp(new Point(-50, 900), new Size(200, 200), 1, view));
        // Más grande que la vista: ni hueco a la izquierda (x ≤ 0) ni a la derecha (x ≥ 1000 - 2000).
        Assert.Equal(0, ZoomMath.Clamp(new Point(300, 0), new Size(2000, 2000), 1, view).X);
        Assert.Equal(-1000, ZoomMath.Clamp(new Point(-5000, 0), new Size(2000, 2000), 1, view).X);
    }

    [Fact]
    public void UnClicAbreElVisorLaRuedaAcercaYEscLoCierra() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var png = Path.Combine(dir.Path, "maqueta.png");
        using (var bitmap = new WriteableBitmap(new PixelSize(300, 1800), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul))
        {
            // Franjas de colores, para que la captura muestre algo.
            using (var buffer = bitmap.Lock())
            {
                var pixels = new int[300 * 1800];
                for (var y = 0; y < 1800; y++)
                    for (var x = 0; x < 300; x++)
                        pixels[y * 300 + x] = (y / 150 % 3) switch { 0 => unchecked((int)0xFFD97757), 1 => unchecked((int)0xFFF4E3D3), _ => unchecked((int)0xFF3B82F6) };
                System.Runtime.InteropServices.Marshal.Copy(pixels, 0, buffer.Address, pixels.Length);
            }
            bitmap.Save(png);
        }
        var store = new CanvasStore(dir.Path);
        store.Create("Maquetas", "Claude Code", [new CanvasOp("insert", Kind: "image", Content: png)]);
        var terminal = new TerminalPane();
        terminal.SetInk(Ink.For(true));
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), store);
        pane.SetInk(Ink.For(true));
        var window = new Window { Width = 1200, Height = 900, Content = pane };
        window.Show();
        Settle(window);
        try
        {
            var thumb = window.GetVisualDescendants().OfType<Image>().Single(i => i.Source is Bitmap && i.FindAncestorOfType<ImageZoomView>() is null);
            Assert.True(thumb.Bounds.Height <= 520, "en el documento sigue con su alto máximo");
            Assert.False(pane.ZoomOpen);

            Click(window, thumb);
            Assert.True(pane.ZoomOpen);
            var zoom = window.GetVisualDescendants().OfType<ImageZoomView>().Single();
            Assert.True(zoom.Fitted);
            Assert.True(zoom.Scale < 1, $"una imagen de 1800 de alto entra achicada en 900 (escala {zoom.Scale})");
            Assert.Equal(pane.Bounds.Size, zoom.Bounds.Size);
            if (Environment.GetEnvironmentVariable("CLAUPET_ZOOM_SHOT") is { Length: > 0 } shot)
                window.CaptureRenderedFrame()?.Save(shot, PngBitmapEncoderOptions.Default);

            var fitted = zoom.Scale;
            var center = zoom.TranslatePoint(new Point(zoom.Bounds.Width / 2, zoom.Bounds.Height / 2), window)!.Value;
            window.MouseMove(center);
            window.MouseWheel(center, new Vector(0, 2));
            Settle(window);
            Assert.True(zoom.Scale > fitted, "la rueda acerca");
            Assert.False(zoom.Fitted);

            zoom.ActualSize();
            Assert.Equal(1, zoom.Scale, 6);

            zoom.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Settle(window);
            Assert.False(pane.ZoomOpen);
            Assert.DoesNotContain(window.GetVisualDescendants(), v => v is ImageZoomView);
        }
        finally { window.Close(); }
    });

    static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        Headless.Frame(window);
        Dispatcher.UIThread.RunJobs();
    }

    static void Click(Window window, Control control)
    {
        Settle(window);
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(point, MouseButton.Left);
        Settle(window);
    }
}
