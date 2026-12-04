namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

/// <summary>
/// El chat de Claupet Console, como en el diseño: arriba el título, el modelo, leer en voz alta y más opciones; los
/// mensajes en una columna de hasta 720 (los suyos en burbuja; los de Claupet con su cabeza, los bloques de código con
/// «Copiar» y de dónde vino la respuesta) y abajo el cuadro para escribir. Lo que muestra lo manda la bandeja; lo que
/// se hace aquí se le pide a ella con Request.
/// </summary>
sealed class ChatPane : Grid
{
    /// <summary>Un mensaje para la bandeja: los del chat (con la conversación en Key) o «accion» (el modelo, leer en voz alta).</summary>
    public event Action<ConsoleMessage>? Request;

    /// <summary>Tocaron un archivo que nombra una respuesta: lo abre quien tiene el editor.</summary>
    public event Action<string>? FileLinkOpened;

    const double Column = 720;

    // Los íconos, en un cuadro de 24 (los del diseño).
    const string CloudIcon = "M7,18 H17 A4,4 0 0 0 17.6,10.04 A6,6 0 0 0 6.1,9.2 A4.5,4.5 0 0 0 7,18 Z";
    const string ChevronIcon = "M6,9 L12,15 L18,9";
    const string SpeakerIcon = "M4,9 V15 H8 L13,19 V5 L8,9 H4 Z M16.5,8.5 A5,5 0 0 1 16.5,15.5";
    const string AttachIcon = "M20,11.5 L12.5,19 A5,5 0 0 1 5.5,12 L13,4.5 A3.5,3.5 0 0 1 18,9.5 L10.5,17 A2,2 0 0 1 7.5,14 L14.5,7";
    const string MicIcon = "M9,6 A3,3 0 0 1 15,6 V11 A3,3 0 0 1 9,11 Z M5,11 A7,7 0 0 0 19,11 M12,18 V21";
    const string SendIcon = "M12,19 V5 M6,11 L12,5 L18,11";
    const string CopyIcon = "M9,9 H18 A1,1 0 0 1 19,10 V19 A1,1 0 0 1 18,20 H9 A1,1 0 0 1 8,19 V10 A1,1 0 0 1 9,9 Z M5,15 V5 A1,1 0 0 1 6,4 H15";
    const string CheckIcon = "M5,12.5 L10,17.5 L19,7";
    public const string TrashIcon = "M4.5,7 H19.5 M9.5,7 V5 A1,1 0 0 1 10.5,4 H13.5 A1,1 0 0 1 14.5,5 V7 M6.5,7 L7.5,19 A1,1 0 0 0 8.5,20 H15.5 A1,1 0 0 0 16.5,19 L17.5,7 M10.5,11 V16 M13.5,11 V16";
    const string StopIcon = "M8.5,7 H15.5 A1.5,1.5 0 0 1 17,8.5 V15.5 A1.5,1.5 0 0 1 15.5,17 H8.5 A1.5,1.5 0 0 1 7,15.5 V8.5 A1.5,1.5 0 0 1 8.5,7 Z";

    readonly List<(ChatTurn Turn, Control View)> _turns = [];
    readonly StackPanel _messages = new() { Spacing = 22, MaxWidth = Column };
    readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly TextBox _input = new();
    Ink _ink = Ink.For(false);
    ChatView? _chat;
    Control? _streaming;
    Control? _empty;
    TextBlock _title = new();
    TextBlock _model = new();
    Border _modelPill = new();
    Border _readAloud = new();
    Border _send = new();
    /// <summary>El micrófono de la caja y el texto de al lado (cómo se envía o, mientras escucha, cómo va).</summary>
    Border _mic = new();
    TextBlock _hint = new();
    /// <summary>Los archivos adjuntos que van con el próximo pedido (de una misma carpeta) y su fila sobre la caja.</summary>
    readonly List<string> _files = [];
    readonly WrapPanel _fileRow = new() { IsVisible = false };
    /// <summary>Los botones de la cabecera y, en su lugar mientras se pregunta, «¿Borrar esta conversación?».</summary>
    StackPanel _tools = new();
    StackPanel _confirm = new();
    TextBlock _question = new();
    /// <summary>Al enviar se baja hasta el final aunque se estuviera leyendo más arriba.</summary>
    bool _toEnd;

    public ChatPane()
    {
        RowDefinitions = new RowDefinitions("56,*,Auto");
        _scroll.Content = new Border { Child = _messages, Padding = new Thickness(24, 8, 24, 24) };
        // Sin mensajes, el saludo va al medio de lo que hay sobre la caja (no arriba, con un hueco hasta la caja).
        _scroll.SizeChanged += (_, e) => { if (_empty is Grid holder) holder.MinHeight = EmptyHeight(e.NewSize.Height); };
        // Intro envía y Mayús+Intro hace otra línea: se atiende antes de que el cuadro ponga el salto.
        _input.AddHandler(KeyDownEvent, OnInputKey, RoutingStrategies.Tunnel);
        // Pegar (Ctrl+V o el menú de la caja): un texto largo entra como «[Texto #1 · 240 líneas]» y va entero al enviar.
        _input.AddHandler(TextBox.PastingFromClipboardEvent, (_, e) =>
        {
            e.Handled = true;
            _ = PasteAsync();
        });
        Build();
    }

    /// <summary>Los textos largos pegados en la caja: en ella solo queda su marca, que se cambia por el texto al enviar.</summary>
    readonly List<(string Marker, string Text)> _pastes = [];

    async Task PasteAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        string? text = null;
        try { text = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(clipboard); }
        catch (Exception) { }
        if (string.IsNullOrEmpty(text)) return;
        if (LongText.IsLongPaste(text))
        {
            var marker = LongText.PasteMarker(_pastes.Count + 1, text);
            _pastes.Add((marker, text));
            text = marker + " ";
        }
        var current = _input.Text ?? "";
        var start = Math.Clamp(Math.Min(_input.SelectionStart, _input.SelectionEnd), 0, current.Length);
        var end = Math.Clamp(Math.Max(_input.SelectionStart, _input.SelectionEnd), start, current.Length);
        _input.Text = current[..start] + text + current[end..];
        _input.CaretIndex = start + text.Length;
        _input.Focus();
    }

    /// <summary>El id de la conversación que se muestra (null: todavía ninguna).</summary>
    public string? ChatId => _chat?.Id;

    /// <summary>Con otro tema (claro u oscuro, otro color) se rehace todo; con el mismo no se toca nada.</summary>
    public void SetInk(Ink ink)
    {
        if (ReferenceEquals(ink, _ink)) return;
        _ink = ink;
        Build();
        if (_chat is { } chat)
        {
            _chat = null;
            Show(chat);
        }
    }

    /// <summary>Junto a qué se muestra la lista de esa fila (el modelo, en la cabecera); null si no está aquí.</summary>
    public Control? AnchorFor(string? key) => key == "imodel" ? _modelPill : null;

    public void FocusInput() => _input.Focus();

    /// <summary>Muestra la conversación; si es la misma, solo agrega o cambia lo que llegó (no se reconstruye todo).</summary>
    public void Show(ChatView chat)
    {
        var same = _chat?.Id == chat.Id;
        // Solo cambió lo que llega (ChatView.StreamOnly): los turnos son los que ya se tienen. Si no se tienen (otra
        // conversación), se pide entera.
        if (chat.StreamOnly)
        {
            if (!same || _chat is not { } shown)
            {
                Request?.Invoke(new ConsoleMessage { Type = ConsoleLink.ChatOpen, Key = chat.Id });
                return;
            }
            chat = chat with { Turns = shown.Turns, StreamOnly = false };
        }
        if (!same) AskDelete(false);
        var atEnd = !same || _toEnd || _scroll.Offset.Y >= _scroll.Extent.Height - _scroll.Viewport.Height - 48;
        _toEnd = false;
        _chat = chat;
        _title.Text = chat.Title;
        _model.Text = chat.Model;
        PaintReadAloud(chat.ReadAloud);
        PaintSend(chat.Asking);

        if (!same)
        {
            _turns.Clear();
            _messages.Children.Clear();
            _streaming = null;
            _empty = null;
            // Lo adjuntado era para la conversación de antes.
            _files.Clear();
            PaintFiles();
        }
        if (_empty is not null)
        {
            _messages.Children.Remove(_empty);
            _empty = null;
        }
        var keep = 0;
        while (keep < _turns.Count && keep < chat.Turns.Count && _turns[keep].Turn == chat.Turns[keep]) keep++;
        for (var i = _turns.Count - 1; i >= keep; i--)
        {
            _messages.Children.Remove(_turns[i].View);
            _turns.RemoveAt(i);
        }
        if (_streaming is not null)
        {
            _messages.Children.Remove(_streaming);
            _streaming = null;
        }
        for (var i = keep; i < chat.Turns.Count; i++)
        {
            var turn = chat.Turns[i];
            var view = turn.FromPerson ? PersonBubble(turn.Text) : Answer(turn.Text, turn.Who, writing: false);
            _messages.Children.Add(view);
            _turns.Add((turn, view));
        }
        if (chat.Streaming is { } streaming)
        {
            _streaming = Answer(streaming, null, writing: true);
            _messages.Children.Add(_streaming);
        }
        if (chat.Turns.Count == 0 && chat.Streaming is null)
        {
            _empty = Empty(chat.About);
            _messages.Children.Add(_empty);
        }
        if (atEnd) Dispatcher.UIThread.Post(_scroll.ScrollToEnd, DispatcherPriority.Background);
    }

    void Build()
    {
        // El cuadro de texto es el mismo (no se pierde lo escrito): se suelta de la tarjeta anterior.
        (_input.Parent as Panel)?.Children.Remove(_input);
        Children.Clear();
        Children.Add(Header());
        Grid.SetRow(_scroll, 1);
        Children.Add(_scroll);
        var composer = Composer();
        Grid.SetRow(composer, 2);
        Children.Add(composer);
        _turns.Clear();
        _messages.Children.Clear();
        _streaming = null;
        _empty = null;
    }

    // ── Cabecera ────────────────────────────────────────────────────────────────────────────

    Control Header()
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(24, 0, 16, 0) };
        _title = new TextBlock
        {
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            FontFamily = Ink.Sans,
            Foreground = _ink.Text,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        bar.Children.Add(_title);

        var tools = _tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        _model = Ui.Text("", 13, _ink.Secondary);
        var pill = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        pill.Children.Add(Icon(CloudIcon, _ink.Secondary, 14, 1.8));
        pill.Children.Add(_model);
        pill.Children.Add(Icon(ChevronIcon, _ink.Secondary, 12, 2));
        _modelPill = Ui.Press(pill, () => Act("imodel"), (b, on) => b.Background = on ? _ink.Track : _ink.Pill, L.T("Cambiar de modelo"));
        _modelPill.Background = _ink.Pill;
        _modelPill.Height = 32;
        _modelPill.Padding = new Thickness(12, 0);
        _modelPill.CornerRadius = new CornerRadius(999);
        ToolTip.SetTip(_modelPill, L.T("Cambiar de modelo"));
        tools.Children.Add(_modelPill);

        _readAloud = Round(SpeakerIcon, L.T("Leer en voz alta las respuestas"), () => Act("readaloud"));
        tools.Children.Add(_readAloud);
        // Borrar (o vaciar, la rápida) con la papelera; pregunta antes, aquí mismo.
        tools.Children.Add(Round(TrashIcon, L.T("Borrar la conversación"), () => AskDelete(true)));
        Grid.SetColumn(tools, 1);
        bar.Children.Add(tools);

        // Borrar no se puede deshacer: se pregunta aquí mismo, en lugar de los botones.
        _confirm = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        _question = Ui.Text(L.T("¿Borrar esta conversación? No se puede deshacer."), 13, _ink.Secondary);
        _question.Margin = new Thickness(0, 0, 4, 0);
        _confirm.Children.Add(_question);
        _confirm.Children.Add(Pill(L.T("Cancelar"), _ink.Pill, _ink.Text, () => AskDelete(false)));
        // En oscuro el rojo es claro: la letra va oscura, como en los botones de acento.
        IBrush onDanger = _ink.Dark ? new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x13)) : Brushes.White;
        _confirm.Children.Add(Pill(L.T("Borrar"), _ink.Danger, onDanger, () =>
        {
            AskDelete(false);
            // La rápida no se borra (siempre está): se vacía.
            Ask(_chat?.Id == ConsoleLink.QuickChat ? ConsoleLink.ChatClear : ConsoleLink.ChatDelete);
        }));
        Grid.SetColumn(_confirm, 1);
        bar.Children.Add(_confirm);
        return bar;
    }

    void AskDelete(bool asking)
    {
        if (asking && _chat is null) return;
        _question.Text = _chat?.Id == ConsoleLink.QuickChat
            ? L.T("¿Vaciar la conversación rápida? No se puede deshacer.")
            : L.T("¿Borrar esta conversación? No se puede deshacer.");
        _confirm.IsVisible = asking;
        _tools.IsVisible = !asking;
    }

    void PaintReadAloud(bool on)
    {
        _readAloud.Tag = on; // encendido, conserva el fondo aunque el cursor se vaya
        _readAloud.Background = on ? _ink.Pill : Brushes.Transparent;
        if (_readAloud.Child is Viewbox { Child: Avalonia.Controls.Shapes.Path path }) path.Stroke = on ? _ink.Accent : _ink.Secondary;
        ToolTip.SetTip(_readAloud, on ? L.T("Leer en voz alta las respuestas: encendido") : L.T("Leer en voz alta las respuestas"));
    }

    // ── Mensajes ────────────────────────────────────────────────────────────────────────────

    /// <summary>Lo que escribió la persona; si es largo (un texto pegado), plegado a su comienzo con «Mostrar todo».</summary>
    Control PersonBubble(string text) => new Border
    {
        Background = _ink.Pill,
        CornerRadius = new CornerRadius(20),
        Padding = new Thickness(16, 10),
        HorizontalAlignment = HorizontalAlignment.Right,
        MaxWidth = Column * 0.78,
        Child = LongText.Foldable(text, TerminalPane.AskPreviewLines, TerminalPane.AskPreviewChars, _ink.Accent, shown => Selectable(shown)),
    };

    /// <summary>
    /// Una respuesta de Claupet: su cabeza y, al lado, el texto, los bloques de código y de dónde vino. Mientras llega, si ya
    /// es larga, se ve su final (LongText.LiveText): se vuelve a armar con cada pedazo.
    /// </summary>
    Control Answer(string text, string? who, bool writing)
    {
        if (writing) text = LongText.LiveText(text);
        var column = new StackPanel { Spacing = 10, Margin = new Thickness(12, 0, 0, 0) };
        foreach (var segment in Conversations.Split(text))
            column.Children.Add(segment.Code ? CodeBlock(segment) : Paragraph(segment.Text, links: !writing));
        if (writing && text.Trim().Length == 0)
            column.Children.Add(Ui.Text(L.T("Pensando…"), 14.5, _ink.Tertiary));
        if (who is { Length: > 0 })
            column.Children.Add(new Border
            {
                Background = _ink.Pill,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(10, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = Ui.Text(who, 12, _ink.Tertiary),
            });
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*") };
        row.Children.Add(new AppLogo { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) });
        Grid.SetColumn(column, 1);
        row.Children.Add(column);
        return row;
    }

    SelectableTextBlock Selectable(string? text = null) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontFamily = Ink.Sans,
        FontSize = 14.5,
        LineHeight = 23,
        Foreground = _ink.Text,
        SelectionBrush = Translucent(_ink.Accent, 0.35),
    };

    /// <summary>
    /// Texto corrido con el `código` en línea en letra fija y con fondo, y sus URL y rutas en azul. El chat no tiene carpeta:
    /// solo las rutas absolutas (o con «~»). Mientras se escribe (links: false) no se mira el disco en cada pedazo.
    /// </summary>
    SelectableTextBlock Paragraph(string text, bool links)
    {
        var inlines = new InlineCollection();
        var found = new List<(int Start, int End, TextLink Link)>();
        var at = 0;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            // Los saltos van dentro del texto (y no como LineBreak): así cada carácter tiene su posición y el clic se ubica.
            if (i > 0) Add("\n", false, null);
            foreach (var (piece, code, link) in LinkClicks.Pieces(lines[i], links ? TextLinks.Find(lines[i], null) : []))
                Add(piece, code, link);
        }
        var block = Selectable();
        block.Inlines = inlines;
        if (found.Count > 0) LinkClicks.Attach(block, found, OpenLink);
        return block;

        void Add(string piece, bool code, TextLink? link)
        {
            var run = new Run(piece);
            if (code)
            {
                run.FontFamily = Ink.Mono;
                run.FontSize = 13;
                run.Background = _ink.Pill;
            }
            if (link is not null)
            {
                run.Foreground = LinkClicks.Brush(_ink.Dark);
                run.TextDecorations = TextDecorations.Underline;
                found.Add((at, at + piece.Length, link));
            }
            inlines.Add(run);
            at += piece.Length;
        }
    }

    /// <summary>Una URL o una carpeta, con el sistema; un archivo nunca se ejecuta: lo decide quien tiene el editor.</summary>
    void OpenLink(TextLink link)
    {
        if (link.Kind is LinkKind.Url or LinkKind.Folder) TerminalPane.OpenUrl(link.Target);
        else FileLinkOpened?.Invoke(link.Target);
    }

    /// <summary>Un bloque de código: el lenguaje y «Copiar» arriba; el código en letra fija, con los colores del tema.</summary>
    Control CodeBlock(ChatSegment segment)
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = 38, Margin = new Thickness(16, 0, 6, 0) };
        header.Children.Add(Ui.Text(LanguageName(segment.Language), 12.5, _ink.Tertiary));
        // Copiar con su ícono; al tocarlo, un visto un momento (y «Copiado» en la descripción).
        Border? copy = null;
        copy = Ui.Press(Icon(CopyIcon, _ink.Secondary, 15, 1.8), () =>
        {
            _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(segment.Text);
            copy!.Child = Icon(CheckIcon, _ink.Accent, 15, 2.2);
            ToolTip.SetTip(copy, L.T("Copiado"));
            DispatcherTimer.RunOnce(() =>
            {
                copy.Child = Icon(CopyIcon, _ink.Secondary, 15, 1.8);
                ToolTip.SetTip(copy, L.T("Copiar"));
            }, TimeSpan.FromMilliseconds(1500));
        }, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, L.T("Copiar"));
        ToolTip.SetTip(copy, L.T("Copiar"));
        copy.Width = 28;
        copy.Height = 28;
        copy.CornerRadius = new CornerRadius(999);
        copy.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(copy, 1);
        header.Children.Add(copy);

        // Un bloque largo se pliega a sus primeras líneas (LongText): solo se colorea y se dibuja lo que se ve.
        Control Code(string shown)
        {
            var code = new SelectableTextBlock
            {
                FontFamily = Ink.Mono,
                FontSize = 13,
                LineHeight = 21.5,
                Foreground = _ink.Text,
                TextWrapping = TextWrapping.NoWrap,
                SelectionBrush = Translucent(_ink.Accent, 0.35),
            };
            var runs = new InlineCollection();
            foreach (var (text, kind) in CodeColors.Tokens(shown))
                runs.Add(new Run(text)
                {
                    Foreground = kind switch
                    {
                        CodeColors.Kind.Keyword => _ink.Keyword,
                        CodeColors.Kind.String => _ink.String,
                        CodeColors.Kind.Comment => _ink.Tertiary,
                        _ => _ink.Text,
                    },
                });
            code.Inlines = runs;
            // Una línea larga se recorre de lado; la rueda sigue moviendo la conversación.
            return new ScrollViewer
            {
                Content = code,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
        }
        var scroller = LongText.Foldable(segment.Text, TerminalPane.CodePreviewLines, TerminalPane.CodePreviewChars, _ink.Accent, Code);
        scroller.Margin = new Thickness(16, 4, 16, 16);
        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(scroller);
        return new Border
        {
            Background = _ink.Window,
            CornerRadius = new CornerRadius(14),
            BorderBrush = _ink.Hairline,
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = stack,
        };
    }

    static string LanguageName(string language) => language.ToLowerInvariant() switch
    {
        "" => L.T("Código"),
        "cs" or "csharp" or "c#" => "C#",
        "js" or "javascript" => "JavaScript",
        "ts" or "typescript" => "TypeScript",
        "py" or "python" => "Python",
        "json" => "JSON",
        "sh" or "bash" or "shell" => "Bash",
        "ps1" or "powershell" or "pwsh" => "PowerShell",
        "sql" => "SQL",
        "html" => "HTML",
        "css" => "CSS",
        "xml" or "xaml" => language.ToUpperInvariant(),
        "yaml" or "yml" => "YAML",
        _ => language,
    };

    /// <summary>
    /// Para empezar, lo que el asistente sabe responder (el clima, el uso y el estado del equipo, sin gastar tokens; un
    /// recordatorio): al tocar uno queda en la caja, para enviarlo con Intro o cambiarlo antes.
    /// </summary>
    static readonly string[] Starters = ["¿Qué clima hará hoy?", "¿Cuánto llevo usado de Claude?", "¿Cómo está el equipo?", "Recuérdame revisar el correo a las 5"];

    /// <summary>Lo que mide el lugar del saludo: el alto de la conversación, sin su relleno de arriba y de abajo.</summary>
    static double EmptyHeight(double scroll) => Math.Max(0, scroll - 40);

    /// <summary>
    /// Una conversación sin mensajes: qué es (la rápida lo dice la bandeja) y con qué empezar, al medio de lo que hay sobre
    /// la caja.
    /// </summary>
    Control Empty(string? about)
    {
        var panel = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 820 };
        panel.Children.Add(new AppLogo { Width = 44, Height = 44, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new TextBlock
        {
            Text = L.T("¿En qué le ayudo?"),
            FontFamily = Ink.Display,
            FontSize = 21,
            FontWeight = FontWeight.SemiBold,
            Foreground = _ink.Text,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = about ?? L.T("Esta conversación se guarda en este equipo y queda en la lista de la izquierda."),
            FontFamily = Ink.Sans,
            FontSize = 13.5,
            Foreground = _ink.Secondary,
            MaxWidth = 480,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        var starters = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, ItemsAlignment = WrapPanelItemsAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var starter in Starters) starters.Children.Add(Starter(L.T(starter)));
        panel.Children.Add(starters);
        return new Grid { MinHeight = EmptyHeight(_scroll.Bounds.Height), Children = { panel } };
    }

    /// <summary>Un pedido para empezar: al tocarlo queda en la caja, con el cursor al final.</summary>
    Control Starter(string text)
    {
        var chip = Ui.Press(Ui.Text(text, 13, _ink.Text), () =>
        {
            _input.Text = text;
            _input.CaretIndex = text.Length;
            _input.Focus();
        }, (b, on) => b.Background = on ? _ink.Pill : _ink.Raised, text);
        chip.Background = _ink.Raised;
        chip.BorderBrush = _ink.Hairline;
        chip.BorderThickness = new Thickness(1);
        chip.CornerRadius = new CornerRadius(999);
        chip.Padding = new Thickness(14, 8);
        chip.Margin = new Thickness(4);
        return chip;
    }

    // ── Cuadro para escribir ────────────────────────────────────────────────────────────────

    Control Composer()
    {
        _input.AcceptsReturn = true;
        _input.TextWrapping = TextWrapping.Wrap;
        _input.MinHeight = 46;
        _input.MaxHeight = 200;
        _input.Padding = new Thickness(0);
        _input.FontFamily = Ink.Sans;
        _input.FontSize = 14.5;
        _input.Foreground = _ink.Text;
        _input.CaretBrush = _ink.Text;
        _input.SelectionBrush = Translucent(_ink.Accent, 0.35);
        _input.Watermark = L.T("Escríbale a Claupet");
        Ui.AutomationName(_input, L.T("Mensaje para Claupet"));
        // Sin el marco ni los fondos de Fluent: el cuadro es la tarjeta de abajo.
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
                     "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            _input.Resources[key] = Brushes.Transparent;
        _input.Resources["TextControlBorderThemeThickness"] = new Thickness(0);
        _input.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        foreach (var key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" })
            _input.Resources[key] = _ink.Text;
        foreach (var key in new[] { "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused" })
            _input.Resources[key] = _ink.Tertiary;

        // Adjuntar (el asistente lee los archivos) y hablar (la voz de la bandeja: lo oído queda en la caja).
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
        tools.Children.Add(Round(AttachIcon, L.T("Adjuntar archivos"), () => _ = PickFilesAsync()));
        _mic = Round(MicIcon, L.T("Hablar"), () => Ask(ConsoleLink.ChatMic));
        Grid.SetColumn(_mic, 1);
        tools.Children.Add(_mic);
        _hint = Ui.Text(SendHint, 12, _ink.Tertiary);
        _hint.HorizontalAlignment = HorizontalAlignment.Right;
        _hint.Margin = new Thickness(10, 0, 10, 0);
        Grid.SetColumn(_hint, 2);
        tools.Children.Add(_hint);
        _send = Ui.Press(Icon(SendIcon, Brushes.Black, 16, 2.2), Submit, null, L.T("Enviar"));
        _send.Width = 36;
        _send.Height = 36;
        _send.CornerRadius = new CornerRadius(999);
        _send.Background = _ink.Accent;
        Grid.SetColumn(_send, 3);
        tools.Children.Add(_send);

        var card = new StackPanel { Spacing = 6 };
        (_fileRow.Parent as Panel)?.Children.Remove(_fileRow);
        card.Children.Add(_fileRow);
        PaintFiles();
        card.Children.Add(_input);
        card.Children.Add(tools);
        return new Border
        {
            Margin = new Thickness(24, 4, 24, 20),
            MaxWidth = Column,
            CornerRadius = new CornerRadius(22),
            Background = _ink.Raised,
            BorderBrush = _ink.Hairline,
            BorderThickness = new Thickness(1),
            BoxShadow = BoxShadows.Parse(_ink.Dark ? "0 10 30 0 #4D000000" : "0 10 30 0 #24000000"),
            Padding = new Thickness(18, 12, 10, 8),
            Child = card,
        };
    }

    /// <summary>Mientras responde, el botón de enviar pasa a detener.</summary>
    void PaintSend(bool asking)
    {
        _send.Child = asking ? Icon(StopIcon, Brushes.Black, 16, 0, fill: true) : Icon(SendIcon, Brushes.Black, 16, 2.2);
        ToolTip.SetTip(_send, asking ? L.T("Detener") : L.T("Enviar"));
        Ui.AutomationName(_send, asking ? L.T("Detener") : L.T("Enviar"));
    }

    void OnInputKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return;
        e.Handled = true;
        Submit();
    }

    void Submit()
    {
        if (_chat is not { } chat) return;
        if (chat.Asking)
        {
            Ask(ConsoleLink.ChatStop);
            return;
        }
        var text = _input.Text?.Trim() ?? "";
        // Con archivos, el texto puede faltar: el asistente cuenta qué hay en ellos.
        if (text.Length == 0 && _files.Count == 0) return;
        _toEnd = true;
        // Los textos pegados vuelven a su lugar (los de las marcas que siguen en la caja).
        text = LongText.ExpandPastes(text, _pastes);
        _pastes.Clear();
        Request?.Invoke(new ConsoleMessage
        {
            Type = ConsoleLink.ChatSend, Key = chat.Id, Value = text, Files = _files.Count > 0 ? _files.ToList() : null,
        });
        _input.Text = "";
        _files.Clear();
        PaintFiles();
        if (!_listening) _hint.Text = SendHint;
    }

    static string SendHint => L.T("Intro envía · Mayús+Intro, otra línea");

    // ── Adjuntos ────────────────────────────────────────────────────────────────────────────

    async Task PickFilesAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage) return;
        var picked = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true, Title = L.T("Adjuntar archivos") });
        AddFiles(picked.Select(f => f.TryGetLocalPath()).OfType<string>());
    }

    /// <summary>
    /// Suma archivos al próximo pedido. Van de una misma carpeta (el asistente lee esa carpeta): los de otra carpeta
    /// reemplazan a los de antes.
    /// </summary>
    internal void AddFiles(IEnumerable<string> paths)
    {
        var picked = paths.Where(File.Exists).ToList();
        if (picked.Count == 0) return;
        var folder = Path.GetDirectoryName(picked[0]);
        if (_files.Count > 0 && !string.Equals(Path.GetDirectoryName(_files[0]), folder, StringComparison.OrdinalIgnoreCase)) _files.Clear();
        foreach (var path in picked)
            if (string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase)
                && !_files.Contains(path, StringComparer.OrdinalIgnoreCase))
                _files.Add(path);
        PaintFiles();
        _input.Focus();
    }

    /// <summary>Lo adjuntado, para las pruebas.</summary>
    internal IReadOnlyList<string> Files => _files;

    /// <summary>Los adjuntos sobre la caja: el nombre de cada uno (con su ruta al pasar el mouse) y una × para quitarlo.</summary>
    void PaintFiles()
    {
        _fileRow.Children.Clear();
        _fileRow.IsVisible = _files.Count > 0;
        foreach (var file in _files)
        {
            var path = file;
            var name = Ui.Text(Path.GetFileName(path), 12.5, _ink.Text);
            name.MaxWidth = 240;
            var remove = Ui.Press(Ui.Text("×", 14, _ink.Secondary), () =>
            {
                _files.Remove(path);
                PaintFiles();
            }, (b, on) => b.Background = on ? _ink.Track : Brushes.Transparent, L.T("Quitar {0}", Path.GetFileName(path)));
            remove.Width = 20;
            remove.Height = 20;
            remove.CornerRadius = new CornerRadius(999);
            remove.Margin = new Thickness(6, 0, 0, 0);
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Icon(AttachIcon, _ink.Secondary, 13, 1.8), name, remove } };
            var chip = new Border
            {
                Background = _ink.Pill,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(10, 4, 4, 4),
                Margin = new Thickness(0, 0, 6, 6),
                Child = content,
            };
            ToolTip.SetTip(chip, path);
            _fileRow.Children.Add(chip);
        }
    }

    // ── Voz ─────────────────────────────────────────────────────────────────────────────────

    bool _listening;

    /// <summary>
    /// Cómo va la voz que pidió el micrófono de la caja (ConsoleLink.ChatVoice): mientras escucha se ve lo que entiende, y
    /// lo oído queda en la caja, para enviarlo con Intro (o cambiarlo antes).
    /// </summary>
    public void Voice(ConsoleMessage message)
    {
        if (_chat?.Id != message.Key)
        {
            // Escuchaba para otra conversación (se cambió mientras hablaba): el micrófono vuelve a quedar quieto.
            if (message.Token is ConsoleLink.VoiceHeard or ConsoleLink.VoiceOff) Listening(false);
            return;
        }
        switch (message.Token)
        {
            case ConsoleLink.VoiceListening:
                Listening(true, message.Value is { Length: > 0 } how ? L.T("Escuchando… {0}", how) : L.T("Escuchando…"));
                break;
            case ConsoleLink.VoicePartial when message.Value is { Length: > 0 } partial:
                Listening(true, $"«{partial.Trim()}»");
                break;
            case ConsoleLink.VoiceConverting:
                Listening(true, L.T("Pasando a texto…"));
                break;
            case ConsoleLink.VoiceHeard when message.Value is { Length: > 0 } heard:
                Listening(false);
                var current = _input.Text?.TrimEnd() ?? "";
                var text = current.Length == 0 ? heard.Trim() : current + " " + heard.Trim();
                _input.Text = text;
                _input.CaretIndex = text.Length;
                _input.Focus();
                break;
            case ConsoleLink.VoiceHeard:
                Listening(false, L.T("No se entendió nada. Pruebe otra vez, más cerca del micrófono."));
                break;
            case ConsoleLink.VoiceOff:
                Listening(false, message.Value);
                break;
        }
    }

    /// <summary>El micrófono encendido (en el acento) o quieto, y lo que dice al lado: cómo va, un aviso o cómo se envía.</summary>
    void Listening(bool on, string? note = null)
    {
        _listening = on;
        _mic.Tag = on;
        _mic.Background = on ? _ink.Pill : Brushes.Transparent;
        _mic.Child = Icon(MicIcon, on ? _ink.Accent : _ink.Secondary, 17, 1.7);
        ToolTip.SetTip(_mic, on ? L.T("Terminar") : L.T("Hablar"));
        _hint.Text = note ?? SendHint;
        _hint.Foreground = on ? _ink.Accent : note is null ? _ink.Tertiary : _ink.Secondary;
    }

    void Ask(string type)
    {
        if (_chat is { } chat) Request?.Invoke(new ConsoleMessage { Type = type, Key = chat.Id });
    }

    void Act(string key) => Request?.Invoke(new ConsoleMessage { Type = ConsoleLink.Action, Key = key });

    // ── Piezas ──────────────────────────────────────────────────────────────────────────────

    static Viewbox Icon(string path, IBrush brush, double size, double thickness, bool fill = false) => new()
    {
        Width = size,
        Height = size,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Child = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(path),
            Stroke = fill ? null : brush,
            Fill = fill ? brush : null,
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Width = 24,
            Height = 24,
        },
    };

    /// <summary>Un botón redondo de 34 con un ícono; apagado, dice «próximamente».</summary>
    Border Round(string path, string name, Action onClick, bool fill = false, bool enabled = true)
    {
        var button = Ui.Press(Icon(path, _ink.Secondary, 17, fill ? 0 : 1.7, fill), enabled ? onClick : () => { },
            enabled ? (b, on) => b.Background = on || b.Tag is true ? _ink.Pill : Brushes.Transparent : null, name);
        button.Width = 34;
        button.Height = 34;
        button.CornerRadius = new CornerRadius(999);
        ToolTip.SetTip(button, enabled ? name : L.T("{0}: próximamente", name));
        if (!enabled)
        {
            button.Opacity = 0.45;
            button.Cursor = Cursor.Default;
            button.Focusable = false;
        }
        return button;
    }

    Border Pill(string text, IBrush background, IBrush foreground, Action onClick)
    {
        var pill = Ui.Press(Ui.Text(text, 13, foreground, FontWeight.SemiBold), onClick, null, text);
        pill.Background = background;
        pill.Height = 32;
        pill.Padding = new Thickness(14, 0);
        pill.CornerRadius = new CornerRadius(999);
        return pill;
    }

    static IBrush Translucent(IBrush brush, double opacity) =>
        brush is ISolidColorBrush solid ? new SolidColorBrush(solid.Color, opacity) : brush;
}

/// <summary>Colores sencillos para el código de las respuestas: palabras clave, textos entre comillas y comentarios.</summary>
static class CodeColors
{
    public enum Kind { Plain, Keyword, String, Comment }

    /// <summary>Las palabras clave más comunes de C#, JavaScript, TypeScript y Python.</summary>
    static readonly HashSet<string> Keywords =
    [
        "using", "var", "new", "return", "if", "else", "for", "foreach", "in", "while", "do", "class", "public", "private",
        "protected", "internal", "static", "void", "string", "int", "long", "bool", "double", "true", "false", "null",
        "async", "await", "const", "let", "function", "def", "import", "from", "as", "try", "catch", "finally", "throw",
        "switch", "case", "break", "continue", "this", "self", "None", "True", "False", "elif", "lambda", "yield",
        "interface", "struct", "enum", "namespace", "readonly", "sealed", "record", "export", "default", "typeof", "is",
        "not", "and", "or", "with", "pass", "raise", "except", "echo", "fi", "then", "SELECT", "FROM", "WHERE", "JOIN",
    ];

    /// <summary>Corta el código en trozos con su clase. Las comillas sin cerrar llegan hasta el final de la línea.</summary>
    public static List<(string Text, Kind Kind)> Tokens(string code)
    {
        var tokens = new List<(string, Kind)>();
        var plain = new System.Text.StringBuilder();
        void Flush()
        {
            if (plain.Length == 0) return;
            tokens.Add((plain.ToString(), Kind.Plain));
            plain.Clear();
        }
        var i = 0;
        while (i < code.Length)
        {
            var c = code[i];
            if (c == '/' && i + 1 < code.Length && code[i + 1] == '/' || c == '#' && (i == 0 || code[i - 1] is '\n' or ' ' or '\t'))
            {
                Flush();
                var end = code.IndexOf('\n', i);
                if (end < 0) end = code.Length;
                tokens.Add((code[i..end], Kind.Comment));
                i = end;
            }
            else if (c is '"' or '\'')
            {
                Flush();
                var end = i + 1;
                while (end < code.Length && code[end] != c && code[end] != '\n')
                    end += code[end] == '\\' && end + 1 < code.Length && code[end + 1] != '\n' ? 2 : 1;
                if (end < code.Length && code[end] == c) end++;
                tokens.Add((code[i..end], Kind.String));
                i = end;
            }
            else if (char.IsLetter(c) || c == '_')
            {
                var end = i;
                while (end < code.Length && (char.IsLetterOrDigit(code[end]) || code[end] == '_')) end++;
                var word = code[i..end];
                if (Keywords.Contains(word))
                {
                    Flush();
                    tokens.Add((word, Kind.Keyword));
                }
                else plain.Append(word);
                i = end;
            }
            else
            {
                plain.Append(c);
                i++;
            }
        }
        Flush();
        return tokens;
    }
}
