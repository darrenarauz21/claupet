using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Los diagramas que el dibujo propio de Canvas no hace (secuencias, Gantt, clases…) los dibuja Mermaid, que la app trae
/// adentro (sin internet), en la página viva de WebView2. Los flujos siguen con el dibujo propio.
/// </summary>
public sealed class CanvasMermaidTests
{
    const string Sequence = "sequenceDiagram\n  Persona->>Claupet: Hola\n  Claupet-->>Persona: Listo";

    static CanvasSection Section(string content) =>
        new() { Id = "s1", Kind = CanvasKinds.Diagram, Language = "mermaid", Content = content };

    [Fact]
    public void LaPaginaTraeMermaidAlLadoYEnModoEstricto()
    {
        var dark = CanvasExport.LiveMermaid(Section(Sequence), dark: true, "#ECECEC");
        Assert.Contains($"<script src=\"{CanvasExport.MermaidFile}\"></script>", dark);
        Assert.Contains("securityLevel:'strict'", dark);
        Assert.Contains("theme:'dark'", dark);
        Assert.Contains("color:#ECECEC", dark);
        Assert.Contains("<pre class=\"mermaid\">sequenceDiagram", dark);
        Assert.DoesNotContain("http", dark); // nada de internet
        Assert.Contains("theme:'default'", CanvasExport.LiveMermaid(Section(Sequence), dark: false, "#1F1F1F"));
    }

    [Fact]
    public void ElTextoDelDiagramaNoSaleDeSuLugar()
    {
        var html = CanvasExport.LiveMermaid(Section("sequenceDiagram\n  A->>B: </pre><script>alert(1)</script>'\"&"), dark: true, "#ECECEC");
        // Solo los dos guiones de la página: el de Mermaid y el que lo arranca.
        Assert.Equal(2, html.Split("<script", StringSplitOptions.None).Length - 1);
        Assert.Equal(2, html.Split("</script>", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, html.Split("</pre>", StringSplitOptions.None).Length - 1);
        Assert.Contains("&lt;/pre&gt;&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("\\u003C/pre\\u003E\\u003Cscript\\u003Ealert(1)\\u003C/script\\u003E", html);
    }

    [Fact]
    public void MermaidVaDentroDeLaAppYSeDejaUnaSolaVez()
    {
        using var resource = typeof(CanvasPane).Assembly.GetManifestResourceStream("canvas/" + CanvasExport.MermaidFile);
        Assert.NotNull(resource);
        Assert.True(resource.Length > 1_000_000, $"Mermaid mide {resource.Length} bytes");

        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "vista", CanvasExport.MermaidFile);
        Assert.True(CanvasPane.MermaidFileIn(Path.GetDirectoryName(file)!));
        Assert.Equal(resource.Length, new FileInfo(file).Length);
        Assert.Contains("mermaid", File.ReadAllText(file));

        // Si ya está, no se vuelve a escribir; si es otro (la app se actualizó o quedó a medias), se cambia.
        var written = File.GetLastWriteTimeUtc(file);
        File.SetLastWriteTimeUtc(file, written.AddMinutes(-5));
        Assert.True(CanvasPane.MermaidFileIn(Path.GetDirectoryName(file)!));
        Assert.Equal(written.AddMinutes(-5), File.GetLastWriteTimeUtc(file));
        File.WriteAllText(file, "a medias");
        Assert.True(CanvasPane.MermaidFileIn(Path.GetDirectoryName(file)!));
        Assert.Equal(resource.Length, new FileInfo(file).Length);
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact]
    public void UnaSecuenciaLaDibujaMermaidYUnFlujoElDibujoPropio() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var doc = store.Create("Diagramas", CanvasJson.User,
        [
            new CanvasOp("insert", Kind: "diagram", Language: "mermaid", Content: Sequence),
            new CanvasOp("insert", Kind: "diagram", Language: "mermaid", Content: "graph LR\n  A[Uno] --> B[Dos]"),
        ]);
        var terminal = new TerminalPane();
        terminal.SetInk(Ink.For(true));
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), store);
        pane.SetInk(Ink.For(true));
        var window = new Window { Width = 1200, Height = 900, Content = pane };
        window.Show();
        pane.Select(doc.Id);
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Headless.Frame(window);
        }
        try
        {
            var pages = window.GetVisualDescendants().OfType<CanvasLivePage>().ToList();
            if (CanvasLivePage.Available)
            {
                // Solo la secuencia es una página viva, con Mermaid al lado.
                Assert.Single(pages);
                var vista = Path.Combine(store.Root, "vista");
                Assert.True(File.Exists(Path.Combine(vista, CanvasExport.MermaidFile)));
                var page = File.ReadAllText(Path.Combine(vista, $"{doc.Id}-s1-viva.html"));
                Assert.Contains("<pre class=\"mermaid\">sequenceDiagram", page);
                Assert.False(File.Exists(Path.Combine(vista, $"{doc.Id}-s2-viva.html")));
            }
            else
            {
                // Sin WebView2 (Linux, macOS), su código.
                Assert.Empty(pages);
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => (t.Text ?? Inlines(t)).Contains("sequenceDiagram"));
            }
            // El flujo, con el dibujo propio: sus dos nodos.
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Uno");
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Dos");
        }
        finally
        {
            pane.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    });

    static string Inlines(TextBlock text) =>
        string.Concat(text.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text) ?? []);
}
