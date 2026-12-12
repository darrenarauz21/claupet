using System.Net;
using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Web.WebView2.Core;
using A = Avalonia.Controls;
using Point = Avalonia.Point;

namespace Claupet.Tests;

/// <summary>
/// El Navegador de la Console, sin su vista web (esa necesita la ventana de verdad): qué abre lo que se escribe en la
/// barra, qué direcciones son locales, dónde se abre un enlace de la Terminal, qué recuerda cada proyecto y sus estados.
/// </summary>
public sealed class BrowserTests
{
    [Theory]
    [InlineData("localhost:5173", "http://localhost:5173/")]
    [InlineData("  localhost:5173/login?x=1 ", "http://localhost:5173/login?x=1")]
    [InlineData("127.0.0.1:3000/api", "http://127.0.0.1:3000/api")]
    [InlineData("[::1]:8080", "http://[::1]:8080/")]
    [InlineData("0.0.0.0:8000", "http://0.0.0.0:8000/")]
    [InlineData("localhost", "http://localhost/")]
    [InlineData("app.localhost:3000", "http://app.localhost:3000/")]
    [InlineData("192.168.1.20:5173", "http://192.168.1.20:5173/")]
    [InlineData("miservidor:8080", "http://miservidor:8080/")]
    [InlineData("ejemplo.com/docs", "https://ejemplo.com/docs")]
    [InlineData("https://claupet.dev/docs", "https://claupet.dev/docs")]
    [InlineData("http://localhost:5173/", "http://localhost:5173/")]
    [InlineData(@"C:\sitio\index.html", "file:///C:/sitio/index.html")]
    [InlineData("file:///C:/sitio/index.html", "file:///C:/sitio/index.html")]
    public void LoQueSeEscribeEnLaBarraAbreUnaDireccion(string text, string expected)
    {
        var input = BrowserAddress.Parse(text);
        Assert.Equal(AddressProblem.None, input.Problem);
        Assert.Equal(expected, input.Address!.AbsoluteUri);
    }

    [Theory]
    [InlineData("", "Empty")]
    [InlineData("   ", "Empty")]
    [InlineData(null, "Empty")]
    [InlineData("hola", "NotAnAddress")]
    [InlineData("como abrir vite", "NotAnAddress")]
    [InlineData("123", "NotAnAddress")]
    [InlineData("usuario@equipo:22", "NotAnAddress")]
    [InlineData("localhost:abc", "Scheme")]
    [InlineData("javascript:alert(1)", "Scheme")]
    [InlineData("mailto:alguien@ejemplo.com", "Scheme")]
    [InlineData("ftp://ejemplo.com", "Scheme")]
    public void LoQueNoEsUnaDireccionNoSeManda(string? text, string problem)
    {
        var input = BrowserAddress.Parse(text);
        Assert.Null(input.Address);
        Assert.Equal(Enum.Parse<AddressProblem>(problem), input.Problem);
    }

    [Theory]
    [InlineData("http://localhost:5173", true)]
    [InlineData("http://127.0.0.1:3000/api", true)]
    [InlineData("http://127.4.5.6", true)]
    [InlineData("http://[::1]:8080/", true)]
    [InlineData("http://0.0.0.0:8000", true)]
    [InlineData("https://app.localhost", true)]
    [InlineData("https://claupet.dev/docs", false)]
    [InlineData("http://192.168.1.20:5173", false)]
    [InlineData("http://localhost.ejemplo.com", false)]
    [InlineData("file:///C:/sitio/index.html", false)]
    [InlineData("ftp://localhost/", false)]
    [InlineData("no es una dirección", false)]
    [InlineData(null, false)]
    public void LasDireccionesDeEsteEquipoSonLocales(string? url, bool local) => Assert.Equal(local, BrowserAddress.IsLocal(url));

    [Theory]
    [InlineData("http://0.0.0.0:8000/admin", "http://localhost:8000/admin")]
    [InlineData("http://[::]:3000/", "http://localhost:3000/")]
    [InlineData("http://127.0.0.1:3000/", "http://127.0.0.1:3000/")]
    [InlineData("https://claupet.dev/", "https://claupet.dev/")]
    public void TodasLasInterfacesSeAbrenComoLocalhost(string url, string expected) =>
        Assert.Equal(expected, BrowserAddress.ForLoading(new Uri(url)).AbsoluteUri);

    [Theory]
    [InlineData("http://localhost:5173/", "localhost:5173")]
    [InlineData("http://localhost:5173/login?x=1", "localhost:5173/login?x=1")]
    [InlineData("https://claupet.dev/docs", "claupet.dev/docs")]
    [InlineData("https://ejemplo.com/una%20ruta", "ejemplo.com/una ruta")]
    [InlineData("http://[::1]:8080/", "[::1]:8080")]
    public void LaDireccionCortaNoLlevaEsquemaNiBarraFinal(string url, string expected) =>
        Assert.Equal(expected, BrowserAddress.Short(new Uri(url)));

    [Fact]
    public void LoQueDevuelveUnScriptSeLeeEnCadaMotor()
    {
        // WebKit: el texto; WebView2: el JSON del texto; a veces, otra vez.
        Assert.Equal(["http://localhost:5173/", "Mi app"], BrowserAddress.ScriptValues("""["http://localhost:5173/","Mi app"]"""));
        Assert.Equal(["http://localhost:5173/", "Mi app"], BrowserAddress.ScriptValues("""  "[\"http://localhost:5173/\",\"Mi app\"]" """));
        Assert.Equal(["a", "b"], BrowserAddress.ScriptValues("\"\\\"[\\\\\\\"a\\\\\\\",\\\\\\\"b\\\\\\\"]\\\"\""));
        Assert.Null(BrowserAddress.ScriptValues("null"));
        Assert.Null(BrowserAddress.ScriptValues("no es json"));
        Assert.Null(BrowserAddress.ScriptValues(null));
    }

    [Fact]
    public void LaRazonDiceLaDireccion()
    {
        Assert.Contains("localhost:5173", BrowserAddress.Describe(BrowserFailure.NoServer, new Uri("http://localhost:5173/")), StringComparison.Ordinal);
        Assert.Contains("claupet.dev", BrowserAddress.Describe(BrowserFailure.NotFound, new Uri("https://claupet.dev/docs")), StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(BrowserAddress.Describe(BrowserFailure.Other, null)));
    }

    /// <summary>El error decía la dirección entera, con su token («127.0.0.1:60360/abrir?t=…»): ahora solo el servidor.</summary>
    [Theory]
    [InlineData("http://127.0.0.1:60360/abrir?t=secreto", "127.0.0.1:60360", "secreto")]
    [InlineData("http://localhost:5173/login?token=abc#perfil", "localhost:5173", "login")]
    [InlineData("https://claupet.dev/docs?x=1", "claupet.dev", "docs")]
    [InlineData("http://[::1]:8080/api#a", "[::1]:8080", "api")]
    [InlineData("http://usuario:clave@localhost:3000/", "localhost:3000", "clave")]
    public void ElErrorDiceSoloElServidorSinRutaNiConsulta(string url, string server, string hidden)
    {
        Assert.Equal(server, BrowserAddress.Server(new Uri(url)));
        var text = BrowserAddress.Describe(BrowserFailure.NoServer, new Uri(url));
        Assert.Equal(L.T("Nada responde en {0}. ¿Está corriendo el servidor?", server), text);
        Assert.DoesNotContain(hidden, text, StringComparison.Ordinal);
        foreach (var failure in new[] { BrowserFailure.CannotConnect, BrowserFailure.NotFound, BrowserFailure.Timeout, BrowserFailure.Certificate })
            Assert.DoesNotContain(hidden, BrowserAddress.Describe(failure, new Uri(url)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SeSabeSiAlgoEscuchaEnUnPuertoLocal()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            // localhost va a 127.0.0.1 y ::1 a la vez; 0.0.0.0, a 127.0.0.1.
            foreach (var host in new[] { "127.0.0.1", "localhost", "app.localhost", "0.0.0.0" })
                Assert.True(await BrowserAddress.ListensAsync(new Uri($"http://{host}:{port}/"), TimeSpan.FromSeconds(10)), host);
        }
        finally { listener.Stop(); }
        // Ya nadie escucha ahí: la conexión se rechaza.
        Assert.False(await BrowserAddress.ListensAsync(new Uri($"http://127.0.0.1:{port}/"), TimeSpan.FromSeconds(10)));
        Assert.False(await BrowserAddress.ListensAsync(new Uri($"http://localhost:{port}/"), TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData("https://claupet.dev/")]
    [InlineData("http://192.168.1.20:5173/")]
    [InlineData("http://localhost.ejemplo.com:3000/")]
    [InlineData("file:///C:/sitio/index.html")]
    public async Task LoQueNoEsDeEsteEquipoNoSePrueba(string url) =>
        Assert.Null(await BrowserAddress.ListensAsync(new Uri(url), TimeSpan.FromSeconds(10)));

    [Fact]
    public void LasDireccionesDeEsteEquipoNoPasanPorElDns()
    {
        Assert.Equal([IPAddress.Loopback, IPAddress.IPv6Loopback], BrowserAddress.LoopbackOf("localhost"));
        Assert.Equal([IPAddress.Loopback, IPAddress.IPv6Loopback], BrowserAddress.LoopbackOf("App.Localhost"));
        Assert.Equal([IPAddress.Parse("127.4.5.6")], BrowserAddress.LoopbackOf("127.4.5.6"));
        Assert.Equal([IPAddress.IPv6Loopback], BrowserAddress.LoopbackOf("[::1]"));
        Assert.Equal([IPAddress.Loopback], BrowserAddress.LoopbackOf("0.0.0.0"));
        Assert.Equal([IPAddress.IPv6Loopback], BrowserAddress.LoopbackOf("::"));
        // Un nombre cualquiera (lo resolvería el DNS) o la IP de otro equipo: nada.
        Assert.Empty(BrowserAddress.LoopbackOf("claupet.dev"));
        Assert.Empty(BrowserAddress.LoopbackOf("localhost.ejemplo.com"));
        Assert.Empty(BrowserAddress.LoopbackOf("192.168.1.20"));
        Assert.Empty(BrowserAddress.LoopbackOf(null));
    }

    [Theory]
    [InlineData("http://localhost:5173/login?token=abc#perfil", "http://localhost:5173/login")]
    [InlineData("http://127.0.0.1:3000/", "http://127.0.0.1:3000/")]
    [InlineData("http://admin:secreto@localhost:8080/panel", "http://localhost:8080/panel")] // sin usuario ni clave
    [InlineData("http://admin@127.0.0.1:3000/", "http://127.0.0.1:3000/")]
    [InlineData("file:///C:/sitio/index.html?x=1", "file:///C:/sitio/index.html")]
    [InlineData("https://claupet.dev/docs", null)] // no es de este equipo
    [InlineData("http://192.168.1.20:5173/", null)]
    [InlineData("file://servidor/carpeta/index.html", null)] // un archivo de otro equipo
    public void SeRecuerdaSoloLoDeEsteEquipoYSinConsulta(string url, string? expected) =>
        Assert.Equal(expected, BrowserAddress.ToRemember(new Uri(url)));

    [Theory]
    // Lo que pidió la persona se abre, también si es de otro equipo.
    [InlineData("file:///C:/sitio/index.html", "file:///C:/sitio/index.html", null, true)]
    [InlineData("file://servidor/carpeta/a.html", "file://servidor/carpeta/a.html", "http://localhost:5173/", true)]
    // Desde un archivo de este equipo, a otro archivo de este equipo, sí.
    [InlineData("file:///C:/sitio/otra.html", null, "file:///C:/sitio/index.html", true)]
    // Una página web no abre archivos del equipo (window.open, una redirección).
    [InlineData("file:///C:/sitio/index.html", null, "http://localhost:5173/", false)]
    [InlineData("file:///C:/sitio/index.html", null, null, false)]
    // Uno de otro equipo, solo si lo pidió la persona, aunque la página de ahora sea un archivo.
    [InlineData("file://servidor/carpeta/a.html", null, "file:///C:/sitio/index.html", false)]
    [InlineData("file://servidor/carpeta/a.html", "file:///C:/sitio/index.html", "file:///C:/sitio/index.html", false)]
    // Desde un archivo de otro equipo, tampoco a uno de este.
    [InlineData("file:///C:/sitio/index.html", null, "file://servidor/carpeta/a.html", false)]
    public void UnArchivoSeAbreSoloSiLoPidioLaPersonaOSiYaSeVeUnoDeEsteEquipo(string file, string? asked, string? current, bool expected) =>
        Assert.Equal(expected, BrowserAddress.MayOpenFile(new Uri(file), asked is null ? null : new Uri(asked), current is null ? null : new Uri(current)));

    [Theory]
    [InlineData(520, 1200, 520)]
    [InlineData(1000, 1200, 880)] // a la Terminal le quedan sus 320
    [InlineData(100, 1200, 320)] // el mínimo del Navegador
    [InlineData(520, 700, 380)]
    [InlineData(520, 450, 225)] // angosta: mitad y mitad
    [InlineData(520, 200, 100)]
    public void AlLadoDeLaTerminalNingunoQuedaSinAncho(double wanted, double available, double expected) =>
        Assert.Equal(expected, BrowserLayout.BesideWidth(wanted, available));

    // ── Los enlaces de la Terminal ──────────────────────────────────────────────────────────

    static IReadOnlyList<TextLink> Links(string text) => TextLinks.Find(text, null, _ => false, _ => false);

    [Theory]
    [InlineData("  ➜  Local:   http://localhost:5173/", "http://localhost:5173/", "http://localhost:5173/")]
    [InlineData("Server listening on localhost:3000", "localhost:3000", "http://localhost:3000")]
    [InlineData("Abra 127.0.0.1:8000/admin.", "127.0.0.1:8000/admin", "http://127.0.0.1:8000/admin")]
    [InlineData("Escucha en [::1]:8080 y nada más", "[::1]:8080", "http://[::1]:8080")]
    [InlineData("Vea http://[::1]:8080/docs ahora", "http://[::1]:8080/docs", "http://[::1]:8080/docs")]
    [InlineData("Uvicorn running on 0.0.0.0:8000 (Press CTRL+C)", "0.0.0.0:8000", "http://0.0.0.0:8000")]
    public void LasDireccionesLocalesDeLaSalidaSonEnlaces(string text, string shown, string target)
    {
        var link = Assert.Single(Links(text));
        Assert.Equal(LinkKind.Url, link.Kind);
        Assert.Equal(shown, text.Substring(link.Start, link.Length));
        Assert.Equal(target, link.Target);
    }

    [Theory]
    [InlineData("Corre en localhost, sin puerto")]
    [InlineData("git@localhost:22 es ssh")]
    [InlineData("localhost:5173123 no es un puerto")]
    [InlineData("v1.2.3 y 10.0.0.1:80")]
    public void SinPuertoOPegadaAOtraCosaNoEsEnlace(string text) => Assert.Empty(Links(text));

    [Fact]
    public void UnEnlaceLocalDeLaTerminalVaAlNavegadorYLosDemasAlDelSistema() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane();
        var window = new A.Window { Width = 1400, Height = 900, Content = pane };
        window.Show();
        pane.Add(new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta-de-prueba"));
        Headless.Frame(window);
        var system = new List<string>();
        var claupet = new List<string>();
        var before = TerminalPane.OpenUrl;
        TerminalPane.OpenUrl = system.Add;
        try
        {
            const string text = "Vite en localhost:5173 y la guía en https://claupet.dev/docs";
            var page = pane.ReplyView(text, dir.Path);
            var block = page.Children.OfType<A.SelectableTextBlock>().First();
            page.Children.Remove(block);
            var runs = block.Inlines!.OfType<Run>().ToList();
            Assert.Equal(text, string.Concat(runs.Select(r => r.Text)));
            Assert.Equal(["localhost:5173", "https://claupet.dev/docs"], runs.Where(r => r.TextDecorations == TextDecorations.Underline).Select(r => r.Text));
            var host = new A.Window { Width = 800, Height = 200, Content = block };
            host.Show();
            Headless.Frame(host);
            void Click(string what)
            {
                var at = block.TextLayout.HitTestTextPosition(text.IndexOf(what, StringComparison.Ordinal) + 2).Center;
                var point = block.TranslatePoint(at, host)!.Value;
                host.MouseDown(point, MouseButton.Left);
                host.MouseUp(point, MouseButton.Left);
                Headless.Frame(host);
            }

            // Sin el Navegador (la Terminal sola, como en las pruebas de antes): todo al del sistema. Los clics van
            // alternando de enlace: dos seguidos en el mismo lugar serían un doble clic (que sombrea la palabra).
            // Antes, un clic lejos de los enlaces: si la prueba anterior hizo clic en el mismo punto, el primero sería doble.
            host.MouseDown(new Point(790, 190), MouseButton.Left);
            host.MouseUp(new Point(790, 190), MouseButton.Left);
            Click("localhost:5173");
            Click("https://claupet.dev/docs");
            Assert.Equal(["http://localhost:5173", "https://claupet.dev/docs"], system);

            pane.OpenLocal = claupet.Add;
            Click("localhost:5173");
            Click("https://claupet.dev/docs");
            Assert.Equal(["http://localhost:5173"], claupet);
            Assert.Equal(["http://localhost:5173", "https://claupet.dev/docs", "https://claupet.dev/docs"], system);
            host.Close();
        }
        finally
        {
            TerminalPane.OpenUrl = before;
            pane.CloseAll();
            window.Close();
        }
    });

    // ── Lo que recuerda cada proyecto ───────────────────────────────────────────────────────

    [Fact]
    public void CadaProyectoRecuerdaSuUltimaPagina()
    {
        var settings = new TerminalProjects();
        Assert.Null(settings.PageOf(@"C:\app"));
        Assert.True(settings.RememberPage(@"C:\app", "http://localhost:5173/"));
        Assert.True(settings.RememberPage(@"C:\api", "http://localhost:8000/docs"));
        Assert.False(settings.RememberPage(@"c:\API\", "http://localhost:8000/docs")); // la misma: nada que guardar
        Assert.True(settings.RememberPage(@"C:\app", "http://localhost:5173/login"));

        Assert.Equal("http://localhost:5173/login", settings.PageOf(@"c:\app"));
        Assert.Equal("http://localhost:8000/docs", settings.PageOf(@"C:\api"));
        Assert.Equal([@"C:\app", @"C:\api"], settings.Pages.Select(p => p.Folder)); // la más reciente primero
        // Sin proyecto, la última que se abrió sin él.
        Assert.Null(settings.PageOf(null));
        Assert.True(settings.RememberPage(null, "https://claupet.dev/"));
        Assert.Equal("https://claupet.dev/", settings.PageOf(null));
        Assert.False(settings.RememberPage(@"C:\app", " "));
    }

    [Fact]
    public void LosProyectosMasViejosSeOlvidan()
    {
        var settings = new TerminalProjects();
        for (var i = 0; i < 60; i++) settings.RememberPage($@"C:\p{i}", $"http://localhost:{3000 + i}/");
        Assert.Equal(40, settings.Pages.Count);
        Assert.Equal("http://localhost:3059/", settings.PageOf(@"C:\p59"));
        Assert.Null(settings.PageOf(@"C:\p0"));
    }

    // ── WebView2: qué falla es un error para mostrar ───────────────────────────────────────

    [Theory]
    [InlineData(CoreWebView2WebErrorStatus.CannotConnect, 0, true, "NoServer")]
    [InlineData(CoreWebView2WebErrorStatus.ConnectionReset, 0, false, "CannotConnect")]
    [InlineData(CoreWebView2WebErrorStatus.HostNameNotResolved, 0, false, "NotFound")]
    [InlineData(CoreWebView2WebErrorStatus.Timeout, 0, false, "Timeout")]
    [InlineData(CoreWebView2WebErrorStatus.CertificateExpired, 0, false, "Certificate")]
    [InlineData(CoreWebView2WebErrorStatus.RedirectFailed, 0, false, "Other")]
    public void UnaCargaQueFallaDiceSuRazon(CoreWebView2WebErrorStatus status, int http, bool local, string expected) =>
        Assert.Equal(Enum.Parse<BrowserFailure>(expected), BrowserWebView2.Classify(status, http, local));

    [Theory]
    [InlineData(CoreWebView2WebErrorStatus.OperationCanceled, 0)] // se detuvo o la cambió otra
    [InlineData(CoreWebView2WebErrorStatus.Unknown, 404)] // el servidor respondió: su página se ve
    [InlineData(CoreWebView2WebErrorStatus.Unknown, 500)]
    public void DetenerseOUnErrorDelServidorNoTapanLaPagina(CoreWebView2WebErrorStatus status, int http) =>
        Assert.Null(BrowserWebView2.Classify(status, http, local: true));

    // ── Los estados del panel (sin abrir ninguna página) ──────────────────────────────────

    [Fact]
    public void VacioOfreceLaUltimaPaginaDelProyecto() => Headless.Run(() =>
    {
        var settings = new TerminalProjects();
        settings.RememberPage(@"C:\app", "http://localhost:5173/");
        var pane = new BrowserPane(settings, () => @"C:\app");
        var window = new A.Window { Width = 900, Height = 600, Content = pane };
        window.Show();
        Headless.Frame(window);
        var texts = pane.GetLogicalDescendants().OfType<A.TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains(L.T("Escriba una dirección arriba o toque un enlace local de la Terminal (localhost, 127.0.0.1)."), texts);
        Assert.Contains(L.T("Abrir {0}", "localhost:5173"), texts);
        Assert.Empty(pane.GetVisualDescendants().OfType<A.NativeWebView>());
        window.Close();
    });

    [Fact]
    public void LoQueNoEsUnaDireccionSeAvisaYNoAbreNada() => Headless.Run(() =>
    {
        var pane = new BrowserPane(new TerminalProjects(), () => null);
        var window = new A.Window { Width = 900, Height = 600, Content = pane };
        window.Show();
        Headless.Frame(window);
        var box = pane.GetLogicalDescendants().OfType<A.TextBox>().Single();
        box.Text = "como abrir vite";
        box.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Headless.Frame(window);
        var warning = L.T("«{0}» no parece una dirección. Escriba una como localhost:5173 o https://ejemplo.com.", "como abrir vite");
        Assert.Contains(warning, pane.GetLogicalDescendants().OfType<A.TextBlock>().Select(t => t.Text));
        Assert.Empty(pane.GetVisualDescendants().OfType<A.NativeWebView>());
        // Al seguir escribiendo, el aviso se va.
        box.Text = "localhost:5173";
        Headless.Frame(window);
        Assert.DoesNotContain(warning, pane.GetLogicalDescendants().OfType<A.TextBlock>().Select(t => t.Text));
        window.Close();
    });
}
