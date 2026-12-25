using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Point = Avalonia.Point;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;

namespace Claupet.Tests;

/// <summary>
/// La página de la pizarra, del lado de la Console: sus textos (traducidos por la app, una sola fuente), la marca para que
/// la insertada en un documento no ponga su cabecera, quién hizo lo último (Ctrl+Z deshace lo de la IA), la respuesta al
/// guardar (pasar de 4 MB no pierde trabajo en silencio) y un solo lugar para pedir en la pizarra entera.
/// </summary>
public sealed class CanvasBoardPageTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "claupet-pizarra-pagina-" + Guid.NewGuid().ToString("N"));
    readonly CanvasStore _store;

    public CanvasBoardPageTests() => _store = new CanvasStore(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    static readonly CanvasDesk.Theme Dark = new("rgba(38,38,36,1)", "rgba(47,47,44,1)", "rgba(47,47,44,1)", "rgba(58,58,55,1)", "rgba(255,255,255,0.071)",
        "rgba(245,244,239,1)", "rgba(191,189,181,1)", "rgba(154,152,143,1)", "rgba(217,119,87,1)", "rgba(245,244,239,0.17)", Dark: true);

    /// <summary>La configuración que lleva la página (el JSON de su guion «cfg»).</summary>
    static JsonObject Cfg(string html)
    {
        const string start = "<script type=\"application/json\" id=\"cfg\">";
        var from = html.IndexOf(start, StringComparison.Ordinal) + start.Length;
        var to = html.IndexOf("</script>", from, StringComparison.Ordinal);
        return JsonNode.Parse(html[from..to])!.AsObject();
    }

    static Dictionary<string, string> Table(string id)
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream($"idiomas/{id}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    static Func<string, string> In(string id)
    {
        if (id == "es") return text => text;
        var table = Table(id);
        return text => table.TryGetValue(text, out var translated) ? translated : text;
    }

    // ── Los textos ───────────────────────────────────────────────────────────────────────

    /// <summary>Cada texto de la página está en los archivos de idioma (LanguageTests revisa que estén en todos).</summary>
    [Fact]
    public void CadaTextoDeLaPaginaEstaTraducido()
    {
        var asked = new List<string>();
        CanvasExport.BoardTexts(text => { asked.Add(text); return text; });
        var english = Table("en");
        var missing = asked.Where(text => !english.ContainsKey(text)).ToList();
        Assert.True(missing.Count == 0, "sin traducir: " + string.Join(" | ", missing));
    }

    public static TheoryData<string> Languages() => new(L.Choices.Select(c => c.Id));

    [Theory]
    [MemberData(nameof(Languages))]
    public void LaPaginaLlevaSusTextosEnElIdiomaDeLaApp(string id)
    {
        var t = In(id);
        var cfg = Cfg(CanvasExport.LiveBoard(id, Dark, "#1E1E1C", full: true, translate: t));
        Assert.Equal(id, cfg["lang"]!.GetValue<string>());
        var text = cfg["text"]!.AsObject();
        Assert.Equal(t("Pizarra"), text["board"]!.GetValue<string>());
        Assert.Equal(t("Rectángulo"), text["tools"]!["rectangle"]!.GetValue<string>());
        Assert.Equal(t("{0} dibuja allá"), text["away"]!.GetValue<string>());
        // El aviso de 4 MB lleva el máximo de verdad (el de CanvasEngine), no uno escrito a mano.
        Assert.Contains((CanvasEngine.MaxContent >> 20).ToString(System.Globalization.CultureInfo.InvariantCulture), text["tooBig"]!.GetValue<string>());
        // Los pedidos al agente van en el idioma de la persona, con el nombre de la herramienta tal cual.
        Assert.Contains("board_present", text["explainPrompt"]!.GetValue<string>());
        if (id != "es") Assert.NotEqual("Explícame lo seleccionado paso a paso en la pizarra (board_present): qué es, cómo se relaciona con lo demás y qué le falta.",
            text["explainPrompt"]!.GetValue<string>());
    }

    /// <summary>Dejar de dibujar es «Done» y salir de la explicación es «Exit», sin tocar las frases que se usan en otros lugares.</summary>
    [Fact]
    public void EnInglesLosBotonesDicenDoneYExit()
    {
        var text = Cfg(CanvasExport.LiveBoard("en", Dark, "#1E1E1C", full: false, translate: In("en")))["text"]!.AsObject();
        Assert.Equal("Done", text["done"]!.GetValue<string>());
        Assert.Equal("Exit", text["exit"]!.GetValue<string>());
        Assert.Equal("OK", Table("en")["Listo"]);
        Assert.Equal("Quit", Table("en")["Salir"]);
    }

    [Fact]
    public void LosTextosNoCierranElGuionDeLaPagina()
    {
        var html = CanvasExport.LiveBoard("es", Dark, "#1E1E1C", full: false, translate: text => text + "</script><script>alert(1)</script>");
        // Solo los tres guiones de la página: la configuración, la ruta de las fuentes y Excalidraw.
        Assert.Equal(3, html.Split("<script", StringSplitOptions.None).Length - 1);
        Assert.EndsWith("</script><script>alert(1)</script>", Cfg(html)["text"]!["board"]!.GetValue<string>());
    }

    /// <summary>
    /// Las páginas de prueba de la pizarra (npm test) usan prueba/textos.json: tiene que ser lo que manda la Console en
    /// español. Si cambia un texto, se cambia también ahí.
    /// </summary>
    [Fact]
    public void LaPaginaDePruebaTieneLosTextosDeLaApp()
    {
        var expected = JsonSerializer.SerializeToNode(CanvasExport.BoardTexts(text => text))!;
        var fixture = JsonNode.Parse(Repo.File("Console/Pizarra/web/prueba/textos.json"))!;
        Assert.True(JsonNode.DeepEquals(expected, fixture),
            "Console/Pizarra/web/prueba/textos.json no es lo que manda la Console; debería ser:\n" + expected.ToJsonString(new JsonSerializerOptions
            { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public void InsertadaEnUnDocumentoLaPaginaNoPoneSuCabecera()
    {
        Assert.True(Cfg(CanvasExport.LiveBoard("es", Dark, "#1E1E1C", full: false))["head"]!.GetValue<bool>());
        Assert.False(Cfg(CanvasExport.LiveBoard("es", Dark, "#1E1E1C", full: false, head: false))["head"]!.GetValue<bool>());
        // A pantalla completa no hay cabecera que sacar.
        Assert.True(Cfg(CanvasExport.LiveBoard("es", Dark, "#1E1E1C", full: true, head: false))["head"]!.GetValue<bool>());
    }

    // ── Quién hizo lo último (Ctrl+Z) ────────────────────────────────────────────────────

    [Fact]
    public void LoUltimoDeLaPizarraEsDeUnAgenteODeLaPersona()
    {
        var doc = _store.Create("Notas", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Board), new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Hola")]);
        Assert.False(CanvasBoard.LastByAgent(doc, "s1"));
        doc = _store.UpdateBoard(doc.Id, "s1", content => CanvasBoardScene.Draw(content, [new CanvasBoardScene.Piece("rectangle", Text: "Pago")], "Claude Code").Content, "Claude Code")!.Doc;
        Assert.True(CanvasBoard.LastByAgent(doc, "s1"));
        // Lo que cambia otra sección no cuenta.
        doc = _store.Apply(doc.Id, [new CanvasOp("edit", Id: "s2", Find: "Hola", Replace: "Hola de nuevo")], CanvasJson.User).Doc;
        Assert.True(CanvasBoard.LastByAgent(doc, "s1"));
        // La persona dibuja (o deshace lo de la IA, que se guarda como suyo): ya no.
        var scene = JsonNode.Parse(doc.Section("s1")!.Content)!;
        scene["elements"]!.AsArray().Add(JsonNode.Parse(Rect("mio")));
        var saved = CanvasBoard.SaveDrawn(_store, doc.Id, "s1", scene.ToJsonString(), "");
        Assert.True(saved.Ok);
        Assert.NotNull(saved.Applied);
        Assert.False(CanvasBoard.LastByAgent(saved.Applied!.Doc, "s1"));
    }

    // ── Guardar: pasar de 4 MB no pierde trabajo en silencio ─────────────────────────────

    static string Rect(string id, int version = 1) =>
        $$"""{"id":"{{id}}","type":"rectangle","x":0,"y":0,"width":10,"height":10,"version":{{version}},"versionNonce":1}""";

    [Fact]
    public void LoQueSePuedeGuardarSeGuardaYLaPaginaLoSabe()
    {
        var doc = _store.Create("Pizarra", CanvasJson.User, type: CanvasTypes.Board);
        var section = doc.Sections.First(s => s.Kind == CanvasKinds.Board).Id;
        var scene = $$$"""{"type":"excalidraw","version":2,"source":"claupet","elements":[{{{Rect("a")}}}],"appState":{},"files":{}}""";
        var saved = CanvasBoard.SaveDrawn(_store, doc.Id, section, scene, "");
        Assert.True(saved.Ok);
        Assert.Equal(doc.Version + 1, saved.Applied!.Doc.Version);
        using var reply = JsonDocument.Parse(saved.Reply);
        Assert.Equal("saved", reply.RootElement.GetProperty("t").GetString());
        Assert.True(reply.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(JsonValueKind.Null, reply.RootElement.GetProperty("reason").ValueKind);
        // Lo mismo otra vez no cambia nada, y también vale como guardado.
        var again = CanvasBoard.SaveDrawn(_store, doc.Id, section, scene, "");
        Assert.True(again.Ok);
        Assert.Null(again.Applied);
    }

    [Fact]
    public void PasarDe4MBNoSeGuardaYLaPaginaLoSabe()
    {
        var doc = _store.Create("Pizarra", CanvasJson.User, type: CanvasTypes.Board);
        var section = doc.Sections.First(s => s.Kind == CanvasKinds.Board).Id;
        // Una imagen que sola pasa del máximo de una sección.
        var image = CanvasBoard.PreviewPrefix + new string('A', CanvasEngine.MaxContent);
        var scene = """{"type":"excalidraw","version":2,"source":"claupet","elements":[""" + Rect("a")
            + """],"appState":{},"files":{"f":{"id":"f","mimeType":"image/png","dataURL":""" + "\"" + image + "\"}}}";
        var saved = CanvasBoard.SaveDrawn(_store, doc.Id, section, scene, "");
        Assert.False(saved.Ok);
        Assert.True(saved.TooBig);
        Assert.Null(saved.Applied);
        // No se guardó nada: la pizarra sigue como estaba.
        var now = _store.Load(doc.Id)!;
        Assert.Equal(doc.Version, now.Version);
        Assert.Equal(0, CanvasBoard.Count(now.Section(section)!.Content));
        using var reply = JsonDocument.Parse(saved.Reply);
        Assert.False(reply.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("size", reply.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public void ConOtroErrorLaPaginaSabeCual()
    {
        var saved = CanvasBoard.SaveDrawn(_store, "no-existe", "s1", CanvasBoard.Empty, "");
        Assert.False(saved.Ok);
        Assert.False(saved.TooBig);
        using var reply = JsonDocument.Parse(saved.Reply);
        Assert.Equal("error", reply.RootElement.GetProperty("reason").GetString());
        Assert.False(string.IsNullOrWhiteSpace(reply.RootElement.GetProperty("message").GetString()));
    }

    // ── En la Console ────────────────────────────────────────────────────────────────────

    static IEnumerable<string> Texts(Visual root) =>
        root.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text ?? "");

    static IEnumerable<Avalonia.Controls.Border> Buttons(Visual root, string tip) =>
        root.GetVisualDescendants().OfType<Avalonia.Controls.Border>().Where(b => Avalonia.Controls.ToolTip.GetTip(b) as string == tip && b.IsEffectivelyVisible);

    static void Click(Avalonia.Controls.Window window, Avalonia.Controls.Border button)
    {
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Settle(window);
    }

    static void Settle(Avalonia.Controls.Window window)
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Headless.Frame(window);
        }
    }

    [Fact]
    public void EnLaPizarraEnteraPedirALaIAVaASuBarraYNoAlCuadroDelDocumento() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var board = store.Create("Flujo", CanvasJson.User, type: CanvasTypes.Board);
        var doc = store.Create("Informe", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "Hola")]);
        var session = new CanvasSession(new TerminalAgent(new AgentOptions(dir.Path), _ => { }), "Claude Code", dir.Path, "pizarra");
        var sessions = new CanvasSessions(() => [session], _ => null, _ => { });
        var terminal = new TerminalPane();
        terminal.SetInk(Ink.For(true));
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), store, sessions: sessions);
        pane.SetInk(Ink.For(true));
        var window = new Avalonia.Controls.Window { Width = 1400, Height = 820, Content = pane };
        window.Show();
        Settle(window);
        var ask = L.T("Pedir a la IA") + " · Ctrl+J";
        var quick = L.T("Tradúcelo al inglés");
        try
        {
            // En un documento, el botón abre el cuadro para pedir sobre el canvas.
            pane.Select(doc.Id);
            Settle(window);
            Click(window, Buttons(window, ask).Single());
            Assert.Contains(quick, Texts(window));
            window.MouseDown(new Point(700, 600), MouseButton.Left);
            window.MouseUp(new Point(700, 600), MouseButton.Left);
            Settle(window);
            Assert.DoesNotContain(quick, Texts(window));

            // En la pizarra entera, el mismo botón (y Ctrl+J) va a la barra de la pizarra: el cuadro del documento no se abre.
            pane.Select(board.Id);
            Settle(window);
            Click(window, Buttons(window, ask).Single());
            Assert.DoesNotContain(quick, Texts(window));
            pane.HandleKey(new KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Key.J, KeyModifiers = KeyModifiers.Control });
            Settle(window);
            Assert.DoesNotContain(quick, Texts(window));
        }
        finally
        {
            pane.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    });

    [Fact]
    public void EnLaMesaVaciaPedirALaIAVaASuBarraYNoAlCuadroDelDocumento() => Headless.Run(() =>
    {
        if (!CanvasLivePage.Available) return; // la mesa vive en WebView2 (Windows)
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var desk = store.Create("Landing", CanvasJson.User, type: CanvasTypes.Desk);
        var session = new CanvasSession(new TerminalAgent(new AgentOptions(dir.Path), _ => { }), "Claude Code", dir.Path, "mesa");
        var sessions = new CanvasSessions(() => [session], _ => null, _ => { });
        var terminal = new TerminalPane();
        terminal.SetInk(Ink.For(true));
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), store, sessions: sessions);
        pane.SetInk(Ink.For(true));
        var window = new Avalonia.Controls.Window { Width = 1400, Height = 820, Content = pane };
        window.Show();
        try
        {
            pane.Select(desk.Id);
            pane.EnterMesa();
            Settle(window);
            Assert.Contains(L.T("Mesa de trabajo vacía"), Texts(window));
            // El botón de la mesa vacía: una píldora con el texto (no lleva globo).
            var ask = window.GetVisualDescendants().OfType<Avalonia.Controls.Border>()
                .Where(b => b.Child is Avalonia.Controls.TextBlock { Text: var t } && t == L.T("Pedir a la IA") && b.IsEffectivelyVisible).ToList();
            Assert.NotEmpty(ask);
            Click(window, ask[0]);
            Assert.DoesNotContain(L.T("Revísalo"), Texts(window));
        }
        finally
        {
            pane.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    });

    [Fact]
    public void InsertadaEnUnDocumentoTieneUnaSolaCabeceraConExplicarYListo() => Headless.Run(() =>
    {
        if (!CanvasLivePage.Available) return; // la pizarra viva es WebView2 (Windows)
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var board = store.Create("Flujo de pago", CanvasJson.User, type: CanvasTypes.Board);
        var doc = store.Create("Informe", CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: board.Id)]);
        var embed = doc.Sections[0].Id;
        var terminal = new TerminalPane();
        terminal.SetInk(Ink.For(true));
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), store);
        pane.SetInk(Ink.For(true));
        var window = new Avalonia.Controls.Window { Width = 1400, Height = 1000, Content = pane };
        window.Show();
        try
        {
            pane.Select(doc.Id);
            Settle(window);
            // La página de la insertada es otra (sin su cabecera): la de Canvas es la única.
            var page = Path.Combine(dir.Path, "vista", "pizarra-insertada.html");
            Assert.True(File.Exists(page), "no se armó la página de la pizarra insertada");
            Assert.False(Cfg(File.ReadAllText(page))["head"]!.GetValue<bool>());
            Assert.Contains("Flujo de pago", Texts(window));
            // Sin la página viva (si WebView2 no arrancó aquí) queda la imagen, con «Abrir» solo.
            if (!Buttons(window, L.T("Verla a pantalla completa")).Any()) return;
            Assert.Single(Buttons(window, L.T("Verla a pantalla completa")));
            Assert.Empty(Buttons(window, L.T("{0} la explica en {1} pasos", "Claude Code", 2)));

            // La página cuenta que tiene una explicación nueva: «Explicar» aparece en la cabecera de Canvas.
            void FromPage(string json)
            {
                using var message = JsonDocument.Parse(json);
                pane.OnBoardMessage(embed, message.RootElement.Clone());
                Settle(window);
            }
            FromPage("""{"t":"steps","count":2,"by":"Claude Code","fresh":true,"presenting":false}""");
            Assert.Single(Buttons(window, L.T("{0} la explica en {1} pasos", "Claude Code", 2)));
            // Mientras se dibuja, «Listo» en vez de «Explicar».
            FromPage("""{"t":"editing","on":true}""");
            Assert.Empty(Buttons(window, L.T("{0} la explica en {1} pasos", "Claude Code", 2)));
            Assert.Single(Buttons(window, L.T("Hecho") + " · Esc"));
            FromPage("""{"t":"editing","on":false}""");
            Assert.Empty(Buttons(window, L.T("Hecho") + " · Esc"));
            // Mientras se explica, tampoco.
            FromPage("""{"t":"steps","count":2,"by":"Claude Code","fresh":false,"presenting":true}""");
            Assert.Empty(Buttons(window, L.T("{0} la explica en {1} pasos", "Claude Code", 2)));
            Assert.Single(Buttons(window, L.T("Verla a pantalla completa")));
        }
        finally
        {
            pane.Close();
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    });
}
