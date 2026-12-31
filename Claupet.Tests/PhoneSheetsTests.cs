using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Los planes y los canvas que Claupet Console les cuenta a los teléfonos, y lo que hace cuando uno los cambia.</summary>
public sealed class PhoneSheetsTests
{
    static string Plan(string title, string state = "en-curso") =>
        $$"""{ "titulo": "{{title}}", "inicio": "2026-11-03", "tareas": [ { "id": "t1", "titulo": "Catálogo", "estado": "{{state}}", "por": "Codex" } ] }""";

    static string Text(JsonNode? node) => (string)node!;

    /// <summary>Dos proyectos y sus canvas, en una carpeta temporal. Todo pasa en el hilo de la interfaz, como en la Console.</summary>
    sealed class Scene : IDisposable
    {
        public TempDir Dir { get; } = new();
        public PlanIndex Index { get; }
        public PlanActivity Activity { get; }
        public CanvasStore Store { get; }
        public PhoneSheets Sheets { get; }
        public List<PhoneWorker> Workers { get; } = [];
        public List<string> Folders { get; }
        public JsonArray Plans { get; private set; } = [];
        public JsonArray Canvases { get; private set; } = [];
        public int Told { get; private set; }
        public List<(string Kind, string Id, JsonObject Sheet)> Shown { get; } = [];
        public List<string> Moved { get; } = [];

        public Scene()
        {
            Folders = [Dir["uno/tienda"], Dir["dos/tienda"]];
            foreach (var folder in Folders) Directory.CreateDirectory(folder);
            (Index, Activity, Store) = (new PlanIndex(Dir["datos/proyectos.json"]), new PlanActivity(Dir["datos/actividad"]), new CanvasStore(Dir["datos/canvas"]));
            Sheets = new PhoneSheets(Index, Activity, Store, () => new PhoneScope([.. Folders],
                f => $"{Path.GetFileName(f)} ({Path.GetFileName(Path.GetDirectoryName(f))})", [.. Workers]));
            Sheets.Listed += (plans, canvases) => (Plans, Canvases, Told) = (plans, canvases, Told + 1);
            Sheets.Shown += (kind, id, sheet) => Shown.Add((kind, id, sheet));
            Sheets.PlanMoved += Moved.Add;
        }

        public void Start()
        {
            Sheets.Start();
            Headless.Until(() => Told > 0);
        }

        public IEnumerable<(string Title, string Project)> Names(JsonArray list) => list.Select(p => (Text(p!["title"]), Text(p["project"])));

        public string Do(PhoneOrder order)
        {
            var reply = Sheets.DoAsync(order);
            Headless.Until(() => reply.IsCompleted, 60);
            return reply.Result;
        }

        public string Move(string plan, string task, string from, string to) => Do(new PhoneOrder(1, "", Move: new PhoneMove(plan, task, from, to)));
        public string Comment(string canvas, string section, string text, string message = "m-1") => Do(new PhoneOrder(1, "", message, text, Comment: new PhoneComment(canvas, section)));

        public void Dispose()
        {
            Sheets.Dispose();
            Dir.Dispose();
        }
    }

    [Fact]
    public void SeCuentanPorProyectoSinLoDesvinculadoNiDóndeEstán() => Headless.Run(() =>
    {
        using var scene = new Scene();
        File.SetLastWriteTime(scene.Dir.Write("uno/tienda/planes/a.plan.json", Plan("Viejo")), new DateTime(2026, 11, 1));
        File.SetLastWriteTime(scene.Dir.Write("dos/tienda/b.plan.json", Plan("Nuevo")), new DateTime(2026, 11, 2));
        // Agregado a mano, en una subcarpeta de un proyecto, más honda de lo que se busca.
        var deep = scene.Dir.Write("dos/tienda/1/2/3/4/5/c.plan.json", Plan("Hondo"));
        File.SetLastWriteTime(deep, new DateTime(2026, 10, 1));
        scene.Index.Add(deep);
        scene.Dir.Write("uno/tienda/roto.plan.json", "{ no es");
        scene.Store.Create("Uno", null, folder: scene.Folders[0]);
        scene.Store.Create("Suelto", null);
        var deleted = scene.Store.Create("Borrado", null, folder: scene.Folders[0]);
        scene.Store.Delete(deleted.Id);

        scene.Start();
        Assert.Equal([("Nuevo", "tienda (dos)"), ("Viejo", "tienda (uno)"), ("Hondo", "tienda (dos)")], scene.Names(scene.Plans));
        Assert.Equal([("Suelto", ""), ("Uno", "tienda (uno)")], scene.Names(scene.Canvases));
        var said = scene.Plans.ToJsonString() + scene.Canvases.ToJsonString();
        Assert.DoesNotContain(".plan.json", said);
        Assert.DoesNotContain(Path.GetFileName(scene.Dir.Path), said);

        // Desvincular en Proyectos se nota ya, en los dos.
        scene.Index.Hide(scene.Folders[0]);
        scene.Index.HidePlan(deep);
        Headless.Until(() => scene.Plans.Count == 1 && scene.Canvases.Count == 1);
        Assert.Equal("Nuevo", Text(scene.Plans[0]!["title"]));
        Assert.Equal("Suelto", Text(scene.Canvases[0]!["title"]));
    });

    [Fact]
    public void LoDeUnWorktreeDeSesiónEsDeSuProyecto() => Headless.Run(() =>
    {
        using var scene = new Scene();
        // Como los deja git: el del worktree es un archivo que lleva al del proyecto.
        scene.Dir.Write("uno/tienda/.git/worktrees/x/commondir", "../..");
        scene.Dir.Write("uno/tienda-sesion-20261231-120000/.git", "gitdir: " + scene.Dir["uno/tienda/.git/worktrees/x"]);
        scene.Index.Add(scene.Dir.Write("uno/tienda-sesion-20261231-120000/planes/a.plan.json", Plan("De la sesión")));
        scene.Store.Create("De la sesión", "Codex", folder: scene.Dir["uno/tienda-sesion-20261231-120000"]);
        // Y uno agregado a mano de un repositorio que no está vinculado.
        scene.Dir.Write("tres/otro/.git/HEAD", "ref: refs/heads/main");
        scene.Index.Add(scene.Dir.Write("tres/otro/planes/b.plan.json", Plan("De otro")));

        scene.Start();
        Assert.Equal([("De la sesión", "tienda (uno)"), ("De otro", "otro (tres)")], scene.Names(scene.Plans).Order());
        Assert.Equal([("De la sesión", "tienda (uno)")], scene.Names(scene.Canvases));
    });

    [Fact]
    public void EnteroVaSoloElQueSeMiraYOtraVezAlCambiarSuArchivo() => Headless.Run(() =>
    {
        using var scene = new Scene();
        var path = scene.Dir.Write("uno/tienda/a.plan.json", Plan("Mirado"));
        var other = scene.Dir.Write("uno/tienda/b.plan.json", Plan("Otro"));
        scene.Workers.Add(new PhoneWorker(new PlanTaskRef(path, "t1"), "pestaña", AgentKinds.Claude));
        scene.Start();
        Assert.Empty(scene.Shown);

        var id = PhoneId.Of(path);
        scene.Sheets.Watch(PhoneSheet.Plan, [id, path, "..", "no-está"]); // lo que no es un id suyo no es de nada
        Headless.Until(() => scene.Shown.Count > 0);
        var first = Assert.Single(scene.Shown);
        Assert.Equal((PhoneSheet.Plan, id, "Mirado", "pestaña"), (first.Kind, first.Id, Text(first.Sheet["title"]), Text(first.Sheet["tasks"]![0]!["session"])));

        // Otro proceso cambia los dos: el resumen de ambos y entero solo el que se mira.
        File.WriteAllText(other, Plan("Otro cambiado", "hecho"));
        File.WriteAllText(path, Plan("Mirado", "hecho"));
        Headless.Until(() => scene.Shown.Count > 1 && scene.Plans.All(p => (int)p!["tasks"]!["done"]! == 1));
        Assert.All(scene.Shown, s => Assert.Equal(id, s.Id));
        Assert.Equal("done", Text(scene.Shown[^1].Sheet["tasks"]![0]!["state"]));

        // Uno nuevo aparece y uno borrado se va, sin que nadie pregunte.
        scene.Dir.Write("dos/tienda/planes/c.plan.json", Plan("Recién hecho"));
        File.Delete(other);
        Headless.Until(() => scene.Names(scene.Plans).Select(p => p.Title).Order().SequenceEqual(["Mirado", "Recién hecho"]));

        // Se cerró en el teléfono: ya no se manda.
        var count = scene.Shown.Count;
        scene.Sheets.Watch(PhoneSheet.Plan, []);
        PlanTools.SetState(path, "t1", PlanState.Review); // como lo hace una IA: escribe al lado y lo pone en su lugar
        Headless.Until(() => scene.Plans.Any(p => (int)p!["tasks"]!["review"]! == 1));
        Assert.Equal(count, scene.Shown.Count);
    });

    [Fact]
    public void ElCanvasQueSeMiraVaAlCambiar() => Headless.Run(() =>
    {
        using var scene = new Scene();
        var seen = scene.Store.Create("Visto", "Codex", [new CanvasOp("insert", Content: "Hola")]);
        var other = scene.Store.Create("Otro", "Codex");
        scene.Start();
        scene.Sheets.Watch(PhoneSheet.Canvas, [seen.Id]);
        Headless.Until(() => scene.Shown.Count == 1);

        using var watcher = new CanvasWatcher(scene.Store);
        watcher.Changed += scene.Sheets.CanvasChanged;
        scene.Store.Apply(other.Id, [new CanvasOp("title", Title: "Otro título")], "Codex");
        scene.Store.Apply(seen.Id, [new CanvasOp("append", Id: "s1", Content: " a todos")], "Codex");
        Headless.Until(() => scene.Shown.Count == 2 && scene.Names(scene.Canvases).Any(c => c.Title == "Otro título"));
        Assert.Equal((seen.Id, "Hola a todos", 2), (scene.Shown[1].Id, Text(scene.Shown[1].Sheet["sections"]![0]!["text"]), (int)scene.Shown[1].Sheet["version"]!));
    });

    [Fact]
    public void MoverUnaTareaDiceQuéPasó() => Headless.Run(() =>
    {
        using var scene = new Scene();
        var path = scene.Dir.Write("uno/tienda/a.plan.json", Plan("Tienda"));
        var id = PhoneId.Of(path);
        scene.Start();
        scene.Sheets.Watch(PhoneSheet.Plan, [id]);

        Assert.Equal(PhoneReply.Done, scene.Move(id, "t1", "doing", "review"));
        Assert.Equal(PlanState.Review, PlanIndex.Read(path, "").Plan!.Tasks[0].State); // ya guardado
        Assert.Equal(L.T("Usted"), Assert.Single(scene.Activity.Read(path)).Who);
        Headless.Until(() => scene.Moved.Count == 1 && scene.Shown.Any(s => Text(s.Sheet["tasks"]![0]!["state"]) == "review"));
        Assert.Equal(PhoneReply.Done, scene.Move(id, "t1", "doing", "review")); // lo mandó otra vez

        // Otro la movió antes, sin que esto se haya enterado todavía.
        PlanTools.SetState(path, "t1", PlanState.Blocked);
        Assert.Equal(PhoneReply.TooLate, scene.Move(id, "t1", "review", "done"));
        Assert.Equal(PlanState.Blocked, PlanIndex.Read(path, "").Plan!.Tasks[0].State);
        Assert.Equal(PhoneReply.TooLate, scene.Move(id, "t9", "blocked", "done"));
        Assert.Equal(PhoneReply.TooLate, scene.Move(path, "t1", "blocked", "done")); // una ruta no es un id
        Assert.Equal(PhoneReply.NotSupported, scene.Move(id, "t1", "blocked", "frozen"));

        // El disco falla: otro programa tiene el archivo y no lo suelta.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(PhoneReply.Failed, scene.Move(id, "t1", "blocked", "done"));
        Assert.Equal(PlanState.Blocked, PlanIndex.Read(path, "").Plan!.Tasks[0].State);

        File.Delete(path);
        Assert.Equal(PhoneReply.TooLate, scene.Move(id, "t1", "blocked", "done"));
    });

    [Fact]
    public void ComentarEscribeComoLaPersonaUnaVez() => Headless.Run(() =>
    {
        using var scene = new Scene();
        var doc = scene.Store.Create("Informe", "Codex", [new CanvasOp("insert", Content: "Hola")], folder: scene.Folders[0]);
        scene.Start();
        List<CanvasComment> Written() => scene.Store.Load(doc.Id)!.Comments;

        Assert.Equal(PhoneReply.Done, scene.Comment(doc.Id, "s1", " Más corto "));
        Assert.Equal(PhoneReply.Done, scene.Comment(doc.Id, "s1", "Más corto")); // lo mandó otra vez
        var comment = Assert.Single(Written());
        Assert.Equal(("s1", "Más corto", CanvasJson.User), (comment.SectionId, comment.Text, comment.Author));
        Headless.Until(() => (int)scene.Canvases[0]!["comments"]! == 1);

        Assert.Equal(PhoneReply.TooLate, scene.Comment(doc.Id, "s9", "Hola", "m-2"));
        Assert.Equal(PhoneReply.TooLate, scene.Comment("20261231-ffffff", "s1", "Hola", "m-2"));
        Assert.Equal(PhoneReply.TooLate, scene.Comment("../" + doc.Id, "s1", "Hola", "m-2"));
        Assert.Equal(PhoneReply.Failed, scene.Comment(doc.Id, "s1", "  ", "m-2"));
        Assert.Equal(PhoneReply.TooLong, scene.Comment(doc.Id, "s1", new string('a', PhoneSheets.LongestComment + 1), "m-2"));
        Assert.Single(Written());

        // El de un proyecto desvinculado no se ve ni se comenta.
        scene.Index.Hide(scene.Folders[0]);
        Headless.Until(() => scene.Canvases.Count == 0);
        Assert.Equal(PhoneReply.TooLate, scene.Comment(doc.Id, "s1", "Hola", "m-2"));
    });

    [Fact]
    public void SinTeléfonosNoMiraNada() => Headless.Run(() =>
    {
        using var scene = new Scene();
        var path = scene.Dir.Write("uno/tienda/a.plan.json", Plan("Tienda"));
        scene.Sheets.Refresh();
        scene.Sheets.CanvasChanged("x");
        Assert.Equal(PhoneReply.TooLate, scene.Move(PhoneId.Of(path), "t1", "doing", "done"));

        scene.Start();
        scene.Sheets.Stop();
        Assert.Equal(PhoneReply.TooLate, scene.Move(PhoneId.Of(path), "t1", "doing", "done"));
        File.WriteAllText(path, Plan("Tienda", "hecho"));
        Thread.Sleep(600); // más de lo que espera a que un archivo se calme
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, scene.Told);

        scene.Start(); // los teléfonos vuelven
        Headless.Until(() => scene.Told == 2);
        Assert.Equal(1, (int)scene.Plans[0]!["tasks"]!["done"]!);
    });

    [Fact]
    public void ElProyectoSeLlamaComoElDeSusSesiones() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane { PhoneAgents = () => [AgentKinds.Codex], Launch = _ => { } };
        foreach (var where in new[] { "uno", "dos" })
            pane.Add(new TerminalPane.Tab(new TerminalAgent(new AgentOptions(Path.GetDirectoryName(dir.Write($"{where}/tienda/a.txt", "a"))!), a => a()), "cuenta"));
        pane.ReadPhoneStart();
        Headless.Until(() => pane.PhoneStart["projects"]!.AsArray().Count > 1);

        var scope = pane.PhoneScope();
        Assert.Equal(pane.PhoneSessions().Select(s => s.Project), new[] { dir["uno/tienda"], dir["dos/tienda"] }.Select(scope.Name));
        Assert.Contains(dir["uno/tienda"], scope.Folders);
        Assert.Equal("otro", scope.Name(dir["tres/otro"])); // uno que no se ofrece

        // La sesión de una tarea se sabe solo si se abrió para ella.
        Assert.Empty(scope.Workers);
        var task = new PlanTaskRef(dir["uno/tienda/a.plan.json"], "t1");
        pane.Current!.PlanTask = task;
        Assert.Equal(new PhoneWorker(task, pane.Current.Key, AgentKinds.Claude), Assert.Single(pane.PhoneScope().Workers));
        pane.CloseFromPhone(pane.Current.Key);
        Assert.Empty(pane.PhoneScope().Workers);
    });
}
