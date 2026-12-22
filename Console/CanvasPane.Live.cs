namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// Si esta Console puede mostrar páginas vivas (la pizarra, la mesa de trabajo, las secciones HTML vivas) y, si no, por
/// qué: otro sistema, Windows sin WebView2, WebView2 que no pudo iniciar o los archivos que no se pudieron preparar. Donde
/// no puede, los menús no ofrecen la pizarra ni la mesa, lo que ya existe se ve con su motivo (y, en Windows, con
/// «Descargar WebView2» y «Reintentar») y los agentes lo saben (CanvasStore.NoteConsoleBoards). Una página sola que se cae
/// o no está lista a tiempo se apaga sola, con su «Reintentar»; las demás siguen.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>Para las pruebas: hace como si esta Console tuviera ese problema con las páginas vivas (las demás, no).</summary>
    internal LiveIssue? ForcedLive { get; set; }

    /// <summary>Lo que apagó las páginas vivas (_liveOff), hasta «Reintentar».</summary>
    LiveIssue _liveOffWhy = LiveIssue.Failed;

    /// <summary>Ya se avisó que el motor no arrancó: el aviso sale una sola vez.</summary>
    bool _liveOffNoticed;

    /// <summary>
    /// Las páginas que se cayeron o no estuvieron listas a tiempo, por su lugar (las claves de _live), hasta «Reintentar» o
    /// hasta mostrar otro canvas.
    /// </summary>
    readonly HashSet<string> _pagesOff = [];

    /// <summary>La página de la mesa se cayó o no estuvo lista a tiempo (hasta «Reintentar» o volver a abrir la mesa).</summary>
    bool _deskOff;

    /// <summary>Los archivos de la pizarra no se pudieron dejar en la carpeta de datos (hasta que se pueda).</summary>
    bool _boardFilesOff;

    /// <summary>Lo último que se les anotó a los agentes: solo se vuelve a escribir si cambia.</summary>
    LiveIssue? _boardsNoted;

    /// <summary>Lo de este equipo: otro sistema o sin WebView2 (lo que decide los menús).</summary>
    LiveIssue SystemLive => ForcedLive is LiveIssue.None or LiveIssue.OtherSystem or LiveIssue.NoWebView2 or LiveIssue.NoEngine ? ForcedLive.Value : CanvasLive.Issue;

    /// <summary>Por qué no hay páginas vivas en esta Console ahora (None: las hay).</summary>
    internal LiveIssue LiveProblem => ForcedLive ?? (_liveOff ? _liveOffWhy : CanvasLive.Issue);

    bool LiveOn => LiveProblem == LiveIssue.None;

    /// <summary>Por qué una pizarra no tiene su página: lo de las páginas vivas o, si eso está bien, sus archivos.</summary>
    LiveIssue BoardProblem => LiveProblem is var live and not LiveIssue.None ? live : _boardFilesOff ? LiveIssue.Files : LiveIssue.None;

    /// <summary>
    /// Por qué ese tipo no se puede crear ni insertar en este equipo (la leyenda en los menús), o null si se puede. Solo
    /// cuenta lo del equipo (otro sistema, sin WebView2): una falla de WebView2 se reintenta desde la pizarra o la mesa.
    /// Se muestran deshabilitadas, no se esconden: así se sabe que existen.
    /// </summary>
    internal static string? TypeOff(string type, LiveIssue system) => type is CanvasTypes.Board or CanvasTypes.Desk
        ? system switch
        {
            LiveIssue.OtherSystem => L.T("Por ahora, solo en Claupet para Windows"),
            LiveIssue.NoWebView2 => L.T("Necesita WebView2, que no está en este equipo"),
            LiveIssue.NoEngine => L.T("Necesita el motor web del sistema, que no está en este equipo"),
            _ => null,
        }
        : null;

    /// <summary>La leyenda de ese tipo en esta Console (null: se puede).</summary>
    string? TypeOff(string type) => TypeOff(type, SystemLive);

    /// <summary>
    /// El motor no arrancó (no se pudo crear el entorno de WebView2 o la ventana de una página): todas las páginas vivas
    /// vuelven a lo de sin él, y la primera vez se avisa, con «Reintentar».
    /// </summary>
    internal void LiveFailed()
    {
        if (_liveOff) return;
        _liveOff = true;
        _liveOffWhy = LiveIssue.Failed;
        NoteBoards();
        Render(keepScroll: true);
        if (_liveOffNoticed) return;
        _liveOffNoticed = true;
        Toast(CanvasNativeLivePage.Chosen ? L.T("La vista web no pudo iniciar: la pizarra, la mesa y las páginas vivas quedan sin ella hasta reintentar.")
            : L.T("WebView2 no pudo iniciar: la pizarra, la mesa y las páginas vivas quedan sin él hasta reintentar."), Icons.Warn, (L.T("Reintentar"), RetryLive));
    }

    /// <summary>
    /// Una página sola se cayó o no estuvo lista a tiempo: solo su lugar vuelve a lo de sin página, con su «Reintentar».
    /// Una página que ya no es la de ese lugar (se rehizo) no cuenta.
    /// </summary>
    void LivePageFailed(string key, ICanvasLivePage page)
    {
        if (_liveOff || !_live.TryGetValue(key, out var current) || current != page || !_pagesOff.Add(key)) return;
        _live.Remove(key);
        _blocks.Remove(key);
        Render(keepScroll: true);
    }

    /// <summary>«Reintentar» de una página sola: se vuelve a hacer su lugar.</summary>
    void RetryPage(string key)
    {
        if (!_pagesOff.Remove(key)) return;
        _blocks.Remove(key);
        Render(keepScroll: true);
    }

    /// <summary>La página de la mesa se cayó o no estuvo lista a tiempo: la mesa sigue abierta, con su estado.</summary>
    void DeskPageFailed(ICanvasLivePage page)
    {
        if (_liveOff || _desk != page) return;
        _deskOff = true;
        Render();
    }

    void RetryDesk()
    {
        _deskOff = false;
        Render();
    }

    /// <summary>
    /// «Reintentar»: se vuelve a mirar WebView2 (se pudo instalar) y se vuelven a hacer las secciones (las guardadas no
    /// sabían de sus archivos) y las páginas vivas. Si sigue sin poder, se dice por qué.
    /// </summary>
    internal void RetryLive()
    {
        CanvasLive.Recheck();
        _liveOff = false;
        _boardFilesOff = false;
        _pagesOff.Clear();
        _deskOff = false;
        ForgetBlocks();
        Render(keepScroll: true);
        NoteBoards();
        // Una mesa de trabajo se abre en la mesa, si ahora se puede.
        if (!_mesa && _doc is { } doc && CanvasTypes.Of(doc) == CanvasTypes.Desk) EnterMesa();
        if (BoardProblem is var still and not LiveIssue.None) Toast(LiveTitle(still, CanvasTypes.Board), Icons.Warn);
    }

    void SetBoardFilesOff(bool off)
    {
        if (_boardFilesOff == off) return;
        _boardFilesOff = off;
        NoteBoards();
    }

    /// <summary>Les anota a los agentes (junto a la anotación del proceso) si esta Console puede mostrar pizarras.</summary>
    void NoteBoards()
    {
        if (_shots is null) return;
        var now = BoardProblem;
        if (_boardsNoted == now) return;
        _boardsNoted = now;
        _store.NoteConsoleBoards(now);
    }

    // ── Lo que se ve sin página viva ────────────────────────────────────────────────────

    static string LiveTitle(LiveIssue issue, string type) => issue switch
    {
        LiveIssue.OtherSystem => type == CanvasTypes.Desk ? L.T("Por ahora, la mesa de trabajo se ve solo en Claupet para Windows") : L.T("Solo lectura en este sistema"),
        LiveIssue.NoWebView2 => L.T("Falta WebView2"),
        LiveIssue.NoEngine => L.T("Falta el motor web del sistema"),
        LiveIssue.Files => L.T("No se pudieron preparar los archivos"),
        LiveIssue.PageFailed => L.T("La página no respondió"),
        _ when CanvasNativeLivePage.Chosen => L.T("La vista web no pudo iniciar"),
        _ => L.T("WebView2 no pudo iniciar"),
    };

    static string LiveHelp(LiveIssue issue, string type) => issue switch
    {
        LiveIssue.OtherSystem => type == CanvasTypes.Desk
            ? L.T("Aquí sus pantallas se ven una debajo de otra y se abren en el navegador.")
            : L.T("Por ahora, la pizarra se dibuja solo en Claupet para Windows. Esta todavía no tiene una imagen para mostrar aquí."),
        LiveIssue.NoWebView2 => L.T("La pizarra y la mesa de trabajo usan WebView2 de Microsoft, que no está en este equipo. Instálelo y toque Reintentar."),
        LiveIssue.NoEngine => L.T("La pizarra y la mesa de trabajo usan el motor web del sistema. En Linux, instale WebKitGTK (libwebkit2gtk-4.1) y toque Reintentar."),
        LiveIssue.Files => L.T("Claupet no pudo dejar en su carpeta de datos los archivos de la página. Revise el espacio libre y los permisos, y toque Reintentar."),
        LiveIssue.PageFailed => L.T("Se cerró o no estuvo lista a tiempo. Lo demás sigue funcionando. Toque Reintentar para abrirla de nuevo."),
        _ when CanvasNativeLivePage.Chosen => L.T("No se pudo crear la vista web. Toque Reintentar."),
        _ => L.T("No se pudo crear la vista web de Microsoft. Toque Reintentar; si vuelve a pasar, reinstale WebView2."),
    };

    /// <summary>Con «Descargar WebView2»: falta o no arranca (reinstalarlo puede arreglarlo).</summary>
    static bool OffersDownload(LiveIssue issue) => issue is LiveIssue.NoWebView2 || (issue is LiveIssue.Failed && !CanvasNativeLivePage.Chosen);

    /// <summary>
    /// El estado sin página viva: ícono, qué pasa, por qué y cómo seguir (EngineState, el mismo del Navegador). retry: el de
    /// una página sola; sin él, el de todas (en Windows).
    /// </summary>
    Control LiveState(LiveIssue issue, string type, Action? retry = null)
    {
        var windows = issue != LiveIssue.OtherSystem;
        return EngineState.Build(_ink, windows ? Icons.Warn : TypeIcon(type), LiveTitle(issue, type), LiveHelp(issue, type),
            download: OffersDownload(issue), retry: retry ?? (windows ? RetryLive : null));
    }

    /// <summary>
    /// Una pizarra sin su página (key: su lugar): su última imagen, de solo lectura, o, si no tiene, el estado que lo
    /// explica. full: la que se ve entera (centrada en su lugar).
    /// </summary>
    Control BoardOffline(string key, CanvasSection section, bool full = false)
    {
        var issue = LiveProblem is var live and not LiveIssue.None ? live
            : _pagesOff.Contains(key) ? LiveIssue.PageFailed
            : LiveIssue.Files;
        Action? retry = issue == LiveIssue.PageFailed ? () => RetryPage(key) : null;
        if (!CanvasBoard.IsPreview(section.Preview))
        {
            var state = LiveState(issue, CanvasTypes.Board, retry);
            return full
                ? new Border { MaxWidth = 460, Padding = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = state }
                : new Border { Background = WithAlpha(_ink.Pill, 0x60), CornerRadius = new CornerRadius(12), Padding = new Thickness(24, 28), Child = state };
        }
        var stack = new StackPanel { Spacing = 10 };
        // Una página que se cayó no es de solo lectura: es un momento; se dice eso, con su «Reintentar».
        stack.Children.Add(issue == LiveIssue.PageFailed ? PageNote(key) : ReadOnlyNote(issue));
        stack.Children.Add(ImageView(section.Preview!));
        if (!full) return stack;
        stack.MaxWidth = Column;
        stack.Margin = new Thickness(24);
        stack.VerticalAlignment = VerticalAlignment.Center;
        return new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    /// <summary>Arriba de la imagen: «Solo lectura en este sistema» y, en Windows, la causa con sus botones.</summary>
    Control ReadOnlyNote(LiveIssue issue)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        label.Children.Add(Ui.Icon(Icons.Eye, _ink.Secondary, 13));
        label.Children.Add(Ui.Text(L.T("Solo lectura en este sistema"), 12, _ink.Secondary, FontWeight.Medium));
        row.Children.Add(new Border
        {
            Background = _ink.Pill, CornerRadius = new CornerRadius(999), Padding = new Thickness(10, 4), VerticalAlignment = VerticalAlignment.Center, Child = label,
        });
        if (issue == LiveIssue.OtherSystem) return row;
        var cause = Ui.Text(LiveTitle(issue, CanvasTypes.Board), 12.5, _ink.Tertiary);
        cause.Margin = new Thickness(10, 0);
        ToolTip.SetTip(cause, LiveHelp(issue, CanvasTypes.Board));
        Grid.SetColumn(cause, 1);
        row.Children.Add(cause);
        if (EngineState.Buttons(_ink, OffersDownload(issue), RetryLive, small: true) is { } buttons)
        {
            Grid.SetColumn(buttons, 2);
            row.Children.Add(buttons);
        }
        return row;
    }

    /// <summary>Una página sola que se cayó: qué pasó (con su porqué al pasar el mouse) y su «Reintentar».</summary>
    Control PageNote(string key)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var icon = Ui.Icon(Icons.Warn, _ink.Warn, 14);
        icon.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(icon);
        var title = Ui.Text(LiveTitle(LiveIssue.PageFailed, CanvasTypes.Board), 12.5, _ink.Secondary, FontWeight.Medium);
        ToolTip.SetTip(title, LiveHelp(LiveIssue.PageFailed, CanvasTypes.Board));
        Grid.SetColumn(title, 1);
        row.Children.Add(title);
        var buttons = EngineState.Buttons(_ink, download: false, () => RetryPage(key), small: true)!;
        Grid.SetColumn(buttons, 2);
        row.Children.Add(buttons);
        return row;
    }

    /// <summary>
    /// Una sección viva (HTML, SVG o Mermaid) cuya página se cayó: lo de sin página (el escenario o el código), con lo que
    /// pasó y «Reintentar» arriba. Si no se cayó, fallback tal cual.
    /// </summary>
    Control WithPageNote(string key, Control fallback)
    {
        if (!LiveOn || !_pagesOff.Contains(key)) return fallback;
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(PageNote(key));
        stack.Children.Add(fallback);
        return stack;
    }

    /// <summary>
    /// Una mesa de trabajo donde no hay página viva se ve como documento (sus pantallas, con el botón del navegador); arriba,
    /// por qué no está la mesa. Null si se puede o si no es una mesa.
    /// </summary>
    Control? DeskOffline(CanvasDoc doc)
    {
        if (CanvasTypes.Of(doc) != CanvasTypes.Desk || LiveOn) return null;
        return new Border
        {
            Background = WithAlpha(_ink.Pill, 0x60),
            BorderBrush = _ink.Hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(24, 28),
            Margin = new Thickness(0, 8, 0, 16),
            Child = LiveState(LiveProblem, CanvasTypes.Desk),
        };
    }

    /// <summary>
    /// La mesa abierta sin su página (sus archivos no se pudieron preparar, o se cayó o no estuvo lista a tiempo): el estado,
    /// en vez de un lugar vacío.
    /// </summary>
    Control DeskState(LiveIssue issue, Action? retry = null) => new Border
    {
        Background = _ink.Surface,
        Child = new Border
        {
            MaxWidth = 460, Padding = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = LiveState(issue, CanvasTypes.Desk, retry),
        },
    };
}
