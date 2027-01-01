namespace Claupet;

using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

/// <summary>
/// La caja de escribir de la pestaña de un agente, en dos niveles: lo escrito arriba y, debajo, una barra que no se mueve
/// aunque el texto crezca. A la izquierda, adjuntar, la cuenta, el especialista y el modelo con su esfuerzo (en barras,
/// tantas como niveles tenga el agente, y en palabra); a la derecha, los permisos, el micrófono (TerminalPane.Voice.cs) y
/// la flecha de enviar, siempre a la vista: tenue con la caja vacía y del acento cuando hay algo que enviar. Cada control
/// lleva ícono y nombre corto; con menos de 600 de ancho (o si los nombres no caben) quedan los íconos y el nombre del
/// modelo, y el resto va en su tooltip; más angosta, también el modelo queda en su ícono, y si ni así cabe, lo de la
/// derecha baja a una segunda fila.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>
    /// Por debajo de este ancho, la barra de la caja deja solo los íconos y el nombre del modelo; por debajo del segundo
    /// (el panel de la derecha abierto en una ventana chica), también el modelo queda en su ícono.
    /// </summary>
    internal const double ComposerNarrowWidth = 600, ComposerTinyWidth = 420;

    /// <summary>La barra de la caja está angosta: solo íconos (también para las pruebas).</summary>
    internal bool ComposerNarrow { get; private set; }

    /// <summary>Tan angosta que el modelo queda solo con su ícono (el nombre y el esfuerzo, en su tooltip).</summary>
    internal bool ComposerTiny { get; private set; }

    /// <summary>Lo que hace la caja de un agente cuando cambia lo escrito (la flecha, el aviso de la voz); la de un shell, nada.</summary>
    Action? _composerText;
    /// <summary>Repinta la etiqueta del modelo y el esfuerzo de la pestaña que se ve (cambia también al elegir un especialista).</summary>
    Action? _paintModel;
    /// <summary>Repinta la etiqueta de permisos de la pestaña que se ve.</summary>
    Action? _paintMode;
    /// <summary>Repinta la etiqueta del especialista de la pestaña que se ve.</summary>
    Action? _paintRole;
    /// <summary>El puntero está sobre la flecha de enviar.</summary>
    bool _sendHover;

    /// <summary>El alto mínimo de lo escrito y de la línea de lo que se dicta (más su margen de 2 arriba y abajo).</summary>
    const double LineHeight = 28;

    Control Composer(Tab tab)
    {
        var agent = tab.Agent;
        var claude = agent.Options.Kind == AgentKinds.Claude;
        // Se dictaba para otra pestaña: se cancela (lo oído no tendría dónde quedar a la vista).
        if (_dictation == Dictation.Listening && _dictating != tab) CancelVoice();
        ResetInput();
        _input.AcceptsReturn = true;
        _input.TextWrapping = TextWrapping.Wrap;
        // Un renglón de 32 (28 y su margen), igual que la línea de lo que se dicta: al empezar a dictar nada salta.
        _input.MinHeight = LineHeight;
        _input.MaxHeight = 180;
        Plain(_input);
        _input.FontFamily = Ink.Sans;
        _input.FontSize = 13.5;
        _input.PlaceholderText = L.T("Escriba a {0}…", AgentKinds.Label(agent.Options.Kind));
        _input.VerticalAlignment = VerticalAlignment.Top;
        _input.VerticalContentAlignment = VerticalAlignment.Center;
        _input.Margin = new Thickness(4, 2, 4, 2);
        Ui.AutomationName(_input, L.T("Mensaje para {0}", AgentKinds.Label(agent.Options.Kind)));
        // Las teclas, al pasar el cursor por la caja (no una línea más debajo).
        ToolTip.SetTip(_input, L.T("Intro envía · Mayús+Intro, otra línea · Esc interrumpe o cancela el dictado"));

        // Arriba, lo escrito; encima, mientras se dicta, lo que va entendiendo (la caja sigue ahí, con el foco).
        var top = new Grid();
        top.Children.Add(_input);
        top.Children.Add(VoiceLine());

        // La barra: a la izquierda adjuntar, la cuenta, el especialista y el modelo; a la derecha los permisos, el micrófono
        // y la flecha. Si ni con solo íconos cabe en una fila, lo de la izquierda se reparte en las filas que necesite (con
        // todo el ancho) y lo de la derecha baja debajo, a la derecha.
        var left = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var right = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(right, 1);
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = new Thickness(0, 4, 0, 0) };
        bar.Children.Add(left);
        bar.Children.Add(right);
        void Put(Control control, int column)
        {
            control.Margin = new Thickness(0, 0, column == 7 ? 0 : 2, 0);
            (column <= 3 ? left : right).Children.Add(control);
        }
        void Stack(bool two)
        {
            bar.ColumnDefinitions[0].Width = two ? GridLength.Star : GridLength.Auto;
            bar.ColumnDefinitions[1].Width = two ? new GridLength(0) : GridLength.Star;
            Grid.SetRow(right, two ? 1 : 0);
            Grid.SetColumn(right, two ? 0 : 1);
            Grid.SetColumnSpan(right, two ? 2 : 1);
            right.Margin = two ? new Thickness(0, 2, 0, 0) : default;
        }
        // Lo que se repinta al pasar de ancha a angosta (y al revés), el ancho de la tarjeta y el escalón que rige.
        var refit = new List<Action>();
        var available = Bounds.Width > 0 ? Bounds.Width - InsideSideWidth - 24 : 800;
        var level = -1;

        // Adjuntar: como al pegarlos, las imágenes van con el pedido («[Imagen #1]») y los demás archivos con su ruta.
        Put(BarButton(Icons.Attach, L.T("Adjuntar archivos"), () => _ = AttachFilesAsync(tab)), 0);

        // La cuenta (cambiarla sigue la conversación con esa cuenta); los demás agentes no tienen: su nombre, fijo.
        var who = claude ? tab.Account : AgentKinds.Label(agent.Options.Kind);
        Control lead = claude ? Avatar(tab.Account) : Ui.Icon(Icons.Bot, _ink.Secondary, 15, 1.8);
        var accountLabel = BarLabel(who);
        Border? account = null;
        void PaintAccount(Border b, bool hover)
        {
            accountLabel.IsVisible = !ComposerNarrow;
            accountLabel.Foreground = hover ? _ink.Text : _ink.Secondary;
            if (lead is Viewbox icon) Stroke(icon, hover ? _ink.Text : _ink.Secondary);
            b.Background = hover ? _ink.Pill : Brushes.Transparent;
        }
        account = BarChip(BarRow(lead, accountLabel), claude ? () => AccountMenu(account!, tab) : null, PaintAccount);
        Ui.AutomationName(account, claude ? L.T("Cuenta: {0}", who) : who);
        ToolTip.SetTip(account, claude ? $"{who}. {L.T("La cuenta de esta pestaña. Elija otra para seguir esta misma conversación con ella.")}" : who);
        refit.Add(() => PaintAccount(account, account.IsPointerOver));
        Put(account, 1);

        // El especialista con que trabaja esta misma sesión (TerminalPane.Specialists.cs).
        var (role, repaintRole) = RoleChip(tab, Fit);
        refit.Add(repaintRole);
        _paintRole = () =>
        {
            repaintRole();
            Fit();
        };
        Put(role, 2);

        // El modelo y el esfuerzo: valen desde el turno siguiente.
        var modelIcon = Ui.Icon(Icons.Model, _ink.Secondary, 15, 1.8);
        var modelName = BarLabel(ModelName(tab));
        var bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        var effortWord = BarLabel("");
        var modelRow = BarRow(modelIcon, modelName);
        modelRow.Children.Add(bars);
        modelRow.Children.Add(effortWord);
        Border? model = null;
        void PaintModel(Border b, bool hover)
        {
            var ink = hover ? _ink.Text : _ink.Secondary;
            b.Background = hover ? _ink.Pill : Brushes.Transparent;
            Stroke(modelIcon, ink);
            modelName.Foreground = effortWord.Foreground = ink;
            modelName.Text = ModelName(tab);
            modelName.MaxWidth = ComposerNarrow ? 110 : 160;
            var (level, count) = EffortBars(agent.Driver.Efforts, agent.Effort);
            // Sin esfuerzo elegido, sin barras (TerminalPane.ModelPicker.cs las dibuja igual en el menú).
            DrawBars(bars, level, level > 0 ? count : 0, _ink.Accent);
            bars.IsVisible = bars.Children.Count > 0 && !ComposerTiny;
            modelName.IsVisible = !ComposerTiny;
            effortWord.Text = agent.Effort is { } effort ? EffortLabel(effort) : "";
            effortWord.IsVisible = effortWord.Text.Length > 0 && !ComposerNarrow;
            var both = ModelAndEffort(tab);
            Ui.AutomationName(b, L.T("Modelo: {0}", both));
            ToolTip.SetTip(b, $"{both}. {L.T("El modelo y el esfuerzo de esta pestaña: valen desde el turno siguiente.")}");
        }
        model = BarChip(modelRow, () => ModelMenu(model!, tab, () =>
        {
            PaintModel(model!, model!.IsPointerOver);
            Fit();
            SessionsChanged?.Invoke();
        }), PaintModel);
        _paintModel = () =>
        {
            PaintModel(model, model.IsPointerOver);
            Fit();
        };
        refit.Add(() => PaintModel(model, model.IsPointerOver));
        Put(model, 3);

        // Los permisos, con el ícono de su modo. OpenCode no tiene modos de permiso como Claude Code, Codex, Gemini o
        // Copilot: lo que anuncia por ACP (build, plan) son sus agentes, así que aquí no se ofrece el selector.
        _paintMode = null;
        if (HasModes(agent))
        {
            var modeIcon = Ui.Icon(Icons.Shield, _ink.Secondary, 15, 1.8);
            var modeLabel = BarLabel(ModeText(tab));
            modeLabel.MaxWidth = 140; // «de la sesión · acepta ediciones» termina en «…» (el tooltip lo dice entero)
            var drawn = Icons.Shield;
            Border? mode = null;
            void PaintMode(Border b, bool hover)
            {
                var ink = hover ? _ink.Text : _ink.Secondary;
                b.Background = hover ? _ink.Pill : Brushes.Transparent;
                var icon = ModeIcon(CurrentMode(tab));
                if (icon != drawn) SetIcon(modeIcon, drawn = icon);
                Stroke(modeIcon, ink);
                var text = ModeText(tab);
                modeLabel.Text = text;
                modeLabel.Foreground = ink;
                modeLabel.IsVisible = !ComposerNarrow;
                var tip = $"{L.T("Los permisos de esta pestaña")}: {text}";
                Ui.AutomationName(b, tip);
                ToolTip.SetTip(b, tip);
            }
            var followable = claude;
            mode = BarChip(BarRow(modeIcon, modeLabel), () =>
            {
                var current = ModeChoice(tab);
                var modes = agent.Driver.Modes.Select(m => new DropList.Entry(m, ModeLabel(m), m == current));
                DropList.Show(mode!, _ink,
                    (followable ? modes.Prepend(new DropList.Entry(SessionModeChoice, L.T("el de la sesión"), tab.FollowsSession)) : modes).ToList(), choice =>
                    {
                        if (choice is null) return;
                        ChooseMode(tab, choice);
                        PaintMode(mode!, mode!.IsPointerOver);
                        Fit();
                    });
            }, PaintMode);
            // Llega con cada evento de la sesión: solo se vuelve a medir la barra si cambió lo que dice.
            _paintMode = () =>
            {
                var before = modeLabel.Text;
                PaintMode(mode, mode.IsPointerOver);
                if (modeLabel.Text != before) Fit();
            };
            refit.Add(() => PaintMode(mode, mode.IsPointerOver));
            Put(mode, 5);
        }

        Put(MicButton(tab), 6);

        // Enviar, siempre a la vista después del micrófono: tenue con la caja vacía, del acento cuando hay algo que enviar.
        _sendHover = false;
        // Tocarla con la lista de @ abierta: primero se cierra (con Intro, la lista elegiría).
        _send = Ui.Press(Ui.Icon(Icons.Send, _ink.Tertiary, 16, 1.8), () =>
        {
            HideMentions();
            Submit();
        }, (_, on) =>
        {
            _sendHover = on;
            PaintSend();
        }, L.T("Enviar"));
        _send.Width = 30;
        _send.Height = 30;
        _send.CornerRadius = new CornerRadius(9);
        _send.VerticalAlignment = VerticalAlignment.Center;
        if (Animate) _send.Transitions = [new BrushTransition { Property = Border.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(160) }];
        Put(_send, 7);

        var note = VoiceNoteRow();
        Grid.SetRow(note, 1);
        Grid.SetRow(bar, 2);
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        body.Children.Add(top);
        body.Children.Add(note);
        body.Children.Add(bar);
        var card = new Card(_ink, 14)
        {
            Margin = new Thickness(12, 0, 12, 12),
            Padding = new Thickness(8, 8, 8, 6),
            Child = body,
        };
        // Con el foco en lo escrito, el borde toma el acento (sin halo: ninguna tarjeta de la Console lo tiene).
        void PaintFocus() => card.BorderBrush = _input.IsFocused ? Ui.Translucent(_ink.Accent, 0.5) : _ink.Hairline;
        card.AddHandler(GotFocusEvent, (_, _) => PaintFocus(), handledEventsToo: true);
        card.AddHandler(LostFocusEvent, (_, _) => PaintFocus(), handledEventsToo: true);
        if (Animate) card.Transitions = [new BrushTransition { Property = Border.BorderBrushProperty, Duration = TimeSpan.FromMilliseconds(200) }];
        // El escalón de la barra: el que pide el ancho de la tarjeta y, si aun así no cabe (un especialista o unos permisos
        // de nombre largo), uno más; así la flecha y el micrófono nunca quedan cortados por la derecha.
        void Fit()
        {
            var start = available < ComposerTinyWidth ? 2 : available < ComposerNarrowWidth ? 1 : 0;
            for (var next = start; next <= 3; next++)
            {
                if (next != level)
                {
                    level = next;
                    (ComposerNarrow, ComposerTiny) = (next >= 1, next >= 2);
                    foreach (var repaint in refit) repaint();
                    Stack(next == 3);
                }
                // Avalonia guarda lo medido: si solo cambió un nombre adentro, devolvería el ancho de antes.
                foreach (var part in bar.GetVisualDescendants().OfType<Layoutable>()) part.InvalidateMeasure();
                bar.InvalidateMeasure();
                bar.Measure(Size.Infinity);
                // Lo que la barra tiene: la tarjeta menos su relleno (8 + 8) y su borde (1 + 1).
                if (bar.DesiredSize.Width <= available - 18) break;
            }
        }
        card.SizeChanged += (_, e) =>
        {
            // Crecer en alto (más líneas escritas) no cambia lo que cabe en la barra.
            if (Math.Abs(e.NewSize.Width - available) < 0.5 && level >= 0) return;
            available = e.NewSize.Width;
            Fit();
        };
        Fit();
        _composerText = () =>
        {
            PaintSend();
            if (!string.IsNullOrEmpty(_input.Text) && !DictatingHere) HideVoiceNote();
        };
        PaintSend();
        PaintDictation();

        var resumable = agent.Transcript.SessionId is not null || agent.Options.Resume is not null;
        _ended = EndedBar(agent.Paused
                ? tab.Hibernated
                    ? L.T("En pausa por estar quieta: se retoma al abrirla.")
                    : L.T("En pausa desde que se cerró Claupet Console: lo que escriba no llega hasta retomarla.")
                : L.T("Esta sesión terminó: lo que escriba no llega hasta retomarla."),
            claude && resumable ? L.T("Retomar la sesión") : L.T("Abrir de nuevo"), () => Reopen(tab));
        _ended.IsVisible = agent.Ended;
        var holder = new StackPanel();
        holder.Children.Add(_ended);
        // Arriba de la caja: cuándo se le pedirá que siga después del límite de uso, las corridas de los especialistas que
        // llamó esta pestaña, lo traído de otras sesiones para su próximo pedido y la lista de @ o # mientras se escribe.
        foreach (var above in new Control[] { _limitBar, _runsBar, _contextBar, _mentionBar })
        {
            if (above.Parent is Panel old) old.Children.Remove(above);
            holder.Children.Add(above);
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

    /// <summary>
    /// La flecha de enviar: del acento con algo escrito (y sin dictar); si no, tenue, y al pasar el mouse con fondo y la
    /// flecha del acento. Con el agente sin correr, PaintStatus la atenúa. Con la sesión terminada o en pausa, tocarla la
    /// retoma (Submit), y su tooltip lo dice.
    /// </summary>
    void PaintSend()
    {
        var ready = (_input.Text?.Trim().Length ?? 0) > 0 && !DictatingHere;
        _send.Background = ready ? _sendHover ? Ui.Translucent(_ink.Accent, 0.85) : _ink.Accent : _sendHover ? _ink.Pill : Brushes.Transparent;
        if (_send.Child is Viewbox arrow) Stroke(arrow, ready ? Ink.On(_ink.Accent) : _sendHover ? _ink.Accent : _ink.Tertiary);
        var resumes = _current is { Shell: null } tab && tab.Agent.Ended
            ? tab.Agent.Options.Kind == AgentKinds.Claude && (tab.Agent.Transcript.SessionId ?? tab.Agent.Options.Resume) is not null
                ? L.T("Retomar la sesión") : L.T("Abrir de nuevo")
            : null;
        ToolTip.SetTip(_send, resumes ?? L.T("Enviar (Intro)"));
    }

    /// <summary>Las barras del esfuerzo: cuántas van llenas (la posición del elegido entre los del agente; 0 sin elegido o si no está) y cuántas hay.</summary>
    internal static (int Level, int Count) EffortBars(IReadOnlyList<string> efforts, string? effort)
    {
        for (var i = 0; effort is not null && i < efforts.Count; i++)
            if (efforts[i] == effort) return (i + 1, efforts.Count);
        return (0, efforts.Count);
    }

    /// <summary>
    /// El ícono de un modo de permisos: los de Claude Code y Codex y sus parecidos de Gemini y Copilot (por ACP). Uno que no
    /// se conoce, o el de la sesión antes de saberlo, el escudo.
    /// </summary>
    internal static string ModeIcon(string? mode) => mode switch
    {
        "default" or "" or "agent" => Icons.Ask,
        "acceptEdits" or "autoEdit" => Icons.Pen,
        "plan" => Icons.Plan,
        "auto" or "yolo" or "autopilot" => Icons.Bolt,
        _ => Icons.Shield,
    };

    /// <summary>El modo de permisos que rige; null, el de la sesión y todavía no se sabe cuál es.</summary>
    static string? CurrentMode(Tab tab) => tab.Agent.PermissionMode ?? (tab.FollowsSession ? null : "default");

    static bool HasModes(TerminalAgent agent) => agent.Driver.Modes.Count > 0 && agent.Options.Kind != AgentKinds.OpenCode;

    /// <summary>La opción marcada en la lista de permisos.</summary>
    static string ModeChoice(Tab tab) => tab.FollowsSession ? SessionModeChoice : tab.Agent.PermissionMode ?? "default";

    /// <summary>
    /// Qué se le pide al agente con esa opción. Volver a la sesión es volver al modo con el que abrió; sin el agente
    /// abierto, no pedirle ninguno (null).
    /// </summary>
    static string? ModeFor(TerminalAgent agent, string choice) =>
        choice != SessionModeChoice ? choice : agent.Running ? agent.Transcript.SessionMode : null;

    /// <summary>
    /// Con qué permisos abre la próxima vez; null, los de la sesión. Si los subió un teléfono, los de antes: los suyos van
    /// aparte (PhoneModeWas) y vuelven solo si sigue vinculado.
    /// </summary>
    static string? ModeToReopen(Tab tab)
    {
        var choice = ModeChoice(tab);
        if (tab.PhoneMode is { } put && put.Mode == choice) choice = put.Before;
        return choice == SessionModeChoice ? null : tab.PhoneMode is null ? tab.Agent.PermissionMode : choice;
    }

    /// <summary>Los que le puso un teléfono y siguen puestos, o los que esperan a saber si sigue vinculado.</summary>
    static PhoneModePut? PhoneModeToKeep(Tab tab) => tab.PhoneMode is { } put && put.Mode == ModeChoice(tab) ? put : tab.PhoneModeWas;

    void ChooseMode(Tab tab, string choice)
    {
        tab.FollowsSession = choice == SessionModeChoice;
        tab.PhoneMode = UnderPlan(tab, choice);
        tab.PhoneModeWas = null;
        tab.Agent.SetPermissionMode(ModeFor(tab.Agent, choice));
        SaveOpen();
        SessionsChanged?.Invoke();
    }

    /// <summary>Adjuntar desde la caja: lo mismo que pegar archivos copiados (las imágenes con su marca, lo demás con su ruta).</summary>
    async Task AttachFilesAsync(Tab tab)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage) return;
        var picked = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true, Title = L.T("Adjuntar archivos") });
        var paths = picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count == 0) return;
        var added = await FilesForComposerAsync(paths, image => Attach(tab, image));
        // Si mientras se elegía se cambió de pestaña, no va a esta caja.
        if (added.Length == 0 || _current != tab) return;
        InsertInBox(added);
    }

    // ── Piezas de la barra ──────────────────────────────────────────────────────────────────

    TextBlock BarLabel(string text)
    {
        var label = Ui.Text(text, 12.5, _ink.Secondary);
        label.MaxWidth = 180;
        return label;
    }

    static StackPanel BarRow(Control lead, Control label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(lead);
        row.Children.Add(label);
        return row;
    }

    /// <summary>Una etiqueta de la barra; paint la pinta (en reposo o con el puntero encima). Sin onClick, es fija.</summary>
    static Border BarChip(Control content, Action? onClick, Action<Border, bool> paint)
    {
        var chip = onClick is null ? new Border { Child = content, Background = Brushes.Transparent } : Ui.Press(content, onClick, paint);
        chip.Height = 28;
        chip.Padding = new Thickness(8, 0);
        chip.CornerRadius = new CornerRadius(8);
        chip.VerticalAlignment = VerticalAlignment.Center;
        paint(chip, false);
        return chip;
    }

    /// <summary>Un botón de solo ícono de la barra (adjuntar), de 30 como el de enviar.</summary>
    Border BarButton(string icon, string name, Action onClick)
    {
        var glyph = Ui.Icon(icon, _ink.Secondary, 16, 1.8);
        var button = Ui.Press(glyph, onClick, (b, on) =>
        {
            b.Background = on ? _ink.Pill : Brushes.Transparent;
            Stroke(glyph, on ? _ink.Text : _ink.Secondary);
        }, name);
        button.Width = 30;
        button.Height = 30;
        button.CornerRadius = new CornerRadius(9);
        button.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(button, name);
        return button;
    }

    /// <summary>La cuenta como su inicial, en un círculo del color de éxito del tema.</summary>
    Border Avatar(string account)
    {
        var first = account.FirstOrDefault(char.IsLetterOrDigit);
        return new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = _ink.String,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = first == default ? "?" : char.ToUpperInvariant(first).ToString(),
                FontFamily = Ink.Sans,
                FontSize = 10.5,
                FontWeight = FontWeight.Bold,
                Foreground = Ink.On(_ink.String),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    static void Stroke(Viewbox icon, IBrush brush)
    {
        if (icon.Child is Avalonia.Controls.Shapes.Path path) path.Stroke = brush;
    }

    static void SetIcon(Viewbox icon, string data)
    {
        if (icon.Child is Avalonia.Controls.Shapes.Path path) path.Data = Geometry.Parse(data);
    }
}
