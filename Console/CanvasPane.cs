namespace Claupet;

using System.Text;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

/// <summary>
/// Claupet Canvas en la Console: el documento vivo que la persona y los agentes (por MCP, CanvasMcp) editan a la vez.
/// Como un documento, sin tarjetas: los controles de cada sección aparecen al pasar el mouse (a la izquierda, su tipo y
/// el asa para moverla; arriba, editar, pedir a la IA, comentar y más), entre sección y sección un «+» inserta otra, y a
/// la derecha va quién la escribió y sus comentarios. Lo que cambia un agente se dibuja solo y se marca con su color.
/// Arriba, el título, la versión, quiénes editan y los botones; abajo, la línea de las versiones.
/// </summary>
sealed partial class CanvasPane : Grid
{
    /// <summary>Cambió la lista de canvas (uno nuevo, otro título, otra versión): la columna de la izquierda se redibuja.</summary>
    public event Action? ListChanged;
    /// <summary>
    /// Un agente pidió mostrar un canvas (el pedido y el título del canvas): la Console lo avisa, sin abrirlo. Antes pasaba
    /// a Canvas sola y sacaba a la persona de lo que estaba haciendo.
    /// </summary>
    public event Action<CanvasOpenRequest, string>? Offered;
    /// <summary>Se pidió mostrar u ocultar la lista de canvas.</summary>
    public event Action? ListToggled;
    /// <summary>Se pidió ver en Proyectos el plan ligado.</summary>
    public event Action<string>? PlanOpened;
    /// <summary>Los planes que se pueden ligar. Sin esto (las pruebas), solo se ofrece abrir un archivo.</summary>
    public Func<Task<IReadOnlyList<PlanEntry>>>? FindPlans { get; set; }

    /// <summary>
    /// Los proyectos desvinculados, los mismos de Proyectos: sus canvas no se ven en la lista (siguen guardados y se
    /// encuentran con Ctrl+K). Sin esto (las pruebas), se ven todos.
    /// </summary>
    public PlanIndex? Hidden
    {
        get => _hidden;
        set
        {
            if (_hidden is not null) _hidden.HiddenChanged -= RefreshList;
            _hidden = value;
            if (_hidden is not null) _hidden.HiddenChanged += RefreshList;
            RefreshList();
        }
    }
    PlanIndex? _hidden;

    void RefreshList()
    {
        if (_listView.Children.Count > 0) RenderList(force: true);
    }

    readonly CanvasStore _store;
    readonly CanvasWatcher? _watcher;
    readonly Func<string, string, Control> _markdown;
    /// <summary>Manda un pedido a un agente de la Terminal (texto, carpeta). Null en las pruebas.</summary>
    readonly Func<string, string?, bool>? _askAgent;
    readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly Border _bar = new();
    readonly Border _timeline = new();
    readonly Border _viewing = new();
    readonly Border _toast = new();
    /// <summary>El visor de una imagen ampliada (ImageZoomView), o vacío.</summary>
    readonly Border _zoom = new();
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(1.8) };
    /// <summary>
    /// Los «hace cuánto» de la lista, con su fecha y cómo reacomodar su fila: se rehacen solos mientras la lista se ve (antes
    /// quedaban viejos hasta el siguiente cambio).
    /// </summary>
    readonly List<(TextBlock Label, DateTimeOffset Updated, Action Fit)> _agoLabels = [];
    readonly DispatcherTimer _agoTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    readonly TextBox _search = new();
    readonly StackPanel _listView = new() { Spacing = 2 };
    Ink _ink = Ink.For(false);
    IReadOnlyList<CanvasSummary> _list = [];
    CanvasDoc? _doc;
    /// <summary>Una versión anterior que se está mirando (solo lectura), o null.</summary>
    CanvasDoc? _past;
    bool _history;
    /// <summary>La sección que se está editando y su caja (se conserva al redibujar, si otro cambia otra sección).</summary>
    string? _editing;
    TextBox? _editor;
    DateTimeOffset _editingSince;
    bool _renamingTitle;
    /// <summary>Quién editó hace un momento (su cara late arriba).</summary>
    readonly Dictionary<string, DateTime> _busy = [];
    /// <summary>Las secciones ya mostradas: solo las nuevas entran con animación.</summary>
    readonly HashSet<string> _seen = [];
    /// <summary>La vista elegida de cada sección que tiene varias (página o código, tabla o gráfico…). No se guarda.</summary>
    readonly Dictionary<string, string> _views = [];
    /// <summary>Las páginas vivas (HTML y SVG, en Windows) de lo último dibujado: al redibujar, las que no cambiaron se reusan.</summary>
    readonly Dictionary<string, ICanvasLivePage> _live = [];
    readonly HashSet<string> _liveShown = [];
    /// <summary>WebView2 falló una vez: hasta cerrar, las páginas vuelven al botón del navegador.</summary>
    bool _liveOff;
    /// <summary>Lo que flota sobre el documento en este momento (el aviso, las versiones…): las páginas vivas no lo tapan.</summary>
    readonly List<Control> _overlaysOn = [];
    int _shownVersion;

    public CanvasPane(Func<string, string, Control> markdown, CanvasStore? store = null, Func<string, string?, bool>? askAgent = null, CanvasSessions? sessions = null)
    {
        _store = store ?? CanvasStore.Default;
        _markdown = markdown;
        _askAgent = askAgent;
        _sessions = sessions;
        RowDefinitions = new RowDefinitions("Auto,*");
        ClipToBounds = true;
        Grid.SetRow(_scroll, 1);
        Children.Add(_bar);
        Children.Add(_scroll);
        InitDesk();
        Children.Add(_deskArea);
        Grid.SetRow(_boardArea, 1);
        Children.Add(_boardArea);
        foreach (var overlay in new[] { _timeline, _viewing, _toast })
        {
            Grid.SetRow(overlay, 1);
            Children.Add(overlay);
        }
        // El visor de imágenes tapa todo el panel, también la barra de arriba.
        Grid.SetRowSpan(_zoom, 2);
        _zoom.IsVisible = false;
        Children.Add(_zoom);
        _scroll.ScrollChanged += (_, _) =>
        {
            PaintBarLine();
            FillNear(); // las secciones que esperaban, si ya se acercan
        };
        // Un clic fuera de la sección que se edita la guarda; uno fuera de una pizarra en la que se dibuja la deja de dibujar
        // (los clics dentro de la pizarra son de su página y no llegan aquí).
        _scroll.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (_editing is { } id && e.Source is Visual v && !IsInside(v, id)) SaveEditing();
            StopDrawing();
        }, RoutingStrategies.Tunnel);
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); ShowOverlay(_toast, false); };
        // Canvas en vivo: lo que escriben los agentes de la Terminal (CanvasPane.Writing.cs) y el aviso «escribe allá».
        InitAway();
        _writeTimer.Tick += (_, _) => WriteTick();
        ListenWriters();
        if (_sessions is not null) _sessions.Changed += ListenWriters;
        _busyTimer.Tick += (_, _) => Rest();
        _bumpTimer.Tick += (_, _) => { _bumpTimer.Stop(); if (_versionPill is not null) _versionPill.RenderTransform = TransformOperations.Parse("scale(1)"); };
        _search.TextChanged += (_, _) => RenderList();
        _agoTimer.Tick += (_, _) => RefreshAgo();
        _listView.AttachedToVisualTree += (_, _) => _agoTimer.Start();
        _listView.DetachedFromVisualTree += (_, _) => _agoTimer.Stop();
        // Al volver a Canvas, el avance del plan ligado puede ser otro. La primera vez, aquí se lee y se dibuja.
        AttachedToVisualTree += (_, _) =>
        {
            if (EnsureLoaded()) return;
            _bar.Child = Bar();
        };
        _bar.SizeChanged += (_, _) => FitPlanChip();
        try
        {
            _watcher = new CanvasWatcher(_store);
            _watcher.Changed += id => Dispatcher.UIThread.Post(() => OnDiskChanged(id));
            _watcher.OpenRequested += () => Dispatcher.UIThread.Post(CheckOpenRequest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { ErrorLog.Write(ex); }
        // Al abrir la Console no se lee ni se dibuja nada de Canvas (antes, todos los canvas y el último entero, aunque se
        // abriera la Terminal): la lista se lee aparte, y el documento se dibuja la primera vez que se ve (EnsureLoaded).
        var listed = _store;
        _ = Task.Run(() =>
        {
            try { listed.List(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        });
    }

    /// <summary>Todavía no se leyó la lista ni se dibujó el documento: se hace al verse o al pedirse algo de Canvas.</summary>
    bool _pending = true;

    /// <summary>
    /// La primera vez que se necesita: lee la lista (ya leída aparte al abrir, así que es de la memoria) y dibuja el canvas
    /// pedido o el más reciente. Devuelve si lo hizo ahora (el dibujo ya incluye la barra).
    /// </summary>
    bool EnsureLoaded(string? id = null)
    {
        if (!_pending) return false;
        _pending = false;
        Reload();
        var first = id ?? (_list.Count > 0 ? _list[0].Id : null);
        _doc = first is null ? null : _store.Load(first);
        Render();
        return true;
    }

    /// <summary>Para las pruebas: si ya se leyó y se dibujó Canvas.</summary>
    internal bool DocumentLoaded => !_pending;

    /// <summary>
    /// Lo deja dibujado sin que se vea (la Console lo pide un rato después de abrir, con la ventana quieta): así entrar a
    /// Canvas la primera vez es tan rápido como las demás, y abrir la Console no lo espera.
    /// </summary>
    public void Preload() => EnsureLoaded();

    public IReadOnlyList<CanvasSummary> List
    {
        get
        {
            EnsureLoaded();
            return _list;
        }
    }

    public string? CurrentId
    {
        get
        {
            EnsureLoaded();
            return _doc?.Id;
        }
    }

    public void SetInk(Ink ink)
    {
        // Se llama al cambiar de pestaña aunque los colores sean los mismos: sin esto, cada cambio volvía a dibujar el
        // canvas abierto entero. Antes de la primera vez, solo se guardan los colores (EnsureLoaded dibuja con ellos).
        if (ReferenceEquals(ink, _ink)) return;
        if (_pending)
        {
            _ink = ink;
            return;
        }
        var before = DeskTheme();
        _ink = ink;
        // La mesa lleva los colores en su página: con otro tema se vuelve a hacer (conservando la pantalla elegida).
        if (_desk is not null && DeskTheme() != before)
        {
            var sel = _deskSel;
            DropDesk();
            _deskSel = sel;
        }
        Render(keepScroll: true);
    }

    /// <summary>Los canvas que los agentes pidieron mostrar (al abrirse la Console o mientras está abierta): se avisan.</summary>
    public void CheckOpenRequest()
    {
        foreach (var request in _store.TakeOpenRequests())
        {
            CanvasDoc? doc = null;
            try { doc = _store.Load(request.Id); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CanvasException) { ErrorLog.Write(ex); }
            if (doc is not null) Offered?.Invoke(request, doc.Title.Length > 0 ? doc.Title : L.T("Sin título"));
        }
    }

    /// <summary>Muestra un canvas que puede ser nuevo (lo creó Proyectos): primero vuelve a leer la lista.</summary>
    public void Show(string id)
    {
        if (!EnsureLoaded(id)) Reload();
        Select(id);
        ListChanged?.Invoke();
    }

    public void Select(string id)
    {
        if (EnsureLoaded(id))
        {
            OpenDesk();
            ListChanged?.Invoke();
            return;
        }
        if (_doc?.Id == id)
        {
            OpenDesk();
            return;
        }
        SaveEditing(); // lo que se estaba escribiendo se guarda: el clic en la lista no pasa por el documento
        LeavePast();
        if (_mesa) LeaveMesa();
        _expanded = null;
        _doc = _store.Load(id);
        _seen.Clear();
        _views.Clear();
        _scroll.Offset = default;
        Render();
        OpenDesk();
        ListChanged?.Invoke();
    }

    /// <summary>
    /// Una mesa de trabajo se abre en la mesa, a pantalla completa (una pizarra ya se ve entera en Render). También si es
    /// la primera que se abre o la que ya se veía: si no, quedaba su documento, vacío.
    /// </summary>
    void OpenDesk()
    {
        if (!_mesa && BoardsEnabled && _doc is { } doc && CanvasTypes.Of(doc) == CanvasTypes.Desk) EnterMesa();
    }

    /// <summary>Un canvas nuevo, con una sección de texto lista para escribir.</summary>
    public void New()
        => New(CanvasTypes.Document);

    /// <summary>Los atajos mientras se ve Canvas: Ctrl+K (comandos), Ctrl+N (nuevo), Ctrl+J (pedir a la IA).</summary>
    public void HandleKey(KeyEventArgs e)
    {
        // La pizarra entera sin su página es de solo lectura, sin barra para pedir: valen los atajos del documento. Apagada,
        // se ve el aviso: también.
        if ((_mesa || (FullBoard() is not null && FullPage() is not null)) && !ShowsBoardsOff())
        {
            // Ctrl+J: a la barra de pedir (la de la mesa o la de la pizarra).
            if (e.Key == Key.J && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                FocusAsk();
                e.Handled = true;
            }
            else if (_mesa && e.Key == Key.Escape && _picking)
            {
                _picking = false;
                PostDesk(new { t = "pick", on = false });
                RenderAsk();
                e.Handled = true;
            }
            if (_mesa || e.Handled) return;
        }
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        switch (e.Key)
        {
            case Key.K: Palette(); break;
            case Key.N: New(); break;
            case Key.J when _doc is not null: AskShortcut(); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// Pedir a la IA (Ctrl+J, el botón de arriba o Ctrl+K): en la mesa o en la pizarra entera, a su barra (hay un solo lugar
    /// para pedir); en un documento, el cuadro para pedir sobre el canvas. La pizarra sin su página o apagada no tiene
    /// barra: como en un documento.
    /// </summary>
    void AskShortcut(Control? anchor = null)
    {
        if ((_mesa || (FullBoard() is not null && FullPage() is not null)) && !ShowsBoardsOff()) FocusAsk();
        else if (_doc is not null) AskPopup(anchor ?? _bar, null);
    }

    /// <summary>El foco a la barra de pedir: la de la página, en la pizarra entera con su página; si no, la de Avalonia.</summary>
    void FocusAsk()
    {
        if (!_mesa && FullPage() is { } page)
        {
            page.FocusPage();
            page.Post("""{"t":"ask-focus"}""");
        }
        else _askInput.Focus();
    }

    void Reload() => _list = _store.List();

    void OnDiskChanged(string id)
    {
        // Antes de verse Canvas no hay nada dibujado que poner al día: se lee todo al verse.
        if (_pending) return;
        var before = _list;
        Reload();
        if (_doc is { } doc && doc.Id == id)
        {
            var fresh = _store.Load(id);
            if (fresh is null)
            {
                CancelEditing();
                _doc = _list.Count > 0 ? _store.Load(_list[0].Id) : null;
                Render();
            }
            else if (fresh.Version != doc.Version)
            {
                // Lo que tocaron otros desde la versión que se veía: lo de un agente que se veía escribir termina (queda
                // marcado y su aviso ofrece «Deshacer»); lo de afuera llega entero y se anima (CanvasPane.Arrivals.cs).
                var seen = doc;
                foreach (var change in fresh.Changes.Where(c => c.Version > doc.Version && c.Author != CanvasJson.User))
                {
                    var then = _store.LoadVersion(id, change.Version - 1) ?? seen;
                    var after = _store.LoadVersion(id, change.Version) ?? fresh;
                    if (_writers.FirstOrDefault(w => w.DocId == id && w.Name == change.Author && w.Complete) is { } writer) Finished(writer, change, then, after);
                    else Arrived(change, then, after);
                }
                if (_editing is { } editing && fresh.Section(editing) is { } s && s.Updated > _editingSince && s.Author != CanvasJson.User)
                    Toast(L.T("{0} también cambió esta sección", CanvasJson.AuthorLabel(s.Author)), Icons.Warn);
                _doc = fresh;
                Render(keepScroll: true);
                ScheduleCalm();
            }
        }
        else if (_doc is null && _list.Count > 0)
        {
            _doc = _store.Load(_list[0].Id);
            Render();
        }
        // Otro canvas: si se ve insertado en este, se pone al día.
        if (_doc is { } current && current.Id != id) RefreshInserted(id);
        if (!before.SequenceEqual(_list)) ListChanged?.Invoke();
        else RenderList();
    }

    /// <summary>Al rato, las caras dejan de latir (las marcas de lo nuevo se apagan solas: TickArrivals).</summary>
    void ScheduleCalm()
    {
        _busyTimer.Stop();
        _busyTimer.Start();
    }

    readonly DispatcherTimer _busyTimer = new() { Interval = TimeSpan.FromSeconds(6) };

    void Rest()
    {
        _busyTimer.Stop();
        foreach (var key in _busy.Where(p => DateTime.UtcNow - p.Value > TimeSpan.FromSeconds(5)).Select(p => p.Key).ToList()) _busy.Remove(key);
        _bar.Child = Bar();
        RenderList(force: true); // el «hace cuánto» y el punto que late cambian con el tiempo
    }

    /// <summary>Al cerrar la ventana: deja de mirar la carpeta y apaga los temporizadores.</summary>
    public void Close()
    {
        SaveEditing();
        _watcher?.Dispose();
        _writeTimer.Stop();
        _busyTimer.Stop();
        _toastTimer.Stop();
        _agoTimer.Stop();
        _bumpTimer.Stop();
        _askTimer.Stop();
        WatchAsk([]);
        StopShots();
        StopSaying();
        ClosePopover();
    }

    // ── Cambios de la persona ───────────────────────────────────────────────────────────

    /// <summary>Aplica operaciones como «user»; un error sale en un aviso, sin perder lo que se escribía.</summary>
    bool Apply(params CanvasOp[] ops)
    {
        if (_doc is null || _past is not null) return false;
        try
        {
            _doc = _store.Apply(_doc.Id, ops, CanvasJson.User).Doc;
            Reload();
            ListChanged?.Invoke();
            return true;
        }
        catch (CanvasException ex)
        {
            Toast(ex.Message, Icons.Warn);
            return false;
        }
    }

    void StartEditing(CanvasSection section)
    {
        if (_past is not null) return;
        if (_editing is not null && _editing != section.Id) SaveEditing();
        _editing = section.Id;
        _editingSince = section.Updated;
        var prose = section.Kind == CanvasKinds.Markdown;
        _editor = new TextBox
        {
            Text = section.Content,
            AcceptsReturn = true,
            AcceptsTab = !prose,
            TextWrapping = prose ? TextWrapping.Wrap : TextWrapping.NoWrap,
            FontFamily = prose ? Ink.Sans : Ink.Mono,
            FontSize = prose ? 14.5 : 13,
            MinHeight = 90,
            MaxHeight = 620,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            PlaceholderText = section.Kind switch
            {
                CanvasKinds.Markdown => L.T("Escriba…"),
                CanvasKinds.Image => "https://… · C:\\… · data:image/…",
                _ => "",
            },
        };
        Plain(_editor);
        ScrollViewer.SetHorizontalScrollBarVisibility(_editor, ScrollBarVisibility.Auto);
        _editor.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Enter or Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { SaveEditing(); e.Handled = true; }
            else if (e.Key == Key.Escape) { CancelEditing(); Render(keepScroll: true); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        Render(keepScroll: true);
        Dispatcher.UIThread.Post(() => _editor?.Focus(), DispatcherPriority.Background);
    }

    void SaveEditing()
    {
        if (_editing is not { } id || _editor is null) return;
        var text = _editor.Text ?? "";
        var changed = _doc?.Section(id) is { } s && s.Content != text;
        CancelEditing();
        if (changed) Apply(new CanvasOp("replace", Id: id, Content: text));
        Render(keepScroll: true);
    }

    /// <summary>Sin los fondos ni el marco de Fluent, que al enfocar la caja la pintan de negro y azul en cualquier tema.</summary>
    void Plain(TextBox box, IBrush? background = null)
    {
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" })
            box.Resources[key] = background ?? Brushes.Transparent;
        foreach (var key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = Brushes.Transparent;
        box.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        foreach (var key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" })
            box.Resources[key] = _ink.Text;
        box.SelectionBrush = WithAlpha(_ink.Accent, 0x59);
    }

    void CancelEditing()
    {
        _editing = null;
        _editor = null;
    }

    bool IsInside(Visual visual, string sectionId)
    {
        for (Visual? v = visual; v is not null; v = v.GetVisualParent())
            if (v is Control { Tag: string tag } && tag == "blk:" + sectionId) return true;
        // Lo que está en una ventana emergente (un menú) no cuenta como «afuera».
        return TopLevel.GetTopLevel(visual) is PopupRoot;
    }

    /// <summary>Un plan de partida: una etapa y dos tareas, para ver el resumen, el tablero y el cronograma de una vez.</summary>
    static string PlanTemplate() => new System.Text.Json.Nodes.JsonObject
    {
        ["claupet"] = Plan.Format,
        ["titulo"] = L.T("Plan nuevo"),
        ["inicio"] = DateTime.Today.ToString("yyyy-MM-dd"),
        ["etapas"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["id"] = "e1", ["nombre"] = L.T("Etapa 1") }),
        ["tareas"] = new System.Text.Json.Nodes.JsonArray(
            new System.Text.Json.Nodes.JsonObject { ["id"] = "t1", ["titulo"] = L.T("Primera tarea"), ["etapa"] = "e1", ["dias"] = 2, ["estado"] = "en-curso" },
            new System.Text.Json.Nodes.JsonObject { ["id"] = "t2", ["titulo"] = L.T("Segunda tarea"), ["etapa"] = "e1", ["dias"] = 3, ["depende"] = new System.Text.Json.Nodes.JsonArray("t1") }),
    }.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";

    void AddSection(string kind, string? after, string? view = null)
    {
        var language = kind switch { CanvasKinds.Diagram => "mermaid", CanvasKinds.Data => view == "chart" ? "csv" : "json", CanvasKinds.Plan => "json", _ => null };
        var content = kind switch
        {
            CanvasKinds.Html => "<!doctype html>\n<html>\n<body style=\"font-family:system-ui;display:grid;place-items:center;height:100vh;margin:0\">\n  <h1>Hola</h1>\n</body>\n</html>\n",
            CanvasKinds.Diagram => "graph LR\n  A[Idea] --> B[Diseño] --> C[Listo]\n",
            CanvasKinds.Svg => "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 100\">\n  <circle cx=\"50\" cy=\"50\" r=\"36\" fill=\"#D97757\"/>\n</svg>\n",
            CanvasKinds.Data when view == "chart" => "Día,Valor\nLun,42\nMar,58\nMié,51\nJue,77\nVie,93\n",
            CanvasKinds.Data => "{\n  \n}\n",
            CanvasKinds.Plan => PlanTemplate(),
            CanvasKinds.Board => CanvasBoard.Empty,
            _ => "",
        };
        if (!Apply(new CanvasOp("insert", Kind: kind, Language: language, Content: content, After: after))) return;
        var added = _doc!.Sections.MaxBy(s => int.TryParse(s.Id.AsSpan(1), out var n) ? n : 0)!;
        if (view is not null) _views[added.Id] = view;
        if (kind is CanvasKinds.Markdown or CanvasKinds.Code or CanvasKinds.Image) StartEditing(added);
        else Render(keepScroll: true);
    }

    /// <summary>Le pide a un agente de la Terminal un cambio en este canvas (o en una sección).</summary>
    void Ask(CanvasSection? section, string request)
    {
        SaveEditing(); // el agente lee el canvas: tiene que estar lo que se acaba de escribir
        if (_doc is not { } doc || string.IsNullOrWhiteSpace(request)) return;
        var where = section is null ? "" : L.T(", sección {0}", section.Id);
        var text = L.T("En el canvas «{0}» (id {1}){2}: {3}. Usa canvas_read y canvas_edit de claupet-canvas.", doc.Title, doc.Id, where, request.Trim());
        if (_askAgent is null) return;
        Toast(_askAgent(text, doc.Folder) ? L.T("Enviado al agente") : L.T("Listo en la Terminal"), Icons.Spark);
    }

    // ── Dibujo ──────────────────────────────────────────────────────────────────────────

    void Render(bool keepScroll = false)
    {
        var offset = _scroll.Offset;
        // Con la pizarra y la mesa apagadas (Ajustes › Canvas), la mesa no queda abierta.
        if (_mesa && !BoardsEnabled)
        {
            LeaveMesa();
            return;
        }
        // Una pizarra o una mesa apagadas: el aviso para encenderlas, en lugar de su vista.
        var off = ShowsBoardsOff();
        var mesa = !off && ShowingMesa();
        // Una pizarra a pantalla completa: la de un canvas pizarra o la sección que se pidió ver entera.
        var board = mesa || off ? null : FullBoard();
        _bar.Child = Bar();
        var shown = _past ?? _doc;
        _liveShown.Clear();
        _scroll.IsVisible = !mesa && board is null;
        _deskArea.IsVisible = mesa;
        _boardArea.IsVisible = board is not null;
        if (shown?.Id != _blocksOf)
        {
            ForgetBlocks(); // otro canvas: nada de lo dibujado se reusa
            _pagesOff.Clear(); // ni lo que se había caído: sus páginas se intentan de nuevo
            _blocksOf = shown?.Id;
        }
        _scroll.Content = off ? BoardsOffState() : mesa || board is not null ? null : shown is null ? Empty() : Document(shown);
        // Una mesa de trabajo donde no hay página viva: como documento, con el motivo arriba (vacía no queda en blanco).
        // Apagada manda el aviso de apagada.
        if (!off && _scroll.Content is Panel column && shown is not null && DeskOffline(shown) is { } offline) column.Children.Insert(0, offline);
        if (mesa) RenderDesk(_doc!);
        if (board is { } full)
        {
            RenderFullBoard(full.Doc, full.Section);
            // «Pedir a la IA» de arriba va si la pizarra quedó con su página (AskTarget): se sabe recién ahora.
            _bar.Child = Bar();
            RenderAsk();
        }
        else
        {
            // En la mesa la barra ya la puso RenderDesk.
            if (!mesa) HideAsk();
            _boardArea.Children.Clear();
        }
        foreach (var id in _live.Keys.Where(id => !_liveShown.Contains(id)).ToList())
        {
            _live.Remove(id);
            _blocks.Remove(id); // su sección guardada llevaba esa página: la próxima vez se hace de nuevo
        }
        NoteOpenBoards(); // las pizarras abiertas, para board_draw con Mermaid (CanvasPane.Diagrams)
        if (keepScroll) Dispatcher.UIThread.Post(() => _scroll.Offset = offset, DispatcherPriority.Loaded);
        if (_doc is { } doc && doc.Version != _shownVersion && _shownVersion != 0 && _past is null) Bump();
        _shownVersion = _doc?.Version ?? 0;
        _timeline.Child = _history && _doc is not null ? Timeline(_doc) : null;
        ShowOverlay(_timeline, _history && _doc is not null);
        PaintViewing();
        RenderList();
    }

    Border? _versionPill;
    /// <summary>El canvas de las secciones guardadas (_blocks).</summary>
    string? _blocksOf;

    Control Bar()
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 56, Margin = new Thickness(12, 0, 14, 0) };
        if (_mesa && _doc is { } desk) return MesaBar(desk);
        var toggle = IconButton(Icons.Side, L.T("Lista"), () => ListToggled?.Invoke());
        toggle.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(toggle);
        if (_doc is not { } doc) return bar;

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        // Una pizarra del documento vista entera: se vuelve al documento.
        if (_expanded is not null)
            left.Children.Add(IconButton(Icons.Back, L.T("Volver al documento"), () => { _expanded = null; Render(); }));
        if (_renamingTitle && _past is null)
        {
            var box = new TextBox
            {
                Text = doc.Title, FontFamily = Ink.Display, FontSize = 16, FontWeight = FontWeight.SemiBold,
                MinWidth = 220, MaxWidth = 460, Padding = new Thickness(8, 4), BorderThickness = new Thickness(0), Background = _ink.Pill,
            };
            Plain(box, _ink.Pill);
            void Commit()
            {
                if (!_renamingTitle) return;
                _renamingTitle = false;
                if (box.Text?.Trim() is { Length: > 0 } title && title != doc.Title) Apply(new CanvasOp("title", Title: title));
                Render(keepScroll: true);
            }
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Commit();
                else if (e.Key == Key.Escape) { _renamingTitle = false; Render(keepScroll: true); }
            };
            box.LostFocus += (_, _) => Commit();
            left.Children.Add(box);
            Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Background);
        }
        else
        {
            var title = Ui.Press(Ui.Text(doc.Title, 16, _ink.Text, FontWeight.SemiBold, Ink.Display),
                () => { _renamingTitle = true; Render(keepScroll: true); }, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, L.T("Cambiar el título"));
            title.Padding = new Thickness(8, 4);
            title.CornerRadius = new CornerRadius(8);
            title.MaxWidth = 460;
            left.Children.Add(title);
        }
        _versionPill = new Border
        {
            Background = _ink.Pill,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(8, 1),
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = RelativePoint.Center,
            Child = Ui.Text("v" + doc.Version, 11.5, _ink.Tertiary),
        };
        ToolTip.SetTip(_versionPill, doc.Changes.LastOrDefault() is { } last ? $"{CanvasJson.AuthorLabel(last.Author, last.Model)} · {last.Summary} · {Format.Ago(last.Time)}" : null);
        left.Children.Add(_versionPill);
        Grid.SetColumn(left, 1);
        bar.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        if (PlanChip(doc) is { } chip) right.Children.Add(chip);
        right.Children.Add(Faces(doc));
        Border? ask = null, export = null, more = null, link = null;
        if (_past is null)
        {
            link = IconButton(Icons.Link, doc.Plan is null ? L.T("Ligar a un plan") : L.T("Cambiar el plan ligado"), () => _ = LinkMenuAsync(link!), on: doc.Plan is not null);
            right.Children.Add(link);
        }
        // También en una mesa de trabajo sin pantallas: es lo que la vuelve a abrir. Con la mesa apagada o sin página viva, no.
        if (_past is null && LiveOn && BoardsEnabled && CanMesa(doc))
            right.Children.Add(IconButton(Icons.Desk, L.T("Mesa de diseño"), EnterMesa, accent: true));
        // En la pizarra entera, pedir es en su barra: el botón la enfoca (sin barra, como en una versión vieja, no va).
        if (FullBoard() is null || AskTarget() is not null)
        {
            ask = IconButton(Icons.Spark, L.T("Pedir a la IA") + " · Ctrl+J", () => AskShortcut(ask!));
            right.Children.Add(ask);
        }
        right.Children.Add(IconButton(Icons.History, L.T("Versiones"), ToggleHistory, on: _history));
        right.Children.Add(IconButton(Icons.Play, L.T("Ver en el navegador"), () => Preview(doc, null)));
        export = IconButton(Icons.Export, L.T("Exportar"), () => ExportPopup(export!));
        right.Children.Add(export);
        more = IconButton(Icons.More, L.T("Más"), () => MoreMenu(more!), fill: true);
        right.Children.Add(more);
        Grid.SetColumn(right, 2);
        bar.Children.Add(right);
        PaintBarLine();
        return bar;
    }

    void PaintBarLine()
    {
        _bar.BorderBrush = _ink.Hairline;
        _bar.BorderThickness = new Thickness(0, 0, 0, _scroll.Offset.Y > 4 ? 1 : 0);
    }

    /// <summary>Quiénes editaron hace poco (hasta cuatro, usted al final); la de quien edita ahora late.</summary>
    Control Faces(CanvasDoc doc)
    {
        // Quien escribe ahora va primero (Canvas en vivo).
        var writing = Active();
        var authors = writing.Select(w => w.Name).Concat(doc.Changes.AsEnumerable().Reverse().Select(c => c.Author ?? CanvasJson.User))
            .Where(a => a != CanvasJson.User).Distinct().Take(3).Append(CanvasJson.User).ToList();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var author in authors)
        {
            var writer = writing.FirstOrDefault(w => w.Name == author);
            var face = Avatar(author, 28, writer?.Color);
            face.Margin = new Thickness(row.Children.Count == 0 ? 0 : -7, 0, 0, 0);
            face.BorderBrush = _ink.Surface;
            face.BorderThickness = new Thickness(2);
            var busy = writer is not null || (_busy.TryGetValue(author, out var at) && DateTime.UtcNow - at < TimeSpan.FromSeconds(5));
            var tip = writer is not null ? WritingWhere(writer) is { } where ? L.T("{0} · escribiendo en «{1}»", author, where) : L.T("{0} · escribiendo en una sección", author)
                : busy ? L.T("{0} · editando", CanvasJson.AuthorLabel(author)) : CanvasJson.AuthorLabel(author);
            ToolTip.SetTip(face, tip);
            var color = writer is not null ? new SolidColorBrush(writer.Color) : AuthorColor(author);
            // Sin animaciones, quieta con un anillo de 2 px de su color.
            if (busy && TerminalPane.Animate) Pulse(face, color);
            else if (busy) face.BoxShadow = new BoxShadows(new BoxShadow { Spread = 2, Color = ((ISolidColorBrush)color).Color });
            if (writer is not null)
            {
                // Tocarla lleva la vista a donde escribe.
                face.Cursor = new Cursor(StandardCursorType.Hand);
                face.PointerPressed += (_, e) => { e.Handled = true; GoTo(writer); };
            }
            row.Children.Add(face);
        }
        return row;
    }

    /// <summary>Dónde escribe un agente, para la leyenda de su cara: el nombre de la sección, o null si no tiene.</summary>
    string? WritingWhere(Writer w)
    {
        var op = w.Draft?.Ops.LastOrDefault(o => o.Op is "insert" or "edit" or "replace" or "append");
        var section = op?.Id is { } id ? _doc?.Section(id) : null;
        var name = section is not null ? SectionName(section) : op?.Op == "insert" && op.Kind is null or CanvasKinds.Markdown && op.Content is { } c
            ? SectionName(new CanvasSection { Kind = CanvasKinds.Markdown, Content = c, Title = op.Title }) : op?.Title;
        return name;
    }

    /// <summary>La píldora de la versión crece y vuelve, como un latido, cuando sube la versión (con transiciones).</summary>
    void Bump()
    {
        if (_versionPill is null) return;
        _versionPill.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }];
        _versionPill.RenderTransform = TransformOperations.Parse("scale(1.22)");
        _bumpTimer.Stop();
        _bumpTimer.Start();
    }

    readonly DispatcherTimer _bumpTimer = new() { Interval = TimeSpan.FromMilliseconds(190) };

    Control Empty()
    {
        var panel = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 110, 24, 24) };
        var mark = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(18), Background = _ink.Pill, HorizontalAlignment = HorizontalAlignment.Center, Child = Ui.Icon(Icons.Canvas, _ink.Accent, 28) };
        panel.Children.Add(mark);
        panel.Children.Add(new TextBlock { Text = "Canvas", FontFamily = Ink.Display, FontSize = 22, FontWeight = FontWeight.SemiBold, Foreground = _ink.Text, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = L.T("Usted y cualquier IA, en el mismo documento."), Foreground = _ink.Secondary, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        Border? create = null;
        create = IconButton(Icons.Plus, L.T("Nuevo"), () => NewMenu(create!), size: 44, glyph: 20);
        create.Background = _ink.Accent;
        create.Tag = "solid";
        ((Avalonia.Controls.Shapes.Path)((Viewbox)create.Child!).Child!).Stroke = Ink.On(_ink.Accent);
        buttons.Children.Add(create);
        var connect = IconButton(Icons.Link, L.T("Usar desde otras apps"), CopyConfig, size: 44, glyph: 20);
        connect.Background = _ink.Pill;
        connect.Tag = "solid";
        buttons.Children.Add(connect);
        panel.Children.Add(buttons);
        Enter(panel, 0);
        return panel;
    }

    // ── Versiones ───────────────────────────────────────────────────────────────────────

    void ToggleHistory()
    {
        _history = !_history;
        if (!_history) LeavePast();
        Render(keepScroll: true);
    }

    Control Timeline(CanvasDoc doc)
    {
        var available = _store.Versions(doc.Id).ToHashSet();
        var track = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) };
        track.Children.Add(new Border { Height = 2, Background = _ink.Pill, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) });
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        foreach (var change in doc.Changes.TakeLast(24))
        {
            var version = change.Version;
            var current = (_past?.Version ?? doc.Version) == version;
            var color = AuthorColor(change.Author);
            var dot = new Border
            {
                Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
                BorderBrush = color, BorderThickness = new Thickness(2),
                Background = current ? color : _ink.Raised,
                RenderTransformOrigin = RelativePoint.Center,
                RenderTransform = current ? TransformOperations.Parse("scale(1.3)") : TransformOperations.Parse("scale(1)"),
                Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(180) }],
                Cursor = new Cursor(StandardCursorType.Hand),
                Opacity = version == doc.Version || available.Contains(version) ? 1 : 0.35,
            };
            ToolTip.SetTip(dot, $"v{version} · {CanvasJson.AuthorLabel(change.Author, change.Model)} · {change.Summary} · {Format.Ago(change.Time)}");
            dot.PointerEntered += (_, _) => dot.RenderTransform = TransformOperations.Parse("scale(1.35)");
            dot.PointerExited += (_, _) => dot.RenderTransform = TransformOperations.Parse(current ? "scale(1.3)" : "scale(1)");
            dot.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                if (version == doc.Version) { LeavePast(); Render(keepScroll: true); }
                else if (available.Contains(version) && _store.LoadVersion(doc.Id, version) is { } past) { SaveEditing(); _past = past; Render(keepScroll: true); }
            };
            dots.Children.Add(dot);
        }
        track.Children.Add(dots);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Ui.Icon(Icons.History, _ink.Tertiary, 15));
        row.Children.Add(track);
        row.Children.Add(IconButton(Icons.Close, L.T("Cerrar"), ToggleHistory, size: 28, glyph: 14));
        return Floating(row, new Thickness(14, 6, 6, 6));
    }

    void PaintViewing()
    {
        if (_past is not { } past || _doc is not { } doc)
        {
            ShowOverlay(_viewing, false);
            return;
        }
        var author = doc.Changes.FirstOrDefault(c => c.Version == past.Version)?.Author;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Avatar(author, 20));
        row.Children.Add(Ui.Text($"v{past.Version}", 12.5, _ink.Text, FontWeight.SemiBold));
        row.Children.Add(IconButton(Icons.Undo, L.T("Restaurar esta versión"), () =>
        {
            try
            {
                _doc = _store.Restore(doc.Id, past.Version, CanvasJson.User);
                _past = null;
                Reload();
                Render(keepScroll: true);
                Toast(L.T("Restaurado"), Icons.Undo);
                ListChanged?.Invoke();
            }
            catch (CanvasException ex) { Toast(ex.Message, Icons.Warn); }
        }, size: 28, glyph: 14));
        row.Children.Add(IconButton(Icons.Close, L.T("Volver a la de ahora"), () => { LeavePast(); Render(keepScroll: true); }, size: 28, glyph: 14));
        _viewing.Child = Floating(row, new Thickness(8, 4, 4, 4));
        _viewing.VerticalAlignment = VerticalAlignment.Top;
        _viewing.Margin = new Thickness(0, 10, 0, 0);
        ShowOverlay(_viewing, true);
    }

    void LeavePast() => _past = null;

    // ── Lista de la izquierda ───────────────────────────────────────────────────────────

    /// <summary>La búsqueda y los canvas (la columna de la izquierda de la Console).</summary>
    public Control ListView()
    {
        if (_listView.Parent is Panel old) old.Children.Remove(_listView);
        if (EnsureLoaded()) return _listView; // el dibujo del documento ya hizo la lista
        RenderList(force: true);
        return _listView;
    }

    /// <summary>Lo que mostraba la lista la última vez: cada dibujo del documento la pide, y si nada cambió no se rehace.</summary>
    (IReadOnlyList<CanvasSummary> List, string? Current, string Filter, Ink Ink)? _listState;
    /// <summary>Los canvas que ya estaban en la lista: solo los que aparecen entran con animación.</summary>
    readonly HashSet<string> _listIds = [];

    void RenderList(bool force = false)
    {
        (IReadOnlyList<CanvasSummary> List, string? Current, string Filter, Ink Ink) state = (_list, _doc?.Id, _search.Text?.Trim() ?? "", _ink);
        if (!force && _listState is { } last && last.List.SequenceEqual(state.List) && last.Current == state.Current && last.Filter == state.Filter && last.Ink == state.Ink)
            return;
        _listState = state;
        _listView.Children.Clear();
        _agoLabels.Clear();
        _search.PlaceholderText = L.T("Buscar");
        Plain(_search);
        _search.Background = _ink.Pill;
        _search.BorderThickness = new Thickness(0);
        _search.CornerRadius = new CornerRadius(10);
        _search.Padding = new Thickness(32, 7, 10, 7);
        _search.FontSize = 13.5;
        var search = new Panel { Margin = new Thickness(2, 0, 2, 10) };
        if (_search.Parent is Panel previous) previous.Children.Remove(_search);
        search.Children.Add(_search);
        var lens = Ui.Icon(Icons.Search, _ink.Tertiary, 14);
        lens.HorizontalAlignment = HorizontalAlignment.Left;
        lens.Margin = new Thickness(11, 0, 0, 0);
        lens.IsHitTestVisible = false;
        search.Children.Add(lens);
        _listView.Children.Add(search);
        var filter = _search.Text?.Trim() ?? "";
        var i = 0;
        var shown = new HashSet<string>();
        // Por proyecto, como las sesiones de la Terminal: primero el del canvas más reciente (la lista ya viene así) y los
        // que no son de ningún proyecto, al final. Con un solo grupo sin proyecto no hace falta título.
        var groups = _list.Where(s => Matches(s, filter) && _hidden?.IsHidden(s.Project) != true).GroupBy(s => s.Project ?? "", PathComparer)
            .OrderBy(g => g.Key.Length == 0 ? 1 : 0).ToList();
        var headed = groups.Count > 1 || groups is [{ Key.Length: > 0 }];
        foreach (var group in groups)
        {
            // Al buscar se ve todo lo que coincide, aunque su grupo esté plegado.
            var folded = filter.Length == 0 && _folded.Contains(group.Key);
            if (headed) _listView.Children.Add(GroupHead(group.Key, group.Count(), folded));
            if (folded) continue;
            // Dentro del proyecto, por tipo (documentos, mesas de trabajo, pizarras), cada uno con su título si hay de
            // varios; dentro de cada tipo, del más reciente al más viejo.
            var mixed = group.Select(s => s.Type).Distinct().Count() > 1;
            foreach (var type in CanvasTypes.All)
            {
                var ofType = group.Where(s => (CanvasTypes.IsValid(s.Type) ? s.Type : CanvasTypes.Document) == type).ToList();
                if (ofType.Count == 0) continue;
                if (mixed) _listView.Children.Add(TypeHead(type, ofType.Count));
                foreach (var summary in ofType)
                {
                    var row = ListRow(summary);
                    if (!_listIds.Contains(summary.Id)) Enter(row, i++ * 30, distance: 6);
                    shown.Add(summary.Id);
                    _listView.Children.Add(row);
                }
            }
        }
        _listIds.Clear();
        _listIds.UnionWith(shown);
        // Al pie, los proyectos desvinculados que tienen canvas: elegir uno lo vuelve a mostrar (aquí y en Proyectos).
        var away = _hidden?.HiddenFolders.Where(f => _list.Any(s => s.Project is { } p && PathComparer.Equals(PlanIndex.Key(p), PlanIndex.Key(f)))).ToList() ?? [];
        if (away.Count > 0)
        {
            Border? more = null;
            more = Ui.Press(Ui.Text(L.T("Desvinculados ({0})", away.Count), 12, _ink.Tertiary), () =>
                DropList.Show(more!, _ink, [.. away.Select(f => new DropList.Entry(f, L.T("Proyecto {0}", ProjectName(f))))], id =>
                {
                    if (id is not null) _hidden!.Unhide(id);
                }), (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, L.T("Desvinculados"));
            more.Padding = new Thickness(8, 5);
            more.Margin = new Thickness(0, 10, 0, 0);
            more.CornerRadius = new CornerRadius(8);
            more.HorizontalAlignment = HorizontalAlignment.Left;
            ToolTip.SetTip(more, L.T("Los proyectos que quitó de la lista. Elija uno para volver a verlo."));
            _listView.Children.Add(more);
        }
    }

    static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Los proyectos plegados en la lista (su carpeta; «» el grupo de los que no son de ninguno).</summary>
    readonly HashSet<string> _folded = new(PathComparer);

    /// <summary>El nombre de un proyecto en la lista: el de su carpeta; sin proyecto, «Sin proyecto».</summary>
    static string ProjectName(string? project) => project is not { Length: > 0 } ? L.T("Sin proyecto")
        : Path.GetFileName(Path.TrimEndingDirectorySeparator(project)) is { Length: > 0 } name ? name : project;

    /// <summary>Lo buscado está en el título, en el nombre del proyecto o en quién trabajó en el canvas (el agente o el modelo).</summary>
    static bool Matches(CanvasSummary s, string filter) =>
        filter.Length == 0
        || s.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
        || ProjectName(s.Project).Contains(filter, StringComparison.CurrentCultureIgnoreCase)
        || s.Entries.Any(e => CanvasJson.AuthorLabel(e.Author).Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || e.Model is { } model && CanvasJson.ModelLabel(model).Contains(filter, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>El título de un proyecto: la flecha, su nombre (la carpeta, en el tooltip) y cuántos canvas tiene; se pliega al tocarlo.</summary>
    Border GroupHead(string project, int count, bool folded)
    {
        var name = ProjectName(project);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 26 };
        var chevron = Ui.Icon(folded ? Icons.Folded : Icons.Unfolded, _ink.Tertiary, 10, 2);
        chevron.Margin = new Thickness(0, 0, 7, 0);
        row.Children.Add(chevron);
        var label = Ui.Text(name, 12, _ink.Secondary, FontWeight.SemiBold);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        var number = Ui.Text(count.ToString(), 11.5, _ink.Tertiary);
        number.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(number, 2);
        row.Children.Add(number);
        var head = Ui.Press(row, () =>
        {
            if (!_folded.Add(project)) _folded.Remove(project);
            RenderList(force: true);
        }, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, folded ? L.T("Mostrar {0}", name) : L.T("Plegar {0}", name));
        head.Padding = new Thickness(8, 0);
        head.CornerRadius = new CornerRadius(8);
        // El primero va pegado a la búsqueda; los demás, separados del grupo de arriba.
        head.Margin = new Thickness(0, _listView.Children.Count > 1 ? 8 : 0, 0, 2);
        if (project.Length > 0) ToolTip.SetTip(head, project);
        // Con clic derecho, lo mismo que en Proyectos: abrir la carpeta o desvincularlo (deja de verse en las dos listas).
        if (project.Length > 0 && _hidden is { } hidden)
            head.ContextRequested += (_, e) =>
            {
                e.Handled = true;
                DropList.Show(head, _ink,
                [
                    new DropList.Entry("carpeta", L.T("Abrir la carpeta"), Action: true),
                    new DropList.Entry("desvincular", L.T("Desvincular el proyecto"), Danger: true),
                ], id =>
                {
                    if (id == "carpeta") Shell.Open(project);
                    if (id != "desvincular") return;
                    hidden.Hide(project);
                    Toast(L.T("«{0}» ya no se ve en Proyectos ni en Canvas", name), Icons.Check, (L.T("Deshacer"), () => hidden.Unhide(project)));
                });
            };
        return head;
    }

    Border ListRow(CanvasSummary summary)
    {
        var current = summary.Id == _doc?.Id;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        // Una miniatura: un documento, con sus líneas (la primera del color de quien lo cambió); una mesa o una
        // pizarra, el ícono de su tipo.
        var type = CanvasTypes.IsValid(summary.Type) ? summary.Type : CanvasTypes.Document;
        if (type == CanvasTypes.Document)
        {
            var lines = new StackPanel { Spacing = 3 };
            lines.Children.Add(new Border { Height = 3, Width = 15, CornerRadius = new CornerRadius(2), Background = AuthorColor(summary.LastAuthor), HorizontalAlignment = HorizontalAlignment.Left });
            foreach (var w in new[] { 24.0, 20, 24, 14 }) lines.Children.Add(new Border { Height = 3, Width = w, CornerRadius = new CornerRadius(2), Background = _ink.Pill, HorizontalAlignment = HorizontalAlignment.Left });
            var sheet = new Card(_ink, 7)
            {
                Width = 34, Height = 40, 
                Padding = new Thickness(5, 6), Margin = new Thickness(0, 0, 10, 0), Child = lines,
            };
            grid.Children.Add(sheet);
        }
        else
        {
            var tile = TypeTile(type);
            tile.Margin = new Thickness(0, 0, 10, 0);
            tile.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(tile);
        }
        var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        var name = Ui.Text(summary.Title, 14, _ink.Text, current ? FontWeight.SemiBold : FontWeight.Medium);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(name);
        text.Children.Add(Authors(summary));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var id = summary.Id;
        var row = Ui.Press(grid, () => Select(id), current ? null : (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, summary.Title);
        row.Padding = new Thickness(8, 7);
        row.CornerRadius = new CornerRadius(12);
        if (current) row.Background = _ink.Pill;
        return row;
    }

    /// <summary>
    /// Quiénes trabajaron en el canvas, no solo el último: un punto de su color por cada uno (los agentes del más reciente
    /// al más viejo, usted al final), sus modelos (o su nombre, si no se saben) y hace cuánto. El de quien acaba de editar late.
    /// </summary>
    internal static IReadOnlyList<string> AuthorsOf(CanvasSummary summary)
    {
        var all = summary.AuthorList.Count > 0 ? summary.AuthorList : [summary.LastAuthor ?? CanvasJson.User];
        return [.. all.Where(a => a != CanvasJson.User), .. all.Where(a => a == CanvasJson.User)];
    }

    /// <summary>
    /// Cómo se nombra a cada uno en la fila: por los modelos con que trabajó, juntos («Opus 5.5, Fable 5.2»); si no se
    /// saben (cambios de antes, otras apps), por el agente («Claude Code»); la persona, «Usted».
    /// </summary>
    internal static string WhoLabel(CanvasSummary summary, string author) =>
        summary.ModelsOf(author) is { Count: > 0 } models
            ? string.Join(", ", models.Select(CanvasJson.ModelLabel).Distinct())
            : CanvasJson.AuthorLabel(author);

    /// <summary>Lo del tooltip: una línea por agente con sus modelos («Claude Code: Opus 5.5, Fable 5.2») y «Usted».</summary>
    internal static string WhoDetail(CanvasSummary summary, string author) =>
        summary.ModelsOf(author) is { Count: > 0 } ? $"{CanvasJson.AuthorLabel(author)}: {WhoLabel(summary, author)}" : CanvasJson.AuthorLabel(author);

    Control Authors(CanvasSummary summary)
    {
        var authors = AuthorsOf(summary);
        // Los nombres se recortan con «…» si no caben; hace cuánto va justo después y siempre se ve.
        var meta = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*") };
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        var live = summary.LastAuthor is { } last && last != CanvasJson.User && DateTimeOffset.Now - summary.Updated < TimeSpan.FromSeconds(30);
        foreach (var author in authors)
        {
            var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = AuthorColor(author), VerticalAlignment = VerticalAlignment.Center };
            if (live && author == summary.LastAuthor) Pulse(dot, AuthorColor(author));
            dots.Children.Add(dot);
        }
        meta.Children.Add(dots);
        var names = Ui.Text(string.Join(", ", authors.Select(a => WhoLabel(summary, a))), 12, _ink.Tertiary);
        names.TextTrimming = TextTrimming.CharacterEllipsis;
        names.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(names, 1);
        meta.Children.Add(names);
        var when = Ui.Text(" · " + Format.Ago(summary.Updated), 12, _ink.Tertiary);
        when.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(when, 2);
        meta.Children.Add(when);
        void Fit()
        {
            when.Measure(Size.Infinity);
            names.MaxWidth = Math.Max(0, meta.Bounds.Width - dots.Bounds.Width - dots.Margin.Right - when.DesiredSize.Width);
        }
        meta.SizeChanged += (_, _) => Fit();
        _agoLabels.Add((when, summary.Updated, Fit));
        ToolTip.SetTip(meta, L.T("Trabajaron en él:") + "\n" + string.Join("\n", authors.Select(a => WhoDetail(summary, a))));
        return meta;
    }

    /// <summary>Vuelve a escribir los «hace cuánto» de la lista (y reacomoda los nombres si la hora cambió de largo).</summary>
    void RefreshAgo()
    {
        foreach (var (label, updated, fit) in _agoLabels)
        {
            var text = " · " + Format.Ago(updated);
            if (label.Text == text) continue;
            label.Text = text;
            fit();
        }
    }

    // ── Exportar, vista previa, configuración ───────────────────────────────────────────

    void CopyConfig()
    {
        _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(CanvasMcp.ConfigSnippet());
        Toast(L.T("Configuración MCP copiada"), Icons.Link);
    }

    /// <summary>El canvas (o una sección) como página, en el navegador: el HTML corre ahí, aislado, y los diagramas se dibujan.</summary>
    void Preview(CanvasDoc doc, CanvasSection? section)
    {
        SaveEditing();
        doc = _doc ?? doc;
        if (section is not null) section = doc.Section(section.Id) ?? section;
        try
        {
            var dir = Path.Combine(_store.Root, "vista");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, doc.Id + (section is null ? "" : "-" + section.Id) + ".html");
            File.WriteAllText(file, CanvasExport.Html(section is null ? _store.Expanded(doc) : doc, section?.Id), new UTF8Encoding(false));
            Shell.Open(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast(ex.Message, Icons.Warn); }
    }

    async Task SaveAsAsync(CanvasDoc doc, string format)
    {
        SaveEditing();
        doc = _doc ?? doc;
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var name = string.Concat(doc.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)).Trim();
        var extension = CanvasExport.Extension(format);
        // Con su tipo: sin él, Windows ofrece «Todos los archivos» y el nombre puede quedar sin extensión.
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L.T("Exportar"),
            SuggestedFileName = (name.Length > 0 ? name : "Canvas") + extension,
            DefaultExtension = extension.TrimStart('.'),
            FileTypeChoices = [FileType(format)],
            ShowOverwritePrompt = true,
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) path += extension;
        // El PDF tarda unos segundos (lo imprime el navegador): se hace aparte y se avisa al empezar.
        if (format == "pdf") Toast(L.T("Creando el PDF…"), Icons.Pdf);
        var copy = doc.Clone();
        try
        {
            await Task.Run(() => CanvasExport.Save(format, _store.Expanded(copy), path));
            Toast(L.T("Exportado"), Icons.Check);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CanvasException) { Toast(ex.Message, Icons.Warn); }
    }

    /// <summary>El tipo de archivo de cada formato, para el diálogo de guardar (Windows, macOS y Linux).</summary>
    static FilePickerFileType FileType(string format) => format switch
    {
        "pdf" => new("PDF") { Patterns = ["*.pdf"], MimeTypes = ["application/pdf"], AppleUniformTypeIdentifiers = ["com.adobe.pdf"] },
        "docx" => new(L.T("Documento de Word")) { Patterns = ["*.docx"], MimeTypes = ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"], AppleUniformTypeIdentifiers = ["org.openxmlformats.wordprocessingml.document"] },
        "html" => new(L.T("Página HTML")) { Patterns = ["*.html", "*.htm"], MimeTypes = ["text/html"], AppleUniformTypeIdentifiers = ["public.html"] },
        "json" => new("JSON") { Patterns = ["*.json"], MimeTypes = ["application/json"], AppleUniformTypeIdentifiers = ["public.json"] },
        _ => new("Markdown") { Patterns = ["*.md"], MimeTypes = ["text/markdown"], AppleUniformTypeIdentifiers = ["net.daringfireball.markdown"] },
    };

    // ── Avisos ──────────────────────────────────────────────────────────────────────────

    /// <summary>Un aviso abajo, un momento. Con action lleva un botón (Deshacer) y dura más, para alcanzar a tocarlo.</summary>
    void Toast(string text, string icon, (string Label, Action Run)? action = null)
    {
        // La acción también esconde el aviso.
        _toast.Child = Ui.ToastBody(_ink, text, icon, action is { } act ? (act.Label, () =>
        {
            _toastTimer.Stop();
            ShowOverlay(_toast, false);
            act.Run();
        }) : null);
        // «Detener» lleva su cuadrado relleno, como en el botón.
        if (icon == Icons.Stop && _toast.Child.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().FirstOrDefault() is { } stop)
        {
            stop.Fill = stop.Stroke;
            stop.Stroke = null;
        }
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.VerticalAlignment = VerticalAlignment.Bottom;
        _toast.Margin = new Thickness(0, 0, 0, _history ? 74 : 22);
        ShowOverlay(_toast, true);
        // Con «Deshacer» se tiene que poder tocar (ShowOverlay lo deja sin recibir el mouse, como un aviso sin acción).
        _toast.IsHitTestVisible = action is not null;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(action is null ? 1.8 : 7);
        _toastTimer.Start();
    }

    /// <summary>Si hay una imagen ampliada a la vista.</summary>
    public bool ZoomOpen => _zoom.Child is not null;

    /// <summary>Abre la imagen en el visor, sobre todo el panel. Si ya hay una abierta, no hace nada.</summary>
    void OpenZoom(Avalonia.Media.Imaging.Bitmap bitmap, string? file)
    {
        if (ZoomOpen) return;
        var view = new ImageZoomView(_ink, bitmap, file);
        view.Closed += CloseZoom;
        _zoom.Child = view;
        _zoom.IsVisible = true;
        // Las páginas vivas (WebView2) se dibujan encima de todo: con el visor en la lista, se esconden.
        _overlaysOn.Add(_zoom);
        // Después del acomodo, cuando el visor ya tiene su tamaño.
        Dispatcher.UIThread.Post(RefitPages, DispatcherPriority.Background);
        Dispatcher.UIThread.Post(() => view.Focus());
    }

    void CloseZoom()
    {
        if (!ZoomOpen) return;
        _zoom.Child = null;
        _zoom.IsVisible = false;
        _overlaysOn.Remove(_zoom);
        RefitPages();
    }

    /// <summary>Muestra u oculta una pieza flotante subiendo o bajando un poco, con transición.</summary>
    void ShowOverlay(Border overlay, bool on)
    {
        overlay.Transitions ??=
        [
            new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(220) },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(320), Easing = new Avalonia.Animation.Easings.CubicEaseOut() },
        ];
        if (overlay == _timeline)
        {
            overlay.HorizontalAlignment = HorizontalAlignment.Center;
            overlay.VerticalAlignment = VerticalAlignment.Bottom;
            overlay.Margin = new Thickness(0, 0, 0, 16);
        }
        overlay.HorizontalAlignment = HorizontalAlignment.Center;
        overlay.Opacity = on ? 1 : 0;
        overlay.IsHitTestVisible = on && overlay != _toast;
        var away = overlay.VerticalAlignment == VerticalAlignment.Top ? "translateY(-12px)" : "translateY(16px)";
        overlay.RenderTransform = TransformOperations.Parse(on ? "translateY(0px)" : away);
        _overlaysOn.Remove(overlay);
        if (on) _overlaysOn.Add(overlay);
        RefitPages();
    }
}
