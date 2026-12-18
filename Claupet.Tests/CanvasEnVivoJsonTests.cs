using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>
/// Canvas en vivo: la entrada de canvas_create y canvas_edit llega a pedazos (input_json_delta) y se lee a medias. Cortada
/// en cualquier punto, lo que se lee es siempre el comienzo de lo que va a quedar: nunca una letra que después cambia.
/// </summary>
public sealed class CanvasEnVivoJsonTests
{
    static string Json(JsonNode node) => node.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Default });

    [Fact]
    public void UnTextoCortadoTraeLoQueLlegoSinEscapesAMedias()
    {
        Assert.Equal(new PartialString("Hola", false), PartialJson.Parse("\"Hola"));
        Assert.Equal(new PartialString("a\nb", false), PartialJson.Parse("\"a\\nb"));
        Assert.Equal(new PartialString("a", false), PartialJson.Parse("\"a\\")); // la barra sola espera
        Assert.Equal(new PartialString("a", false), PartialJson.Parse("\"a\\u00")); // el \u sin sus cifras, también
        Assert.Equal(new PartialString("añ", false), PartialJson.Parse("\"a\\u00f1"));
        Assert.Equal(new PartialString("\"x\"\\/", true), PartialJson.Parse("\"\\\"x\\\"\\\\\\/\""));
    }

    [Fact]
    public void UnEmojiLlegaConSusDosMitadesOSeEspera()
    {
        // 😀 es 😀: con la primera mitad sola no se muestra nada.
        Assert.Equal(new PartialString("ok", false), PartialJson.Parse("\"ok\\ud83d"));
        Assert.Equal(new PartialString("ok", false), PartialJson.Parse("\"ok\\ud83d\\ud"));
        Assert.Equal(new PartialString("ok😀", false), PartialJson.Parse("\"ok\\ud83d\\ude00"));
        // Una mitad que no tiene pareja: el reemplazo, y sigue.
        Assert.Equal(new PartialString("�\nn", false), PartialJson.Parse("\"\\ud83d\\nn"));
        Assert.Equal(new PartialString("😀", true), PartialJson.Parse("\"😀\""));
        Assert.Equal(new PartialString("a", false), PartialJson.Parse("\"a" + "😀"[0])); // sin escape, la mitad sola espera
    }

    [Fact]
    public void LasClavesSinValorNoAparecenYLosNumerosAMediasNoTerminan()
    {
        var o = Assert.IsType<PartialObject>(PartialJson.Parse("{\"id\":\"2026\",\"op"));
        Assert.Single(o.Members);
        o = Assert.IsType<PartialObject>(PartialJson.Parse("{\"id\":\"x\",\"n\":12"));
        Assert.Equal(new PartialScalar("12", false), o["n"]);
        o = Assert.IsType<PartialObject>(PartialJson.Parse("{\"n\":12,\"t\":tr"));
        Assert.Equal(new PartialScalar("12", true), o["n"]);
        Assert.Null(o["t"]);
        Assert.True(Assert.IsType<PartialObject>(PartialJson.Parse("{\"a\":[1,true,null,{\"b\":\"c\"}]} ")).Complete);
        Assert.Null(PartialJson.Parse(""));
        Assert.Null(PartialJson.Parse("   "));
    }

    [Fact]
    public void LoQueNoEsJsonCortaLaLecturaAhi()
    {
        var o = Assert.IsType<PartialObject>(PartialJson.Parse("{\"a\":\"b\", nope: 1}"));
        Assert.Equal(new PartialString("b", true), o["a"]);
        Assert.False(o.Complete);
    }

    /// <summary>Una edición con todo lo difícil: saltos, comillas, barras, tildes, ñ, un emoji escapado y uno sin escapar.</summary>
    static readonly JsonObject Edit = new()
    {
        ["id"] = "20261216-4bc108",
        ["ops"] = new JsonArray(
            new JsonObject { ["op"] = "insert", ["after"] = "s2", ["kind"] = "markdown", ["title"] = "Riesgos", ["content"] = "## Riesgos\n- Un tema \"propio\" con poco contraste\\n; año 😀 y é\n\t- fin" },
            new JsonObject { ["op"] = "edit", ["id"] = "s3", ["find"] = "12 de enero, después de una semana", ["replace"] = "19 de enero, después de dos semanas 😀" }),
    };

    [Fact]
    public void CortadaEnCualquierPuntoSiempreEsElComienzoDeLoQueQueda()
    {
        foreach (var ascii in new[] { true, false })
        {
            // Con los emojis y las tildes escapados (\uXXXX, como los manda Claude Code) y sin escapar.
            var full = ascii ? Json(Edit) : Edit.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            var final = CanvasDraft.Read(CanvasDraft.Edit, full)!;
            Assert.True(final.Complete);
            Assert.Equal("## Riesgos\n- Un tema \"propio\" con poco contraste\\n; año 😀 y é\n\t- fin", final.Ops[0].Content);
            Assert.Equal("19 de enero, después de dos semanas 😀", final.Ops[1].Replace);
            var before = new Dictionary<(int, int), int>();
            for (var cut = 0; cut <= full.Length; cut++)
            {
                var draft = CanvasDraft.Read(CanvasDraft.Edit, full[..cut]);
                if (draft is null) continue;
                Assert.True(draft.CanvasId is null || draft.CanvasId == "20261216-4bc108");
                for (var i = 0; i < draft.Ops.Count; i++)
                {
                    var op = draft.Ops[i];
                    var expected = final.Ops[i];
                    // Los cortos, enteros o nada.
                    Assert.True(op.Op is null || op.Op == expected.Op, $"corte {cut}: op {op.Op}");
                    Assert.True(op.Id is null || op.Id == expected.Id);
                    Assert.True(op.After is null || op.After == expected.After);
                    Assert.True(op.Kind is null || op.Kind == expected.Kind);
                    // Los largos, siempre el comienzo del final, y nunca más cortos que antes.
                    foreach (var (now, end, slot) in new[] { (op.Content, expected.Content, 0), (op.Find, expected.Find, 1), (op.Replace, expected.Replace, 2), (op.Title, expected.Title, 3) })
                    {
                        if (now is null) continue;
                        Assert.True(end!.StartsWith(now, StringComparison.Ordinal), $"corte {cut}: «{now}» no es el comienzo de «{end}»");
                        Assert.DoesNotContain('�', now);
                        Assert.True(now.Length >= before.GetValueOrDefault((i, slot)), $"corte {cut}: el texto se achicó");
                        before[(i, slot)] = now.Length;
                    }
                    if (op.ContentDone) Assert.Equal(expected.Content, op.Content);
                    if (op.ReplaceDone) Assert.Equal(expected.Replace, op.Replace);
                    if (op.FindDone) Assert.Equal(expected.Find, op.Find);
                }
            }
        }
    }

    [Fact]
    public void CanvasCreateLeeSusSeccionesComoInsertSinId()
    {
        var input = new JsonObject
        {
            ["title"] = "Notas",
            ["sections"] = new JsonArray(new JsonObject { ["kind"] = "markdown", ["content"] = "# Hola" }, new JsonObject { ["kind"] = "code", ["language"] = "py", ["content"] = "print(1)" }),
        };
        var text = Json(input);
        var draft = CanvasDraft.Read(CanvasDraft.Create, text[..(text.IndexOf("print", StringComparison.Ordinal) + 3)])!;
        Assert.Null(draft.CanvasId);
        Assert.Equal("Notas", draft.Title);
        Assert.Equal(2, draft.Ops.Count);
        Assert.All(draft.Ops, op => Assert.Equal("insert", op.Op));
        Assert.Equal(("# Hola", true), (draft.Ops[0].Content, draft.Ops[0].ContentDone));
        Assert.Equal(("pri", false), (draft.Ops[1].Content, draft.Ops[1].ContentDone));
        Assert.Equal("py", draft.Ops[1].Language);
    }

    [Fact]
    public void SoloSeEscribenEnVivoLasHerramientasDeCanvasQueCrean()
    {
        Assert.Equal(CanvasDraft.Edit, CanvasDraft.ToolOf("mcp__claupet-canvas__canvas_edit"));
        Assert.Equal(CanvasDraft.Create, CanvasDraft.ToolOf("mcp__claupet-canvas__canvas_create"));
        Assert.Null(CanvasDraft.ToolOf("mcp__claupet-canvas__canvas_read"));
        Assert.Null(CanvasDraft.ToolOf("mcp__otro__canvas_edit"));
        Assert.Null(CanvasDraft.ToolOf("Edit"));
        Assert.Null(CanvasDraft.ToolOf(null));
    }
}
