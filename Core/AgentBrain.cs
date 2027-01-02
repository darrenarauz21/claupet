using System.Text;

namespace Claupet;

/// <summary>
/// El asistente cuando responde otro agente instalado (Codex, Gemini CLI, Copilot CLI u OpenCode), con su cuenta y sin
/// herramientas (AgentAsk): no busca en internet, no lee archivos (se los entrega Claupet: AgentFiles) ni corre comandos.
/// Contesta de una vez, no por partes.
/// model null: «Automático», los que convienen a lo que pide la pregunta (AutoModel), hasta uno que la cuenta tenga.
/// </summary>
sealed class AgentBrain(string kind, string? model) : IAssistantBrain
{
    public string Name => AgentKinds.Label(kind);
    public string Kind => kind;

    /// <summary>Qué clase de error fue el último; None si respondió.</summary>
    public AskProblem Problem { get; private set; }

    /// <summary>En «Automático», el esfuerzo con que respondió, si se le pudo pedir; null si no (Gemini CLI cambia de modelo, y OpenCode usa el suyo).</summary>
    public AutoLevel? Effort { get; private set; }

    public Task<BrainReply> RespondAsync(BrainRequest request, Action<string>? onText, CancellationToken cancel) => RespondAsync(request, AutoLevel.Light, [], onText, cancel);

    /// <param name="level">Cuánto pide la pregunta. Con un modelo elegido no cuenta.</param>
    /// <param name="files">Las imágenes y los PDF que van con el mensaje.</param>
    public async Task<BrainReply> RespondAsync(BrainRequest request, AutoLevel level, IReadOnlyList<string> files, Action<string>? onText, CancellationToken cancel)
    {
        IReadOnlyList<AgentPick> picks = model is null ? await AgentAsk.PicksAsync(kind, (int)level, cancel).ConfigureAwait(false) : [new AgentPick(model)];
        var (reply, used) = (new AgentReply("", L.T("{0} no respondió.", Name), AskProblem.Other), picks[0]);
        var text = Text(request);
        foreach (var pick in picks)
        {
            (reply, used) = (await AgentAsk.AskAsync(kind, text, pick, files: files, cancel: cancel).ConfigureAwait(false), pick);
            if (reply.Problem != AskProblem.Model) break;
        }
        Problem = reply.Problem;
        Effort = model is null && (used.Effort ?? used.Tier) is not null ? level : null;
        if (reply.Failed) throw new ExtensionUnavailableException(reply.Error!);
        onText?.Invoke(reply.Text);
        return new BrainReply(reply.Text, Label(kind, used.Model));
    }

    /// <summary>«Codex · gpt-5.5»; solo el agente si el modelo lo eligió él.</summary>
    public static string Label(string kind, string? model) => model is null or "auto" ? AgentKinds.Label(kind) : $"{AgentKinds.Label(kind)} · {model}";

    /// <summary>Un solo texto con las instrucciones y la conversación: por su forma no interactiva no llevan turnos aparte.</summary>
    internal static string Text(BrainRequest request)
    {
        var text = new StringBuilder(request.System.Trim());
        text.AppendLine().AppendLine();
        if (request.Messages.Count > 1)
        {
            text.AppendLine(L.T("La conversación hasta ahora:"));
            foreach (var message in request.Messages.SkipLast(1)) text.AppendLine($"<{message.Role}>\n{message.Text}\n</{message.Role}>");
            text.AppendLine();
        }
        text.AppendLine(L.T("Responde a este mensaje:"));
        return text.Append(request.Messages[^1].Text).ToString();
    }
}
