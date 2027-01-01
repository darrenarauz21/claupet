using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// Lo que pregunta un agente, con las palabras del protocolo del teléfono, y la respuesta que vuelve. Una respuesta dice
/// cuáles opciones se eligieron por su lugar: aquí se vuelven las etiquetas, como al tocarlas en el bloque.
/// </summary>
static class PhoneQuestions
{
    /// <summary>También la que Claupet no puede mostrar con sus opciones: nunca es un permiso para el teléfono.</summary>
    public static bool Is(ApprovalRequest request) => request.IsQuestion || request.Tool == "AskUserQuestion";

    /// <summary>
    /// Las preguntas que se pueden contestar desde el teléfono; null si solo se puede en el equipo. Las respuestas van por el
    /// texto de cada pregunta: con dos iguales no se sabría cuál es cuál.
    /// </summary>
    public static IReadOnlyList<AskedQuestion>? Answerable(ApprovalRequest request) =>
        request is { Asking: not null, Questions: { Count: > 0 } questions } && questions.DistinctBy(q => q.Question).Count() == questions.Count ? questions : null;

    public static JsonObject Of(ApprovalRequest request)
    {
        if (Answerable(request) is { } questions) return new() { ["questions"] = new JsonArray([.. questions.Select(Of)]) };
        using var input = JsonDocument.Parse(request.InputJson);
        var text = AgentSteps.Target("AskUserQuestion", input.RootElement, null);
        return new() { ["questions"] = text.Length > 0 ? new JsonArray(new JsonObject { ["text"] = text }) : [], ["cut"] = true };
    }

    static JsonObject Of(AskedQuestion question) => new()
    {
        ["title"] = question.Header,
        ["text"] = question.Question,
        ["many"] = question.MultiSelect,
        ["options"] = new JsonArray([.. question.Options.Select((option, i) =>
        {
            var said = new JsonObject { ["label"] = option.Label, ["detail"] = option.Description };
            if (question.Previews.ElementAtOrDefault(i) is { Length: > 0 } preview) said["preview"] = preview;
            return said;
        })]),
    };

    /// <summary>Lo elegido en cada pregunta; null si no las contesta todas, y cada una con lo que ofrecía.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>>? Picks(IReadOnlyList<AskedQuestion> questions, JsonElement picked)
    {
        if (picked.ValueKind != JsonValueKind.Array || picked.GetArrayLength() != questions.Count) return null;
        var picks = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var (question, answer) in questions.Zip(picked.EnumerateArray()))
        {
            if (answer.ValueKind != JsonValueKind.Object || !answer.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array) return null;
            var chosen = new List<string>();
            foreach (var option in options.EnumerateArray())
            {
                if (option.ValueKind != JsonValueKind.Number || !option.TryGetInt32(out var at) || at < 0 || at >= question.Options.Count) return null;
                chosen.Add(question.Options[at].Label);
            }
            if (Json.Str(answer, "other") is { } other)
            {
                if (string.IsNullOrWhiteSpace(other)) return null;
                chosen.Add(other.Trim());
            }
            if (chosen.Count == 0 || chosen.Count > 1 && !question.MultiSelect) return null;
            picks[question.Question] = [.. chosen.Distinct()];
        }
        return picks;
    }
}
