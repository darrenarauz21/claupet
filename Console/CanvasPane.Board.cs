namespace Claupet;

using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

/// <summary>
/// Las pizarras de Canvas: Excalidraw en una página viva (CanvasLivePage) servida desde un host virtual, con la página
/// armada en Console/Pizarra (recursos canvas/pizarra/…). Cada página muestra una sección board de un canvas: una del
/// documento que se ve, la de una pizarra insertada (otro canvas) o, a pantalla completa, la de una pizarra o la que se
/// pidió ver entera. Lo que la persona dibuja vuelve como un cambio suyo en ese canvas, con la imagen de la pizarra; lo
/// que cambia otro (un agente) le llega a la página sin recargarla.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>El host virtual que sirve a la pizarra la carpeta de las páginas vivas (https://…): un dominio que no existe.</summary>
    internal const string BoardHost = "canvas.claupet.example";

    /// <summary>El alto de una pizarra dentro de un documento (desde 360, Excalidraw muestra su interfaz de escritorio).</summary>
    const double BoardHeight = 520;

    /// <summary>La página de la pizarra a pantalla completa (las de adentro del documento van por el id de su sección).</summary>
    const string FullKey = "~completa";

    /// <summary>Lo que muestra cada página: el canvas y la sección de donde sale (otro canvas, si es una pizarra insertada).</summary>
    readonly Dictionary<string, (string Doc, string Section)> _boardTarget = [];

    /// <summary>Lo último que tiene cada página (lo que se le mandó o lo que mandó ella): no se le repite.</summary>
    readonly Dictionary<string, string> _boardScene = [];

    /// <summary>Las páginas en las que la persona está dibujando.</summary>
    readonly HashSet<string> _boardDrawing = [];

    /// <summary>La explicación que tiene cada página, según ella: cuántos pasos, de quién, si es nueva y si se está viendo.</summary>
    readonly Dictionary<string, (int Count, string By, bool Fresh, bool Playing)> _boardSteps = [];

    /// <summary>La cabecera de cada pizarra insertada (la de Canvas: la página no pone la suya), para rehacerla cuando la página cuenta algo.</summary>
    readonly Dictionary<string, Action> _boardHeads = [];

    void RefreshBoardHead(string key)
    {
        if (_boardHeads.TryGetValue(key, out var refresh)) refresh();
    }

    /// <summary>Le manda un mensaje a la página de esa pizarra, si está.</summary>
    void PostBoard(string key, object message)
    {
        if (_live.TryGetValue(key, out var page)) page.Post(JsonSerializer.Serialize(message));
    }

    /// <summary>La pizarra a pantalla completa, si la hay; el documento queda debajo.</summary>
    readonly Grid _boardArea = new() { IsVisible = false };

    /// <summary>La sección pizarra del documento que se pidió ver entera («Pantalla completa»).</summary>
    string? _expanded;

    /// <summary>
    /// La página de la pizarra (key: de qué lugar es), o null donde no se puede (otro sistema, sin WebView2, si falló o si
    /// no se pudieron dejar sus archivos): ahí va BoardOffline. La página no cambia con el dibujo, así que se reusa siempre;
    /// si el contenido cambió, se le manda. head en false: va insertada en un documento, con la cabecera de Canvas
    /// (Inserted), y la página no pone la suya.
    /// </summary>
    Control? LiveBoard(string key, CanvasDoc target, CanvasSection section, bool full = false, bool head = true)
    {
        if (!LiveOn || _pagesOff.Contains(key)) return null;
        var dir = System.IO.Path.Combine(_store.Root, "vista");
        var ready = BoardFilesIn(dir);
        SetBoardFilesOff(!ready);
        if (!ready) return null;
        var html = CanvasExport.LiveBoard(L.Language, DeskTheme(), Hex(Ink.On(_ink.Accent)), full, head);
        _boardTarget[key] = (target.Id, section.Id);
        _live.TryGetValue(key, out var before);
        if (before?.Html == html)
        {
            _liveShown.Add(key);
            before.SetBackground(PageBackground()); // el tema pudo cambiar
            SendBoard(before, key, target, section);
            return Detach(before.View);
        }
        string file;
        try
        {
            Directory.CreateDirectory(dir);
            // La página es la misma para todas (la escena llega por mensajes): una por modo, y la insertada aparte (sin cabecera).
            file = System.IO.Path.Combine(dir, full ? "pizarra-completa.html" : head ? "pizarra.html" : "pizarra-insertada.html");
            File.WriteAllText(file, html, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
            SetBoardFilesOff(true);
            return null;
        }
        // La pizarra entera tiene un plazo para estar lista; la de adentro del documento, no (puede cargar sin verse).
        var page = CanvasLive.Create(file, html, full ? 0 : BoardHeight, PageBackground(), () => _overlaysOn, fill: true, host: BoardHost, watchReady: full);
        if (!full) page.Height = BoardHeight;
        page.Message += m => OnBoardMessage(key, m);
        page.Failed += LiveFailed;
        page.PageFailed += () => LivePageFailed(key, page);
        _boardScene.Remove(key);
        _boardDrawing.Remove(key);
        _boardSteps.Remove(key);
        _live[key] = page;
        _liveShown.Add(key);
        return page.View;
    }

    /// <summary>El canvas y la sección que muestra esa página, como están ahora (del documento que se ve o de su canvas, si es otro).</summary>
    (CanvasDoc Doc, CanvasSection Section)? BoardOf(string key)
    {
        if (!_boardTarget.TryGetValue(key, out var target)) return null;
        var shown = _past ?? _doc;
        var doc = shown?.Id == target.Doc ? shown : _store.Load(target.Doc);
        return doc?.Section(target.Section) is { Kind: CanvasKinds.Board } section ? (doc, section) : null;
    }

    CanvasSection? BoardSectionOf(string key) => BoardOf(key)?.Section;

    /// <summary>Le manda a la página el contenido de su pizarra (doc: el canvas de donde sale), si no es lo que ya tiene (y si se puede dibujar).</summary>
    void SendBoard(ICanvasLivePage page, string key, CanvasDoc doc, CanvasSection section)
    {
        var editable = _past is null;
        var mark = (editable ? "e:" : "r:") + section.Content;
        if (_boardScene.TryGetValue(key, out var shown) && shown == mark) return;
        _boardScene[key] = mark;
        page.Post(JsonSerializer.Serialize(new
        {
            // El título va en la cabecera de la pizarra dentro del documento: el del canvas de donde sale.
            t = "scene", scene = section.Content, editable, needsPreview = !CanvasBoard.IsPreview(section.Preview), title = doc.Title,
            // Si lo último lo hizo un agente, Ctrl+Z en la página deshace lo suyo (UndoAgent) en vez de lo de la persona.
            agentLast = editable && CanvasBoard.LastByAgent(doc, section.Id),
            // El color de cada agente que dibujó (el de su avatar): su cursor y su trazo van de ese color.
            colors = CanvasBoardScene.Authors(section.Content).ToDictionary(a => a, a => Hex(AuthorColor(a))),
        }));
        // Los diagramas Mermaid que dejó un agente: los convierte la página (CanvasPane.Diagrams).
        if (editable) AskDiagrams(page, section);
    }

    /// <summary>Lo que la persona tiene seleccionado en cada pizarra (ids de elementos), para el pedido a la IA.</summary>
    readonly Dictionary<string, IReadOnlyList<string>> _boardSelection = [];

    /// <summary>Lo que manda la página de esa pizarra (internal: las pruebas hacen de página).</summary>
    internal void OnBoardMessage(string key, JsonElement m)
    {
        if (!_live.TryGetValue(key, out var page) || !_boardTarget.TryGetValue(key, out var target)) return;
        string? Str(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        switch (Str("t"))
        {
            case "ready":
                // La página es nueva (o se volvió a cargar): no tiene nada.
                _boardScene.Remove(key);
                _boardDrawing.Remove(key);
                _boardSteps.Remove(key);
                RefreshBoardHead(key);
                if (BoardOf(key) is { } shown)
                {
                    ForgetDiagrams(shown.Section);
                    SendBoard(page, key, shown.Doc, shown.Section);
                }
                if (key == FullKey)
                {
                    _askPosted = null;
                    RenderAsk();
                }
                break;
            case "ask-send" or "ask-toggle" or "ask-new" or "ask-reveal" or "ask-stop" or "ask-dismiss" when key == FullKey:
                OnAskMessage(Str("t")!, m);
                break;
            case "shot" when Str("id") is { } shot:
                AnswerShot(shot, Str("png"));
                break;
            case "ask-mic" when key == FullKey:
                Listen(MicTarget.Page);
                break;
            case "say":
                Say(key, Str("id"), Str("text"));
                break;
            case "say-stop":
                StopSaying();
                break;
            case "ask-undo" when key == FullKey:
                UndoAgent(key, SessionOf(Str("id"))?.Name, null);
                break;
            case "ai-undo":
                UndoAgent(key, null, null);
                break;
            case "undo-confirm" when _undoPending is { } pending && pending.Key == key:
                _undoPending = null;
                if (m.TryGetProperty("all", out var all) && all.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    UndoAgent(key, pending.Author, all.ValueKind == JsonValueKind.True, pending.Since);
                break;
            case "editing":
                if (m.TryGetProperty("on", out var on) && on.ValueKind == JsonValueKind.True) _boardDrawing.Add(key);
                else _boardDrawing.Remove(key);
                RefreshBoardHead(key);
                break;
            case "steps":
                // La explicación que tiene la pizarra, para «Explicar» en la cabecera de Canvas (la insertada no pone la suya).
                var count = m.TryGetProperty("count", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var c) ? Math.Clamp(c, 0, 40) : 0;
                if (count > 0) _boardSteps[key] = (count, Str("by") ?? "", m.TryGetProperty("fresh", out var fresh) && fresh.ValueKind == JsonValueKind.True,
                    m.TryGetProperty("presenting", out var playing) && playing.ValueKind == JsonValueKind.True);
                else _boardSteps.Remove(key);
                RefreshBoardHead(key);
                break;
            case "key" when Str("k") == "j":
                // Ctrl+J con el foco en una pizarra dentro del documento: lo mismo que fuera de ella (la de pantalla
                // completa enfoca su barra sola).
                AskShortcut();
                break;
            case "selection" when m.TryGetProperty("ids", out var ids) && ids.ValueKind == JsonValueKind.Array:
                _boardSelection[key] = [.. ids.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!).Take(50)];
                if (key == FullKey) RenderAsk();
                break;
            case "mermaid" when Str("id") is { } diagram:
                // Un diagrama Mermaid de un agente, ya convertido por la página (o su error).
                OnDiagram(key, target, diagram, Str("result"), Str("error"));
                break;
            case "save" when _past is null && Str("scene") is { } scene:
                SaveBoard(key, target, scene, Str("png") ?? "");
                break;
            case "preview" when Str("scene") is { } drawn && Str("png") is { } png:
                // La imagen de una pizarra que no tenía (la cambió un agente): se guarda sin crear una versión.
                if (_store.SetPreview(target.Doc, target.Section, drawn, png) && _doc?.Id == target.Doc && _doc.Section(target.Section) is { } own && own.Content == drawn)
                    own.Preview = png;
                break;
            case "expand":
                // La del documento se ve entera aquí mismo; la de otro canvas, abriéndolo.
                if (_doc?.Id == target.Doc)
                {
                    _expanded = target.Section;
                    Render();
                }
                else Select(target.Doc);
                break;
            case "wheel" when m.TryGetProperty("dy", out var dy) && dy.TryGetDouble(out var delta) && double.IsFinite(delta):
                // Lo mismo que avanza la rueda en el canvas (unos 50 por paso; el navegador manda 100).
                var max = Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height);
                _scroll.Offset = new Vector(_scroll.Offset.X, Math.Clamp(_scroll.Offset.Y + Math.Clamp(delta, -4000, 4000) / 2, 0, max));
                break;
        }
    }

    /// <summary>
    /// Lo dibujado, como un cambio de la persona en el canvas de esa pizarra, unido elemento por elemento con lo último
    /// guardado (lo que un agente dibujó mientras tanto no se pierde). La imagen vale si la unión no trajo nada nuevo; si
    /// trajo, la página recibe lo unido y rehace la imagen. La página siempre sabe si se guardó: si no (pasa de 4 MB),
    /// conserva lo suyo y avisa ella.
    /// </summary>
    void SaveBoard(string key, (string Doc, string Section) target, string scene, string png)
    {
        var saved = CanvasBoard.SaveDrawn(_store, target.Doc, target.Section, scene, png);
        _live.TryGetValue(key, out var page);
        page?.Post(saved.Reply);
        if (saved.Applied is not { } applied) return;
        if (_doc?.Id == target.Doc)
        {
            _doc = applied.Doc;
            _bar.Child = Bar();
        }
        Reload();
        ListChanged?.Invoke();
        if (applied.Doc.Section(target.Section) is { } section && page is not null)
        {
            // La página ya tiene lo suyo; solo si la unión sumó algo de otro se le manda.
            if (CanvasBoardScene.SameElements(section.Content, scene)) _boardScene[key] = "e:" + section.Content;
            else SendBoard(page, key, applied.Doc, section);
        }
    }

    /// <summary>Un clic en otra parte de Canvas: las pizarras en las que se dibujaba guardan y vuelven a verse.</summary>
    void StopDrawing()
    {
        foreach (var key in _boardDrawing.ToList())
            if (_live.TryGetValue(key, out var page)) page.Post("""{"t":"done"}""");
    }

    // ── A pantalla completa ─────────────────────────────────────────────────────────────

    /// <summary>La pizarra que se ve entera: la de un canvas pizarra o la sección que se pidió ver así; null si ninguna.</summary>
    (CanvasDoc Doc, CanvasSection Section)? FullBoard()
    {
        if ((_past ?? _doc) is not { } doc) return null;
        if (_expanded is { } id)
        {
            if (doc.Section(id) is { Kind: CanvasKinds.Board } section) return (doc, section);
            _expanded = null;
        }
        if (CanvasTypes.Of(doc) == CanvasTypes.Board && doc.Sections.FirstOrDefault(s => s.Kind == CanvasKinds.Board) is { } board) return (doc, board);
        return null;
    }

    void RenderFullBoard(CanvasDoc doc, CanvasSection section)
    {
        // Ya está, con la misma página: solo se le manda lo nuevo.
        if (_live.TryGetValue(FullKey, out var page) && page.View.Parent == _boardArea && _boardTarget.TryGetValue(FullKey, out var target)
            && target == (doc.Id, section.Id) && page.Html == CanvasExport.LiveBoard(L.Language, DeskTheme(), Hex(Ink.On(_ink.Accent)), full: true))
        {
            _liveShown.Add(FullKey);
            SendBoard(page, FullKey, doc, section);
            return;
        }
        var view = LiveBoard(FullKey, doc, section, full: true) ?? BoardOffline(FullKey, section, full: true);
        _boardArea.Children.Clear();
        _boardArea.Children.Add(view);
    }

    /// <summary>
    /// Otro canvas cambió: lo que de él se ve aquí se pone al día (la pizarra insertada, sin recargarse; una mesa o un
    /// documento insertados, rehaciendo su sección).
    /// </summary>
    void RefreshInserted(string id)
    {
        foreach (var (key, target) in _boardTarget.ToList())
            if (target.Doc == id && _live.TryGetValue(key, out var page) && BoardOf(key) is { } board) SendBoard(page, key, board.Doc, board.Section);
        if (_doc is not { } doc || _mesa) return;
        var inserted = doc.Sections.Where(s => s.Kind == CanvasKinds.Embed && s.Content == id).Select(s => s.Id).ToList();
        if (inserted.Count == 0) return;
        foreach (var section in inserted) _blocks.Remove(section);
        Render(keepScroll: true);
    }

    static string Hex(IBrush brush) => (brush as ISolidColorBrush)?.Color is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : "#D97757";

    /// <summary>La carpeta donde ya se dejó la pizarra en este arranque (no se vuelve a mirar archivo por archivo).</summary>
    static string? _boardFilesIn;

    /// <summary>
    /// Deja la pizarra (los recursos canvas/pizarra/… de la app) en BoardFolder de esa carpeta, si falta o es otra (la app se
    /// actualizó). false si no se pudo.
    /// </summary>
    internal static bool BoardFilesIn(string dir)
    {
        if (_boardFilesIn == dir) return true;
        const string prefix = "canvas/" + CanvasExport.BoardFolder + "/";
        try
        {
            var assembly = typeof(CanvasPane).Assembly;
            var names = assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).ToList();
            if (names.Count == 0) return false;
            var root = System.IO.Path.Combine(dir, CanvasExport.BoardFolder);
            foreach (var name in names)
            {
                // El nombre lleva la ruta de adentro (con «\» o «/», según dónde se compiló): nada que salga de la carpeta.
                var parts = name[prefix.Length..].Split('/', '\\');
                if (parts.Any(p => p is "" or "." or "..")) continue;
                var file = System.IO.Path.Combine([root, .. parts]);
                using var resource = assembly.GetManifestResourceStream(name);
                if (resource is null) return false;
                if (new FileInfo(file) is { Exists: true } info && info.Length == resource.Length) continue;
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
                var temp = file + ".tmp";
                using (var output = File.Create(temp)) resource.CopyTo(output);
                File.Move(temp, file, overwrite: true);
            }
            _boardFilesIn = dir;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
            return false;
        }
    }
}
