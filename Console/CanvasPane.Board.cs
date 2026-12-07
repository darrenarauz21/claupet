namespace Claupet;

using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

/// <summary>
/// Las pizarras de Canvas (secciones board): Excalidraw en una página viva (CanvasLivePage) servida desde un host virtual,
/// con la página armada en Console/Pizarra (recursos canvas/pizarra/…). Lo que la persona dibuja vuelve como un cambio
/// suyo, con la imagen de la pizarra para exportarla; lo que cambia otro (un agente) le llega a la página sin recargarla.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>El host virtual que sirve a la pizarra la carpeta de las páginas vivas (https://…): un dominio que no existe.</summary>
    internal const string BoardHost = "canvas.claupet.example";

    const double BoardHeight = 480;

    /// <summary>Lo último que tiene la página de cada pizarra (lo que se le mandó o lo que mandó ella): no se le repite.</summary>
    readonly Dictionary<string, string> _boardScene = [];

    /// <summary>Las pizarras en las que la persona está dibujando.</summary>
    readonly HashSet<string> _boardDrawing = [];

    /// <summary>
    /// La pizarra viva, o null donde no se puede (otro sistema, sin WebView2, o si falló): ahí se ve su imagen. La página no
    /// cambia con el dibujo, así que se reusa siempre; si el contenido cambió, se le manda.
    /// </summary>
    Control? LiveBoard(CanvasDoc doc, CanvasSection section)
    {
        if (_liveOff || !CanvasLivePage.Available) return null;
        var dir = System.IO.Path.Combine(_store.Root, "vista");
        if (!BoardFilesIn(dir)) return null;
        var html = CanvasExport.LiveBoard(L.Language, _ink.Dark, Hex(_ink.Accent));
        _live.TryGetValue(section.Id, out var before);
        if (before?.Html == html)
        {
            _liveShown.Add(section.Id);
            before.SetBackground(PageBackground()); // el tema pudo cambiar
            SendBoard(before, section);
            return Detach(before);
        }
        string file;
        try
        {
            Directory.CreateDirectory(dir);
            file = System.IO.Path.Combine(dir, $"{doc.Id}-{section.Id}-pizarra.html");
            File.WriteAllText(file, html, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
            return null;
        }
        var id = section.Id;
        var page = new CanvasLivePage(file, html, BoardHeight, PageBackground(), () => _overlaysOn, fill: true, host: BoardHost) { Height = BoardHeight };
        page.Message += m => OnBoardMessage(page, id, m);
        page.Failed += () =>
        {
            if (_liveOff) return;
            _liveOff = true;
            Render(keepScroll: true);
        };
        _boardScene.Remove(id);
        _boardDrawing.Remove(id);
        _live[id] = page;
        _liveShown.Add(id);
        return page;
    }

    /// <summary>Donde no hay vista web: la imagen que dejó la pizarra, o un aviso si todavía no tiene.</summary>
    Control BoardImage(CanvasSection section) => CanvasBoard.IsPreview(section.Preview)
        ? ImageView(section.Preview!)
        : new TextBlock { Text = L.T("Esta pizarra se dibuja en Claupet para Windows por ahora."), FontSize = 13.5, Foreground = _ink.Tertiary, FontStyle = FontStyle.Italic, TextWrapping = TextWrapping.Wrap };

    /// <summary>Le manda a la página el contenido de la pizarra, si no es lo que ya tiene (y si se puede dibujar).</summary>
    void SendBoard(CanvasLivePage page, CanvasSection section)
    {
        var editable = _past is null;
        var mark = (editable ? "e:" : "r:") + section.Content;
        if (_boardScene.TryGetValue(section.Id, out var shown) && shown == mark) return;
        _boardScene[section.Id] = mark;
        page.Post(JsonSerializer.Serialize(new { t = "scene", scene = section.Content, editable, needsPreview = !CanvasBoard.IsPreview(section.Preview) }));
    }

    void OnBoardMessage(CanvasLivePage page, string id, JsonElement m)
    {
        string? Str(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        switch (Str("t"))
        {
            case "ready":
                // La página es nueva (o se volvió a cargar): no tiene nada.
                _boardScene.Remove(id);
                _boardDrawing.Remove(id);
                if ((_past ?? _doc)?.Section(id) is { Kind: CanvasKinds.Board } shown) SendBoard(page, shown);
                break;
            case "editing":
                if (m.TryGetProperty("on", out var on) && on.ValueKind == JsonValueKind.True) _boardDrawing.Add(id);
                else _boardDrawing.Remove(id);
                break;
            case "save" when _past is null && Str("scene") is { } scene:
                if (_doc?.Section(id) is not { Kind: CanvasKinds.Board } current || current.Content == scene) break;
                _boardScene[id] = "e:" + scene;
                // Un cambio de la persona, con la imagen nueva. Si no se pudo (un error sale en un aviso), la página lo
                // vuelve a mandar en el próximo trazo.
                if (!Apply(new CanvasOp("replace", Id: id, Content: scene, Preview: Str("png") ?? ""))) _boardScene.Remove(id);
                else _bar.Child = Bar();
                break;
            case "preview" when Str("scene") is { } drawn && Str("png") is { } png && _doc is { } doc:
                // La imagen de una pizarra que no tenía (la cambió un agente): se guarda sin crear una versión.
                if (_store.SetPreview(doc.Id, id, drawn, png) && doc.Section(id) is { } section && section.Content == drawn) section.Preview = png;
                break;
            case "wheel" when m.TryGetProperty("dy", out var dy) && dy.TryGetDouble(out var delta) && double.IsFinite(delta):
                // Lo mismo que avanza la rueda en el canvas (unos 50 por paso; el navegador manda 100).
                var max = Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height);
                _scroll.Offset = new Vector(_scroll.Offset.X, Math.Clamp(_scroll.Offset.Y + Math.Clamp(delta, -4000, 4000) / 2, 0, max));
                break;
        }
    }

    /// <summary>Un clic en otra parte de Canvas: las pizarras en las que se dibujaba guardan y vuelven a verse.</summary>
    void StopDrawing()
    {
        foreach (var id in _boardDrawing.ToList())
            if (_live.TryGetValue(id, out var page)) page.Post("""{"t":"done"}""");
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
