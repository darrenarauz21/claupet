namespace Claupet;

using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// La barra para pedir de la pizarra a pantalla completa: abajo, sin columna fija. Se le pide a una o varias sesiones de
/// la Terminal a la vez (cada una con su modelo y su color); lo seleccionado viaja como contexto. Arriba de la barra, una
/// tarjeta por sesión dice qué está haciendo y, al terminar, qué respondió; lo que dibujan aparece en la pizarra en vivo.
/// En la pizarra con su página, la barra la dibuja la página (ask.js) con lo que le manda AskState; aquí se atiende lo que
/// pide. En la mesa es de Avalonia. Donde la pizarra no tiene página (otro sistema, sin WebView2) es de solo lectura y no
/// lleva barra.
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>La barra y las tarjetas de arriba: 600 de ancho y, con la ventana angosta, de lado a lado (Stretch con tope se centra).</summary>
    readonly Border _askBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 16, 18), MaxWidth = 600 };
    /// <summary>La caja no se angosta de esto: su texto de ayuda se lee entero en una línea.</summary>
    const double AskInputMinWidth = 170;
    /// <summary>Lo de la Console que flota abajo a la derecha (los avisos de canvas): mientras se ve la barra, la página de la mesa le abre su hueco.</summary>
    Control? _floating;
    readonly TextBox _askInput = new();
    /// <summary>Las sesiones a las que se le pide en cada pizarra (por canvas): una o varias a la vez.</summary>
    readonly Dictionary<string, List<TerminalAgent>> _boardAgents = [];
    /// <summary>Las sesiones que se miran (sus cambios rehacen la barra).</summary>
    readonly HashSet<TerminalAgent> _askWatched = [];
    /// <summary>La respuesta que la persona ya cerró, por sesión (su último bloque): no vuelve a aparecer.</summary>
    readonly Dictionary<TerminalAgent, AgentBlock> _askDismissed = [];
    readonly DispatcherTimer _askTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    bool _askInit;

    void InitAsk()
    {
        _askInit = true;
        _askInput.AcceptsReturn = true;
        _askInput.TextWrapping = TextWrapping.Wrap;
        _askInput.MinHeight = 22;
        _askInput.MaxHeight = 120;
        _askInput.MinWidth = AskInputMinWidth;
        // Lo escrito se parte en líneas; el texto de ayuda no: va en una sola y, si no cabe, termina en «…».
        _askInput.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<TextBlock>("PART_Placeholder") is not { } placeholder) return;
            placeholder.TextWrapping = TextWrapping.NoWrap;
            placeholder.TextTrimming = TextTrimming.CharacterEllipsis;
        };
        _askInput.FontSize = 13.5;
        _askInput.BorderThickness = new Thickness(0);
        _askInput.Padding = new Thickness(2, 6);
        _askInput.VerticalContentAlignment = VerticalAlignment.Center;
        _askInput.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                e.Handled = true;
                SendAsk();
            }
        }, RoutingStrategies.Tunnel);
        _askTimer.Tick += (_, _) =>
        {
            _askTimer.Stop();
            RenderAsk();
        };
    }

    /// <summary>Las sesiones de esta pizarra: las elegidas que siguen abiertas; la primera vez, la ligada al canvas.</summary>
    List<CanvasSession> AskSessions(CanvasDoc doc)
    {
        if (_sessions is null) return [];
        var all = _sessions.List();
        if (!_boardAgents.TryGetValue(doc.Id, out var agents))
        {
            agents = Linked() is { } linked ? [linked.Agent] : [];
            _boardAgents[doc.Id] = agents;
        }
        agents.RemoveAll(a => all.All(s => s.Agent != a));
        return [.. all.Where(s => agents.Contains(s.Agent))];
    }

    void WatchAsk(IEnumerable<TerminalAgent> agents)
    {
        var next = agents.ToHashSet();
        foreach (var gone in _askWatched.Where(a => !next.Contains(a)).ToList())
        {
            gone.Changed -= OnAskChanged;
            _askWatched.Remove(gone);
        }
        foreach (var agent in next.Where(a => _askWatched.Add(a))) agent.Changed += OnAskChanged;
    }

    void OnAskChanged(IReadOnlyList<AgentBlock> changed)
    {
        // La pantalla de la mesa deja de brillar cuando ya nadie trabaja.
        if (_busyScreen is { } busy && _askWatched.All(a => !a.Transcript.Busy))
        {
            _busyScreen = null;
            PostDesk(new { t = "busy", id = busy, on = false });
        }
        if (!_askTimer.IsEnabled) _askTimer.Start();
    }

    void HideAsk()
    {
        WatchAsk([]);
        RemoveAskBox();
    }

    void RemoveAskBox()
    {
        _askBox.Child = null;
        _overlaysOn.Remove(_askBox);
        if (_floating is not null) _overlaysOn.Remove(_floating);
        if (_askBox.Parent is Panel panel) panel.Children.Remove(_askBox);
    }

    /// <summary>
    /// Lo de afuera que flota abajo a la derecha (los avisos de canvas de la Console). Mientras se ve la barra de la mesa, la
    /// página de la mesa (una ventana nativa) le abre su hueco: si no, lo taparía.
    /// </summary>
    public Control? OverAskBar
    {
        get => _floating;
        set
        {
            if (_floating is not null) _overlaysOn.Remove(_floating);
            _floating = value;
            if (value is not null && _askBox.Child is not null) _overlaysOn.Add(value);
        }
    }

    /// <summary>Dónde está la barra para pedir de Avalonia (con sus tarjetas), en coordenadas de relativeTo; null si no se ve.</summary>
    public Rect? AskBarBounds(Visual relativeTo) =>
        _askBox.Child is not null && _askBox.IsEffectivelyVisible && _askBox.TranslatePoint(default, relativeTo) is { } at
            ? new Rect(at, _askBox.Bounds.Size) : null;

    /// <summary>Vuelve a abrir los huecos de las páginas nativas (algo de afuera que flota encima cambió).</summary>
    public void Refit() => RefitPages();

    /// <summary>Algo de la ventana flota encima de Canvas (el box de extensiones) o dejó de hacerlo: sus páginas le dejan el hueco.</summary>
    public void Cover(Control over, bool on)
    {
        _overlaysOn.Remove(over);
        if (on) _overlaysOn.Add(over);
        RefitPages();
    }

    /// <summary>Lo que flota sobre las páginas nativas (para las pruebas).</summary>
    internal IReadOnlyList<Control> Overlays => _overlaysOn;

    /// <summary>
    /// La página de la pizarra que se ve entera, si está: ahí la barra la dibuja la página (una ventana nativa no deja ver
    /// lo de Avalonia encima sin abrirle un hueco).
    /// </summary>
    ICanvasLivePage? FullPage() => _live.TryGetValue(FullKey, out var page) && page.View.Parent == _boardArea ? page : null;

    /// <summary>Lo último que se le mandó a la página sobre la barra: no se le repite.</summary>
    string? _askPosted;

    /// <summary>Un id corto y fijo por sesión, para la página.</summary>
    readonly Dictionary<TerminalAgent, string> _agentIds = [];

    string AgentId(TerminalAgent agent)
    {
        if (!_agentIds.TryGetValue(agent, out var id)) _agentIds[agent] = id = "s" + (_agentIds.Count + 1);
        return id;
    }

    /// <summary>La sesión abierta con ese id (de la página), o null.</summary>
    CanvasSession? SessionOf(string? id) =>
        id is null || _sessions is null ? null : _sessions.List().FirstOrDefault(s => _agentIds.TryGetValue(s.Agent, out var known) && known == id);

    /// <summary>
    /// Lo que la barra de la página tiene que mostrar: a quién se le pide (y a quién más se le puede pedir) y qué hace cada
    /// sesión elegida.
    /// </summary>
    string AskState(List<CanvasSession> sessions)
    {
        var chosen = sessions.Select(s => s.Agent).ToHashSet();
        JsonObject Face(CanvasSession s) => new()
        {
            ["id"] = AgentId(s.Agent), ["name"] = s.Name, ["initial"] = Initial(s.Name), ["color"] = Hex(AuthorColor(s.Name)),
            ["folder"] = System.IO.Path.GetFileName(s.Folder.TrimEnd('\\', '/')),
        };
        var all = new JsonArray();
        foreach (var s in _sessions?.List() ?? [])
        {
            var face = Face(s);
            face["on"] = chosen.Contains(s.Agent);
            face["sub"] = face["folder"]!.GetValue<string>() + " · " + s.Title.ReplaceLineEndings(" ");
            all.Add(face);
        }
        var cards = new JsonArray();
        foreach (var s in sessions)
        {
            if (AskStatus(s) is not { } status) continue;
            var card = Face(s);
            card["status"] = status.Waiting ? "waiting" : status.Busy ? "busy" : "done";
            card["step"] = status.Step;
            card["reply"] = status.Reply;
            cards.Add(card);
        }
        return new JsonObject
        {
            ["t"] = "ask", ["visible"] = true,
            ["placeholder"] = sessions.Count switch
            {
                0 => L.T("Pídale algo a la IA sobre la pizarra…"),
                1 => L.T("Pídale algo a {0}…", sessions[0].Name),
                var n => L.T("Pídales algo a los {0}…", n),
            },
            ["chosen"] = new JsonArray([.. sessions.Select(s => (JsonNode)Face(s))]),
            ["all"] = all,
            ["sessions"] = cards,
        }.ToJsonString();
    }

    /// <summary>
    /// Dónde va la barra: la mesa que se ve, o la pizarra que se ve entera con su página (con su sección); null si ninguna.
    /// Una pizarra sin página es de solo lectura: lo pedido no se vería dibujar, así que no lleva barra. Con la pizarra
    /// apagada tampoco: se ve el aviso, sin barra.
    /// </summary>
    (CanvasDoc Doc, Panel Area, CanvasSection? Board)? AskTarget()
    {
        if (_past is not null || _sessions is null || ShowsBoardsOff()) return null;
        if (_mesa && _doc is { } desk) return (desk, _deskArea, null);
        if (FullBoard() is { } board && FullPage() is not null) return (board.Doc, _boardArea, board.Section);
        return null;
    }

    /// <summary>Rehace la barra (y las tarjetas de las sesiones) de la mesa o de la pizarra que se ve entera; sin ellas, la esconde.</summary>
    void RenderAsk()
    {
        if (AskTarget() is not { } target)
        {
            HideAsk();
            return;
        }
        var doc = target.Doc;
        var sessions = AskSessions(doc);
        WatchAsk(sessions.Select(s => s.Agent));
        if (target.Board is not null && FullPage() is { } page)
        {
            RemoveAskBox();
            var state = AskState(sessions);
            if (state == _askPosted) return;
            _askPosted = state;
            page.Post(state);
            return;
        }
        if (!_askInit) InitAsk();
        var typing = _askInput.IsFocused;
        var caret = _askInput.CaretIndex;

        var stack = new StackPanel { Spacing = 8 };
        foreach (var session in sessions)
            if (SessionCard(session) is { } card) stack.Children.Add(card);
        if (_barMicNote is { } note) stack.Children.Add(BarMicNote(note));
        stack.Children.Add(Composer(doc, target.Board, sessions));
        _askBox.Child = stack;
        if (_askBox.Parent != target.Area)
        {
            if (_askBox.Parent is Panel old) old.Children.Remove(_askBox);
            target.Area.Children.Add(_askBox);
        }
        if (!_overlaysOn.Contains(_askBox)) _overlaysOn.Add(_askBox);
        if (_floating is not null && !_overlaysOn.Contains(_floating)) _overlaysOn.Add(_floating);
        Dispatcher.UIThread.Post(RefitPages, DispatcherPriority.Background);
        if (typing) Dispatcher.UIThread.Post(() =>
        {
            _askInput.Focus();
            _askInput.CaretIndex = Math.Min(caret, _askInput.Text?.Length ?? 0);
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Qué hace una sesión: trabajando (con su paso), esperando permiso o, al terminar, lo que respondió a lo último que se
    /// le pidió. Null si no tiene nada que contar (o ya se cerró su respuesta).
    /// </summary>
    /// <summary>
    /// Qué cuenta una sesión sobre lo último que se le pidió: trabajando (con su paso), esperando permiso o lo que respondió.
    /// Null si no tiene nada que contar (o ya se cerró su respuesta).
    /// </summary>
    (bool Busy, bool Waiting, string? Step, string? Reply, AgentBlock Last)? AskStatus(CanvasSession session)
    {
        var blocks = session.Agent.Transcript.Blocks;
        var ask = -1;
        for (var i = blocks.Count - 1; i >= 0 && ask < 0; i--) if (blocks[i].Kind == AgentBlockKind.Ask) ask = i;
        if (ask < 0) return null;
        var after = blocks.Skip(ask + 1).ToList();
        var busy = session.Agent.Transcript.Busy;
        var waiting = after.LastOrDefault(b => b.Kind == AgentBlockKind.Permission && b.Answer is null);
        var step = after.LastOrDefault(b => b.Kind == AgentBlockKind.Step && b.State == StepState.Running);
        var said = after.LastOrDefault(b => b.Kind == AgentBlockKind.Say && b.Text.Trim().Length > 0);
        var last = blocks[^1];
        if (!busy && waiting is null && (said is null || _askDismissed.TryGetValue(session.Agent, out var closed) && closed == last)) return null;
        return (busy, waiting is not null, step is null ? null : StepName(step), busy ? null : said?.Text.Trim(), last);
    }

    Control? SessionCard(CanvasSession session)
    {
        if (AskStatus(session) is not { } status) return null;
        var (busy, last) = (status.Busy, status.Last);
        var waiting = status.Waiting;

        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
        var avatar = Avatar(session.Name, 20);
        avatar.CornerRadius = new CornerRadius(7);
        head.Children.Add(avatar);
        var name = Ui.Text(session.Name, 12.5, _ink.Text, FontWeight.SemiBold);
        name.Margin = new Thickness(8, 0, 8, 0);
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 1);
        head.Children.Add(name);
        var state = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (waiting)
        {
            state.Children.Add(Ui.Icon(Icons.Warn, _ink.Accent, 12));
            state.Children.Add(Ui.Text(L.T("Necesita su permiso"), 12, _ink.Accent));
        }
        else if (busy)
        {
            state.Children.Add(Spinner());
            state.Children.Add(Ui.Text(status.Step ?? L.T("Pensando…"), 12, _ink.Tertiary));
        }
        else state.Children.Add(Ui.Text(L.T("Listo"), 12, _ink.Tertiary));
        Grid.SetColumn(state, 2);
        head.Children.Add(state);
        Control action = waiting
            ? IconButton(Icons.Folder, L.T("Responder en la Terminal"), () => _sessions?.Reveal(session.Agent), size: 24, glyph: 12)
            : busy
                ? IconButton(Icons.Folder, L.T("Ver en la Terminal"), () => _sessions?.Reveal(session.Agent), size: 24, glyph: 12)
                : IconButton(Icons.Close, L.T("Cerrar"), () => { _askDismissed[session.Agent] = last; RenderAsk(); }, size: 24, glyph: 11);
        Grid.SetColumn(action, 3);
        head.Children.Add(action);

        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(head);
        if (status.Reply is { } reply)
        {
            var text = new SelectableTextBlock { Text = reply, FontSize = 13, Foreground = _ink.Secondary, TextWrapping = TextWrapping.Wrap, MaxHeight = 96, LineHeight = 19 };
            stack.Children.Add(text);
        }
        var card = new Border
        {
            Background = _ink.Raised, BorderBrush = _ink.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 9, 8, 10), BoxShadow = Shadow(soft: true), Child = stack,
        };
        return card;
    }

    /// <summary>
    /// La barra: a quién se le pide, lo seleccionado (en la pizarra, sus elementos; en la mesa, la pantalla o el elemento
    /// señalado, con el botón para señalar), la caja para escribir, el micrófono y enviar. board es null en la mesa.
    /// </summary>
    Control Composer(CanvasDoc doc, CanvasSection? board, List<CanvasSession> sessions)
    {
        // A quién: las caras de las sesiones elegidas y su nombre (o cuántas son).
        var who = new StackPanel { Orientation = Orientation.Horizontal, Spacing = -6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var session in sessions.Take(3))
        {
            var face = Avatar(session.Name, 22);
            face.CornerRadius = new CornerRadius(11);
            face.BorderBrush = _ink.Raised;
            face.BorderThickness = new Thickness(2);
            who.Children.Add(face);
        }
        if (sessions.Count == 0) who.Children.Add(new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = _ink.Pill, Child = Ui.Icon(Icons.Spark, _ink.Tertiary, 12) });
        var label = Ui.Text(sessions.Count switch
        {
            0 => L.T("Elegir agentes"),
            1 => sessions[0].Name,
            var n => L.T("{0} agentes", n),
        }, 12.5, _ink.Text, FontWeight.Medium);
        label.Margin = new Thickness(sessions.Count == 0 ? 8 : 14, 0, 4, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        // Un nombre de sesión largo no se come la barra: termina en «…» y el tooltip lo dice entero.
        label.MaxWidth = 140;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        var chipRow = new StackPanel { Orientation = Orientation.Horizontal };
        chipRow.Children.Add(who);
        chipRow.Children.Add(label);
        chipRow.Children.Add(Ui.Icon(Icons.Unfolded, _ink.Tertiary, 11));
        Border? chip = null;
        chip = Ui.Press(chipRow, () => AgentsMenu(chip!, doc), (b, on) => b.Background = on ? _ink.Hairline : _ink.Pill, L.T("A quién se le pide"));
        chip.Background = _ink.Pill;
        chip.Padding = new Thickness(6, 5, 10, 5);
        chip.CornerRadius = new CornerRadius(999);
        chip.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(chip, string.Join("\n", sessions.Select(s => $"{s.Name} · {s.Title.ReplaceLineEndings(" ")}")));

        // Lo que viaja con el pedido: lo seleccionado en la pizarra, o en la mesa el elemento señalado (o la pantalla).
        // DockPanel y no StackPanel: así la etiqueta se acorta (con «…») cuando la barra le da menos lugar.
        var extras = new DockPanel { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Border Tag(string icon, string text, string tip, Action? remove = null)
        {
            var tag = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            var glyph = Ui.Icon(icon, _ink.Accent, 12);
            glyph.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(glyph, Dock.Left);
            tag.Children.Add(glyph);
            if (remove is not null)
            {
                var x = Ui.Press(Ui.Icon(Icons.Close, _ink.Accent, 9), remove, null, L.T("Quitar"));
                x.Padding = new Thickness(2);
                x.Margin = new Thickness(4, 0, 0, 0);
                DockPanel.SetDock(x, Dock.Right);
                tag.Children.Add(x);
            }
            var label = Ui.Text(text, 12, _ink.Accent);
            label.MaxWidth = 160;
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.VerticalAlignment = VerticalAlignment.Center;
            tag.Children.Add(label);
            var border = new Border { Background = WithAlpha(_ink.Accent, 0x22), CornerRadius = new CornerRadius(999), Padding = new Thickness(9, 4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = tag };
            // El nombre entero va primero: la etiqueta puede estar cortada.
            ToolTip.SetTip(border, tip == text ? text : text + "\n" + tip);
            return border;
        }
        if (board is not null)
        {
            if (_boardSelection.TryGetValue(FullKey, out var selected) && selected.Count > 0)
                extras.Children.Add(Tag(Icons.Pointer, selected.Count == 1 ? L.T("1 elemento") : L.T("{0} elementos", selected.Count),
                    L.T("Va con el pedido: lo que tiene seleccionado en la pizarra")));
        }
        else
        {
            // Señalar un elemento de la pantalla (E), como antes en el chat de la mesa.
            var pick = IconButton(Icons.Pointer, L.T("Señalar un elemento") + " · E", () =>
            {
                _picking = !_picking;
                PostDesk(new { t = "pick", on = _picking });
                RenderAsk();
            }, size: 30, glyph: 14, on: _picking);
            pick.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(pick, Dock.Left);
            extras.Children.Add(pick);
            if (_picked is { } picked)
                extras.Children.Add(Tag(Icons.Pointer, picked.Element, picked.Path, () => { _picked = null; RenderAsk(); }));
            else if (_deskSel is { } screen && doc.Section(screen) is { } s)
                extras.Children.Add(Tag(Icons.Desk, CanvasDesk.Name(doc, s), L.T("Va con el pedido: la pantalla elegida")));
        }

        if (_askInput.Parent is Panel oldPanel) oldPanel.Children.Remove(_askInput);
        else if (_askInput.Parent is Decorator decorator) decorator.Child = null;
        _askInput.Watermark = sessions.Count > 1 ? L.T("Pídales algo a los {0}…", sessions.Count)
            : board is null ? L.T("Pídale un ajuste a la IA…") : L.T("Pídale algo a la IA sobre la pizarra…");
        _askInput.Foreground = _ink.Text;
        _askInput.CaretBrush = _ink.Accent;
        _askInput.Margin = new Thickness(10, 0, 8, 0);
        Plain(_askInput, _ink.Raised);

        // El micrófono, el mismo de la pizarra (ConsoleLink.BoardVoice): lo oído queda en la caja, sin enviarse.
        var mic = IconButton(Icons.Mic, _barListening ? L.T("Terminar") : L.T("Hablar"), () => Listen(MicTarget.Bar), size: 34, glyph: 16, on: _barListening);
        mic.VerticalAlignment = VerticalAlignment.Bottom;
        mic.Margin = new Thickness(0, 0, 4, 0);

        var send = Ui.Press(Ui.Icon(Icons.Send, Ink.On(_ink.Accent), 15, 2), SendAsk, (b, on) => b.Opacity = on ? 0.9 : 1, L.T("Enviar") + " · Enter");
        send.Width = 34;
        send.Height = 34;
        send.CornerRadius = new CornerRadius(17);
        send.Background = _ink.Accent;
        send.VerticalAlignment = VerticalAlignment.Bottom;
        ToolTip.SetTip(send, sessions.Count == 0 ? L.T("Abrir una sesión y enviar") : L.T("Enviar") + " · Enter");

        // La caja no baja de su ancho: si no cabe todo, se acorta lo que viaja y, si aun así no, la caja baja a su fila.
        var row = new AskBarRow(chip, extras.Children.Count > 0 ? extras : null, _askInput, mic, send);
        return new Border
        {
            Background = _ink.Raised, BorderBrush = _ink.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(24),
            Padding = new Thickness(6), BoxShadow = Shadow(), Child = row,
        };
    }

    /// <summary>Elegir a quién se le pide: varias sesiones a la vez, o una nueva para esta pizarra.</summary>
    void AgentsMenu(Control anchor, CanvasDoc doc)
    {
        if (_sessions is null) return;
        var list = new StackPanel { Spacing = 1, MinWidth = 280, MaxWidth = 320 };
        void Fill()
        {
            list.Children.Clear();
            var chosen = AskSessions(doc).Select(s => s.Agent).ToHashSet();
            list.Children.Add(new TextBlock { Text = L.T("Trabajan en esta pizarra"), FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = _ink.Tertiary, Margin = new Thickness(8, 4, 8, 4) });
            foreach (var session in _sessions.List())
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                var avatar = Avatar(session.Name, 24);
                avatar.CornerRadius = new CornerRadius(8);
                row.Children.Add(avatar);
                var text = new StackPanel { Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(Ui.Text(session.Name, 13, _ink.Text));
                var sub = Ui.Text(System.IO.Path.GetFileName(session.Folder.TrimEnd('\\', '/')) + " · " + session.Title.ReplaceLineEndings(" "), 11.5, _ink.Tertiary);
                sub.TextTrimming = TextTrimming.CharacterEllipsis;
                text.Children.Add(sub);
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                var on = chosen.Contains(session.Agent);
                var box = new Border
                {
                    Width = 18, Height = 18, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center,
                    Background = on ? _ink.Accent : Brushes.Transparent, BorderBrush = on ? _ink.Accent : _ink.Tertiary, BorderThickness = new Thickness(1.5),
                    Child = on ? Ui.Icon(Icons.Check, Ink.On(_ink.Accent), 12, 2.2) : null,
                };
                Grid.SetColumn(box, 2);
                row.Children.Add(box);
                var agent = session.Agent;
                var item = Ui.Press(row, () =>
                {
                    var agents = _boardAgents[doc.Id];
                    if (!agents.Remove(agent)) agents.Add(agent);
                    Fill();
                    RenderAsk();
                }, (b, hover) => b.Background = hover ? _ink.Pill : Brushes.Transparent, session.Name);
                item.Padding = new Thickness(8, 7);
                item.CornerRadius = new CornerRadius(9);
                list.Children.Add(item);
            }
            list.Children.Add(new Border { Height = 1, Background = _ink.Hairline, Margin = new Thickness(8, 4) });
            var plus = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            plus.Children.Add(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(8), Background = _ink.Pill, Child = Ui.Icon(Icons.Plus, _ink.Accent, 14) });
            plus.Children.Add(Ui.Text(L.T("Nueva sesión para esta pizarra"), 13, _ink.Text));
            var add = Ui.Press(plus, () =>
            {
                ClosePopover();
                if (_sessions.Open(doc.Folder) is { } session)
                {
                    _boardAgents[doc.Id].Add(session.Agent);
                    RenderAsk();
                }
                else Toast(L.T("No se pudo abrir la sesión"), Icons.Warn);
            }, (b, hover) => b.Background = hover ? _ink.Pill : Brushes.Transparent, L.T("Nueva sesión para esta pizarra"));
            add.Padding = new Thickness(8, 7);
            add.CornerRadius = new CornerRadius(9);
            list.Children.Add(add);
        }
        Fill();
        Popover(anchor, list, new Thickness(5), PlacementMode.Top);
    }

    /// <summary>Lo escrito en la barra de Avalonia (la de la mesa), a las sesiones.</summary>
    void SendAsk()
    {
        if (_askInput.Text?.Trim() is not { Length: > 0 } text || !SendAsk(text, null)) return;
        _askInput.Text = "";
        // Un aviso del micrófono (no entendió, falta la bandeja) ya no viene al caso; mientras escucha, sigue.
        if (!_barListening) _barMicNote = null;
        RenderAsk();
    }

    /// <summary>
    /// El pedido, a cada sesión elegida (sin ninguna, se abre una): con la pizarra, lo seleccionado, el lugar señalado (en
    /// unidades de la pizarra) y quiénes más trabajan. false si no se pudo mandar.
    /// </summary>
    bool SendAsk(string text, (double X, double Y, double W, double H)? place)
    {
        text = text.Trim();
        if (AskTarget() is not { } target || text.Length == 0) return false;
        var doc = target.Doc;
        var sessions = AskSessions(doc);
        if (sessions.Count == 0)
        {
            if (_sessions?.Open(doc.Folder) is not { } opened)
            {
                Toast(L.T("No se pudo abrir la sesión"), Icons.Warn);
                return false;
            }
            _boardAgents[doc.Id].Add(opened.Agent);
            sessions = [opened];
        }
        var selected = _boardSelection.TryGetValue(FullKey, out var ids) ? ids : [];
        // En la mesa: la pantalla (la del elemento señalado, o la elegida), que brilla mientras trabajan en ella.
        var screen = target.Board is null && (_picked?.Id ?? _deskSel) is { } screenId ? doc.Section(screenId) : null;
        foreach (var session in sessions)
        {
            var others = sessions.Where(s => s != session).Select(s => s.Name).ToList();
            session.Agent.Send(target.Board is { } board
                ? BoardTools.Prompt(doc, board, selected, others, text, place)
                : CanvasDesk.Prompt(doc, screen, _picked?.Element, _picked?.Path,
                    (others.Count > 0 ? L.T("(Trabajan a la vez en esta mesa: {0}. Repártanse las pantallas y no rehagan lo de otro.)", string.Join(", ", others)) + "\n" : "") + text));
            _askDismissed.Remove(session.Agent);
            // Deshacer lo suyo cubre desde aquí (con un margen: el reloj es el mismo, el servidor MCP es otro proceso).
            _askedAt[session.Agent] = DateTimeOffset.UtcNow.AddSeconds(-2);
        }
        if (screen is not null)
        {
            _busyScreen = screen.Id;
            PostDesk(new { t = "busy", id = screen.Id, on = true });
        }
        _picked = null;
        RenderAsk();
        return true;
    }

    /// <summary>El lugar señalado que viene en un mensaje de la página (place: x, y, width, height), o null.</summary>
    static (double X, double Y, double W, double H)? PlaceOf(JsonElement m)
    {
        if (!m.TryGetProperty("place", out var p) || p.ValueKind != JsonValueKind.Object) return null;
        double? Num(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d)
            ? Math.Clamp(d, -1e7, 1e7) : null;
        if (Num("x") is not { } x || Num("y") is not { } y) return null;
        return (x, y, Math.Max(0, Num("width") ?? 0), Math.Max(0, Num("height") ?? 0));
    }

    /// <summary>Lo que la barra de la página pide: enviar, elegir o abrir sesiones, verlas, detenerlas o cerrar su respuesta.</summary>
    void OnAskMessage(string type, JsonElement m)
    {
        string? Str(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (AskTarget() is not { Board: not null } target) return;
        var session = SessionOf(Str("id"));
        switch (type)
        {
            case "ask-send" when Str("text") is { } text:
                SendAsk(text, PlaceOf(m));
                break;
            case "ask-toggle" when session is not null:
                AskSessions(target.Doc);
                var agents = _boardAgents[target.Doc.Id];
                if (!agents.Remove(session.Agent)) agents.Add(session.Agent);
                RenderAsk();
                break;
            case "ask-new":
                AskSessions(target.Doc);
                if (_sessions?.Open(target.Doc.Folder) is { } opened)
                {
                    _boardAgents[target.Doc.Id].Add(opened.Agent);
                    RenderAsk();
                }
                else Toast(L.T("No se pudo abrir la sesión"), Icons.Warn);
                break;
            case "ask-reveal" when session is not null:
                _sessions?.Reveal(session.Agent);
                break;
            case "ask-stop" when session is not null:
                session.Agent.Interrupt();
                break;
            case "ask-dismiss" when session is not null && session.Agent.Transcript.Blocks.Count > 0:
                _askDismissed[session.Agent] = session.Agent.Transcript.Blocks[^1];
                RenderAsk();
                break;
        }
    }
}
