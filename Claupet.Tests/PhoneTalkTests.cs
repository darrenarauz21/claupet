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
        Assert.Equal("""{"type":"step","kind":"edit","verb":"editó","target":"src/tax.rs","progress":"done","added":1,"removed":1,"diff":"-a\n+b","output":"ok"}""", What(step));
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
