namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// La sesión de un agente, como en el diseño: arriba la carpeta y la rama, el contexto usado (una barra), interrumpir, el
/// panel y cerrar; en el medio, los bloques separados por una línea fina (lo pedido, lo que respondió y lo que hizo, los
/// permisos con botones de texto, las tareas en una línea); abajo, una caja de una línea con la cuenta, el modelo y el
/// esfuerzo, y los permisos. Todo el texto se puede seleccionar y copiar (Ctrl+C o clic derecho), y lo pedido y cada
/// respuesta tienen su botón de copiar al pasar el mouse.
/// </summary>
sealed partial class TerminalPane
{
    const string PauseBars = "M8.5,6 V18 M15.5,6 V18";

    /// <summary>Las listas de tareas abiertas (por omisión se ven en una línea: la que se hace y cuántas van).</summary>
    readonly HashSet<AgentBlock> _todoOpen = [];

    // ── Arriba ──────────────────────────────────────────────────────────────────────────────

    Control SessionHeader(Tab tab)
    {
        // La carpeta y la rama se achican (la rama se corta con «…») para que el contexto y los botones siempre quepan.
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto"), Margin = new Thickness(16, 0, 8, 0) };
        var where = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,*,Auto"), VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        var folder = Ui.Icon(Icons.FileFolder, _ink.Tertiary, 13, 1.8);
        folder.Margin = new Thickness(0, 0, 5, 0);
        where.Children.Add(folder);
        var project = Ui.Text(tab.Project, 12.5, _ink.Text, FontWeight.Medium, Mono);
        project.TextTrimming = TextTrimming.CharacterEllipsis;
        project.MaxWidth = 180;
        project.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(project, 1);
        where.Children.Add(project);
        if (tab.Branch is { } branch)
        {
            var sep = Ui.Text("/", 12.5, _ink.Track);
            sep.Margin = new Thickness(6, 0);
            sep.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(sep, 2);
            where.Children.Add(sep);
            var icon = Ui.Icon(BranchIcon, _ink.Tertiary, 13, 1.8);
            icon.Margin = new Thickness(0, 0, 5, 0);
            Grid.SetColumn(icon, 3);
            where.Children.Add(icon);
            var name = Ui.Text(branch, 12.5, _ink.Secondary, family: Mono);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(name, branch);
            Grid.SetColumn(name, 4);
            where.Children.Add(name);
        }
        var after = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(after, 5);
        where.Children.Add(after);
        if (tab.OwnWorktree)
        {
            // Trabaja en su propio worktree, desde la rama principal: su carpeta no es la del proyecto.
            var mark = new Border
            {
                Background = _ink.Pill,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 1),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.Text(L.T("worktree"), 11, _ink.Tertiary),
            };
            ToolTip.SetTip(mark, L.T("Su propio worktree, desde la rama principal: {0}", tab.Agent.Options.Folder));
            after.Children.Add(mark);
        }
        if (_git.TryGetValue(tab.Agent.Options.Folder, out var git) && git.Status is { } status)
        {
            var summary = Ui.Text(status.Summary, 11.5, _ink.Tertiary, family: Mono);
            summary.Margin = new Thickness(6, 0, 0, 0);
            summary.VerticalAlignment = VerticalAlignment.Center;
            after.Children.Add(summary);
        }
        ToolTip.SetTip(where, tab.Agent.Options.Folder);
        bar.Children.Add(where);

        // El contexto usado: una barra corta con su porcentaje.
        _context = Ui.Text("", 12, _ink.Secondary);
        _context.VerticalAlignment = VerticalAlignment.Center;
        _contextFill = new Border { Background = _ink.Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var track = new Border { Width = 44, Height = 4, CornerRadius = new CornerRadius(2), Background = _ink.Track, ClipToBounds = true, Child = _contextFill, VerticalAlignment = VerticalAlignment.Center };
        var context = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
        context.Children.Add(Ui.Text(L.T("contexto"), 12, _ink.Secondary));
        context.Children.Add(track);
        context.Children.Add(_context);
        _contextBox = context;
        // Lo que corre en cualquier pestaña, junto (TerminalPane.InFlight.cs), y el contexto de esta.
        var running = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { InFlightCapsule(), context } };
        Grid.SetColumn(running, 1);
        bar.Children.Add(running);
        _interrupt = Small(Round(PauseBars, L.T("Interrumpir (Esc)"), () => tab.Agent.Interrupt()));
        Grid.SetColumn(_interrupt, 2);
        bar.Children.Add(_interrupt);
        var panel = Small(Round(PanelIcon, L.T("Ramas, cambios y procesos"), ToggleSide));
        Grid.SetColumn(panel, 3);
        bar.Children.Add(panel);
        var close = Small(Round(Icons.Cross, L.T("Cerrar la pestaña"), () => RequestClose(tab)));
        Grid.SetColumn(close, 4);
        bar.Children.Add(close);
        return bar;
    }

    /// <summary>El contexto usado (y el uso de la cuenta, al pasar el mouse) e Interrumpir mientras trabaja.</summary>
    void PaintStatus()
    {
        if (_current is not { } tab) return;
        var t = tab.Agent.Transcript;
        _contextBox.IsVisible = t.ContextPercent is not null;
        if (t.ContextPercent is { } context)
        {
            _context.Text = t.Compacting ? L.T("compactando") : L.T("{0:0} %", context);
            _contextFill.Width = 44 * Math.Clamp(context / 100, 0, 1);
            ToolTip.SetTip(_contextBox, t.FiveHour is { } five
                ? L.T("Contexto usado de esta sesión · la cuenta lleva {0:0} % de su sesión de 5 horas", five)
                : L.T("Contexto usado de esta sesión"));
        }
        _interrupt.IsVisible = t.Busy && tab.Agent.Running;
        _send.Opacity = tab.Agent.Running ? 1 : 0.45;
        _ended.IsVisible = tab.Shell?.Ended ?? tab.Agent.Ended;
    }

    // ── Abajo ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// La caja de abajo es una sola para todas las pestañas y cada una la acomoda a su manera: antes de ponerla en otra se
    /// le quita lo que le dejó la anterior. La de un shell la pone en la columna 1, que en la de Claude Code es la de la
    /// cuenta y el modelo, y la caja quedaba encima de ellos; la de Claude Code, angosta, la deja ocupando tres columnas.
    /// </summary>
    void ResetInput()
    {
        foreach (var property in new AvaloniaProperty[]
            { Grid.RowProperty, Grid.ColumnProperty, Grid.RowSpanProperty, Grid.ColumnSpanProperty, MarginProperty, MinWidthProperty, VerticalAlignmentProperty })
            _input.ClearValue(property);
        _arrangeComposer = null;
    }

    /// <summary>Vuelve a acomodar la caja de la pestaña de un agente según lo escrito (la de un shell no tiene).</summary>
    Action? _arrangeComposer;

    /// <summary>Lo que ocupa lo escrito en una sola línea, con la letra de la caja.</summary>
    double TextWidth(string text) => text.Length == 0 ? 0
        : new Avalonia.Media.TextFormatting.TextLayout(text, new Typeface(_input.FontFamily, _input.FontStyle, _input.FontWeight), _input.FontSize, null)
            .WidthIncludingTrailingWhitespace;

    /// <summary>Para las pruebas: si la cuenta, el modelo y el envío están en la barra de abajo (y no al lado de lo escrito).</summary>
    internal bool ComposerStacked { get; private set; }

    Control Composer(Tab tab)
    {
        var agent = tab.Agent;
        var claude = agent.Options.Kind == AgentKinds.Claude;
        ResetInput();
        _input.AcceptsReturn = true;
        _input.TextWrapping = TextWrapping.Wrap;
        _input.MinHeight = 22;
        _input.MaxHeight = 180;
        Plain(_input);
        _input.FontFamily = Ink.Sans;
        _input.FontSize = 13.5;
        _input.PlaceholderText = L.T("Escriba a {0}…", AgentKinds.Label(agent.Options.Kind));
        _input.VerticalAlignment = VerticalAlignment.Center;
        _input.Margin = new Thickness(8, 0, 4, 0);
        Ui.AutomationName(_input, L.T("Mensaje para {0}", AgentKinds.Label(agent.Options.Kind)));
        // Las teclas, al pasar el cursor por la caja (no una línea más debajo).
        ToolTip.SetTip(_input, L.T("Intro envía · Mayús+Intro, otra línea · Esc interrumpe"));

        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), MinHeight = 34 };
        _input.MinWidth = 160;
        line.Children.Add(_input);

        // La cuenta (cambiarla sigue la conversación con esa cuenta), el modelo con el esfuerzo y los permisos: se tocan para cambiarlos.
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        if (claude)
        {
            var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = Added, VerticalAlignment = VerticalAlignment.Center };
            Border? account = null;
            account = Pick(tab.Account, () => AccountMenu(account!, tab), dot);
            ToolTip.SetTip(account, L.T("La cuenta de esta pestaña. Elija otra para seguir esta misma conversación con ella."));
            chips.Children.Add(account);
        }
        else chips.Children.Add(Pick(AgentKinds.Label(agent.Options.Kind), null));
        // El especialista con que trabaja esta misma sesión (TerminalPane.Specialists.cs).
        chips.Children.Add(RoleChip(tab));
        TextBlock? modelText = null;
        Border? model = null;
        model = Pick(ModelAndEffort(tab), () => ModelMenu(model!, tab, () => modelText!.Text = ModelAndEffort(tab)));
        modelText = model.Child is StackPanel { Children: [.., TextBlock label] } ? label : null;
        _modelText = modelText;
        ToolTip.SetTip(model, L.T("El modelo y el esfuerzo de esta pestaña: valen desde el turno siguiente."));
        chips.Children.Add(model);
        _modeText = null;
        // OpenCode no tiene modos de permiso como Claude Code, Codex, Gemini o Copilot: lo que anuncia por ACP
        // (build, plan) son sus agentes, así que aquí no se ofrece el selector.
        if (agent.Driver.Modes.Count > 0 && agent.Options.Kind != AgentKinds.OpenCode)
        {
            TextBlock? modeText = null;
            Border? modeChip = null;
            var followable = agent.Options.Kind == AgentKinds.Claude;
            modeChip = Pick(ModeText(tab), () =>
            {
                var current = agent.Transcript.PermissionMode ?? agent.Options.PermissionMode ?? "default";
                var modes = agent.Driver.Modes.Select(m => new DropList.Entry(m, ModeLabel(m), !tab.FollowsSession && m == current));
                DropList.Show(modeChip!, _ink,
                    (followable ? modes.Prepend(new DropList.Entry(SessionModeChoice, L.T("el de la sesión"), tab.FollowsSession)) : modes).ToList(), picked =>
                    {
                        if (picked is null) return;
                        tab.FollowsSession = picked == SessionModeChoice;
                        // Volver a la sesión es volver al modo con el que abrió; si aún no abrió, ya es ese.
                        var send = tab.FollowsSession ? agent.Transcript.SessionMode : picked;
                        if (send is not null) agent.SetPermissionMode(send);
                        modeText!.Text = tab.FollowsSession && send is not null ? $"{L.T("de la sesión")} · {ModeLabel(send)}"
                            : tab.FollowsSession ? L.T("el de la sesión") : ModeLabel(picked);
                    });
            });
            modeText = modeChip.Child is StackPanel { Children: [.., TextBlock text] } ? text : null;
            _modeText = modeText;
            ToolTip.SetTip(modeChip, L.T("Los permisos de esta pestaña"));
            chips.Children.Add(modeChip);
        }
        Grid.SetColumn(chips, 1);
        line.Children.Add(chips);
        var hint = Ui.Text(L.T("Intro envía"), 11.5, _ink.Tertiary);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new Thickness(6, 0, 4, 0);
        Grid.SetColumn(hint, 2);
        line.Children.Add(hint);
        var arrow = Ui.Icon(Icons.Send, _ink.Tertiary, 15, 2);
        _send = Ui.Press(arrow, Submit, (b, on) =>
        {
            b.Background = on ? _ink.Pill : Brushes.Transparent;
            ((Avalonia.Controls.Shapes.Path)arrow.Child!).Stroke = on ? _ink.Accent : _ink.Tertiary;
        }, L.T("Enviar"));
        _send.Width = 30;
        _send.Height = 30;
        _send.CornerRadius = new CornerRadius(9);
        _send.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(_send, L.T("Enviar (Intro)"));
        Grid.SetColumn(_send, 3);
        line.Children.Add(_send);

        // Lo escrito en una línea: todo en una fila. Con más de una (o angosta, con el panel de la derecha abierto o una
        // ventana chica), lo escrito ocupa todo el ancho y la cuenta, el modelo, los permisos y el envío bajan a una barra
        // debajo, como en un chat: antes quedaban flotando a media altura de un texto largo y le quitaban ancho. Con un
        // margen, para que no salte de un lado al otro justo en el borde de la línea.
        double width = 0;
        (bool Stacked, bool Narrow)? applied = null;
        void Arrange()
        {
            var narrow = width < 600;
            var text = _input.Text ?? "";
            bool stacked;
            if (narrow || text.Contains('\n') || text.Length > 400) stacked = true;
            else
            {
                // Lo que queda para escribir al lado de los botones (la caja tiene 6 de cada lado y lo escrito, 12 de margen).
                var room = width - 12 - 12 - chips.DesiredSize.Width - hint.DesiredSize.Width - _send.Width;
                var needed = TextWidth(text) + 8;
                stacked = ComposerStacked ? needed > room - 24 : needed > room;
            }
            ComposerStacked = stacked;
            if (applied == (stacked, narrow)) return;
            applied = (stacked, narrow);
            Grid.SetColumnSpan(_input, stacked ? 4 : 1);
            _input.Margin = stacked ? new Thickness(8, 4, 4, 2) : new Thickness(8, 0, 4, 0);
            Grid.SetRow(chips, stacked ? 1 : 0);
            Grid.SetColumn(chips, stacked ? 0 : 1);
            chips.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            chips.Margin = stacked ? new Thickness(2, 2, 0, 0) : default;
            Grid.SetRow(hint, stacked ? 1 : 0);
            hint.IsVisible = !narrow;
            Grid.SetRow(_send, stacked ? 1 : 0);
        }
        var card = new Card(_ink, 12)
        {
            Margin = new Thickness(12, 0, 12, 12),
            Padding = new Thickness(6, 4),
            MinHeight = 42,
            Child = line,
        };
        card.SizeChanged += (_, e) =>
        {
            width = e.NewSize.Width;
            Arrange();
        };
        _arrangeComposer = Arrange;
        var resumable = agent.Transcript.SessionId is not null || agent.Options.Resume is not null;
        _ended = EndedBar(agent.Paused
                ? tab.Hibernated
                    ? L.T("En pausa por estar quieta: se retoma al abrirla.")
                    : L.T("En pausa desde que se cerró Claupet Console: lo que escriba no llega hasta retomarla.")
                : L.T("Esta sesión terminó: lo que escriba no llega hasta retomarla."),
            claude && resumable ? L.T("Retomar la sesión") : L.T("Abrir de nuevo"), () => Reopen(tab));
        _ended.IsVisible = agent.Ended;
        width = Bounds.Width > 0 ? Bounds.Width - InsideSideWidth - 24 : 800;
        Arrange();
        var holder = new StackPanel();
        holder.Children.Add(_ended);
        // Arriba de la caja: cuándo se le pedirá que siga después del límite de uso, las corridas de los especialistas que
        // llamó esta pestaña, lo traído de otras sesiones para su próximo pedido y la lista de @ o # mientras se escribe.
        foreach (var bar in new Control[] { _limitBar, _runsBar, _contextBar, _mentionBar })
        {
            if (bar.Parent is Panel old) old.Children.Remove(bar);
            holder.Children.Add(bar);
        }
        WatchRuns();
        WatchInbox();
        DrawLimit();
        DrawRuns();
        DrawContext();
        HideMentions();
        holder.Children.Add(card);
        return holder;
    }

    /// <summary>Una etiqueta fija (la terminal de la caja de un shell).</summary>
    Control Chip(string text)
    {
        var label = Ui.Text(text, 11.5, _ink.Secondary);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.MaxWidth = 220;
        return new Border { Background = _ink.Pill, CornerRadius = new CornerRadius(999), Padding = new Thickness(9, 2), Child = label };
    }

    /// <summary>«Opus 5.5 · alto»: el modelo que contestó (o el elegido) y el esfuerzo.</summary>
    static string ModelAndEffort(Tab tab)
    {
        var model = tab.Agent.Transcript.Model is { } used ? Format.ModelChoice(used)
            : tab.Agent.Options.Model is { } chosen ? Format.ModelChoice(chosen)
            : L.T("modelo por defecto");
        return tab.Agent.Effort is { } effort ? $"{model} · {EffortLabel(effort)}" : model;
    }

    /// <summary>Una etiqueta de la caja: texto chico que se resalta al pasar el mouse y, si hace algo, abre su lista.</summary>
    Border Pick(string text, Action? onClick, Control? lead = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (lead is not null) row.Children.Add(lead);
        var label = Ui.Text(text, 12, _ink.Secondary);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.MaxWidth = 180;
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);
        var chip = onClick is null
            ? new Border { Child = row }
            : Ui.Press(row, onClick, (b, on) =>
            {
                b.Background = on ? _ink.Pill : Brushes.Transparent;
                label.Foreground = on ? _ink.Text : _ink.Secondary;
            }, text);
        chip.Height = 24;
        chip.Padding = new Thickness(7, 0);
        chip.CornerRadius = new CornerRadius(7);
        chip.VerticalAlignment = VerticalAlignment.Center;
        return chip;
    }

    /// <summary>
    /// La cuenta de la pestaña: con otra, la misma conversación sigue con esa cuenta (se pasa a su carpeta y se retoma en
    /// esta misma pestaña), por ejemplo cuando esta llegó a su límite. Sin conversación todavía, abre una pestaña nueva.
    /// </summary>
    void AccountMenu(Control anchor, Tab tab)
    {
        var accounts = Accounts();
        if (accounts.Count == 0) return;
        var current = tab.Agent.Options.ConfigDir;
        DropList.Show(anchor, _ink, accounts.Select(a => new DropList.Entry(a.ConfigDir,
            $"{a.Label} · {AssistantAccounts.StatusOf(a, new Dictionary<string, UsageSnapshot>()).Text}",
            global::Claupet.Account.SamePath(a.ConfigDir, current ?? ""))).ToList(), picked =>
            {
                if (picked is null || global::Claupet.Account.SamePath(picked, current ?? "")) return;
                var account = accounts.First(a => a.ConfigDir == picked);
                if ((tab.Agent.Transcript.SessionId ?? tab.Agent.Options.Resume) is not { } id)
                {
                    OpenAgent(AgentKinds.Claude, tab.Agent.Options.Folder, account, tab.Agent.Options.Model, tab.Agent.Effort);
                    return;
                }
                ContinueWith(tab, account, id);
            });
    }

    /// <summary>Sigue la conversación de la pestaña con otra cuenta, en su lugar. Mientras trabaja, no: se cortaría a medias.</summary>
    void ContinueWith(Tab tab, global::Claupet.Account account, string id)
    {
        var t = tab.Agent.Transcript;
        if (t.Busy && tab.Agent.Running)
        {
            t.Notice(L.T("Espere a que termine este turno (o interrúmpalo) para seguir con «{0}».", account.Label));
            return;
        }
        var o = tab.Agent.Options;
        if (ClaudeHistory.CopySession(o.ConfigDir ?? global::Claupet.Account.DefaultDir, account.ConfigDir, o.Folder, id) is not { } past)
        {
            t.Notice(L.T("No se pudo pasar la conversación a «{0}».", account.Label));
            return;
        }
        var options = new AgentOptions(o.Folder, account.ConfigDir, o.Model, tab.Agent.Effort ?? o.Effort,
            tab.FollowsSession ? null : t.PermissionMode ?? o.PermissionMode, AgentKinds.Claude, id, o.Specialist);
        var draft = _input.Text ?? "";
        StartResumed(options, account.Label, past, opened =>
        {
            ReplaceEnded(tab, opened, draft);
            opened.Agent.Transcript.Notice(L.T("Sigue con la cuenta «{0}»: es la misma conversación.", account.Label));
        });
    }

    /// <summary>Desde cuántos modelos el menú lleva buscador (OpenCode anuncia decenas).</summary>
    const int ModelSearchFrom = 12;

    /// <summary>
    /// El modelo y el esfuerzo de la pestaña, en botones; valen desde el turno siguiente. Los modelos van agrupados por su
    /// proveedor («opencode/…», sin repetirlo en cada botón) y se desplazan dentro del menú, que nunca pasa del borde de
    /// la ventana; si son muchos, llevan buscador. El esfuerzo queda siempre a la vista, abajo.
    /// </summary>
    void ModelMenu(Control anchor, Tab tab, Action changed)
    {
        var agent = tab.Agent;
        var driver = agent.Driver;
        var choices = driver.Models;
        if (choices.Count == 0 && driver.Efforts.Count == 0) return;
        var menu = new DockPanel();
        var paints = new List<Action>();
        Control? focus = null;
        Border? current = null;
        // Los de ACP traen el ID tal cual («opencode/claude-opus-5-5»); Claude Code, el modelo al que fue el alias elegido.
        string? model = ClaudeModels.ChoiceFor(agent.Transcript.Model, choices, agent.Options.Model, agent.Transcript.Offered ?? ClaudeModels.Known);

        void Paint()
        {
            foreach (var paint in paints) paint();
            changed();
        }

        void Choose(string? value)
        {
            model = value;
            agent.SetModel(value);
            Paint();
        }

        if (choices.Count > 0)
        {
            var head = new StackPanel { Spacing = 1 };
            head.Children.Add(MenuLabel(L.T("Modelo")));
            DockPanel.SetDock(head, Avalonia.Controls.Dock.Top);
            menu.Children.Add(head);

            var list = new StackPanel { Spacing = 1 };
            var chips = new List<(Border Chip, string Value, string Label)>();
            var groups = new List<(Control Group, WrapPanel Row)>();
            foreach (var (provider, ids) in ModelGroups(choices.Prepend("")))
            {
                var group = new StackPanel { Spacing = 1 };
                if (provider is not null) group.Children.Add(MenuLabel(provider));
                var row = MenuChips();
                foreach (var id in ids)
                {
                    var value = id.Length == 0 ? null : id;
                    var label = value is null ? L.T("por defecto")
                        : Format.ModelChoice(provider is null ? value : value[(provider.Length + 1)..]);
                    var chip = ChoiceChip(label, () => Choose(value));
                    if (value is not null && label != value) ToolTip.SetTip(chip, value);
                    paints.Add(() => PaintChip(chip, model == value));
                    if (model == value) current = chip;
                    chips.Add((chip, id, label));
                    row.Children.Add(chip);
                }
                group.Children.Add(row);
                groups.Add((group, row));
                list.Children.Add(group);
            }
            var none = Ui.Text(L.T("Ningún modelo coincide"), 12.5, _ink.Tertiary);
            none.Margin = new Thickness(10, 2, 10, 8);
            none.IsVisible = false;
            list.Children.Add(none);

            if (choices.Count > ModelSearchFrom)
            {
                var box = new TextBox { PlaceholderText = L.T("Buscar modelo"), MinHeight = 0 };
                Plain(box);
                box.FontFamily = Ink.Sans;
                box.FontSize = 12.5;
                box.Padding = new Thickness(30, 6, 8, 6);
                Ui.AutomationName(box, L.T("Buscar modelo"));
                var field = new Panel { Margin = new Thickness(6, 0, 6, 6) };
                field.Children.Add(new Border { Background = _ink.Pill, CornerRadius = new CornerRadius(9) });
                field.Children.Add(box);
                var lens = Ui.Icon(Icons.Search, _ink.Tertiary, 13, 1.8);
                lens.HorizontalAlignment = HorizontalAlignment.Left;
                lens.Margin = new Thickness(10, 0, 0, 0);
                lens.IsHitTestVisible = false;
                field.Children.Add(lens);
                head.Children.Add(field);
                // Cada palabra tiene que estar en el ID o en el nombre que se ve: «gpt 5.5», «claude opus».
                box.TextChanged += (_, _) =>
                {
                    var words = (box.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    foreach (var (chip, value, label) in chips)
                        chip.IsVisible = words.All(w => value.Contains(w, StringComparison.OrdinalIgnoreCase)
                            || label.Contains(w, StringComparison.OrdinalIgnoreCase));
                    foreach (var (group, row) in groups) group.IsVisible = row.Children.Any(c => c.IsVisible);
                    none.IsVisible = !chips.Any(c => c.Chip.IsVisible);
                };
                // Intro elige el primero que queda.
                box.AddHandler(KeyDownEvent, (_, e) =>
                {
                    if (e.Key != Key.Enter || chips.FirstOrDefault(c => c.Chip.IsVisible) is not { Chip: not null } first) return;
                    e.Handled = true;
                    Choose(first.Value.Length == 0 ? null : first.Value);
                }, RoutingStrategies.Tunnel);
                focus = box;
            }

            // Lo que no cabe se desplaza aquí: el título, el buscador y el esfuerzo no se mueven.
            var scroll = new ScrollViewer
            {
                Content = list,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            if (driver.Efforts.Count > 0) menu.Children.Add(EffortChoices(agent, paints, Paint));
            menu.Children.Add(scroll);
        }
        else menu.Children.Add(EffortChoices(agent, paints, Paint));

        foreach (var paint in paints) paint();
        Floating(anchor, menu, choices.Count > ModelSearchFrom ? 360 : 300, focus);
        if (current is not null) Dispatcher.UIThread.Post(() => current.BringIntoView(), DispatcherPriority.Loaded);
    }

    /// <summary>Los esfuerzos del agente, abajo del menú del modelo.</summary>
    Control EffortChoices(TerminalAgent agent, List<Action> paints, Action changed)
    {
        var section = new StackPanel { Spacing = 1 };
        section.Children.Add(MenuLabel(L.T("Esfuerzo")));
        var row = MenuChips();
        foreach (var e in agent.Driver.Efforts)
        {
            var chip = ChoiceChip(EffortLabel(e), () =>
            {
                agent.SetEffort(e);
                changed();
            });
            paints.Add(() => PaintChip(chip, agent.Effort == e));
            row.Children.Add(chip);
        }
        section.Children.Add(row);
        DockPanel.SetDock(section, Avalonia.Controls.Dock.Bottom);
        return section;
    }

    /// <summary>
    /// Los modelos por proveedor, en el orden en que llegan: «opencode/gpt-5.5» va con los de «opencode» y los que no
    /// llevan proveedor (los alias de Claude Code, «por defecto»), en un grupo sin título.
    /// </summary>
    internal static IReadOnlyList<(string? Provider, IReadOnlyList<string> Models)> ModelGroups(IEnumerable<string> models)
    {
        var groups = new List<(string? Provider, List<string> Models)>();
        foreach (var id in models)
        {
            var slash = id.IndexOf('/');
            var provider = slash > 0 && slash < id.Length - 1 ? id[..slash] : null;
            var index = groups.FindIndex(g => g.Provider == provider);
            if (index < 0) groups.Add((provider, [id]));
            else groups[index].Models.Add(id);
        }
        return [.. groups.Select(g => (g.Provider, (IReadOnlyList<string>)g.Models))];
    }

    /// <summary>Lo que se deja libre entre la tarjeta flotante y el borde de arriba de la ventana.</summary>
    const double FloatingMargin = 12;

    /// <summary>
    /// Una tarjeta flotante sobre anchor (en la capa de arriba de la ventana); se cierra al tocar afuera o con Esc. Su alto
    /// llega hasta el borde de arriba de la ventana y no más: lo que lleva adentro tiene que desplazarse si no cabe.
    /// </summary>
    void Floating(Control anchor, Control content, double width, Control? focus = null)
    {
        // El panel de la ventana, también dentro del zoom del tamaño del texto (antes, con el zoom, el menú no se abría).
        if (Ui.Host(anchor) is not { } host) return;
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.TopEdgeAlignedRight,
            VerticalOffset = -6,
            IsLightDismissEnabled = true,
            ShouldUseOverlayLayer = true,
        };
        var card = new Card(_ink, 12)
        {
            Child = content,
            Padding = new Thickness(5),
            Width = width,
            BoxShadow = _ink.DialogShadow,
            Focusable = true,
        };
        // Va encima de anchor: su alto es lo que queda hasta el borde de arriba (antes, con decenas de modelos, la tarjeta
        // pasaba de la ventana y tapaba la caja de abajo).
        // Medido en el panel (dentro del zoom), en la misma escala que la tarjeta.
        var above = anchor.TranslatePoint(default, host)?.Y ?? host.Bounds.Height;
        card.MaxHeight = Math.Max(160, above + popup.VerticalOffset - FloatingMargin);
        card.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            popup.IsOpen = false;
        };
        popup.Child = card;
        popup.Closed += (_, _) => host.Children.Remove(popup);
        host.Children.Add(popup);
        popup.IsOpen = true;
        Dispatcher.UIThread.Post(() => (focus ?? card).Focus(), DispatcherPriority.Loaded);
    }

    // ── Bloques ─────────────────────────────────────────────────────────────────────────────

    Border View(AgentBlock block, bool appear)
    {
        var content = block.Kind switch
        {
            AgentBlockKind.Ask => AskView(block),
            AgentBlockKind.Say => SayView(block),
            AgentBlockKind.Think => ThinkView(block),
            AgentBlockKind.Step => StepView(block),
            AgentBlockKind.Todo => TodoView(block),
            AgentBlockKind.Permission => block.Questions is null ? PermissionView(block) : QuestionView(block),
            AgentBlockKind.Done => DoneView(block),
            _ => NoticeView(block),
        };
        // Una línea fina separa lo pedido, la respuesta que sigue y cada permiso (como las filas de la terminal).
        var rule = RuleBefore(block);
        var view = new Border
        {
            Child = content,
            BorderBrush = _ink.Hairline,
            BorderThickness = new Thickness(0, rule ? 1 : 0, 0, 0),
            Padding = new Thickness(0, rule ? 8 : 0, 0, 0),
            Margin = new Thickness(0, rule ? 4 : 0, 0, 0),
        };
        _views[block] = view;
        // El paso de un grupo resumido va escondido (se ve al abrir el grupo).
        if (block.Kind == AgentBlockKind.Step && McpHidden(block)) view.IsVisible = false;
        if (appear && Animate && view.IsVisible) Appear(view);
        return view;
    }

    /// <summary>Si el bloque empieza una fila nueva: lo pedido, lo primero después de lo pedido y los permisos.</summary>
    bool RuleBefore(AgentBlock block)
    {
        if (_current?.Shell is not null || _current?.Agent.Transcript.Blocks is not { } blocks) return false;
        var index = IndexOf(blocks, block);
        // Lo de los subagentes va en su carril: el anterior es el de la sesión.
        do index--; while (index >= 0 && blocks[index].Parent is not null);
        if (index < 0) return false;
        var previous = blocks[index];
        return block.Kind is AgentBlockKind.Ask or AgentBlockKind.Permission
            || previous.Kind is AgentBlockKind.Ask or AgentBlockKind.Permission;
    }

    /// <summary>Hasta cuántas líneas o caracteres se ve entero un pedido; uno más largo se pliega a su comienzo (LongText).</summary>
    internal const int AskPreviewLines = 12, AskPreviewChars = 1200;
    /// <summary>Lo mismo para un bloque de código de una respuesta.</summary>
    internal const int CodePreviewLines = 40, CodePreviewChars = 4000;

    /// <summary>Los pedidos largos que se desplegaron (siguen así si su bloque se vuelve a dibujar).</summary>
    readonly HashSet<AgentBlock> _openAsks = [];

    /// <summary>
    /// Lo que se escribió: «›» en acento y el pedido en negrita; Copiar al pasar el mouse. Un pedido largo (un texto pegado,
    /// por ejemplo) se ve plegado a sus primeras líneas, con «Mostrar todo» para desplegarlo y «Mostrar menos» para volver.
    /// </summary>
    Control AskView(AgentBlock block)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*,Auto") };
        var sign = Ui.Text("›", 16, _ink.Accent, FontWeight.Bold);
        sign.VerticalAlignment = VerticalAlignment.Top;
        sign.Margin = new Thickness(2, -2, 0, 0);
        row.Children.Add(sign);
        var text = LongText.Foldable(block.Text, AskPreviewLines, AskPreviewChars, _ink.Accent, shown =>
        {
            var view = Selectable(shown, Ink.Sans, 13.5, _ink.Text);
            view.FontWeight = FontWeight.SemiBold;
            return view;
        }, _openAsks.Contains(block), open => { if (open) _openAsks.Add(block); else _openAsks.Remove(block); });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var copy = Tool(Icons.CopyText, L.T("Copiar"), () => CopyToClipboard(block.Text));
        copy.Opacity = 0;
        copy.VerticalAlignment = VerticalAlignment.Top;
        copy.Margin = new Thickness(6, -4, 0, -4);
        Grid.SetColumn(copy, 2);
        row.Children.Add(copy);
        ShowOnHover(row, copy);
        return row;
    }

    /// <summary>La respuesta: texto (con su código en bloques) a la altura de lo pedido; Copiar al pasar el mouse.</summary>
    Control SayView(AgentBlock block)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*,Auto") };
        var column = new StackPanel { Spacing = 8, Margin = new Thickness(0, 2, 0, 4), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        Grid.SetColumn(column, 1);
        row.Children.Add(column);
        var copy = Tool(Icons.CopyText, L.T("Copiar la respuesta"), () => CopyToClipboard(block.Text));
        // «Enviar a…»: la respuesta, como contexto del próximo pedido de otra sesión (TerminalPane.Sessions.cs).
        Border? send = null;
        send = Tool(Icons.Send, L.T("Enviar a otra sesión"), () => SendTo(send!, block.Text));
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Opacity = 0, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, -2, 0, 0), Children = { send, copy } };
        Grid.SetColumn(tools, 2);
        row.Children.Add(tools);
        ShowOnHover(row, tools);
        if (block.Open)
        {
            // Mientras llega, texto plano (barato de cambiar) y, si ya es muy larga, su final; al terminar, entera y con su formato.
            var live = Selectable(LongText.LiveText(block.Text), Ink.Sans, 13.5, _ink.Text);
            _live[block] = live;
            column.Children.Add(live);
            return row;
        }
        _live.Remove(block);
        // Terminada, con su Markdown: **negrita**, listas, títulos, `código`, bloques de código y enlaces.
        column.Children.Add(ReplyView(block.Text, _current?.Agent.Options.Folder));
        return row;
    }

    /// <summary>Pensando: tres puntos que suben y bajan y la palabra que late; al terminar, cuánto pensó.</summary>
    Control ThinkView(AgentBlock block)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(24, 2, 0, 2), Height = 24 };
        if (!block.Open)
        {
            var done = Ui.Text(block.Tokens > 0 ? L.T("Pensó · {0:N0} tokens", block.Tokens) : L.T("Pensó"), 12, _ink.Tertiary);
            done.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(done);
            return row;
        }
        row.Children.Add(Bubbles());
        var word = Ui.Text(L.T("Pensando"), 12.5, _ink.Secondary);
        word.VerticalAlignment = VerticalAlignment.Center;
        Pulse(word);
        row.Children.Add(word);
        if (block.Tokens > 0)
        {
            var tokens = Ui.Text(L.T("{0:N0} tokens", block.Tokens), 11.5, _ink.Tertiary);
            tokens.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(tokens);
        }
        return row;
    }

    /// <summary>Tres puntos de acento que suben y bajan, uno detrás del otro.</summary>
    Control Bubbles()
    {
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 3; i++)
        {
            var dot = new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = _ink.Accent, VerticalAlignment = VerticalAlignment.Center };
            if (Animate)
                Loop(dot, new Avalonia.Animation.Animation
                {
                    Duration = TimeSpan.FromMilliseconds(1100),
                    Delay = TimeSpan.FromMilliseconds(150 * i),
                    IterationCount = Avalonia.Animation.IterationCount.Infinite,
                    Children =
                    {
                        new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(0), Setters = { new Avalonia.Styling.Setter(Visual.OpacityProperty, 0.35) } },
                        new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(0.4), Setters = { new Avalonia.Styling.Setter(Visual.OpacityProperty, 1d) } },
                        new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(0.8), Setters = { new Avalonia.Styling.Setter(Visual.OpacityProperty, 0.35) } },
                        new Avalonia.Animation.KeyFrame { Cue = new Avalonia.Animation.Cue(1), Setters = { new Avalonia.Styling.Setter(Visual.OpacityProperty, 0.35) } },
                    },
                });
            dots.Children.Add(dot);
        }
        return dots;
    }

    /// <summary>Un paso: su signo (✓, girando, en pausa, ✕), el verbo, sobre qué y sus números; abre su cambio o lo que devolvió.</summary>
    Control StepView(AgentBlock block)
    {
        // Un paso MCP: con su servidor, sus datos y en grupo con los que siguen (TerminalPane.McpSteps.cs).
        if (McpSteps.Parse(block.Tool) is (string server, string tool)) return McpStepView(block, server, tool);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,Auto,*,Auto"), Height = 26 };
        row.Children.Add(StateIcon(Shown(block)));
        var verbText = AgentSteps.Verb(block);
        var verb = Ui.Text(verbText.Length > 0 ? char.ToUpper(verbText[0]) + verbText[1..] : verbText, 12.5, _ink.Secondary);
        verb.VerticalAlignment = VerticalAlignment.Center;
        verb.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(verb, 1);
        row.Children.Add(verb);
        var target = Ui.Text(block.Text, 12, _ink.Text, family: Mono);
        target.TextTrimming = TextTrimming.CharacterEllipsis;
        target.VerticalAlignment = VerticalAlignment.Center;
        ApplyLigatures(target);
        ToolTip.SetTip(target, block.Text);
        LinkStepTarget(target, block);
        Grid.SetColumn(target, 2);
        row.Children.Add(target);
        if (block.Added + block.Removed > 0)
        {
            var counts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            if (block.Added > 0) counts.Children.Add(Ui.Text($"+{block.Added}", 11.5, new SolidColorBrush(DiffAdded), family: Mono));
            if (block.Removed > 0) counts.Children.Add(Ui.Text($"−{block.Removed}", 11.5, new SolidColorBrush(DiffRemoved), family: Mono));
            Grid.SetColumn(counts, 3);
            row.Children.Add(counts);
        }

        var stack = new StackPanel();
        if (block.Diff.Count == 0 && string.IsNullOrEmpty(block.Output))
        {
            stack.Children.Add(row);
            AddLane(stack, block);
            return stack;
        }
        // Al abrirse, lo que cambió (o lo que devolvió); cerrado, una sola línea.
        Border? detail = null;
        var open = block.Diff.Count > 0 && block.Diff.Count <= 12;
        var press = Ui.Press(row, () =>
        {
            open = !open;
            if (detail is not null) detail.IsVisible = open;
        }, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, block.Text);
        press.CornerRadius = new CornerRadius(7);
        press.Margin = new Thickness(-6, 0, 0, 0);
        press.Padding = new Thickness(6, 0, 0, 0);
        detail = Detail(block);
        detail.IsVisible = open;
        stack.Children.Add(press);
        stack.Children.Add(detail);
        AddLane(stack, block);
        return stack;
    }

    /// <summary>El cambio de un paso (las líneas sumadas y quitadas) o lo que devolvió, en letra fija sobre el fondo de código.</summary>
    Border Detail(AgentBlock block)
    {
        var lines = new StackPanel();
        if (block.Diff.Count > 0)
        {
            var spans = DiffSpans(block.Diff);
            for (var i = 0; i < block.Diff.Count; i++)
                lines.Children.Add(DiffLine(block.Diff[i], spans.TryGetValue(i, out var span) ? span : null));
        }
        else
        {
            var output = Selectable(block.Output ?? "", Mono, 11.5, _ink.Secondary);
            output.TextWrapping = TextWrapping.NoWrap;
            output.TextTrimming = TextTrimming.CharacterEllipsis;
            lines.Children.Add(new Border { Padding = new Thickness(10, 2), Child = output });
        }
        return new Border
        {
            Margin = new Thickness(20, 2, 0, 4),
            CornerRadius = new CornerRadius(9),
            Background = _ink.Window,
            Padding = new Thickness(0, 6),
            ClipToBounds = true,
            Child = lines,
        };
    }

    /// <summary>
    /// Una línea del cambio. La sumada y la quitada van con el color de texto de siempre (se leen bien con cualquier tema),
    /// con el signo y el fondo en verde o en rojo, y lo que cambió dentro de la línea, más marcado. Las que siguen igual,
    /// más apagadas y sin fondo.
    /// </summary>
    Border DiffLine(string line, (int Start, int Length)? changed)
    {
        var sign = line.Length > 0 ? line[0] : ' ';
        Color? color = sign == '+' ? DiffAdded : sign == '-' ? DiffRemoved : null;
        var text = new TextBlock
        {
            FontFamily = Mono,
            FontSize = 11.5,
            LineHeight = 11.5 * 1.7,
            Foreground = color is null ? _ink.Secondary : _ink.Text,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ApplyLigatures(text);
        if (color is not { } c) text.Text = line.Length > 0 ? line : " ";
        else
        {
            var inlines = new InlineCollection { new Run(line[..1]) { Foreground = new SolidColorBrush(c) } };
            var (start, length) = changed ?? (line.Length, 0);
            if (start > 1) inlines.Add(new Run(line[1..start]));
            if (length > 0) inlines.Add(new Run(line.Substring(start, length)) { Background = new SolidColorBrush(c, _ink.Dark ? 0.42 : 0.28) });
            if (start + length < line.Length) inlines.Add(new Run(line[(start + length)..]));
            text.Inlines = inlines;
        }
        return new Border
        {
            Background = color is { } fill ? new SolidColorBrush(fill, _ink.Dark ? 0.16 : 0.11) : Brushes.Transparent,
            Padding = new Thickness(10, 0),
            Child = text,
        };
    }

    /// <summary>
    /// Lo sumado y lo quitado en un cambio: verde y rojo vivos, iguales con cualquier tema (los de antes, en pastel, se
    /// veían pálidos sobre el fondo del código).
    /// </summary>
    Color DiffAdded => _ink.Dark ? Color.FromRgb(0x3F, 0xB9, 0x50) : Color.FromRgb(0x1A, 0x7F, 0x37);
    Color DiffRemoved => _ink.Dark ? Color.FromRgb(0xF8, 0x51, 0x49) : Color.FromRgb(0xCF, 0x22, 0x2E);

    /// <summary>
    /// Lo que cambió dentro de cada línea de un cambio: cada quitada con la sumada que la reemplaza (en orden, en un tramo
    /// de quitadas seguido de sumadas), sin lo que tienen igual al principio y al final. Solo si se parecen (lo igual, sin
    /// espacios, llega a 4 letras): dos líneas distintas del todo no marcan nada. Índice de la línea → desde dónde (contando
    /// el signo) y cuántas letras.
    /// </summary>
    internal static Dictionary<int, (int Start, int Length)> DiffSpans(IReadOnlyList<string> diff)
    {
        var spans = new Dictionary<int, (int Start, int Length)>();
        var i = 0;
        while (i < diff.Count)
        {
            if (!diff[i].StartsWith('-'))
            {
                i++;
                continue;
            }
            var removed = i;
            while (i < diff.Count && diff[i].StartsWith('-')) i++;
            var added = i;
            while (i < diff.Count && diff[i].StartsWith('+')) i++;
            for (var k = 0; k < Math.Min(added - removed, i - added); k++)
            {
                var (a, b) = (diff[removed + k], diff[added + k]);
                var prefix = 1; // después del signo
                while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix]) prefix++;
                var suffix = 0;
                while (suffix < a.Length - prefix && suffix < b.Length - prefix && a[^(suffix + 1)] == b[^(suffix + 1)]) suffix++;
                if (a[1..prefix].Trim().Length + a[^suffix..].Trim().Length < 4) continue;
                if (a.Length - prefix - suffix > 0) spans[removed + k] = (prefix, a.Length - prefix - suffix);
                if (b.Length - prefix - suffix > 0) spans[added + k] = (prefix, b.Length - prefix - suffix);
            }
        }
        return spans;
    }

    /// <summary>Las tareas, en una línea: la que se hace y cuántas van; al tocarla, la lista entera.</summary>
    Control TodoView(AgentBlock block)
    {
        var todos = block.Todos;
        var done = todos.Count(t => t.Status == "completed");
        var doing = todos.FirstOrDefault(t => t.Status == "in_progress") ?? todos.FirstOrDefault(t => t.Status != "completed");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*,Auto"), Height = 26 };
        var dot = new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = doing is null ? Added : _ink.Accent,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
        };
        if (doing is not null && block == _current?.Agent.Transcript.Blocks.LastOrDefault(b => b.Kind == AgentBlockKind.Todo && b.Parent == block.Parent) && _current.Agent.Transcript.Busy) Pulse(dot);
        row.Children.Add(dot);
        var text = Ui.Text(doing?.Text ?? L.T("Todas las tareas listas"), 12, _ink.Secondary);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        var count = Ui.Text(L.T("{0} de {1}", done, todos.Count), 11.5, _ink.Tertiary, family: Mono);
        count.VerticalAlignment = VerticalAlignment.Center;
        count.Margin = new Thickness(8, 0, 4, 0);
        Grid.SetColumn(count, 2);
        row.Children.Add(count);

        var list = new StackPanel { Spacing = 3, Margin = new Thickness(24, 2, 0, 6), IsVisible = _todoOpen.Contains(block) };
        foreach (var item in todos)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var (mark, brush) = item.Status switch
            {
                "completed" => ("☑", Added),
                "in_progress" => ("◐", _ink.Accent),
                _ => ("☐", _ink.Tertiary),
            };
            line.Children.Add(Ui.Text(mark, 12.5, brush, family: Mono));
            var name = Ui.Text(item.Text, 12.5, item.Status == "completed" ? _ink.Tertiary : _ink.Text);
            if (item.Status == "completed") name.TextDecorations = TextDecorations.Strikethrough;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(name);
            list.Children.Add(line);
        }
        var press = Ui.Press(row, () =>
        {
            if (!_todoOpen.Remove(block)) _todoOpen.Add(block);
            list.IsVisible = _todoOpen.Contains(block);
        }, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, L.T("Tareas"));
        press.CornerRadius = new CornerRadius(7);
        press.Margin = new Thickness(-6, 2, 0, 0);
        press.Padding = new Thickness(6, 0, 0, 0);
        ToolTip.SetTip(press, L.T("Ver todas las tareas"));
        var stack = new StackPanel();
        stack.Children.Add(press);
        stack.Children.Add(list);
        return stack;
    }

    /// <summary>
    /// Un permiso: «?» en ámbar, sobre qué y «pide permiso»; lo que va a hacer, y una franja con Permitir, Siempre aquí
    /// y Rechazar. Ya contestado, queda su signo y la respuesta.
    /// </summary>
    Control PermissionView(AgentBlock block, Action<PermissionAnswer>? respond = null)
    {
        // El de una pestaña lo contesta su agente; el de una corrida de especialista (en otro proceso), quien la dibuja.
        void Respond(PermissionAnswer answer)
        {
            if (respond is null) Answer(block, answer);
            else respond(answer);
        }
        var panel = new StackPanel { Spacing = 6 };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*,Auto"), Height = 26 };
        var (sign, signBrush) = block.Answer switch
        {
            null => ("?", _ink.Warn),
            PermissionAnswer.Deny => ("✕", _ink.Danger),
            _ => ("✓", Added),
        };
        var mark = Ui.Text(sign, 13, signBrush, FontWeight.Bold);
        mark.VerticalAlignment = VerticalAlignment.Center;
        mark.Margin = new Thickness(3, 0, 0, 0);
        head.Children.Add(mark);
        var target = Ui.Text(block.Text, 13, _ink.Text, FontWeight.Medium, Mono);
        target.TextTrimming = TextTrimming.CharacterEllipsis;
        target.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(target, block.Text);
        Grid.SetColumn(target, 1);
        head.Children.Add(target);
        var meta = Ui.Text(block.Answer switch
        {
            null => L.T("pide permiso"),
            PermissionAnswer.Deny => block.FromIsland ? L.T("rechazado en la isla") : L.T("rechazado"),
            PermissionAnswer.AllowAlways => L.T("permitido siempre aquí"),
            _ => block.FromIsland ? L.T("permitido en la isla") : L.T("permitido"),
        }, 11.5, block.Answer is null ? _ink.Warn : block.Answer == PermissionAnswer.Deny ? _ink.Danger : _ink.Tertiary);
        meta.VerticalAlignment = VerticalAlignment.Center;
        meta.Margin = new Thickness(8, 0, 4, 0);
        Grid.SetColumn(meta, 2);
        head.Children.Add(meta);
        panel.Children.Add(head);
        if (PlanLink(block) is { } plan) panel.Children.Add(plan);

        if (Preview(block) is { Length: > 0 } preview && block.Answer is null)
        {
            var code = Selectable(preview, Mono, 11.5, _ink.Secondary);
            code.TextWrapping = TextWrapping.NoWrap;
            code.TextTrimming = TextTrimming.CharacterEllipsis;
            panel.Children.Add(new Border { Background = _ink.Window, CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 6), Margin = new Thickness(24, 0, 0, 0), Child = code });
        }
        // El freno (Workspace): el comando puede llevarse o pisar trabajo de otra sesión. Se dice antes de responder.
        if (block.Warning is { } warning && block.Answer is null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(24, 0, 0, 0) };
            row.Children.Add(new Viewbox
            {
                Width = 15,
                Height = 15,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 0, 0),
                Child = new Avalonia.Controls.Shapes.Path
                {
                    Data = Geometry.Parse(Icons.Warn),
                    Stroke = _ink.Warn,
                    StrokeThickness = 1.8,
                    StrokeLineCap = PenLineCap.Round,
                    StrokeJoin = PenLineJoin.Round,
                    Width = 24,
                    Height = 24,
                },
            });
            row.Children.Add(Wrapped(warning, 12.5, _ink.Warn, FontWeight.Medium));
            panel.Children.Add(row);
        }
        if (block.Answer is null)
        {
            var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), Height = 34 };
            var says = Ui.Text(WantsSentence(block.Tool), 12.5, _ink.Secondary);
            says.VerticalAlignment = VerticalAlignment.Center;
            says.TextTrimming = TextTrimming.CharacterEllipsis;
            bar.Children.Add(says);
            var allow = TextButton(L.T("Permitir"), () => Respond(PermissionAnswer.Allow), accent: true);
            Grid.SetColumn(allow, 1);
            bar.Children.Add(allow);
            // Con el aviso del freno no se ofrece «Siempre aquí»: ese comando se decide cada vez.
            if (block.Suggestions is System.Text.Json.Nodes.JsonArray { Count: > 0 } && block.Warning is null)
            {
                var always = TextButton(L.T("Siempre aquí"), () => Respond(PermissionAnswer.AllowAlways));
                Grid.SetColumn(always, 2);
                bar.Children.Add(always);
            }
            var deny = TextButton(L.T("Rechazar"), () => Respond(PermissionAnswer.Deny));
            Grid.SetColumn(deny, 3);
            bar.Children.Add(deny);
            panel.Children.Add(new Border
            {
                Background = _ink.Pill,
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 0, 4, 0),
                Margin = new Thickness(24, 0, 0, 2),
                Child = bar,
            });
        }
        return panel;
    }

    /// <summary>Lo que pide el permiso, en una frase: «Quiere ejecutar este comando.», «Quiere editar este archivo.»…</summary>
    static string WantsSentence(string? tool) => tool switch
    {
        "Read" or "NotebookRead" => L.T("Quiere leer este archivo."),
        "Edit" or "MultiEdit" or "NotebookEdit" => L.T("Quiere editar este archivo."),
        "Write" => L.T("Quiere crear este archivo."),
        "Bash" or "PowerShell" => L.T("Quiere ejecutar este comando."),
        "WebFetch" => L.T("Quiere abrir esta página."),
        "Grep" or "Glob" or "WebSearch" => L.T("Quiere buscar."),
        _ => L.T("Quiere usar {0}.", tool ?? "?"),
    };

    /// <summary>Lo que va a hacer, para decidir: el comando entero o el comienzo de lo que escribe.</summary>
    static string? Preview(AgentBlock block)
    {
        if (block.Input is not System.Text.Json.Nodes.JsonObject input) return null;
        var text = (string?)(input["command"] ?? input["content"] ?? input["new_string"]);
        if (string.IsNullOrEmpty(text)) return null;
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        return string.Join("\n", lines.Take(6)) + (lines.Length > 6 ? "\n…" : "");
    }

    void Answer(AgentBlock block, PermissionAnswer answer)
    {
        // En la vista en vivo de una corrida, el permiso lo espera el especialista en su proceso: la respuesta va por su archivo.
        if (_current is { WatchRun: { } run } watching)
        {
            AnswerRun(run, block, answer);
            OnChanged(watching, [block]);
            return;
        }
        _current?.Agent.Answer(block, answer);
    }

    /// <summary>
    /// Las preguntas del agente (AskUserQuestion): las opciones en botones redondos con su explicación y «Otra respuesta»
    /// para escribirla. Con una sola pregunta de una opción, el clic ya responde (como en la isla); si no, «Responder».
    /// </summary>
    Control QuestionView(AgentBlock block)
    {
        var questions = block.Questions!;
        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(24, 2, 0, 4) };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        head.Children.Add(Ui.Text(block.Answer is null ? "?" : block.Answer == PermissionAnswer.Deny ? "✕" : "✓", 13,
            block.Answer is null ? _ink.Warn : block.Answer == PermissionAnswer.Deny ? _ink.Danger : Added, FontWeight.Bold));
        head.Children.Add(Ui.Text(block.Answer is null ? L.T("Pregunta") : L.T("Respondido"), 11.5, block.Answer is null ? _ink.Warn : _ink.Tertiary));
        head.Margin = new Thickness(-21, 0, 0, 0);
        panel.Children.Add(head);
        if (block.Answer is { } answer)
        {
            foreach (var q in questions)
            {
                var row = new StackPanel { Spacing = 2 };
                row.Children.Add(Wrapped(q.Question, 12.5, _ink.Secondary));
                var chosen = block.Picks?.TryGetValue(q.Question, out var list) == true ? string.Join(", ", list) : "";
                if (answer != PermissionAnswer.Deny && chosen.Length > 0) row.Children.Add(Wrapped("→ " + chosen, 13, _ink.Text, FontWeight.SemiBold));
                panel.Children.Add(row);
            }
            if (answer == PermissionAnswer.Deny)
                panel.Children.Add(Ui.Text(block.FromIsland ? L.T("Rechazado en la isla") : L.T("No quiso responder"), 12, _ink.Danger));
            else if (block.FromIsland) panel.Children.Add(Ui.Text(L.T("Respondido en la isla"), 12, _ink.Tertiary));
            return panel;
        }

        var picks = questions.ToDictionary(q => q.Question, _ => new List<string>());
        var instant = questions.Count == 1 && !questions[0].MultiSelect;
        var refreshers = new List<Action>();
        Border? send = null;
        void Refresh()
        {
            foreach (var refresh in refreshers) refresh();
            if (send is not null) send.Opacity = picks.Values.All(p => p.Count > 0) ? 1 : 0.45;
        }
        void Submit()
        {
            if (picks.Values.Any(p => p.Count == 0)) return;
            _current?.Agent.Answer(block, picks.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value.ToList()));
        }

        for (var i = 0; i < questions.Count; i++)
        {
            var q = questions[i];
            var chosen = picks[q.Question];
            var title = questions.Count > 1 ? L.T("Pregunta {0} de {1}", i + 1, questions.Count) : "";
            if (q.MultiSelect) title += (title.Length > 0 ? " · " : "") + L.T("puede elegir varias");
            if (title.Length > 0) panel.Children.Add(Ui.Text(title, 11.5, _ink.Tertiary));
            panel.Children.Add(Wrapped(q.Question, 13, _ink.Text, FontWeight.SemiBold));

            var options = new WrapPanel { Orientation = Orientation.Horizontal };
            var other = new TextBox { MinWidth = 220, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left };
            Plain(other);
            other.FontFamily = Ink.Sans;
            other.FontSize = 12.5;
            other.PlaceholderText = L.T("Otra respuesta…");
            Ui.AutomationName(other, L.T("Otra respuesta…"));
            foreach (var (label, description) in q.Options)
            {
                var content = new StackPanel { Spacing = 2 };
                content.Children.Add(Ui.Text(label, 12.5, _ink.Text, FontWeight.Medium));
                if (description.Length > 0) content.Children.Add(Wrapped(description, 11.5, _ink.Tertiary));
                var option = Ui.Press(content, () =>
                {
                    if (q.MultiSelect)
                    {
                        if (!chosen.Remove(label)) chosen.Add(label);
                    }
                    else
                    {
                        other.Text = "";
                        chosen.Clear();
                        chosen.Add(label);
                    }
                    Refresh();
                    if (instant) Submit();
                }, null, label);
                option.CornerRadius = new CornerRadius(10);
                option.Padding = new Thickness(12, 7);
                option.Margin = new Thickness(0, 0, 6, 6);
                option.MaxWidth = 260;
                option.BorderThickness = new Thickness(1);
                refreshers.Add(() =>
                {
                    var selected = chosen.Contains(label);
                    option.BorderBrush = selected ? Brushes.Transparent : _ink.Hairline;
                    option.Background = selected ? Ui.Translucent(_ink.Accent, 0.16) : Brushes.Transparent;
                });
                options.Children.Add(option);
            }
            panel.Children.Add(options);

            // Lo escrito es la respuesta (en una de varias, se suma a lo elegido).
            string? typed = null;
            other.TextChanged += (_, _) =>
            {
                if (typed is not null) chosen.Remove(typed);
                typed = other.Text?.Trim() is { Length: > 0 } t ? t : null;
                if (typed is not null)
                {
                    if (!q.MultiSelect) chosen.Clear();
                    chosen.Add(typed);
                }
                Refresh();
            };
            other.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                Submit();
            };
            panel.Children.Add(new Border
            {
                Background = _ink.Pill,
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 5),
                Margin = new Thickness(0, -4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = other,
            });
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        send = TextButton(L.T("Responder"), Submit, accent: true);
        buttons.Children.Add(send);
        buttons.Children.Add(TextButton(L.T("No responder"), () => Answer(block, PermissionAnswer.Deny)));
        panel.Children.Add(buttons);
        Refresh();
        return panel;
    }

    TextBlock Wrapped(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal)
    {
        var block = Ui.Text(text, size, brush, weight);
        block.TextWrapping = TextWrapping.Wrap;
        return block;
    }

    Control DoneView(AgentBlock block)
    {
        var parts = new List<string> { Duration(block.Duration) };
        if (block.Turns > 0) parts.Add(block.Turns == 1 ? L.T("1 turno") : L.T("{0} turnos", block.Turns));
        if (block.Cost > 0) parts.Add(L.T("US$ {0:0.0000}", block.Cost));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(24, 2, 0, 6) };
        row.Children.Add(Ui.Icon(block.Failed ? Icons.Cross : Icons.Check, block.Failed ? _ink.Danger : Added, 12, 2.2));
        var text = Ui.Text(block.Failed && block.Text.Length > 0 ? block.Text : string.Join(" · ", parts), 11.5, block.Failed ? _ink.Danger : _ink.Tertiary);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Children.Add(text);
        return row;
    }

    static string Duration(TimeSpan d) => d.TotalSeconds < 60 ? L.T("{0:0.0} s", d.TotalSeconds) : L.T("{0} min {1} s", (int)d.TotalMinutes, d.Seconds);

    Control NoticeView(AgentBlock block)
    {
        var text = Selectable(block.Text, Ink.Sans, 12.5, _ink.Tertiary);
        text.Margin = new Thickness(24, 6, 0, 6);
        return text;
    }

    Control StateIcon(StepState state)
    {
        Control icon = state switch
        {
            StepState.Running => Spinner(),
            StepState.Waiting => Ui.Icon(PauseIcon, _ink.Warn, 12, 2.2),
            StepState.Done => Ui.Icon(Icons.Check, Added, 12, 2.2),
            StepState.Failed => Ui.Icon(Icons.Cross, _ink.Danger, 12, 2.2),
            _ => Ui.Icon(Icons.Blocked, _ink.Danger, 12, 1.8),
        };
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(2, 0, 0, 0);
        return icon;
    }

    IBrush Added => _ink.Dark ? new SolidColorBrush(Color.FromRgb(0xA8, 0xC7, 0xA0)) : new SolidColorBrush(Color.FromRgb(0x3F, 0x6B, 0x3A));

    /// <summary>
    /// Un bloque de código, con su Copiar arriba a la derecha al pasar el mouse (copia el bloque entero). Si es largo se ve
    /// plegado a sus primeras líneas, con «Mostrar todo» (LongText): uno de miles de líneas pesaba como un texto pegado.
    /// </summary>
    Control Code(string code)
    {
        code = code.TrimEnd('\n');
        var text = LongText.Foldable(code, CodePreviewLines, CodePreviewChars, _ink.Accent, shown =>
        {
            var view = Selectable(shown, Mono, 12.5, _ink.Text);
            view.TextWrapping = TextWrapping.NoWrap;
            return new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = view,
            };
        });
        text.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(text);
        // Al tocarlo, un visto un momento (y «Copiado» en la descripción), como en el chat.
        Border? copy = null;
        copy = Tool(Icons.CopyText, L.T("Copiar el código"), () =>
        {
            CopyToClipboard(code);
            copy!.Child = Ui.Icon(Icons.Check, Added, 13, 2.2);
            ToolTip.SetTip(copy, L.T("Copiado"));
            DispatcherTimer.RunOnce(() =>
            {
                copy.Child = Ui.Icon(Icons.CopyText, _ink.Secondary, 13, 1.8);
                ToolTip.SetTip(copy, L.T("Copiar el código"));
            }, TimeSpan.FromMilliseconds(1500));
        });
        copy.Opacity = 0;
        copy.VerticalAlignment = VerticalAlignment.Top;
        copy.Margin = new Thickness(8, -3, -6, -3);
        Grid.SetColumn(copy, 1);
        grid.Children.Add(copy);
        var box = new Border
        {
            Background = _ink.Window,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8),
            Child = grid,
        };
        // En todo el cuadro, también en su margen.
        box.PointerEntered += (_, _) => copy.Opacity = 1;
        box.PointerExited += (_, _) => copy.Opacity = 0;
        return box;
    }

    /// <summary>Texto que se puede seleccionar y copiar: con el mouse y Ctrl+C, o con el clic derecho (Copiar, Seleccionar todo).</summary>
    SelectableTextBlock Selectable(string? text, FontFamily family, double size, IBrush brush)
    {
        var block = new SelectableTextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = family,
            FontSize = size,
            LineHeight = size * _look.LineSpacing,
            Foreground = brush,
            SelectionBrush = Ui.Translucent(_ink.Accent, 0.35),
            Focusable = true,
        };
        if (family == Mono) ApplyLigatures(block);
        // Con el foco en el texto (y no en la caja de abajo), Ctrl+C copia lo seleccionado.
        block.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(block).Properties.IsLeftButtonPressed) block.Focus();
        }, RoutingStrategies.Tunnel);
        var copy = new MenuItem { Header = L.T("Copiar") };
        copy.Click += (_, _) => CopySelection(block);
        var all = new MenuItem { Header = L.T("Seleccionar todo") };
        all.Click += (_, _) =>
        {
            block.Focus();
            block.SelectAll();
        };
        block.ContextMenu = new ContextMenu { Items = { copy, all } };
        return block;
    }

    /// <summary>Copia lo seleccionado; sin selección, el texto entero.</summary>
    void CopySelection(SelectableTextBlock block)
    {
        var selected = block.SelectedText;
        CopyToClipboard(string.IsNullOrEmpty(selected) ? block.Inlines?.Text ?? block.Text ?? "" : selected);
    }

    void CopyToClipboard(string text)
    {
        if (text.Length == 0) return;
        _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(text);
    }

    /// <summary>Lo que aparece solo al pasar el mouse (Copiar): ya ocupa su lugar, así nada se mueve.</summary>
    static void ShowOnHover(Panel area, Control shown)
    {
        area.Background ??= Brushes.Transparent;
        area.PointerEntered += (_, _) => shown.Opacity = 1;
        area.PointerExited += (_, _) => shown.Opacity = 0;
    }
}
