using System.IO.Compression;
using System.Text.Json;

namespace Claupet.Tests;

/// <summary>
/// La pizarra de Canvas (secciones board): su contenido es una escena de Excalidraw, su imagen (PNG) la pone solo la
/// Console, y la página que la dibuja viene dentro de la app y no sale a internet.
/// </summary>
public sealed class CanvasBoardTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "claupet-pizarra-" + Guid.NewGuid().ToString("N"));
    readonly CanvasStore _store;

    public CanvasBoardTests() => _store = new CanvasStore(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>Un PNG de 1×1 (el más chico que vale), como data URI.</summary>
    const string Png = CanvasBoard.PreviewPrefix + "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    const string Scene = """{"type":"excalidraw","version":2,"source":"claupet","elements":[{"id":"a","type":"rectangle","x":0,"y":0,"width":10,"height":10},{"id":"b","type":"ellipse","isDeleted":true}],"appState":{},"files":{}}""";

    CanvasDoc WithBoard(string? content = null, string? preview = null) =>
        _store.Create("Pizarra", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Board, Content: content, Preview: preview)]);

    [Fact]
    public void UnaPizarraVaciaEsUnaEscenaVacia()
    {
        var doc = WithBoard();
        var board = Assert.Single(doc.Sections);
        Assert.Equal(CanvasKinds.Board, board.Kind);
        Assert.Equal(CanvasBoard.Empty, board.Content);
        Assert.Equal(0, CanvasBoard.Count(board.Content));
        Assert.Null(board.Preview);
        Assert.Contains(CanvasKinds.Board, CanvasKinds.All);
    }

    [Theory]
    [InlineData("hola")]
    [InlineData("[1,2]")]
    [InlineData("""{"elements":{}}""")]
    [InlineData("""{"elements":[],"files":[]}""")]
    public void LoQueNoEsUnaEscenaSeRechaza(string content)
    {
        var error = Assert.Throws<CanvasException>(() => WithBoard(content));
        Assert.Contains("Excalidraw", error.Message);
    }

    [Fact]
    public void CuentaSoloLoQueSeVe() => Assert.Equal(1, CanvasBoard.Count(Scene));

    [Fact]
    public void LaImagenValeSoloParaElContenidoConQueSeHizo()
    {
        var doc = WithBoard(Scene, Png);
        Assert.Equal(Png, doc.Sections[0].Preview);

        // Un agente cambia la escena (sin imagen): la imagen vieja ya no vale.
        doc = _store.Apply(doc.Id, [new CanvasOp("edit", Id: "s1", Find: "\"x\":0", Replace: "\"x\":40")], "Claude Code").Doc;
        Assert.Contains("\"x\":40", doc.Sections[0].Content);
        Assert.Null(doc.Sections[0].Preview);

        // La Console guarda lo dibujado con su imagen; una que no es PNG no se guarda (el dibujo sí).
        doc = _store.Apply(doc.Id, [new CanvasOp("replace", Id: "s1", Content: Scene, Preview: Png)], CanvasJson.User).Doc;
        Assert.Equal(Png, doc.Sections[0].Preview);
        doc = _store.Apply(doc.Id, [new CanvasOp("replace", Id: "s1", Content: Scene.Replace("10", "12"), Preview: "<svg/>")], CanvasJson.User).Doc;
        Assert.Null(doc.Sections[0].Preview);
    }

    [Fact]
    public void UnEditQueRompeLaEscenaNoSeGuarda()
    {
        var doc = WithBoard(Scene, Png);
        Assert.Throws<CanvasException>(() => _store.Apply(doc.Id, [new CanvasOp("edit", Id: "s1", Find: "{\"type\"", Replace: "{type")], "Claude Code"));
        var again = _store.Load(doc.Id)!;
        Assert.Equal(Scene, again.Sections[0].Content);
        Assert.Equal(Png, again.Sections[0].Preview);
    }

    [Fact]
    public void AlDejarDeSerPizarraPierdeLaImagen()
    {
        var doc = WithBoard(Scene, Png);
        doc = _store.Apply(doc.Id, [new CanvasOp("replace", Id: "s1", Kind: CanvasKinds.Data, Language: "json")], "Claude Code").Doc;
        Assert.Equal(CanvasKinds.Data, doc.Sections[0].Kind);
        Assert.Null(doc.Sections[0].Preview);
    }

    [Fact]
    public void UnModeloNoPuedePonerLaImagen()
    {
        using var json = JsonDocument.Parse("""{"op":"replace","id":"s1","content":"{}","preview":"data:image/png;base64,AAAA"}""");
        Assert.Null(CanvasOp.Parse(json.RootElement).Preview);
    }

    [Fact]
    public void LaImagenQueRehaceLaConsoleNoCreaVersion()
    {
        var doc = _store.Apply(WithBoard().Id, [new CanvasOp("replace", Id: "s1", Content: Scene)], "Claude Code").Doc;
        Assert.True(_store.SetPreview(doc.Id, "s1", Scene, Png));
        var after = _store.Load(doc.Id)!;
        Assert.Equal(doc.Version, after.Version);
        Assert.Equal(Png, after.Sections[0].Preview);

        // Si la pizarra cambió mientras tanto, o no es un PNG, no se guarda.
        Assert.False(_store.SetPreview(doc.Id, "s1", CanvasBoard.Empty, Png));
        Assert.False(_store.SetPreview(doc.Id, "s1", Scene, "data:image/svg+xml;base64,AAAA"));
        Assert.False(_store.SetPreview(doc.Id, "s9", Scene, Png));
    }

    [Fact]
    public void SeExportaComoImagen()
    {
        var doc = WithBoard(Scene, Png);
        Assert.Contains($"<img src=\"{Png}\"", CanvasExport.Html(doc));
        Assert.Contains($"]({Png})", CanvasExport.Markdown(doc));

        var docx = Path.Combine(_root, "pizarra.docx");
        CanvasExport.Save("docx", doc, docx);
        using (var zip = ZipFile.OpenRead(docx)) Assert.Contains(zip.Entries, e => e.FullName.StartsWith("word/media/", StringComparison.Ordinal) && e.FullName.EndsWith(".png", StringComparison.Ordinal));

        // Sin imagen: un aviso en vez del JSON.
        var bare = WithBoard(Scene);
        var html = CanvasExport.Html(bare);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(CanvasExport.BoardWithoutPreview), html);
        Assert.DoesNotContain("\"elements\"", html);
    }

    [Fact]
    public void LaPaginaNoSaleAInternetNiDejaColarNada()
    {
        var dark = new CanvasDesk.Theme("rgba(38,38,36,1)", "rgba(47,47,44,1)", "rgba(47,47,44,1)", "rgba(58,58,55,1)", "rgba(255,255,255,0.071)",
            "rgba(245,244,239,1)", "rgba(191,189,181,1)", "rgba(154,152,143,1)", "rgba(217,119,87,1)", "rgba(245,244,239,0.17)", Dark: true);
        var html = CanvasExport.LiveBoard("es", dark, "#1E1E1C", full: false);
        Assert.Contains("default-src 'none'", html);
        Assert.Contains($"<script src=\"{CanvasExport.BoardFolder}/pizarra.js\"></script>", html);
        Assert.Contains("--cp-accent:rgba(217,119,87,1)", html);
        Assert.Contains("--cp-line:rgba(255,255,255,0.071)", html);
        Assert.Contains("\"theme\":\"dark\"", html);
        Assert.Contains("\"mode\":\"inline\"", html);
        Assert.Contains("\"mode\":\"full\"", CanvasExport.LiveBoard("es", dark, "#1E1E1C", full: true));
        Assert.DoesNotContain("http:", html);
        Assert.DoesNotContain("https:", html);

        // Los colores y el idioma vienen de la app, pero igual se limpian.
        var odd = CanvasExport.LiveBoard("es\"><script>", dark with { Accent = "red}</style><script>alert(1)</script>", Dark = false }, "x;}", full: false);
        // Solo los tres guiones de la página: la configuración, la ruta de las fuentes y Excalidraw.
        Assert.Equal(3, odd.Split("<script", StringSplitOptions.None).Length - 1);
        Assert.Contains("--cp-accent:#D97757", odd);
        Assert.Contains("--cp-on-accent:#1E1E1C", odd);
        Assert.Contains("<html lang=\"esscript\">", odd);
        Assert.Contains("\"theme\":\"light\"", odd);
    }

    [Fact]
    public void LaAppTraeLaPizarraYLaDejaAlLadoDeLasPaginas()
    {
        var dir = Path.Combine(_root, "vista");
        Assert.True(CanvasPane.BoardFilesIn(dir));
        var folder = Path.Combine(dir, CanvasExport.BoardFolder);
        var script = Path.Combine(folder, "pizarra.js");
        Assert.True(File.Exists(script));
        Assert.True(File.Exists(Path.Combine(folder, "pizarra.css")));
        Assert.True(File.Exists(Path.Combine(folder, "LICENCIAS.txt")));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(folder, "fonts", "Excalifont"), "*.woff2"));
        Assert.False(Directory.Exists(Path.Combine(folder, "fonts", "Xiaolai")));

        // Sin el respaldo de fuentes en internet (build.mjs lo quita): si vuelve, la pizarra saldría a esm.sh.
        Assert.DoesNotContain("esm.sh", File.ReadAllText(script));
    }
}
