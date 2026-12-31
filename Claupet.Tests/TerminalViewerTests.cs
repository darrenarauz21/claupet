using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Brushes = Avalonia.Media.Brushes;
using Point = Avalonia.Point;
using Size = Avalonia.Size;
using TextBlock = Avalonia.Controls.TextBlock;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>Los enlaces de las respuestas y la vista de archivos: la tarjeta flotante, fijarla en el panel y quitarla.</summary>
public sealed class TerminalViewerTests
{
    [Fact]
    public void LosArchivosYLasUrlDeUnaRespuestaVanEnAzulYElTextoQuedaIgual() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        dir.Write("docs/plan.md", "# Plan");
        var (pane, window) = Open(dir.Path);

        const string answer = "Escribí el plan en `docs/plan.md`.\nMás en https://claupet.dev/docs y en otro.md.";
        var block = Reply(pane, answer, dir.Path);
        var runs = block.Inlines!.OfType<Run>().ToList();

        // Lo que se ve es el texto sin las comillas invertidas, con su salto de línea.
        Assert.Equal("Escribí el plan en docs/plan.md.\nMás en https://claupet.dev/docs y en otro.md.", string.Concat(runs.Select(r => r.Text)));
        var links = runs.Where(r => r.TextDecorations == TextDecorations.Underline).Select(r => r.Text).ToList();
        Assert.Equal(["docs/plan.md", "https://claupet.dev/docs"], links); // otro.md no existe: no es enlace
        Close(pane, window);
    });

    [Fact]
    public void UnArchivoSeAbreEnLaTarjetaSeFijaALaDerechaYSeQuita() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var plan = dir.Write("docs/plan.md", "# Plan\n\n- Paso uno\n- Paso dos\n");
        var (pane, window) = Open(dir.Path);
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta-de-prueba");
        pane.Add(tab);
        Headless.Frame(window);

        pane.OpenFile(plan);
        Headless.Frame(window);
        Assert.Equal(plan, tab.Preview?.Path);
        Assert.Contains(Texts(pane), t => t == "plan.md"); // la tarjeta, con el nombre del archivo

        pane.Dock(plan);
        Headless.Frame(window);
        Assert.Null(tab.Preview);
        Assert.Equal([plan], tab.Docked);
        Assert.Equal(plan, tab.SideFile);
        Assert.Contains(Texts(pane), t => t == "plan.md"); // en el panel, con su ×

        // Abrirlo otra vez lo muestra en el panel (no otra tarjeta).
        pane.OpenFile(plan);
        Headless.Frame(window);
        Assert.Null(tab.Preview);

        pane.Undock(tab, plan);
        Headless.Frame(window);
        Assert.Empty(tab.Docked);
        Assert.Null(tab.SideFile);
        Close(pane, window);
    });

    [Fact]
    public void LaTarjetaCambiaDeTamanoPorSusBordesYSeRecuerda() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var file = dir.Write("a.cs", "class A { }\n");
        var (pane, window) = Open(dir.Path);
        try
        {
            pane.OpenFile(file);
            Headless.Frame(window);
            var before = Card(pane).Bounds.Size;

            Drag(window, pane, "visor-izquierda", new Vector(-120, 40));
            Assert.Equal(new Size(before.Width + 120, before.Height), Card(pane).Bounds.Size); // solo el ancho
            Drag(window, pane, "visor-abajo", new Vector(60, -200));
            Assert.Equal(new Size(before.Width + 120, before.Height - 200), Card(pane).Bounds.Size); // solo el alto
            Drag(window, pane, "visor-esquina", new Vector(50, 30));
            var chosen = new Size(before.Width + 70, before.Height - 170);
            Assert.Equal(chosen, Card(pane).Bounds.Size);

            // Otro archivo, y otra Terminal (lee lo guardado): el mismo tamaño.
            pane.OpenFile(dir.Write("b.cs", "class B { }\n"));
            Headless.Frame(window);
            Assert.Equal(chosen, Card(pane).Bounds.Size);
            var saved = TerminalProjects.Load();
            Assert.Equal((chosen.Width, chosen.Height), (saved.ViewerWidth, saved.ViewerHeight));
        }
        finally { Forget(pane, window); }
    });

    [Fact]
    public void LaTarjetaNiSeHaceInservibleNiPasaDelLugarQueHay() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(dir.Path);
        try
        {
            pane.OpenFile(dir.Write("a.cs", "class A { }\n"));
            Headless.Frame(window);
            Drag(window, pane, "visor-esquina", new Vector(900, -900));
            Assert.Equal(new Size(TerminalProjects.ViewerMinWidth, TerminalProjects.ViewerMinHeight), Card(pane).Bounds.Size);

            Drag(window, pane, "visor-esquina", new Vector(-3000, 3000));
            var most = Card(pane).Bounds.Size;
            Inside(pane);

            // Con la ventana chica se ajusta; al agrandarla vuelve el tamaño elegido.
            window.Width = 900;
            window.Height = 500;
            Headless.Frame(window);
            Assert.True(Card(pane).Bounds.Width < most.Width && Card(pane).Bounds.Height < most.Height);
            Inside(pane);
            window.Width = 1400;
            window.Height = 900;
            Headless.Frame(window);
            Assert.Equal(most, Card(pane).Bounds.Size);
        }
        finally { Forget(pane, window); }
    });

    [Fact]
    public void ConLaInterfazAmpliadaElBordeSigueAlMouse() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(dir.Path);
        try
        {
            window.Content = null;
            window.Content = new LayoutTransformControl { LayoutTransform = new ScaleTransform(1.25, 1.25), Child = pane };
            Headless.Frame(window);
            pane.OpenFile(dir.Write("a.cs", "class A { }\n"));
            Headless.Frame(window);
            var before = Card(pane).Bounds.Width;
            Drag(window, pane, "visor-izquierda", new Vector(-100, 0)); // en píxeles de la ventana
            Assert.Equal(before + 80, Card(pane).Bounds.Width, 3);
        }
        finally { Forget(pane, window); }
    });

    [Fact]
    public void ElTamanoGuardadoDeLaTarjetaSeLeeEnSuRango()
    {
        var none = TerminalProjects.Read("{}")!;
        Assert.Null(none.ViewerWidth);
        Assert.Null(none.ViewerHeight);
        var small = TerminalProjects.Read("""{"ViewerWidth":5,"ViewerHeight":-3}""")!;
        Assert.Equal((TerminalProjects.ViewerMinWidth, TerminalProjects.ViewerMinHeight), (small.ViewerWidth, small.ViewerHeight));
    }

    static Avalonia.Controls.Border Grip(TerminalPane pane, string tag) =>
        pane.GetVisualDescendants().OfType<Avalonia.Controls.Border>().Single(b => Equals(b.Tag, tag));

    static Card Card(TerminalPane pane) => ((Avalonia.Controls.Panel)Grip(pane, "visor-esquina").Parent!).Children.OfType<Card>().Single();

    /// <summary>La tarjeta entera se ve dentro de la Terminal.</summary>
    static void Inside(TerminalPane pane)
    {
        var card = Card(pane);
        var at = card.TranslatePoint(default, pane)!.Value;
        Assert.True(new Rect(pane.Bounds.Size).Contains(new Rect(at, card.Bounds.Size)), $"{at} {card.Bounds.Size} en {pane.Bounds.Size}");
    }

    static void Drag(Window window, TerminalPane pane, string tag, Vector by)
    {
        var grip = Grip(pane, tag);
        var from = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), window)!.Value;
        window.MouseMove(from);
        window.MouseDown(from, Avalonia.Input.MouseButton.Left);
        window.MouseMove(from + by / 2);
        window.MouseMove(from + by);
        window.MouseUp(from + by, Avalonia.Input.MouseButton.Left);
        Headless.Frame(window);
    }

    /// <summary>Cierra y olvida el tamaño: el archivo de ajustes es de todas las pruebas.</summary>
    static void Forget(TerminalPane pane, Window window)
    {
        pane.ProjectSettings.ViewerWidth = pane.ProjectSettings.ViewerHeight = null;
        pane.ProjectSettings.Save();
        Close(pane, window);
    }

    [Fact]
    public void UnClicEnUnaUrlLaAbre() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(dir.Path);
        var opened = new List<string>();
        var before = TerminalPane.OpenUrl;
        TerminalPane.OpenUrl = opened.Add;
        try
        {
            const string text = "Vea https://claupet.dev/docs para más.";
            var block = Reply(pane, text, dir.Path);
            var host = new Window { Width = 600, Height = 200, Content = block };
            host.Show();
            Headless.Frame(host);
            var rect = block.TextLayout.HitTestTextPosition("Vea ".Length + 5);
            var point = block.TranslatePoint(rect.Center, host)!.Value;
            host.MouseDown(point, Avalonia.Input.MouseButton.Left);
            host.MouseUp(point, Avalonia.Input.MouseButton.Left);
            Headless.Frame(host);
            Assert.Equal(["https://claupet.dev/docs"], opened);
            host.Close();
        }
        finally
        {
            TerminalPane.OpenUrl = before;
            Close(pane, window);
        }
    });

    [Fact]
    public void UnEnlaceAbreEnCualquierRenglonDelParrafoYFueraDeElNo() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(dir.Path);
        var opened = new List<string>();
        var before = TerminalPane.OpenUrl;
        TerminalPane.OpenUrl = opened.Add;
        try
        {
            const string url = "https://claupet.dev/docs/una/direccion/bastante/larga/que/ocupa/varios/renglones/de/este/parrafo";
            var text = "Primera línea\n" + url + "\nfin";
            var block = Reply(pane, text, dir.Path);
            var host = new Window { Width = 220, Height = 400, Content = block };
            host.Show();
            Headless.Frame(host);

            void Click(Point at)
            {
                var point = block.TranslatePoint(at, host)!.Value;
                host.MouseDown(point, Avalonia.Input.MouseButton.Left);
                host.MouseUp(point, Avalonia.Input.MouseButton.Left);
                Headless.Frame(host);
            }

            var start = text.IndexOf(url, StringComparison.Ordinal);
            var first = block.TextLayout.HitTestTextPosition(start + 2);
            var last = block.TextLayout.HitTestTextPosition(start + url.Length - 2);
            Assert.True(first.Y > 0, "el enlace debe empezar después del primer renglón");
            Assert.True(last.Y > first.Y, "el enlace debe partirse en varios renglones");

            Click(first.Center);
            Assert.Equal([url], opened);
            Click(last.Center);
            Assert.Equal([url, url], opened);

            // Al lado del final del enlace, en el mismo renglón, y en el texto que sigue: nada.
            Click(new Point(last.Right + 30, last.Center.Y));
            Click(block.TextLayout.HitTestTextPosition(text.Length - 2).Center);
            Assert.Equal(2, opened.Count);
            host.Close();
        }
        finally
        {
            TerminalPane.OpenUrl = before;
            Close(pane, window);
        }
    });

    [Fact]
    public void LaSalidaDeUnComandoTraeSusRutasComoEnlaces() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var plan = dir.Write("docs/plan.md", "# Plan");
        var folder = dir["docs"];
        var (pane, window) = Open(dir.Path);
        var opened = new List<string>();
        var before = TerminalPane.OpenUrl;
        TerminalPane.OpenUrl = opened.Add;
        try
        {
            string[] lines = ["Directorio: " + folder, "sin enlaces", "docs/plan.md listo"];
            var block = pane.OutputText(lines, dir.Path, Brushes.White);
            var runs = block.Inlines!.OfType<Run>().ToList();
            Assert.Equal(string.Join("\n", lines), string.Concat(runs.Select(r => r.Text)));
            Assert.Equal([folder, "docs/plan.md"], runs.Where(r => r.TextDecorations == TextDecorations.Underline).Select(r => r.Text));

            var host = new Window { Width = 900, Height = 300, Content = block };
            host.Show();
            Headless.Frame(host);
            var point = block.TranslatePoint(block.TextLayout.HitTestTextPosition("Directorio: ".Length + 3).Center, host)!.Value;
            host.MouseDown(point, Avalonia.Input.MouseButton.Left);
            host.MouseUp(point, Avalonia.Input.MouseButton.Left);
            Headless.Frame(host);
            Assert.Equal([folder], opened);
            host.Close();

            // Sin enlaces, sigue siendo texto simple.
            Assert.Equal("nada\naquí", pane.OutputText(["nada", "aquí"], dir.Path, Brushes.White).Text);
        }
        finally
        {
            TerminalPane.OpenUrl = before;
            Close(pane, window);
        }
    });

    [Fact]
    public void ElChatTraeEnlacesAlTerminarDeEscribirYUnArchivoNoSeEjecuta() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var exe = dir.Write("mal.exe", "MZ");
        var note = dir.Write("con espacio/nota.txt", "hola");
        var opened = new List<string>();
        var files = new List<string>();
        var before = TerminalPane.OpenUrl;
        TerminalPane.OpenUrl = opened.Add;
        try
        {
            var pane = new ChatPane();
            pane.FileLinkOpened += files.Add;
            var host = new Window { Width = 800, Height = 500, Content = pane };
            host.Show();
            var answer = "Mire\n" + note + " y " + exe + "\ny " + dir.Path + " o https://claupet.dev/docs fin";

            // Mientras escribe no hay enlaces; al terminar, sí, sin cambiar el texto.
            pane.Show(new ChatView("c", "Chat", [], answer, false, "Claude", false));
            Headless.Frame(host);
            Assert.Empty(Underlined(host));
            pane.Show(new ChatView("c", "Chat", [new ChatTurn(false, answer)], null, false, "Claude", false));
            Headless.Frame(host);
            Assert.Equal([note, exe, dir.Path, "https://claupet.dev/docs"], Underlined(host));

            var block = host.GetVisualDescendants().OfType<SelectableTextBlock>().Single(b => b.Inlines?.OfType<Run>().Any(r => r.Text == note) == true);
            var text = string.Concat(block.Inlines!.OfType<Run>().Select(r => r.Text));
            Assert.Equal(answer, text);
            void Click(string link)
            {
                var point = block.TranslatePoint(block.TextLayout.HitTestTextPosition(text.IndexOf(link, StringComparison.Ordinal) + 1).Center, host)!.Value;
                host.MouseDown(point, Avalonia.Input.MouseButton.Left);
                host.MouseUp(point, Avalonia.Input.MouseButton.Left);
                Headless.Frame(host);
            }
            Click(note);
            Click(exe);
            Assert.Equal([note, exe], files); // van a quien tiene el editor, sin abrirse con el sistema
            Assert.Empty(opened);
            Click(dir.Path + " o");
            Click("https://claupet.dev/docs");
            Assert.Equal([dir.Path, "https://claupet.dev/docs"], opened);
            host.Close();
        }
        finally { TerminalPane.OpenUrl = before; }

        static List<string> Underlined(Window window) => window.GetVisualDescendants().OfType<SelectableTextBlock>()
            .SelectMany(b => b.Inlines?.OfType<Run>() ?? []).Where(r => r.TextDecorations == TextDecorations.Underline).Select(r => r.Text ?? "").ToList();
    });

    [Fact]
    public void UnMdSeLeeComoDocumento() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(dir.Path);
        const string md = """
            ---
            titulo: no se muestra
            ---
            # Plan de la 2.5.4

            Hay que **probar** todo; vea [la guía](https://claupet.dev/docs).

            - uno
            - dos
              1. dos punto uno
            - [x] hecho

            > Una cita.

            | Paso | Horas |
            |------|------:|
            | Caja | 2 |

            ```csharp
            var x = 1;
            ```
            """;
        var view = pane.MarkdownView(md, dir.Path);
        var host = new Window { Width = 900, Height = 900, Content = view };
        host.Show();
        Headless.Frame(host);
        var blocks = host.GetVisualDescendants().OfType<TextBlock>().ToList();
        string TextOf(TextBlock t) => t.Inlines is { Count: > 0 } inlines ? inlines.Text ?? "" : t.Text ?? "";
        var texts = blocks.Select(TextOf).ToList();

        var title = Assert.Single(blocks, t => TextOf(t) == "Plan de la 2.5.4");
        Assert.Equal(23, title.FontSize);
        Assert.DoesNotContain(texts, t => t.Contains("titulo") || t.Contains('#') || t.Contains("**"));
        Assert.Contains("Hay que probar todo; vea la guía.", texts);
        var paragraph = blocks.Single(t => TextOf(t).StartsWith("Hay que", StringComparison.Ordinal));
        var runs = paragraph.Inlines!.OfType<Run>().ToList();
        Assert.Equal(FontWeight.Bold, runs.Single(r => r.Text == "probar").FontWeight);
        Assert.Equal(TextDecorations.Underline, runs.Single(r => r.Text == "la guía").TextDecorations);
        Assert.Contains("•", texts);
        Assert.Contains("1.", texts);
        Assert.Contains("☑ hecho", texts);
        Assert.Contains("Una cita.", texts);
        Assert.Equal(FontWeight.SemiBold, blocks.Single(t => TextOf(t) == "Horas").FontWeight); // encabezado de la tabla
        Assert.Contains("Caja", texts);
        Assert.Contains("var x = 1;", texts);
        host.Close();
        Close(pane, window);
    });

    static IEnumerable<string?> Texts(Avalonia.Visual root) => root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text);

    /// <summary>El primer párrafo de una respuesta dibujada (suelto, para ponerlo en otra ventana).</summary>
    static SelectableTextBlock Reply(TerminalPane pane, string text, string folder)
    {
        var page = pane.ReplyView(text, folder);
        var block = page.Children.OfType<SelectableTextBlock>().First();
        page.Children.Remove(block);
        return block;
    }

    [Fact]
    public void UnaRespuestaMuestraSuMarkdownSinLosAsteriscos() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(dir.Path);
        var page = pane.ReplyView("El prototipo está en **«Editor»**.\n\n- **Buscar** y *reemplazar*\n- Otra\n\n```cs\nvar x = 1;\n```", dir.Path);
        var texts = page.GetLogicalDescendants().OfType<SelectableTextBlock>().ToList();
        var runs = texts.SelectMany(t => t.Inlines?.OfType<Run>() ?? []).ToList();
        var all = string.Concat(runs.Select(r => r.Text)) + string.Concat(texts.Select(t => t.Text));
        Assert.DoesNotContain("**", all);
        Assert.Contains(runs, r => r.Text == "«Editor»" && r.FontWeight == FontWeight.Bold);
        Assert.Contains(runs, r => r.Text == "reemplazar" && r.FontStyle == Avalonia.Media.FontStyle.Italic);
        Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "•");
        Assert.Contains("var x = 1;", all);
        Close(pane, window);
    });

    static (TerminalPane Pane, Window Window) Open(string folder)
    {
        var pane = new TerminalPane();
        var window = new Window { Width = 1400, Height = 900, Content = pane };
        window.Show();
        Headless.Frame(window);
        pane.Add(new TerminalPane.Tab(new TerminalAgent(new AgentOptions(folder), a => a()), "cuenta-de-prueba"));
        Headless.Frame(window);
        return (pane, window);
    }

    static void Close(TerminalPane pane, Window window)
    {
        pane.CloseAll();
        window.Close();
    }
}
