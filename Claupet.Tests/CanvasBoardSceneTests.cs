using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>
/// La pizarra con varios a la vez: la persona y uno o más agentes la cambian al mismo tiempo y nadie pisa a nadie (se une
/// elemento por elemento, por versión); los agentes dibujan con piezas simples y la leen sin el JSON entero.
/// </summary>
public sealed class CanvasBoardSceneTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "claupet-escena-" + Guid.NewGuid().ToString("N"));
    readonly CanvasStore _store;

    public CanvasBoardSceneTests() => _store = new CanvasStore(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    static string Scene(params (string Id, int Version, double X)[] elements) => new JsonObject
    {
        ["type"] = "excalidraw", ["version"] = 2, ["source"] = "claupet",
        ["elements"] = new JsonArray([.. elements.Select(e => (JsonNode)new JsonObject { ["id"] = e.Id, ["type"] = "rectangle", ["x"] = e.X, ["y"] = 0, ["width"] = 10, ["height"] = 10, ["version"] = e.Version, ["versionNonce"] = 1 })]),
        ["appState"] = new JsonObject(), ["files"] = new JsonObject(),
    }.ToJsonString();

    static JsonArray Elements(string scene) => (JsonArray)JsonNode.Parse(scene)!["elements"]!;
    static JsonObject Element(string scene, string id) => Elements(scene).OfType<JsonObject>().Single(e => e["id"]!.GetValue<string>() == id);

    [Fact]
    public void AlUnirQuedaLoMasNuevoDeCadaUnoYNadaSePierde()
    {
        var stored = Scene(("a", 1, 0), ("b", 3, 50), ("agente", 1, 200));
        var page = Scene(("a", 2, 30), ("b", 2, 40), ("mio", 1, 100));
        var merged = CanvasBoardScene.Merge(stored, page);
        Assert.Equal(30, Element(merged, "a")["x"]!.GetValue<double>());   // la persona lo movió después
        Assert.Equal(50, Element(merged, "b")["x"]!.GetValue<double>());   // el agente lo cambió después
        Assert.Contains(Elements(merged), e => e!["id"]!.GetValue<string>() == "agente"); // lo que la página no tenía
        Assert.Contains(Elements(merged), e => e!["id"]!.GetValue<string>() == "mio");    // lo nuevo de la persona
        Assert.True(CanvasBoardScene.SameElements(merged, CanvasBoardScene.Merge(page, stored)));
    }

    [Fact]
    public void LasPiezasSimplesSeArmanYLaFlechaQuedaUnida()
    {
        var (content, ids) = CanvasBoardScene.Draw(CanvasBoard.Empty,
        [
            new("rectangle", Id: "pago", Text: "Pago"),
            new("diamond", Id: "cobro", Text: "¿Cobró?", Fill: "yellow"),
            new("arrow", From: "pago", To: "cobro", Text: "sí", Color: "green"),
        ], "Codex");
        Assert.Equal(3, ids.Count);
        var pago = Element(content, "pago");
        var cobro = Element(content, "cobro");
        Assert.True(cobro["x"]!.GetValue<double>() > pago["x"]!.GetValue<double>()); // acomodados en fila
        Assert.Equal("#ffec99", cobro["backgroundColor"]!.GetValue<string>());
        Assert.Equal("Codex", pago["customData"]![CanvasBoardScene.AuthorKey]!.GetValue<string>());
        var arrow = Element(content, ids[2]);
        Assert.Equal("pago", arrow["startBinding"]!["elementId"]!.GetValue<string>());
        Assert.Equal("cobro", arrow["endBinding"]!["elementId"]!.GetValue<string>());
        Assert.Contains(pago["boundElements"]!.AsArray(), b => b!["id"]!.GetValue<string>() == ids[2]);
        // La etiqueta de la caja va dentro de ella.
        var label = Elements(content).OfType<JsonObject>().Single(e => e["text"]?.GetValue<string>() == "Pago");
        Assert.Equal("pago", label["containerId"]!.GetValue<string>());

        var described = CanvasBoardScene.Describe(content);
        Assert.Contains("pago  rectangle", described);
        Assert.Contains("text=\"¿Cobró?\"", described);
        Assert.Contains("from=pago", described);
        Assert.Contains("by=Codex", described);

        Assert.Throws<CanvasException>(() => CanvasBoardScene.Draw(content, [new("rectangle", Id: "pago")], "Codex")); // ya existe
        Assert.Throws<CanvasException>(() => CanvasBoardScene.Draw(content, [new("arrow", From: "nada", To: "pago")], "Codex"));
        Assert.Throws<CanvasException>(() => CanvasBoardScene.Draw(content, [new("estrella")], "Codex"));
        Assert.Throws<CanvasException>(() => CanvasBoardScene.Draw(content, [new("text", Text: "x", Color: "url(javascript:1)")], "Codex"));
    }

    [Fact]
    public void LosCambiosSubenLaVersionYMuevenLaEtiqueta()
    {
        var (content, _) = CanvasBoardScene.Draw(CanvasBoard.Empty, [new("rectangle", Id: "caja", X: 0, Y: 0, Text: "Hola")], "Claude Code");
        var (moved, touched, _) = CanvasBoardScene.Edit(content, [new("caja", X: 100, Text: "Chao")], "Codex");
        Assert.Contains("caja", touched);
        var caja = Element(moved, "caja");
        Assert.Equal(100, caja["x"]!.GetValue<double>());
        Assert.Equal(2, caja["version"]!.GetValue<long>());
        Assert.Equal("Codex", caja["customData"]![CanvasBoardScene.AuthorKey]!.GetValue<string>());
        var label = Elements(moved).OfType<JsonObject>().Single(e => e["containerId"]?.GetValue<string>() == "caja");
        Assert.Equal("Chao", label["text"]!.GetValue<string>());
        Assert.Equal(100, label["x"]!.GetValue<double>());

        var (gone, _, _) = CanvasBoardScene.Edit(moved, [new("caja", Delete: true)], "Codex");
        Assert.True(Element(gone, "caja")["isDeleted"]!.GetValue<bool>());
        Assert.Equal("(empty board)", CanvasBoardScene.Describe(gone));
        Assert.Throws<CanvasException>(() => CanvasBoardScene.Edit(gone, [new("caja", X: 1)], "Codex"));
    }

    [Fact]
    public void DosAgentesYLaPersonaALaVezSinPisarse()
    {
        var doc = _store.Create("Pizarra", CanvasJson.User, type: CanvasTypes.Board);
        // Lo que la página tenía antes de que dibujaran los agentes.
        var before = doc.Sections[0].Content;
        var tools = new[] { ("Claude Code", "deClaude"), ("Codex", "deCodex") };
        Parallel.ForEach(tools, t =>
        {
            using var args = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","elements":[{"type":"rectangle","id":"{{t.Item2}}","text":"{{t.Item1}}"}]}""");
            BoardTools.Run("board_draw", args.RootElement, _store, t.Item1, null);
        });
        // La persona guarda lo suyo partiendo de la escena vieja: se une con lo de los dos agentes.
        var (mine, _) = CanvasBoardScene.Draw(before, [new("ellipse", Id: "mio")], CanvasJson.User);
        _store.UpdateBoard(doc.Id, null, current => CanvasBoardScene.Merge(current, mine), CanvasJson.User);
        var saved = _store.Load(doc.Id)!.Sections[0].Content;
        foreach (var id in new[] { "deClaude", "deCodex", "mio" }) Assert.Contains(Elements(saved), e => e!["id"]!.GetValue<string>() == id);
    }

    [Fact]
    public void BoardViewDevuelveLaImagenYLosElementos()
    {
        const string png = CanvasBoard.PreviewPrefix + "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
        var doc = _store.Create("Pizarra", CanvasJson.User, type: CanvasTypes.Board);
        using (var draw = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","elements":[{"type":"text","text":"Hola"}]}"""))
            BoardTools.Run("board_draw", draw.RootElement, _store, "Codex", null);
        using var view = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}"}""");
        var (text, image) = BoardTools.Run("board_view", view.RootElement, _store, "Codex", null);
        Assert.Contains("text=\"Hola\"", text);
        Assert.Contains("no image yet", text);
        Assert.Null(image);

        // Con la imagen que rehizo la Console, va también la imagen.
        var content = _store.Load(doc.Id)!.Sections[0].Content;
        Assert.True(_store.SetPreview(doc.Id, "s1", content, png));
        Assert.Equal(png[CanvasBoard.PreviewPrefix.Length..], BoardTools.Run("board_view", view.RootElement, _store, "Codex", null).Png);
    }

    [Fact]
    public void ElPedidoDiceQuienesMasTrabajan()
    {
        var doc = _store.Create("Flujo", CanvasJson.User, type: CanvasTypes.Board);
        var prompt = BoardTools.Prompt(doc, doc.Sections[0], ["caja"], ["Codex"], "  dibuja el error  ");
        // La primera línea es para el modelo: va en inglés, como sus instrucciones y sus herramientas.
        Assert.StartsWith($"[Claupet Canvas] Whiteboard «Flujo» (canvas {doc.Id}, section s1) · selected: caja.", prompt);
        Assert.Contains("Also working on this whiteboard: Codex", prompt);
        Assert.Contains("Answer in the language of the request", prompt);
        Assert.EndsWith("\ndibuja el error", prompt);
    }

    [Fact]
    public void ElPedidoLlevaElLugarSenalado()
    {
        var doc = _store.Create("Flujo", CanvasJson.User, type: CanvasTypes.Board);
        var zone = BoardTools.Prompt(doc, doc.Sections[0], [], [], "aquí", (120.4, -30, 300, 200));
        Assert.Contains("pointed zone: x=120 y=-30 width=300 height=200 (draw there: board_draw with area)", zone);
        var point = BoardTools.Prompt(doc, doc.Sections[0], [], [], "aquí", (50, 60, 0, 0));
        Assert.Contains("pointed spot: x=50 y=60", point);
        Assert.DoesNotContain("pointed", BoardTools.Prompt(doc, doc.Sections[0], [], [], "aquí"));
    }

    [Fact]
    public void EnLaZonaSenaladaLasPiezasVanEnFilasDentroDeElla()
    {
        var (content, ids) = CanvasBoardScene.Draw(CanvasBoard.Empty,
            [new("rectangle", Id: "uno"), new("rectangle", Id: "dos"), new("rectangle", Id: "tres", X: 0, Y: 0)], "Codex", area: (1000, 500, 450, 400));
        var uno = Element(content, "uno");
        var dos = Element(content, "dos");
        // La primera, con aire adentro de la zona.
        Assert.Equal((1016.0, 516.0), (uno["x"]!.GetValue<double>(), uno["y"]!.GetValue<double>()));
        // La segunda no cabe al lado (1256 + 180 pasa del borde): a la fila siguiente, al comienzo.
        Assert.Equal((1016.0, 636.0), (dos["x"]!.GetValue<double>(), dos["y"]!.GetValue<double>()));
        // Lo que trae su lugar, ahí.
        Assert.Equal(0, Element(content, "tres")["x"]!.GetValue<double>());
        Assert.Equal(3, ids.Count);
    }

    [Fact]
    public void LaExplicacionPorPasosSeGuardaYNoSePierdeAlGuardarLaPagina()
    {
        var doc = _store.Create("Flujo", CanvasJson.User, type: CanvasTypes.Board);
        using (var draw = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","elements":[{"type":"rectangle","id":"pago","text":"Pago"},{"type":"rectangle","id":"error","text":"Error"}]}"""))
            BoardTools.Run("board_draw", draw.RootElement, _store, "Claude Code", null);
        using var present = JsonDocument.Parse($$"""
            {"canvas":"{{doc.Id}}","steps":[{"title":"El pago","text":" Paga con su tarjeta. ","ids":["pago"]},{"text":"Si falla, ve por qué.","ids":["error","error"]}]}
            """);
        var (said, _) = BoardTools.Run("board_present", present.RootElement, _store, "Claude Code", null);
        Assert.Contains("2 step(s)", said);
        var saved = _store.Load(doc.Id)!.Sections[0].Content;
        var steps = (JsonArray)JsonNode.Parse(saved)![CanvasBoardScene.StepsKey]!["steps"]!;
        Assert.Equal("Paga con su tarjeta.", steps[0]!["text"]!.GetValue<string>());
        Assert.Equal("El pago", steps[0]!["title"]!.GetValue<string>());
        Assert.Single((JsonArray)steps[1]!["ids"]!); // sin repetir
        Assert.Contains("Explanation: 2 step(s) by Claude Code", CanvasBoardScene.Describe(saved));

        // La página guarda sin la explicación (Excalidraw no la conoce): al unir, queda la guardada.
        var page = JsonNode.Parse(saved)!.AsObject();
        page.Remove(CanvasBoardScene.StepsKey);
        var merged = CanvasBoardScene.Merge(saved, page.ToJsonString());
        Assert.NotNull(JsonNode.Parse(merged)![CanvasBoardScene.StepsKey]);

        // Un id que no está: el error lo nombra. Sin pasos, se quita.
        using var wrong = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","steps":[{"text":"x","ids":["nada"]}]}""");
        Assert.Contains("nada", Assert.Throws<CanvasException>(() => BoardTools.Run("board_present", wrong.RootElement, _store, "Codex", null)).Message);
        using var none = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","steps":[]}""");
        BoardTools.Run("board_present", none.RootElement, _store, "Codex", null);
        Assert.Null(JsonNode.Parse(_store.Load(doc.Id)!.Sections[0].Content)![CanvasBoardScene.StepsKey]);
        using var empty = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","steps":[{"text":"  "}]}""");
        Assert.Throws<CanvasException>(() => BoardTools.Run("board_present", empty.RootElement, _store, "Codex", null));
    }

    [Fact]
    public void DeshacerLoDeLaIANoPisaLoQueLaPersonaTocoDespuesSinConfirmar()
    {
        var doc = _store.Create("Flujo", CanvasJson.User, type: CanvasTypes.Board);
        // La persona dibuja lo suyo; el agente dibuja dos piezas y le mueve la suya (con su confirmación); después, la persona
        // mueve una del agente.
        _store.UpdateBoard(doc.Id, null, c => CanvasBoardScene.Draw(c, [new("rectangle", Id: "mio", X: 0, Y: 0)], CanvasJson.User).Content, CanvasJson.User);
        using (var draw = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","elements":[{"type":"rectangle","id":"uno","text":"Uno"},{"type":"rectangle","id":"dos"}]}"""))
            BoardTools.Run("board_draw", draw.RootElement, _store, "Claude Code", null);
        using (var move = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","changes":[{"id":"mio","x":500,"confirmed":true}]}"""))
            BoardTools.Run("board_edit", move.RootElement, _store, "Claude Code", null);
        _store.UpdateBoard(doc.Id, null, c => CanvasBoardScene.Edit(c, [new("dos", Y: 900)], CanvasJson.User).Content, CanvasJson.User);

        var work = _store.LastAgentWork(doc.Id, "s1", null);
        Assert.NotNull(work);
        Assert.Equal("Claude Code", work.Value.Author);
        Assert.Equal(2, work.Value.Steps.Count); // dibujar y mover: un solo pedido
        var current = _store.Load(doc.Id)!.Sections[0].Content;
        var (_, undone, conflicts) = CanvasBoardScene.Undo(current, work.Value.Steps, force: false);
        Assert.Equal(["mio", "uno"], undone.Order()); // la etiqueta de «uno» va con su forma
        Assert.Equal(["dos"], conflicts);

        // Sin confirmar: lo que la persona tocó después queda.
        _store.UpdateBoard(doc.Id, null, c => CanvasBoardScene.Undo(c, work.Value.Steps, force: false).Content, CanvasJson.User);
        var safe = _store.Load(doc.Id)!.Sections[0].Content;
        Assert.True(Element(safe, "uno")["isDeleted"]!.GetValue<bool>());
        Assert.Equal(0, Element(safe, "mio")["x"]!.GetValue<double>()); // volvió a su lugar
        Assert.False(Element(safe, "dos")["isDeleted"]?.GetValue<bool>() ?? false);
        // Lo deshecho gana al unir con lo que la página tenía (sube de versión).
        Assert.True(Element(safe, "mio")["version"]!.GetValue<long>() > Element(current, "mio")["version"]!.GetValue<long>());

        // Confirmado: también lo que se tocó después.
        _store.UpdateBoard(doc.Id, null, c => CanvasBoardScene.Undo(c, work.Value.Steps, force: true).Content, CanvasJson.User);
        Assert.True(Element(_store.Load(doc.Id)!.Sections[0].Content, "dos")["isDeleted"]!.GetValue<bool>());
        // Sin nada de un agente, no hay qué deshacer; y lo pedido después de su trabajo, tampoco.
        Assert.Null(_store.LastAgentWork(doc.Id, "s1", "Codex"));
        Assert.Null(_store.LastAgentWork(doc.Id, "s1", "Claude Code", DateTimeOffset.UtcNow.AddMinutes(1)));
    }

    /// <summary>Un board_edit que tiene que fallar: devuelve el error con el que responde la herramienta al agente.</summary>
    CanvasException EditRefused(string canvas, string changes, string author = "Claude Code")
    {
        using var args = JsonDocument.Parse($$"""{"canvas":"{{canvas}}","changes":{{changes}}}""");
        return Assert.Throws<CanvasException>(() => BoardTools.Run("board_edit", args.RootElement, _store, author, null));
    }

    string EditDone(string canvas, string changes, string author = "Claude Code")
    {
        using var args = JsonDocument.Parse($$"""{"canvas":"{{canvas}}","changes":{{changes}}}""");
        return BoardTools.Run("board_edit", args.RootElement, _store, author, null).Text;
    }

    string Saved(string canvas) => _store.Load(canvas)!.Sections[0].Content;

    [Fact]
    public void BoardEditNoTocaLoQueDibujoLaPersonaSinSuConfirmacion()
    {
        var doc = _store.Create("Flujo", CanvasJson.User, type: CanvasTypes.Board);
        // Lo que la persona dibujó en la página no lleva claupetAuthor.
        _store.UpdateBoard(doc.Id, null, c => CanvasBoardScene.Merge(c, Scene(("mio", 1, 0))), CanvasJson.User);
        using (var draw = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","elements":[{"type":"rectangle","id":"suyo","x":400,"y":0}]}"""))
            BoardTools.Run("board_draw", draw.RootElement, _store, "Claude Code", null);

        // Borrar lo de la persona y mover lo del agente en el mismo pedido: lo del agente se aplica; lo de la persona, no,
        // y el error le dice al agente que primero le pregunte.
        var error = EditRefused(doc.Id, """[{"id":"mio","delete":true},{"id":"suyo","x":700}]""");
        Assert.StartsWith("Changed 1 element(s): suyo.", error.Message);
        Assert.Contains("Not changed: mio.", error.Message);
        Assert.Contains("\"confirmed\": true", error.Message);
        var saved = Saved(doc.Id);
        Assert.False(Element(saved, "mio")["isDeleted"]?.GetValue<bool>() ?? false);
        Assert.Equal(1, Element(saved, "mio")["version"]!.GetValue<long>());
        Assert.Equal(700, Element(saved, "suyo")["x"]!.GetValue<double>());

        // Solo lo de la persona: no se guarda nada (el canvas no sube de versión).
        var version = _store.Load(doc.Id)!.Version;
        Assert.StartsWith("Nothing was changed. Not changed: mio.", EditRefused(doc.Id, """[{"id":"mio","x":300,"color":"red"}]""").Message);
        Assert.Equal(version, _store.Load(doc.Id)!.Version);
        Assert.Equal(0, Element(Saved(doc.Id), "mio")["x"]!.GetValue<double>());

        // Con la confirmación de la persona, sí; y sigue siendo suyo: lo siguiente también se le pregunta.
        Assert.StartsWith("Changed 1 element(s): mio.", EditDone(doc.Id, """[{"id":"mio","x":300,"confirmed":true}]"""));
        Assert.Equal(300, Element(Saved(doc.Id), "mio")["x"]!.GetValue<double>());
        Assert.Contains("mio  rectangle  x=300 y=0 w=10 h=10  by=user", CanvasBoardScene.Describe(Saved(doc.Id)));
        EditRefused(doc.Id, """[{"id":"mio","delete":true}]""");
        EditDone(doc.Id, """[{"id":"mio","delete":true,"confirmed":true}]""");
        Assert.True(Element(Saved(doc.Id), "mio")["isDeleted"]!.GetValue<bool>());
    }

    [Fact]
    public void LaEtiquetaQueEscribioLaPersonaEnUnaFormaDelAgenteTambienEsSuya()
    {
        var doc = _store.Create("Flujo", CanvasJson.User, type: CanvasTypes.Board);
        using (var draw = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","elements":[{"type":"rectangle","id":"caja","x":0,"y":0,"text":"Hola"}]}"""))
            BoardTools.Run("board_draw", draw.RootElement, _store, "Codex", null);
        // La persona reescribió la etiqueta en la página: queda como suya, sin claupetAuthor.
        _store.UpdateBoard(doc.Id, null, c =>
        {
            var scene = JsonNode.Parse(c)!.AsObject();
            var label = scene["elements"]!.AsArray().OfType<JsonObject>().Single(e => e["containerId"]?.GetValue<string>() == "caja");
            label.Remove("customData");
            label["version"] = label["version"]!.GetValue<long>() + 1;
            return scene.ToJsonString();
        }, CanvasJson.User);
        JsonObject Label() => Elements(Saved(doc.Id)).OfType<JsonObject>().Single(e => e["containerId"]?.GetValue<string>() == "caja");

        // Cambiarle el texto o borrar la forma (que se lleva la etiqueta): sin confirmar, no.
        Assert.Contains("Not changed: caja.", EditRefused(doc.Id, """[{"id":"caja","text":"Chao"}]""", "Codex").Message);
        Assert.Equal("Hola", Label()["text"]!.GetValue<string>());
        EditRefused(doc.Id, """[{"id":"caja","delete":true}]""", "Codex");
        Assert.False(Element(Saved(doc.Id), "caja")["isDeleted"]?.GetValue<bool>() ?? false);

        // Moverla sí: la etiqueta va con su forma y sigue siendo de la persona.
        EditDone(doc.Id, """[{"id":"caja","x":100}]""", "Codex");
        Assert.Equal(100, Label()["x"]!.GetValue<double>());
        Assert.Null(Label()["customData"]?[CanvasBoardScene.AuthorKey]);
    }

    [Fact]
    public void SinConsoleAbiertaLaCapturaNoEspera()
    {
        var doc = _store.Create("Pizarra", CanvasJson.User, type: CanvasTypes.Board);
        using var args = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","of":"all"}""");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (text, png) = BoardTools.Run("board_screenshot", args.RootElement, _store, "Codex", null);
        Assert.Null(png);
        Assert.StartsWith("No screenshot", text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"esperó {watch.Elapsed}");
        // Lo que no es: zona sin area, u otro tipo.
        using var bad = JsonDocument.Parse($$"""{"canvas":"{{doc.Id}}","of":"area"}""");
        Assert.Throws<CanvasException>(() => BoardTools.Run("board_screenshot", bad.RootElement, _store, "Codex", null));
    }

    [Fact]
    public void LaConsoleSinEsaPizarraALaVistaRespondeEnseguida() => Headless.Run(() =>
    {
        var doc = _store.Create("Pizarra", CanvasJson.User, type: CanvasTypes.Board);
        var terminal = new TerminalPane();
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), _store);
        pane.ServeShots();
        try
        {
            Assert.True(_store.ConsoleOpen());
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var capture = Task.Run(() => _store.Capture(doc.Id, null, "view", null, TimeSpan.FromSeconds(8)));
            // La Console atiende el pedido en su hilo: se le deja correr mientras el agente espera.
            while (!capture.IsCompleted && watch.Elapsed < TimeSpan.FromSeconds(10))
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(20);
            }
            Assert.True(capture.IsCompleted);
            Assert.Null(capture.Result);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"esperó {watch.Elapsed}: la Console no respondió «no»");
            Assert.Empty(Directory.GetFiles(_store.CapturesPath, "*.pedido"));
        }
        finally { pane.Close(); }
        // Al cerrar, la anotación del proceso se va: ya no hay a quién pedirle.
        Assert.False(_store.ConsoleOpen());
    });
}
