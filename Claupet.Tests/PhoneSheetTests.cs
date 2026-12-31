using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Un plan y un canvas con las palabras del protocolo del teléfono, y mover una tarea sin pisar a otros.</summary>
public sealed class PhoneSheetTests
{
    const string Plan = """
        { "claupet": "plan/1", "titulo": "Tienda", "inicio": "2026-11-03",
          "etapas": [ { "id": "e1", "nombre": "Diseño" } ],
          "tareas": [
            { "id": "t1", "titulo": "Catálogo", "etapa": "e1", "estado": "hecho", "dias": 2, "por": "Codex" },
            { "id": "t2", "titulo": "Página", "etapa": "no-está", "estado": "en-curso", "depende": ["t1"], "responsable": "Ana", "por": "Claude Code", "notas": "Con fotos." },
            { "id": "t3", "titulo": "Pagos", "estado": "bloqueado", "dias": 3, "depende": ["t2"], "responsable": "Gemini" },
            { "titulo": "Sin id", "inicio": "2026-11-04" },
            { "id": "t5", "titulo": "Textos", "estado": "revision", "inicio": "2026-11-04" }
          ],
          "hitos": [ { "id": "h1", "titulo": "Entrega", "fecha": "2026-11-20" } ] }
        """;

    static string Text(JsonNode? node) => (string)node!;

    static PlanEntry Entry(string json) => new(Path.Combine("C:", "carpeta-secreta", "a.plan.json"), Path.Combine("C:", "carpeta-secreta"), Claupet.Plan.Parse(json), null, default);

    [Fact]
    public void ElResumenDeUnPlanCuentaSusTareasYSuÚltimoDía()
    {
        var brief = PhoneSheet.Brief("p1", Entry(Plan), "tienda");
        Assert.Equal("""{"id":"p1","title":"Tienda","project":"tienda","ends":"2026-11-20","tasks":{"pending":1,"blocked":1,"doing":1,"review":1,"done":1}}""", brief.ToJsonString());

        var empty = PhoneSheet.Brief("p2", Entry("{}"), "");
        Assert.Equal("a", Text(empty["title"])); // sin título, el nombre del archivo
        Assert.Null(empty["ends"]);
    }

    [Fact]
    public void ElPlanEnteroLlevaFechasInclusivasYQuiénHaceCadaTarea()
    {
        var plan = PhoneSheet.Of(Entry(Plan), task => task is "t1" or "t5" ? new PhoneWorker(new("p", task), "s1", AgentKinds.Copilot) : null);
        Assert.Equal("2026-11-20", Text(plan["ends"]));
        Assert.Equal("""[{"id":"e1","name":"Diseño"}]""", plan["stages"]!.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

        var tasks = plan["tasks"]!.AsArray().Select(t => t!.AsObject()).ToList();
        Assert.Equal([("t1", "done", "2026-11-03", "2026-11-04"), ("t2", "doing", "2026-11-05", "2026-11-05"), ("t3", "blocked", "2026-11-06", "2026-11-08"),
            ("t4", "pending", "2026-11-04", "2026-11-04"), ("t5", "review", "2026-11-04", "2026-11-04")],
            tasks.Select(t => (Text(t["id"]), Text(t["state"]), Text(t["starts"]), Text(t["ends"]))));
        Assert.Equal(["e1", null, null, null, null], tasks.Select(t => (string?)t["stage"]));
        Assert.Equal("Con fotos.", Text(tasks[1]["notes"]));

        // La hace una persona, aunque un agente la cambió; «Gemini» es un agente; una terminada no tiene sesión.
        Assert.Equal([("codex", "Codex"), (null, null), ("gemini", "Gemini CLI"), (null, null), ("copilot", "Copilot CLI")],
            tasks.Select(t => ((string?)t["agent"], (string?)t["agent_name"])));
        Assert.Equal([false, false, false, false, true], tasks.Select(t => t.ContainsKey("session")));
        Assert.DoesNotContain("secreta", plan.ToJsonString());
    }

    static readonly DateTimeOffset Saved = DateTimeOffset.FromUnixTimeSeconds(1_790_000_000);

    static CanvasDoc Canvas(params CanvasSection[] sections) =>
        new() { Id = "20261231-a1b2c3", Title = "Informe", Folder = Path.Combine("C:", "carpeta-secreta"), Version = 7, Updated = Saved, Sections = [.. sections] };

    [Fact]
    public void ElCanvasLlevaElTextoQueSeLeeYLosComentariosSinResolver()
    {
        var doc = Canvas([.. CanvasKinds.All.Select((k, i) => new CanvasSection { Id = "s" + i, Kind = k, Content = "contenido", Language = k == CanvasKinds.Code ? "python" : null })]);
        doc.Comments =
        [
            new() { Id = "c2", SectionId = "s0", Text = "Después", Author = "Codex", Created = Saved.AddSeconds(5), ParentId = "c1" },
            new() { Id = "c1", SectionId = "s0", Text = "Antes", Author = CanvasJson.User, Created = Saved, Quote = "cont" },
            new() { Id = "c3", SectionId = "s0", Text = "Ya está", Resolved = true },
            new() { Id = "c4", SectionId = "s1", Text = "Otra" },
        ];

        var canvas = PhoneSheet.Of(doc);
        Assert.Equal(("Informe", 7, 1_790_000_000L), (Text(canvas["title"]), (int)canvas["version"]!, (long)canvas["saved"]!));
        var sections = canvas["sections"]!.AsArray();
        Assert.Equal(CanvasKinds.All, sections.Select(s => Text(s!["kind"])));
        Assert.Equal(["markdown", "code", "diagram", "data"], sections.Where(s => Text(s!["text"]).Length > 0).Select(s => Text(s!["kind"])));
        Assert.Equal("""[{"id":"c1","author":null,"at":1790000000,"quote":"cont","text":"Antes"},{"id":"c2","author":"Codex","at":1790000005,"quote":null,"text":"Despu\u00E9s"}]""", sections[0]!["comments"]!.ToJsonString());
        Assert.Equal((null, 0L), ((string?)sections[1]!["comments"]![0]!["author"], (long)sections[1]!["comments"]![0]!["at"]!)); // sin fecha, nunca negativa
        Assert.DoesNotContain("secreta", canvas.ToJsonString());

        Assert.Equal("""{"id":"20261231-a1b2c3","title":"Informe","project":"tienda","version":7,"comments":3}""", PhoneSheet.Brief(CanvasSummary.Of(doc), "tienda").ToJsonString());
    }

    [Fact]
    public void UnCanvasEnormeSeCortaYSeDice()
    {
        CanvasSection Section(int i) => new() { Id = "s" + i, Kind = CanvasKinds.Markdown, Content = new string('a', 39_999) + "\U0001F600" + new string('b', 20_000) };
        var one = PhoneSheet.Of(Canvas(Section(0), new() { Id = "s1", Kind = CanvasKinds.Code, Content = "x" }))["sections"]!;
        Assert.Equal((39_999, true), (Text(one[0]!["text"]).Length, (bool)one[0]!["cut"]!)); // sin partir el emoji
        Assert.False((bool)one[1]!["cut"]!);

        var many = PhoneSheet.Of(Canvas([.. Enumerable.Range(0, 400).Select(Section)]));
        Assert.InRange(many.ToJsonString().Length, 1, 8 << 20); // lo más que lee claupet-link
        Assert.Equal(200, many["sections"]!.AsArray().Count);
    }

    // ── Mover una tarea ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void MoverComparaConLoQueHayYAnotaQueFueLaPersona()
    {
        using var dir = new TempDir();
        var path = dir.Write("a.plan.json", Plan);
        var activity = new PlanActivity(dir["actividad"]);
        bool Move(string task, PlanState from, PlanState to) => PlanTools.Move(path, task, from, to, activity, "Persona");
        PlanTask Now(int i) => PlanIndex.Read(path, dir.Path).Plan!.Tasks[i];

        Assert.True(Move("t2", PlanState.Doing, PlanState.Review));
        Assert.Equal((PlanState.Review, "Claude Code", "Con fotos."), (Now(1).State, Now(1).Editor, Now(1).Notes));
        var moved = Assert.Single(activity.Read(path));
        Assert.Equal(("Persona", "state", "t2", PlanState.Review), (moved.Who, moved.Kind, moved.Task, moved.State));

        // Ya está ahí: no se escribe otra vez. En otro lado, la movió otro.
        var written = File.ReadAllText(path);
        Assert.True(Move("t2", PlanState.Doing, PlanState.Review));
        Assert.False(Move("t2", PlanState.Doing, PlanState.Done));
        Assert.False(Move("no-está", PlanState.Doing, PlanState.Done));
        Assert.Equal(written, File.ReadAllText(path));
        Assert.Single(activity.Read(path));

        // La que no tiene id se cambia en su lugar, sin agregar otra.
        Assert.True(Move("t4", PlanState.Pending, PlanState.Doing));
        Assert.Equal((5, PlanState.Doing, "Sin id"), (PlanIndex.Read(path, dir.Path).Plan!.Tasks.Count, Now(3).State, Now(3).Title));

        File.Delete(path);
        Assert.False(Move("t2", PlanState.Review, PlanState.Done));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task DosQueMuevenLaMismaTareaALaVezNoSePisan()
    {
        using var dir = new TempDir();
        var path = dir.Write("a.plan.json", Plan);
        var activity = new PlanActivity(dir["actividad"]);
        PlanState[] places = [PlanState.Pending, PlanState.Review, PlanState.Done, PlanState.Blocked];

        var moved = await Task.WhenAll(places.Select(to => Task.Run(() => PlanTools.Move(path, "t2", PlanState.Doing, to, activity, "Persona"))));

        var won = places[Array.IndexOf(moved, true)];
        Assert.Single(moved, m => m);
        Assert.Equal(won, PlanIndex.Read(path, dir.Path).Plan!.Tasks[1].State);
        Assert.Equal(won, Assert.Single(activity.Read(path)).State);
    }
}
