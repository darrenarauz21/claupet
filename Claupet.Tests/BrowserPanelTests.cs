using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using A = Avalonia.Controls;

namespace Claupet.Tests;

/// <summary>
/// El Navegador como panel con pestañas: empieza con una vacía, «+» y Ctrl+T abren otra, Ctrl+W cierra, Ctrl+Tab pasa a
/// la siguiente, un enlace va a la pestaña que ya tiene ese servidor y la última pestaña no se cierra (queda vacía).
/// Las direcciones son de un puerto donde nada escucha: no se abre ninguna página de verdad.
/// </summary>
public sealed class BrowserPanelTests
{
    const string App = "http://localhost:1/";
    const string Api = "http://localhost:2/docs";

    static (BrowserPanel Panel, A.Window Window) Show()
    {
        var panel = new BrowserPanel(new TerminalProjects(), () => null);
        panel.SetInk(Ink.For(true));
        var window = new A.Window { Width = 1000, Height = 700, Content = panel };
        window.Show();
        Headless.Frame(window);
        return (panel, window);
    }

    static void Key(BrowserPanel panel, Key key, KeyModifiers modifiers = KeyModifiers.Control)
    {
        panel.HandleKey(new Avalonia.Input.KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void EmpiezaConUnaPestanaVaciaYUnEnlaceLaUsa() => Headless.Run(() =>
    {
        var (panel, window) = Show();
        var only = Assert.Single(panel.Tabs);
        Assert.True(only.Blank);
        Assert.Equal(L.T("Pestaña nueva"), only.TabTitle);

        panel.Open(App, null);
        Assert.Same(only, Assert.Single(panel.Tabs));
        Assert.Equal("localhost:1", only.TabTitle);
        window.Close();
    });

    [Fact]
    public void OtroServidorAbreOtraPestanaYElMismoVuelveALaSuya() => Headless.Run(() =>
    {
        var (panel, window) = Show();
        panel.Open(App, null);
        panel.Open(Api, null);
        Assert.Equal(2, panel.Tabs.Count);
        Assert.Equal(1, panel.CurrentIndex);

        panel.Open(App + "otra-ruta", null);
        Assert.Equal(2, panel.Tabs.Count);
        Assert.Equal(0, panel.CurrentIndex);
        // Solo la pestaña elegida se ve; las demás conservan su página ocultas.
        Assert.True(panel.Tabs[0].IsVisible);
        Assert.False(panel.Tabs[1].IsVisible);
        window.Close();
    });

    [Fact]
    public void LosAtajosAbrenCierranYPasanDePestana() => Headless.Run(() =>
    {
        var (panel, window) = Show();
        panel.Open(App, null);
        Key(panel, Avalonia.Input.Key.T);
        Assert.Equal(2, panel.Tabs.Count);
        Assert.Equal(1, panel.CurrentIndex);

        Key(panel, Avalonia.Input.Key.Tab);
        Assert.Equal(0, panel.CurrentIndex);
        Key(panel, Avalonia.Input.Key.Tab, KeyModifiers.Control | KeyModifiers.Shift);
        Assert.Equal(1, panel.CurrentIndex);

        Key(panel, Avalonia.Input.Key.W);
        Assert.Single(panel.Tabs);
        Assert.Equal("localhost:1", panel.Current.TabTitle);
        window.Close();
    });

    [Fact]
    public void LaUltimaPestanaNoSeCierraQuedaVacia() => Headless.Run(() =>
    {
        var (panel, window) = Show();
        panel.Open(App, null);
        var first = panel.Current;
        panel.CloseTab(first);
        var fresh = Assert.Single(panel.Tabs);
        Assert.NotSame(first, fresh);
        Assert.True(fresh.Blank);

        // Vacía y sola, cerrarla no hace nada.
        panel.CloseTab(fresh);
        Assert.Same(fresh, Assert.Single(panel.Tabs));
        window.Close();
    });

    [Fact]
    public void LaTiraMuestraUnaFichaPorPestanaConSuTitulo() => Headless.Run(() =>
    {
        var (panel, window) = Show();
        panel.Open(App, null);
        panel.NewTab(focus: false);
        Dispatcher.UIThread.RunJobs();
        Headless.Frame(window);
        var texts = panel.GetLogicalDescendants().OfType<A.TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("localhost:1", texts);
        Assert.Contains(L.T("Pestaña nueva"), texts);
        if (Environment.GetEnvironmentVariable("CLAUPET_BROWSER_SHOT") is { Length: > 0 } shot)
            window.CaptureRenderedFrame()?.Save(shot, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        window.Close();
    });

    [Fact]
    public void AmpliarCambiaSuBoton() => Headless.Run(() =>
    {
        var (panel, window) = Show();
        string? Tip() => panel.GetLogicalDescendants().OfType<A.Border>()
            .Select(b => A.ToolTip.GetTip(b) as string)
            .FirstOrDefault(t => t == L.T("Ver a todo el ancho") || t == L.T("Volver al lado"));
        Assert.Equal(L.T("Ver a todo el ancho"), Tip());
        panel.Wide = true;
        Assert.Equal(L.T("Volver al lado"), Tip());
        window.Close();
    });
}
