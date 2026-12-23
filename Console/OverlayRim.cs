namespace Claupet;

using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;

/// <summary>
/// El borde suave de lo que flota sobre una página viva (solo Windows). La región que recorta la página es de todo o nada
/// por píxel y deja las curvas con dientes. Esta ventana hija, con transparencia por píxel, vuelve a dibujar encima de la
/// página el contorno de la superficie ya suavizado; el hueco empieza un poco más adentro (Inset), donde no se nota.
/// </summary>
sealed class OverlayRim : IDisposable
{
    /// <summary>Cuántos píxeles de la superficie, desde su contorno, dibuja esta ventana en vez de Avalonia.</summary>
    public const int Inset = 2;

    readonly record struct Look(int Width, int Height, double Radius, double Line, Color Fill, Color Border);

    IntPtr _window;
    Look _look;

    /// <param name="parent">La ventana que sostiene la página y lleva la región: lo de adentro del hueco no se dibuja.</param>
    public OverlayRim(IntPtr parent)
    {
        _window = CreateWindowEx(ExLayered | ExTransparent | ExNoActivate, "Static", null, StyleChild | StyleDisabled, 0, 0, 1, 1, parent, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_window == IntPtr.Zero) throw new Win32Exception();
    }

    /// <summary>La pone en ese lugar (píxeles de la página), encima de todo lo de la página.</summary>
    public void Show(PixelRect area, double radius, double line, Color fill, Color border)
    {
        SetWindowPos(_window, IntPtr.Zero, area.X, area.Y, area.Width, area.Height, NoActivate | ShowIt);
        var look = new Look(area.Width, area.Height, radius, line, fill, border);
        if (look == _look) return;
        Draw(look);
        _look = look;
    }

    public void Dispose()
    {
        if (_window != IntPtr.Zero) DestroyWindow(_window);
        _window = IntPtr.Zero;
    }

    /// <summary>
    /// El contorno en BGRA premultiplicado: la orilla se funde con la página, después va la línea del borde y luego el
    /// fondo; más adentro de lo que tapa el hueco, nada.
    /// </summary>
    internal static uint[] Pixels(int width, int height, double radius, double line, Color fill, Color border)
    {
        var pixels = new uint[width * height];
        var (halfW, halfH) = (width / 2.0, height / 2.0);
        // En las curvas, el hueco de Windows se aparta hasta un píxel del ideal: se dibuja un poco más de lo que tapa.
        var depth = Inset + 2;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                // La distancia al contorno: negativa adentro.
                var (qx, qy) = (Math.Abs(x + 0.5 - halfW) - halfW + radius, Math.Abs(y + 0.5 - halfH) - halfH + radius);
                var distance = Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2)) + Math.Min(Math.Max(qx, qy), 0) - radius;
                var cover = Math.Clamp(0.5 - distance, 0, 1);
                if (cover <= 0 || distance < -depth) continue;
                var edge = line > 0 ? Math.Clamp(0.5 + distance + line, 0, 1) : 0;
                uint Part(byte inside, byte outside) => (uint)Math.Round((inside + (outside - inside) * edge) * cover);
                pixels[y * width + x] = (uint)Math.Round(255 * cover) << 24 | Part(fill.R, border.R) << 16 | Part(fill.G, border.G) << 8 | Part(fill.B, border.B);
            }
        }
        return pixels;
    }

    void Draw(Look look)
    {
        var pixels = Pixels(look.Width, look.Height, look.Radius, look.Line, look.Fill, look.Border);
        // Alto negativo: la primera fila es la de arriba.
        var header = new BitmapHeader { Size = Marshal.SizeOf<BitmapHeader>(), Width = look.Width, Height = -look.Height, Planes = 1, Bits = 32 };
        var memory = CreateCompatibleDC(IntPtr.Zero);
        var bitmap = CreateDIBSection(memory, ref header, 0, out var bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero)
        {
            DeleteDC(memory);
            return;
        }
        Marshal.Copy((int[])(object)pixels, 0, bits, pixels.Length);
        var before = SelectObject(memory, bitmap);
        var (size, from) = (new Pair(look.Width, look.Height), default(Pair));
        var blend = new Blend { Alpha = 255, Format = 1 };
        UpdateLayeredWindow(_window, IntPtr.Zero, IntPtr.Zero, ref size, memory, ref from, 0, ref blend, PerPixelAlpha);
        SelectObject(memory, before);
        DeleteObject(bitmap);
        DeleteDC(memory);
    }

    const int ExLayered = 0x80000, ExTransparent = 0x20, ExNoActivate = 0x08000000, StyleChild = 0x40000000, StyleDisabled = 0x08000000;
    const int NoActivate = 0x10, ShowIt = 0x40, PerPixelAlpha = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Pair(int x, int y) { public int X = x, Y = y; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Blend { public byte Operation, Flags, Alpha, Format; }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, XPerMeter, YPerMeter, Used, Important; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowEx(int exStyle, string type, string? name, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);
    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, IntPtr place, ref Pair size, IntPtr source, ref Pair from, int key, ref Blend blend, int flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header, int usage, out IntPtr bits, IntPtr section, int offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);
}
