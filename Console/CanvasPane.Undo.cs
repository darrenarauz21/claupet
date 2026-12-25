namespace Claupet;

using System.Text.Json;

/// <summary>
/// Deshacer lo de la IA en una pizarra: lo que hizo un agente en su último pedido vuelve a como estaba, en un solo paso
/// (una versión nueva de la persona, que también se puede deshacer). Lo que la persona u otro tocó después no se pisa sin
/// confirmar: la página pregunta si deshacer solo lo demás o todo.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>Cuándo se le pidió algo a cada sesión desde la barra: deshacer su trabajo cubre desde ahí.</summary>
    readonly Dictionary<TerminalAgent, DateTimeOffset> _askedAt = [];

    /// <summary>El deshacer que espera la confirmación de la persona: de qué página, de quién y desde cuándo.</summary>
    (string Key, string Author, DateTimeOffset? Since)? _undoPending;

    /// <summary>Cuándo se le pidió algo por última vez a una sesión de ese agente (null si no se sabe).</summary>
    DateTimeOffset? AskedAt(string author) =>
        (_sessions?.List() ?? []).Where(s => s.Name == author && _askedAt.ContainsKey(s.Agent)).Select(s => (DateTimeOffset?)_askedAt[s.Agent]).Max();

    /// <summary>
    /// Deshace lo último de un agente (author; null: el último que cambió la pizarra) en la pizarra de esa página. force:
    /// null pregunta si hay algo que otro tocó después; true lo deshace todo; false, solo lo que nadie tocó.
    /// </summary>
    void UndoAgent(string key, string? author, bool? force, DateTimeOffset? since = null)
    {
        if (_past is not null || !_boardTarget.TryGetValue(key, out var target) || !_live.TryGetValue(key, out var page)) return;
        void Tell(object message) => page.Post(JsonSerializer.Serialize(message));
        since ??= author is null ? null : AskedAt(author);
        var work = _store.LastAgentWork(target.Doc, target.Section, author, since);
        // El último agente: si se le pidió algo desde la barra, desde ese pedido.
        if (work is { } found && author is null && AskedAt(found.Author) is { } asked)
        {
            since = asked;
            work = _store.LastAgentWork(target.Doc, target.Section, found.Author, since) ?? work;
        }
        if (work is not { } plan || BoardSectionOf(key)?.Content is not { } current)
        {
            Tell(new { t = "undo", state = "none" });
            return;
        }
        var (_, all, conflicts) = CanvasBoardScene.Undo(current, plan.Steps, force: true);
        var safe = all.Count - conflicts.Count;
        if (all.Count == 0 || (force == false && safe == 0))
        {
            Tell(new { t = "undo", state = "none", by = plan.Author });
            return;
        }
        if (force is null && conflicts.Count > 0)
        {
            _undoPending = (key, plan.Author, since);
            Tell(new { t = "undo", state = "confirm", by = plan.Author, count = all.Count, conflicts = conflicts.Count });
            return;
        }
        try
        {
            var applied = _store.UpdateBoard(target.Doc, target.Section, content => CanvasBoardScene.Undo(content, plan.Steps, force == true).Content, CanvasJson.User);
            if (applied is null)
            {
                Tell(new { t = "undo", state = "none", by = plan.Author });
                return;
            }
            AfterBoardChange(key, target, applied);
            Tell(new { t = "undo", state = "done", by = plan.Author, count = force == true ? all.Count : safe });
        }
        catch (CanvasException ex) { Toast(ex.Message, Icons.Warn); }
    }

    /// <summary>La pizarra cambió desde aquí: el documento, la lista y la página se ponen al día.</summary>
    void AfterBoardChange(string key, (string Doc, string Section) target, CanvasApplied applied)
    {
        if (_doc?.Id == target.Doc)
        {
            _doc = applied.Doc;
            _bar.Child = Bar();
        }
        Reload();
        ListChanged?.Invoke();
        if (applied.Doc.Section(target.Section) is { } saved && _live.TryGetValue(key, out var page)) SendBoard(page, key, applied.Doc, saved);
    }
}
