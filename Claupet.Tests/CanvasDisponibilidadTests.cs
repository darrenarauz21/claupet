using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Image = Avalonia.Controls.Image;
using TextBox = Avalonia.Controls.TextBox;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// La pizarra y la mesa de trabajo donde no hay página viva (macOS y Linux, Windows sin WebView2 o si WebView2 falla):
/// los menús no ofrecen lo que no funciona, lo que ya existe se ve con su motivo y los agentes lo saben.
/// </summary>
public sealed class CanvasDisponibilidadTests
{
    /// <summary>Un PNG de 1×1, como data URI.</summary>
    const string Png = CanvasBoard.PreviewPrefix + "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    static string WindowsOnly => L.T("Por ahora, solo en Claupet para Windows");

    /// <summary>Un CanvasPane en una ventana sin pantalla, con su problema de páginas vivas forzado (y una sesión, si va).</summary>
    sealed class Scene : IDisposable
    {
        readonly TempDir _dir = new();
        public CanvasStore Store { get; }
        public CanvasPane Pane { get; }
        public Window Window { get; }

        public Scene(LiveIssue? live, bool withSession = false)
        {
            Store = new CanvasStore(_dir.Path);
            CanvasSessions? sessions = null;
            if (withSession)
            {
                var session = new CanvasSession(new TerminalAgent(new AgentOptions(_dir.Path), _ => { }), "Claude Code", _dir.Path, "pizarra");
                sessions = new CanvasSessions(() => [session], _ => null, _ => { });
            }
            var terminal = new TerminalPane();
            terminal.SetInk(Ink.For(true));
            Pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), Store, sessions: sessions) { ForcedLive = live };
            Pane.SetInk(Ink.For(true));
            Window = new Window { Width = 1200, Height = 800, Content = Pane };
            Window.Show();
            Frame();
        }

        public void Frame()
        {
            for (var i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                Headless.Frame(Window);
            }
        }

        public void Open(string id)
        {
            Pane.Select(id);
            Frame();
        }

        public List<TextBlock> Texts => Window.GetVisualDescendants().OfType<TextBlock>().ToList();
        public List<string> Strings => Texts.Select(t => t.Text ?? "").ToList();

        /// <summary>Los textos del menú abierto (el «+», Ctrl+K, Insertar).</summary>
        public List<TextBlock> MenuTexts() =>
            Pane.Children.OfType<Popup>().Single(p => p.IsOpen).Child!.GetVisualDescendants().OfType<TextBlock>().ToList();

        public List<CanvasLivePage> Pages => Window.GetVisualDescendants().OfType<CanvasLivePage>().ToList();

        /// <summary>Toca «Reintentar» (el primero que se ve), como con el teclado.</summary>
        public void Retry()
        {
            var button = Window.GetVisualDescendants().OfType<Border>()
                .First(b => Avalonia.Automation.AutomationProperties.GetName(b) == L.T("Reintentar") && b.IsEffectivelyVisible);
            button.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter, Source = button });
            Frame();
        }

        public void Dispose()
        {
            Pane.Close();
            Window.Close();
            Dispatcher.UIThread.RunJobs();
            _dir.Dispose();
        }
    }

    // ── Los menús ───────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(nameof(LiveIssue.OtherSystem))]
    [InlineData(nameof(LiveIssue.NoWebView2))]
    public void SinPaginaVivaElMasOfrecePizarraYMesaDeshabilitadasConSuMotivo(string issue) => Headless.Run(() =>
    {
        var live = Enum.Parse<LiveIssue>(issue);
        using var scene = new Scene(live);
        scene.Pane.NewMenu(scene.Pane);
        scene.Frame();
        var texts = scene.MenuTexts();
        Assert.False(texts.Single(t => t.Text == CanvasTypes.Label(CanvasTypes.Board)).IsEffectivelyEnabled);
        Assert.False(texts.Single(t => t.Text == CanvasTypes.Label(CanvasTypes.Desk)).IsEffectivelyEnabled);
        Assert.True(texts.Single(t => t.Text == CanvasTypes.Label(CanvasTypes.Document)).IsEffectivelyEnabled);
        var legend = CanvasPane.TypeOff(CanvasTypes.Board, live)!;
        Assert.Equal(2, texts.Count(t => t.Text == legend));
        // En Windows sin WebView2, la leyenda no dice «para Windows».
        if (live == LiveIssue.NoWebView2) Assert.DoesNotContain(texts, t => (t.Text ?? "").Contains("para Windows"));
        else Assert.Equal(WindowsOnly, legend);
    });

    [Fact]
    public void ConPaginaVivaElMasOfreceLosTres() => Headless.Run(() =>
    {
        using var scene = new Scene(LiveIssue.None);
        scene.Pane.NewMenu(scene.Pane);
        scene.Frame();
        var texts = scene.MenuTexts();
        foreach (var type in CanvasTypes.All) Assert.True(texts.Single(t => t.Text == CanvasTypes.Label(type)).IsEffectivelyEnabled);
        Assert.DoesNotContain(texts, t => t.Text == WindowsOnly);
    });

    [Fact]
    public void SinPaginaVivaInsertarYCtrlKTampocoLasOfrecen() => Headless.Run(() =>
    {
        using var scene = new Scene(LiveIssue.OtherSystem);
        var doc = scene.Store.Create("Notas", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Hola")]);
        scene.Open(doc.Id);

        scene.Pane.KindsPopup(scene.Pane, "s1");
        scene.Frame();
        var insert = scene.MenuTexts();
        Assert.False(insert.Single(t => t.Text == L.T("Pizarra nueva")).IsEffectivelyEnabled);
        Assert.False(insert.Single(t => t.Text == L.T("Mesa de trabajo nueva")).IsEffectivelyEnabled);
        Assert.True(insert.Single(t => t.Text == L.T("Un canvas que ya existe…")).IsEffectivelyEnabled);
        Assert.Equal(2, insert.Count(t => t.Text == WindowsOnly));

        scene.Pane.Palette();
        scene.Frame();
        var palette = scene.MenuTexts();
        foreach (var name in new[] { L.T("Pizarra nueva"), L.T("Mesa de trabajo nueva"), "+ " + L.T("Pizarra nueva"), "+ " + L.T("Mesa de trabajo nueva") })
            Assert.False(palette.Single(t => t.Text == name).IsEffectivelyEnabled, name);
        Assert.True(palette.Single(t => t.Text == L.T("Canvas nuevo")).IsEffectivelyEnabled);
        Assert.Equal(4, palette.Count(t => t.Text == WindowsOnly));
        Assert.Single(scene.Store.List()); // nada se creó
    });

    // ── Lo que ya existe ────────────────────────────────────────────────────────────────

    [Fact]
    public void UnaPizarraSinPaginaVivaNiImagenLoExplicaYNoLlevaLaBarraParaPedir() => Headless.Run(() =>
    {
        using var scene = new Scene(LiveIssue.OtherSystem, withSession: true);
        var board = scene.Store.Create("Plano", CanvasJson.User, type: CanvasTypes.Board);
        scene.Open(board.Id);
        // Sin página no hay dónde dibujar lo pedido: no va la barra para pedir encima.
        Assert.Empty(scene.Window.GetVisualDescendants().OfType<TextBox>());
        Assert.Contains(L.T("Solo lectura en este sistema"), scene.Strings);
        Assert.DoesNotContain(scene.Strings, s => s.Contains("para Windows por ahora"));
        Assert.Empty(scene.Window.GetVisualDescendants().OfType<CanvasLivePage>());
    });

    [Fact]
    public void UnaPizarraSinPaginaVivaMuestraSuUltimaImagenDeSoloLectura() => Headless.Run(() =>
    {
        using var scene = new Scene(LiveIssue.OtherSystem, withSession: true);
        var board = scene.Store.Create("Plano", CanvasJson.User, type: CanvasTypes.Board);
        Assert.True(scene.Store.SetPreview(board.Id, "s1", board.Sections[0].Content, Png));
        scene.Open(board.Id);
        Assert.NotEmpty(scene.Window.GetVisualDescendants().OfType<Image>());
        Assert.Contains(L.T("Solo lectura en este sistema"), scene.Strings);
        Assert.Empty(scene.Window.GetVisualDescendants().OfType<TextBox>());
    });

    [Theory]
    [InlineData(nameof(LiveIssue.NoWebView2), "Falta WebView2", true)]
    [InlineData(nameof(LiveIssue.Failed), "WebView2 no pudo iniciar", true)]
    [InlineData(nameof(LiveIssue.Files), "No se pudieron preparar los archivos", false)]
    public void EnWindowsSinPaginaVivaDiceLaCausaYComoSeguir(string issue, string title, bool download) => Headless.Run(() =>
    {
        var live = Enum.Parse<LiveIssue>(issue);
        using var scene = new Scene(live);
        var board = scene.Store.Create("Plano", CanvasJson.User, type: CanvasTypes.Board);
        scene.Open(board.Id);
        var strings = scene.Strings;
        Assert.Contains(L.T(title), strings);
        Assert.Contains(L.T("Reintentar"), strings);
        Assert.Equal(download, strings.Contains(L.T("Descargar WebView2")));
        Assert.DoesNotContain(strings, s => s.Contains("para Windows"));
    });

    [Fact]
    public void UnaPizarraInsertadaSinPaginaVivaTambienLoExplica() => Headless.Run(() =>
    {
        using var scene = new Scene(LiveIssue.OtherSystem);
        var board = scene.Store.Create("Plano", CanvasJson.User, type: CanvasTypes.Board);
        var doc = scene.Store.Create("Notas", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: board.Id)]);
        scene.Open(doc.Id);
        Assert.Contains(L.T("Solo lectura en este sistema"), scene.Strings);
        Assert.DoesNotContain(scene.Strings, s => s.Contains("para Windows por ahora"));
    });

    [Theory]
    [InlineData(nameof(LiveIssue.OtherSystem), "Por ahora, la mesa de trabajo se ve solo en Claupet para Windows")]
    [InlineData(nameof(LiveIssue.NoWebView2), "Falta WebView2")]
    [InlineData(nameof(LiveIssue.Failed), "WebView2 no pudo iniciar")]
    [InlineData(nameof(LiveIssue.Files), "No se pudieron preparar los archivos")]
    public void UnaMesaVaciaSinPaginaVivaNoQuedaEnBlanco(string issue, string title) => Headless.Run(() =>
    {
        var live = Enum.Parse<LiveIssue>(issue);
        using var scene = new Scene(live);
        var desk = scene.Store.Create("Pantallas", CanvasJson.User, type: CanvasTypes.Desk);
        bool? mesa = null;
        scene.Pane.MesaChanged += on => mesa = on;
        scene.Open(desk.Id);
        Assert.NotEqual(true, mesa);
        Assert.False(scene.Pane.InMesa);
        var strings = scene.Strings;
        Assert.Contains(L.T(title), strings);
        // En Windows (sin WebView2 o si falló), la causa y cómo seguir, sin «para Windows».
        if (live != LiveIssue.OtherSystem)
        {
            Assert.Contains(L.T("Reintentar"), strings);
            Assert.DoesNotContain(strings, s => s.Contains("para Windows"));
        }
    });

    [Fact]
    public void ElMotivoDeLosMenusEsSoloLoDelEquipo()
    {
        Assert.Equal(WindowsOnly, CanvasPane.TypeOff(CanvasTypes.Board, LiveIssue.OtherSystem));
        Assert.Equal(WindowsOnly, CanvasPane.TypeOff(CanvasTypes.Desk, LiveIssue.OtherSystem));
        Assert.DoesNotContain("para Windows", CanvasPane.TypeOff(CanvasTypes.Board, LiveIssue.NoWebView2));
        // Un documento siempre se puede; una falla de WebView2 se reintenta desde la pizarra, no apaga los menús.
        foreach (var live in Enum.GetValues<LiveIssue>()) Assert.Null(CanvasPane.TypeOff(CanvasTypes.Document, live));
        foreach (var live in new[] { LiveIssue.None, LiveIssue.Failed, LiveIssue.Files, LiveIssue.PageFailed })
        {
            Assert.Null(CanvasPane.TypeOff(CanvasTypes.Board, live));
            Assert.Null(CanvasPane.TypeOff(CanvasTypes.Desk, live));
        }
    }

    [Fact]
    public void EnCtrlKEnterNoHaceLoDeshabilitado() => Headless.Run(() =>
    {
        using var scene = new Scene(LiveIssue.OtherSystem);
        scene.Pane.Palette();
        scene.Frame();
        var popup = scene.Pane.Children.OfType<Popup>().Single(p => p.IsOpen);
        var query = popup.Child!.GetVisualDescendants().OfType<TextBox>().Single();
        // Solo quedan las dos deshabilitadas: Enter no crea nada ni cierra la paleta.
        query.Text = L.T("Pizarra nueva");
        scene.Frame();
        query.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter, Source = query });
        scene.Frame();
        Assert.Empty(scene.Store.List());
        Assert.True(popup.IsOpen);
    });

    [Fact]
    public void SiElMotorNoArrancaApagaTodoAvisaYReintentarVuelveAMirar() => Headless.Run(() =>
    {
        using var scene = new Scene(live: null);
        var doc = scene.Store.Create("Notas", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Hola")]);
        scene.Open(doc.Id);
        scene.Pane.ServeShots();

        // Lo que hace la página cuando no se puede crear el entorno de WebView2 (CanvasLivePage.Failed).
        scene.Pane.LiveFailed();
        scene.Frame();
        Assert.Equal(LiveIssue.Failed, scene.Pane.LiveProblem);
        var notice = L.T("WebView2 no pudo iniciar: la pizarra, la mesa y las páginas vivas quedan sin él hasta reintentar.");
        Assert.Contains(notice, scene.Strings);
        Assert.Contains(L.T("Reintentar"), scene.Strings);
        // Los agentes lo saben.
        Assert.Equal(LiveIssue.Failed, scene.Store.BoardsOff());

        scene.Pane.RetryLive();
        scene.Frame();
        Assert.Equal(CanvasLivePage.Issue, scene.Pane.LiveProblem);
        Assert.Equal(CanvasLivePage.Issue, scene.Store.BoardsOff());
    });

    // ── Una página que se cae o no responde a tiempo ────────────────────────────────────

    static string PageOff => L.T("La página no respondió");

    [Fact]
    public void UnaSeccionQueSeCaeApagaSoloEsaYSeReintenta() => Headless.Run(() =>
    {
        if (!CanvasLivePage.Available) return; // las páginas vivas son de WebView2 (Windows)
        using var scene = new Scene(live: null);
        var doc = scene.Store.Create("Pantallas", CanvasJson.User,
        [
            new CanvasOp("insert", Kind: CanvasKinds.Html, Content: "<h1>Uno</h1>"),
            new CanvasOp("insert", Kind: CanvasKinds.Html, Content: "<h1>Dos</h1>"),
        ]);
        scene.Open(doc.Id);
        Assert.Equal(2, scene.Pages.Count);
        scene.Pane.ServeShots();

        scene.Pages[0].FailPage();
        scene.Frame();
        // Solo esa: lo demás sigue vivo, sin aviso de todo apagado, y los agentes no se enteran de nada general.
        Assert.Equal(LiveIssue.None, scene.Pane.LiveProblem);
        Assert.Single(scene.Pages);
        Assert.Contains(PageOff, scene.Strings);
        Assert.DoesNotContain(L.T("WebView2 no pudo iniciar: la pizarra, la mesa y las páginas vivas quedan sin él hasta reintentar."), scene.Strings);
        Assert.Equal(LiveIssue.None, scene.Store.BoardsOff());

        scene.Retry();
        Assert.Equal(2, scene.Pages.Count);
        Assert.DoesNotContain(PageOff, scene.Strings);
    });

    [Fact]
    public void LaPizarraEnteraQueNoRespondeMuestraSuEstadoSinApagarLoDemas() => Headless.Run(() =>
    {
        if (!CanvasLivePage.Available) return;
        using var scene = new Scene(live: null, withSession: true);
        var board = scene.Store.Create("Plano", CanvasJson.User, type: CanvasTypes.Board);
        scene.Open(board.Id);
        var page = Assert.Single(scene.Pages);

        page.FailPage();
        scene.Frame();
        Assert.Equal(LiveIssue.None, scene.Pane.LiveProblem);
        Assert.Empty(scene.Pages);
        Assert.Contains(PageOff, scene.Strings);
        Assert.Contains(L.T("Reintentar"), scene.Strings);
        Assert.DoesNotContain(L.T("Descargar WebView2"), scene.Strings);
        // Sin su página no lleva la barra para pedir.
        Assert.Empty(scene.Window.GetVisualDescendants().OfType<TextBox>());

        scene.Retry();
        Assert.Single(scene.Pages);
    });

    [Fact]
    public void LaMesaQueNoRespondeMuestraSuEstadoSinCerrarse() => Headless.Run(() =>
    {
        if (!CanvasLivePage.Available) return;
        using var scene = new Scene(live: null);
        var desk = scene.Store.Create("Pantallas", CanvasJson.User, type: CanvasTypes.Desk);
        scene.Store.Apply(desk.Id, [new CanvasOp("insert", Kind: CanvasKinds.Html, Content: "<h1>Inicio</h1>")], CanvasJson.User);
        scene.Open(desk.Id);
        Assert.True(scene.Pane.InMesa);
        var page = Assert.Single(scene.Pages);

        page.FailPage();
        scene.Frame();
        Assert.True(scene.Pane.InMesa);
        Assert.Equal(LiveIssue.None, scene.Pane.LiveProblem);
        Assert.Empty(scene.Pages);
        Assert.Contains(PageOff, scene.Strings);

        scene.Retry();
        Assert.True(scene.Pane.InMesa);
        Assert.Single(scene.Pages);
    });

    // ── Exportar ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ExportarNoPideAbrirlaDondeNoSePuede()
    {
        const string reopen = "vuelva a exportar";
        Assert.Contains(reopen, CanvasExport.BoardWithoutPreviewFor(LiveIssue.None));
        Assert.DoesNotContain(reopen, CanvasExport.BoardWithoutPreviewFor(LiveIssue.OtherSystem));
        Assert.Contains("Windows", CanvasExport.BoardWithoutPreviewFor(LiveIssue.OtherSystem));
        var noEngine = CanvasExport.BoardWithoutPreviewFor(LiveIssue.NoWebView2);
        Assert.DoesNotContain(reopen, noEngine);
        Assert.DoesNotContain("para Windows", noEngine);
        Assert.Contains("WebView2", noEngine);
    }

    // ── Los agentes ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void ElMotivoQueAnotaLaConsoleLlegaALasHerramientas()
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        // Sin una Console abierta: lo de este equipo (aquí, Windows).
        Assert.Equal(LiveIssues.Here(), store.BoardsOff());
        Directory.CreateDirectory(store.CapturesPath);
        File.WriteAllText(store.ConsolePidPath, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(LiveIssue.None, store.BoardsOff());
        foreach (var live in new[] { LiveIssue.OtherSystem, LiveIssue.NoWebView2, LiveIssue.Failed, LiveIssue.Files })
        {
            store.NoteConsoleBoards(live);
            Assert.Equal(live, store.BoardsOff());
        }
        store.NoteConsoleBoards(LiveIssue.None);
        Assert.False(File.Exists(store.ConsoleBoardsPath));
        Assert.Equal(LiveIssue.None, store.BoardsOff());
        // Lo que no es un motivo conocido no se cree.
        File.WriteAllText(store.ConsoleBoardsPath, "77");
        Assert.Equal(LiveIssue.None, store.BoardsOff());

        // En inglés, como los demás mensajes de las herramientas, y en Windows sin decir «only on Windows».
        Assert.Null(BoardTools.Hidden(LiveIssue.None));
        Assert.Null(BoardTools.Hidden(LiveIssue.PageFailed)); // una página sola: las demás se ven
        Assert.Contains("only on Windows", BoardTools.Hidden(LiveIssue.OtherSystem));
        Assert.Contains("WebView2 isn't installed", BoardTools.Hidden(LiveIssue.NoWebView2));
        Assert.Contains("web view couldn't start", BoardTools.Hidden(LiveIssue.Failed)); // WebView2 o el motor de macOS y Linux
        Assert.Contains("WebKitGTK", BoardTools.Hidden(LiveIssue.NoEngine));
        Assert.Contains("files", BoardTools.Hidden(LiveIssue.Files));
        foreach (var live in new[] { LiveIssue.NoWebView2, LiveIssue.Failed, LiveIssue.Files })
            Assert.DoesNotContain("only on Windows", BoardTools.Hidden(live));
    }

    [Fact]
    public void ConLaUltimaImagenBoardViewLaDaYDiceQueNoSeVeEnVivo()
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var board = store.Create("Plano", CanvasJson.User, type: CanvasTypes.Board);
        Assert.True(store.SetPreview(board.Id, "s1", board.Sections[0].Content, Png));
        Directory.CreateDirectory(store.CapturesPath);
        File.WriteAllText(store.ConsolePidPath, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        store.NoteConsoleBoards(LiveIssue.NoWebView2);
        using var view = JsonDocument.Parse($$"""{"canvas":"{{board.Id}}"}""");
        var watch = Stopwatch.StartNew();
        var (text, image) = BoardTools.Run("board_view", view.RootElement, store, "Codex", null);
        Assert.Equal(Png[CanvasBoard.PreviewPrefix.Length..], image);
        Assert.Contains("last saved image", text);
        Assert.Contains("WebView2 isn't installed", text);
        // No se le pidió la captura a la Console (que no la puede hacer): no esperó.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"esperó {watch.Elapsed}");
    }

    [Fact]
    public void ElMotorQueSeCierraApagaLasPaginasYLoDemasNo()
    {
        Assert.True(CanvasLivePage.Fatal(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.BrowserProcessExited));
        Assert.True(CanvasLivePage.Fatal(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.RenderProcessExited));
        Assert.False(CanvasLivePage.Fatal(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.GpuProcessExited));
        Assert.False(CanvasLivePage.Fatal(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.FrameRenderProcessExited));
        Assert.False(CanvasLivePage.Fatal(Microsoft.Web.WebView2.Core.CoreWebView2ProcessFailedKind.UtilityProcessExited));
    }

    // ── Los agentes ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void LasHerramientasDeLaPizarraDicenQueEsaConsoleNoLaPuedeMostrar() => Headless.Run(() =>
    {
        using var scene = new Scene(LiveIssue.OtherSystem);
        var board = scene.Store.Create("Plano", CanvasJson.User, type: CanvasTypes.Board);
        scene.Pane.ServeShots();
        Assert.True(scene.Store.ConsoleOpen());

        using var shot = JsonDocument.Parse($$"""{"canvas":"{{board.Id}}","of":"all"}""");
        var watch = Stopwatch.StartNew();
        var (said, png) = BoardTools.Run("board_screenshot", shot.RootElement, scene.Store, "Codex", null);
        Assert.Null(png);
        Assert.Contains("can't show whiteboards", said);
        Assert.Contains("Windows", said);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"esperó {watch.Elapsed}");

        using var view = JsonDocument.Parse($$"""{"canvas":"{{board.Id}}"}""");
        var (seen, image) = BoardTools.Run("board_view", view.RootElement, scene.Store, "Codex", null);
        Assert.Null(image);
        Assert.Contains("can't show whiteboards", seen);
        Assert.DoesNotContain("hasn't opened it", seen);

        using var draw = JsonDocument.Parse($$"""{"canvas":"{{board.Id}}","elements":[{"type":"text","text":"Hola"}]}""");
        var (drew, _) = BoardTools.Run("board_draw", draw.RootElement, scene.Store, "Codex", null);
        Assert.StartsWith("Drew 1 element(s)", drew);
        Assert.Contains("won't see this change live", drew);
    });
}
