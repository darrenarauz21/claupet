using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace Claupet;

/// <summary>
/// Si las animaciones se ven y las que se usan en más de un lugar. Se apagan en Ajustes › Terminal o, en Windows, con
/// «Efectos de animación» del sistema.
/// </summary>
static class Motion
{
    const uint GetClientAreaAnimation = 0x1042;

    public static bool On => TerminalPane.Animate && SystemOn;

    static bool SystemOn => !OperatingSystem.IsWindows() || !SystemParametersInfo(GetClientAreaAnimation, 0, out var on, 0) || on != 0;

    /// <summary>Aparece desde un poco más arriba (dy negativo) o más abajo, después de delay.</summary>
    public static void Enter(Visual view, double dy, double milliseconds, double delay = 0, Easing? easing = null)
    {
        if (!On) return;
        var ease = new SplineEasing(0.2, 0.8, 0.2, 1);
        // Aparte: un resorte se pasa de su sitio, y una opacidad mayor que 1 da la vuelta y borra la vista un instante.
        var fade = Change(Visual.OpacityProperty, 0, 1, ease);
        var move = Change(TranslateTransform.YProperty, dy, 0, easing ?? ease);
        view.AttachedToVisualTree += Start;

        void Start(object? sender, VisualTreeAttachmentEventArgs e)
        {
            view.AttachedToVisualTree -= Start; // una vez: al volver a la sección no se repite
            _ = fade.RunAsync(view);
            _ = move.RunAsync(view);
        }

        Animation Change(AvaloniaProperty property, double from, double to, Easing easing) => new()
        {
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            Delay = TimeSpan.FromMilliseconds(delay),
            Easing = easing,
            FillMode = FillMode.Backward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(property, from) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(property, to) } },
            },
        };
    }

    /// <summary>Corre sin fin mientras la vista está en pantalla, si las animaciones se ven.</summary>
    public static void Loop(Visual view, Animation animation)
    {
        if (On) Repeat(view, animation);
    }

    /// <summary>
    /// Lo mismo sin mirar si las animaciones se ven (lo decide quien la llama): se detiene al salir de la pantalla y vuelve a
    /// empezar al entrar. Una transformación (RotateTransform…) se anima en el RenderTransform que la vista ya tiene.
    /// </summary>
    public static void Repeat(Visual view, Animation animation)
    {
        animation.IterationCount = IterationCount.Infinite;
        CancellationTokenSource? stop = null;
        void Start()
        {
            stop?.Cancel();
            stop = new CancellationTokenSource();
            _ = animation.RunAsync(view, stop.Token);
        }
        if (view.IsAttachedToVisualTree()) Start();
        view.AttachedToVisualTree += (_, _) => Start();
        view.DetachedFromVisualTree += (_, _) => stop?.Cancel();
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint update);
}
