namespace Claupet;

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
/// </summary>
sealed partial class CanvasPane
{
    readonly Border _askBox = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 16, 18), MaxWidth = 620 };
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
        _askBox.Child = null;
        _overlaysOn.Remove(_askBox);
        if (_askBox.Parent is Panel panel) panel.Children.Remove(_askBox);
    }

    /// <summary>Dónde va la barra: la mesa que se ve, o la pizarra que se ve entera (con su sección); null si ninguna.</summary>
    (CanvasDoc Doc, Panel Area, CanvasSection? Board)? AskTarget()
    {
        if (_past is not null || _sessions is null) return null;
        if (_mesa && _doc is { } desk) return (desk, _deskArea, null);
        if (FullBoard() is { } board) return (board.Doc, _boardArea, board.Section);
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
        if (!_askInit) InitAsk();
        var doc = target.Doc;
        var sessions = AskSessions(doc);
        WatchAsk(sessions.Select(s => s.Agent));
        var typing = _askInput.IsFocused;
        var caret = _askInput.CaretIndex;

        var stack = new StackPanel { Spacing = 8 };
        foreach (var session in sessions)
            if (SessionCard(session) is { } card) stack.Children.Add(card);
        stack.Children.Add(Composer(doc, target.Board, sessions));
        _askBox.Child = stack;
        if (_askBox.Parent != target.Area)
        {
            if (_askBox.Parent is Panel old) old.Children.Remove(_askBox);
            target.Area.Children.Add(_askBox);
        }
        if (!_overlaysOn.Contains(_askBox)) _overlaysOn.Add(_askBox);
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
    Control? SessionCard(CanvasSession session)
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
        if (waiting is not null)
        {
            state.Children.Add(Glyph(CanvasIcons.Warn, _ink.Accent, 12));
            state.Children.Add(Ui.Text(L.T("Necesita su permiso"), 12, _ink.Accent));
        }
        else if (busy)
        {
            state.Children.Add(Spinner());
            state.Children.Add(Ui.Text(step is null ? L.T("Pensando…") : StepName(step), 12, _ink.Tertiary));
        }
        else state.Children.Add(Ui.Text(L.T("Listo"), 12, _ink.Tertiary));
        Grid.SetColumn(state, 2);
        head.Children.Add(state);
        Control action = waiting is not null
            ? IconButton(CanvasIcons.Folder, L.T("Responder en la Terminal"), () => _sessions?.Reveal(session.Agent), size: 24, glyph: 12)
            : busy
                ? IconButton(CanvasIcons.Folder, L.T("Ver en la Terminal"), () => _sessions?.Reveal(session.Agent), size: 24, glyph: 12)
                : IconButton(CanvasIcons.Close, L.T("Cerrar"), () => { _askDismissed[session.Agent] = last; RenderAsk(); }, size: 24, glyph: 11);
        Grid.SetColumn(action, 3);
        head.Children.Add(action);

        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(head);
        if (said is not null && !busy)
        {
            var text = new SelectableTextBlock { Text = said.Text.Trim(), FontSize = 13, Foreground = _ink.Secondary, TextWrapping = TextWrapping.Wrap, MaxHeight = 96, LineHeight = 19 };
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
    /// señalado, con el botón para señalar), la caja para escribir y enviar. board es null en la mesa.
    /// </summary>
    Control Composer(CanvasDoc doc, CanvasSection? board, List<CanvasSession> sessions)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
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
        if (sessions.Count == 0) who.Children.Add(new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = _ink.Pill, Child = Glyph(CanvasIcons.Spark, _ink.Tertiary, 12) });
        var label = Ui.Text(sessions.Count switch
        {
            0 => L.T("Elegir agentes"),
            1 => sessions[0].Name,
            var n => L.T("{0} agentes", n),
        }, 12.5, _ink.Text, FontWeight.Medium);
        label.Margin = new Thickness(sessions.Count == 0 ? 8 : 14, 0, 4, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        var chipRow = new StackPanel { Orientation = Orientation.Horizontal };
        chipRow.Children.Add(who);
        chipRow.Children.Add(label);
        chipRow.Children.Add(Glyph(DeskIcons.Chevron, _ink.Tertiary, 11));
        Border? chip = null;
        chip = Ui.Press(chipRow, () => AgentsMenu(chip!, doc), (b, on) => b.Background = on ? _ink.Hairline : _ink.Pill, L.T("A quién se le pide"));
        chip.Background = _ink.Pill;
        chip.Padding = new Thickness(6, 5, 10, 5);
        chip.CornerRadius = new CornerRadius(999);
        chip.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(chip, string.Join("\n", sessions.Select(s => $"{s.Name} · {s.Title.ReplaceLineEndings(" ")}")));
        row.Children.Add(chip);

        // Lo que viaja con el pedido: lo seleccionado en la pizarra, o en la mesa el elemento señalado (o la pantalla).
        var extras = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Border Tag(string icon, string text, string tip, Action? remove = null)
        {
            var tag = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            tag.Children.Add(Glyph(icon, _ink.Accent, 12));
            var label = Ui.Text(text, 12, _ink.Accent);
            label.MaxWidth = 160;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            tag.Children.Add(label);
            if (remove is not null)
            {
                var x = Ui.Press(Glyph(CanvasIcons.Close, _ink.Accent, 9), remove, null, L.T("Quitar"));
                x.Padding = new Thickness(2);
                tag.Children.Add(x);
            }
            var border = new Border { Background = WithAlpha(_ink.Accent, 0x22), CornerRadius = new CornerRadius(999), Padding = new Thickness(9, 4), VerticalAlignment = VerticalAlignment.Center, Child = tag };
            ToolTip.SetTip(border, tip);
            return border;
        }
        if (board is not null)
        {
            if (_boardSelection.TryGetValue(FullKey, out var selected) && selected.Count > 0)
                extras.Children.Add(Tag(DeskIcons.Pointer, selected.Count == 1 ? L.T("1 elemento") : L.T("{0} elementos", selected.Count),
                    L.T("Va con el pedido: lo que tiene seleccionado en la pizarra")));
        }
        else
        {
            // Señalar un elemento de la pantalla (E), como antes en el chat de la mesa.
            extras.Children.Add(IconButton(DeskIcons.Pointer, L.T("Señalar un elemento") + " · E", () =>
            {
                _picking = !_picking;
                PostDesk(new { t = "pick", on = _picking });
                RenderAsk();
            }, size: 30, glyph: 14, on: _picking));
            if (_picked is { } picked)
                extras.Children.Add(Tag(DeskIcons.Pointer, picked.Element, picked.Path, () => { _picked = null; RenderAsk(); }));
            else if (_deskSel is { } screen && doc.Section(screen) is { } s)
                extras.Children.Add(Tag(DeskIcons.Desk, CanvasDesk.Name(doc, s), L.T("Va con el pedido: la pantalla elegida")));
        }
        if (extras.Children.Count > 0)
        {
            Grid.SetColumn(extras, 1);
            row.Children.Add(extras);
        }

        if (_askInput.Parent is Panel oldPanel) oldPanel.Children.Remove(_askInput);
        else if (_askInput.Parent is Decorator decorator) decorator.Child = null;
        _askInput.Watermark = sessions.Count > 1 ? L.T("Pídales algo a los {0}…", sessions.Count)
            : board is null ? L.T("Pídale un ajuste a la IA…") : L.T("Pídale algo a la IA sobre la pizarra…");
        _askInput.Foreground = _ink.Text;
        _askInput.CaretBrush = _ink.Accent;
        _askInput.Margin = new Thickness(10, 0, 8, 0);
        Plain(_askInput, _ink.Raised);
        Grid.SetColumn(_askInput, 2);
        row.Children.Add(_askInput);

        var send = Ui.Press(Glyph(CanvasIcons.Send, Ink.On(_ink.Accent), 15, 2), SendAsk, (b, on) => b.Opacity = on ? 0.9 : 1, L.T("Enviar") + " · Enter");
        send.Width = 34;
        send.Height = 34;
        send.CornerRadius = new CornerRadius(17);
        send.Background = _ink.Accent;
        send.VerticalAlignment = VerticalAlignment.Bottom;
        ToolTip.SetTip(send, sessions.Count == 0 ? L.T("Abrir una sesión y enviar") : L.T("Enviar") + " · Enter");
        Grid.SetColumn(send, 3);
        row.Children.Add(send);

        return new Border
        {
            Width = 600, Background = _ink.Raised, BorderBrush = _ink.Hairline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(24),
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
                    Child = on ? Glyph(CanvasIcons.Check, Ink.On(_ink.Accent), 12, 2.2) : null,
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
            plus.Children.Add(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(8), Background = _ink.Pill, Child = Glyph(CanvasIcons.Plus, _ink.Accent, 14) });
            plus.Children.Add(Ui.Text(L.T("Nueva sesión para esta pizarra"), 13, _ink.Text));
            var add = Ui.Press(plus, () =>
            {
                ClosePopover();
                if (_sessions.Open(doc.Folder) is { } session)
                {
                    _boardAgents[doc.Id].Add(session.Agent);
                    RenderAsk();
                }
                else Toast(L.T("No se pudo abrir la sesión"), CanvasIcons.Warn);
            }, (b, hover) => b.Background = hover ? _ink.Pill : Brushes.Transparent, L.T("Nueva sesión para esta pizarra"));
            add.Padding = new Thickness(8, 7);
            add.CornerRadius = new CornerRadius(9);
            list.Children.Add(add);
        }
        Fill();
        Popover(anchor, list, new Thickness(5), PlacementMode.Top);
    }

    /// <summary>El pedido, a cada sesión elegida (sin ninguna, se abre una): con la pizarra, lo seleccionado y quiénes más trabajan.</summary>
    void SendAsk()
    {
        if (AskTarget() is not { } target || _askInput.Text?.Trim() is not { Length: > 0 } text) return;
        var doc = target.Doc;
        var sessions = AskSessions(doc);
        if (sessions.Count == 0)
        {
            if (_sessions?.Open(doc.Folder) is not { } opened)
            {
                Toast(L.T("No se pudo abrir la sesión"), CanvasIcons.Warn);
                return;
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
                ? BoardTools.Prompt(doc, board, selected, others, text)
                : CanvasDesk.Prompt(doc, screen, _picked?.Element, _picked?.Path,
                    (others.Count > 0 ? L.T("(Trabajan a la vez en esta mesa: {0}. Repártanse las pantallas y no rehagan lo de otro.)", string.Join(", ", others)) + "\n" : "") + text));
            _askDismissed.Remove(session.Agent);
        }
        if (screen is not null)
        {
            _busyScreen = screen.Id;
            PostDesk(new { t = "busy", id = screen.Id, on = true });
        }
        _picked = null;
        _askInput.Text = "";
        RenderAsk();
    }
}
