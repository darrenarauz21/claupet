using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using A = Avalonia.Controls;
using Point = Avalonia.Point;

namespace Claupet.Tests;

/// <summary>
/// Dónde va el Navegador de la Console: sus medidas al lado y abajo (en ventanas angostas y bajas), lo que se recuerda (la
/// posición, el alto y la ventana aparte) y dónde vuelve a abrir esa ventana si su monitor ya no está. También el selector
/// de su panel y el panel de la Terminal, que sale después del Navegador y vuelve sin rehacer la sesión. La ventana aparte
/// de verdad (y que la página siga viva al pasar a ella) necesita una ventana real: eso no se prueba aquí.
/// </summary>
public sealed class BrowserLayoutTests
{
    // ── Las medidas ─────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(360, 800, 360)]
    [InlineData(1000, 800, 620)] // a la sección le quedan sus 180
    [InlineData(100, 800, 200)] // el mínimo del Navegador abajo
    [InlineData(360, 300, 150)] // baja: mitad y mitad
    [InlineData(360, 0, 360)] // todavía sin acomodar
    [InlineData(5000, 0, 1600)]
    public void AbajoNingunoQuedaSinAlto(double wanted, double available, double expected) =>
        Assert.Equal(expected, BrowserLayout.BelowHeight(wanted, available));

    [Theory]
    [InlineData(520, 1400, 300, 520)] // [Terminal] [Navegador 520] [panel 300]
    [InlineData(520, 1000, 300, 370)] // a la Terminal le quedan sus 320
    [InlineData(520, 700, 300, 195)] // angosta: la Terminal y el Navegador, mitad y mitad
    public void ConElPanelDeLaTerminalAfueraLaTerminalConservaSuAncho(double wanted, double work, double side, double expected) =>
        Assert.Equal(expected, BrowserLayout.BesideWidth(wanted, work - 10 - side));

    // ── Lo que se recuerda ──────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("beside", "Beside", "Beside")]
    [InlineData("below", "Below", "Below")]
    [InlineData("window", "Window", "Beside")] // «Volver al panel» nunca va a la ventana
    [InlineData("arriba", "Beside", "Beside")]
    [InlineData(null, "Beside", "Beside")]
    public void LaPosicionGuardadaSeLeeYVuelveDentroDeLaConsole(string? saved, string place, string docked)
    {
        Assert.Equal(Enum.Parse<BrowserPlace>(place), BrowserLayout.Parse(saved));
        Assert.Equal(Enum.Parse<BrowserPlace>(docked), BrowserLayout.Docked(saved));
        Assert.Equal(BrowserLayout.Parse(saved), BrowserLayout.Parse(BrowserLayout.Name(BrowserLayout.Parse(saved))));
    }

    [Fact]
    public void SeRecuerdanLaPosicionElAltoYLaVentanaAparte()
    {
        var settings = new TerminalProjects
        {
            BrowserAt = "window",
            BrowserDock = "below",
            BrowserWidth = 640,
            BrowserHeight = 420,
            BrowserWindow = new BrowserWindowBounds { X = 2100, Y = 80, Width = 1400, Height = 900, Maximized = true },
        };
        var read = TerminalProjects.Read(JsonSerializer.Serialize(settings))!;
        Assert.Equal(BrowserPlace.Window, BrowserLayout.Parse(read.BrowserAt));
        Assert.Equal(BrowserPlace.Below, BrowserLayout.Docked(read.BrowserDock));
        Assert.Equal(640, read.BrowserWidth);
        Assert.Equal(420, read.BrowserHeight);
        var window = Assert.IsType<BrowserWindowBounds>(read.BrowserWindow);
        Assert.Equal((2100, 80, 1400, 900, true), (window.X, window.Y, window.Width, window.Height, window.Maximized));
    }

    [Fact]
    public void LoGuardadoFueraDeRangoSeCorrige()
    {
        var read = TerminalProjects.Read("""{"BrowserAt":"arriba","BrowserDock":"window","BrowserHeight":20,"BrowserWindow":{"X":0,"Y":0,"Width":10,"Height":10}}""")!;
        Assert.Equal("beside", read.BrowserAt);
        Assert.Equal("beside", read.BrowserDock);
        Assert.Equal(TerminalProjects.BrowserMinHeight, read.BrowserHeight);
        Assert.Null(read.BrowserWindow);
        // Un archivo de antes, sin nada de esto: al lado, con su alto de siempre y sin ventana aparte.
        var old = TerminalProjects.Read("""{"Folders":["C:\\app"],"BrowserWidth":600}""")!;
        Assert.Equal("beside", old.BrowserAt);
        Assert.Equal("beside", old.BrowserDock);
        Assert.Equal(360, old.BrowserHeight);
        Assert.Equal(600, old.BrowserWidth);
        Assert.Null(old.BrowserWindow);
    }

    // ── Dónde abre la ventana aparte ───────────────────────────────────────────────────────

    /// <summary>Dos monitores: el principal (sin la barra de tareas) y otro a su derecha.</summary>
    static readonly PixelRect Main = new(0, 0, 1920, 1040), Right = new(1920, 0, 2560, 1400);

    [Fact]
    public void LaVentanaAparteVuelveDondeQuedo()
    {
        var saved = new PixelRect(2200, 100, 1400, 900);
        Assert.Equal(saved, BrowserLayout.OnScreen(saved, [Main, Right]));
        Assert.Equal(saved, BrowserLayout.OnScreen(saved, [Right, Main]));
        // Un poco fuera de la pantalla, pero se puede tomar por arriba: queda donde la dejó.
        var edge = new PixelRect(1700, 300, 1000, 700);
        Assert.Equal(edge, BrowserLayout.OnScreen(edge, [Main]));
    }

    [Fact]
    public void SiSuMonitorYaNoEstaVuelveAUnoQueSeVe()
    {
        var saved = new PixelRect(2200, 100, 1400, 900);
        // Se desconectó el de la derecha: centrada en el que queda, del mismo tamaño.
        Assert.Equal(new PixelRect(260, 70, 1400, 900), BrowserLayout.OnScreen(saved, [Main]));
        // Más grande que la pantalla que queda: se achica para caber.
        Assert.Equal(Main, BrowserLayout.OnScreen(new PixelRect(2000, 0, 2500, 1400), [Main]));
        // Su franja de arriba quedó por encima de la pantalla (no se podría tomar para moverla): también vuelve.
        Assert.Equal(new PixelRect(560, 270, 800, 500), BrowserLayout.OnScreen(new PixelRect(100, -600, 800, 500), [Main]));
        // Sin pantallas (no se sabe cuáles hay): como quedó.
        Assert.Equal(saved, BrowserLayout.OnScreen(saved, []));
    }

    // ── El selector del panel ──────────────────────────────────────────────────────────────

    [Fact]
    public void ElSelectorPideLaPosicionYEnLaVentanaAparteSoloVuelve() => Headless.Run(() =>
    {
        var panel = new BrowserPanel(new TerminalProjects(), () => null);
        panel.SetInk(Ink.For(true));
        var window = new A.Window { Width = 1000, Height = 700, Content = panel };
        window.Show();
        Headless.Frame(window);
        var asked = new List<BrowserPlace>();
        var docked = 0;
        panel.PlaceRequested += asked.Add;
        panel.DockRequested += () => docked++;
        IEnumerable<A.Border> Buttons(string tip) => panel.GetVisualDescendants().OfType<A.Border>().Where(b => A.ToolTip.GetTip(b) as string == tip);
        void Click(string tip)
        {
            var button = Buttons(tip).Single();
            var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Headless.Frame(window);
        }

        // Al lado (la de ahora): tocarla no pide nada; las otras dos, sí.
        Click(L.T("Al lado"));
        Click(L.T("Abajo"));
        Click(L.T("En una ventana aparte"));
        Assert.Equal([BrowserPlace.Below, BrowserPlace.Window], asked);

        // Abajo, ampliar es a todo el alto.
        panel.Place = BrowserPlace.Below;
        Headless.Frame(window);
        Assert.Single(Buttons(L.T("Ver a todo el alto")));
        Assert.Empty(Buttons(L.T("Ver a todo el ancho")));

        // En la ventana aparte: solo «Volver al panel» (la ventana se agranda y se cierra con sus propios botones).
        panel.Place = BrowserPlace.Window;
        Headless.Frame(window);
        Assert.Empty(Buttons(L.T("Abajo")));
        Assert.Empty(Buttons(L.T("Ver a todo el alto")));
        Assert.Empty(Buttons(L.T("Cerrar el Navegador") + " · Ctrl+Mayús+B"));
        Click(L.T("Volver al panel"));
        Assert.Equal(1, docked);
        window.Close();
    });

    // ── El panel de la Terminal, después del Navegador ─────────────────────────────────────

    [Fact]
    public void ElPanelDeLaTerminalSaleYVuelveSinRehacerLaSesion() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane();
        pane.ProjectSettings.PanelOpen = true;
        var window = new A.Window { Width = 1400, Height = 900, Content = pane };
        window.Show();
        pane.Add(new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta-de-prueba"));
        Headless.Frame(window);
        try
        {
            ISidePanelSection section = pane;
            Assert.Null(section.OutsideSide);
            var inside = pane.Children.Single(c => A.Grid.GetColumn(c) == 1);
            var changed = 0;
            section.SideChanged += () => changed++;

            // Afuera: el mismo panel, que ya no está en la sesión (la Console lo pone después del Navegador).
            section.SideOutside = true;
            Assert.Same(inside, section.OutsideSide);
            Assert.DoesNotContain(inside, pane.Children);
            Assert.Equal(1, changed);
            var card = new A.Border { Child = section.OutsideSide };

            // Adentro otra vez: sale de la tarjeta y vuelve a su columna, sin rehacer la sesión.
            section.SideOutside = false;
            Assert.Null(card.Child);
            Assert.Contains(inside, pane.Children);
            Assert.Equal(1, A.Grid.GetColumn(inside));
            Assert.Null(section.OutsideSide);
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });
}
