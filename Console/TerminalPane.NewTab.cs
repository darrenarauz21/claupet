namespace Claupet;

using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

/// <summary>
/// La pestaña nueva, como en el diseño: el botón + abre un menú chico, no un formulario. Arriba, el proyecto (se cambia tocándolo); después, qué abrir (Claude Code,
/// los otros agentes instalados o una de las terminales del equipo); los especialistas; con Claude Code, la cuenta, el
/// modelo y el esfuerzo, con el mismo selector que el menú de la caja; abajo, «Abrir». Va en tantas columnas como quepan
/// en la ventana (hasta tres), cada una con su desplazamiento. Sin pestañas, la sesión muestra un vacío con el mismo
/// botón. Ctrl+T lo abre desde cualquier lado de la Terminal.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>El botón + de la lista: de ahí sale el menú.</summary>
    Border? _addButton;
    /// <summary>El menú abierto (otro toque al + lo cierra).</summary>
    Popup? _newMenu;

    /// <summary>
    /// El ancho de cada columna del menú (sin el relleno de la tarjeta), lo que ocupa la línea entre dos columnas y lo que
    /// se deja libre a cada lado de la ventana.
    /// </summary>
    internal const double NewTabColumnWidth = 306, NewTabGap = 13, NewTabMargin = 40;

    /// <summary>Lo que tarda en desplegarse o recogerse una parte del menú (y en girar su chevron).</summary>
    internal static readonly TimeSpan FoldDuration = TimeSpan.FromMilliseconds(220);

    /// <summary>El chevron de lo que se despliega: hacia abajo recogido, hacia arriba desplegado.</summary>
    const string ChevronDown = Icons.Unfolded;

    /// <summary>Un chevron que gira (TransformOperationsTransition) al desplegar lo suyo.</summary>
    Viewbox Turner()
    {
        var chevron = Ui.Icon(ChevronDown, _ink.Tertiary, 13, 1.8);
        chevron.VerticalAlignment = VerticalAlignment.Center;
        chevron.RenderTransform = TransformOperations.Parse("rotate(0deg)");
        return chevron;
    }

    /// <summary>Gira el chevron: media vuelta desplegado; con animación si la Terminal la tiene.</summary>
    static void Turn(Viewbox chevron, bool open, bool animate)
    {
        chevron.Transitions = animate
            ? [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = FoldDuration, Easing = new Avalonia.Animation.Easings.CubicEaseOut() }]
            : null;
        chevron.RenderTransform = TransformOperations.Parse(open ? "rotate(180deg)" : "rotate(0deg)");
    }

    /// <summary>
    /// Una parte del menú que se despliega y se recoge: el alto (o el ancho, sideways) y la opacidad con una transición
    /// de FoldDuration que termina suave. Crece desde donde está y no corta lo de adentro: se mide antes de abrir y, al
    /// llegar, queda a su medida (si lo de adentro cambia, crece con él). Sin animación, cambia de golpe.
    /// </summary>
    internal sealed class Fold : Border
    {
        readonly bool _sideways;
        double? _target;

        public Fold(Control child, bool open, bool sideways = false)
        {
            Child = child;
            ClipToBounds = true;
            _sideways = sideways;
            Open = open;
            IsVisible = open;
        }

        /// <summary>Si está (o va quedando) desplegada.</summary>
        public bool Open { get; private set; }

        StyledProperty<double> Extent => _sideways ? WidthProperty : HeightProperty;

        public void Set(bool open, bool animate)
        {
            if (open == Open) return;
            Open = open;
            Transitions = null;
            _target = null;
            if (!animate || Child is null)
            {
                ClearValue(Extent);
                ClearValue(OpacityProperty);
                IsVisible = open;
                return;
            }
            var from = IsVisible ? (_sideways ? Bounds.Width : Bounds.Height) : 0;
            double to = 0;
            if (open)
            {
                // Lo que va a medir abierta, con el ancho (o el alto) que le da su lugar.
                var cross = Parent is Layoutable parent ? (_sideways ? double.PositiveInfinity : parent.Bounds.Width) : double.PositiveInfinity;
                Child.Measure(new Size(cross > 0 ? cross : double.PositiveInfinity, double.PositiveInfinity));
                to = _sideways ? Child.DesiredSize.Width : Child.DesiredSize.Height;
                if (!IsVisible) Opacity = 0;
                IsVisible = true;
            }
            SetValue(Extent, from);
            if (Math.Abs(from - to) < 0.5)
            {
                Finish(open);
                return;
            }
            var easing = new Avalonia.Animation.Easings.CubicEaseOut();
            Transitions =
            [
                new DoubleTransition { Property = Extent, Duration = FoldDuration, Easing = easing },
                new DoubleTransition { Property = OpacityProperty, Duration = FoldDuration, Easing = easing },
            ];
            _target = to;
            SetValue(Extent, to);
            Opacity = open ? 1 : 0;
            // Por si el último cuadro no llega justo a la medida: al pasar su tiempo, termina igual.
            var mine = ++_turn;
            DispatcherTimer.RunOnce(() =>
            {
                if (mine == _turn && _target is not null) Finish(Open);
            }, FoldDuration + TimeSpan.FromMilliseconds(120));
        }

        int _turn;

        void Finish(bool open)
        {
            _target = null;
            Transitions = null;
            if (open)
            {
                ClearValue(Extent);
                ClearValue(OpacityProperty);
            }
            else IsVisible = false;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            // La transición llegó a su medida (un cuadro de la animación, no el valor pedido): queda abierta a su medida o escondida.
            if (_target is { } target && change.Property == Extent && change.Priority == Avalonia.Data.BindingPriority.Animation
                && change.NewValue is double now && Math.Abs(now - target) < 0.01)
                Finish(Open);
        }
    }

    /// <summary>Cuántas columnas tuvo el último menú de la pestaña nueva que se abrió (para las pruebas).</summary>
    internal int NewTabColumnsShown { get; private set; }

    /// <summary>El ancho de la tarjeta con tantas columnas: con una, los 318 de siempre.</summary>
    internal static double NewTabWidth(int columns) => columns * NewTabColumnWidth + (columns - 1) * NewTabGap + 12;

    /// <summary>
    /// Cuántas columnas lleva el menú en una ventana de ese ancho: las que quepan dejando NewTabMargin a cada lado, sin
    /// pasar de las secciones que hay (sin especialistas, dos) y al menos una.
    /// </summary>
    internal static int NewTabColumns(double windowWidth, int sections)
    {
        var columns = 1;
        while (columns < sections && NewTabWidth(columns + 1) <= windowWidth - 2 * NewTabMargin) columns++;
        return columns;
    }

    /// <summary>La marca de cada agente, como en la lista: ✻ Claude Code, cx Codex, ✦ Gemini, gh Copilot, oc OpenCode.</summary>
    static string AgentMark(string kind) => kind switch
    {
        AgentKinds.Codex => "cx",
        AgentKinds.Gemini => "✦",
        AgentKinds.Copilot => "gh",
        AgentKinds.OpenCode => "oc",
        _ => "✻",
    };

    /// <summary>El esfuerzo en palabras (Claude Code los llama low, medium, high, xhigh y max).</summary>
    static string EffortLabel(string? effort) => effort switch
    {
        null or "" => L.T("por defecto"),
        "low" => L.T("bajo"),
        "medium" => L.T("medio"),
        "high" => L.T("alto"),
        "xhigh" => L.T("muy alto"),
        "max" => L.T("máximo"),
        _ => effort,
    };

    /// <summary>La terminal que abre «Nueva terminal aquí»: la de Ajustes › Terminal o, si no está, la primera del equipo.</summary>
    ShellChoice? DefaultShell =>
        Shells.Available().FirstOrDefault(s => s.Id == _look.DefaultShell) ?? Shells.Available().FirstOrDefault();

    void ShowNew() => ShowNew(null);

    /// <summary>De qué rama sale una sesión nueva: la última elegida en ese proyecto, si sigue estando; si no, la principal.</summary>
    static string SourceBranch(string project, string? last) =>
        last is not null && SessionWorktrees.HasBranch(project, last) ? last : SessionWorktrees.Default(project) ?? GitBranch.Of(project) ?? "main";

    /// <summary>Abre el menú de la pestaña nueva bajo anchor (el +, si no se dice), para abrir en folder (o donde se está).</summary>
    void ShowNew(string? folder, Control? anchor = null)
    {
        if (_newMenu is { IsOpen: true } open)
        {
            open.IsOpen = false;
            return;
        }
        anchor ??= _addButton is { } add && TopLevel.GetTopLevel(add) is not null && add.IsEffectivelyVisible ? add : this;
        if (Ui.Host(anchor) is not { } host) return;

        var recents = TerminalRecents.Load();
        var where = folder is not null && Directory.Exists(folder) ? folder
            : _current?.Agent.Options.Folder is { } here && Directory.Exists(here) ? here
            : recents.Folders.FirstOrDefault(Directory.Exists) ?? global::Claupet.Account.Home;
        // Desde una pestaña en su propio worktree, la sesión nueva es del mismo proyecto.
        where = SessionWorktrees.ProjectOf(where);
        // Con un agente o un especialista, la sesión empieza en su propio worktree, desde la rama de origen al día.
        var ownWorktree = true;
        // La rama de origen: la última elegida en ese proyecto, si sigue estando; si no, la principal.
        string SourceOf(string project) => SourceBranch(project, _projects.WorktreeOf(project)?.SourceBranch);
        var source = SourceOf(where);
        var accounts = Accounts();
        var shells = Shells.Available();
        var kinds = new List<(string Id, string Mark, string Name, string? Note, bool Accent)> { ("agente:" + AgentKinds.Claude, "✻", "Claude Code", null, true) };
        kinds.AddRange(AgentKinds.Available().Where(k => k != AgentKinds.Claude).Select(k => ("agente:" + k, AgentMark(k), AgentKinds.Label(k), (string?)null, false)));
        kinds.AddRange(shells.Select(s => (s.Id, ">_", s.Label, s == DefaultShell && shells.Count > 1 ? L.T("por defecto") : null, false)));

        // Los especialistas (experimental), debajo de los agentes.
        var specialists = Specialists.All();
        var choice = kinds.Any(k => k.Id == recents.Kind) ? recents.Kind! : kinds[0].Id;
        var account = accounts.FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, recents.Account ?? "")) ?? accounts.FirstOrDefault();
        string? model = recents.Model, effort = recents.Effort;
        // Compacto (lo de siempre) o con más opciones: se recuerda entre aperturas. Las secciones del resumen se despliegan
        // también por su cuenta (las terminales y la cuenta con el modelo), sin recordarse.
        var expanded = recents.MoreOptions;
        bool shellsOpen = false, claudeOpen = false;

        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            VerticalOffset = 6,
            IsLightDismissEnabled = true,
            ShouldUseOverlayLayer = true,
        };
        _newMenu = popup;
        var paints = new List<Action>();
        var choosing = false;
        Border card = null!; // se arma al final: lo usa la lista de proyectos, que se abre con el menú ya a la vista
        var mainView = new DockPanel(); // las columnas y «Abrir»; se llena al final
        // En una ventana baja el menú se desplaza: si no, «Abrir» quedaba fuera de la pantalla.
        var scroller = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = Math.Max(240, host.Bounds.Height - 32) };
        void Paint()
        {
            foreach (var paint in paints) paint();
        }

        var list = new StackPanel { Spacing = 1 };
        // Primero, en qué proyecto: es lo que más cambia y lo primero que se busca.
        list.Children.Add(MenuLabel(L.T("Proyecto")));
        var placeName = Ui.Text("", 13, _ink.Text, FontWeight.SemiBold);
        var placePath = Ui.Text("", 11.5, _ink.Tertiary, family: Mono);
        placePath.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        bool Isolated() => ownWorktree && !shells.Any(s => s.Id == choice) && SessionWorktrees.Locate(where) is not null;
        void PaintPlace()
        {
            var name = FolderName(where);
            // El proyecto, con la rama de la que sale el worktree; sin worktree propio, con la rama en que está su carpeta.
            var branch = Isolated() ? source : GitBranch.Of(where);
            placeName.Text = branch is not null ? $"{name} · {branch}" : name;
            placePath.Text = Isolated() ? SessionWorktrees.NewName(SessionWorktrees.Locate(where)!.MainRoot ?? where, DateTime.Now).Path : where;
            ToolTip.SetTip(placePath, placePath.Text);
        }
        PaintPlace();
        var placeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var placeIcon = Ui.Icon(Icons.FileFolder, _ink.Accent, 16, 1.8);
        placeIcon.Margin = new Thickness(0, 0, 10, 0);
        placeRow.Children.Add(placeIcon);
        var placeText = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        placeText.Children.Add(placeName);
        placeText.Children.Add(placePath);
        Grid.SetColumn(placeText, 1);
        placeRow.Children.Add(placeText);
        var placeChange = Ui.Text(L.T("Cambiar"), 12, _ink.Accent);
        placeChange.Margin = new Thickness(10, 0, 2, 0);
        Grid.SetColumn(placeChange, 2);
        placeRow.Children.Add(placeChange);
        var placeButton = Ui.Press(placeRow, () => ShowProjects(), (b, on) => b.Background = on ? _ink.Track : _ink.Pill, L.T("Cambiar de proyecto"));
        placeButton.Background = _ink.Pill;
        placeButton.Padding = new Thickness(10, 7);
        placeButton.Margin = new Thickness(4, 0, 4, 2);
        placeButton.CornerRadius = new CornerRadius(9);
        ToolTip.SetTip(placeButton, L.T("Cambiar de proyecto"));
        list.Children.Add(placeButton);

        // El worktree propio: solo con un agente o un especialista, y en un repositorio de git.
        var isolate = new StackPanel { Spacing = 0, Margin = new Thickness(4, 2, 4, 0) };
        var isolateRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(10, 4, 4, 0) };
        var isolateIcon = Ui.Icon(BranchIcon, _ink.Tertiary, 14, 1.8);
        isolateIcon.Margin = new Thickness(0, 0, 10, 0);
        isolateRow.Children.Add(isolateIcon);
        var isolateName = Ui.Text(L.T("Worktree propio"), 13, _ink.Text);
        isolateName.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(isolateName, 1);
        isolateRow.Children.Add(isolateName);
        var isolateSwitch = new Border { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(isolateSwitch, 2);
        isolateRow.Children.Add(isolateSwitch);
        ToolTip.SetTip(isolateRow, L.T("Empezar en una carpeta y una rama propias, desde la rama de origen"));
        isolate.Children.Add(isolateRow);
        // Desde qué rama sale: se cambia tocándola (las ramas locales y las de origin).
        var sourceRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var sourceLabel = Ui.Text(L.T("Desde"), 12, _ink.Tertiary);
        sourceLabel.VerticalAlignment = VerticalAlignment.Center;
        sourceLabel.Margin = new Thickness(0, 0, 8, 0);
        sourceRow.Children.Add(sourceLabel);
        var sourceName = Ui.Text("", 12.5, _ink.Text, family: Mono);
        sourceName.VerticalAlignment = VerticalAlignment.Center;
        sourceName.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(sourceName, 1);
        sourceRow.Children.Add(sourceName);
        var sourceChange = Ui.Text(L.T("Cambiar"), 12, _ink.Accent);
        sourceChange.VerticalAlignment = VerticalAlignment.Center;
        sourceChange.Margin = new Thickness(10, 0, 2, 0);
        Grid.SetColumn(sourceChange, 2);
        sourceRow.Children.Add(sourceChange);
        var sourceButton = Ui.Press(sourceRow, () => ShowSources(), (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, L.T("Elegir la rama de origen"));
        sourceButton.Padding = new Thickness(8, 4);
        sourceButton.Margin = new Thickness(26, 2, 0, 0);
        sourceButton.CornerRadius = new CornerRadius(8);
        ToolTip.SetTip(sourceButton, L.T("La rama desde la que empieza el worktree"));
        isolate.Children.Add(sourceButton);
        var isolateNote = Ui.Text("", 11.5, _ink.Tertiary);
        isolateNote.TextWrapping = TextWrapping.Wrap;
        isolateNote.Margin = new Thickness(34, 2, 6, 4);
        isolate.Children.Add(isolateNote);
        var worktreeFold = new Fold(isolate, expanded);
        list.Children.Add(worktreeFold);
        paints.Add(() =>
        {
            isolate.IsVisible = !shells.Any(s => s.Id == choice) && SessionWorktrees.Locate(where) is not null;
            isolateSwitch.Child = Switch(ownWorktree, on =>
            {
                ownWorktree = on;
                Paint();
            });
            var main = SessionWorktrees.Default(where) ?? "main";
            sourceButton.IsVisible = ownWorktree;
            sourceName.Text = source;
            var prepared = _projects.WorktreeOf(where)?.Setup is { Length: > 0 } ? " " + L.T("Antes de abrir el agente corre la preparación del proyecto.") : "";
            isolateNote.Text = ownWorktree
                ? L.T("Empieza desde {0} al día, en su propia rama. La carpeta del proyecto no se toca.", source) + prepared
                : GitBranch.Of(where) is { } now && now != main
                    ? L.T("Abre en la carpeta del proyecto tal como está: en la rama {0}.", now)
                    : L.T("Abre en la carpeta del proyecto.");
        });
        paints.Add(PaintPlace);
        list.Children.Add(MenuRule());

        list.Children.Add(MenuLabel(L.T("Abrir con")));
        // Los agentes siempre a la vista; las terminales, en compacto, detrás de «Más» (salvo que la elegida sea una).
        var shellRows = new StackPanel { Spacing = 1 };
        foreach (var kind in kinds)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*,Auto") };
            var mark = Ui.Text(kind.Mark, 11.5, kind.Accent ? _ink.Accent : _ink.Tertiary, family: Mono);
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            mark.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(mark);
            var name = Ui.Text(kind.Name, 13, _ink.Text);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            if (kind.Note is { } note)
            {
                var small = Ui.Text(note, 11.5, _ink.Tertiary);
                small.VerticalAlignment = VerticalAlignment.Center;
                small.Margin = new Thickness(8, 0, 2, 0);
                Grid.SetColumn(small, 2);
                row.Children.Add(small);
            }
            var id = kind.Id;
            Border? item = null;
            item = Ui.Press(row, () =>
            {
                // Un segundo toque en la que ya está elegida la abre.
                if (choice == id) OpenChosen();
                else
                {
                    choice = id;
                    Paint();
                }
            }, (b, on) => b.Background = PickBackground(choice == id, Lit(b, on)), kind.Name);
            item.Height = 32;
            item.Padding = new Thickness(4, 0, 8, 0);
            item.CornerRadius = new CornerRadius(8);
            void PaintItem() => item.Background = PickBackground(choice == id, Lit(item, item.IsPointerOver));
            paints.Add(PaintItem);
            LightOnFocus(item, PaintItem);
            (shells.Any(s => s.Id == id) ? shellRows : list).Children.Add(item);
        }

        // Los especialistas (experimental): cada uno abre su agente con sus instrucciones y sus herramientas.
        var people = new StackPanel { Spacing = 1 };
        if (specialists.Count > 0) people.Children.Add(MenuLabel(L.T("Especialistas")));
        foreach (var specialist in specialists)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*,Auto") };
            var color = new SolidColorBrush(Color.Parse(specialist.Color));
            var face = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(7),
                Background = Ui.Translucent(color, 0.15),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = Ui.Icon(SpecialistsPane.Glyphs.TryGetValue(specialist.Glyph, out var glyph) ? glyph : SpecialistsPane.Icon, color, 12, 1.9),
            };
            row.Children.Add(face);
            var name = Ui.Text(specialist.Name, 13, _ink.Text);
            name.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            var mark = Ui.Text(SpecialistsPane.MarkOf(specialist.Agent), 11, _ink.Tertiary, family: Mono);
            mark.Margin = new Thickness(8, 0, 2, 0);
            Grid.SetColumn(mark, 2);
            row.Children.Add(mark);
            var id = "especialista:" + specialist.Id;
            Border? item = null;
            item = Ui.Press(row, () =>
            {
                if (choice == id) OpenChosen();
                else
                {
                    choice = id;
                    Paint();
                }
            }, (b, on) => b.Background = PickBackground(choice == id, Lit(b, on)), specialist.Name);
            item.Height = 32;
            item.Padding = new Thickness(4, 0, 8, 0);
            item.CornerRadius = new CornerRadius(8);
            ToolTip.SetTip(item, specialist.Role.Length > 0 ? specialist.Role : specialist.Name);
            void PaintItem() => item.Background = PickBackground(choice == id, Lit(item, item.IsPointerOver));
            paints.Add(PaintItem);
            LightOnFocus(item, PaintItem);
            people.Children.Add(item);
        }
        // Con Claude Code: la cuenta, el modelo y el esfuerzo. Los otros agentes los eligen en la sesión, con lo que dicen tener.
        // La sección se arma con el selector de la caja; con la ventana ancha va dos veces: debajo del resumen y en su columna.
        Control ClaudeSection()
        {
            var section = new StackPanel { Spacing = 1 };
            if (accounts.Count > 0)
            {
                section.Children.Add(MenuLabel(L.T("Con la cuenta")));
                var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
                foreach (var a in accounts)
                {
                    var state = AssistantAccounts.StatusOf(a, new Dictionary<string, UsageSnapshot>());
                    var dot = state.State == AccountReady.Ready ? Added : state.State == AccountReady.AtLimit ? _ink.Warn : _ink.Danger;
                    var option = MenuOption(a.Label, () => account == a, () =>
                    {
                        account = a;
                        Paint();
                    }, dot: dot);
                    ToolTip.SetTip(option.Chip, state.Text);
                    paints.Add(option.Paint);
                    row.Children.Add(option.Chip);
                }
                section.Children.Add(row);
            }
            section.Children.Add(MenuLabel(L.T("Modelo y esfuerzo")));
            // Los alias de Claude Code y lo más nuevo que todavía no tiene alias (ClaudeModels); los anteriores y opusplan se
            // eligen en la sesión, con su etiqueta. Por grupo y con el esfuerzo en una fila, como en el menú de la caja.
            string[] main = ["", .. ClaudeModels.Featured(ClaudeModels.Known)];
            var models = ModelList(model is { Length: > 0 } last && !main.Contains(last) ? [.. main, last] : main, () => model, value =>
            {
                model = value;
                Paint();
            }, paints);
            section.Children.Add(models.View);
            var efforts = EffortPicker([null, .. Launcher.Efforts], () => effort, value =>
            {
                effort = value;
                Paint();
            }, paints);
            efforts.Margin = new Thickness(0, 6, 0, 4);
            section.Children.Add(efforts);
            return section;
        }

        // Las columnas de más opciones, si la ventana es ancha: los especialistas y la cuenta con el modelo, al lado.
        List<Control> extra = specialists.Count > 0 ? [people, new Panel()] : [new Panel()];
        var columns = NewTabColumns(host.Bounds.Width, extra.Count + 1);
        NewTabColumnsShown = columns;
        var wide = columns > 1;
        bool IsClaude() => choice == "agente:" + AgentKinds.Claude;
        bool IsShell() => shells.Any(s => s.Id == choice);
        // Abre o cierra las partes del menú (Unfold, más abajo: los botones de antes ya lo llaman).
        Action<bool> refold = _ => { };
        Action focusMenu = () => { };
        // En compacto, las terminales van siempre detrás de «Más», salvo que la elegida sea una terminal.
        bool ShellsShown() => expanded || shellsOpen || IsShell();

        // «Más»: las terminales recogidas, en compacto.
        var moreRow = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*") };
        var moreIcon = Ui.Icon(ChevronDown, _ink.Tertiary, 13, 1.8);
        moreIcon.HorizontalAlignment = HorizontalAlignment.Center;
        moreRow.Children.Add(moreIcon);
        var moreText = Ui.Text(L.T("Más"), 13, _ink.Secondary);
        moreText.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(moreText, 1);
        moreRow.Children.Add(moreText);
        Border? moreButton = null;
        moreButton = Ui.Press(moreRow, () =>
        {
            shellsOpen = true;
            focusMenu(); // este botón se recoge: con el foco en él, las teclas se iban fuera del menú
            refold(true);
        }, (b, on) => PaintMore(on), L.T("Más terminales"));
        void PaintMore(bool hover)
        {
            var lit = Lit(moreButton!, hover);
            moreButton!.Background = lit ? _ink.Pill : Brushes.Transparent;
            moreText.Foreground = lit ? _ink.Text : _ink.Secondary;
        }
        LightOnFocus(moreButton, () => PaintMore(moreButton.IsPointerOver));
        moreButton.Height = 32;
        moreButton.Padding = new Thickness(4, 0, 8, 0);
        moreButton.CornerRadius = new CornerRadius(8);
        ToolTip.SetTip(moreButton, L.T("Más terminales"));
        var moreFold = new Fold(moreButton, shells.Count > 0 && !ShellsShown());
        list.Children.Add(moreFold);
        var shellsFold = new Fold(shellRows, ShellsShown());
        list.Children.Add(shellsFold);

        // Con la ventana angosta, los especialistas van en esta misma columna.
        var peopleFold = new Fold(new StackPanel { Children = { MenuRule() } }, expanded && specialists.Count > 0);
        if (!wide && specialists.Count > 0)
        {
            ((StackPanel)peopleFold.Child!).Children.Add(people);
            list.Children.Add(peopleFold);
        }

        // El resumen: la cuenta, el modelo y su esfuerzo en una línea; tocarla despliega su sección debajo.
        var summaryIcon = Ui.Icon(Icons.Model, _ink.Secondary, 15, 1.8);
        var summaryText = Ui.Text("", 12.5, _ink.Secondary);
        var summaryBars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        var summaryWord = Ui.Text("", 12.5, _ink.Secondary);
        var summaryLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        summaryLine.Children.Add(summaryIcon);
        summaryLine.Children.Add(summaryText);
        summaryLine.Children.Add(summaryBars);
        summaryLine.Children.Add(summaryWord);
        var summaryChevron = Turner();
        var summaryRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        summaryRow.Children.Add(summaryLine);
        Grid.SetColumn(summaryChevron, 1);
        summaryRow.Children.Add(summaryChevron);
        var summaryHover = false;
        Border? summaryButton = null;
        void PaintSummary()
        {
            var lit = Lit(summaryButton!, summaryHover);
            var ink = lit || claudeOpen ? _ink.Text : _ink.Secondary;
            summaryButton!.Background = lit ? _ink.Pill : Brushes.Transparent;
            Stroke(summaryIcon, ink);
            var name = model is { Length: > 0 } m ? Format.ModelChoice(m) : L.T("modelo por defecto");
            summaryText.Text = account is { } a ? $"{a.Label} · {name}" : name;
            summaryText.Foreground = summaryWord.Foreground = ink;
            var (level, count) = EffortBars(Launcher.Efforts, effort);
            DrawBars(summaryBars, level, level > 0 ? count : 0, _ink.Accent);
            summaryBars.IsVisible = level > 0;
            summaryWord.Text = effort is { } e ? EffortLabel(e) : "";
            summaryWord.IsVisible = effort is not null;
            var both = summaryText.Text + (effort is { } f ? $" · {EffortLabel(f)}" : "");
            Ui.AutomationName(summaryButton, L.T("Cuenta y modelo: {0}", both));
            ToolTip.SetTip(summaryButton, $"{both}. {L.T("Toque para elegir la cuenta, el modelo y el esfuerzo.")}");
        }
        summaryButton = Ui.Press(summaryRow, () =>
        {
            claudeOpen = !claudeOpen;
            refold(true);
        }, (_, on) =>
        {
            summaryHover = on;
            PaintSummary();
        });
        // Del alto de las filas de «Abrir con».
        summaryButton.Height = 32;
        LightOnFocus(summaryButton, PaintSummary);
        summaryButton.Padding = new Thickness(10, 0, 8, 0);
        summaryButton.CornerRadius = new CornerRadius(8);
        var summaryFold = new Fold(new StackPanel { Spacing = 1, Children = { MenuRule(), summaryButton } }, IsClaude() && !expanded);
        list.Children.Add(summaryFold);
        paints.Add(PaintSummary);

        // Debajo del resumen, su sección completa (con la ventana angosta y más opciones, también aquí).
        bool InlineShown() => IsClaude() && (wide ? !expanded && claudeOpen : expanded || claudeOpen);
        var inlineRule = MenuRule();
        var inlineFold = new Fold(new StackPanel { Spacing = 1, Children = { inlineRule, ClaudeSection() } }, InlineShown());
        list.Children.Add(inlineFold);

        // Las columnas de al lado (ventana ancha y más opciones): la segunda con los especialistas; la tercera con la
        // cuenta, el modelo y el esfuerzo (con dos, debajo de la segunda). Con otro agente, esa sección queda apagada y
        // dice por qué si va sola en su columna.
        var claudeAlone = false;
        var claudeNote = MenuNote(L.T("Solo con Claude Code. Los otros agentes eligen la cuenta y el modelo dentro de la sesión."));
        claudeNote.TextWrapping = TextWrapping.Wrap;
        var claudeRule = MenuRule();
        var claudeOnly = new StackPanel { Spacing = 1 };
        var claudeBlock = new StackPanel { Spacing = 1 };
        var side = new Grid();
        if (wide)
        {
            claudeOnly.Children.Add(claudeRule);
            claudeOnly.Children.Add(ClaudeSection());
            claudeBlock.Children.Add(claudeNote);
            claudeBlock.Children.Add(claudeOnly);
            extra[^1] = claudeBlock;
            for (var c = 0; c < columns - 1; c++)
            {
                var stack = new StackPanel { Spacing = 1 };
                // La última columna se lleva lo que sobra (con dos columnas, los especialistas y la cuenta juntos).
                foreach (var section in c < columns - 2 ? [extra[c]] : extra.Skip(c))
                {
                    if (stack.Children.Count > 0 && section != claudeBlock) stack.Children.Add(MenuRule());
                    stack.Children.Add(section);
                }
                if (stack.Children.Contains(claudeBlock)) claudeAlone = stack.Children.Count == 1;
                side.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
                var line = new Border { Width = 1, Background = _ink.Hairline, Margin = new Thickness(NewTabGap / 2 - 0.5, 4) };
                Grid.SetColumn(line, side.ColumnDefinitions.Count - 1);
                side.Children.Add(line);
                side.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(NewTabColumnWidth)));
                var column = new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                Grid.SetColumn(column, side.ColumnDefinitions.Count - 1);
                side.Children.Add(column);
            }
            claudeRule.IsVisible = !claudeAlone;
        }
        var sideFold = new Fold(side, wide && expanded, sideways: true);
        paints.Add(() =>
        {
            var claude = IsClaude();
            claudeBlock.IsVisible = claude || claudeAlone;
            claudeNote.IsVisible = !claude;
            claudeOnly.IsEnabled = claude;
            claudeOnly.Opacity = claude ? 1 : 0.4;
            inlineRule.IsVisible = !summaryFold.Open;
        });

        // «Más opciones» o «Menos opciones», con su chevron que gira; Tab llega aquí y Intro o Espacio lo despliega.
        var moreOptionsText = Ui.Text("", 12.5, _ink.Secondary);
        var moreOptionsChevron = Turner();
        var moreOptionsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        moreOptionsRow.Children.Add(moreOptionsText);
        moreOptionsRow.Children.Add(moreOptionsChevron);
        Border? moreOptions = null;
        moreOptions = Ui.Press(moreOptionsRow, () =>
        {
            expanded = !expanded;
            TerminalRecents.RememberMoreOptions(expanded);
            refold(true);
        }, (b, on) => PaintMoreOptionsHover(on));
        void PaintMoreOptionsHover(bool hover)
        {
            var lit = Lit(moreOptions!, hover);
            moreOptions!.Background = lit ? _ink.Pill : Brushes.Transparent;
            moreOptionsText.Foreground = lit ? _ink.Text : _ink.Secondary;
        }
        LightOnFocus(moreOptions, () => PaintMoreOptionsHover(moreOptions.IsPointerOver));
        moreOptions.Height = 28;
        moreOptions.Padding = new Thickness(10, 0, 8, 0);
        moreOptions.CornerRadius = new CornerRadius(8);
        moreOptions.VerticalAlignment = VerticalAlignment.Center;
        void PaintMoreOptions()
        {
            moreOptionsText.Text = expanded ? L.T("Menos opciones") : L.T("Más opciones");
            Ui.AutomationName(moreOptions, moreOptionsText.Text);
            ToolTip.SetTip(moreOptions, expanded
                ? L.T("Volver al menú compacto")
                : L.T("El worktree propio, los especialistas, todos los modelos y las terminales"));
        }
        paints.Add(PaintMoreOptions);

        // Abre o cierra cada parte según el modo y lo elegido: con animación (alto y opacidad) si la Terminal la tiene.
        void Unfold(bool animate = true)
        {
            animate &= Animate;
            worktreeFold.Set(expanded, animate);
            shellsFold.Set(ShellsShown(), animate);
            moreFold.Set(shells.Count > 0 && !ShellsShown(), animate);
            peopleFold.Set(expanded && specialists.Count > 0, animate);
            summaryFold.Set(IsClaude() && !expanded, animate);
            inlineFold.Set(InlineShown(), animate);
            sideFold.Set(wide && expanded, animate);
            Turn(moreOptionsChevron, expanded, animate);
            Turn(summaryChevron, InlineShown(), animate);
            Paint();
        }
        refold = animate => Unfold(animate);
        // Elegir otro agente o terminal también cambia lo que se ve (el resumen solo va con Claude Code).
        paints.Insert(0, () =>
        {
            if (summaryFold.Open != (IsClaude() && !expanded) || inlineFold.Open != InlineShown() || shellsFold.Open != ShellsShown())
                Dispatcher.UIThread.Post(() => refold(true));
        });

        // Lo que se recorre con las flechas: lo que se ve de los agentes, las terminales y los especialistas.
        List<string> Order() => [.. kinds.Where(k => !shells.Any(s => s.Id == k.Id) || ShellsShown()).Select(k => k.Id)
            .Concat(expanded ? specialists.Select(x => "especialista:" + x.Id) : [])];

        // «Abrir», siempre a la vista abajo a la derecha (las columnas se desplazan encima); a la izquierda, más opciones.
        var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 6, 0, 0) };
        foot.Children.Add(moreOptions);
        var go = TextButton(L.T("Abrir"), OpenChosen, accent: true);
        Grid.SetColumn(go, 2);
        foot.Children.Add(go);
        DockPanel.SetDock(foot, Avalonia.Controls.Dock.Bottom);

        // La primera columna, angosta y con su propio desplazamiento; las de al lado se despliegan a lo ancho.
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"{NewTabColumnWidth},Auto") };
        grid.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Grid.SetColumn(sideFold, 1);
        grid.Children.Add(sideFold);
        mainView.Children.Add(foot);
        mainView.Children.Add(grid);

        card = new Card(_ink, 12)
        {
            Padding = new Thickness(5),
            MaxHeight = Math.Max(240, host.Bounds.Height - 32),
            BoxShadow = _ink.DialogShadow,
            Focusable = true,
            Opacity = 0,
            Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(110) }],
        };
        // Ancho, no se pega al borde derecho de la ventana: se corre a la izquierda lo justo para dejar un margen. Se mide
        // con las columnas desplegadas, para que al desplegarlas el menú crezca desde donde está, sin saltar.
        var left = anchor.TranslatePoint(default, host)?.X ?? 0;
        var overflow = left + NewTabWidth(columns) - (host.Bounds.Width - FloatingMargin);
        if (overflow > 0) popup.HorizontalOffset = -Math.Min(overflow, Math.Max(0, left - FloatingMargin));
        focusMenu = () => card.Focus();
        card.KeyDown += (_, e) =>
        {
            if (choosing)
            {
                if (e.Key != Key.Escape) return;
                ShowMain();
                e.Handled = true;
                return;
            }
            var order = Order();
            var at = order.IndexOf(choice);
            switch (e.Key)
            {
                case Key.Enter:
                    OpenChosen();
                    break;
                case Key.Escape:
                    popup.IsOpen = false;
                    break;
                case Key.Down:
                    choice = order[(at + 1) % order.Count];
                    Paint();
                    break;
                case Key.Up:
                    choice = order[at <= 0 ? order.Count - 1 : at - 1];
                    Paint();
                    break;
                default:
                    return;
            }
            e.Handled = true;
        };

        // Los proyectos van dentro de este mismo menú: una lista encima de él quedaba colgando de algo que se cierra solo.
        void ShowMain()
        {
            choosing = false;
            scroller.Content = null;
            card.Child = mainView;
            card.Focus();
        }

        // Una página dentro del menú (los proyectos, la rama de origen), a todo su ancho.
        void ShowPage(Control page)
        {
            choosing = true;
            scroller.Content = page;
            card.Child = scroller;
        }

        void Chosen(string folder)
        {
            where = SessionWorktrees.ProjectOf(folder);
            source = SourceOf(where);
            Paint();
            ShowMain();
        }

        // La rama de origen va dentro de este mismo menú, como los proyectos: un buscador y las ramas (la principal primero).
        void ShowSources()
        {
            choosing = true;
            var page = new StackPanel { Spacing = 1 };
            var backRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            backRow.Children.Add(Ui.Icon("M15,6 L9,12 L15,18", _ink.Secondary, 13, 2));
            backRow.Children.Add(Ui.Text(L.T("Rama de origen"), 13, _ink.Text, FontWeight.SemiBold));
            var back = Ui.Press(backRow, ShowMain, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, L.T("Volver"));
            back.Padding = new Thickness(10, 7);
            back.CornerRadius = new CornerRadius(8);
            page.Children.Add(back);
            var (field, filter) = SearchBox(L.T("Buscar una rama"));
            field.Margin = new Thickness(6, 2, 6, 4);
            page.Children.Add(field);
            var rows = new StackPanel { Spacing = 1 };
            page.Children.Add(rows);
            var main = SessionWorktrees.Default(where);
            var at = where;
            IReadOnlyList<string>? all = null;
            var shown = new List<string>();
            void Pick(string name)
            {
                source = name;
                Paint();
                ShowMain();
            }
            void Fill()
            {
                rows.Children.Clear();
                shown.Clear();
                if (all is null)
                {
                    rows.Children.Add(MenuNote(L.T("Leyendo las ramas…")));
                    return;
                }
                var text = filter.Text?.Trim() ?? "";
                // La principal y la elegida arriba; después las demás, la más reciente primero.
                var ordered = new[] { main, source }.OfType<string>().Where(all.Contains).Concat(all).Distinct(StringComparer.Ordinal);
                shown.AddRange(ordered.Where(b => text.Length == 0 || b.Contains(text, StringComparison.OrdinalIgnoreCase)).Take(40));
                if (shown.Count == 0) rows.Children.Add(MenuNote(all.Count == 0 ? L.T("No se pudieron leer las ramas.") : L.T("Ninguna rama coincide.")));
                foreach (var name in shown) rows.Children.Add(SourceRow(name, name == source, name == main, () => Pick(name)));
            }
            filter.TextChanged += (_, _) => Fill();
            filter.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || shown.Count == 0) return;
                e.Handled = true;
                Pick(shown[0]);
            };
            Fill();
            ShowPage(page);
            _ = Task.Run(async () =>
            {
                var found = await SessionWorktrees.SourceBranchesAsync(at);
                Dispatcher.UIThread.Post(() =>
                {
                    if (at != where) return;
                    all = found;
                    Fill();
                });
            });
            // La página todavía no está en la ventana: el foco se pide cuando ya se acomodó.
            Dispatcher.UIThread.Post(() => filter.Focus(), DispatcherPriority.Background);
        }

        void ShowProjects()
        {
            choosing = true;
            var page = new StackPanel { Spacing = 1 };
            var backRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            backRow.Children.Add(Ui.Icon("M15,6 L9,12 L15,18", _ink.Secondary, 13, 2));
            backRow.Children.Add(Ui.Text(L.T("Elegir proyecto"), 13, _ink.Text, FontWeight.SemiBold));
            var back = Ui.Press(backRow, ShowMain, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, L.T("Volver"));
            back.Padding = new Thickness(10, 7);
            back.CornerRadius = new CornerRadius(8);
            page.Children.Add(back);
            var folders = RecentFolders();
            if (folders.Count == 0)
            {
                var none = Ui.Text(L.T("Todavía no hay proyectos recientes."), 12.5, _ink.Tertiary);
                none.Margin = new Thickness(10, 8);
                page.Children.Add(none);
            }
            foreach (var folder in folders) page.Children.Add(ProjectRow(folder, string.Equals(folder, where, StringComparison.OrdinalIgnoreCase), () => Chosen(folder)));
            page.Children.Add(MenuRule());
            page.Children.Add(BrowseRow(Icons.FileFolder, L.T("Buscar una carpeta…"), () => Browse(file: false)));
            page.Children.Add(BrowseRow(Icons.File, L.T("Buscar un archivo del proyecto…"), () => Browse(file: true)));
            ShowPage(page);
            back.Focus();
        }

        async void Browse(bool file)
        {
            if (TopLevel.GetTopLevel(card) is not { } top) return;
            // El diálogo de Windows le quita el foco a la ventana y eso cerraba este menú: lo elegido no tenía dónde quedar.
            popup.IsLightDismissEnabled = false;
            try
            {
                if (await PickPath(top, where, file) is { } path) Chosen(file ? ProjectOfFile(path) : path);
            }
            finally { popup.IsLightDismissEnabled = true; }
        }

        void OpenChosen()
        {
            // La carpeta pudo desaparecer con el menú abierto: se pide otra en vez de no hacer nada.
            if (!Directory.Exists(where))
            {
                ShowProjects();
                return;
            }
            popup.IsOpen = false;
            if (shells.FirstOrDefault(s => s.Id == choice) is { } shell)
            {
                OpenShell(shell, where);
                return;
            }
            var picked = choice;
            Tab? Open(string folder, bool start)
            {
                if (picked.StartsWith("agente:", StringComparison.Ordinal))
                    return OpenAgent(picked["agente:".Length..], folder, account, model, effort, start);
                if (specialists.FirstOrDefault(s => "especialista:" + s.Id == picked) is { } chosen)
                    return OpenSpecialist(chosen, folder, start);
                return null;
            }
            if (!Isolated())
            {
                Open(where, true);
                return;
            }
            _ = OpenIsolatedAsync(where, source, Open);
        }

        Unfold(animate: false);
        card.Child = mainView;
        popup.Child = card;
        popup.Closed += (_, _) =>
        {
            host.Children.Remove(popup);
            if (_newMenu == popup) _newMenu = null;
        };
        host.Children.Add(popup);
        popup.IsOpen = true;
        PlaceOnce();
        card.Opacity = 1;
        Dispatcher.UIThread.Post(() => card.Focus(), DispatcherPriority.Loaded);

        // El lado (debajo o encima del ancla) se decide una sola vez, al abrir, con el alto más grande que puede llegar a
        // tener (desplegado, o compacto con el resumen y las terminales abiertas). Ese lado queda fijo: el borde pegado al
        // ancla no se mueve al cambiar de alto (antes Avalonia lo volvía a ubicar y el menú saltaba). Si no cabe, se achica
        // con MaxHeight y sus columnas se desplazan por dentro.
        void PlaceOnce()
        {
            var need = 0.0;
            var saved = (expanded, claudeOpen, shellsOpen, choice);
            card.MaxHeight = double.PositiveInfinity;
            choice = "agente:" + AgentKinds.Claude;
            foreach (var more in new[] { true, false })
            {
                (expanded, claudeOpen, shellsOpen) = (more, true, true);
                Unfold(animate: false);
                card.Measure(new Size(NewTabWidth(columns), double.PositiveInfinity));
                need = Math.Max(need, card.DesiredSize.Height);
            }
            (expanded, claudeOpen, shellsOpen, choice) = saved;
            Unfold(animate: false);
            var place = NewTabPlacement(anchor.TranslatePoint(default, host)?.Y ?? 0, anchor.Bounds.Height, host.Bounds.Height, need);
            popup.Placement = place.Below ? PlacementMode.BottomEdgeAlignedLeft : PlacementMode.TopEdgeAlignedLeft;
            popup.VerticalOffset = place.Below ? 6 : -6;
            popup.PlacementConstraintAdjustment = Avalonia.Controls.Primitives.PopupPositioning.PopupPositionerConstraintAdjustment.SlideX;
            card.MaxHeight = place.MaxHeight;
            NewTabBelow = place.Below;
        }
    }

    /// <summary>Si el último menú de la pestaña nueva se abrió debajo de su ancla (para las pruebas).</summary>
    internal bool NewTabBelow { get; private set; }

    /// <summary>
    /// De qué lado del ancla va el menú de la pestaña nueva y cuánto puede medir: debajo si ahí cabe lo más alto que
    /// puede llegar a ser (need); si no, del lado con más lugar. top y height son los del ancla en la ventana.
    /// </summary>
    internal static (bool Below, double MaxHeight) NewTabPlacement(double top, double height, double window, double need)
    {
        var below = window - (top + height) - 6 - FloatingMargin;
        var above = top - 6 - FloatingMargin;
        var down = below >= need || below >= above;
        return (down, Math.Max(160, down ? below : above));
    }

    /// <summary>
    /// Crea el worktree de la sesión (desde source al día, con los archivos locales que git no trae) y la abre ahí. Si el
    /// proyecto tiene preparación, la pestaña se abre enseguida pero el agente arranca al terminarla (PrepareAsync). Si el
    /// worktree no se puede crear, lo dice y abre en la carpeta del proyecto. open: abre la pestaña (start: si arranca ya).
    /// </summary>
    async Task OpenIsolatedAsync(string folder, string source, Func<string, bool, Tab?> open)
    {
        var setup = _projects.WorktreeOf(folder)?.Setup is { Length: > 0 } command && command.Trim() is { Length: > 0 } trimmed ? trimmed : null;
        var notes = new List<string>();
        var (path, error) = await Task.Run(() => SessionWorktrees.CreateAsync(folder, DateTime.Now, source, notes));
        if (path is null)
        {
            open(folder, true)?.Agent.Announce(error + " " + L.T("Se abrió en la carpeta del proyecto."));
            return;
        }
        // Salió bien: esta rama es la que se ofrece la próxima vez en este proyecto.
        _projects.WorktreeFor(folder).SourceBranch = source;
        _projects.Save();
        if (open(path, setup is null) is not { } tab)
        {
            // No se pudo abrir la pestaña: el worktree recién hecho no queda suelto.
            _ = Task.Run(() => SessionWorktrees.RemoveIfUnusedAsync(path));
            return;
        }
        foreach (var note in notes) tab.Agent.Announce(note);
        if (setup is not null) await PrepareAsync(tab, path, setup);
    }

    /// <summary>Una preparación en curso: cómo cortarla y la tarea que la corre (al cerrar la pestaña se espera a que termine de cortarse).</summary>
    sealed record Preparing(CancellationTokenSource Cancel, Task Run);

    /// <summary>Las pestañas cuyo worktree se está preparando: al cerrarlas (o al cerrar la Console), la preparación se corta.</summary>
    readonly Dictionary<Tab, Preparing> _preparing = [];

    /// <summary>
    /// Corre la preparación del proyecto en el worktree nuevo (en el shell por defecto de la Terminal) y después abre el
    /// agente. Si falla o pasa el tope de tiempo, se ve la salida y se elige abrir el agente igual o cerrar la pestaña.
    /// </summary>
    async Task PrepareAsync(Tab tab, string path, string command)
    {
        if (DefaultShell is not { } shell)
        {
            tab.Agent.Announce(L.T("No hay un shell para correr la preparación: el agente abre sin ella."));
            StartAgent(tab);
            return;
        }
        using var cancel = new CancellationTokenSource();
        tab.Agent.Announce(L.T("Preparando el worktree con {0}: {1}", shell.Label, command));
        var run = Task.Run(() => WorktreeSetup.RunAsync(shell, path, command, WorktreeSetup.Limit, cancel.Token));
        _preparing[tab] = new Preparing(cancel, run);
        var result = await run;
        _preparing.Remove(tab);
        if (!_tabs.Contains(tab) || cancel.IsCancellationRequested) return; // se cerró mientras tanto
        if (result.Ok)
        {
            tab.Agent.Announce(L.T("Preparación lista."));
            StartAgent(tab);
            return;
        }
        var why = result.TimedOut ? L.T("Pasó de {0} minutos y se cortó.", (int)WorktreeSetup.Limit.TotalMinutes)
            : result.ExitCode is { } code ? L.T("Terminó con el código {0}.", code)
            : L.T("No se pudo correr.");
        var output = result.Output.Length > 0 ? result.Output : L.T("(no escribió nada)");
        tab.Agent.Announce(L.T("La preparación falló. {0}", why) + "\n" + output);
        var open = await ConfirmCard.Ask(this, _ink, L.T("La preparación falló"),
            why + "\n\n" + (output.Length > 1500 ? "…" + output[^1500..] : output), L.T("Abrir el agente igual"), L.T("Cerrar la pestaña"));
        if (!_tabs.Contains(tab)) return;
        if (open) StartAgent(tab);
        else CloseTab(tab);
    }

    /// <summary>El diálogo del sistema para buscar una carpeta o un archivo (las pruebas ponen otro).</summary>
    internal static Func<TopLevel, string, bool, Task<string?>> PickPath = PickPathNative;

    static async Task<string?> PickPathNative(TopLevel top, string current, bool file)
    {
        var storage = top.StorageProvider;
        var start = await storage.TryGetFolderFromPathAsync(Directory.Exists(current) ? current : global::Claupet.Account.Home);
        if (file)
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = L.T("Elija un archivo del proyecto"), SuggestedStartLocation = start });
            return files.FirstOrDefault()?.TryGetLocalPath();
        }
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("Elija la carpeta del proyecto"), SuggestedStartLocation = start });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    /// <summary>El proyecto de un archivo: la raíz de su repositorio de git o, sin repositorio, la carpeta donde está.</summary>
    internal static string ProjectOfFile(string file)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(file)) ?? file;
        for (var up = folder; up is not null; up = Path.GetDirectoryName(up))
            if (Directory.Exists(Path.Combine(up, ".git")) || File.Exists(Path.Combine(up, ".git"))) return up;
        return folder;
    }

    static string FolderName(string folder) => Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } name ? name : folder;

    /// <summary>Los proyectos vinculados primero y después las carpetas recientes, las que todavía existen.</summary>
    List<string> RecentFolders() => _projects.Folders.Concat(TerminalRecents.Load().Folders).Where(Directory.Exists)
        .Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();

    /// <summary>Un proyecto de la lista: su nombre y, debajo, dónde está; con un visto el que ya está elegido.</summary>
    Border ProjectRow(string folder, bool selected, Action onClick)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(Ui.Text(FolderName(folder), 13, _ink.Text, selected ? FontWeight.SemiBold : FontWeight.Normal));
        var path = Ui.Text(folder, 11.5, _ink.Tertiary, family: Mono);
        path.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        text.Children.Add(path);
        row.Children.Add(text);
        if (selected)
        {
            var check = Ui.Icon(Icons.Check, _ink.Accent, 14, 2.2);
            check.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(check, 1);
            row.Children.Add(check);
        }
        var item = Ui.Press(row, onClick, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, FolderName(folder));
        item.Padding = new Thickness(10, 6);
        item.CornerRadius = new CornerRadius(8);
        ToolTip.SetTip(item, folder);
        return item;
    }

    Border BrowseRow(string icon, string text, Action onClick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(Ui.Icon(icon, _ink.Secondary, 15, 1.8));
        row.Children.Add(Ui.Text(text, 13, _ink.Text));
        var item = Ui.Press(row, onClick, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, text);
        item.Height = 34;
        item.Padding = new Thickness(10, 0);
        item.CornerRadius = new CornerRadius(8);
        return item;
    }

    /// <summary>Una sesión nueva de Claude Code: sin modo de permisos, usa el que tenga configurado (el de la sesión).</summary>
    internal static AgentOptions NewClaudeOptions(string folder, string? configDir, string? model, string? effort) =>
        new(folder, configDir, model, effort);

    /// <summary>
    /// Abre un agente en bloques (Claude Code con su cuenta, su modelo y su esfuerzo; los otros, con lo suyo). Null si la
    /// carpeta no existe. start false: la pestaña queda lista y el agente lo abre después quien la pidió (tab.Agent.Start).
    /// aside: como en Add.
    /// </summary>
    Tab? OpenAgent(string kind, string folder, Account? account, string? model, string? effort, bool start = true, bool aside = false)
    {
        if (!Directory.Exists(folder)) return null;
        var claude = kind == AgentKinds.Claude;
        var last = TerminalRecents.Load();
        var options = claude ? NewClaudeOptions(folder, account?.ConfigDir, model, effort) : new AgentOptions(folder, Kind: kind);
        // Se recuerda lo elegido para la próxima; con otro agente, la cuenta y el modelo de Claude Code quedan como estaban.
        TerminalRecents.Remember(claude ? options : new AgentOptions(folder, last.Account, last.Model, last.Effort, last.Mode), "agente:" + kind);
        LinkProject(folder);
        // Una copia de prueba (--preview) no le pasa los permisos a la isla de la app de siempre.
        var agent = NewAgent(options);
        var tab = new Tab(agent, claude ? account?.Label ?? L.T("cuenta por defecto") : AgentKinds.Label(kind));
        agent.Changed += changed => OnChanged(tab, changed);
        Add(tab, aside);
        if (start) agent.Start();
        if (!aside) _input.Focus();
        return tab;
    }

    /// <summary>
    /// Abre un especialista: su agente con sus instrucciones y solo sus herramientas, en folder, en su carpeta o en la del
    /// proyecto que se está usando. Con Claude Code, en la última cuenta elegida. start: como en OpenAgent.
    /// </summary>
    internal Tab OpenSpecialist(Specialist specialist, string? folder = null, bool start = true)
    {
        var last = TerminalRecents.Load();
        var where = folder is not null && Directory.Exists(folder) ? folder
            : specialist.Folder is { } own && Directory.Exists(own) ? own
            : _current?.Agent.Options.Folder is { } here && Directory.Exists(here) ? here
            : last.Folders.FirstOrDefault(Directory.Exists) ?? global::Claupet.Account.Home;
        var options = specialist.Agent == AgentKinds.Claude
            ? NewClaudeOptions(where, last.Account, specialist.Model, specialist.Effort) with { Specialist = specialist }
            : new AgentOptions(where, Kind: specialist.Agent, Specialist: specialist);
        LinkProject(where);
        var agent = NewAgent(options);
        var tab = new Tab(agent, specialist.Name);
        agent.Changed += changed => OnChanged(tab, changed);
        Add(tab);
        if (start) agent.Start();
        _input.Focus();
        return tab;
    }

    /// <summary>
    /// El agente de una pestaña, abierta de la forma que sea (nueva, especialista, del historial o al reabrir Claupet): todas
    /// se coordinan con las otras sesiones de su carpeta. Una copia de prueba (--preview) no le pasa los permisos a la isla,
    /// que es de la app de siempre; con --trial tiene la suya.
    /// </summary>
    internal static TerminalAgent NewAgent(AgentOptions options, bool? askIsland = null) =>
        new(options, action => Dispatcher.UIThread.Post(action))
        {
            AskIsland = askIsland ?? (ConsoleLink.Trial || !Program.Args.Contains("--preview")),
            Coordinate = true,
        };

    /// <summary>La pestaña nueva pasa a ser la elegida; aside: queda en la lista y se sigue mirando la de ahora.</summary>
    internal void Add(Tab tab, bool aside = false)
    {
        aside &= _current is not null;
        if (!aside && _current is { } previous && !_creating)
        {
            previous.Draft = _input.Text ?? "";
            previous.QuietSince = Clock(); // desde ahora no se ve (TerminalPane.Idle.cs)
        }
        tab.QuietSince = Clock();
        // Las noticias de sus tareas en segundo plano van con el mismo reloj que la pausa (TerminalPane.Idle.cs).
        tab.Agent.Transcript.Clock = () => Clock();
        _tabs.Add(tab);
        if (!aside)
        {
            _current = tab;
            _creating = false;
            _input.Text = "";
            Build();
        }
        RenderList();
        TabsChanged?.Invoke();
        SaveOpen();
    }

    /// <summary>Sin pestañas: qué es esto y el botón de la pestaña nueva.</summary>
    Control EmptyState()
    {
        var panel = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380, Margin = new Thickness(24) };
        var title = new TextBlock { Text = L.T("Claupet Terminal"), FontFamily = Ink.Display, FontSize = 19, FontWeight = FontWeight.SemiBold, Foreground = _ink.Text, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(title);
        var about = Ui.Text(L.T("Abra una pestaña: Claude Code u otro agente, en bloques, o una terminal."), 13, _ink.Secondary);
        about.TextWrapping = TextWrapping.Wrap;
        about.TextAlignment = TextAlignment.Center;
        panel.Children.Add(about);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        content.Children.Add(Ui.Icon(Icons.Plus, Ink.On(_ink.Accent), 13, 2.2));
        content.Children.Add(Ui.Text(L.T("Nueva pestaña"), 13, Ink.On(_ink.Accent), FontWeight.SemiBold));
        Border? button = null;
        button = Ui.Press(content, () => ShowNew(null, button), (b, on) => b.Opacity = on ? 0.88 : 1, L.T("Nueva pestaña"));
        button.Background = _ink.Accent;
        button.Height = 34;
        button.Padding = new Thickness(16, 0);
        button.CornerRadius = new CornerRadius(999);
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(button);
        var hint = Ui.Text("Ctrl+T", 11.5, _ink.Tertiary);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(hint);
        return panel;
    }

    // ── Piezas del menú ─────────────────────────────────────────────────────────────────────

    TextBlock MenuLabel(string text)
    {
        var label = Ui.Text(text, 11.5, _ink.Tertiary);
        label.Margin = new Thickness(10, 6, 10, 4);
        return label;
    }

    Border MenuRule() => new() { Height = 1, Background = _ink.Hairline, Margin = new Thickness(6, 4) };

    /// <summary>Una línea suelta del menú (leyendo, nada coincide…).</summary>
    TextBlock MenuNote(string text)
    {
        var note = Ui.Text(text, 12.5, _ink.Tertiary);
        note.Margin = new Thickness(10, 6);
        return note;
    }

    /// <summary>Una rama de la lista de origen: su nombre, «principal» si lo es y un visto en la elegida.</summary>
    Border SourceRow(string name, bool selected, bool main, Action onClick)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        var label = Ui.Text(name, 12.5, _ink.Text, selected ? FontWeight.SemiBold : FontWeight.Normal, Mono);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);
        if (main)
        {
            var tag = Ui.Text(L.T("principal"), 11.5, _ink.Tertiary);
            tag.Margin = new Thickness(8, 0, 0, 0);
            tag.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(tag, 1);
            row.Children.Add(tag);
        }
        if (selected)
        {
            var check = Ui.Icon(Icons.Check, _ink.Accent, 14, 2.2);
            check.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(check, 2);
            row.Children.Add(check);
        }
        var item = Ui.Press(row, onClick, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, name);
        item.Padding = new Thickness(10, 6);
        item.CornerRadius = new CornerRadius(8);
        ToolTip.SetTip(item, name);
        return item;
    }

    /// <summary>Un botón de texto sin fondo (los de los menús y los permisos); accent: el que sigue, en acento y negrita.</summary>
    Border TextButton(string text, Action onClick, bool accent = false, IBrush? brush = null)
    {
        var label = Ui.Text(text, 12.5, brush ?? (accent ? _ink.Accent : _ink.Secondary), accent ? FontWeight.SemiBold : FontWeight.Normal);
        label.VerticalAlignment = VerticalAlignment.Center;
        var button = Ui.Press(label, onClick, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, text);
        button.Height = 28;
        button.Padding = new Thickness(10, 0);
        button.CornerRadius = new CornerRadius(7);
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }
}
