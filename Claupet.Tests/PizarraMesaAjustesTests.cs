using System.Text.Json;
using Avalonia;
using Visual = Avalonia.Visual;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using A = Avalonia.Controls;

namespace Claupet.Tests;

/// <summary>
/// Arreglos de la pizarra y la mesa de Canvas: la Pizarra del proyecto con su nombre (y sin duplicarse), la salida de una
/// mesa vacía, el micrófono de la barra de la mesa y el ajuste que apaga la pizarra y la mesa.
/// </summary>
public class PizarraMesaAjustesTests
{
    static Dictionary<string, string> Table(string id)
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream($"idiomas/{id}.json");
        Assert.NotNull(stream);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream!)!;
    }

    // ── La Pizarra del proyecto ─────────────────────────────────────────────────────────────

    [Fact]
    public void La_pizarra_del_proyecto_se_llama_asi_traducida_y_sus_pasos_tambien()
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir["canvas"]);
        var project = dir["proyecto"];
        Directory.CreateDirectory(project);

        Assert.Equal(L.T("Pizarra del proyecto · {0}", "proyecto"), SessionTools.BoardTitle(project));
        var board = SessionTools.Board(store, project, "Codex");
        Assert.Equal("Pizarra del proyecto · proyecto", board.Title); // las pruebas corren en español
        Assert.Equal(L.T("Notas"), board.Sections[0].Title);

        // Sus pasos en la Terminal ya no se confunden con los de la pizarra de dibujo.
        var read = McpSteps.Label(CanvasMcp.Name, "board_read");
        var add = McpSteps.Label(CanvasMcp.Name, "board_add");
        Assert.Equal((L.T("leyendo la pizarra del proyecto"), L.T("leyó la pizarra del proyecto")), (read.Running, read.Done));
        Assert.Equal((L.T("anotando en la pizarra del proyecto"), L.T("anotó en la pizarra del proyecto")), (add.Running, add.Done));
        Assert.Equal("leyendo la pizarra del proyecto", read.Running);

        // Cada texto nuevo tiene su traducción (LanguageTests compara los demás idiomas con el inglés).
        var english = Table("en");
        foreach (var key in new[]
        {
            "Pizarra del proyecto · {0}", "Notas",
            "Lo que comparten las sesiones de este proyecto: decisiones, acuerdos y lo que falta. Cada nota dice quién la dejó y cuándo.",
            "leyendo la pizarra del proyecto", "leyó la pizarra del proyecto", "anotando en la pizarra del proyecto", "anotó en la pizarra del proyecto",
        })
            Assert.True(english.ContainsKey(key), $"falta en en.json: «{key}»");
    }

    [Fact]
    public void La_pizarra_del_proyecto_de_antes_o_creada_en_otro_idioma_no_se_duplica()
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir["canvas"]);
        var notes = new CanvasOp("insert", Kind: CanvasKinds.Markdown, Title: "Notas", Content: "Usamos JWT.");

        // La de antes, con su título viejo: se sigue usando.
        var old = dir["viejo"];
        Directory.CreateDirectory(old);
        var before = store.Create("Pizarra · viejo", "Codex", [notes], old);
        Assert.Equal(before.Id, SessionTools.Board(store, old, "Claude Code").Id);

        // Una creada con la app en inglés: también.
        var english = dir["ingles"];
        Directory.CreateDirectory(english);
        var title = string.Format(System.Globalization.CultureInfo.InvariantCulture, Table("en")["Pizarra del proyecto · {0}"], "ingles");
        var other = store.Create(title, "Codex", [notes], english);
        Assert.Equal(other.Id, SessionTools.Board(store, english, "Claude Code").Id);

        Assert.Equal(2, store.List().Count);
    }

    [Fact]
    public void La_pizarra_del_proyecto_de_antes_toma_el_nombre_nuevo_sin_perder_sus_notas()
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir["canvas"]);
        var project = dir["claupet"];
        Directory.CreateDirectory(project);
        var before = store.Create("Pizarra · claupet", "Codex", [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Title: "Notas", Content: "- **Codex** · Usamos JWT.")], project);

        // La primera vez que se usa, se renombra en el idioma de la app; es la misma, con sus notas.
        var board = SessionTools.Board(store, project, "Claude Code");
        Assert.Equal(before.Id, board.Id);
        Assert.Equal(SessionTools.BoardTitle(project), board.Title);
        Assert.Equal("Pizarra del proyecto · claupet", store.Load(before.Id)!.Title);
        Assert.Contains("Usamos JWT.", store.Load(before.Id)!.Sections[0].Content);

        // Las siguientes ya no la tocan (no suma versiones) y no se crea otra.
        var version = store.Load(before.Id)!.Version;
        Assert.Equal(before.Id, SessionTools.Board(store, project, "Codex").Id);
        Assert.Equal(version, store.Load(before.Id)!.Version);
        Assert.Single(store.List());
    }

    // ── La mesa vacía ───────────────────────────────────────────────────────────────────────

    static (CanvasPane Pane, A.Window Window) Open(CanvasStore store, CanvasSessions? sessions = null)
    {
        var terminal = new TerminalPane();
        terminal.SetInk(Ink.For(true));
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), store, sessions: sessions);
        pane.SetInk(Ink.For(true));
        var window = new A.Window { Width = 1400, Height = 820, Content = pane };
        window.Show();
        Headless.Frame(window);
        return (pane, window);
    }

    static void Close(CanvasPane pane, A.Window window)
    {
        pane.Close();
        window.Close();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    static IEnumerable<A.Border> Buttons(Visual root, string tip) =>
        root.GetVisualDescendants().OfType<A.Border>().Where(b => A.ToolTip.GetTip(b) as string == tip && b.IsEffectivelyVisible);

    static void Click(A.Window window, string tip)
    {
        var button = Buttons(window, tip).First();
        var center = button.TranslatePoint(new Avalonia.Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Headless.Frame(window);
    }

    [Fact]
    public void Una_mesa_de_trabajo_vacia_no_se_queda_sin_salida() => Headless.Run(() =>
    {
        if (!CanvasLivePage.Available) return; // la mesa vive en WebView2 (Windows)
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var desk = store.Create(null, CanvasJson.User, type: CanvasTypes.Desk);
        var (pane, window) = Open(store);
        var listed = 0;
        pane.ListToggled += () => listed++;

        pane.Select(desk.Id);
        Headless.Frame(window);
        Assert.True(pane.InMesa);
        // En una mesa de trabajo no hay documento al que volver: ese botón no está, y sí el de la lista de canvas.
        Assert.Empty(Buttons(window, L.T("Volver al documento")));
        Click(window, L.T("Lista"));
        Assert.Equal(1, listed);

        // Si igual se sale (otro camino), el documento vacío tiene cómo volver a la mesa.
        pane.LeaveMesa();
        Headless.Frame(window);
        Assert.False(pane.InMesa);
        Click(window, L.T("Mesa de diseño"));
        Assert.True(pane.InMesa);
        Close(pane, window);
    });

    [Fact]
    public void La_mesa_de_un_documento_con_pantallas_sigue_volviendo_al_documento() => Headless.Run(() =>
    {
        if (!CanvasLivePage.Available) return;
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var doc = store.Create("Landing", CanvasJson.User,
            [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Notas"), new CanvasOp("insert", Kind: CanvasKinds.Html, Content: "<h1>Hola</h1>", Title: "Inicio")]);
        var (pane, window) = Open(store);
        pane.Select(doc.Id);
        Headless.Frame(window);
        Assert.False(pane.InMesa);
        pane.EnterMesa();
        Headless.Frame(window);
        Assert.True(pane.InMesa);
        Click(window, L.T("Volver al documento"));
        Assert.False(pane.InMesa);
        Close(pane, window);
    });

    // ── El micrófono de la barra de la mesa ─────────────────────────────────────────────────

    static ConsoleMessage Voice(int token, string? value = null) =>
        new() { Type = ConsoleLink.ChatVoice, Key = ConsoleLink.BoardVoice, Token = token, Value = value };

    static List<string?> Texts(Visual root) =>
        [.. root.GetVisualDescendants().OfType<A.TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)];

    [Fact]
    public void Lo_oido_con_el_microfono_de_la_mesa_queda_en_su_caja_sin_enviarse() => Headless.Run(() =>
    {
        if (!CanvasLivePage.Available) return;
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var desk = store.Create(null, CanvasJson.User, type: CanvasTypes.Desk);
        var agent = new TerminalAgent(new AgentOptions(dir.Path), _ => { });
        var session = new CanvasSession(agent, "Claude Code", dir.Path, "mesa");
        var sessions = new CanvasSessions(() => [session], _ => null, _ => { });
        var (pane, window) = Open(store, sessions);
        var sent = new List<ConsoleMessage>();
        pane.ToTray = message =>
        {
            sent.Add(message);
            return true;
        };
        pane.Select(desk.Id);
        Headless.Frame(window);
        Assert.True(pane.InMesa);
        var input = window.GetVisualDescendants().OfType<A.TextBox>().Single(t => t.AcceptsReturn);
        input.Text = "Agrega un botón";

        // El micrófono de la barra le pide a la bandeja el mismo de la pizarra.
        Click(window, L.T("Hablar"));
        var asked = Assert.Single(sent);
        Assert.Equal((ConsoleLink.ChatMic, ConsoleLink.BoardVoice), (asked.Type, asked.Key));

        // Mientras escucha: el botón para terminar y, encima de la barra, lo que va entendiendo.
        pane.Voice(Voice(ConsoleLink.VoiceListening));
        Headless.Frame(window);
        Assert.NotEmpty(Buttons(window, L.T("Terminar")));
        Assert.Contains(L.T("Escuchando…"), Texts(window));
        pane.Voice(Voice(ConsoleLink.VoicePartial, "y otro de cerrar"));
        Headless.Frame(window);
        Assert.Contains("«y otro de cerrar»", Texts(window));
        pane.Voice(Voice(ConsoleLink.VoiceConverting));
        pane.Voice(Voice(ConsoleLink.VoiceHeard, " y otro de cerrar "));
        Headless.Frame(window);

        // Lo oído se suma a lo escrito, en la misma caja, y no se le manda nada a la sesión.
        Assert.Same(input, window.GetVisualDescendants().OfType<A.TextBox>().Single(t => t.AcceptsReturn));
        Assert.Equal("Agrega un botón y otro de cerrar", input.Text);
        Assert.Empty(agent.Transcript.Blocks);
        Assert.NotEmpty(Buttons(window, L.T("Hablar")));
        Assert.DoesNotContain("«y otro de cerrar»", Texts(window));

        // Si no entendió nada, lo dice sin tocar lo escrito.
        pane.Voice(Voice(ConsoleLink.VoiceListening));
        pane.Voice(Voice(ConsoleLink.VoiceHeard, ""));
        Headless.Frame(window);
        Assert.Contains(L.T("No se entendió nada. Pruebe otra vez, más cerca del micrófono."), Texts(window));
        Assert.Equal("Agrega un botón y otro de cerrar", input.Text);

        // Sin la bandeja, avisa en la barra.
        pane.ToTray = _ => false;
        Click(window, L.T("Hablar"));
        Assert.Contains(L.T("El micrófono es de Claupet en la bandeja, y no está abierto."), Texts(window));
        Close(pane, window);
    });

    // ── El ajuste para apagar la pizarra y la mesa ──────────────────────────────────────────

    [Fact]
    public void El_ajuste_de_la_pizarra_viene_encendido_y_se_guarda()
    {
        using var dir = new TempDir();
        var file = dir["console-canvas.json"];
        Assert.True(CanvasOptions.Load(file).Boards); // sin archivo, encendida

        new CanvasOptions { Boards = false }.Save(file);
        Assert.False(CanvasOptions.Load(file).Boards);

        File.WriteAllText(file, "{ roto");
        Assert.True(CanvasOptions.Load(file).Boards); // un archivo roto no la apaga
    }

    [Fact]
    public void Ajustes_tiene_la_seccion_Canvas_con_su_interruptor()
    {
        var tray = SettingsPages.Build(new SettingsState());
        var pages = new CanvasOptions { Boards = false }.With(tray);
        var canvas = pages[^1];
        Assert.Equal((CanvasOptions.Page, "Canvas"), (canvas.Id, canvas.Title));
        var row = canvas.Rows.Single(r => r.Kind == RowKind.Switch);
        Assert.Equal((CanvasOptions.BoardsKey, false, RowPlace.Console), (row.Key, row.On, row.Place));
        Assert.Equal(tray.Count + 1, pages.Count);
        // Rehecha con lo de ahora, sigue siendo una sola.
        Assert.Single(new CanvasOptions().With(pages), p => p.Id == CanvasOptions.Page);
        Assert.True(new CanvasOptions().With(pages)[^1].Rows.Single(r => r.Kind == RowKind.Switch).On);
    }

    [Fact]
    public void Con_la_pizarra_apagada_sus_herramientas_se_lo_dicen_al_agente()
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir["canvas"]);
        var project = dir["proyecto"];
        Directory.CreateDirectory(project);
        var board = store.Create(null, "Codex", type: CanvasTypes.Board);
        var on = false;
        var server = new CanvasMcp.Server(store, "Codex", project) { BoardsEnabled = () => on };

        JsonElement Call(string tool, object args)
        {
            var reply = server.Handle(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments = args } }))!;
            return JsonDocument.Parse(reply).RootElement.GetProperty("result");
        }

        foreach (var tool in BoardTools.Names)
        {
            var result = Call(tool, new { canvas = board.Id });
            Assert.True(result.GetProperty("isError").GetBoolean(), tool);
            Assert.Contains("turned off", result.GetProperty("content")[0].GetProperty("text").GetString());
        }
        // La pizarra del proyecto (las notas entre sesiones) es otra cosa: sigue andando.
        Assert.False(Call("board_read", new { }).GetProperty("isError").GetBoolean());

        // Encendida otra vez (sin reiniciar al agente): board_view vuelve a mirar la pizarra.
        on = true;
        Assert.False(Call("board_view", new { canvas = board.Id }).GetProperty("isError").GetBoolean());
    }

    [Fact]
    public void Con_la_pizarra_apagada_Canvas_no_ofrece_ni_pizarra_ni_mesa() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var doc = store.Create("Notas", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Hola")]);
        var (pane, window) = Open(store);
        pane.Select(doc.Id);
        Headless.Frame(window);

        // Ctrl+K: cada vez cierra la de antes y abre otra.
        List<string?> Palette()
        {
            pane.HandleKey(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Key.K, KeyModifiers = KeyModifiers.Control });
            Headless.Frame(window);
            return Texts(window);
        }

        // Encendida (lo de siempre): Ctrl+K ofrece crearlas e insertarlas.
        var shown = Palette();
        Assert.Contains(L.T("Pizarra nueva"), shown);
        Assert.Contains("+ " + L.T("Mesa de trabajo nueva"), shown);

        // Apagada: ni crearlas ni insertarlas.
        pane.BoardsEnabled = false;
        shown = Palette();
        Assert.Contains(L.T("Canvas nuevo"), shown);
        Assert.DoesNotContain(shown, t => t is not null && (t.Contains(L.T("Pizarra nueva")) || t.Contains(L.T("Mesa de trabajo nueva"))));

        // El «+» de la lista, con un solo tipo, crea el documento directo.
        pane.NewMenu(pane);
        Headless.Frame(window);
        Assert.Equal(2, store.List().Count);
        Assert.All(store.List(), c => Assert.Equal(CanvasTypes.Document, c.Type));
        Close(pane, window);
    });

    [Fact]
    public void Con_la_pizarra_apagada_canvas_create_no_crea_pizarras_ni_mesas()
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir["canvas"]);
        var server = new CanvasMcp.Server(store, "Codex", dir.Path) { BoardsEnabled = () => false };

        JsonElement Create(string type)
        {
            var reply = server.Handle(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0", id = 1, method = "tools/call",
                @params = new { name = "canvas_create", arguments = new { title = "Prueba", type, open = false } },
            }))!;
            return JsonDocument.Parse(reply).RootElement.GetProperty("result");
        }

        foreach (var type in new[] { CanvasTypes.Board, CanvasTypes.Desk })
        {
            var result = Create(type);
            Assert.True(result.GetProperty("isError").GetBoolean(), type);
            var text = result.GetProperty("content")[0].GetProperty("text").GetString();
            Assert.Contains("turned off", text);
            Assert.Contains("Settings › Canvas", text); // dónde se enciende
        }
        Assert.Empty(store.List());

        // Un documento se sigue creando.
        Assert.False(Create(CanvasTypes.Document).GetProperty("isError").GetBoolean());
        Assert.Single(store.List());
    }

    [Fact]
    public void Con_la_pizarra_apagada_no_se_insertan_secciones_de_pizarra()
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir["canvas"]);
        var doc = store.Create("Notas", CanvasJson.User,
            [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Hola"), new CanvasOp("insert", Kind: CanvasKinds.Board, Content: CanvasBoard.Empty)]);
        var on = false;
        var server = new CanvasMcp.Server(store, "Codex", dir.Path) { BoardsEnabled = () => on };

        JsonElement Call(string tool, object args)
        {
            var reply = server.Handle(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments = args } }))!;
            return JsonDocument.Parse(reply).RootElement.GetProperty("result");
        }

        void Refused(JsonElement result)
        {
            Assert.True(result.GetProperty("isError").GetBoolean());
            var text = result.GetProperty("content")[0].GetProperty("text").GetString();
            Assert.Equal(CanvasOptions.BoardsOffCreate, text); // el mismo error que canvas_create con tipo pizarra o mesa
        }

        // canvas_edit: ni insertar una pizarra ni cambiar otra sección a pizarra.
        Refused(Call("canvas_edit", new { id = doc.Id, ops = new object[] { new { op = "insert", kind = CanvasKinds.Board, content = CanvasBoard.Empty } } }));
        Refused(Call("canvas_edit", new { id = doc.Id, ops = new object[] { new { op = "replace", id = "s1", kind = CanvasKinds.Board, content = CanvasBoard.Empty } } }));
        var now = store.Load(doc.Id)!;
        Assert.Equal(doc.Version, now.Version);
        Assert.Equal([CanvasKinds.Markdown, CanvasKinds.Board], now.Sections.Select(s => s.Kind));

        // canvas_create: tampoco dentro de las secciones de un documento.
        Refused(Call("canvas_create", new { title = "Otro", open = false, sections = new object[] { new { kind = CanvasKinds.Board, content = CanvasBoard.Empty } } }));
        Assert.Single(store.List());

        // Lo que ya existe no se toca: el resto del documento se sigue editando y su pizarra sigue ahí.
        Assert.False(Call("canvas_edit", new { id = doc.Id, ops = new object[] { new { op = "insert", kind = CanvasKinds.Markdown, content = "Más" } } })
            .GetProperty("isError").GetBoolean());
        Assert.Contains(store.Load(doc.Id)!.Sections, s => s.Kind == CanvasKinds.Board);

        // Encendida, se vuelve a poder.
        on = true;
        Assert.False(Call("canvas_edit", new { id = doc.Id, ops = new object[] { new { op = "insert", kind = CanvasKinds.Board, content = CanvasBoard.Empty } } })
            .GetProperty("isError").GetBoolean());
    }

    static bool HasLivePage(Visual root) => root.GetVisualDescendants().OfType<CanvasLivePage>().Any(p => p.IsEffectivelyVisible);

    static bool HasAskBox(Visual root) => root.GetVisualDescendants().OfType<A.TextBox>().Any(t => t.AcceptsReturn && t.IsEffectivelyVisible);

    [Fact]
    public void Con_la_pizarra_apagada_una_pizarra_muestra_el_aviso_y_Encender_la_enciende() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var board = store.Create("Ideas", CanvasJson.User, type: CanvasTypes.Board);
        var agent = new TerminalAgent(new AgentOptions(dir.Path), _ => { });
        var sessions = new CanvasSessions(() => [new CanvasSession(agent, "Claude Code", dir.Path, "pizarra")], _ => null, _ => { });
        var (pane, window) = Open(store, sessions);
        pane.BoardsEnabled = false;
        pane.Select(board.Id);
        Headless.Frame(window);

        // El aviso centrado, sin la página viva ni la barra para pedir.
        Assert.Contains(L.T("La pizarra está apagada en Ajustes › Canvas"), Texts(window));
        Assert.False(HasLivePage(window));
        Assert.False(HasAskBox(window));

        // «Encender» la enciende ahí mismo (la Console lo guarda en Ajustes).
        Click(window, L.T("Encender"));
        Assert.True(pane.BoardsEnabled);
        Assert.DoesNotContain(L.T("La pizarra está apagada en Ajustes › Canvas"), Texts(window));
        if (CanvasLivePage.Available) Assert.True(HasLivePage(window));
        Close(pane, window);
    });

    [Fact]
    public void Con_la_pizarra_apagada_las_pizarras_de_un_documento_muestran_el_aviso() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var inserted = store.Create("Ideas", CanvasJson.User, type: CanvasTypes.Board);
        var doc = store.Create("Notas", CanvasJson.User,
        [
            new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Hola"),
            new CanvasOp("insert", Kind: CanvasKinds.Board, Content: CanvasBoard.Empty),
            new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: inserted.Id),
        ]);
        var (pane, window) = Open(store);
        pane.Select(doc.Id);
        Headless.Frame(window);
        pane.BoardsEnabled = false;
        Headless.Frame(window);

        // La suya y la insertada: el aviso, sin páginas vivas; el documento se sigue viendo (con su «Abrir» de la insertada).
        Assert.Equal(2, Texts(window).Count(t => t == L.T("La pizarra está apagada en Ajustes › Canvas")));
        Assert.False(HasLivePage(window));
        Assert.Contains(window.GetVisualDescendants().OfType<A.Border>(), b => Avalonia.Automation.AutomationProperties.GetName(b) == L.T("Abrir") && b.IsEffectivelyVisible);
        Close(pane, window);
    });

    [Fact]
    public void Con_la_pizarra_apagada_la_mesa_no_se_abre_ni_se_ofrece() => Headless.Run(() =>
    {
        if (!CanvasLivePage.Available) return; // la mesa vive en WebView2 (Windows)
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var desk = store.Create(null, CanvasJson.User, type: CanvasTypes.Desk);
        var screens = store.Create("Landing", CanvasJson.User,
            [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Notas"), new CanvasOp("insert", Kind: CanvasKinds.Html, Content: "<h1>Hola</h1>", Title: "Inicio")]);
        var (pane, window) = Open(store);

        // Una mesa de trabajo abierta: al apagarla, sale de la mesa y muestra el aviso.
        pane.Select(desk.Id);
        Headless.Frame(window);
        Assert.True(pane.InMesa);
        pane.BoardsEnabled = false;
        Headless.Frame(window);
        Assert.False(pane.InMesa);
        Assert.Contains(L.T("La pizarra está apagada en Ajustes › Canvas"), Texts(window));
        Assert.Empty(Buttons(window, L.T("Mesa de diseño")));

        // Un documento con pantallas no ofrece la mesa de diseño.
        pane.Select(screens.Id);
        Headless.Frame(window);
        Assert.Empty(Buttons(window, L.T("Mesa de diseño")));

        // Volver a la mesa apagada: el aviso; «Encender» la abre.
        pane.Select(desk.Id);
        Headless.Frame(window);
        Assert.False(pane.InMesa);
        Click(window, L.T("Encender"));
        Assert.True(pane.InMesa);
        Close(pane, window);
    });
}
