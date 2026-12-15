using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Control = Avalonia.Controls.Control;
using Panel = Avalonia.Controls.Panel;
using Point = Avalonia.Point;
using TextBox = Avalonia.Controls.TextBox;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>Lo básico de un IDE en el editor: el árbol del proyecto, crear, renombrar, mover, la Papelera, Ctrl+P y buscar en los archivos.</summary>
public sealed class EditorExploradorTests
{
    // ── git ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void GitDiceComoEstaCadaArchivoYLoIgnorado()
    {
        var output = string.Join('\0',
            " M Console/EditorPane.cs",
            "A  Core/Nuevo.cs",
            "?? notas.txt",
            "?? planes/",
            "R  Core/Ahora.cs", "Core/Antes.cs",
            " D viejo.md",
            "UU conflicto.cs",
            "!! bin/",
            "!! secreto.env") + "\0";
        var git = ProjectGit.Parse(output);

        Assert.Equal(GitMark.Modified, git.MarkOf("Console/EditorPane.cs"));
        Assert.Equal(GitMark.Added, git.MarkOf("Core/Nuevo.cs"));
        Assert.Equal(GitMark.Added, git.MarkOf("notas.txt"));
        Assert.Equal(GitMark.Added, git.MarkOf("planes/ide.plan.json")); // dentro de una carpeta nueva
        Assert.Equal(GitMark.Modified, git.MarkOf("Core/Ahora.cs"));
        Assert.Equal(GitMark.None, git.MarkOf("Core/Antes.cs"));
        Assert.Equal(GitMark.Deleted, git.MarkOf("viejo.md"));
        Assert.Equal(GitMark.Conflict, git.MarkOf("conflicto.cs"));
        Assert.Equal(GitMark.None, git.MarkOf("README.md"));

        Assert.True(git.IsIgnored("bin", folder: true));
        Assert.True(git.IsIgnored("bin/Debug/app.dll", folder: false));
        Assert.True(git.IsIgnored("secreto.env", folder: false));
        Assert.False(git.IsIgnored("binario.txt", folder: false));

        Assert.True(git.HasChangesIn("Console"));
        Assert.True(git.HasChangesIn("planes"));
        Assert.False(git.HasChangesIn("docs"));
    }

    // ── Ctrl+P ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void CtrlPEncuentraConLetrasSalteadasYPrefiereElComienzoDePalabras()
    {
        Assert.NotNull(FuzzyMatch.Match("edp", "Console/EditorPane.cs"));
        Assert.Null(FuzzyMatch.Match("xyz", "Console/EditorPane.cs"));

        var files = new[] { "Console/EditorPane.Find.cs", "Console/EditorPane.cs", "Core/Extensions/DataPack.cs", "docs/editor-pane.md" };
        string Best(string q) => files.Select(f => (f, m: FuzzyMatch.Match(q, f))).Where(x => x.m is not null)
            .OrderByDescending(x => x.m!.Score).First().f;
        Assert.Equal("Console/EditorPane.cs", Best("edp"));
        Assert.Equal("Console/EditorPane.Find.cs", Best("edpfind"));
        Assert.Equal("Core/Extensions/DataPack.cs", Best("datap"));

        // Las letras marcadas son las del nombre.
        Assert.Equal([0, 6], FuzzyMatch.Match("ep", "Console/EditorPane.cs")!.NameHits);
        // Con «/», mira la ruta completa.
        Assert.NotNull(FuzzyMatch.Match("core/dp", "Core/Extensions/DataPack.cs"));
        Assert.Null(FuzzyMatch.Match("console/dp", "Core/Extensions/DataPack.cs"));
    }

    [Fact]
    public void DosPuntosYUnNumeroEsLaLinea()
    {
        Assert.Equal(("EditorPane", 40), EditorPane.SplitLine("EditorPane:40"));
        Assert.Equal(("EditorPane", (int?)null), EditorPane.SplitLine("EditorPane:"));
        Assert.Equal(("C:\\Users\\a.cs", (int?)null), EditorPane.SplitLine("C:\\Users\\a.cs"));
        Assert.Equal(("C:\\Users\\a.cs", 7), EditorPane.SplitLine("C:\\Users\\a.cs:7"));
        Assert.Equal(("", (int?)null), EditorPane.SplitLine("  "));
    }

    // ── Buscar en los archivos ──────────────────────────────────────────────────────────────

    [Fact]
    public void BuscarEnLosArchivosConSusOpciones()
    {
        using var dir = new TempDir();
        dir.Write("Console/EditorPane.cs", "void Open(string path)\n{\n    Reopen(path); // open\n}");
        dir.Write("Core/TextFiles.cs", "static class TextFiles { void Open() { } }");
        dir.Write("docs/manual.md", "Open abre el archivo.");
        File.WriteAllBytes(dir["imagen.png"], [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00, 0x4F, 0x70, 0x65, 0x6E]);
        var files = new[] { "Console/EditorPane.cs", "Core/TextFiles.cs", "docs/manual.md", "imagen.png" };

        var all = FileSearch.Run(dir.Path, files, new FileSearchQuery("open")).Hits;
        Assert.Equal(4, all.Count); // líneas, sin el binario
        var third = all.Single(h => h.Path == "Console/EditorPane.cs" && h.Line == 3);
        Assert.Equal([(6, 4), (21, 4)], third.Spans); // «Reopen» y «open»

        Assert.Equal(3, FileSearch.Run(dir.Path, files, new FileSearchQuery("Open", MatchCase: true)).Hits.Count);
        var word = FileSearch.Run(dir.Path, files, new FileSearchQuery("open", WholeWord: true)).Hits;
        Assert.Equal(4, word.Count);
        Assert.Equal([(21, 4)], word.Single(h => h.Line == 3 && h.Path.StartsWith("Console")).Spans);
        Assert.Single(FileSearch.Run(dir.Path, files, new FileSearchQuery(@"class \w+Files", Regex: true)).Hits);
        Assert.Single(FileSearch.Run(dir.Path, files, new FileSearchQuery("open", Include: "*.md")).Hits);
        Assert.Equal(2, FileSearch.Run(dir.Path, files, new FileSearchQuery("open", Include: "Console/*.cs")).Hits.Count);

        Assert.Null(FileSearch.Pattern(new FileSearchQuery("(sin cerrar", Regex: true), out var problem));
        Assert.NotNull(problem);
    }

    [Fact]
    public void SoloEnEntiendeNombresCarpetasYComodines()
    {
        bool M(string pattern, string path) => Glob.Parse(pattern)!(path);
        Assert.True(M("*.cs", "Console/EditorPane.cs"));
        Assert.False(M("*.cs", "docs/a.md"));
        Assert.True(M("Console/*.cs", "Console/EditorPane.cs"));
        Assert.False(M("Console/*.cs", "Console/sub/a.cs"));
        Assert.True(M("Console/**/*.cs", "Console/sub/a.cs"));
        Assert.True(M("Console/**/*.cs", "Console/a.cs"));
        Assert.True(M("docs/", "docs/manual/editor.md"));
        Assert.True(M("Console", "Console/EditorPane.cs"));
        Assert.True(M("manual", "docs/manual/editor.md"));
        Assert.False(M("Console", "Consoles/a.cs"));
        Assert.True(M("*.md, *.json", "global.json"));
        Assert.Null(Glob.Parse("  "));
    }

    // ── Archivos ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void CrearRenombrarYMoverArchivosYCarpetas()
    {
        using var dir = new TempDir();
        var docs = ProjectFiles.Create(dir.Path, "docs", isFolder: true);
        var file = ProjectFiles.Create(dir.Path, "nota.md", isFolder: false);
        Assert.True(File.Exists(file));
        Assert.Throws<IOException>(() => ProjectFiles.Create(dir.Path, "NOTA.md", isFolder: false));
        Assert.Throws<IOException>(() => ProjectFiles.Create(dir.Path, "a:b.txt", isFolder: false));
        Assert.Throws<IOException>(() => ProjectFiles.Create(dir.Path, "con.txt", isFolder: false));

        // Las carpetas primero, cada grupo por nombre.
        Assert.Equal(["docs", "nota.md"], ProjectFiles.List(dir.Path).Select(e => e.Name));

        var renamed = ProjectFiles.Rename(file, "Nota.md"); // solo mayúsculas
        Assert.Equal("Nota.md", Path.GetFileName(Directory.GetFiles(dir.Path).Single()));
        var moved = ProjectFiles.Move(renamed, docs);
        Assert.True(File.Exists(Path.Combine(docs, "Nota.md")));
        Assert.Equal(moved, Path.Combine(docs, "Nota.md"));

        var sub = ProjectFiles.Create(docs, "sub", isFolder: true);
        Assert.Throws<IOException>(() => ProjectFiles.Move(docs, sub)); // dentro de sí misma
        var folder = ProjectFiles.Rename(docs, "Docs");
        Assert.Equal("Docs", Path.GetFileName(Directory.GetDirectories(dir.Path).Single()));
        Assert.True(File.Exists(Path.Combine(folder, "Nota.md")));

        Assert.Equal("Docs/Nota.md", ProjectFiles.Relative(dir.Path, Path.Combine(folder, "Nota.md")));
    }

    [Fact]
    public void LaPapeleraGuardaYDeshacerDevuelve()
    {
        using var dir = new TempDir();
        Trash.FolderForTests = dir["papelera"];
        try
        {
            var file = dir.Write("proyecto/a.txt", "hola");
            var item = Trash.Send(file);
            Assert.False(File.Exists(file));
            Assert.True(File.Exists(item.Stored));
            Assert.Contains("Path=", File.ReadAllText(item.Info!));

            // Otro con el mismo nombre no pisa al primero.
            dir.Write("proyecto/a.txt", "otro");
            var second = Trash.Send(file);
            Assert.NotEqual(item.Stored, second.Stored);

            Trash.Restore(item);
            Assert.Equal("hola", File.ReadAllText(file));
            Assert.False(File.Exists(item.Info!));
            Assert.Throws<IOException>(() => Trash.Restore(second)); // ya hay otro «a.txt» ahí

            var folder = dir["proyecto/carpeta"];
            dir.Write("proyecto/carpeta/b.txt", "chau");
            var three = Trash.Send(folder);
            Assert.False(Directory.Exists(folder));
            Trash.Restore(three);
            Assert.Equal("chau", File.ReadAllText(Path.Combine(folder, "b.txt")));
        }
        finally { Trash.FolderForTests = null; }
    }

    [Fact]
    public void LaRutaOriginalSaleDelIDeWindows()
    {
        const string original = @"C:\Users\ana\proyecto\nota.md";
        var name = Encoding.Unicode.GetBytes(original + "\0");
        var data = new List<byte>();
        data.AddRange(BitConverter.GetBytes(2L));
        data.AddRange(BitConverter.GetBytes(1234L));
        data.AddRange(BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()));
        data.AddRange(BitConverter.GetBytes(original.Length + 1));
        data.AddRange(name);
        Assert.Equal(original, Trash.OriginalFromInfo([.. data]));

        var v1 = new byte[24 + 520];
        BitConverter.GetBytes(1L).CopyTo(v1, 0);
        Encoding.Unicode.GetBytes(original).CopyTo(v1, 24);
        Assert.Equal(original, Trash.OriginalFromInfo(v1));
        Assert.Null(Trash.OriginalFromInfo([1, 2, 3]));
    }

    [Fact]
    public async Task SinGitSeListaTodoSaltandoLasCarpetasPesadas()
    {
        using var dir = new TempDir();
        dir.Write("src/a.cs", "");
        dir.Write("src/b/c.cs", "");
        dir.Write("node_modules/x/index.js", "");
        dir.Write("bin/Debug/app.dll", "");
        var index = await ProjectFiles.IndexAsync(dir.Path);
        Assert.Equal(["src/a.cs", "src/b/c.cs"], index);
        var all = await ProjectFiles.IndexAsync(dir.Path, ignored: true);
        Assert.Contains("node_modules/x/index.js", all);
    }

    // ── En el editor ────────────────────────────────────────────────────────────────────────

    static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        Headless.Frame(window);
    }

    static IEnumerable<TextBlock> Texts(Visual root) => root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible);

    static void WithPanel(Action<EditorPane, Window, TempDir> test) => Headless.Run(() =>
    {
        using var dir = new TempDir();
        EditorRecents.FileForTests = dir["datos/recientes.json"];
        EditorSession.FolderForTests = dir["datos/sesion"];
        EditorExplorerState.FileForTests = dir["datos/explorador.json"];
        Trash.FolderForTests = dir["datos/papelera"];
        Directory.CreateDirectory(dir["proyecto"]);
        var editor = new EditorPane();
        editor.SetInk(Ink.For(true));
        var aside = new StackPanel();
        void Header() { aside.Children.Clear(); aside.Children.Add(editor.Files.Header()); aside.Children.Add(editor.Files.Body); }
        editor.Files.HeaderChanged += Header;
        Header();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("264,*") };
        grid.Children.Add(aside);
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        var window = new Window { Width = 1300, Height = 900, Content = grid };
        window.KeyDown += (_, e) => editor.HandleKey(e);
        window.Show();
        Headless.Frame(window);
        try { test(editor, window, dir); }
        finally
        {
            window.Close();
            EditorRecents.FileForTests = null;
            EditorSession.FolderForTests = null;
            EditorExplorerState.FileForTests = null;
            Trash.FolderForTests = null;
        }
    });

    static void Click(Window window, Control control, MouseButton button = MouseButton.Left)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, button);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(point, button);
        Settle(window);
    }

    /// <summary>La fila del árbol (las de los abiertos, arriba, son botones: se pueden enfocar).</summary>
    static Control Row(Window window, string name) =>
        Texts(window).Where(t => t.Text == name)
            .Select(t => t.GetVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Padding.Left >= 6 && b.CornerRadius.TopLeft == 7))
            .First(b => b is { Focusable: false })!;

    [Fact]
    public void ElArbolMuestraLaCarpetaYAbreLosArchivos() => WithPanel((editor, window, dir) =>
    {
        dir.Write("proyecto/Console/EditorPane.cs", "class EditorPane { }");
        dir.Write("proyecto/README.md", "# Hola");
        editor.Files.SetRoot(dir["proyecto"]);
        Settle(window);
        var names = Texts(window).Select(t => t.Text).ToList();
        Assert.Contains("proyecto", names);
        Assert.Contains("Console", names);
        Assert.Contains("README.md", names);
        Assert.DoesNotContain("EditorPane.cs", names); // la carpeta está cerrada

        Click(window, Row(window, "Console"));
        Assert.Contains("EditorPane.cs", Texts(window).Select(t => t.Text));
        Click(window, Row(window, "EditorPane.cs"));
        Assert.Equal(dir["proyecto/Console/EditorPane.cs"], editor.Current?.Path);

        // Lo abierto se recuerda para la próxima vez.
        var state = EditorExplorerState.Load();
        Assert.Equal(dir["proyecto"], state.Folder);
        Assert.Contains(dir["proyecto/Console"], state.Expanded);
    });

    [Fact]
    public void F2RenombraYLaPestanaSigueAlArchivo() => WithPanel((editor, window, dir) =>
    {
        var file = dir.Write("proyecto/viejo.cs", "// hola");
        editor.Files.SetRoot(dir["proyecto"]);
        editor.Open(file);
        Settle(window);
        Click(window, Row(window, "viejo.cs"));
        editor.Files.Body.Focus();
        window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
        Settle(window);
        var box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Text == "viejo.cs");
        box.Text = "nuevo.cs";
        box.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = box });
        Settle(window);

        Assert.True(File.Exists(dir["proyecto/nuevo.cs"]));
        Assert.False(File.Exists(file));
        Assert.Equal(dir["proyecto/nuevo.cs"], editor.Current?.Path);
        Assert.Contains("nuevo.cs", Texts(window).Select(t => t.Text));
    });

    [Fact]
    public void SuprMandaALaPapeleraYCierraLaPestana() => WithPanel((editor, window, dir) =>
    {
        var file = dir.Write("proyecto/borrar.txt", "x");
        editor.Files.SetRoot(dir["proyecto"]);
        editor.Open(file);
        Settle(window);
        Click(window, Row(window, "borrar.txt"));
        editor.Files.Body.Focus();
        window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Settle(window);

        Assert.False(File.Exists(file));
        Assert.Null(editor.Current);
        Assert.Single(Directory.GetFiles(dir["datos/papelera/files"]));
        Assert.Contains(Texts(window), t => t.Text == "Deshacer");
    });

    [Fact]
    public void CtrlPOfreceLosArchivosDelProyecto() => WithPanel((editor, window, dir) =>
    {
        dir.Write("proyecto/Console/EditorPane.cs", "");
        dir.Write("proyecto/Console/EditorPane.Find.cs", "");
        dir.Write("proyecto/Core/Trash.cs", "");
        editor.Files.SetRoot(dir["proyecto"]);
        // La lista de archivos se arma en segundo plano; aquí se le da hecha (esperarla aquí correría otras pruebas a la vez).
        editor.Files.UseIndex(["Console/EditorPane.cs", "Console/EditorPane.Find.cs", "Core/Trash.cs"]);
        window.KeyPress(Key.P, RawInputModifiers.Control, PhysicalKey.P, "p");
        Settle(window);
        Assert.Equal(3, editor.QuickMatches("").Count);
        Assert.True(editor.QuickOpenVisible);
        Assert.Equal(dir["proyecto/Console/EditorPane.cs"], editor.QuickMatches("edp")[0]);
        Assert.Equal(dir["proyecto/Core/Trash.cs"], editor.QuickMatches("trash:12").Single());
    });

    [Fact]
    public void CadaTipoDeArchivoTieneSuIcono()
    {
        Assert.NotEqual(FileKinds.Of("Program.cs").Glyph, FileKinds.Of("datos.json").Glyph);
        Assert.NotEqual(FileKinds.Of("Program.cs").Light, FileKinds.Of("app.ts").Light);
        Assert.Equal(FileKinds.Of("foto.PNG").Glyph, FileKinds.Of("logo.webp").Glyph);
        Assert.Equal(FileKinds.Of("README.md").Glyph, FileKinds.Of("notas.markdown").Glyph);
        Assert.Equal("", FileKinds.Of("sin-extension").Light); // lo desconocido, sin color
        Assert.True(FileKinds.IsImage("C:/x/Foto.JPG"));
        Assert.False(FileKinds.IsImage("dibujo.svg")); // SVG es texto: se abre como código
    }

    [Fact]
    public void LosAbiertosSeVenArribaConSusGrupos() => WithPanel((editor, window, dir) =>
    {
        var a = dir.Write("proyecto/uno.cs", "");
        var b = dir.Write("proyecto/dos.md", "");
        editor.Files.SetRoot(dir["proyecto"]);
        editor.Open(a);
        editor.Open(b);
        var group = editor.NewGroup(editor.Docs[0]);
        editor.Select(editor.Docs[1]);
        Settle(window);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); // el grupo nuevo abre su lista para el nombre
        Settle(window);
        var names = Texts(window).Select(t => t.Text).ToList();
        Assert.Contains("Abiertos", names);
        Assert.Contains(group.Name, names);
        Assert.True(names.IndexOf(group.Name) < names.IndexOf("uno.cs")); // el archivo, debajo de su grupo

        Click(window, Texts(window).First(t => t.Text == "uno.cs"));
        Assert.Equal(a, editor.Current?.Path);
    });

    [Fact]
    public void LasImagenesSeVenYNoSeTocan() => WithPanel((editor, window, dir) =>
    {
        var png = dir["proyecto/punto.png"];
        File.WriteAllBytes(png, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
        var before = File.ReadAllBytes(png);
        editor.Open(png);
        Settle(window);
        Assert.True(editor.Current?.Image);
        Assert.Equal(new PixelSize(1, 1), editor.Current?.Pixels);
        Assert.True(editor.SaveAsync(editor.Current!).Result);
        Assert.Equal(before, File.ReadAllBytes(png));
        Assert.Contains(Texts(window), t => t.Text?.StartsWith("PNG · 1 × 1 px") == true);
    });

    [Fact]
    public void LoQueNoEsTextoNoSeAbre() => WithPanel((editor, window, dir) =>
    {
        var bin = dir["proyecto/datos.bin"];
        File.WriteAllBytes(bin, [0x4D, 0x5A, 0x00, 0x00, 0x01]);
        editor.Open(bin);
        Settle(window);
        Assert.Null(editor.Current);
    });

    // ── Vista previa y el panel ─────────────────────────────────────────────────────────────

    [Fact]
    public void LaPestanaDeVistaPreviaSeReemplazaHastaQueQuedaFija() => WithPanel((editor, window, dir) =>
    {
        var a = dir.Write("proyecto/a.cs", "a");
        var b = dir.Write("proyecto/b.cs", "b");
        var c = dir.Write("proyecto/c.cs", "c");
        editor.Open(a, preview: true);
        editor.Open(b, preview: true);
        Assert.Single(editor.Docs);
        Assert.Equal(b, editor.Current?.Path);
        Assert.True(editor.Current?.Preview);

        // Abrirlo de otra forma (Ctrl+P, buscar) lo deja fijo: la próxima vista previa va al lado.
        editor.Open(b);
        Assert.False(editor.Docs[0].Preview);
        editor.Open(a, preview: true);
        Assert.Equal(2, editor.Docs.Count);

        // Escribir en la vista previa también la deja fija.
        editor.Current!.Document.Insert(0, "x");
        Settle(window);
        Assert.False(editor.Current.Preview);
        editor.Open(c, preview: true);
        Assert.Equal(3, editor.Docs.Count);
    });

    [Fact]
    public void UnClicEnElArbolAbreEnLaVistaPrevia() => WithPanel((editor, window, dir) =>
    {
        dir.Write("proyecto/uno.cs", "");
        dir.Write("proyecto/dos.cs", "");
        editor.Files.SetRoot(dir["proyecto"]);
        Settle(window);
        Click(window, Row(window, "uno.cs"));
        Assert.True(editor.Current?.Preview);
        Click(window, Row(window, "dos.cs"));
        Assert.Single(editor.Docs);
        Assert.Equal(dir["proyecto/dos.cs"], editor.Current?.Path);
    });

    [Fact]
    public void LaRutaDeArribaEmpiezaEnElProyecto()
    {
        var root = Path.Combine(Path.GetTempPath(), "proyecto");
        Assert.Equal(["docs", "manual", "editor.md"], EditorPane.CrumbParts(Path.Combine(root, "docs", "manual", "editor.md"), "editor.md", root));
        Assert.Equal(["Sin título 1"], EditorPane.CrumbParts(null, "Sin título 1", root));
        var outside = Path.Combine(Path.GetTempPath(), "otra", "nota.txt");
        Assert.Equal("nota.txt", EditorPane.CrumbParts(outside, "nota.txt", root)[^1]);
        Assert.True(EditorPane.CrumbParts(outside, "nota.txt", root).Count > 2);
    }

    [Fact]
    public void CtrlMayusVCambiaComoSeVeElMarkdown() => WithPanel((editor, window, dir) =>
    {
        editor.Open(dir.Write("proyecto/nota.md", "# Hola"));
        Settle(window);
        Assert.Equal(EditorView.Code, editor.Current?.Shown);
        window.KeyPress(Key.V, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.V, "V");
        Settle(window);
        Assert.Equal(EditorView.Split, editor.Current?.Shown);
        window.KeyPress(Key.V, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.V, "V");
        Settle(window);
        Assert.Equal(EditorView.Preview, editor.Current?.Shown);

        // El código no tiene vista previa: se avisa y sigue como código.
        editor.Open(dir.Write("proyecto/app.cs", "class A { }"));
        window.KeyPress(Key.V, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.V, "V");
        Settle(window);
        Assert.Equal(EditorView.Code, editor.Current?.Shown);
        Assert.Contains(Texts(window), t => t.Text == "La vista previa es para Markdown y HTML.");
    });

    [Fact]
    public void ElPanelRecuerdaSuLadoYSuAncho() => WithPanel((editor, window, dir) =>
    {
        var moved = 0;
        editor.Files.PlaceChanged += () => moved++;
        editor.Files.OnRight = true;
        editor.Files.OnRight = true; // ya estaba: no se avisa otra vez
        Assert.Equal(1, moved);
        editor.Files.PanelWidth = 9999;
        Assert.Equal(EditorFiles.MaxWidth, editor.Files.PanelWidth);
        var state = EditorExplorerState.Load();
        Assert.True(state.Right);
        Assert.Equal(EditorFiles.MaxWidth, state.Width);
    });
}
