using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Application = Avalonia.Application;
using Window = Avalonia.Controls.Window;

[assembly: TestFramework("Claupet.Tests.ConAvaloniaListo", "Claupet.Tests")]

namespace Claupet.Tests;

/// <summary>
/// xUnit, con Avalonia ya creado antes de la primera prueba. El hilo de la interfaz es el primero que lo toca: si una prueba
/// sin interfaz se adelantaba (varias publican en él), la aplicación no se podía crear y fallaban todas las que dibujan.
/// </summary>
public sealed class ConAvaloniaListo : Xunit.Sdk.XunitTestFramework
{
    public ConAvaloniaListo(Xunit.Abstractions.IMessageSink messages) : base(messages) => Headless.Run(() => { });
}

/// <summary>
/// Avalonia sin pantalla, para las pruebas que acomodan y dibujan controles: una sola sesión para todas, con Skia (el
/// mismo dibujo que la app, así lo que recibe el mouse sale de lo dibujado, como en la ventana). También una sola
/// aplicación (PerAssembly): al rehacerla en cada prueba quedaba un momento sin dueño del hilo de la interfaz, y si justo
/// lo tocaba una tarea de fondo de la prueba anterior, la siguiente fallaba con «a different thread owns it».
/// </summary>
static class Headless
{
    sealed class App : Application
    {
        public override void Initialize()
        {
            Styles.Add(new FluentTheme());
            // Sin ayudas emergentes solas: aquí se dibujan dentro de la ventana y, cerca del borde, encima de su propio botón.
            // Con el equipo ocupado se abrían entre mover el mouse y apretar, y se llevaban el clic.
            Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.Is<Window>(x)) { Setters = { new Avalonia.Styling.Setter(Avalonia.Controls.ToolTip.ServiceEnabledProperty, false) } });
            // Como en la Console: sin esto, el editor (AvaloniaEdit) no tiene plantilla y su texto no recibe el foco ni las teclas.
            Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://Claupet.Tests/")) { Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml") });
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(Headless), AvaloniaTestIsolationLevel.PerAssembly));

    /// <summary>Corre la prueba en el hilo de Avalonia y espera a que termine (sus fallas salen como en cualquier prueba).</summary>
    public static void Run(Action test) => Session.Value.Dispatch(test, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Acomoda y dibuja la ventana: después de esto, sus tamaños y lo que recibe el mouse son los de la pantalla.</summary>
    public static void Frame(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Espera a que pase algo que depende de un temporizador de la interfaz (RunJobs no los atiende); si no pasa, la prueba falla.
    /// </summary>
    public static void Until(Func<bool> done, double seconds = 10)
    {
        var frame = new DispatcherFrame();
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        poll.Tick += (_, _) => frame.Continue = !done() && DateTime.UtcNow < deadline;
        poll.Start();
        Dispatcher.UIThread.PushFrame(frame);
        poll.Stop();
        Assert.True(done());
    }
}
