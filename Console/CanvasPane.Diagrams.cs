namespace Claupet;

using System.Text.Json;

/// <summary>
/// Los diagramas Mermaid que piden los agentes (board_draw con mermaid): esperan en la escena de la pizarra
/// (CanvasBoardScene.AddDiagram) y el conversor está en la página. Cuando una página muestra esa pizarra, la Console le pide
/// convertirlos ({t:"mermaid", id, code, by}); la página responde {t:"mermaid", id, result} o {t:"mermaid", id, error} y
/// la Console lo pone en la pizarra como un cambio del agente que lo pidió (CanvasBoard.ApplyDiagram).
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>Los diagramas que ya se le pidieron a una página, y cuándo: no se piden dos veces (dos páginas con la misma pizarra).</summary>
    readonly Dictionary<string, DateTime> _diagramsAsked = [];

    /// <summary>Lo último que se anotó de las pizarras abiertas (null: nada todavía).</summary>
    string? _openNoted;

    /// <summary>
    /// Las pizarras que tienen su página viva («canvas/sección»): ahí se convierten sus diagramas. Se anotan para que
    /// board_draw con Mermaid sepa si esperar o responder al instante (CanvasStore.BoardOpen). Solo cuando atiende capturas
    /// (la Console de verdad) y si cambió algo. Una página de otra cosa con la misma clave (una sección viva que no es
    /// pizarra) no cuenta.
    /// </summary>
    void NoteOpenBoards()
    {
        if (_shots is null) return;
        var open = _boardTarget
            .Where(p => _live.TryGetValue(p.Key, out var page) && page.Html.Contains(CanvasExport.BoardFolder + "/pizarra.js", StringComparison.Ordinal))
            .Select(p => p.Value.Doc + "/" + p.Value.Section).Distinct().Order(StringComparer.Ordinal).ToList();
        var noted = string.Join('\n', open);
        if (noted == _openNoted) return;
        _openNoted = noted;
        _store.NoteOpenBoards(open);
    }

    /// <summary>Le pide a la página que convierta los diagramas que esperan en su pizarra (no en una versión vieja).</summary>
    void AskDiagrams(ICanvasLivePage page, CanvasSection section)
    {
        if (_past is not null) return;
        foreach (var diagram in CanvasBoardScene.Diagrams(section.Content))
        {
            if (diagram.Error is not null) continue;
            if (_diagramsAsked.TryGetValue(diagram.Id, out var since) && DateTime.UtcNow - since < TimeSpan.FromSeconds(30)) continue;
            _diagramsAsked[diagram.Id] = DateTime.UtcNow;
            page.Post(JsonSerializer.Serialize(new { t = "mermaid", id = diagram.Id, code = diagram.Code, by = diagram.By }));
        }
    }

    /// <summary>La página se volvió a cargar: lo que se le había pedido de su pizarra se perdió y se pide otra vez.</summary>
    void ForgetDiagrams(CanvasSection section)
    {
        foreach (var diagram in CanvasBoardScene.Diagrams(section.Content)) _diagramsAsked.Remove(diagram.Id);
    }

    /// <summary>Lo que respondió la página de un diagrama: se pone en la pizarra (o se anota el error) y se muestra.</summary>
    void OnDiagram(string key, (string Doc, string Section) target, string diagram, string? result, string? error)
    {
        _diagramsAsked.Remove(diagram);
        CanvasApplied? applied;
        try { applied = CanvasBoard.ApplyDiagram(_store, target.Doc, target.Section, diagram, result, error); }
        catch (CanvasException ex)
        {
            ErrorLog.Write(ex);
            return;
        }
        if (applied is null) return;
        if (_doc?.Id == target.Doc)
        {
            _doc = applied.Doc;
            _bar.Child = Bar();
        }
        Reload();
        ListChanged?.Invoke();
        if (applied.Doc.Section(target.Section) is { } section && _live.TryGetValue(key, out var page)) SendBoard(page, key, applied.Doc, section);
    }
}
