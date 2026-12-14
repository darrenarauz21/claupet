using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Los tipos de canvas (documento, mesa de trabajo, pizarra) y un canvas dentro de otro (embed, por referencia): cómo se
/// crean, cómo se guardan, cómo los ve la lista y cómo se exportan.
/// </summary>
public sealed class CanvasTypesTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "claupet-tipos-" + Guid.NewGuid().ToString("N"));
    readonly CanvasStore _store;

    public CanvasTypesTests() => _store = new CanvasStore(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    const string Png = CanvasBoard.PreviewPrefix + "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    [Fact]
    public void CadaTipoNaceConLoSuyo()
    {
        var doc = _store.Create(null, CanvasJson.User);
        Assert.Null(doc.Type);
        Assert.Equal(CanvasTypes.Document, CanvasTypes.Of(doc));

        var desk = _store.Create(null, CanvasJson.User, type: CanvasTypes.Desk);
        Assert.Equal(CanvasTypes.Desk, desk.Type);
        Assert.Equal(CanvasTypes.Untitled(CanvasTypes.Desk), desk.Title);
        Assert.Empty(desk.Sections);

        // Una pizarra es una sección board (vacía si no la traen).
        var board = _store.Create(null, CanvasJson.User, type: CanvasTypes.Board);
        Assert.Equal(CanvasTypes.Board, CanvasTypes.Of(board));
        Assert.Equal(CanvasKinds.Board, Assert.Single(board.Sections).Kind);
        Assert.Equal(CanvasTypes.Untitled(CanvasTypes.Board), board.Title);

        Assert.Throws<CanvasException>(() => _store.Create(null, CanvasJson.User, type: "otro"));
    }

    [Fact]
    public void ElTipoSeGuardaYLaListaLoSabe()
    {
        var board = _store.Create("Flujo", CanvasJson.User, type: CanvasTypes.Board);
        _store.Create("Notas", CanvasJson.User);
        Assert.Equal(CanvasTypes.Board, _store.Load(board.Id)!.Type);
        var list = _store.List();
        Assert.Equal(CanvasTypes.Board, list.Single(s => s.Title == "Flujo").Type);
        Assert.Equal(CanvasTypes.Document, list.Single(s => s.Title == "Notas").Type);
    }

    [Fact]
    public void UnInsertadoEsElIdDeOtroCanvas()
    {
        var board = _store.Create(null, CanvasJson.User, type: CanvasTypes.Board);
        var doc = _store.Create("Informe", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: "  " + board.Id + "\n")]);
        Assert.Equal(board.Id, doc.Sections[0].Content);
        Assert.Throws<CanvasException>(() => _store.Create("Mal", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: "../otro")]));
        Assert.Throws<CanvasException>(() => _store.Create("Vacío", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: "")]));
    }

    [Fact]
    public void AlExportarSeVeLoInsertado()
    {
        var board = _store.Create("Pago", CanvasJson.User, type: CanvasTypes.Board);
        board = _store.Apply(board.Id, [new CanvasOp("replace", Id: "s1", Content: CanvasBoard.Empty, Preview: Png)], CanvasJson.User).Doc;
        var desk = _store.Create("Pantallas", CanvasJson.User,
            [new CanvasOp("insert", Kind: CanvasKinds.Html, Content: "<h1>Inicio</h1>"), new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "nota")], type: CanvasTypes.Desk);
        var doc = _store.Create("Informe", CanvasJson.User,
        [
            new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Arriba"),
            new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: board.Id),
            new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: desk.Id),
            new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: "20990101-ffffff"),
        ]);

        var expanded = _store.Expanded(doc);
        Assert.Equal(["s1", "s2-s1", "s3-s1", "s4"], expanded.Sections.Select(s => s.Id));
        Assert.Equal("Pago", expanded.Sections[1].Title);
        Assert.Equal(Png, expanded.Sections[1].Preview);
        // De la mesa, solo sus pantallas.
        Assert.Equal(CanvasKinds.Html, expanded.Sections[2].Kind);
        // El documento no cambió.
        Assert.Equal(CanvasKinds.Embed, _store.Load(doc.Id)!.Sections[1].Kind);

        var html = CanvasExport.Html(expanded);
        Assert.Contains($"<img src=\"{Png}\"", html);
        Assert.Contains("srcdoc=\"&lt;h1&gt;Inicio", html);
        Assert.Contains("20990101-ffffff", html); // el que ya no está, avisado
        Assert.Contains("20990101-ffffff", CanvasExport.Markdown(expanded));
    }

    [Fact]
    public void LaListaAgrupaPorTipoYCadaUnoSeAbreEnSuVista() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        store.Create("Pizarra: enfoque y diseño", "Claude Code", [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Plan")]);
        store.Create("Pantallas del pago", CanvasJson.User, type: CanvasTypes.Desk);
        store.Create("Flujo de pago", CanvasJson.User, type: CanvasTypes.Board);
        store.Create("Consumo de todos los agentes", "Codex", [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Datos")]);
        var terminal = new TerminalPane();
        terminal.SetInk(Ink.For(true));
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), store);
        pane.SetInk(Ink.For(true));
        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("320,*"), Background = Ink.For(true).Window };
        var list = new Border { Padding = new Avalonia.Thickness(12), Child = pane.ListView() };
        root.Children.Add(list);
        Grid.SetColumn(pane, 1);
        root.Children.Add(pane);
        var window = new Window { Width = 1200, Height = 720, Content = root };
        window.Show();
        Headless.Frame(window);

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Documentos", texts);
        Assert.Contains("Mesas de trabajo", texts);
        Assert.Contains("Pizarras", texts);
        // Los documentos primero, luego las mesas y las pizarras.
        Assert.True(texts.IndexOf("Documentos") < texts.IndexOf("Mesas de trabajo") && texts.IndexOf("Mesas de trabajo") < texts.IndexOf("Pizarras"));
        if (Environment.GetEnvironmentVariable("CLAUPET_TIPOS_SHOT") is { Length: > 0 } shot)
        {
            // Las filas entran con una animación: se deja correr el tiempo antes de la foto.
            for (var i = 0; i < 60; i++)
            {
                Thread.Sleep(16);
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Dispatcher.UIThread.RunJobs();
            }
            window.CaptureRenderedFrame()?.Save(shot);
        }

        // Una pizarra nueva se abre entera (sin WebView2, con su aviso) y una mesa nueva, en la mesa (vacía).
        pane.New(CanvasTypes.Board);
        Headless.Frame(window);
        Assert.Equal(CanvasTypes.Board, CanvasTypes.Of(store.Load(pane.CurrentId!)!));
        pane.New(CanvasTypes.Desk);
        Headless.Frame(window);
        Assert.Equal(CanvasTypes.Desk, CanvasTypes.Of(store.Load(pane.CurrentId!)!));
        pane.Close();
        window.Close();
        Dispatcher.UIThread.RunJobs();
    });

    [Fact]
    public void ElAgenteVeElTipo()
    {
        var board = _store.Create("Pizarra", CanvasJson.User, type: CanvasTypes.Board);
        Assert.Contains("type=\"board\"", CanvasExport.ForAgent(board));
        Assert.DoesNotContain("type=", CanvasExport.ForAgent(_store.Create("Doc", CanvasJson.User)).Split('\n')[0]);
    }
}
