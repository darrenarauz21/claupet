using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Lo que un teléfono lee de una sesión: las palabras son las del protocolo de claupet-link.</summary>
public sealed class PhoneTalkTests
{
    static AgentBlock Block(AgentBlockKind kind, string text = "", string? tool = null) => new() { Kind = kind, Text = text, Tool = tool };

    static List<JsonObject> Items(params AgentBlock[] blocks) =>
        [.. PhoneTalk.Of(blocks)["items"]!.AsArray().Select(i => (JsonObject)i!["what"]!)];

    static string What(AgentBlock block) => JsonNode.Parse(Assert.Single(Items(block)).ToJsonString())!.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    [Fact]
    public void CadaBloqueVaConLasPalabrasDelProtocolo()
    {
        var asked = new AgentBlock { Kind = AgentBlockKind.Ask, Text = "Corrija el redondeo", Images = 2, Message = "m-1" };
        Assert.Equal("""{"type":"asked","text":"Corrija el redondeo","attachments":2,"message":"m-1"}""", What(asked));
        Assert.Equal("""{"type":"said","text":"Listo"}""", What(Block(AgentBlockKind.Say, "Listo")));
        Assert.Equal("""{"type":"note","text":"La sesión terminó."}""", What(Block(AgentBlockKind.Notice, "La sesión terminó.")));
        Assert.Equal("""{"type":"ended","seconds":75,"turns":3,"cost":12300,"failed":false}""",
            What(new AgentBlock { Kind = AgentBlockKind.Done, Duration = TimeSpan.FromSeconds(75.9), Turns = 3, Cost = 0.0123 }));
        Assert.Equal("""{"type":"ended","seconds":0,"turns":0,"cost":null,"failed":true}""", What(new AgentBlock { Kind = AgentBlockKind.Done, Failed = true }));

        var step = Block(AgentBlockKind.Step, "src/tax.rs", "Edit");
        (step.State, step.Added, step.Removed, step.Diff, step.Output) = (StepState.Done, 1, 1, ["-a", "+b"], "ok");
        Assert.Equal("""{"type":"step","kind":"edit","verb":"editó","target":"src/tax.rs","summary":"","millis":null,"progress":"done","added":1,"removed":1,"diff":"-a\n+b","output":"ok"}""", What(step));
    }

    static readonly DateTimeOffset Now = new(2026, 12, 31, 15, 0, 0, TimeSpan.Zero);

    static JsonObject Last(AgentTranscript t) => (JsonObject)PhoneTalk.Of(t, true, Now)["items"]!.AsArray()[^1]!["what"]!;

    /// <summary>Lo que hace un comando se lee en palabras, sin abrirlo, y cuánto tardó al terminar.</summary>
    [Fact]
    public void UnComandoDiceQuéHaceYCuántoTardó()
    {
        var now = Now;
        var t = new AgentTranscript { Clock = () => now };
        t.Ask("Pruebe");
        t.Apply("""{"type":"assistant","message":{"id":"m","content":[{"type":"tool_use","id":"b1","name":"Bash","input":{"command":"cd /repo && dotnet test --filter Impuesto","description":"Correr las pruebas del impuesto"}}]}}""");
        Assert.Equal(("Correr las pruebas del impuesto", null), ((string?)Last(t)["summary"], (long?)Last(t)["millis"]));
        now += TimeSpan.FromMilliseconds(4200);
        t.Apply("""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"b1","content":"ok"}]}}""");
        Assert.Equal(4200, (long?)Last(t)["millis"]);

        // Sin descripción no se inventa.
        t.Apply("""{"type":"assistant","message":{"id":"n","content":[{"type":"tool_use","id":"b2","name":"Bash","input":{"command":"ls"}}]}}""");
        Assert.Equal("", (string?)Last(t)["summary"]);
    }

    /// <summary>El paso que dejó algo corriendo aparte responde enseguida: eso no es lo que tardó.</summary>
    [Fact]
    public void LoQueSigueAparteTardaHastaQueTermina()
    {
        var now = Now;
        var t = new AgentTranscript { Clock = () => now };
        t.Ask("Pruebe");
        t.Apply("""{"type":"assistant","message":{"id":"m","content":[{"type":"tool_use","id":"b1","name":"Bash","input":{"command":"npm run dev","run_in_background":true}}]}}""");
        t.Apply("""{"type":"system","subtype":"task_started","task_id":"a","tool_use_id":"b1","task_type":"local_bash","is_backgrounded":true}""");
        now += TimeSpan.FromSeconds(1);
        t.Apply("""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"b1","content":"corre"}]}}""");
        Assert.Null((long?)Last(t)["millis"]);
        now += TimeSpan.FromSeconds(60);
        t.Apply("""{"type":"system","subtype":"task_notification","task_id":"a","tool_use_id":"b1","status":"completed"}""");
        Assert.Equal(61_000, (long?)Last(t)["millis"]);
    }

    const string Init = """{"type":"system","subtype":"init","session_id":"s-1"}""";

    static string Use(string id, string tool, string input, string? parent = null) =>
        """{"type":"assistant","parent_tool_use_id":@P,"message":{"id":"m-@ID","content":[{"type":"tool_use","id":"@ID","name":"@TOOL","input":@INPUT}]}}"""
            .Replace("@P", parent is null ? "null" : $"\"{parent}\"").Replace("@ID", id).Replace("@TOOL", tool).Replace("@INPUT", input);

    static string Returned(string id, string detail = "null", string? parent = null) =>
        """{"type":"user","parent_tool_use_id":@P,"message":{"content":[{"type":"tool_result","tool_use_id":"@ID","content":"ok"}]},"tool_use_result":@DETAIL}"""
            .Replace("@P", parent is null ? "null" : $"\"{parent}\"").Replace("@ID", id).Replace("@DETAIL", detail);

    static string Text(JsonNode? node) => node!.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>Con los eventos que manda Claude Code: un subagente en segundo plano, lo que hace y cómo termina.</summary>
    [Fact]
    public void UnSubagenteDiceQuéHaceYSigueDespuésDelTurno()
    {
        var now = Now;
        var t = new AgentTranscript { Clock = () => now };
        JsonArray Tasks(bool open = true) => PhoneTalk.Of(t, open, now)["tasks"]!.AsArray();
        t.Apply(Init);
        t.Ask("Revise la carpeta");
        t.Apply(Use("a1", "Agent", """{"description":"Revisar carpeta","prompt":"…","run_in_background":true}"""));
        // Todavía sin el aviso de Claude Code: ya se ve.
        Assert.Equal(("Revisar carpeta", "running", true), ((string?)Tasks()[0]!["name"], (string?)Tasks()[0]!["progress"], (bool)Tasks()[0]!["background"]!));
        t.Apply("""{"type":"system","subtype":"task_started","task_id":"x","tool_use_id":"a1","description":"Revisar carpeta","is_backgrounded":true,"task_type":"local_agent"}""");
        t.Apply(Returned("a1", """{"status":"async_launched","agentId":"x"}"""));
        t.Apply("""{"type":"result","subtype":"success","is_error":false,"result":""}""");
        Assert.False(t.Busy);

        now += TimeSpan.FromSeconds(5);
        t.Apply("""{"type":"system","subtype":"task_progress","task_id":"x","tool_use_id":"a1","description":"Running Echo a","usage":{"tool_uses":1},"last_tool_name":"Bash"}""");
        var step = t.Blocks.Single(b => b.Id == "a1").Number;
        Assert.Equal($$"""[{"id":"x","name":"Revisar carpeta","kind":"agent","progress":"running","now":"Running Echo a","steps":1,"since":{{Now.ToUnixTimeSeconds()}},"background":true,"item":"{{step}}"}]""", Text(Tasks()));
        // Lo que se ve en su carril dice más, y en el idioma de Claupet.
        t.Apply(Use("b1", "Bash", """{"command":"cat *.txt","description":"Leer los textos"}""", "a1"));
        t.Apply(Use("b2", "Read", """{"file_path":"LEEME.md"}""", "a1"));
        Assert.Equal(("leyó LEEME.md", 2), ((string?)Tasks()[0]!["now"], (int)Tasks()[0]!["steps"]!));
        Assert.Empty(Tasks(open: false)); // con el agente cerrado no corre nada

        t.Apply("""{"type":"system","subtype":"task_notification","task_id":"x","tool_use_id":"a1","status":"failed","summary":"…"}""");
        Assert.Equal(("failed", ""), ((string?)Tasks()[0]!["progress"], (string?)Tasks()[0]!["now"]));
        now += TimeSpan.FromSeconds(1);
        t.Ask("Otra cosa");
        Assert.Empty(Tasks());
    }

    [Fact]
    public void VaPrimeroLoQueCorreYUnSubagenteQueElTurnoEsperaNoEsDeSegundoPlano()
    {
        var now = Now;
        var t = new AgentTranscript { Clock = () => now };
        t.Apply(Init);
        t.Ask("Revise");
        foreach (var id in new[] { "a", "b", "c" })
        {
            t.Apply(Use(id, "Agent", $$"""{"description":"{{id}}"}"""));
            now += TimeSpan.FromSeconds(1);
        }
        t.Apply(Use("d", "Bash", """{"command":"npm run dev","description":"Servidor","run_in_background":true}"""));
        t.Apply("""{"type":"system","subtype":"task_started","task_id":"d1","tool_use_id":"d","description":"Servidor","task_type":"local_bash"}""");
        t.Apply(Returned("a", """{"status":"completed"}"""));
        var tasks = PhoneTalk.Of(t, true, now)["tasks"]!.AsArray();
        Assert.Equal(["b:agent:running:False", "c:agent:running:False", "Servidor:command:running:True", "a:agent:done:False"],
            tasks.Select(x => $"{x!["name"]}:{x["kind"]}:{x["progress"]}:{(bool)x["background"]!}"));
    }

    /// <summary>Claude Code escribe su lista de a una tarea (TaskCreate y TaskUpdate); los otros agentes, entera.</summary>
    [Fact]
    public void LaListaDeTareasVaComoEstáAhora()
    {
        var t = new AgentTranscript { Clock = () => Now };
        string Todos() => string.Join(",", PhoneTalk.Of(t, true, Now)["todos"]!.AsArray().Select(x => $"{x!["text"]}:{x["state"]}"));
        t.Apply(Init);
        t.Ask("Revise");
        Assert.Equal("", Todos());
        t.Apply(Use("1", "TaskCreate", """{"subject":"Revisar A","description":"…"}"""));
        t.Apply(Returned("1", """{"task":{"id":"1","subject":"Revisar A"}}"""));
        t.Apply(Use("2", "TaskCreate", """{"subject":"Revisar B","description":"…"}"""));
        t.Apply(Returned("2", """{"task":{"id":"2","subject":"Revisar B"}}"""));
        t.Apply(Use("3", "TaskUpdate", """{"taskId":"1","status":"in_progress"}"""));
        Assert.Equal("Revisar A:pending,Revisar B:pending", Todos()); // todavía no responde
        t.Apply(Returned("3", """{"success":true,"taskId":"1","statusChange":{"from":"pending","to":"in_progress"}}"""));
        Assert.Equal("Revisar A:doing,Revisar B:pending", Todos());
        t.Apply(Use("4", "TaskUpdate", """{"taskId":"2","status":"deleted"}"""));
        t.Apply(Returned("4", """{"success":true,"taskId":"2"}"""));
        t.Apply(Use("5", "TaskUpdate", """{"taskId":"1","status":"completed","subject":"Revisar A y C"}"""));
        t.Apply(Returned("5", """{"success":true,"taskId":"1"}"""));
        Assert.Equal("Revisar A y C:done", Todos());

        var whole = new AgentTranscript { Clock = () => Now };
        whole.Ask("Revise");
        whole.AcpUpdate(JsonDocument.Parse("""{"sessionUpdate":"plan","entries":[{"content":"Uno","status":"completed"},{"content":"Dos","status":"in_progress"}]}""").RootElement, []);
        Assert.Equal(["done", "doing"], PhoneTalk.Of(whole, true, Now)["todos"]!.AsArray().Select(x => (string)x!["state"]!));
    }

    /// <summary>Una lista ya hecha no acompaña al pedido siguiente; una a medias, sí.</summary>
    [Fact]
    public void LaListaHechaSeQuedaAtrásConElPedidoSiguiente()
    {
        var now = Now;
        var t = new AgentTranscript { Clock = () => now };
        int Count() => PhoneTalk.Of(t, true, now)["todos"]!.AsArray().Count;
        void Add(string id)
        {
            t.Apply(Use("c" + id, "TaskCreate", """{"subject":"x"}"""));
            t.Apply(Returned("c" + id, $$$"""{"task":{"id":"{{{id}}}","subject":"x"}}"""));
        }
        t.Ask("Uno");
        Add("1");
        now += TimeSpan.FromSeconds(1);
        t.Ask("Dos");
        Assert.Equal(1, Count());
        t.Apply(Use("u", "TaskUpdate", """{"taskId":"1","status":"completed"}"""));
        t.Apply(Returned("u", """{"success":true,"taskId":"1"}"""));
        Assert.Equal(1, Count());
        now += TimeSpan.FromSeconds(1);
        t.Ask("Tres");
        Assert.Equal(0, Count());
        Add("2");
        Assert.Equal(1, Count());
    }

    /// <summary>Por ACP, el título del paso cuenta solo si no es el mismo comando ni el nombre de la herramienta.</summary>
    [Theory]
    [InlineData("""{"command":"npm test","description":"Correr las pruebas"}""", "npm test", "Correr las pruebas")]
    [InlineData("""{"command":"npm test"}""", "Correr las pruebas", "Correr las pruebas")]
    [InlineData("""{"command":"npm test"}""", "`npm test`", "")]
    [InlineData("""{"command":"npm test && npm run lint"}""", "npm test…", "")]
    [InlineData("""{"command":"npm test"}""", "shell", "")]
    [InlineData("""{"cwd":"/repo"}""", "shell", "")]
    public void LosAgentesPorAcpTambiénDicenQuéHaceSiLoDicen(string input, string title, string summary)
    {
        var now = Now;
        var t = new AgentTranscript { Clock = () => now };
        t.Ask("Pruebe");
        void Step(string update) => t.AcpUpdate(JsonDocument.Parse(update).RootElement, []);
        Step($$"""{"sessionUpdate":"tool_call","toolCallId":"1","name":"shell","kind":"execute","title":"{{title}}","status":"in_progress","rawInput":{{input}}}""");
        Assert.Equal((summary, null), ((string?)Last(t)["summary"], (long?)Last(t)["millis"]));
        now += TimeSpan.FromSeconds(2);
        Step("""{"sessionUpdate":"tool_call_update","toolCallId":"1","status":"completed"}""");
        Assert.Equal((summary, 2000), ((string?)Last(t)["summary"], (long?)Last(t)["millis"]));
    }

    [Fact]
    public void LoAdjuntoVaPorSuNombreYSinSusMarcas()
    {
        var asked = new AgentBlock { Kind = AgentBlockKind.Ask, Text = "Revise\n[Imagen #1] a.pdf", Images = 1, Typed = "Revise", Attached = ["Foto 1.jpg", "a.pdf"], Message = "m-1" };
        Assert.Equal("""{"type":"asked","text":"Revise","attachments":2,"names":["Foto 1.jpg","a.pdf"],"message":"m-1"}""", What(asked));
    }

    [Theory]
    [InlineData("Read", "read")]
    [InlineData("Glob", "search")]
    [InlineData("Write", "edit")]
    [InlineData("PowerShell", "run")]
    [InlineData("WebFetch", "other")]
    [InlineData(null, "other")]
    public void CadaHerramientaTieneSuClase(string? tool, string kind) =>
        Assert.Equal(kind, (string?)Items(Block(AgentBlockKind.Step, "x", tool))[0]["kind"]);

    [Fact]
    public void NoVaLoQuePiensaNiLoDeSusSubagentesNiLoQueEsperaRespuesta() =>
        Assert.Empty(Items(Block(AgentBlockKind.Think, "mmm"), Block(AgentBlockKind.Todo), Block(AgentBlockKind.Say),
            new AgentBlock { Kind = AgentBlockKind.Step, Tool = "Read", Parent = "tarea" }, Block(AgentBlockKind.Permission, "cargo test")));

    [Fact]
    public void UnPermisoContestadoDiceCómo()
    {
        AgentBlock Answered(PermissionAnswer answer, bool inSession = false, string? reason = null) =>
            new() { Kind = AgentBlockKind.Permission, Text = "cargo test", Answer = answer, InSession = inSession, Reason = reason };

        Assert.Equal(["allowed_once", "allowed_in_session", "allowed_always", "denied"],
            Items(Answered(PermissionAnswer.Allow), Answered(PermissionAnswer.Allow, inSession: true), Answered(PermissionAnswer.AllowAlways), Answered(PermissionAnswer.Deny))
                .Select(i => (string)i["answer"]!));
        Assert.Equal("""{"type":"answered","answer":"denied","text":"cargo test","choice":"Mejor sin red"}""", What(Answered(PermissionAnswer.Deny, reason: "Mejor sin red")));

        var question = new AgentBlock
        {
            Kind = AgentBlockKind.Permission, Text = "¿Color?", Answer = PermissionAnswer.Allow,
            Questions = [new AskedQuestion("¿Color?", [("Rojo", ""), ("Azul", "")], false), new AskedQuestion("¿Frutas?", [("Uva", ""), ("Pera", "")], true)],
            Picks = new Dictionary<string, IReadOnlyList<string>> { ["¿Color?"] = ["Rojo"], ["¿Frutas?"] = ["Uva", "Pera"] },
        };
        Assert.Equal("""{"type":"answered","answer":"replied","text":"¿Color?","choice":"Rojo\nUva, Pera"}""", What(question));
    }

    [Fact]
    public void LaRespuestaDelTeléfonoLlegaAlBloqueYNoAlAgente()
    {
        Assert.Equal((true, null), Approvals.Extra(Approvals.Allow(inSession: true)));
        Assert.Equal((false, "Mejor sin red"), Approvals.Extra(Approvals.Deny(" Mejor sin red ")));
        foreach (var plain in new[] { Approvals.Allow(), Approvals.Deny(), "no es JSON", "[]", """{"claupet":7}""" })
            Assert.Equal((false, null), Approvals.Extra(plain));

        var permission = new AgentBlock { Kind = AgentBlockKind.Permission, RequestId = "r", Input = new JsonObject() };
        Assert.DoesNotContain("claupet", AgentProtocol.FromIsland(permission, Approvals.Allow(inSession: true))!.Value.Line);
    }

    [Fact]
    public void VanLosÚltimosYElMismoBloqueSiempreConSuId()
    {
        var blocks = Enumerable.Range(0, PhoneTalk.Shown + 1).Select(i => Block(AgentBlockKind.Say, $"{i}")).ToList();
        var talk = PhoneTalk.Of(blocks);
        var items = talk["items"]!.AsArray();

        Assert.True((bool)talk["earlier"]!);
        Assert.Equal(PhoneTalk.Shown, items.Count);
        Assert.Equal("1", (string?)items[0]!["what"]!["text"]);
        Assert.Equal(PhoneTalk.Shown, items.Select(i => (string)i!["id"]!).Distinct().Count());

        // Solo sobraba uno que el teléfono no ve: no hay nada antes.
        Assert.False((bool)PhoneTalk.Of([Block(AgentBlockKind.Think, "mmm"), .. blocks.Skip(1)])["earlier"]!);

        var last = blocks[^1];
        last.Append(" y más");
        var after = PhoneTalk.Of(blocks)["items"]!.AsArray()[^1]!;
        Assert.Equal((string)items[^1]!["id"]!, (string)after["id"]!);
        Assert.Equal($"{PhoneTalk.Shown} y más", (string?)after["what"]!["text"]);
    }

    [Fact]
    public void DeUnTextoEnormeVaSoloElPrincipio() =>
        Assert.Equal(PhoneTalk.Longest, ((string)Items(Block(AgentBlockKind.Say, new string('a', PhoneTalk.Longest * 3)))[0]["text"]!).Length);
}
