using System.Text.Json;
using Avalonia.VisualTree;
using Border = Avalonia.Controls.Border;
using Popup = Avalonia.Controls.Primitives.Popup;
using TextBlock = Avalonia.Controls.TextBlock;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>Las extensiones con pantalla: el manifiesto, lo que se le pide a la extensión, su página y el box de la Console.</summary>
public sealed class ExtensionScreenTests
{
    static string Manifest(string screen, string provides = "\"skill\"") => $$"""
        {
          "schema": 1, "id": "prueba.pantalla", "name": "Pantalla", "version": "1.0.0", "provides": [{{provides}}],
          "runtime": { "type": "process", "program": "node", "args": ["{package}/main.js"] }, "screen": {{screen}}
        }
        """;

    const string Good = """{ "page": "ui/index.html", "icon": "M4,12 H20", "color": "#2B3A63", "iconColor": "#B9CCFF" }""";
    static readonly HashSet<string> Files = ["manifest.json", "main.js", "ui/index.html"];

    [Fact]
    public void ElManifiestoDiceSuPagina()
    {
        var (manifest, errors) = ExtensionManifest.Parse(Manifest(Good), Files);
        Assert.Empty(errors);
        Assert.Equal(new ScreenSpec("ui/index.html", "M4,12 H20", "#2B3A63", "#B9CCFF"), manifest!.Screen);
    }

    [Theory]
    [InlineData("""{ "page": "ui/otra.html" }""", "otra.html")]
    [InlineData("""{ "page": "../fuera.html" }""", "screen.page")]
    [InlineData("""{ "page": "main.js" }""", "screen.page")]
    [InlineData("""{ "page": "ui/index.html", "icon": "url(x)" }""", "screen.icon")]
    [InlineData("""{ "page": "ui/index.html", "color": "red" }""", "screen.color")]
    [InlineData("\"ui/index.html\"", "«screen»")]
    public void UnaPantallaMalEscritaSeRechaza(string screen, string mentions)
    {
        var (manifest, errors) = ExtensionManifest.Parse(Manifest(screen), Files);
        Assert.Null(manifest);
        Assert.Contains(errors, e => e.Contains(mentions));
    }

    const string Extension = """
        let buffer = Buffer.alloc(0);
        const send = (m) => { const b = Buffer.from(JSON.stringify({ jsonrpc: '2.0', ...m })); process.stdout.write(`Content-Length: ${b.length}\r\n\r\n`); process.stdout.write(b); };
        process.stdin.on('data', (d) => {
          buffer = Buffer.concat([buffer, d]);
          for (;;) {
            const end = buffer.indexOf('\r\n\r\n'); if (end < 0) return;
            const size = Number(/(\d+)/.exec(buffer.subarray(0, end))[1]); if (buffer.length < end + 4 + size) return;
            const m = JSON.parse(buffer.subarray(end + 4, end + 4 + size)); buffer = buffer.subarray(end + 4 + size);
            if (m.method === 'screen/request' && m.params.method === 'cae') process.exit(3);
            if (m.method === 'screen/request' && m.params.method === 'falla') send({ id: m.id, error: { code: -32603, message: 'no se pudo' } });
            else if (m.id !== undefined) send({ id: m.id, result: m.method === 'screen/request' ? { eco: m.params } : {} });
          }
        });
        """;

    [Fact]
    public async Task LoQuePideLaPaginaLoContestaLaExtension()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest(Good), [("main.js", System.Text.Encoding.UTF8.GetBytes(Extension)), ("ui/index.html", "<p>hola</p>"u8.ToArray())]);
        var screen = Assert.Single(ExtensionScreens.Of(f.Manager));
        Assert.Equal((ext.Id, "Pantalla", "1.0.0"), (screen.Id, screen.Name, screen.Version));
        Assert.True(File.Exists(screen.Page));

        async Task<JsonElement> Ask(string id, string request) => JsonDocument.Parse(await ExtensionScreens.AnswerAsync(f.Manager, id, request)).RootElement;
        var ok = await Ask(ext.Id, """{"t":"call","id":"a1","method":"lista","params":{"q":"x"}}""");
        Assert.Equal(("reply", "a1"), (ok.GetProperty("t").GetString(), ok.GetProperty("id").GetString()));
        var eco = ok.GetProperty("result").GetProperty("eco");
        Assert.Equal(("lista", "x", L.Language), (eco.GetProperty("method").GetString(), eco.GetProperty("params").GetProperty("q").GetString(), eco.GetProperty("language").GetString()));

        // Un error suyo es de la página; si se cayó o ya no está, la Console lo dice en lugar de la página.
        var failed = await Ask(ext.Id, """{"id":"a2","method":"falla"}""");
        Assert.Contains("no se pudo", failed.GetProperty("error").GetString());
        Assert.False(failed.TryGetProperty("down", out _));
        Assert.True((await Ask(ext.Id, """{"id":"a3","method":"cae"}""")).GetProperty("down").GetBoolean());
        Assert.True((await Ask("prueba.otra", """{"id":"a4","method":"lista"}""")).GetProperty("down").GetBoolean());

        await f.Manager.SetEnabledAsync(ext.Id, false);
        Assert.Empty(ExtensionScreens.Of(f.Manager));
        Assert.True((await Ask(ext.Id, """{"id":"a5","method":"lista"}""")).GetProperty("down").GetBoolean());
    }

    [Theory]
    [InlineData("<!doctype html><html><head lang=\"es\"><script>pagina()</script></head></html>")]
    [InlineData("<p>sin cabeza</p><script>pagina()</script>")]
    public void LoDeClaupetVaAntesQueElGuionDeLaPagina(string html)
    {
        var page = ExtensionScreens.Page(html, "pt", dark: true, new Dictionary<string, string> { ["text"] = "#ffffffff" });
        Assert.Contains("--claupet-text:#ffffffff;", page);
        Assert.Contains("language:\"pt\",dark:true", page);
        Assert.InRange(page.IndexOf("window.claupet=", StringComparison.Ordinal), 0, page.IndexOf("pagina()", StringComparison.Ordinal));
    }

    static readonly ExtensionScreen Vault = new("claupet.boveda", "Bóveda", "0.2.0", "x.html", "M4,12 H20", "#2B3A63", "#B9CCFF");
    static readonly ExtensionScreen Odd = new("prueba.rara", "Rara", "1.0.0", "y.html", "M M M");

    static List<string> Texts(Avalonia.Visual root) => [.. root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];

    static ExtensionBox ShowBox(out Window window, IReadOnlyList<ExtensionScreen> screens, int installed, Func<string, bool> pinned)
    {
        var box = new ExtensionBox(Ink.For(dark: true), screens, installed, pinned);
        window = new Window { Width = 500, Height = 500, Content = new Avalonia.Controls.Panel { Children = { box } } };
        window.Show();
        box.Enter();
        Headless.Frame(window);
        return box;
    }

    static void Press(Avalonia.Controls.Control control) =>
        control.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter, Source = control });

    static Border Named(Avalonia.Visual root, string name) =>
        root.GetVisualDescendants().OfType<Border>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);

    [Fact]
    public void ElBoxBuscaFijaYAbre() => Headless.Run(() =>
    {
        var language = L.Language;
        L.Use("es");
        List<string> pins = [], opened = [];
        var box = ShowBox(out var window, [Vault, Odd], 4, pins.Contains);
        try
        {
            box.PinToggled += id => { if (!pins.Remove(id)) pins.Add(id); };
            box.Opened += s => opened.Add(s.Id);
            Assert.Contains("4 instaladas, 2 con pantalla", Texts(box));

            Press(Named(box, "Fijar en la barra: Bóveda"));
            Headless.Frame(window);
            Assert.Equal(["claupet.boveda"], pins);
            Assert.Equal(1, Named(box, "Quitar de la barra: Bóveda").Opacity); // la fijada se ve sin pasar el mouse
            Assert.Equal(0, Named(box, "Fijar en la barra: Rara").Opacity);

            box.Query = "RAR";
            Headless.Frame(window);
            Assert.DoesNotContain("Bóveda", Texts(box));
            Press(Named(box, "Rara")); // su ícono no se entiende: lleva el de siempre y no rompe el box
            Assert.Equal(["prueba.rara"], opened);

            box.Query = "nada";
            Headless.Frame(window);
            Assert.Contains("Ninguna se llama así", Texts(box));
        }
        finally
        {
            window.Close();
            L.Use(language);
        }
    });

    [Fact]
    public void SinExtensionesConPantallaElBoxLoDice() => Headless.Run(() =>
    {
        var language = L.Language;
        L.Use("es");
        var box = ShowBox(out var window, [], 2, _ => false);
        try
        {
            var texts = Texts(box);
            Assert.Contains("Aquí van sus extensiones con pantalla", texts);
            Assert.Contains("2 instaladas", texts);
            Assert.Empty(box.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>());
        }
        finally
        {
            window.Close();
            L.Use(language);
        }
    });

    [Fact]
    public void LoQueSeAbreEnLaVentanaDejaSuHuecoEnteroEnLaPagina() => Headless.Run(() =>
    {
        // Desde Avalonia 12 los Popup van en una capa aparte: la página nativa los tapaba.
        var page = new Border { Width = 400, Height = 400 };
        var host = new Avalonia.Controls.Panel { Children = { page } };
        var window = new Window { Width = 500, Height = 500, Content = host };
        window.Show();
        Headless.Frame(window);
        try
        {
            Assert.Empty(Ui.Floating(page));
            var changes = 0;
            Ui.WatchCovers(page, () => Ui.Floating(page), () => changes++);
            var card = new Border
            {
                Width = 100, Height = 80, CornerRadius = new Avalonia.CornerRadius(16), Background = Avalonia.Media.Brushes.Black,
                RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateX(-6px) scale(0.5)"), // entrando
            };
            var popup = new Popup { PlacementTarget = page, ShouldUseOverlayLayer = true, Child = new Avalonia.Controls.Decorator { Child = card } };
            host.Children.Add(popup);
            popup.IsOpen = true;
            Headless.Frame(window);
            Assert.True(changes > 0);
            var shape = Assert.Single(Ui.Floating(page).SelectMany(c => OverlayShapes.Of(c, page)));
            Assert.Equal((100, 80, 16), (shape.Area.Width, shape.Area.Height, shape.Radius)); // lo que va a ocupar, no lo que ocupa a medio entrar
            popup.IsOpen = false;
            Headless.Frame(window);
            Assert.Empty(Ui.Floating(page));
        }
        finally { window.Close(); }
    });
}
