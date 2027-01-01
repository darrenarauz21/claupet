namespace Claupet;

using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

/// <summary>
/// La ventana de Claupet Console: bordes redondeados, la barra de arriba propia (con el ícono de Claupet), el riel
/// con Chat, Terminal, Editor y Ajustes y, al lado, la lista de chats, la de sesiones, la de archivos o las secciones de
/// los ajustes. Lo del chat y los ajustes lo manda la bandeja (aquí no se guardan ajustes); la Terminal y el editor
/// trabajan solos (con Claude Code y con los archivos).
/// </summary>
sealed partial class ConsoleWindow : Window
{
    enum Mode { Chat, Terminal, Editor, Canvas, Projects, Specialists, Settings, Extension }

    /// <summary>
    /// La letra y el tamaño elegidos (Ajustes › Apariencia). Primero que todo: la letra tiene que estar puesta antes de
    /// armar el resto de la ventana.
    /// </summary>
    readonly ConsoleText _text = LoadText();

    static ConsoleText LoadText()
    {
        var text = ConsoleText.Load();
        Ink.ChosenFont = text.Font;
        return text;
    }

    /// <summary>Los ajustes de Canvas (Ajustes › Canvas): de la Console, como la letra.</summary>
    readonly CanvasOptions _canvasOptions = CanvasOptions.Load();

    readonly ConsoleClient _client = new();
    readonly Grid _root = new() { RowDefinitions = new RowDefinitions("48,*") };
    /// <summary>El tamaño del texto: agranda toda la ventana (ConsoleText.Scale).</summary>
    readonly LayoutTransformControl _zoom = new();
    /// <summary>Las secciones como llegan de la bandeja; _pages les suma la letra y el tamaño (ConsoleText.With).</summary>
    IReadOnlyList<SettingsPage> _trayPages = [];
    /// <summary>El campo «Buscar en Ajustes» de arriba de la lista: Ctrl+K abre la búsqueda encima de él.</summary>
    Control? _searchField;
    /// <summary>El riel, la columna de la izquierda, la vista y, si el editor lleva sus archivos a la derecha, la de la derecha.</summary>
    readonly Grid _body = new() { ColumnDefinitions = new ColumnDefinitions("60,210,*,0"), Margin = new Thickness(0, 0, 10, 10) };
    readonly Border _header = new();
    readonly Border _rail = new();
    readonly Border _asideTop = new();
    readonly Grid _aside = new() { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(4, 6, 10, 0) };
    readonly StackPanel _sections = new() { Spacing = 2 };
    readonly StackPanel _chatList = new() { Spacing = 2 };
    readonly ScrollViewer _asideScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    /// <summary>
    /// Lo que llega de la bandeja (el estado, la lista de chats) rehace la columna: con el botón apretado en ella espera
    /// a que se suelte (ver PressGuard). Y si lo que se ve no cambió, no se rehace: el puntero parpadeaba.
    /// </summary>
    PressGuard? _stateGuard, _chatsGuard;
    (Ink Ink, string Text)? _sectionsShown, _chatsShown;
    readonly SettingsView _view = new() { MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Left };
    /// <summary>La búsqueda: Ctrl+K en Ajustes y Ctrl+Shift+K en toda la Console (ConsoleWindow.Search.cs).</summary>
    readonly SearchPalette _search = new();
    readonly ScrollViewer _scroll = new();
    readonly ChatPane _chat = new();
    readonly EditorPane _editor = new();
    readonly TerminalPane _terminal = new();
    /// <summary>Claupet Canvas: dibuja el Markdown de sus secciones con el de la Terminal.</summary>
    readonly CanvasPane _canvas;
    /// <summary>Los avisos de un canvas listo (un agente lo creó o pidió mostrarlo): abajo a la derecha, sobre cualquier vista.</summary>
    readonly CanvasNotices _canvasNotices;
    readonly StackPanel _canvasList = new() { Spacing = 2 };
    /// <summary>Claupet Proyectos: los planes de las carpetas vinculadas, con sus vistas.</summary>
    readonly ProjectsPane _projects;
    /// <summary>Especialistas (experimental): agentes con su rol, sus instrucciones y sus herramientas.</summary>
    readonly SpecialistsPane _specialists = new();
    /// <summary>La lista de planes, a la izquierda (se oculta con el botón de su barra).</summary>
    bool _projectsList = true;
    /// <summary>La lista de canvas, a la izquierda (se oculta con el botón de la barra de Canvas).</summary>
    bool _canvasFiles = true;
    /// <summary>Cómo estaba la lista de canvas antes de abrir la mesa de diseño.</summary>
    bool _canvasFilesBeforeMesa = true;
    /// <summary>El borde de la lista de la Terminal o de los archivos del editor, que se arrastra para ensancharla (cada uno recuerda la medida).</summary>
    readonly Border _grip = new()
    {
        Width = 9,
        Margin = new Thickness(0, 0, 1, 0),
        HorizontalAlignment = HorizontalAlignment.Right,
        Background = Brushes.Transparent,
        Cursor = new Cursor(StandardCursorType.SizeWestEast),
        ZIndex = 1,
        Child = new Border { Width = 2, CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0 },
    };
    /// <summary>El panel de archivos del editor, a la izquierda (Ctrl+B o el botón de la cabecera del editor; se recuerda).</summary>
    bool _editorFiles;
    /// <summary>Ya se preguntó por los cambios sin guardar: ahora sí se cierra.</summary>
    bool _closing;
    readonly Border _main = new() { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), ClipToBounds = true };
    /// <summary>El fondo animado del tema propio, si trae: debajo de _main, que entonces queda transparente.</summary>
    readonly SceneLayer _scene = new();
    readonly Border _sceneBox = new() { CornerRadius = new CornerRadius(14), ClipToBounds = true, IsHitTestVisible = false };
    readonly TextBlock _heading = new() { FontFamily = Ink.Display, FontSize = 19, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    Ink _ink;
    Mode _mode;
    IReadOnlyList<SettingsPage> _pages = [];
    IReadOnlyList<ChatSummary> _chats = [];
    string _section;
    /// <summary>La sección de la página que se muestra, si es una de adentro (el detalle de una extensión).</summary>
    string? _sectionParent;
    /// <summary>La conversación que se muestra: los mensajes de otra que lleguen tarde se ignoran.</summary>
    string _chatId = ConsoleLink.QuickChat;
    bool _connected;
    /// <summary>
    /// La bandeja ya es una versión nueva (se actualizó): esta Console se cierra y se vuelve a abrir con el ejecutable nuevo.
    /// _restartAsked: ya se intentó (una vez por proceso); _reopen: al cerrarse, se abre la nueva; _shut: ya se cerró.
    /// </summary>
    bool _restartAsked, _reopen, _shut;
    /// <summary>La sesión que pidió la isla al abrir la Console; null si no pidió ninguna.</summary>
    readonly SessionTarget? _openSession;

    public ConsoleWindow(string? section)
    {
        // Con archivos se abre en el editor; sin sección, en el chat; con una, en esa sección de Ajustes.
        // Con una sesión (la pide la isla), en la Terminal, con esa sesión.
        _openSession = SessionTarget.Parse(section);
        if (_openSession is not null) section = null;
        _mode = ConsoleApp.Files.Count > 0 ? Mode.Editor : _openSession is not null ? Mode.Terminal : section is null ? Mode.Chat : Mode.Settings;
        // Ajustes › Consumo es de la Console, no una sección de la bandeja («Ver detalle» en Uso).
        _usageSettings = section == ConsoleLink.Usage;
        _section = section is null || _usageSettings ? "general" : SettingsPages.Section(section);
        Title = "Claupet Console";
        Icon = Ui.LogoIcon();
        Width = 1080;
        Height = 720;
        MinWidth = 760;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // La barra de Windows se cambia por la propia; los bordes y las esquinas redondeadas siguen siendo los del sistema.
        ExtendClientAreaToDecorationsHint = true;
        WindowDrawnDecorations.SetTitleBarDecorations(this, TitleBarDecorations.None);
        ExtendClientAreaTitleBarHeightHint = -1;
        _ink = Ink.For(IsDark());

        _scroll.Content = new Border { Child = _view, Padding = new Thickness(32, 28, 32, 32) };
        // La columna ocupa lo que haya, hasta 700 (las tarjetas no se encogen a lo que dicen sus filas).
        _scroll.SizeChanged += (_, e) => _view.Width = Math.Clamp(e.NewSize.Width - 64, 0, 700);
        _view.Action += (key, value) =>
        {
            // La letra, el tamaño y los de Canvas son de la Console: no van a la bandeja.
            if (key is ConsoleText.FontKey or ConsoleText.ScaleKey) TextOptions(key);
            else if (key == CanvasOptions.BoardsKey) ToggleBoards();
            else _client.Send(new ConsoleMessage { Type = ConsoleLink.Action, Key = key, Value = value });
        };
        _view.Navigate += Select;
        // El ✦ de Canvas le pide el cambio a un agente de la Terminal; si no había ninguno, se ve la Terminal para enviarlo.
        // El chat de la mesa de diseño habla con las sesiones de la Terminal sin salir de Canvas.
        var sessions = new CanvasSessions(_terminal.CanvasSessions, _terminal.OpenCanvasSession, agent =>
        {
            _terminal.Reveal(agent);
            SetMode(Mode.Terminal);
        });
        _terminal.TabsChanged += sessions.Notify;
        _terminal.SessionsChanged += SendSessions;
        _terminal.TabsChanged += ReadPhoneStart;
        _terminal.TalkChanged += (key, talk) =>
        {
            if (_phone && _connected) _client.Send(new ConsoleMessage { Type = ConsoleLink.PhoneTalk, Key = key, Talk = talk });
        };
        _canvas = new CanvasPane((text, folder) => _terminal.MarkdownPage(text, folder), askAgent: (text, folder) =>
        {
            var sent = _terminal.AskAgent(text, folder);
            if (!sent) SetMode(Mode.Terminal);
            return sent;
        }, sessions: sessions) { BoardsEnabled = _canvasOptions.Boards };
        // «Encender» en el aviso de una pizarra o una mesa apagada: queda guardado, como en Ajustes › Canvas.
        _canvas.BoardsTurnedOn += () => SetBoards(true);
        _browser = CreateBrowser();
        // Las capturas de pizarra que piden los agentes (board_screenshot).
        _canvas.ServeShots();
        // El micrófono y la voz de la pizarra son de la bandeja; sin ella, la página usa la voz del sistema.
        _canvas.ToTray = message =>
        {
            if (!_client.IsConnected) return false;
            _client.Send(message);
            return true;
        };
        _projects = new ProjectsPane(_terminal.ProjectFolders, _terminal.WorkingIn,
            ask: (text, folder) => { if (!_terminal.AskInFolder(text, folder)) SetMode(Mode.Terminal); },
            work: (text, folder, task) => { _terminal.WorkOn(text, folder, task); SetMode(Mode.Terminal); });
        // Un canvas y su plan se llevan el uno al otro.
        _canvas.FindPlans = _projects.FindPlansAsync;
        // Un proyecto desvinculado deja de verse en las dos listas.
        _canvas.Hidden = _projects.Index;
        _sheets = CreateSheets();
        _canvas.PlanOpened += path =>
        {
            _ = _projects.ShowPlanAsync(path);
            SetMode(Mode.Projects);
        };
        _projects.CanvasOpened += id =>
        {
            _canvas.Show(id);
            SetMode(Mode.Canvas);
        };
        // Un especialista se abre como una pestaña de la Terminal.
        _specialists.Launch += specialist =>
        {
            _terminal.OpenSpecialist(specialist);
            SetMode(Mode.Terminal);
        };
        _specialists.ExtensionsRequested += () =>
        {
            SetMode(Mode.Settings);
            Select(ExtensionsPanel.PageId);
        };
        _projects.ListToggled += () =>
        {
            _projectsList = !_projectsList;
            Render(rebuild: true);
        };
        _canvas.ListToggled += () =>
        {
            _canvasFiles = !_canvasFiles;
            Render(rebuild: true);
        };
        _canvas.ListChanged += () => { if (_mode == Mode.Canvas) RenderCanvasList(); };
        // La mesa de diseño usa todo el ancho: la lista de canvas se esconde mientras se ve y vuelve como estaba.
        _canvas.MesaChanged += on =>
        {
            if (on) (_canvasFilesBeforeMesa, _canvasFiles) = (_canvasFiles, false);
            else _canvasFiles = _canvasFilesBeforeMesa;
            if (_mode == Mode.Canvas) Render(rebuild: true);
        };
        // Un agente creó o pidió mostrar un canvas: se avisa (cuando su sesión termina el turno), sin cambiar de vista.
        _canvasNotices = new CanvasNotices(_ink, _terminal.CanvasSessionOf, () => _mode == Mode.Canvas ? _canvas.CurrentId : null, id =>
        {
            _canvas.Show(id);
            SetMode(Mode.Canvas);
        });
        _canvas.Offered += _canvasNotices.Offer;
        // Sobre la barra para pedir de Canvas, los avisos suben encima de ella en vez de taparla.
        _canvasNotices.Dodge(_canvas, _root, () => _mode == Mode.Canvas);
        // Un trabajo de Avance falló sin que su sesión lo mirara: el aviso va en la misma pila y lleva a su Avance.
        _terminal.ProgressFailed += failure => _canvasNotices.OfferProgress(failure.Key, failure.Title, failure.Detail, failure.Session, () =>
        {
            SetMode(Mode.Terminal);
            failure.Open();
        }, failure.Closed);
        _terminal.WatchProgressBoard();
        _chat.Request += OnChatRequest;
        _chat.FileLinkOpened += OpenChatFile;
        _editorFiles = _editor.Files.Visible;
        // Los proyectos que ofrece el panel: los de la Terminal.
        _editor.Files.Projects = () => TerminalProjects.Load().Folders;
        _editor.FilesToggled += () =>
        {
            _editor.Files.Visible = _editorFiles = !_editorFiles;
            Render(rebuild: true);
        };
        _editor.FilesShown += search =>
        {
            if (!_editorFiles)
            {
                _editor.Files.Visible = _editorFiles = true;
                Render(rebuild: true);
            }
            if (search) _editor.Files.ShowSearch(text: _editor.SelectedWord());
            else _editor.Files.ShowFiles();
        };
        _editor.Files.HeaderChanged += () => { if (_mode == Mode.Editor && _editorFiles) _asideTop.Child = _editor.Files.Header(); };
        _editor.Files.PlaceChanged += () => { if (_mode == Mode.Editor) Render(rebuild: true); };
        _editor.MarkdownView = (text, folder) => _terminal.MarkdownView(text, folder);
        // La Terminal del editor es esta misma Terminal (EditorPane.Dock.cs): se la lleva y se la devuelve.
        _editor.TerminalTabs = _terminal.DockTabs;
        _editor.TerminalChanged += () =>
        {
            PlaceTerminal();
            if (_editor.TerminalShown) _terminal.FocusInput();
            else _editor.FocusText();
        };
        _editor.TerminalOpened += () => SetMode(Mode.Terminal);
        _terminal.TabsChanged += () => { if (_mode == Mode.Terminal) _asideTop.Child = _terminal.Header(); };
        _terminal.ListChanged += () => { if (_mode == Mode.Terminal) Render(rebuild: true); };
        // Ctrl+Shift+K busca en toda la Console, desde cualquier sección; Ctrl+K, en Ajustes (en Canvas y en Proyectos, en
        // los suyos). Antes que nadie: el editor y la terminal no se lo quedan.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.B && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
            {
                ToggleBrowser();
                e.Handled = true;
                return;
            }
            if (e.Key != Key.K) return;
            if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)) OpenGlobalSearch();
            else if (e.KeyModifiers == KeyModifiers.Control && _mode == Mode.Settings) OpenSettingsSearch();
            else return;
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // Los atajos del editor (Ctrl+N, O, S, W) mientras se ve.
        KeyDown += (_, e) =>
        {
            // Las del Navegador, con el foco en su panel (en la barra o las pestañas; en la página, las teclas son de ella).
            if (BrowserTakesKeys) _browser.HandleKey(e);
            else if (_mode == Mode.Editor) _editor.HandleKey(e);
            else if (_mode == Mode.Canvas) _canvas.HandleKey(e);
            else if (_mode == Mode.Projects) _projects.HandleKey(e);
            else if (_mode == Mode.Specialists) _specialists.HandleKey(e);
        };
        Closing += (_, e) =>
        {
            _specialists.Flush();
            var leaving = _leaving;
            _leaving = false;
            if (_closing || e.CloseReason == WindowCloseReason.OSShutdown) return;
            if (!leaving && !_reopen && ToBackground(e)) return;
            if (_terminal.WorkingCount == 0 && !_editor.HasUnsaved) return;
            e.Cancel = true;
            _ = ConfirmExitAsync();
        };
        _client.ConnectedChanged += connected =>
        {
            _connected = connected;
            _phoneSent = null; // la bandeja que vuelva no sabe qué hay abierto
            _terminal.Watch([]); // y dirá qué miran los teléfonos
            _sheets.Stop();
            // La bandeja manda la lista de chats y la conversación al pedirla.
            if (connected) _client.Send(new ConsoleMessage { Type = ConsoleLink.ChatOpen, Key = _chatId });
            else
            {
                _terminal.VoiceLost(); // la bandeja escuchaba: ya no va a contestar
                _terminal.ExtensionsLost();
                _canvas.VoiceLost();
                Render(rebuild: true);
            }
        };
        _client.Received += OnMessage;
        // Los títulos cortos del historial los escribe el asistente de la bandeja (sin ella, se ve el pedido recortado).
        _terminal.AskTitle = (id, prompt) =>
        {
            if (!_connected) return false;
            _client.Send(new ConsoleMessage { Type = ConsoleLink.SessionTitle, Key = id, Value = prompt });
            return true;
        };
        // Los comandos de las extensiones los atiende la bandeja, que es quien las tiene abiertas.
        _terminal.AskExtension = (id, text) =>
        {
            if (!_connected) return false;
            _client.Send(new ConsoleMessage { Type = ConsoleLink.ExtensionCommand, Key = id, Value = text });
            return true;
        };
        // El micrófono de la caja de la Terminal es el de la bandeja (como el del Chat): sin ella, no hay a quién pedírselo.
        _terminal.AskVoice = (type, key) =>
        {
            if (!_connected) return false;
            _client.Send(new ConsoleMessage { Type = type, Key = key });
            return true;
        };
        // El esqueleto se arma una vez; al cambiar el tema o el idioma se rehacen la barra y el contenido.
        _root.Children.Add(_header);
        Grid.SetRow(_body, 1);
        _rail.Background = Brushes.Transparent;
        _rail.PointerPressed += (_, _) => CloseBox(); // sus botones se quedan con su clic: esto es el espacio vacío
        _body.Children.Add(_rail);
        _aside.Children.Add(_asideTop);
        Grid.SetRow(_asideScroll, 1);
        _aside.Children.Add(_asideScroll);
        Grid.SetColumn(_aside, 1);
        _body.Children.Add(_aside);
        Grid.SetColumn(_grip, 1);
        _body.Children.Add(_grip);
        Grip();
        _sceneBox.Child = _scene;
        LayoutWork();
        _root.Children.Add(_body);
        // Los avisos de canvas, sobre las vistas; la búsqueda, encima de todo, también de la barra de arriba.
        Grid.SetRowSpan(_canvasNotices, 2);
        _root.Children.Add(_canvasNotices);
        Grid.SetRowSpan(_search, 2);
        _root.Children.Add(_search);
        _zoom.Child = _root;
        _zoom.LayoutTransform = new ScaleTransform(_text.Scale, _text.Scale);
        Content = _zoom;
        Render(rebuild: true);
        _editor.RestoreSession();
        foreach (var file in ConsoleApp.Files) _editor.Open(file);
        _terminal.RestoreOpen();
        if (_openSession is { } asked) _terminal.OpenSession(asked);
        _canvas.CheckOpenRequest();
        _client.Start();
        // Canvas no se dibuja al abrir (eso trababa la apertura): un rato después, con la ventana quieta, queda listo.
        Avalonia.Threading.DispatcherTimer.RunOnce(
            () => Avalonia.Threading.Dispatcher.UIThread.Post(_canvas.Preload, Avalonia.Threading.DispatcherPriority.ApplicationIdle),
            TimeSpan.FromSeconds(3));

        PropertyChanged += (_, e) =>
        {
            // Maximizada, Windows deja una parte fuera de la pantalla: se compensa para que no se corte.
            if (e.Property == WindowStateProperty) _zoom.Margin = WindowState == WindowState.Maximized ? OffScreenMargin : default;
            // El fondo animado no se mueve si no se ve ni mientras la ventana no tiene el foco (vuelve al activarla).
            if (e.Property == WindowStateProperty || e.Property == IsVisibleProperty || e.Property == IsActiveProperty)
                _scene.Paused = WindowState == WindowState.Minimized || !IsVisible || !IsActive;
        };
        ActualThemeVariantChanged += (_, _) =>
        {
            _ink = Ink.For(IsDark());
            Render(rebuild: true);
        };
        Closed += (_, _) =>
        {
            _terminal.CloseAll();
            _sheets.Dispose();
            _browser.Shutdown();
            _canvas.Close();
            CanvasLive.Shutdown();
            _client.Dispose();
            _shut = true;
            // Se cerró para actualizarse: la nueva espera a que este proceso termine (--restart) y abre donde estaba.
            if (_reopen) ConsoleApp.Reopen(_mode == Mode.Settings ? _sectionParent ?? _section : null, _background);
        };
    }

    /// <summary>
    /// La bandeja ya es la versión nueva y esta Console sigue con el código de antes: antes había que cerrarla a mano para
    /// ver todos los cambios. Se cierra como si la cerrara la persona (si algo trabaja o falta guardar, pregunta primero) y
    /// se vuelve a abrir con el ejecutable nuevo. Una sola vez por proceso, y nunca en la que ya se reabrió (sin bucles).
    /// </summary>
    void RestartForUpdate()
    {
        if (_restartAsked || ConsoleApp.Restarted) return;
        _restartAsked = true;
        RestartWhenFree();
    }

    /// <summary>En segundo plano no hay a quién preguntarle: se espera a que nada trabaje ni falte guardar.</summary>
    void RestartWhenFree()
    {
        if (_shut) return;
        if (_background && (_terminal.WorkingCount > 0 || _editor.HasUnsaved))
        {
            Avalonia.Threading.DispatcherTimer.RunOnce(RestartWhenFree, TimeSpan.FromSeconds(10));
            return;
        }
        _reopen = true;
        Close();
    }

    /// <summary>
    /// Antes de cerrar: lo que está trabajando en la Terminal (se detendría sin aviso) y lo que falta guardar en el editor.
    /// </summary>
    async Task ConfirmExitAsync()
    {
        if (_terminal.WorkingCount is var working and > 0)
        {
            SetMode(Mode.Terminal);
            var (title, text) = working == 1
                ? (L.T("Una pestaña sigue trabajando"), L.T("Si cierra Claupet Console, se detiene y lo que estaba haciendo queda a medias."))
                : (L.T("{0} pestañas siguen trabajando", working), L.T("Si cierra Claupet Console, se detienen y lo que estaban haciendo queda a medias."));
            if (!await ConfirmCard.Ask(_terminal, _ink, title, text, L.T("Detener y salir"), L.T("Seguir trabajando")))
            {
                // Si era el reinicio por la versión nueva, queda para cuando se cierre a mano (sin reabrirse sola).
                _reopen = false;
                return;
            }
        }
        void Exit()
        {
            _closing = true;
            Close();
        }
        if (!_editor.HasUnsaved)
        {
            Exit();
            return;
        }
        SetMode(Mode.Editor);
        _editor.AskBeforeExit(Exit);
    }

    bool IsDark() => (Application.Current?.ActualThemeVariant ?? ThemeVariant.Light) == ThemeVariant.Dark;

    /// <summary>Abre esos archivos en el editor (Claupet.exe --console archivo…, con la Console ya abierta).</summary>
    public void OpenFiles(IReadOnlyList<string> files)
    {
        if (files.Count == 0) return;
        SetMode(Mode.Editor);
        foreach (var file in files) _editor.Open(file);
    }

    /// <summary>Un archivo que nombró el chat: el de texto, en el editor; otro, en su carpeta (ahí no se ejecuta nada por un clic).</summary>
    void OpenChatFile(string path)
    {
        if (TextFiles.LooksBinary(path)) Shell.Open(Path.GetDirectoryName(path) ?? path);
        else OpenFiles([path]);
    }

    void OnMessage(ConsoleMessage message)
    {
        switch (message.Type)
        {
            case ConsoleLink.Quit:
                LeaveBackground();
                break;
            case ConsoleLink.PhoneClose when message.Key is { Length: > 0 } key:
                CloseFromPhone(key);
                break;
            case ConsoleLink.PhoneWatched:
                _terminal.Watch(message.Watched ?? []);
                ReadPhoneStart();
                break;
            case ConsoleLink.PhoneOrdered when message.Order is { } order:
                _ = FromPhoneAsync(order);
                break;
            case ConsoleLink.PhonesLeft:
                _terminal.PhonesLeft(message.Watched ?? []);
                break;
            case ConsoleLink.PhoneSheetsWatched when message.Key is PhoneSheet.Plan or PhoneSheet.Canvas:
                _sheets.Watch(message.Key, message.Watched ?? []);
                break;
            case ConsoleLink.State:
                if (ConsoleLink.Outdated(message.AppVersion, message.AppPath, ConsoleLink.AppVersion, ConsoleApp.ExePath))
                {
                    RestartForUpdate();
                    if (_shut) return;
                }
                SetPhone(message.Phone);
                var rebuild = false;
                if (message.Language is { } language && language != L.Language)
                {
                    L.Use(language);
                    rebuild = true;
                }
                if (message.ThemeMode is { } mode && Application.Current is { } app && Themes.Variant(mode) is var variant && app.RequestedThemeVariant != variant)
                    app.RequestedThemeVariant = variant; // si cambia lo que se ve, ActualThemeVariantChanged repinta todo
                if (message.Palette is { } palette && (palette != Claupet.Theme.SelectedPalette || message.CustomTheme != Claupet.Theme.SelectedCustom))
                {
                    Claupet.Theme.SelectedPalette = palette;
                    Claupet.Theme.SelectedCustom = message.CustomTheme;
                    _ink = Ink.For(IsDark());
                    rebuild = true;
                }
                rebuild |= _pages.Count == 0;
                _trayPages = message.Pages ?? [];
                _terminal.ExtensionCommands = message.Commands ?? [];
                _pages = Pages();
                TakeScreens(message);
                ShowUpdate(message.Update, rebuild);
                if (rebuild) Render(rebuild: true);
                else (_stateGuard ??= new PressGuard(_aside, () => Render(false))).Run();
                break;
            case ConsoleLink.Options:
                var anchor = (_mode == Mode.Chat ? _chat.AnchorFor(message.Key) : _view.AnchorFor(message.Key)) ?? _main;
                Ui.ShowOptions(message, anchor, _ink, value => _client.Send(new ConsoleMessage { Type = ConsoleLink.Pick, Token = message.Token, Value = value }));
                break;
            case ConsoleLink.Show:
                if (SessionTarget.Parse(message.Key) is { } target)
                {
                    SetMode(Mode.Terminal);
                    _terminal.OpenSession(target);
                }
                else if (message.Key == ConsoleLink.Usage)
                {
                    _mode = Mode.Settings;
                    _terminalSettings = false;
                    _usageSettings = true;
                    Render(rebuild: true);
                }
                else if (message.Key is { Length: > 0 } asked && SettingsPages.Section(asked) is var section && _pages.Any(p => p.Id == section))
                {
                    _terminalSettings = _usageSettings = false;
                    var moved = section != _section;
                    _mode = Mode.Settings;
                    _section = section;
                    Render(rebuild: true);
                    if (moved) _scroll.Offset = default;
                }
                else if (message.Key == "editor" && _mode != Mode.Editor) SetMode(Mode.Editor);
                else if (message.Key is null or ConsoleLink.Chat && _mode != Mode.Chat)
                {
                    _mode = Mode.Chat;
                    Render(rebuild: true);
                }
                BringToFront();
                break;
            case ConsoleLink.Chats:
                _chats = message.Chats ?? [];
                // La que se mostraba ya no está (se borró): queda la primera de la lista (la rápida, si sigue ahí).
                // Si no queda ninguna, la rápida igual se puede usar (al escribir en ella vuelve a la lista).
                if (_chats.All(c => c.Id != _chatId))
                {
                    var next = _chats.FirstOrDefault()?.Id ?? ConsoleLink.QuickChat;
                    if (next != _chatId) _client.Send(new ConsoleMessage { Type = ConsoleLink.ChatOpen, Key = next });
                    _chatId = next;
                }
                if (_mode == Mode.Chat) (_chatsGuard ??= new PressGuard(_aside, () => { if (_mode == Mode.Chat) RenderChatList(); })).Run();
                break;
            case ConsoleLink.Chat when message.Chat is { } chat && chat.Id == _chatId:
                _chat.Show(chat);
                break;
            // El micrófono de una pestaña de la Terminal: lo oído vuelve a esa pestaña, no al chat.
            case ConsoleLink.ChatVoice when ConsoleLink.IsTerminalVoice(message.Key):
                _terminal.Voice(message);
                break;
            // El de la barra de la pizarra: a la pizarra.
            case ConsoleLink.ChatVoice when message.Key == ConsoleLink.BoardVoice:
                _canvas.Voice(message);
                break;
            case ConsoleLink.ChatVoice:
                _chat.Voice(message);
                break;
            case ConsoleLink.Said when message.Key is { Length: > 0 } said:
                _canvas.Said(said);
                break;
            case ConsoleLink.SessionTitle when message.Key is { Length: > 0 } session:
                _terminal.TitleArrived(session, message.Value);
                break;
            case ConsoleLink.ExtensionCommand when message.Key is { Length: > 0 } asked:
                _terminal.ExtensionAnswered(asked, message.Value ?? "");
                break;
            case ConsoleLink.Screen when message.Key is { Length: > 0 } screen && message.Value is { Length: > 0 } reply:
                _screenPane?.Answered(screen, reply);
                break;
            case ConsoleLink.ScreenReopen when message.Key is { Length: > 0 } reopened:
                _screenPane?.Reopened(reopened);
                break;
        }
    }

    void OnChatRequest(ConsoleMessage message)
    {
        // Al borrar se vuelve a la rápida; la bandeja hace lo mismo y manda esa.
        if (message.Type == ConsoleLink.ChatDelete) _chatId = ConsoleLink.QuickChat;
        _client.Send(message);
    }

    /// <summary>Trae la ventana al frente (si estaba minimizada, la restaura).</summary>
    public void BringToFront()
    {
        if (_background)
        {
            _background = false;
            Show();
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true; // Windows a veces solo la hace parpadear; esto la sube de verdad
        Topmost = false;
    }

    void Render(bool rebuild)
    {
        Background = _ink.Window;
        if (rebuild)
        {
            Themes.Paint(Resources, _ink);
            // El título de la columna se crea una vez: con otro tema (o otra letra elegida), su letra también cambia.
            _heading.FontFamily = Ink.Display;
            // Ajustes › Terminal y Consumo se guardan armados: se rehacen al volver a verlos, con el tema y la letra de ahora
            // (antes quedaban con los de cuando se abrieron por primera vez).
            if (!_terminalSettings) _terminalPage = null;
            if (!_usageSettings) _usagePage = null;
            _header.Child = Header();
            _rail.Child = Rail();
            _scene.Show(CustomThemes.Selected?.Scene);
            _sceneBox.Background = _ink.Surface;
            _main.Background = _scene.Active ? Brushes.Transparent : _ink.Surface;
            _main.BorderBrush = _ink.Hairline;
            _chat.SetInk(_ink);
            _editor.SetInk(_ink);
            _terminal.SetInk(_ink);
            PaintBrowser();
            _canvas.SetInk(_ink);
            _canvasNotices.SetInk(_ink);
            _projects.SetInk(_ink);
            _specialists.SetInk(_ink);
            var width = _mode switch
            {
                Mode.Chat => 250,
                Mode.Terminal => _terminal.ListWidth,
                Mode.Editor => _editorFiles ? _editor.Files.PanelWidth : 0,
                Mode.Canvas => _canvasFiles ? 260 : 0,
                Mode.Projects => _projectsList ? 264 : 0,
                Mode.Specialists => 272,
                Mode.Extension => 0,
                _ => 210,
            };
            PlaceAside(width, right: _mode == Mode.Editor && _editor.Files.OnRight);
            _grip.IsVisible = _mode == Mode.Terminal && _terminal.ListWidth > TerminalProjects.MinWidth - 1 || _mode == Mode.Editor && _editorFiles;
            ((Border)_grip.Child!).Background = _ink.Accent;
            _asideTop.Child = _mode switch { Mode.Chat => ChatsHeader(), Mode.Terminal => _terminal.Header(), Mode.Editor => _editor.Files.Header(), Mode.Canvas => CanvasHeader(), Mode.Projects => ProjectsHeader(), Mode.Specialists => SpecialistsHeader(), _ => _heading };
            _asideScroll.Content = _mode switch { Mode.Chat => _chatList, Mode.Terminal => _terminal.List, Mode.Editor => _editor.Files.Body, Mode.Canvas => _canvasList, Mode.Projects => _projects.List, Mode.Specialists => _specialists.List, _ => _sections };
        }
        _heading.Text = L.T("Ajustes");
        _heading.Foreground = _ink.Text;
        _heading.Margin = new Thickness(10, 2, 10, 12);
        PlaceBrowser();

        // La Terminal, el editor y Canvas no necesitan a la bandeja. El Navegador va al lado (ConsoleWindow.Browser.cs).
        PlaceTerminal();
        if (_mode == Mode.Terminal)
        {
            if (_main.Child != _terminal) _main.Child = _terminal;
            return;
        }
        if (_mode == Mode.Editor)
        {
            if (_main.Child != _editor) _main.Child = _editor;
            return;
        }
        if (_mode == Mode.Canvas)
        {
            RenderCanvasList();
            if (_main.Child != _canvas) _main.Child = _canvas;
            _canvasNotices.Seen(_canvas.CurrentId);
            return;
        }
        if (_mode == Mode.Projects)
        {
            if (_main.Child != _projects) _main.Child = _projects;
            return;
        }
        if (_mode == Mode.Specialists)
        {
            if (_main.Child != _specialists) _main.Child = _specialists;
            return;
        }
        if (!_connected || _pages.Count == 0)
        {
            _sections.Children.Clear();
            _chatList.Children.Clear();
            _sectionsShown = _chatsShown = null;
            _screenPane?.Reset();
            _main.Child = Waiting();
            return;
        }
        if (_mode == Mode.Chat)
        {
            RenderChatList();
            if (_main.Child != _chat) _main.Child = _chat;
            return;
        }
        if (_mode == Mode.Extension)
        {
            RenderScreen();
            return;
        }
        // Una página de adentro que ya no está (la extensión se desinstaló, la revisión terminó) vuelve a su sección.
        if (_pages.All(p => p.Id != _section)) _section = _sectionParent is { } up && _pages.Any(p => p.Id == up) ? up : _pages[0].Id;
        var shown = _pages.First(p => p.Id == _section);
        _sectionParent = shown.Parent;
        var sectionsKey = (_ink, string.Join("", _pages.Where(p => p.Parent is null).Select(p => p.Id + "" + p.Title)
            .Prepend($"{L.Language}|{_terminalSettings}|{_usageSettings}|{shown.Parent ?? _section}")));
        if (_sectionsShown != sectionsKey) RenderSections(shown, sectionsKey);
        if (_terminalSettings)
        {
            // Se rehace con la ventana (otro tema); lo que llega de la bandeja no la toca (no se pierde dónde se estaba).
            if (rebuild || _terminalPage is null)
                _terminalPage = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _terminal.SettingsPage() };
            if (_main.Child != _terminalPage) _main.Child = _terminalPage;
            return;
        }
        if (_usageSettings)
        {
            if (rebuild || _usagePage is null)
                _usagePage = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = new ConsumptionPane(_ink) };
            if (_main.Child != _usagePage) _main.Child = _usagePage;
            return;
        }
        _view.Show(shown, _ink, rebuild, _pages.FirstOrDefault(p => p.Id == shown.Parent)?.Title);
        if (_main.Child != _scroll) _main.Child = _scroll;
    }

    void RenderSections(SettingsPage shown, (Ink, string) key)
    {
        _sectionsShown = key;
        _sections.Children.Clear();
        _sections.Children.Add(_searchField = SettingsSearchField());
        foreach (var page in _pages.Where(p => p.Parent is null))
        {
            var id = page.Id;
            var current = !_terminalSettings && !_usageSettings && id == (shown.Parent ?? _section);
            var item = Ui.Press(Ui.Text(page.Title, 14.5, current ? _ink.Text : _ink.Secondary), () => Select(id),
                current ? null : (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, name: page.Title);
            item.MinHeight = 38;
            item.Padding = new Thickness(12, 0);
            item.CornerRadius = new CornerRadius(12);
            if (current) item.Background = _ink.Pill;
            _sections.Children.Add(item);
        }
        // Los de la Terminal son de la Console (no pasan por la bandeja), pero su página va aquí, con las demás: antes se
        // abría en el panel de la Terminal y sacaba de Ajustes.
        var terminal = Ui.Press(Ui.Text(L.T("Terminal"), 14.5, _terminalSettings ? _ink.Text : _ink.Secondary), SelectTerminal,
            _terminalSettings ? null : (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, name: L.T("Terminal"));
        terminal.MinHeight = 38;
        terminal.Padding = new Thickness(12, 0);
        terminal.CornerRadius = new CornerRadius(12);
        if (_terminalSettings) terminal.Background = _ink.Pill;
        // Consumo también es de la Console (lee los archivos de los agentes desde aquí).
        var usage = Ui.Press(Ui.Text(L.T("Consumo"), 14.5, _usageSettings ? _ink.Text : _ink.Secondary), SelectUsage,
            _usageSettings ? null : (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, name: L.T("Consumo"));
        usage.MinHeight = 38;
        usage.Padding = new Thickness(12, 0);
        usage.CornerRadius = new CornerRadius(12);
        if (_usageSettings) usage.Background = _ink.Pill;
        // Al final, Consumo y la Terminal (Sistema quedó dentro de General).
        _sections.Children.Add(usage);
        _sections.Children.Add(terminal);
    }

    /// <summary>
    /// «Buscar en Ajustes», arriba de la lista: al tocarlo (o con Ctrl+K) se abre la búsqueda justo encima, con los
    /// resultados debajo; elegir uno lleva a su fila.
    /// </summary>
    Control SettingsSearchField()
    {
        var lens = Ui.Icon(Icons.Search, _ink.Tertiary, 15, 1.9);
        lens.Margin = new Thickness(0, 0, 8, 0);
        var hint = Ui.Text(L.T("Buscar en Ajustes"), 13.5, _ink.Tertiary);
        var keys = new Border
        {
            Background = _ink.Pill,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Text("Ctrl K", 11, _ink.Secondary, family: Ink.Mono),
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { lens } };
        Grid.SetColumn(hint, 1);
        row.Children.Add(hint);
        Grid.SetColumn(keys, 2);
        row.Children.Add(keys);
        var field = Ui.Press(row, OpenSettingsSearch, (b, on) => b.BorderBrush = on ? _ink.Secondary : _ink.Hairline, L.T("Buscar en Ajustes"));
        field.Background = _ink.Raised;
        field.BorderBrush = _ink.Hairline;
        field.BorderThickness = new Thickness(1);
        field.CornerRadius = new CornerRadius(10);
        field.Height = 36;
        field.Padding = new Thickness(10, 0);
        field.Margin = new Thickness(0, 0, 0, 10);
        return field;
    }

    /// <summary>Las opciones de la letra o del tamaño (de la Console): al elegir, se guarda y se ve en toda la ventana.</summary>
    void TextOptions(string key)
    {
        var anchor = _view.AnchorFor(key) ?? _main;
        if (key == ConsoleText.FontKey)
        {
            List<DropList.Entry> fonts = [new("", L.T("La del tema"), Selected: _text.Font is null)];
            fonts.AddRange(Ink.Families().Select(f => new DropList.Entry(f, f, Selected: string.Equals(f, _text.Font, StringComparison.OrdinalIgnoreCase))));
            DropList.Show(anchor, _ink, fonts, picked =>
            {
                if (picked is null) return;
                _text.Font = picked.Length == 0 ? null : picked;
                _text.Save();
                Ink.ChosenFont = _text.Font;
                // Todo se arma de nuevo con la letra nueva (como al cambiar de tema).
                _heading.FontFamily = Ink.Display;
                _ink = Ink.For(IsDark());
                _pages = Pages();
                Render(rebuild: true);
            });
            return;
        }
        DropList.Show(anchor, _ink, ConsoleText.Scales.Select(s => new DropList.Entry(s.ToString(CultureInfo.InvariantCulture),
            ConsoleText.ScaleLabel(s), Selected: s == _text.Scale)).ToList(), picked =>
        {
            if (picked is null || !double.TryParse(picked, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale)) return;
            _text.Scale = ConsoleText.Nearest(scale);
            _text.Save();
            _zoom.LayoutTransform = new ScaleTransform(_text.Scale, _text.Scale);
            _pages = Pages();
            Render(rebuild: false);
        });
    }

    /// <summary>
    /// Las secciones de la bandeja con lo de la Console: la letra y el tamaño en Apariencia, y la sección Canvas. Sin las de
    /// la bandeja (todavía no llegaron), ninguna: la vista sigue esperándola.
    /// </summary>
    IReadOnlyList<SettingsPage> Pages() => _trayPages.Count == 0 ? [] : _canvasOptions.With(_text.With(_trayPages));

    void ToggleBoards() => SetBoards(!_canvasOptions.Boards);

    /// <summary>
    /// Enciende o apaga la pizarra y la mesa (Ajustes › Canvas, o «Encender» en el aviso de Canvas): se guarda, y Canvas
    /// deja de ofrecerlas y de mostrarlas (o vuelve).
    /// </summary>
    void SetBoards(bool on)
    {
        _canvasOptions.Boards = on;
        _canvasOptions.Save();
        _canvas.BoardsEnabled = on;
        _pages = Pages();
        Render(rebuild: false);
    }

    /// <summary>
    /// La columna de al lado de la vista, con ese ancho: a la izquierda, junto al riel, o a la derecha (los archivos del
    /// editor, si se pidió). Su borde para arrastrar va del lado de la vista. Sin ancho, nada de ella asoma.
    /// </summary>
    void PlaceAside(double width, bool right)
    {
        _body.ColumnDefinitions[1].Width = new GridLength(right ? 0 : width);
        _body.ColumnDefinitions[AsideRight].Width = new GridLength(right ? width : 0);
        Grid.SetColumn(_aside, right ? AsideRight : AsideLeft);
        Grid.SetColumn(_grip, right ? AsideRight : AsideLeft);
        _aside.Margin = right ? new Thickness(10, 6, 0, 0) : new Thickness(4, 6, 10, 0);
        _grip.HorizontalAlignment = right ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _grip.Margin = right ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0);
        _aside.IsVisible = width > 0;
    }

    /// <summary>Las columnas de _body donde puede ir la de al lado.</summary>
    const int AsideLeft = 1, AsideRight = 3;

    int AsideColumn => Grid.GetColumn(_aside);

    /// <summary>
    /// Arrastrar el borde cambia el ancho de la columna (la lista de la Terminal o los archivos del editor, cada una entre
    /// su mínimo y su máximo); al soltar, se guarda.
    /// </summary>
    void Grip()
    {
        double? from = null;
        double width = 0;
        var line = (Border)_grip.Child!;
        _grip.PointerEntered += (_, _) => line.Opacity = 0.6;
        _grip.PointerExited += (_, _) => { if (from is null) line.Opacity = 0; };
        _grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_grip).Properties.IsLeftButtonPressed) return;
            from = e.GetPosition(_body).X;
            width = _body.ColumnDefinitions[AsideColumn].Width.Value;
            e.Pointer.Capture(_grip);
            e.Handled = true;
        };
        _grip.PointerMoved += (_, e) =>
        {
            if (from is not { } start) return;
            // A la derecha, el borde está a su izquierda: hacia la izquierda la ensancha.
            var moved = e.GetPosition(_body).X - start;
            if (AsideColumn == AsideRight) moved = -moved;
            var (min, max) = _mode == Mode.Editor ? (EditorFiles.MinWidth, EditorFiles.MaxWidth) : (TerminalProjects.MinWidth, TerminalProjects.MaxWidth);
            _body.ColumnDefinitions[AsideColumn].Width = new GridLength(Math.Clamp(width + moved, min, max));
        };
        _grip.PointerReleased += (_, e) =>
        {
            if (from is null) return;
            from = null;
            e.Pointer.Capture(null);
            line.Opacity = 0;
            var now = _body.ColumnDefinitions[AsideColumn].Width.Value;
            if (_mode == Mode.Editor) _editor.Files.PanelWidth = now;
            else _terminal.SetListWidth(now);
        };
    }

    void Select(string id)
    {
        if ((id == _section && !_terminalSettings && !_usageSettings) || _pages.All(p => p.Id != id)) return;
        _terminalSettings = _usageSettings = false;
        _section = id;
        Render(rebuild: true);
        _scroll.Offset = default;
    }

    /// <summary>Ajustes › Terminal: su página en Ajustes, como una sección más.</summary>
    void SelectTerminal()
    {
        if (_terminalSettings) return;
        _terminalSettings = true;
        _usageSettings = false;
        Render(rebuild: true);
    }

    /// <summary>Ajustes › Consumo: el de todos los agentes, por modelo (ConsumptionPane).</summary>
    internal void SelectUsage()
    {
        if (_usageSettings) return;
        _usageSettings = true;
        _terminalSettings = false;
        Render(rebuild: true);
    }

    /// <summary>Se ve Ajustes › Terminal (y no una de las secciones de la bandeja), y su página.</summary>
    bool _terminalSettings;
    ScrollViewer? _terminalPage;
    /// <summary>Se ve Ajustes › Consumo, y su página.</summary>
    bool _usageSettings;
    ScrollViewer? _usagePage;

    /// <summary>
    /// La Terminal va dentro del editor si se pidió ahí (la misma, con sus sesiones, no una copia); en cualquier otra vista
    /// vuelve a ser suya, para que la vista Terminal la pueda mostrar.
    /// </summary>
    void PlaceTerminal()
    {
        var docked = _mode == Mode.Editor && _editor.TerminalShown;
        if (docked) _editor.HoldTerminal(_terminal);
        else _editor.ReleaseTerminal();
        _terminal.Docked = docked;
    }

    void SetMode(Mode mode)
    {
        CloseBox();
        if (mode == _mode) return;
        if (_mode == Mode.Specialists) _specialists.Flush();
        // Al entrar se vuelven a leer: pudo cambiar un archivo o instalarse una extensión.
        if (mode == Mode.Specialists) _specialists.Reload();
        _mode = mode;
        // Con el Navegador a todo el ancho, elegir una sección la muestra: el Navegador vuelve a su lado.
        if (_browserWide) _browserWide = false;
        Render(rebuild: true);
        if (mode == Mode.Chat) _chat.FocusInput();
        if (mode == Mode.Editor) _editor.FocusText();
        if (mode == Mode.Terminal) _terminal.FocusInput();
    }

    // ── Cabeceras de las listas ─────────────────────────────────────────────────────────────

    /// <summary>«Canvas» y el botón de uno nuevo.</summary>
    /// <summary>El «+» de Canvas ofrece los tipos (documento, mesa de trabajo, pizarra); Ctrl+N sigue creando un documento.</summary>
    Control CanvasHeader() => ListHeader("Canvas", _canvas.New, L.T("Nuevo"), menu: _canvas.NewMenu);

    /// <summary>«Proyectos», el botón de uno nuevo y, debajo, su buscador y sus filtros.</summary>
    Control ProjectsHeader() => new StackPanel { Children = { ListHeader(L.T("Proyectos"), _projects.New, L.T("Proyecto nuevo")), _projects.ListTools() } };

    /// <summary>«Especialistas» con el frasco de «Experimental» al lado, y el botón de uno nuevo.</summary>
    Control SpecialistsHeader()
    {
        var header = (Grid)ListHeader(L.T("Especialistas"), _specialists.New, L.T("Especialista nuevo"));
        var title = (TextBlock)header.Children[0];
        header.Children.Remove(title);
        var badge = SpecialistsPane.Badge(_ink);
        badge.Margin = new Thickness(8, 0, 0, 0);
        header.Children.Insert(0, new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { title, badge } });
        return header;
    }

    /// <summary>Los canvas, del más reciente al más viejo.</summary>
    void RenderCanvasList()
    {
        _canvasList.Children.Clear();
        _canvasList.Children.Add(_canvas.ListView());
    }

    /// <summary>El título de la columna y su botón «+».</summary>
    /// <param name="menu">Si va, el «+» abre ese menú (con el botón de ancla) en vez de agregar directo.</param>
    Control ListHeader(string title, Action add, string addName, Action<Control>? menu = null)
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 2, 6, 10) };
        bar.Children.Add(new TextBlock
        {
            Text = title,
            FontFamily = Ink.Display,
            FontSize = 19,
            FontWeight = FontWeight.SemiBold,
            Foreground = _ink.Text,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var plus = new Viewbox
        {
            Width = 15,
            Height = 15,
            Child = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(Icons.Plus),
                Stroke = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x13)),
                StrokeThickness = 2.2,
                StrokeLineCap = PenLineCap.Round,
                Width = 24,
                Height = 24,
            },
        };
        Border? button = null;
        button = Ui.Press(plus, menu is null ? add : () => menu(button!), (b, on) => b.Opacity = on ? 0.88 : 1, addName);
        button.Width = 34;
        button.Height = 34;
        button.CornerRadius = new CornerRadius(999);
        button.Background = _ink.Accent;
        ToolTip.SetTip(button, addName);
        Grid.SetColumn(button, 1);
        bar.Children.Add(button);
        return bar;
    }

    // ── Chats ───────────────────────────────────────────────────────────────────────────────

    /// <summary>«Chats» y el botón de chat nuevo, como en el diseño.</summary>
    Control ChatsHeader()
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 2, 6, 10) };
        bar.Children.Add(new TextBlock
        {
            Text = L.T("Chats"),
            FontFamily = Ink.Display,
            FontSize = 19,
            FontWeight = FontWeight.SemiBold,
            Foreground = _ink.Text,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var plus = new Viewbox
        {
            Width = 15,
            Height = 15,
            Child = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(Icons.Plus),
                Stroke = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x13)),
                StrokeThickness = 2.2,
                StrokeLineCap = PenLineCap.Round,
                Width = 24,
                Height = 24,
            },
        };
        var add = Ui.Press(plus, NewChat, (b, on) => b.Opacity = on ? 0.88 : 1, L.T("Chat nuevo"));
        add.Width = 34;
        add.Height = 34;
        add.CornerRadius = new CornerRadius(999);
        add.Background = _ink.Accent;
        ToolTip.SetTip(add, L.T("Chat nuevo"));
        Grid.SetColumn(add, 1);
        bar.Children.Add(add);
        return bar;
    }

    void NewChat()
    {
        // El id lo pone la Console: así sabe cuál mostrar sin esperar a la bandeja.
        _chatId = Guid.NewGuid().ToString("N")[..12];
        _client.Send(new ConsoleMessage { Type = ConsoleLink.ChatNew, Key = _chatId });
        if (_mode != Mode.Chat) SetMode(Mode.Chat);
        _chat.FocusInput();
    }

    void OpenChat(string id)
    {
        if (id == _chatId) return;
        _chatId = id;
        _client.Send(new ConsoleMessage { Type = ConsoleLink.ChatOpen, Key = id });
        RenderChatList();
        _chat.FocusInput();
    }

    /// <summary>La rápida arriba y las guardadas agrupadas por cuándo se usaron (Hoy, Ayer, Esta semana, Antes).</summary>
    void RenderChatList()
    {
        // La rápida llega siempre con la hora de ahora: su fecha no cuenta (va arriba, sin grupo).
        var key = (_ink, string.Join("", _chats.Select(c => string.Join("", c.Id, c.Title, c.Preview, c.Quick ? "" : Conversations.GroupOf(c.Updated, DateTime.Now)))
            .Prepend($"{L.Language}|{_chatId}|{_deleting}")));
        if (_chatsShown == key) return;
        _chatsShown = key;
        _chatList.Children.Clear();
        string? group = null;
        foreach (var chat in _chats)
        {
            if (!chat.Quick && Conversations.GroupOf(chat.Updated, DateTime.Now) is var g && g != group)
            {
                group = g;
                _chatList.Children.Add(new TextBlock
                {
                    Text = g,
                    FontFamily = Ink.Sans,
                    FontSize = 12,
                    FontWeight = FontWeight.Medium,
                    Foreground = _ink.Tertiary,
                    Margin = new Thickness(10, 14, 10, 4),
                });
            }
            _chatList.Children.Add(ChatItem(chat));
        }
    }

    /// <summary>La conversación de la lista que pregunta «¿Borrar?» en su fila (null: ninguna).</summary>
    string? _deleting;

    Control ChatItem(ChatSummary chat)
    {
        var current = chat.Id == _chatId;
        var id = chat.Id;
        if (_deleting == id) return DeleteRow(chat);
        // Una grilla y no una fila de StackPanel: el título largo termina en «…» en vez de salirse de la lista.
        var title = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        if (chat.Quick) title.Children.Add(new AppLogo { Width = 14, Height = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        var name = new TextBlock
        {
            Text = chat.Title,
            FontFamily = Ink.Sans,
            FontSize = 14.5,
            Foreground = _ink.Text,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(name, 1);
        title.Children.Add(name);
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(title);
        if (chat.Preview.Length > 0)
            stack.Children.Add(new TextBlock
            {
                Text = chat.Preview,
                FontFamily = Ink.Sans,
                FontSize = 12.5,
                Foreground = _ink.Tertiary,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        // La papelera aparece al pasar el mouse (y en la abierta): borra la conversación de la lista (la rápida vuelve al usarse).
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(stack);
        var trash = Ui.Press(TrashGlyph(_ink.Tertiary), () =>
        {
            _deleting = id;
            RenderChatList();
        }, (b, on) => b.Background = on ? _ink.Track : Brushes.Transparent, L.T("Borrar la conversación"));
        trash.Width = 28;
        trash.Height = 28;
        trash.CornerRadius = new CornerRadius(999);
        trash.Margin = new Thickness(6, 0, -4, 0);
        trash.VerticalAlignment = VerticalAlignment.Center;
        trash.Opacity = current ? 1 : 0;
        ToolTip.SetTip(trash, L.T("Borrar la conversación"));
        Grid.SetColumn(trash, 1);
        row.Children.Add(trash);
        var item = Ui.Press(row, () => OpenChat(id), current ? null : (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, chat.Title);
        item.PointerEntered += (_, _) => trash.Opacity = 1;
        item.PointerExited += (_, _) => trash.Opacity = current ? 1 : 0;
        item.MinHeight = 46;
        item.Padding = new Thickness(12, 8);
        item.CornerRadius = new CornerRadius(12);
        if (current) item.Background = _ink.Pill;
        return item;
    }

    /// <summary>La fila preguntando si se borra (no se puede deshacer): Cancelar o Borrar, ahí mismo.</summary>
    Control DeleteRow(ChatSummary chat)
    {
        var id = chat.Id;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        var question = Ui.Text(L.T("¿Borrarla?"), 13.5, _ink.Text);
        row.Children.Add(question);
        var cancel = Ui.Press(Ui.Text(L.T("Cancelar"), 12.5, _ink.Secondary), () =>
        {
            _deleting = null;
            RenderChatList();
        }, (b, on) => b.Background = on ? _ink.Track : Brushes.Transparent, L.T("Cancelar"));
        cancel.Padding = new Thickness(10, 5);
        cancel.CornerRadius = new CornerRadius(999);
        Grid.SetColumn(cancel, 1);
        row.Children.Add(cancel);
        IBrush onDanger = _ink.Dark ? new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x13)) : Brushes.White;
        var confirm = Ui.Press(Ui.Text(L.T("Borrar"), 12.5, onDanger, FontWeight.SemiBold), () =>
        {
            _deleting = null;
            // La rápida también se borra de la lista (la bandeja la vacía); vaciarla sin quitarla está en la cabecera del chat.
            _client.Send(new ConsoleMessage { Type = ConsoleLink.ChatDelete, Key = id });
            RenderChatList();
        }, (b, on) => b.Opacity = on ? 0.88 : 1, L.T("Borrar"));
        confirm.Background = _ink.Danger;
        confirm.Padding = new Thickness(12, 5);
        confirm.CornerRadius = new CornerRadius(999);
        confirm.Margin = new Thickness(4, 0, 0, 0);
        Grid.SetColumn(confirm, 2);
        row.Children.Add(confirm);
        return new Border { Child = row, MinHeight = 46, Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(12), Background = _ink.Pill };
    }

    Viewbox TrashGlyph(IBrush brush) => new()
    {
        Width = 15,
        Height = 15,
        Child = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(ChatPane.TrashIcon),
            Stroke = brush,
            StrokeThickness = 1.7,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Width = 24,
            Height = 24,
        },
    };

    // ── Barra y riel ────────────────────────────────────────────────────────────────────────

    Control Header()
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Background = Brushes.Transparent };
        var logo = new AppLogo { Width = 18, Height = 18, Margin = new Thickness(18, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        bar.Children.Add(logo);
        var title = Ui.Text("Claupet Console", 13.5, _ink.Text, FontWeight.SemiBold);
        Grid.SetColumn(title, 1);
        bar.Children.Add(title);
        if (UpdatePill() is { } update) // la versión nueva, en el espacio libre junto a los botones de la ventana
        {
            Grid.SetColumn(update, 2);
            bar.Children.Add(update);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        // El Navegador: se abre y se cierra desde cualquier sección (marcado mientras se ve).
        var globe = Ui.IconButton(_ink, Icons.Globe, (_browserOpen ? L.T("Cerrar el Navegador") : L.T("Abrir el Navegador")) + " · Ctrl+Mayús+B",
            ToggleBrowser, size: 30, glyph: 15, radius: 8, color: _browserOpen ? _ink.Accent : _ink.Secondary,
            background: _browserOpen ? Ui.Translucent(_ink.Accent, 0.13) : null);
        globe.Margin = new Thickness(0, 0, 6, 0);
        buttons.Children.Add(globe);
        buttons.Children.Add(Ui.Caption(_ink, Ui.MinimizeGlyph, L.T("Minimizar"), () => WindowState = WindowState.Minimized));
        buttons.Children.Add(Ui.Caption(_ink, Ui.MaximizeGlyph, L.T("Maximizar"), ToggleMaximized));
        buttons.Children.Add(Ui.Caption(_ink, Ui.CloseGlyph, L.T("Cerrar"), Close, danger: true));
        Grid.SetColumn(buttons, 3);
        bar.Children.Add(buttons);
        bar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) ToggleMaximized();
            else BeginMoveDrag(e);
        };
        return bar;
    }

    // Los íconos del riel, en un cuadro de 24 (los del diseño).
    const string TerminalIcon = "M4,5 H20 A1,1 0 0 1 21,6 V18 A1,1 0 0 1 20,19 H4 A1,1 0 0 1 3,18 V6 A1,1 0 0 1 4,5 Z M7,10 L10,12.5 L7,15 M12.5,15 H16.5";
    const string EditorIcon = "M14,3 H7 A1,1 0 0 0 6,4 V20 A1,1 0 0 0 7,21 H17 A1,1 0 0 0 18,20 V7 L14,3 Z M14,3 V7 H18 M9.5,12 H14.5 M9.5,16 H12.5";
    const string ProjectsIcon = "M4,6 H10 L12,8 H20 V19 H4 Z M8,15.5 V13 M12,15.5 V11 M16,15.5 V12.5";
    internal const string SettingsIcon = "M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12 Z M12,2.5 V5 M12,19 V21.5 M5.3,5.3 L7.1,7.1 M16.9,16.9 L18.7,18.7 M2.5,12 H5 "
        + "M19,12 H21.5 M5.3,18.7 L7.1,16.9 M16.9,7.1 L18.7,5.3";

    /// <summary>El riel de la izquierda: Chat, Terminal, Editor, Canvas, Proyectos, Especialistas, Ajustes y Extensiones, con las fijadas.</summary>
    Control Rail()
    {
        var rail = new StackPanel { Spacing = 6, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        rail.Children.Add(RailButton(Icons.Comment, L.T("Chat"), _mode == Mode.Chat, () => SetMode(Mode.Chat)));
        rail.Children.Add(RailButton(TerminalIcon, L.T("Terminal"), _mode == Mode.Terminal, () => SetMode(Mode.Terminal)));
        rail.Children.Add(RailButton(EditorIcon, L.T("Editor"), _mode == Mode.Editor, () => SetMode(Mode.Editor)));
        rail.Children.Add(RailButton(Icons.CanvasDoc, "Canvas", _mode == Mode.Canvas, () => SetMode(Mode.Canvas)));
        rail.Children.Add(RailButton(ProjectsIcon, L.T("Proyectos"), _mode == Mode.Projects, () => SetMode(Mode.Projects)));
        rail.Children.Add(RailButton(SpecialistsPane.Icon, L.T("Especialistas"), _mode == Mode.Specialists, () => SetMode(Mode.Specialists)));
        rail.Children.Add(RailButton(SettingsIcon, L.T("Ajustes"), _mode == Mode.Settings, () => SetMode(Mode.Settings)));
        foreach (var button in ExtensionButtons()) rail.Children.Add(button);
        return new ScrollViewer { Content = rail, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    /// <summary>Un botón del riel; sin onClick está apagado y dice «próximamente».</summary>
    Control RailButton(string path, string name, bool current, Action? onClick)
    {
        var shape = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(path),
            Stroke = current ? _ink.Text : _ink.Secondary,
            StrokeThickness = 1.7,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Width = 24,
            Height = 24,
        };
        var icon = new Viewbox
        {
            Width = 19,
            Height = 19,
            Child = shape,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var button = onClick is null
            ? new Border { Child = icon, Opacity = 0.45 }
            : Ui.Press(icon, onClick, current ? null : (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, name);
        button.Width = 42;
        button.Height = 42;
        button.CornerRadius = new CornerRadius(12);
        button.Background = current ? _ink.Pill : Brushes.Transparent;
        ToolTip.SetTip(button, onClick is null ? L.T("{0}: próximamente", name) : name);
        Ui.AutomationName(button, name);
        return button;
    }

    void ToggleMaximized() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>Mientras no hay conexión con la bandeja: qué pasa y cómo abrir Claupet.</summary>
    Control Waiting()
    {
        var panel = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380 };
        panel.Children.Add(new AppLogo { Width = 48, Height = 48 });
        // La Console es el mismo Claupet.exe: la bandeja es otro proceso con ese nombre.
        var claupet = Environment.ProcessPath ?? "";
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(claupet));
        var running = processes.Any(p => p.Id != Environment.ProcessId);
        foreach (var process in processes) process.Dispose();
        panel.Children.Add(new TextBlock
        {
            Text = running ? L.T("Conectando con Claupet…") : L.T("Claupet no está abierto. El chat y los ajustes los atiende Claupet: ábralo para verlos aquí."),
            FontSize = 14.5,
            FontFamily = Ink.Sans,
            Foreground = _ink.Secondary,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
        });
        if (!running && File.Exists(claupet))
        {
            var open = Ui.Press(Ui.Text(L.T("Abrir Claupet"), 14, Brushes.White, FontWeight.SemiBold), () =>
            {
                try { Process.Start(new ProcessStartInfo(claupet) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory })?.Dispose(); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { ErrorLog.Write(ex); }
            });
            open.Background = _ink.Accent;
            open.CornerRadius = new CornerRadius(999);
            open.Height = 38;
            open.Padding = new Thickness(18, 0);
            open.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(open);
        }
        return panel;
    }
}
