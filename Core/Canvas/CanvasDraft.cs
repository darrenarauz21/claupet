namespace Claupet;

/// <summary>
/// Una operación de canvas_create o canvas_edit tal como va llegando: los textos largos (Content, Find, Replace) traen lo que
/// llegó hasta ahora y si ya terminaron; los cortos (Op, Id, After, Kind, Language) solo aparecen cuando llegaron enteros.
/// Title llega a medias como el contenido. Complete: la operación entera ya llegó.
/// </summary>
sealed record CanvasDraftOp(
    string? Op, string? Id = null, string? After = null, string? Kind = null, string? Language = null, string? Title = null,
    string? Content = null, bool ContentDone = false, string? Find = null, bool FindDone = false, string? Replace = null,
    bool ReplaceDone = false, bool Complete = false);

/// <summary>
/// Lo que un agente de la Terminal está escribiendo en Canvas: la entrada de canvas_create o canvas_edit leída a medias
/// (PartialJson). CanvasId es null en canvas_create (el canvas todavía no existe) o mientras no llega el id.
/// </summary>
sealed record CanvasDraft(string Tool, string? CanvasId, string? Title, IReadOnlyList<CanvasDraftOp> Ops, bool Complete)
{
    public const string Server = "claupet-canvas";
    public const string Create = "canvas_create", Edit = "canvas_edit";

    /// <summary>La herramienta de Canvas que se escribe en vivo («canvas_create» o «canvas_edit») de un paso; null si es otra.</summary>
    public static string? ToolOf(string? stepTool) =>
        McpSteps.Parse(stepTool) is (Server, var tool and (Create or Edit)) ? tool : null;

    /// <summary>Lee la entrada a medias de esa herramienta (Create o Edit). Null si todavía no se puede leer nada.</summary>
    public static CanvasDraft? Read(string tool, string partial)
    {
        if (PartialJson.Parse(partial) is not PartialObject input) return null;
        var ops = new List<CanvasDraftOp>();
        if (tool == Create)
        {
            if (input["sections"] is PartialArray sections)
                foreach (var item in sections.Items.OfType<PartialObject>())
                    ops.Add(Op(item) with { Op = "insert", Id = null, After = null });
        }
        else if (input["ops"] is PartialArray list)
            foreach (var item in list.Items.OfType<PartialObject>())
                ops.Add(Op(item));
        return new CanvasDraft(tool, Done(input["id"]), tool == Create ? Done(input["title"]) : null, ops, input.Complete);
    }

    static CanvasDraftOp Op(PartialObject o)
    {
        var (content, contentDone) = Growing(o["content"]);
        var (find, findDone) = Growing(o["find"] ?? o["old"] ?? o["old_text"]);
        var (replace, replaceDone) = Growing(o["replace"] ?? o["new"] ?? o["new_text"]);
        return new CanvasDraftOp(Done(o["op"] ?? o["type"]), Done(o["id"] ?? o["section_id"] ?? o["sectionId"]), Done(o["after"]),
            Done(o["kind"]), Done(o["language"] ?? o["lang"]), Growing(o["title"]).Text, content, contentDone, find, findDone,
            replace, replaceDone, o.Complete);
    }

    /// <summary>Un texto corto: solo cuando llegó entero.</summary>
    static string? Done(PartialValue? value) => value is PartialString { Complete: true } s ? s.Value : null;

    /// <summary>Un texto largo: lo que llegó y si ya terminó.</summary>
    static (string? Text, bool Done) Growing(PartialValue? value) => value switch
    {
        PartialString s => (s.Value, s.Complete),
        PartialScalar { Complete: true } scalar => (scalar.Raw, true),
        _ => (null, false),
    };
}
