namespace Claupet;

using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// Arriba del texto, la ruta del archivo (desde la carpeta del proyecto, si está adentro); a su derecha, en Markdown y
/// HTML, cómo se ve: el código, el código con la vista previa al lado o solo la vista (Ctrl+Mayús+V). La vista se rehace
/// sola al escribir y cuando un agente cambia el archivo. El Markdown lo dibuja la Terminal (MarkdownView, el de su vista
/// de archivos); el HTML va aislado en WebView2, como las páginas de Canvas.
/// </summary>
sealed partial class EditorPane
{
    /// <summary>Cuánto se espera después de la última tecla para rehacer la vista (no en cada letra).</summary>
    static readonly TimeSpan PreviewDelay = TimeSpan.FromMilliseconds(350);

    /// <summary>El texto y la vista previa, uno al lado del otro o uno solo; encima, lo que flota (Ctrl+P, los avisos).</summary>
    readonly Grid _work = new() { ColumnDefinitions = new ColumnDefinitions("*,*") };
    readonly Border _preview = new() { ClipToBounds = true, IsVisible = false };
    readonly Grid _crumbs = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 34, Margin = new Thickness(20, 0, 14, 0) };
    readonly DispatcherTimer _previewTimer = new() { Interval = PreviewDelay };
    /// <summary>La página del HTML que se ve, si es uno.</summary>
    ICanvasLivePage? _page;
    /// <summary>De qué archivo es la vista que se ve: si es otro, se rehace entera.</summary>
    EditorDoc? _previewOf;

    /// <summary>Dibuja un Markdown como documento: su texto y su carpeta (los enlaces relativos se buscan ahí).</summary>
    public Func<string, string, Control>? MarkdownView { get; set; }

    void BuildWork()
    {
        Grid.SetRow(_crumbs, 1);
        Grid.SetColumnSpan(_stage, 2);
        _work.Children.Add(_preview);
        _work.Children.Add(_stage);
        _previewTimer.Tick += (_, _) => RenderPreview();
        // Lo que se abre encima (las listas de ⋯, un menú): la página del HTML le deja el hueco.
        AttachedToVisualTree += (_, _) =>
        {
            if (OverlayLayer.GetOverlayLayer(this) is { } layer) layer.Children.CollectionChanged += (_, _) => _page?.Refit();
        };
        _work.Children.CollectionChanged += (_, _) => _page?.Refit();
    }

    /// <summary>Se escribió algo: la vista se rehace cuando se deja de escribir un momento.</summary>
    void PreviewLater()
    {
        if (_current?.Shown is not (EditorView.Split or EditorView.Preview)) return;
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    /// <summary>Pone el texto y la vista según cómo se ve el archivo (Show lo llama con cada uno).</summary>
    void PlaceView(EditorDoc? doc)
    {
        var view = doc?.Shown ?? EditorView.Code;
        var split = view == EditorView.Split;
        Grid.SetColumnSpan(_stage, split ? 1 : 2);
        Grid.SetColumn(_preview, split ? 1 : 0);
        Grid.SetColumnSpan(_preview, split ? 1 : 2);
        _preview.BorderBrush = _ink.Hairline;
        _preview.BorderThickness = new Thickness(split ? 1 : 0, 0, 0, 0);
        _preview.IsVisible = view != EditorView.Code;
        if (doc is { Image: false }) _editor.IsVisible = view != EditorView.Preview;
        if (view == EditorView.Preview) HideBars();
        if (view == EditorView.Code) ClearPreview();
        else RenderPreview();
        RenderCrumbs();
    }

    void ClearPreview()
    {
        _previewTimer.Stop();
        _page = null;
        _preview.Child = null;
        _previewOf = null;
    }

    /// <summary>Rehace la vista con el texto de ahora (el Markdown, entero; el HTML, recargando su página).</summary>
    void RenderPreview()
    {
        _previewTimer.Stop();
        if (_current is not { Shown: EditorView.Split or EditorView.Preview } doc) return;
        var text = doc.Document.Text;
        if (doc.Language == EditorLanguages.Markdown) ShowMarkdown(doc, text);
        else ShowHtml(doc, text);
        _previewOf = doc;
    }

    void ShowMarkdown(EditorDoc doc, string text)
    {
        if (MarkdownView is null) return;
        _page = null;
        // El mismo archivo con otro texto: se queda donde se estaba leyendo.
        var offset = _previewOf == doc && _preview.Child is ScrollViewer before ? before.Offset : default;
        var folder = doc.Path is { } path ? System.IO.Path.GetDirectoryName(path) ?? "" : Files.Root ?? "";
        var view = MarkdownView(text, folder);
        _preview.Child = view;
        if (offset != default && view is ScrollViewer scroll) Dispatcher.UIThread.Post(() => scroll.Offset = offset, DispatcherPriority.Loaded);
    }

    void ShowHtml(EditorDoc doc, string text)
    {
        if (!CanvasLive.Available)
        {
            _page = null;
            _preview.Child = NoPage(doc);
            return;
        }
        var html = CanvasExport.Live(new CanvasSection { Kind = CanvasKinds.Html, Content = text });
        if (_page is { } shown && _previewOf == doc && shown.Html == html) return;
        string file;
        try
        {
            file = DataFolder.In("editor", "vista.html");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file, html, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(ex);
            _page = null;
            _preview.Child = NoPage(doc);
            return;
        }
        if (_page is { } same && _previewOf == doc)
        {
            same.Reload(html);
            return;
        }
        var page = CanvasLive.Create(file, html, 0, SurfaceColor(), Covers, fill: true);
        page.Failed += () =>
        {
            if (_page != page) return;
            _page = null;
            _preview.Child = NoPage(doc);
        };
        _page = page;
        _preview.Child = page.View;
    }

    Color SurfaceColor() => (_ink.Surface as ISolidColorBrush)?.Color ?? Colors.Transparent;

    /// <summary>Lo que flota sobre la vista: ahí la página del HTML (una ventana aparte) deja un hueco y no lo tapa.</summary>
    IEnumerable<Control> Covers()
    {
        foreach (var child in _work.Children)
            if (child != _stage && child != _preview && child.IsVisible) yield return child;
        foreach (var child in _stage.Children)
            if (child != _editor && child != _imageView && child.IsVisible) yield return child;
        if (OverlayLayer.GetOverlayLayer(this) is { } layer)
            foreach (var child in layer.Children)
                if (child.IsVisible) yield return child;
    }

    /// <summary>Sin motor web (WebView2 en Windows, el del sistema en macOS y Linux) no hay vista del HTML: se ofrece abrirlo en el navegador.</summary>
    Control NoPage(EditorDoc doc)
    {
        var panel = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 320 };
        var note = Ui.Text(CanvasNativeLivePage.Chosen ? L.T("Aquí no se puede ver el HTML: falta el motor web del sistema.")
            : L.T("Aquí no se puede ver el HTML: hace falta WebView2."), 13, _ink.Secondary);
        note.TextWrapping = TextWrapping.Wrap;
        note.TextAlignment = TextAlignment.Center;
        panel.Children.Add(note);
        if (doc.Path is { } path)
        {
            var open = Ui.Pill(L.T("Abrir en el navegador"), _ink.Pill, _ink.Text, () => Shell.Open(path));
            open.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(open);
        }
        return panel;
    }

    // ── La ruta y cómo se ve ────────────────────────────────────────────────────────────────

    /// <summary>Los pedazos de la ruta que se muestran: desde la carpeta del proyecto si está adentro; si no, la ruta entera.</summary>
    internal static List<string> CrumbParts(string? path, string title, string? root)
    {
        if (path is null) return [title];
        var shown = root is not null && Under(path, root) ? System.IO.Path.GetRelativePath(root, path) : path.Replace(Account.Home, "~");
        return [.. shown.Split([System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)];
    }

    void RenderCrumbs()
    {
        _crumbs.Children.Clear();
        _crumbs.IsVisible = _current is not null;
        if (_current is not { } doc) return;
        var parts = CrumbParts(doc.Path, doc.Title, Files.Root);
        var path = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        for (var i = 0; i < parts.Count; i++)
        {
            var last = i == parts.Count - 1;
            if (i > 0) path.Children.Add(Ui.Icon(Icons.Forward, _ink.Tertiary, 11));
            path.Children.Add(Ui.Text(parts[i], 12.5, last ? _ink.Text : _ink.Tertiary, last ? FontWeight.SemiBold : FontWeight.Normal));
        }
        ToolTip.SetTip(path, doc.Path ?? doc.Title);
        _crumbs.Children.Add(path);
        if (doc.Image || !EditorLanguages.HasPreview(doc.Language)) return;
        var views = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        views.Children.Add(ViewButton(doc, EditorView.Code, Icons.Code));
        views.Children.Add(ViewButton(doc, EditorView.Split, Icons.Split));
        views.Children.Add(ViewButton(doc, EditorView.Preview, Icons.Eye));
        Grid.SetColumn(views, 1);
        _crumbs.Children.Add(views);
    }

    Border ViewButton(EditorDoc doc, EditorView view, string icon)
    {
        var on = doc.View == view;
        var name = view switch
        {
            EditorView.Split => L.T("Código y vista previa · Ctrl+Mayús+V"),
            EditorView.Preview => L.T("Solo la vista previa · Ctrl+Mayús+V"),
            _ => L.T("Código"),
        };
        return Ui.IconButton(_ink, icon, name, () => SetView(view), size: 28, glyph: 15, color: on ? _ink.Text : _ink.Tertiary, background: on ? _ink.Pill : null);
    }

    static string ViewName(EditorView view) => view switch
    {
        EditorView.Split => L.T("Código y vista previa"),
        EditorView.Preview => L.T("Solo la vista previa"),
        _ => L.T("Código"),
    };

    void SetView(EditorView view)
    {
        if (_current is not { } doc || doc.View == view) return;
        Remember();
        doc.View = view;
        Show(doc);
        _sessionChanged = true;
    }

    /// <summary>Ctrl+Mayús+V: código, código y vista, solo la vista, y vuelta a empezar.</summary>
    void CycleView()
    {
        if (_current is not { } doc) return;
        if (doc.Image || !EditorLanguages.HasPreview(doc.Language))
        {
            Toast(L.T("La vista previa es para Markdown y HTML."));
            return;
        }
        SetView((EditorView)(((int)doc.View + 1) % 3));
        Toast(ViewName(doc.View));
    }
}
