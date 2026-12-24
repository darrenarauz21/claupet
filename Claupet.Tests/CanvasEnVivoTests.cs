using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Border = Avalonia.Controls.Border;
using Point = Avalonia.Point;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Canvas en vivo: lo que un agente de la Terminal escribe en el canvas abierto se ve mientras lo escribe (su cursor, su
/// píldora con «Detener», lo tachado y lo nuevo), y al aplicarse queda marcado con «Deshacer». Lo de afuera llega entero.
/// </summary>
public sealed class CanvasEnVivoTests
{
    // ── Del agente a Canvas ─────────────────────────────────────────────────────────────

    static string Partial(string ev) => $$"""{"type":"stream_event","event":{{ev}}}""";

    static string InputPiece(int index, string json) =>
        Partial($$$"""{"type":"content_block_delta","index":{{{index}}},"delta":{"type":"input_json_delta","partial_json":{{{JsonValue.Create(json).ToJsonString()}}}}}""");

    [Fact]
    public void LaSesionPasaACanvasLaEntradaDeCanvasEditMientrasLlega()
    {
        var t = new AgentTranscript();
        t.Apply("""{"type":"system","subtype":"init","cwd":"C:\\proyecto","session_id":"s-1","model":"claude-haiku-5-5"}""");
        var seen = new List<CanvasStream>();
        t.CanvasInput += seen.Add;
        t.Ask("Agrega los riesgos");
        t.Apply(Partial("""{"type":"message_start","message":{"id":"m1"}}"""));
        t.Apply(Partial("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"tu1","name":"mcp__claupet-canvas__canvas_edit","input":{}}}"""));
        t.Apply(InputPiece(0, """{"id": "c1", "ops": [{"op": "insert", "content": "## Ries"""));
        t.Apply(InputPiece(0, """gos\n- Uno"}]}"""));
        Assert.Equal(2, seen.Count);
        Assert.All(seen, s => Assert.Equal(("tu1", CanvasDraft.Edit, CanvasStreamState.Writing), (s.StepId, s.Tool, s.State)));
        Assert.Equal("## Riesgos\n- Uno", CanvasDraft.Read(CanvasDraft.Edit, seen[^1].Input)!.Ops[0].Content);

        t.Apply("""{"type":"assistant","message":{"id":"m1","content":[{"type":"tool_use","id":"tu1","name":"mcp__claupet-canvas__canvas_edit","input":{"id":"c1","ops":[{"op":"insert","content":"## Riesgos\n- Uno"}]}}]}}""");
        Assert.Equal(CanvasStreamState.Complete, seen[^1].State);
        t.Apply("""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"tu1","content":"OK"}]}}""");
        Assert.Equal(CanvasStreamState.Done, seen[^1].State);

        // Una lectura de otra herramienta no se pasa; una sesión anterior (sin transmisión), tampoco.
        seen.Clear();
        t.Apply(Partial("""{"type":"message_start","message":{"id":"m2"}}"""));
        t.Apply(Partial("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"tu2","name":"mcp__claupet-canvas__canvas_read","input":{}}}"""));
        t.Apply(InputPiece(0, """{"id": "c1"}"""));
        t.Apply("""{"type":"assistant","message":{"id":"m3","content":[{"type":"tool_use","id":"tu3","name":"mcp__claupet-canvas__canvas_edit","input":{"id":"c1","ops":[]}}]}}""");
        Assert.Empty(seen);
    }

    [Fact]
    public void SiSeCortaLaRespuestaLoQueSeEscribiaNoSeAplica()
    {
        var t = new AgentTranscript();
        var seen = new List<CanvasStream>();
        t.CanvasInput += seen.Add;
        t.Ask("Cambia la fecha");
        t.Apply(Partial("""{"type":"message_start","message":{"id":"m1"}}"""));
        t.Apply(Partial("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"tu1","name":"mcp__claupet-canvas__canvas_edit","input":{}}}"""));
        t.Apply(InputPiece(0, """{"id": "c1", "ops": [{"op": "edit", "id": "s2", "find": "12", "replace": "1"""));
        t.Apply(Partial("""{"type":"message_start","message":{"id":"m2"}}"""));
        Assert.Equal(CanvasStreamState.Cut, seen[^1].State);
    }

    // ── El texto con sus marcas ─────────────────────────────────────────────────────────

    [Fact]
    public void LoTachadoYLoNuevoSeMarcanPorRenglonSinRomperElMarkdown()
    {
        const char on = CanvasLiveMarks.StrikeOn, off = CanvasLiveMarks.StrikeOff;
        var content = "## Tareas\n- Revisar las capturas.\n- Probar la pizarra.";
        var at = content.IndexOf("Revisar", StringComparison.Ordinal);
        var end = content.IndexOf("pizarra", StringComparison.Ordinal);
        var text = CanvasPane.Compose(content, [(at, end)], [(end, " X")]);
        // La viñeta del segundo renglón queda afuera de lo tachado.
        Assert.Equal($"## Tareas\n- {on}Revisar las capturas.{off}\n- {on}Probar la {off} Xpizarra.", text);
        Assert.Equal(content.Replace("pizarra.", " Xpizarra."), CanvasLiveMarks.Strip(text));

        // Un título nuevo: la marca empieza después de «## ».
        var n = CanvasLiveMarks.NewOn(0);
        var f = CanvasLiveMarks.NewOff(0);
        Assert.Equal($"## {n}Riesgos{f}\n- {n}Uno{f}", CanvasLiveMarks.PerLine("## Riesgos\n- Uno", n, f, atLineStart: true));
        Assert.Equal($"{n}de dos{f}", CanvasLiveMarks.PerLine("de dos", n, f, atLineStart: false));
    }

    [Fact]
    public void LoQueLlegaDeAfueraSeMarcaPorPalabrasEnteras()
    {
        Assert.Equal((10, 4), CanvasPane.Diff("Todo bien y más", "Todo bien muy y más") is var d && d.Length > 0 ? (d.Start, d.Length) : (0, 0));
        var before = "## Tareas\n- Uno.\n- Dos.";
        var after = before + "\n- Tres.";
        var (start, length) = CanvasPane.Diff(before, after);
        Assert.Equal("- Tres.", after.Substring(start, length));
        Assert.Equal(0, CanvasPane.Diff("igual", "igual").Length);
    }

    [Fact]
    public void ElNombreDeLaSeccionEnLosAvisos()
    {
        Assert.Equal("Riesgos", CanvasPane.SectionName(new CanvasSection { Content = "## Riesgos\n- a" }));
        Assert.Equal("Fechas", CanvasPane.SectionName(new CanvasSection { Title = "Fechas", Content = "## Otro" }));
        Assert.Equal("Uso de esta semana", CanvasPane.SectionName(new CanvasSection { Kind = CanvasKinds.Html, Content = "<title>x</title><h1>Uso de <b>esta</b> semana</h1>" }));
        Assert.Null(CanvasPane.SectionName(new CanvasSection { Content = "Solo texto" }));
    }

    [Fact]
    public void UnaPaginaSeVeHastaLaUltimaParteQueCerroEntera()
    {
        Assert.Null(CanvasPane.CompletePrefix("<!doctype html><html><head><sty"));
        var head = "<html><head><style>.a{color:red}</style>";
        Assert.Equal(head, CanvasPane.CompletePrefix(head + "<title>Us"));
        var page = head + "</head><body><main class=\"panel\"><h1>Uso</h1><div class=\"stats\"><div>1</div><div>2";
        // Cerró el h1 (nieto de body): hasta ahí; los div del tercer nivel no cuentan.
        Assert.Equal(head + "</head><body><main class=\"panel\"><h1>Uso</h1>", CanvasPane.CompletePrefix(page));
        Assert.EndsWith("</div>", CanvasPane.CompletePrefix(page + "</div></div>")!);
        // Un fragmento sin body: su raíz cuenta como body.
        Assert.Equal("<h1>App</h1>", CanvasPane.CompletePrefix("<h1>App</h1><p>a med"));
        Assert.Equal("<svg><rect/></svg>", CanvasPane.CompletePrefix("<svg><rect/></svg>"));
    }

    // ── En el panel ─────────────────────────────────────────────────────────────────────

    sealed class Scene : IDisposable
    {
        public readonly TempDir Dir = new();
        public readonly CanvasStore Store;
        public readonly CanvasPane Pane;
        public readonly Window Window;
        public readonly TerminalAgent Agent;
        public readonly string Doc;
        public DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

        public Scene()
        {
            Store = new CanvasStore(Dir.Path);
            Doc = Store.Create("Notas", "Claude Code",
            [
                new CanvasOp("insert", Kind: "markdown", Content: "## Fechas\nLa 2.9 sale el 12 de enero, después de una semana de prueba."),
                new CanvasOp("insert", Kind: "markdown", Content: "## Tareas\n- Revisar las capturas."),
            ]).Id;
            Agent = new TerminalAgent(new AgentOptions(Dir.Path), _ => { });
            var sessions = new CanvasSessions(() => [new CanvasSession(Agent, "Claude Code", Dir.Path, "a")], _ => null, _ => { });
            var terminal = new TerminalPane();
            terminal.SetInk(Ink.For(true));
            Pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), Store, sessions: sessions) { Clock = () => Now };
            Pane.SetInk(Ink.For(true));
            Window = new Window { Width = 900, Height = 700, Content = Pane };
            Window.Show();
            Pane.Select(Doc);
            Frame();
        }

        public void Feed(string step, string json, CanvasStreamState state = CanvasStreamState.Writing) =>
            Pane.OnCanvasInput(Agent, "Claude Code", new CanvasStream(step, CanvasDraft.Edit, json, state));

        /// <summary>Otro agente de la Terminal (un especialista) que escribe en el mismo canvas.</summary>
        public void FeedOther(string step, string json, CanvasStreamState state = CanvasStreamState.Writing) =>
            Pane.OnCanvasInput(Agent2, "Revisor de maquetas", new CanvasStream(step, CanvasDraft.Edit, json, state));

        public readonly TerminalAgent Agent2 = new(new AgentOptions(Path.GetTempPath()), _ => { });

        public void Advance(double seconds)
        {
            for (var i = 0; i < (int)Math.Ceiling(seconds / 0.05); i++)
            {
                Now += TimeSpan.FromMilliseconds(50);
                Pane.WriteTick();
            }
            Frame();
        }

        public void Frame()
        {
            Dispatcher.UIThread.RunJobs();
            Headless.Frame(Window);
        }

        /// <summary>Espera, dibujando, lo que va con el reloj de verdad (los temporizadores de Avalonia, no Clock): a lo más 5 s.</summary>
        public void WaitUntil(Func<bool> done)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!done() && DateTime.UtcNow < until)
            {
                Thread.Sleep(15);
                Frame();
            }
        }

        public IEnumerable<string> Texts() =>
            Window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Select(t => t.Inlines is { Count: > 0 } i ? string.Concat(i.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : t.Text ?? "");

        public Border? Button(string tip) =>
            Pane.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => Avalonia.Controls.ToolTip.GetTip(b) as string == tip && b.IsEffectivelyVisible);

        public void Click(Border button)
        {
            var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), Window)!.Value;
            Window.MouseDown(center, MouseButton.Left);
            Window.MouseUp(center, MouseButton.Left);
            Frame();
        }

        public void Dispose()
        {
            Pane.Close();
            Window.Close();
            Dispatcher.UIThread.RunJobs();
            Dir.Dispose();
        }
    }

    static string Edit(string doc, JsonObject op) => new JsonObject { ["id"] = doc, ["ops"] = new JsonArray(op) }.ToJsonString();

    [Fact]
    public void UnaSeccionNuevaSeVeEscribirLetraALetraConSuPildoraYSinHerramientas() => Headless.Run(() =>
    {
        using var s = new Scene();
        var json = Edit(s.Doc, new JsonObject { ["op"] = "insert", ["after"] = "s1", ["kind"] = "markdown", ["content"] = "## Riesgos\n- Un tema propio con poco contraste" });
        s.Feed("t1", json);
        // Recién llega: todavía no se ve el texto (va a 90 caracteres por segundo), pero sí la píldora.
        Assert.NotNull(s.Button(L.T("Detener a {0}", "Claude Code")));
        Assert.Contains(L.T("{0} escribe", "Claude Code"), s.Texts());
        s.Advance(0.2);
        var partial = s.Texts().FirstOrDefault(t => t.StartsWith("Riesgos", StringComparison.Ordinal) || t.StartsWith("Ries", StringComparison.Ordinal));
        Assert.NotNull(partial);
        // Lo que llegó hace más de 400 ms ya se ve entero.
        s.Advance(0.6);
        Assert.Contains("Un tema propio con poco contraste", s.Texts());
        // Mientras escribe, la sección no se edita: no tiene sus herramientas.
        var block = s.Pane.GetVisualDescendants().OfType<Avalonia.Controls.Control>().First(c => c.Tag is string t && t.StartsWith("blk:live:t1", StringComparison.Ordinal));
        Assert.DoesNotContain(block.GetVisualDescendants().OfType<Border>(), b => Avalonia.Controls.ToolTip.GetTip(b) as string == L.T("Editar"));
        Assert.Contains(block.GetVisualDescendants(), v => v is Avalonia.Controls.Canvas { Tag: "caret" });
    });

    [Fact]
    public void ElReemplazoTachaLoViejoYAlTerminarQuedaMarcadoConDeshacer() => Headless.Run(() =>
    {
        using var s = new Scene();
        var full = Edit(s.Doc, new JsonObject { ["op"] = "edit", ["id"] = "s1", ["find"] = "12 de enero", ["replace"] = "19 de enero" });
        s.Feed("t2", full[..(full.IndexOf("19 de", StringComparison.Ordinal) + 5)]);
        s.Advance(1);
        var struck = s.Pane.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().SelectMany(t => t.Inlines ?? [])
            .OfType<Avalonia.Controls.Documents.Run>().Where(r => r.TextDecorations is { Count: > 0 } d && d[0].Location == TextDecorationLocation.Strikethrough).ToList();
        Assert.Equal("12 de enero", string.Concat(struck.Select(r => r.Text)));

        s.Feed("t2", full, CanvasStreamState.Complete);
        s.Store.Apply(s.Doc, [new CanvasOp("edit", Id: "s1", Find: "12 de enero", Replace: "19 de enero")], "Claude Code");
        s.Feed("t2", "", CanvasStreamState.Done);
        s.Advance(0.3);
        Assert.Contains(s.Pane.GetVisualDescendants(), v => v is MarkLayer);
        Assert.Contains(L.T("{0} cambió «{1}»", "Claude Code", "Fechas"), s.Texts());
        Assert.Null(s.Button(L.T("Detener a {0}", "Claude Code")));

        // «Deshacer» en el aviso: vuelve a como estaba, como una versión suya.
        var undo = s.Pane.GetVisualDescendants().OfType<Border>().First(b => b.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Any(t => t.Text == L.T("Deshacer")) && b.Height == 26);
        s.Click(undo);
        var doc = s.Store.Load(s.Doc)!;
        Assert.Contains("12 de enero", doc.Section("s1")!.Content);
        Assert.Equal(CanvasJson.User, doc.Changes[^1].Author);
    });

    [Fact]
    public void DetenerNoGuardaNadaYLoDice() => Headless.Run(() =>
    {
        using var s = new Scene();
        s.Feed("t3", Edit(s.Doc, new JsonObject { ["op"] = "insert", ["kind"] = "markdown", ["content"] = "## Nueva\nTexto a medias" }));
        s.Advance(1);
        Assert.Contains("Texto a medias", s.Texts());
        s.Click(s.Button(L.T("Detener a {0}", "Claude Code"))!);
        // La sección se va en 150 ms del reloj de verdad.
        s.WaitUntil(() => !s.Texts().Contains("Texto a medias"));
        Assert.DoesNotContain("Texto a medias", s.Texts());
        Assert.Contains(L.T("Se detuvo a {0}. Lo que iba escribiendo no se guardó.", "Claude Code"), s.Texts());
        Assert.Equal(2, s.Store.Load(s.Doc)!.Sections.Count);
    });

    [Fact]
    public void LoDeAfueraLlegaEnteroConSuPildoraYEnMasSePuedeDeshacer() => Headless.Run(() =>
    {
        using var s = new Scene();
        s.Store.Apply(s.Doc, [new CanvasOp("append", Id: "s2", Content: "\n- Grabar el video.")], "Codex");
        var until = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < until && s.Button(L.T("{0} lo escribió desde otra app. Esos cambios llegan terminados: solo se ve en vivo lo que se escribe desde la Terminal de Claupet.", "Codex")) is null)
        {
            Thread.Sleep(30);
            s.Frame();
        }
        Assert.Contains(L.T("Llegó de {0}", "Codex"), s.Texts());
        Assert.Contains(L.T("{0} cambió «{1}»", "Codex", "Tareas"), s.Texts());
        // Al rato, la marca y la píldora se van (con su transición).
        s.Advance(2);
        for (var i = 0; i < 30; i++)
        {
            Thread.Sleep(16);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
        Assert.DoesNotContain(s.Pane.GetVisualDescendants().OfType<Border>(), b => b.Tag is "arrived" && b.Opacity > 0);
        Assert.All(s.Pane.GetVisualDescendants().OfType<MarkLayer>(), m => Assert.Equal(0, m.Opacity));

        // En «Más» de la sección: «Deshacer lo de Codex», arriba de todo.
        var host = s.Pane.GetVisualDescendants().OfType<Avalonia.Controls.Control>().First(c => c.Tag is string t && t == "blk:s2");
        s.Window.MouseMove(host.TranslatePoint(new Point(40, 20), s.Window)!.Value);
        s.Frame();
        s.Click(host.GetVisualDescendants().OfType<Border>().First(b => Avalonia.Controls.ToolTip.GetTip(b) as string == L.T("Más")));
        Assert.Contains(L.T("Deshacer lo de {0}", "Codex"), s.Texts());
    });

    [Fact]
    public void SiDosCambianElMismoTramoAlQuePerdioSeLeExplicaConUnaNotaDe5Segundos() => Headless.Run(() =>
    {
        using var s = new Scene();
        s.Pane.SpecialistColor = n => n == "Revisor de maquetas" ? Avalonia.Media.Color.Parse("#6DB283") : null;
        var a = Edit(s.Doc, new JsonObject { ["op"] = "edit", ["id"] = "s1", ["find"] = "12 de enero", ["replace"] = "19 de enero" });
        var b = Edit(s.Doc, new JsonObject { ["op"] = "edit", ["id"] = "s1", ["find"] = "12 de enero, después", ["replace"] = "el 20" });
        s.Feed("ta", a, CanvasStreamState.Complete);
        s.FeedOther("tb", b, CanvasStreamState.Complete);
        s.Advance(1);
        // El especialista escribe con el color de su ficha.
        Assert.Contains(s.Pane.GetVisualDescendants().OfType<Border>(), x => x.Background is ISolidColorBrush { Color: var c } && c == Avalonia.Media.Color.Parse("#6DB283"));
        s.Store.Apply(s.Doc, [new CanvasOp("edit", Id: "s1", Find: "12 de enero", Replace: "19 de enero")], "Claude Code");
        s.Feed("ta", "", CanvasStreamState.Done);
        s.FeedOther("tb", "", CanvasStreamState.Failed);
        s.Advance(0.2);
        var note = L.T("{0} cambió este texto antes; se le avisó a {1}.", "Claude Code", "Revisor de maquetas");
        Assert.Contains(note, s.Texts());
        // Sigue a los 2 s (después de que la marca de lo nuevo se apagó) y se va a los 5 s.
        s.Advance(2);
        Assert.Contains(note, s.Texts());
        s.Advance(3.5);
        Assert.DoesNotContain(note, s.Texts());
    });

    [Fact]
    public void SiNoSePisanLosTramosNoHayNota() => Headless.Run(() =>
    {
        using var s = new Scene();
        s.Feed("ta", Edit(s.Doc, new JsonObject { ["op"] = "edit", ["id"] = "s1", ["find"] = "12 de enero", ["replace"] = "19 de enero" }), CanvasStreamState.Complete);
        s.FeedOther("tb", Edit(s.Doc, new JsonObject { ["op"] = "edit", ["id"] = "s1", ["find"] = "semana de prueba", ["replace"] = "x" }), CanvasStreamState.Complete);
        s.Store.Apply(s.Doc, [new CanvasOp("edit", Id: "s1", Find: "12 de enero", Replace: "19 de enero")], "Claude Code");
        s.Feed("ta", "", CanvasStreamState.Done);
        s.FeedOther("tb", "", CanvasStreamState.Failed);
        s.Advance(0.2);
        Assert.DoesNotContain(s.Texts(), t => t.Contains(L.T("{0} cambió este texto antes; se le avisó a {1}.", "Claude Code", "Revisor de maquetas")));
    });

    [Fact]
    public void UnaTablaCsvSumaFilasAMedidaQueCierran() => Headless.Run(() =>
    {
        using var s = new Scene();
        s.Feed("tc", Edit(s.Doc, new JsonObject { ["op"] = "insert", ["kind"] = "data", ["language"] = "csv", ["content"] = "sesion,tokens\nclaupet,120\nmanual,4" }));
        s.Advance(1);
        var texts = s.Texts().ToList();
        Assert.Contains("claupet", texts);
        Assert.Contains("120", texts);
        // La fila que todavía no cerró no se ve, y no se ve como código.
        Assert.DoesNotContain(texts, t => t.Contains("manual"));
        Assert.DoesNotContain(texts, t => t.Contains("sesion,tokens"));
    });

    [Fact]
    public void ElAvisoSoloJuntaMientrasElAnteriorSigueALaVista() => Headless.Run(() =>
    {
        using var s = new Scene();
        void Finish(string step, CanvasOp op)
        {
            s.Feed(step, Edit(s.Doc, new JsonObject { ["op"] = "edit", ["id"] = op.Id, ["find"] = op.Find, ["replace"] = op.Replace }), CanvasStreamState.Complete);
            s.Store.Apply(s.Doc, [op], "Claude Code");
            s.Feed(step, "", CanvasStreamState.Done);
            s.Advance(0.1);
        }
        Finish("u1", new CanvasOp("edit", Id: "s1", Find: "12 de enero", Replace: "19 de enero"));
        Assert.Contains(L.T("{0} cambió «{1}»", "Claude Code", "Fechas"), s.Texts());
        // «Deshacer» esconde el aviso: el cambio siguiente tiene su propio aviso.
        s.Click(s.Pane.GetVisualDescendants().OfType<Border>().First(b => b.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Any(t => t.Text == L.T("Deshacer")) && b.Height == 26));
        Finish("u2", new CanvasOp("edit", Id: "s2", Find: "Revisar", Replace: "Repasar"));
        Assert.Contains(L.T("{0} cambió «{1}»", "Claude Code", "Tareas"), s.Texts());
        Assert.DoesNotContain(L.T("{0} cambió {1} secciones", "Claude Code", 2), s.Texts());
    });

    [Fact]
    public void ElDiagramaQueLlegaSeRedibujaConFundidoDe180msYSinAnimacionesDeGolpe() => Headless.Run(() =>
    {
        foreach (var animate in new[] { true, false })
        {
            using var s = new Scene();
            // new TerminalPane() (en la escena) enciende las animaciones: se elige después.
            TerminalPane.Animate = animate;
            try
            {
                const string Full = "graph LR\n  A[Pedido] --> B[Canvas]\n  B --> C[Vista]\n  C --> D[Fin]\n";
                string Json(string content) => Edit(s.Doc, new JsonObject { ["op"] = "insert", ["kind"] = "diagram", ["language"] = "mermaid", ["content"] = content });
                s.Feed("td", Json(Full[..Full.IndexOf("C[Vista]", StringComparison.Ordinal)]));
                s.Advance(1.3);
                Avalonia.Controls.Grid View() => s.Pane.GetVisualDescendants().OfType<Avalonia.Controls.Grid>().Single(g => g.Tag is "drawing");
                Assert.Single(View().Children);
                Assert.DoesNotContain("Vista", s.Texts());

                // Se puede leer más: el dibujo nuevo aparece sobre el anterior en 180 ms; sin animaciones, de una vez.
                s.Feed("td", Json(Full));
                // Paso a paso hasta que se redibuja (a lo más cada 1,2 s).
                for (var i = 0; i < 40 && !s.Texts().Contains("Vista"); i++) s.Advance(0.05);
                Assert.Contains("Vista", s.Texts());
                var drawing = View().Children[^1];
                if (animate)
                {
                    Assert.Equal(2, View().Children.Count);
                    var fade = Assert.Single(drawing.Transitions!.OfType<Avalonia.Animation.DoubleTransition>());
                    Assert.Equal((Avalonia.Visual.OpacityProperty, TimeSpan.FromMilliseconds(180)), (fade.Property, fade.Duration));
                    s.Advance(0.2);
                    Assert.Single(View().Children); // el anterior se quita
                }
                else
                {
                    Assert.Single(View().Children);
                    Assert.Null(drawing.Transitions);
                }
            }
            finally { TerminalPane.Animate = true; }
        }
    });

    [Fact]
    public void ElCodigoQueLlegaPartaSusLineasYAlTerminarVuelveAlDeSiempre() => Headless.Run(() =>
    {
        using var s = new Scene();
        var code = "def resumen(semana):\n    return {\"tokens\": sum(s.tokens for s in semana.sesiones), \"sesiones\": len(semana.sesiones), \"canvas\": semana.canvas_editados}\n";
        var json = Edit(s.Doc, new JsonObject { ["op"] = "insert", ["kind"] = "code", ["language"] = "python", ["content"] = code });
        s.Feed("tk", json, CanvasStreamState.Complete);
        s.Advance(3);
        // Mientras llega, las líneas se parten y el cursor se ve.
        var live = s.Pane.GetVisualDescendants().OfType<Avalonia.Controls.Control>().First(c => c.Tag is string t && t.StartsWith("blk:live:tk", StringComparison.Ordinal));
        var text = live.GetVisualDescendants().OfType<Avalonia.Controls.SelectableTextBlock>().Single();
        Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
        var caret = live.GetVisualDescendants().OfType<Avalonia.Controls.Canvas>().Single(c => c.Tag is "caret");
        var scroll = live.GetVisualDescendants().OfType<Avalonia.Controls.ScrollViewer>().First();
        Assert.InRange(caret.TranslatePoint(default, scroll)!.Value.X, 0, scroll.Bounds.Width);

        // Al terminar, el bloque es el de siempre: sin partir.
        s.Store.Apply(s.Doc, [new CanvasOp("insert", Kind: "code", Language: "python", Content: code)], "Claude Code");
        s.Feed("tk", "", CanvasStreamState.Done);
        s.Advance(0.2);
        var done = s.Pane.GetVisualDescendants().OfType<Avalonia.Controls.Control>().First(c => c.Tag is string t && t == "blk:s3");
        Assert.Equal(TextWrapping.NoWrap, done.GetVisualDescendants().OfType<Avalonia.Controls.SelectableTextBlock>().Single().TextWrapping);
    });

    [Fact]
    public void UnaImagenQueLlegaNoMuestraCursorNiEtiqueta() => Headless.Run(() =>
    {
        using var s = new Scene();
        s.Feed("ti", Edit(s.Doc, new JsonObject { ["op"] = "insert", ["kind"] = "image", ["content"] = "data:image/png;base64,iVBORw0KGgo" }));
        s.Advance(1);
        var live = s.Pane.GetVisualDescendants().OfType<Avalonia.Controls.Control>().First(c => c.Tag is string t && t.StartsWith("blk:live:ti", StringComparison.Ordinal));
        Assert.DoesNotContain(live.GetVisualDescendants(), v => v is Avalonia.Controls.Canvas { Tag: "caret" } || v is Border { Tag: "label" });
    });
}
