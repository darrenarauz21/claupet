using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>
/// Los diagramas Mermaid que dibujan los agentes (board_draw con mermaid): el conversor está en la página, así que el
/// diagrama espera en la escena hasta que la Console lo convierte con la pizarra abierta, y entonces queda como un cambio
/// del agente (su autor en cada elemento), en el lugar pedido, con sus uniones al día. Un error se le dice al agente.
/// </summary>
public sealed class CanvasBoardMermaidTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "claupet-mermaid-" + Guid.NewGuid().ToString("N"));
    readonly CanvasStore _store;

    readonly TimeSpan _wait = BoardTools.DiagramWait;

    public CanvasBoardMermaidTests()
    {
        _store = new CanvasStore(_root);
        // Con la pizarra abierta se sigue apenas la Console contesta: que no se rinda antes con el equipo ocupado.
        BoardTools.DiagramWait = Espera.Tope;
    }

    public void Dispose()
    {
        BoardTools.DiagramWait = _wait;
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    const string Flow = "flowchart LR\n  A[Pago] --> B[Error]";

    /// <summary>Lo que devuelve la página al convertir Flow: dos cajas con su texto y una flecha unida a las dos, cerca de 0,0.</summary>
    const string Converted = """
        {"elements":[
          {"id":"a","type":"rectangle","x":0,"y":0,"width":100,"height":50,"version":3,"versionNonce":7,"index":"a0","groupIds":["g1"],"frameId":null,
           "boundElements":[{"type":"text","id":"ta"},{"type":"arrow","id":"r"}]},
          {"id":"ta","type":"text","x":20,"y":15,"width":60,"height":20,"text":"Pago","containerId":"a","version":1,"versionNonce":1,"groupIds":["g1"]},
          {"id":"b","type":"rectangle","x":200,"y":0,"width":100,"height":50,"version":1,"versionNonce":1,"boundElements":[{"type":"arrow","id":"r"}]},
          {"id":"r","type":"arrow","x":100,"y":25,"width":100,"height":0,"points":[[0,0],[100,0]],"version":1,"versionNonce":1,
           "startBinding":{"elementId":"a","focus":0,"gap":1},"endBinding":{"elementId":"b","focus":0,"gap":1}}
        ],"files":{}}
        """;

    static JsonArray Elements(string scene) => (JsonArray)JsonNode.Parse(scene)!["elements"]!;
    static string Author(JsonNode e) => e["customData"]![CanvasBoardScene.AuthorKey]!.GetValue<string>();

    CanvasDoc Board() => _store.Create("Flujo", CanvasJson.User, type: CanvasTypes.Board);

    string Content(CanvasDoc doc) => _store.Load(doc.Id)!.Sections.First(s => s.Kind == CanvasKinds.Board).Content;

    static (string Text, string? Png) Run(string tool, string json, CanvasStore store, string author = "Claude Code")
    {
        using var args = JsonDocument.Parse(json);
        return BoardTools.Run(tool, args.RootElement, store, author, null);
    }

    [Fact]
    public void SinLaPizarraAbiertaElDiagramaQuedaEsperandoYBoardViewLoDice()
    {
        var doc = Board();
        var (text, _) = Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow }), _store);
        Assert.Contains("Saved the Mermaid diagram", text);
        Assert.Contains("when the user opens this board", text);
        var waiting = Assert.Single(CanvasBoardScene.Diagrams(Content(doc)));
        Assert.Equal(Flow, waiting.Code);
        Assert.Equal("Claude Code", waiting.By);
        Assert.Null(waiting.Error);
        Assert.Equal(0, CanvasBoard.Count(Content(doc))); // todavía no dibuja nada
        // Es un cambio del agente, pero no cambió el dibujo: no es lo último que deshace Ctrl+Z.
        var change = _store.Load(doc.Id)!.Changes.MaxBy(c => c.Version)!;
        Assert.Equal("Claude Code", change.Author);
        Assert.True(change.Unseen);
        Assert.False(CanvasBoard.LastByAgent(_store.Load(doc.Id)!, "s1"));
        var (view, _) = Run("board_view", JsonSerializer.Serialize(new { canvas = doc.Id }), _store);
        Assert.Contains($"Mermaid diagram {waiting.Id} by Claude Code: waiting", view);
    }

    [Fact]
    public void LoQueGuardaLaPaginaNoBorraElDiagramaQueEspera()
    {
        var doc = Board();
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow }), _store);
        // La página no conoce claupetMermaid: guarda la escena sin él.
        var page = """{"type":"excalidraw","version":2,"source":"claupet","elements":[{"id":"mio","type":"rectangle","x":0,"y":0,"width":10,"height":10,"version":1,"versionNonce":1}],"appState":{},"files":{}}""";
        Assert.True(CanvasBoard.SaveDrawn(_store, doc.Id, "s1", page, "").Ok);
        Assert.Single(CanvasBoardScene.Diagrams(Content(doc)));
        Assert.Equal(1, CanvasBoard.Count(Content(doc)));
    }

    [Fact]
    public void LoConvertidoQuedaComoDelAgenteEnSuLugarYConSusUnionesAlDia()
    {
        var doc = Board();
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow, area = new { x = 500, y = 300, width = 0, height = 0 } }), _store, "Codex");
        var diagram = CanvasBoardScene.Diagrams(Content(doc))[0].Id;
        var applied = CanvasBoard.ApplyDiagram(_store, doc.Id, "s1", diagram, Converted, null);
        Assert.NotNull(applied);
        // El cambio es del agente que lo pidió, no de la persona.
        Assert.Equal("Codex", applied!.Doc.Changes.MaxBy(c => c.Version)!.Author);
        var content = Content(doc);
        Assert.Empty(CanvasBoardScene.Diagrams(content));
        var elements = Elements(content).OfType<JsonObject>().ToList();
        Assert.Equal(4, elements.Count);
        Assert.All(elements, e => Assert.Equal("Codex", Author(e)));
        Assert.All(elements, e => Assert.Equal(diagram, e["customData"]![CanvasBoardScene.DiagramKey]!.GetValue<string>()));
        Assert.All(elements, e => Assert.False(e.ContainsKey("index")));
        // Ids nuevos, y lo que se unía sigue unido con los nuevos.
        Assert.DoesNotContain(elements, e => e["id"]!.GetValue<string>() is "a" or "b" or "r" or "ta");
        var box = elements.Single(e => e["boundElements"] is JsonArray b && b.Count == 2);
        var label = elements.Single(e => e["type"]!.GetValue<string>() == "text");
        var arrow = elements.Single(e => e["type"]!.GetValue<string>() == "arrow");
        Assert.Equal(box["id"]!.GetValue<string>(), label["containerId"]!.GetValue<string>());
        Assert.Equal(box["id"]!.GetValue<string>(), arrow["startBinding"]!["elementId"]!.GetValue<string>());
        Assert.Contains(box["boundElements"]!.AsArray(), b => b!["id"]!.GetValue<string>() == label["id"]!.GetValue<string>());
        Assert.Contains(box["boundElements"]!.AsArray(), b => b!["id"]!.GetValue<string>() == arrow["id"]!.GetValue<string>());
        Assert.NotEqual("g1", box["groupIds"]![0]!.GetValue<string>());
        Assert.Equal(box["groupIds"]![0]!.GetValue<string>(), label["groupIds"]![0]!.GetValue<string>());
        // En el punto que se pidió, todo corrido junto.
        Assert.Equal(500, box["x"]!.GetValue<double>());
        Assert.Equal(300, box["y"]!.GetValue<double>());
        Assert.Equal(520, label["x"]!.GetValue<double>());
        Assert.Equal(600, arrow["x"]!.GetValue<double>());
        // board_draw ya puede decir qué dibujó.
        var status = CanvasBoardScene.StatusOf(content, diagram)!;
        Assert.False(status.Pending);
        Assert.Equal(3, status.Ids.Count); // sin la etiqueta, que va con su caja
        // Otra página que responde lo mismo no lo pone dos veces.
        Assert.Null(CanvasBoard.ApplyDiagram(_store, doc.Id, "s1", diagram, Converted, null));
        Assert.Equal(4, CanvasBoard.Count(Content(doc)));
    }

    [Fact]
    public void JuntoANearVaASuDerecha()
    {
        var doc = Board();
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, elements = new[] { new { type = "rectangle", id = "caja", x = 0, y = 40, width = 100, height = 60 } } }), _store);
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow, near = "caja" }), _store);
        var diagram = CanvasBoardScene.Diagrams(Content(doc))[0].Id;
        CanvasBoard.ApplyDiagram(_store, doc.Id, "s1", diagram, Converted, null);
        var placed = Elements(Content(doc)).OfType<JsonObject>().Where(e => e["customData"]?[CanvasBoardScene.DiagramKey] is not null).ToList();
        Assert.Equal(180, placed.Min(e => e["x"]!.GetValue<double>())); // 100 de la caja + 80 de aire
        Assert.Equal(40, placed.Min(e => e["y"]!.GetValue<double>()));
    }

    [Fact]
    public void ConUnErrorQuedaAnotadoYAlVolverAPedirloSeVa()
    {
        var doc = Board();
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = "flowchart LR\n A[Pago --> " }), _store);
        var diagram = CanvasBoardScene.Diagrams(Content(doc))[0].Id;
        Assert.NotNull(CanvasBoard.ApplyDiagram(_store, doc.Id, "s1", diagram, null, "Parse error on line 2:\nExpecting 'SQE'"));
        var failed = Assert.Single(CanvasBoardScene.Diagrams(Content(doc)));
        Assert.Equal("Parse error on line 2: Expecting 'SQE'", failed.Error);
        Assert.Equal("Parse error on line 2: Expecting 'SQE'", CanvasBoardScene.StatusOf(Content(doc), diagram)!.Error);
        var (view, _) = Run("board_view", JsonSerializer.Serialize(new { canvas = doc.Id }), _store);
        Assert.Contains("not drawn, it has an error: Parse error on line 2", view);
        // La Console no lo vuelve a pedir y otra respuesta no lo cambia.
        Assert.Null(CanvasBoard.ApplyDiagram(_store, doc.Id, "s1", diagram, Converted, null));
        // El agente lo rehace: el que falló se va.
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow }), _store);
        var again = Assert.Single(CanvasBoardScene.Diagrams(Content(doc)));
        Assert.NotEqual(diagram, again.Id);
        Assert.Null(again.Error);
    }

    [Fact]
    public void LoConvertidoVacioOQueNoSirveEsUnError()
    {
        var doc = Board();
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = "graph TD" }), _store);
        var diagram = CanvasBoardScene.Diagrams(Content(doc))[0].Id;
        CanvasBoard.ApplyDiagram(_store, doc.Id, "s1", diagram, """{"elements":[],"files":{}}""", null);
        Assert.Contains("nothing to draw", CanvasBoardScene.Diagrams(Content(doc))[0].Error);

        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow }), _store);
        diagram = CanvasBoardScene.Diagrams(Content(doc))[0].Id;
        CanvasBoard.ApplyDiagram(_store, doc.Id, "s1", diagram, "no es json", null);
        Assert.Contains("valid JSON", CanvasBoardScene.Diagrams(Content(doc))[0].Error);
        Assert.Equal(0, CanvasBoard.Count(Content(doc)));
    }

    [Fact]
    public void BoardDrawPideElementsOMermaidYNoAmbos()
    {
        var doc = Board();
        Assert.Contains("not both", Assert.Throws<CanvasException>(() =>
            Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow, elements = new[] { new { type = "rectangle" } } }), _store)).Message);
        Assert.Contains("empty", Assert.Throws<CanvasException>(() =>
            Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = "   " }), _store)).Message);
        Assert.Throws<CanvasException>(() =>
            Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = new string('x', CanvasBoardScene.MaxDiagram + 1) }), _store));
        Assert.Throws<CanvasException>(() => Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id }), _store));
        Assert.Empty(CanvasBoardScene.Diagrams(Content(doc)));
    }

    /// <summary>Una Console abierta (este proceso), con esas pizarras abiertas (canvas/sección).</summary>
    void OpenConsole(params string[] boards)
    {
        Directory.CreateDirectory(_store.CapturesPath);
        File.WriteAllText(_store.ConsolePidPath, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _store.NoteOpenBoards(boards);
    }

    /// <summary>Una Console abierta con esa pizarra a la vista, que convierte lo que espera como lo haría su página.</summary>
    void FakeConsole(CanvasDoc doc, string? result, string? error)
    {
        OpenConsole($"{doc.Id}/s1");
        _ = Task.Run(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed < Espera.Tope)
            {
                if (CanvasBoardScene.Diagrams(Content(doc)).FirstOrDefault(d => d.Error is null) is { } waiting)
                {
                    CanvasBoard.ApplyDiagram(_store, doc.Id, "s1", waiting.Id, result, error);
                    return;
                }
                Thread.Sleep(30);
            }
        });
    }

    [Fact]
    public void ConLaPizarraAbiertaBoardDrawDevuelveLoQueDibujo()
    {
        var doc = Board();
        FakeConsole(doc, Converted, null);
        var (text, _) = Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow }), _store);
        Assert.Contains("Drew the Mermaid diagram (3 element(s))", text);
        Assert.Equal(4, CanvasBoard.Count(Content(doc)));
    }

    [Fact]
    public void ConLaConsoleAbiertaPeroSinEsaPizarraBoardDrawRespondeAlInstante()
    {
        var doc = Board();
        var other = Board();
        OpenConsole($"{other.Id}/s1");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (text, _) = Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow }), _store);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"esperó {watch.Elapsed} a una pizarra que no está abierta");
        Assert.Contains("when the user opens this board (it isn't open now)", text);
        Assert.Single(CanvasBoardScene.Diagrams(Content(doc)));
    }

    [Fact]
    public void LaConsoleAnotaQuePizarrasTieneAbiertas()
    {
        // Sin Console, ninguna.
        Assert.False(_store.BoardOpen("a1", "s1"));
        OpenConsole("a1/s1", "b2/s3");
        Assert.True(_store.BoardOpen("a1", "s1"));
        Assert.True(_store.BoardOpen("b2", "s3"));
        Assert.False(_store.BoardOpen("a1", "s2"));
        _store.NoteOpenBoards([]);
        Assert.False(_store.BoardOpen("a1", "s1"));
        // Una Console que no lo anota (una versión anterior): no se sabe, y board_draw espera como antes.
        File.Delete(_store.ConsoleOpenBoardsPath);
        Assert.Null(_store.BoardOpen("a1", "s1"));
    }

    [Fact]
    public void LaConsoleDeVerdadAnotaSusPizarrasYBoardDrawNoLaEspera() => Headless.Run(() =>
    {
        var doc = Board();
        var terminal = new TerminalPane();
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), _store);
        pane.ServeShots();
        try
        {
            // Sin mostrar ninguna pizarra, la anota vacía (no «no se sabe»).
            Assert.True(File.Exists(_store.ConsoleOpenBoardsPath));
            Assert.False(_store.BoardOpen(doc.Id, "s1"));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var (text, _) = Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow }), _store);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"esperó {watch.Elapsed}");
            Assert.Contains("it isn't open now", text);
        }
        finally { pane.Close(); }
        // Al cerrar, la anotación se va con la del proceso.
        Assert.False(File.Exists(_store.ConsoleOpenBoardsPath));
    });

    // ── Deshacer lo de la IA: solo lo que cambió el dibujo ───────────────────────────────

    [Fact]
    public void UnDiagramaQueEsperaNoEsLoUltimoDeLaIA()
    {
        var doc = Board();
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, elements = new[] { new { type = "rectangle", id = "suya", text = "Pago" } } }), _store, "Codex");
        // La persona dibuja después.
        var scene = JsonNode.Parse(Content(doc))!;
        scene["elements"]!.AsArray().Add(JsonNode.Parse("""{"id":"mio","type":"rectangle","x":0,"y":300,"width":10,"height":10,"version":1,"versionNonce":1}"""));
        Assert.True(CanvasBoard.SaveDrawn(_store, doc.Id, "s1", scene.ToJsonString(), "").Ok);
        Assert.False(CanvasBoard.LastByAgent(_store.Load(doc.Id)!, "s1"));
        // El agente deja un diagrama que espera: no cambió el dibujo, así que lo último visible sigue siendo de la persona.
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow }), _store, "Codex");
        Assert.False(CanvasBoard.LastByAgent(_store.Load(doc.Id)!, "s1"));
        // Lo que se deshace de la IA es su último cambio visible: la caja, sin la versión del diagrama que espera.
        var work = _store.LastAgentWork(doc.Id, "s1", null)!.Value;
        Assert.Equal("Codex", work.Author);
        var step = Assert.Single(work.Steps);
        Assert.Contains("suya", step.After);
        Assert.Empty(CanvasBoardScene.Diagrams(step.After));
    }

    [Fact]
    public void UnErrorAnotadoTampocoCuentaYLoDibujadoSi()
    {
        var doc = Board();
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow }), _store, "Codex");
        var diagram = CanvasBoardScene.Diagrams(Content(doc))[0].Id;
        CanvasBoard.ApplyDiagram(_store, doc.Id, "s1", diagram, null, "Parse error");
        Assert.False(CanvasBoard.LastByAgent(_store.Load(doc.Id)!, "s1"));
        Assert.Null(_store.LastAgentWork(doc.Id, "s1", null));
        // Dibujado sí es un cambio visible del agente: Ctrl+Z lo deshace.
        Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = Flow }), _store, "Codex");
        CanvasBoard.ApplyDiagram(_store, doc.Id, "s1", CanvasBoardScene.Diagrams(Content(doc))[0].Id, Converted, null);
        Assert.True(CanvasBoard.LastByAgent(_store.Load(doc.Id)!, "s1"));
        var step = Assert.Single(_store.LastAgentWork(doc.Id, "s1", null)!.Value.Steps);
        var (undone, all, _) = CanvasBoardScene.Undo(Content(doc), [step], force: false);
        Assert.Equal(3, all.Count);
        Assert.Equal(0, CanvasBoard.Count(undone));
    }

    [Fact]
    public void ConLaPizarraAbiertaUnErrorVuelveAlAgenteYNoQuedaNada()
    {
        var doc = Board();
        FakeConsole(doc, null, "Parse error on line 2.");
        var error = Assert.Throws<CanvasException>(() => Run("board_draw", JsonSerializer.Serialize(new { canvas = doc.Id, mermaid = "flowchart LR\n A[" }), _store));
        Assert.Contains("has an error, so nothing was drawn: Parse error on line 2. Fix it", error.Message);
        Assert.Empty(CanvasBoardScene.Diagrams(Content(doc)));
        Assert.Equal(0, CanvasBoard.Count(Content(doc)));
    }
}
