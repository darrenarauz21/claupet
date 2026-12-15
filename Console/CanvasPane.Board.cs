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

    /// <summary>La pizarra a pantalla completa, si la hay; el documento queda debajo.</summary>
    readonly Grid _boardArea = new() { IsVisible = false };

    /// <summary>La sección pizarra del documento que se pidió ver entera («Pantalla completa»).</summary>
    string? _expanded;

    /// <summary>
    /// La página de la pizarra (key: de qué lugar es), o null donde no se puede (otro sistema, sin WebView2, o si falló):
    /// ahí se ve su imagen. La página no cambia con el dibujo, así que se reusa siempre; si el contenido cambió, se le manda.
    /// </summary>
    Control? LiveBoard(string key, CanvasDoc target, CanvasSection section, bool full = false)
    {
        if (_liveOff || !CanvasLivePage.Available) return null;
        var dir = System.IO.Path.Combine(_store.Root, "vista");
        if (!BoardFilesIn(dir)) return null;
        var html = CanvasExport.LiveBoard(L.Language, DeskTheme(), Hex(Ink.On(_ink.Accent)), full);
        _boardTarget[key] = (target.Id, section.Id);
        _live.TryGetValue(key, out var before);
        if (before?.Html == html)
        {
            _liveShown.Add(key);
            before.SetBackground(PageBackground()); // el tema pudo cambiar
            SendBoard(before, key, section);
            return Detach(before);
        }
        string file;
        try
        {
            Directory.CreateDirectory(dir);
            // La página es la misma para todas (la escena llega por mensajes): una por modo.
            file = System.IO.Path.Combine(dir, full ? "pizarra-completa.html" : "pizarra.html");
            File.WriteAllText(file, html, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
            return null;
        }
        var page = new CanvasLivePage(file, html, full ? 0 : BoardHeight, PageBackground(), () => _overlaysOn, fill: true, host: BoardHost);
        if (!full) page.Height = BoardHeight;
        page.Message += m => OnBoardMessage(key, m);
        page.Failed += () =>
        {
            if (_liveOff) return;
            _liveOff = true;
            Render(keepScroll: true);
        };
        _boardScene.Remove(key);
        _boardDrawing.Remove(key);
        _live[key] = page;
        _liveShown.Add(key);
        return page;
    }

    /// <summary>Donde no hay vista web: la imagen que dejó la pizarra, o un aviso si todavía no tiene.</summary>
    Control BoardImage(CanvasSection section) => CanvasBoard.IsPreview(section.Preview)
        ? ImageView(section.Preview!)
        : new TextBlock { Text = L.T("Esta pizarra se dibuja en Claupet para Windows por ahora."), FontSize = 13.5, Foreground = _ink.Tertiary, FontStyle = FontStyle.Italic, TextWrapping = TextWrapping.Wrap };

    /// <summary>La sección que muestra esa página, como está ahora (del documento que se ve o de su canvas, si es otro).</summary>
    CanvasSection? BoardSectionOf(string key)
    {
        if (!_boardTarget.TryGetValue(key, out var target)) return null;
        var shown = _past ?? _doc;
        var doc = shown?.Id == target.Doc ? shown : _store.Load(target.Doc);
        return doc?.Section(target.Section) is { Kind: CanvasKinds.Board } section ? section : null;
    }

    /// <summary>Le manda a la página el contenido de su pizarra, si no es lo que ya tiene (y si se puede dibujar).</summary>
    void SendBoard(CanvasLivePage page, string key, CanvasSection section)
    {
        var editable = _past is null;
        var mark = (editable ? "e:" : "r:") + section.Content;
        if (_boardScene.TryGetValue(key, out var shown) && shown == mark) return;
        _boardScene[key] = mark;
        // El título va en la cabecera de la pizarra dentro del documento: el del canvas de donde sale.
        var shownDoc = _past ?? _doc;
        var title = _boardTarget.TryGetValue(key, out var target)
            ? shownDoc?.Id == target.Doc ? shownDoc.Title : _list.FirstOrDefault(s => s.Id == target.Doc)?.Title
            : null;
        page.Post(JsonSerializer.Serialize(new
        {
            t = "scene", scene = section.Content, editable, needsPreview = !CanvasBoard.IsPreview(section.Preview), title = title ?? "",
            // El color de cada agente que dibujó (el de su avatar): su cursor y su trazo van de ese color.
            colors = CanvasBoardScene.Authors(section.Content).ToDictionary(a => a, a => Hex(AuthorColor(a))),
        }));
    }

    /// <summary>Lo que la persona tiene seleccionado en cada pizarra (ids de elementos), para el pedido a la IA.</summary>
    readonly Dictionary<string, IReadOnlyList<string>> _boardSelection = [];

    void OnBoardMessage(string key, JsonElement m)
    {
        if (!_live.TryGetValue(key, out var page) || !_boardTarget.TryGetValue(key, out var target)) return;
        string? Str(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        switch (Str("t"))
        {
            case "ready":
                // La página es nueva (o se volvió a cargar): no tiene nada.
                _boardScene.Remove(key);
                _boardDrawing.Remove(key);
                if (BoardSectionOf(key) is { } shown) SendBoard(page, key, shown);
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
                break;
            case "selection" when m.TryGetProperty("ids", out var ids) && ids.ValueKind == JsonValueKind.Array:
                _boardSelection[key] = [.. ids.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!).Take(50)];
                if (key == FullKey) RenderAsk();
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
    /// trajo, la página recibe lo unido y rehace la imagen.
    /// </summary>
    void SaveBoard(string key, (string Doc, string Section) target, string scene, string png)
    {
        try
        {
            var applied = _store.UpdateBoard(target.Doc, target.Section, current => CanvasBoardScene.Merge(current, scene), CanvasJson.User,
                preview: merged => CanvasBoardScene.SameElements(merged, scene) ? png : null);
            if (applied is null) return;
            if (_doc?.Id == target.Doc)
            {
                _doc = applied.Doc;
                _bar.Child = Bar();
            }
            Reload();
            ListChanged?.Invoke();
            if (applied.Doc.Section(target.Section) is { } saved && _live.TryGetValue(key, out var page))
            {
                // La página ya tiene lo suyo; solo si la unión sumó algo de otro se le manda.
                if (CanvasBoardScene.SameElements(saved.Content, scene)) _boardScene[key] = "e:" + saved.Content;
                else SendBoard(page, key, saved);
            }
        }
        catch (CanvasException ex) { Toast(ex.Message, Icons.Warn); }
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
        if (_live.TryGetValue(FullKey, out var page) && page.Parent == _boardArea && _boardTarget.TryGetValue(FullKey, out var target)
            && target == (doc.Id, section.Id) && page.Html == CanvasExport.LiveBoard(L.Language, DeskTheme(), Hex(Ink.On(_ink.Accent)), full: true))
        {
            _liveShown.Add(FullKey);
            SendBoard(page, FullKey, section);
            return;
        }
        var view = LiveBoard(FullKey, doc, section, full: true) ?? BoardImage(section);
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
            if (target.Doc == id && _live.TryGetValue(key, out var page) && BoardSectionOf(key) is { } section) SendBoard(page, key, section);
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
