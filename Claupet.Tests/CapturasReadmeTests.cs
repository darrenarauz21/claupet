using Avalonia.Controls;
using Avalonia.Headless;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Window = Avalonia.Controls.Window;
using Control = Avalonia.Controls.Control;
using Border = Avalonia.Controls.Border;

namespace Claupet.Tests;

/// <summary>
/// Las capturas del README, con datos de ejemplo fijos: nunca los de la persona. Solo corren si CLAUPET_README_SHOTS dice
/// en qué carpeta guardarlas (por ejemplo docs/capturas/readme); si no, no hacen nada. Salen en inglés y en español.
/// </summary>
public sealed class CapturasReadmeTests
{
    static string? Folder => Environment.GetEnvironmentVariable("CLAUPET_README_SHOTS") is { Length: > 0 } f ? f : null;

    static readonly string[] Languages = ["en", "es"];

    /// <summary>Corre la escena una vez por idioma y deja el idioma como estaba.</summary>
    static void EachLanguage(Action<string, string> scene)
    {
        if (Folder is not { } folder) return;
        foreach (var lang in Languages)
        {
            var dir = Path.Combine(folder, lang);
            Directory.CreateDirectory(dir);
            L.Use(lang);
            var culture = System.Globalization.CultureInfo.CurrentCulture;
            var ui = System.Globalization.CultureInfo.CurrentUICulture;
            try
            {
                Headless.Run(() =>
                {
                    // Las fechas y los números también en el idioma de la captura.
                    System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.CurrentUICulture =
                        System.Globalization.CultureInfo.GetCultureInfo(lang == "es" ? "es-PA" : "en-US");
                    try { scene(lang, dir); }
                    finally
                    {
                        System.Globalization.CultureInfo.CurrentCulture = culture;
                        System.Globalization.CultureInfo.CurrentUICulture = ui;
                    }
                });
            }
            finally { L.Use("es"); }
        }
    }

    static void Save(Window window, string file)
    {
        Headless.Frame(window);
        Headless.Frame(window);
        window.CaptureRenderedFrame()?.Save(file);
    }

    static string Q(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    /// <summary>Como la Console: la lista a la izquierda, sobre el fondo de la ventana, y la vista en su tarjeta redonda.</summary>
    static Window Console(Ink ink, Control? list, Control main, int listWidth = 270, double width = 1280, double height = 800)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(list is null ? "*" : $"{listWidth},*"), Margin = new Avalonia.Thickness(10, 10, 10, 10) };
        if (list is not null) grid.Children.Add(list);
        var card = new Border { Child = main, Background = ink.Surface, BorderBrush = ink.Hairline, BorderThickness = new Avalonia.Thickness(1), CornerRadius = new Avalonia.CornerRadius(14), ClipToBounds = true };
        Grid.SetColumn(card, list is null ? 0 : 1);
        grid.Children.Add(card);
        var window = new Window { Width = width, Height = height, Background = ink.Window, Content = grid };
        window.Show();
        return window;
    }

    /// <summary>Una carpeta con git, en su rama y con archivos sin commit, para que la Terminal muestre la rama y lo pendiente.</summary>
    static void Git(string folder, string branch, params string[] files)
    {
        Directory.CreateDirectory(folder);
        void Run(params string[] args) => ProcessRun.Run("git", ["-C", folder, .. args], TimeSpan.FromSeconds(20));
        Run("init", "-q", "-b", branch);
        foreach (var f in files)
        {
            var path = Path.Combine(folder, f);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
        }
    }

    [Fact]
    public void Terminal() => EachLanguage((lang, dir) =>
    {
        var es = lang == "es";
        var root = Path.Combine(Path.GetTempPath(), "claupet-readme", Guid.NewGuid().ToString("N"));
        var web = Path.Combine(root, "shop-web");
        var api = Path.Combine(root, "payments-api");
        Git(web, "feat/sign-up", "src/utils/validation.ts", "src/components/RegisterForm.tsx", "src/components/RegisterForm.test.tsx");
        Git(api, "fix/tax-rounding", "src/tax.py");
        var ink = Ink.For(true);
        var pane = new TerminalPane();
        pane.SetInk(ink);
        // Sin el panel de la derecha (Ramas, Cambios…): la conversación a lo ancho.
        var projects = typeof(TerminalPane).GetField("_projects", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(pane)!;
        projects.GetType().GetProperty("PanelOpen")!.SetValue(projects, false);
        var window = Console(ink, pane.List, pane);
        try
        {
            TerminalPane.Tab Tab(string folder, string account, string ask, string model = "claude-opus-5-5")
            {
                var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(folder, Model: model, Effort: "high"), a => a()), account);
                tab.Agent.Transcript.Ask(ask);
                return tab;
            }
            var other = Tab(web, es ? "Trabajo" : "Work", es ? "Agrega un aviso de cookies" : "Add a cookie banner");
            var fix = Tab(api, es ? "Trabajo" : "Work", es ? "Corrige el redondeo del impuesto" : "Fix the tax rounding", "claude-sonnet-5-5");
            var main = Tab(web, "Personal", es
                ? "Agrega validación al formulario de registro: el correo debe ser válido y la contraseña de al menos 8 caracteres."
                : "Add validation to the sign-up form: the email must be valid and the password at least 8 characters.");
            var t = main.Agent.Transcript;
            var form = Path.Combine(web, "src", "components", "RegisterForm.tsx");
            var util = Path.Combine(web, "src", "utils", "validation.ts");
            t.Apply($$$"""{"type":"assistant","message":{"id":"m1","model":"claude-opus-5-5","content":[{"type":"tool_use","id":"t1","name":"Read","input":{"file_path":{{{Q(form)}}}}}]}}""");
            t.Apply("""{"type":"user","message":{"role":"user","content":[{"tool_use_id":"t1","type":"tool_result","content":"ok"}]}}""");
            t.Apply("""{"type":"assistant","message":{"id":"m2","model":"claude-opus-5-5","content":[{"type":"tool_use","id":"t2","name":"Grep","input":{"pattern":"isEmpty|isValidEmail"}}]}}""");
            t.Apply("""{"type":"user","message":{"role":"user","content":[{"tool_use_id":"t2","type":"tool_result","content":"src/utils/validation.ts"}]}}""");
            t.Apply($$$"""{"type":"assistant","message":{"id":"m3","model":"claude-opus-5-5","content":[{"type":"tool_use","id":"t3","name":"Edit","input":{"file_path":{{{Q(util)}}},"old_string":"a","new_string":"b"}}]}}""");
            t.Apply("""
                {"type":"user","message":{"role":"user","content":[{"tool_use_id":"t3","type":"tool_result","content":"ok"}]},
                 "tool_use_result":{"structuredPatch":[{"oldStart":1,"oldLines":3,"newStart":1,"newLines":9,"lines":[" export function isEmpty(value: string): boolean {","   return value.trim().length === 0;"," }","+","+const EMAIL = /^[^\\s@]+@[^\\s@]+\\.[^\\s@]+$/;","+","+export function isValidEmail(value: string): boolean {","+  return EMAIL.test(value.trim());","+}"]}]}}
                """.Replace("\n", "").Replace("\r", ""));
            t.Apply($$$"""{"type":"assistant","message":{"id":"m4","model":"claude-opus-5-5","content":[{"type":"tool_use","id":"t4","name":"Edit","input":{"file_path":{{{Q(form)}}},"old_string":"a","new_string":"b"}}]}}""");
            t.Apply("""{"type":"user","message":{"role":"user","content":[{"tool_use_id":"t4","type":"tool_result","content":"ok"}]},"tool_use_result":{"structuredPatch":[{"oldStart":12,"oldLines":2,"newStart":12,"newLines":3,"lines":["-  if (isEmpty(email)) return;","-  if (isEmpty(password)) return;","+  if (!isValidEmail(email)) return setError('email');","+  if (password.length < 8) return setError('password');","+  setError(null);"]}]}}""");
            t.Apply("""{"type":"assistant","message":{"id":"m5","model":"claude-opus-5-5","content":[{"type":"tool_use","id":"t5","name":"Bash","input":{"command":"npm test -- RegisterForm","description":"tests"}}]}}""");
            t.Apply("""{"type":"user","message":{"role":"user","content":[{"tool_use_id":"t5","type":"tool_result","content":"Tests: 2 passed, 2 total","is_error":false}]}}""");
            var done = es
                ? "Listo. El formulario ahora valida el correo con `isValidEmail` (nueva en `src/utils/validation.ts`) y pide al menos 8 caracteres en la contraseña. Las dos pruebas nuevas pasan."
                : "Done. The form now checks the email with `isValidEmail` (new in `src/utils/validation.ts`) and asks for at least 8 characters in the password. Both new tests pass.";
            t.Apply($$$"""{"type":"assistant","message":{"id":"m6","model":"claude-opus-5-5","content":[{"type":"text","text":{{{Q(done)}}}}]}}""");
            t.Apply("""{"type":"result","subtype":"success","is_error":false,"num_turns":9,"duration_ms":48200,"total_cost_usd":0.214}""");
            fix.Agent.Transcript.Apply("""{"type":"assistant","message":{"id":"x1","model":"claude-sonnet-5-5","content":[{"type":"text","text":"..."}]}}""");
            pane.Add(fix);
            pane.Add(other);
            pane.Add(main);
            Save(window, Path.Combine(dir, "terminal.png"));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    });

    /// <summary>Unos cuadros más con pausas: lo que se arma después de mostrarse (Canvas, planes) alcanza a dibujarse.</summary>
    static void Settle(Window window, int rounds = 8)
    {
        for (var i = 0; i < rounds; i++)
        {
            Thread.Sleep(60);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Headless.Frame(window);
        }
    }

    [Fact]
    public void Canvas() => EachLanguage((lang, dir) =>
    {
        var es = lang == "es";
        using var data = new TempDir();
        var store = new CanvasStore(data.Path);
        var flow = es
            ? "graph LR\n  A[Carrito] --> B[Envío]\n  B --> C[Pago en un paso]\n  C --> D[Confirmación]"
            : "graph LR\n  A[Cart] --> B[Shipping]\n  B --> C[One-step payment]\n  C --> D[Confirmation]";
        var intro = es
            ? "## Resumen\n\nEl pago pasa de **cuatro pantallas a dos**. Quien no tiene cuenta compra como invitado y el pago se hace en un solo paso.\n\n- Menos abandono en el paso de envío.\n- La dirección se completa sola con el código postal.\n- Las pruebas de extremo a extremo cubren los dos caminos."
            : "## Summary\n\nCheckout goes from **four screens to two**. Shoppers without an account check out as guests and pay in a single step.\n\n- Fewer drop-offs at the shipping step.\n- The address fills itself from the postal code.\n- End-to-end tests cover both paths.";
        var table = es
            ? "paso,antes,ahora\nCarrito,100 %,100 %\nEnvío,71 %,86 %\nPago,52 %,74 %\nConfirmación,48 %,71 %"
            : "step,before,after\nCart,100%,100%\nShipping,71%,86%\nPayment,52%,74%\nConfirmation,48%,71%";
        var doc = store.Create(es ? "Rediseño del pago" : "Checkout redesign", "Claude Code",
        [
            new CanvasOp("insert", Kind: "markdown", Content: intro),
            new CanvasOp("insert", Kind: "diagram", Language: "mermaid", Title: es ? "El flujo nuevo" : "The new flow", Content: flow),
            new CanvasOp("insert", Kind: "data", Language: "csv", Title: es ? "Quién llega a cada paso" : "Who reaches each step", Content: table),
        ]);
        var ink = Ink.For(true);
        var terminal = new TerminalPane();
        terminal.SetInk(ink);
        var pane = new CanvasPane((text, folder) => terminal.MarkdownPage(text, folder), store);
        pane.SetInk(ink);
        var window = Console(ink, null, pane);
        try
        {
            pane.Select(doc.Id);
            Settle(window);
            Save(window, Path.Combine(dir, "canvas.png"));
        }
        finally
        {
            pane.Close();
            window.Close();
        }
    });

    static string Plan(bool es)
    {
        var start = DateTime.Today.AddDays(-5).ToString("yyyy-MM-dd");
        string T(string en, string sp) => es ? sp : en;
        return $$"""
            {
              "claupet": "plan/1",
              "titulo": "{{T("Shop 2.0", "Tienda 2.0")}}",
              "inicio": "{{start}}",
              "etapas": [
                { "id": "e1", "nombre": "{{T("Design", "Diseño")}}", "color": "azul" },
                { "id": "e2", "nombre": "{{T("Checkout", "Pago")}}", "color": "morado" },
                { "id": "e3", "nombre": "{{T("Launch", "Lanzamiento")}}", "color": "verde" }
              ],
              "tareas": [
                { "id": "t1", "etapa": "e1", "titulo": "{{T("Product catalog", "Catálogo de productos")}}", "estado": "hecho", "dias": 2, "horas": 6, "horasReales": 5, "por": "Codex" },
                { "id": "t2", "etapa": "e1", "titulo": "{{T("Product page", "Página de producto")}}", "estado": "hecho", "dias": 3, "depende": ["t1"], "horas": 8, "horasReales": 9, "por": "Claude Code" },
                { "id": "t3", "etapa": "e2", "titulo": "{{T("Sign-up form", "Formulario de registro")}}", "estado": "en-curso", "dias": 2, "depende": ["t2"], "por": "Claude Code" },
                { "id": "t4", "etapa": "e2", "titulo": "{{T("Guest checkout", "Compra como invitado")}}", "estado": "revision", "dias": 3, "depende": ["t2"], "por": "Gemini CLI" },
                { "id": "t5", "etapa": "e2", "titulo": "{{T("Payment gateway", "Pasarela de pago")}}", "estado": "bloqueado", "dias": 4, "depende": ["t3"], "notas": "{{T("Waiting for the sandbox keys.", "Faltan las claves de prueba.")}}" },
                { "id": "t6", "etapa": "e3", "titulo": "{{T("Sales dashboard", "Panel de ventas")}}", "dias": 3, "depende": ["t4"] },
                { "id": "t7", "etapa": "e3", "titulo": "{{T("Release notes", "Notas de la versión")}}", "dias": 1, "depende": ["t5", "t6"] }
              ],
              "hitos": [ { "id": "h1", "titulo": "{{T("Go live", "Salida")}}", "depende": ["t7"] } ]
            }
            """;
    }

    [Fact]
    public void Proyectos() => EachLanguage((lang, dir) =>
    {
        using var data = new TempDir();
        var shop = data["shop-web"];
        data.Write("shop-web/shop.plan.json", Plan(lang == "es"));
        var pane = new ProjectsPane(() => [shop], _ => false, (_, _) => { }, (_, _, _) => { },
            new PlanIndex(data["datos/proyectos.json"]), new PlanActivity(data["datos/actividad"]), new CanvasStore(data["datos/canvas"]));
        var ink = Ink.For(true);
        pane.SetInk(ink);
        var list = new StackPanel { Children = { pane.ListTools(), pane.List } };
        var window = Console(ink, list, pane, 250);
        try
        {
            pane.RefreshNow();
            foreach (var view in new[] { "tablero", "cronograma" })
            {
                pane.ShowView(view);
                Settle(window);
                Save(window, Path.Combine(dir, $"proyectos-{view}.png"));
            }
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Especialistas() => EachLanguage((lang, dir) =>
    {
        var es = lang == "es";
        var saved = Specialists.FromExtensions;
        Specialist Make(string name, string role, string instructions, int color, string glyph, string model) => new()
        {
            Id = Specialists.NewId(), Name = name, Role = role, Instructions = instructions, Model = model, Effort = "high",
            Color = Specialist.Colors[color], Glyph = glyph,
            Tools = new() { [Specialist.CanvasTool] = new SpecialistTool { On = true, Ask = false } },
        };
        var reviewer = Make(es ? "Revisor de PRs" : "PR reviewer", es ? "Revisa los cambios antes de subirlos" : "Reviews changes before they go up",
            es ? "Lea el diff completo. Agrupe los comentarios por archivo y marque primero lo que rompe algo.\nNo cambie el código: solo comente."
               : "Read the whole diff. Group comments by file and flag what breaks something first.\nDon't change the code: only comment.", 0, "search", "opus");
        var tester = Make(es ? "Probador" : "Tester", es ? "Compila y corre las pruebas" : "Builds and runs the tests", "", 2, "flask", "sonnet");
        var writer = Make(es ? "Redactor" : "Writer", es ? "Escribe la documentación" : "Writes the docs", "", 4, "pen", "sonnet");
        foreach (var s in new[] { writer, tester, reviewer }) Specialists.Save(s);
        Specialists.FromExtensions = () => [];
        var pane = new SpecialistsPane();
        var ink = Ink.For(true);
        pane.SetInk(ink);
        var window = Console(ink, pane.List, pane, 250, 1180, 760);
        try
        {
            pane.Reload();
            Settle(window);
            Save(window, Path.Combine(dir, "especialistas.png"));
        }
        finally
        {
            window.Close();
            Specialists.FromExtensions = saved;
            foreach (var s in new[] { writer, tester, reviewer }) Specialists.Delete(s);
        }
    });

    [Fact]
    public void Extensiones() => EachLanguage((lang, dir) =>
    {
        var es = lang == "es";
        string T(string en, string sp) => es ? sp : en;
        IReadOnlyList<ExtensionCard> cards =
        [
            new("claupet.piper", "Piper voice", T("Natural voices in 30 languages that run on your computer, offline.", "Voces naturales en 30 idiomas que corren en el equipo, sin internet."),
                [ExtensionSlots.TextToSpeech], "ext:claupet.piper", Official: true, Installed: "1.2.0", Latest: "1.3.0", Update: true, Downloads: 4120),
            new("claupet.ollama", "Ollama", T("Use a local Ollama model as the pet's and the island's assistant.", "Usa un modelo de Ollama como asistente de la mascota y la isla."),
                [ExtensionSlots.Assistant], "ext:claupet.ollama", Official: true, Installed: "2.0.1", Latest: "2.0.1", Downloads: 6800),
            new("claupet.pomodoro", "Pomodoro", T("/focus 25 starts a pomodoro; the pet lets you know when it's over.", "/foco 25 empieza un pomodoro; la mascota avisa al terminar."),
                [ExtensionSlots.Skill], "ext-cat:claupet.pomodoro", Official: true, Latest: "1.0.4", Downloads: 2300),
            new("claupet.deepgram", "Deepgram", T("Fast cloud dictation with punctuation.", "Dictado en la nube, rápido y con puntuación."),
                [ExtensionSlots.SpeechToText], "ext-cat:claupet.deepgram", Official: true, Latest: "0.9.2", Downloads: 1100, Percent: 42),
            new("claupet.gato-pixel", T("Pixel cat", "Gato pixel"), T("A 16-bit pet with 12 animations.", "Una mascota de 16 bits con 12 animaciones."),
                [ExtensionSlots.Pet], "ext-cat:claupet.gato-pixel", Official: true, Latest: "1.1.0", Downloads: 9500),
            new("claupet.contratos", T("Contracts", "Contratos"), T("Your project's rules, read by every agent.", "Las reglas de su proyecto, para todos los agentes."),
                [ExtensionSlots.Skill], "ext-cat:claupet.contratos", Official: true, Latest: "1.0.0", Downloads: 870),
        ];
        var page = new SettingsPage(ExtensionsPanel.PageId, L.T("Extensiones"),
            L.T("Habilidades, voces, mascotas y modelos. Las oficiales vienen firmadas por Claupet; también puede soltar un .claupet sobre la mascota."), null,
            [
                new(RowKind.Market, L.T("Extensiones"), "ext-market", T("Verified official catalog · 3 h ago", "Catálogo oficial verificado · hace 3 h"),
                    Place: RowPlace.Console, Market: cards,
                    Icons:
                    [
                        new(RowIconKind.Refresh, L.T("Buscar actualizaciones"), "ext-catalog"),
                        new(RowIconKind.Package, L.T("Instalar desde archivo .claupet"), "ext-install", File: "*.claupet"),
                        new(RowIconKind.Sliders, L.T("Ranuras y API local"), "ext-more"),
                    ]),
            ]);
        var ink = Ink.For(true);
        var view = new SettingsView();
        view.Show(page, ink, rebuild: true);
        var window = Console(ink, null, new ScrollViewer { Content = new Border { Padding = new Avalonia.Thickness(32, 28), Child = view } }, width: 1080, height: 720);
        try
        {
            Settle(window, 3);
            Save(window, Path.Combine(dir, "extensiones.png"));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Uso() => EachLanguage((lang, dir) =>
    {
        var es = lang == "es";
        var view = new UsageView { Palette = Theme.DarkTheme };
        var window = new Window { Width = UsageView.ViewWidth, Height = 470, Content = view };
        window.Show();
        try
        {
            var personal = new Account { Label = "Personal", ConfigDir = "C:\\ejemplo\\personal" };
            var work = new Account { Label = es ? "Trabajo" : "Work", ConfigDir = "C:\\ejemplo\\trabajo" };
            var now = DateTimeOffset.Now;
            var local = new LocalTotals { Responses = 86, Output = 412_300 };
            local.OutputByModel["opus-5-5"] = 268_000;
            local.OutputByModel["sonnet-5-5"] = 144_300;
            var snapshot = new UsageSnapshot
            {
                Limits =
                [
                    new LimitRow("session", L.T("Sesión"), 34, null, now.AddHours(2).AddMinutes(40)),
                    new LimitRow("week", L.T("Semana"), 58, null, now.AddDays(3)),
                ],
                FetchedAt = now,
            };
            var other = new UsageSnapshot { Limits = [new LimitRow("session", L.T("Sesión"), 12, null, now.AddHours(4))], FetchedAt = now };
            view.Render([personal, work], personal.ConfigDir,
                new Dictionary<string, UsageSnapshot> { [personal.ConfigDir] = snapshot, [work.ConfigDir] = other }, new Dictionary<string, Profile>
                {
                    [personal.ConfigDir] = new("you@example.com", null, "Max", false),
                    [work.ConfigDir] = new("you@company.example", null, "Team", true),
                }, local, DateTime.Now);
            var report = UsageReport.Build([new UsageRecord(Agents.Codex, Agents.Codex, "s", "gpt-5.5", null, null, now, new UsageSums { Responses = 2, Output = 61_000 })],
                UsagePeriod.Today, now.AddMinutes(1));
            view.SetAgents(
            [
                new AgentSnapshot(new AgentAccount { Kind = Agents.Codex, Label = Agents.Name(Agents.Codex), Folder = "x" }, Agents.Name(Agents.Codex), true,
                    [new AgentLimit(L.T("Sesión (5 h)"), 22, now.AddHours(3), 300), new AgentLimit(L.T("Semana"), 41, now.AddDays(4), 10080)],
                    [new AgentSession(Agents.Codex, "s", null, null, now.AddMinutes(-14), 3)], 1, 3, 0),
            ], report);
            Settle(window, 3);
            Save(window, Path.Combine(dir, "uso.png"));
        }
        finally { window.Close(); }
    });
}
