namespace Claupet;

using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;

/// <summary>
/// Los pasos MCP en la sesión: el servidor con su ícono y su color, lo que hace («editando el canvas», «editó el
/// canvas»), sus datos como etiquetas, lo que tardó y, al tocarlo, todos sus datos y lo que devolvió. Los pasos seguidos
/// del mismo servidor van juntos debajo de un encabezado; cuando terminan todos (y el agente siguió con otra cosa) el
/// grupo se resume en una línea que se puede abrir. Al terminar, la marca se dibuja en vez de aparecer de golpe.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Los íconos de cada parte (en una caja de 24).</summary>
    static string McpIcon(string icon) => icon switch
    {
        "canvas" => "M7,3 H17 A2.5,2.5 0 0 1 19.5,5.5 V18.5 A2.5,2.5 0 0 1 17,21 H7 A2.5,2.5 0 0 1 4.5,18.5 V5.5 A2.5,2.5 0 0 1 7,3 Z M8.5,8 H15.5 M8.5,12 H15.5 M8.5,16 H13",
        "plan" => "M4,5.5 H20 V19 H4 Z M4,10 H20 M9.5,10 V19 M14.5,10 V19",
        "specialist" => "M12,4.5 A3.6,3.6 0 1 1 11.99,4.5 Z M4.5,20 C5.7,16.4 8.5,14.6 12,14.6 C15.5,14.6 18.3,16.4 19.5,20",
        "whiteboard" => Icons.Board,
        "session" or "board" => "M5,5 H19 A2,2 0 0 1 21,7 V15 A2,2 0 0 1 19,17 H10 L6,20.5 V17 H5 A2,2 0 0 1 3,15 V7 A2,2 0 0 1 5,5 Z",
        "progress" => "M5,19 V14 M10,19 V9 M15,19 V12 M20,19 V5",
        "contracts" => "M12,3 L20,6 V12 C20,16.5 16.6,20 12,21 C7.4,20 4,16.5 4,12 V6 Z M8.5,12 L11,14.5 L15.5,9.5",
        _ => "M9,3 V7 M15,3 V7 M7,7 H17 V11 A5,5 0 0 1 7,11 Z M12,16 V21",
    };

    /// <summary>El color de cada parte, con un tono para el tema oscuro y otro para el claro (los dos con buen contraste).</summary>
    IBrush McpTint(string tint)
    {
        var (dark, light) = tint switch
        {
            "canvas" => (0xE08A6C, 0x9C4A2B),
            "plan" => (0x7DD3A8, 0x1E7A4C),
            "specialist" => (0xF2B84B, 0x8A5A00),
            "session" or "board" => (0xF0A0C0, 0xA23B66),
            "whiteboard" => (0xA3E635, 0x4D7C0F),
            "progress" => (0x60A5FA, 0x2563B8),
            "contracts" => (0x4FD1C5, 0x0F766E),
            "extension" => (0xA78BFA, 0x6D4FD1),
            _ => (-1, -1),
        };
        if (dark < 0) return _ink.Secondary;
        var rgb = _ink.Dark ? dark : light;
        return new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }

    /// <summary>
    /// Cuando Claupet aprende cómo se llaman las herramientas de una extensión (McpToolCatalog), sus pasos se vuelven a
    /// dibujar con esos nombres. Solo mientras la Terminal está en pantalla.
    /// </summary>
    void WatchMcpNames()
    {
        void Learned(string server) => Dispatcher.UIThread.Post(() =>
        {
            foreach (var block in _views.Keys.Where(b => McpSteps.Parse(b.Tool) is (string s, string) && s == server).ToList())
                Rerender(block, appear: false);
        });
        AttachedToVisualTree += (_, _) => McpToolCatalog.Learned += Learned;
        DetachedFromVisualTree += (_, _) => McpToolCatalog.Learned -= Learned;
    }

    /// <summary>Los grupos que la persona abrió (aunque hayan terminado) o cerró (aunque sigan), por su primer paso.</summary>
    /// Sin retener los bloques: los de una sesión cerrada se van con ella.
    readonly BlockSet _mcpOpened = new(), _mcpClosed = new();
    /// <summary>Los pasos con su detalle abierto.</summary>
    readonly BlockSet _mcpDetail = new();

    /// <summary>Un conjunto de bloques que no los retiene (cuando nadie más los usa, salen solos).</summary>
    sealed class BlockSet
    {
        readonly ConditionalWeakTable<AgentBlock, object> _set = new();

        public bool Contains(AgentBlock block) => _set.TryGetValue(block, out _);

        public void Add(AgentBlock block) => _set.AddOrUpdate(block, this);

        public bool Remove(AgentBlock block) => _set.Remove(block);
    }
    /// <summary>Cómo se dibujó cada paso la última vez: si pasa de en curso a terminado, la marca se dibuja.</summary>
    readonly ConditionalWeakTable<AgentBlock, StrongBox<StepState>> _mcpSeen = new();

    /// <summary>El grupo de un paso MCP: su servidor (o parte de Claupet); null si no es un paso MCP de la sesión. Barato: sin disco.</summary>
    static string? McpGroupKey(AgentBlock block) =>
        block is { Kind: AgentBlockKind.Step, Parent: null } && McpSteps.Parse(block.Tool) is (string server, string tool) ? McpSteps.GroupKey(server, tool) : null;

    /// <summary>Los pasos MCP seguidos del mismo servidor con los que va ese paso; null si va solo.</summary>
    List<AgentBlock>? McpRun(AgentBlock block)
    {
        if (McpGroupKey(block) is not { } key || _current?.Agent.Transcript.Blocks is not { } blocks) return null;
        var at = IndexOf(blocks, block);
        if (at < 0) return null;
        var from = at;
        // Solo lo que se dibuja: si el grupo empezó arriba de lo que se ve, el primero que se ve hace de encabezado.
        if (at < _shownFrom) return null;
        while (from > _shownFrom && McpGroupKey(blocks[from - 1]) == key) from--;
        var to = at;
        while (to < blocks.Count - 1 && McpGroupKey(blocks[to + 1]) == key) to++;
        if (from == to) return null;
        var run = new List<AgentBlock>(to - from + 1);
        for (var i = from; i <= to; i++) run.Add(blocks[i]);
        return run;
    }

    /// <summary>
    /// Si el grupo se ve resumido: todos terminaron bien y el agente ya siguió con otra cosa (o terminó el turno), salvo
    /// que la persona lo haya abierto; o si la persona lo cerró.
    /// </summary>
    bool McpCollapsed(List<AgentBlock> run)
    {
        var head = run[0];
        if (_mcpClosed.Contains(head)) return true;
        if (_mcpOpened.Contains(head) || run.Any(b => Shown(b) != StepState.Done)) return false;
        var blocks = _current?.Agent.Transcript.Blocks;
        var ended = blocks is null || IndexOf(blocks, run[^1]) < blocks.Count - 1 || !(_current?.Agent.Transcript.Busy ?? false);
        return ended;
    }

    /// <summary>Un paso MCP: solo, con su servidor; el primero de un grupo, con el encabezado; los demás, debajo.</summary>
    Control McpStepView(AgentBlock block, string server, string tool)
    {
        var label = McpSteps.Label(server, tool);
        var run = McpRun(block);
        var stack = new StackPanel();
        if (run is null)
        {
            stack.Children.Add(McpRow(block, label, chip: true));
            return stack;
        }
        if (run[0] == block)
        {
            var collapsed = McpCollapsed(run);
            stack.Children.Add(McpHeader(run, label, collapsed));
            if (collapsed) return stack;
        }
        stack.Children.Add(McpRow(block, label, chip: false));
        return stack;
    }

    /// <summary>
    /// El encabezado de un grupo: el servidor y cuántos pasos lleva; resumido, lo que hicieron y lo que tardaron. Tocándolo
    /// se abre o se cierra.
    /// </summary>
    Control McpHeader(List<AgentBlock> run, McpLabel label, bool collapsed)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Height = 26 };
        row.Children.Add(McpChip(label));
        var count = run.Count == 1 ? L.T("1 paso") : L.T("{0} pasos", run.Count);
        var text = collapsed ? McpSummary(run) + " · " + count : count;
        var summary = Ui.Text(text, 12, collapsed ? _ink.Secondary : _ink.Tertiary);
        summary.TextTrimming = TextTrimming.CharacterEllipsis;
        summary.VerticalAlignment = VerticalAlignment.Center;
        summary.Margin = new Thickness(8, 0, 8, 0);
        ToolTip.SetTip(summary, text);
        Grid.SetColumn(summary, 1);
        row.Children.Add(summary);
        if (collapsed && McpTook(run[0].Started, run[^1].Finished) is { } took)
        {
            var time = Ui.Text(took, 11.5, _ink.Tertiary);
            time.VerticalAlignment = VerticalAlignment.Center;
            time.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(time, 2);
            row.Children.Add(time);
        }
        var caret = Ui.Icon(Icons.Unfolded, _ink.Tertiary, 11, 2);
        caret.VerticalAlignment = VerticalAlignment.Center;
        caret.RenderTransformOrigin = RelativePoint.Center;
        caret.RenderTransform = TransformOperations.Parse(collapsed ? "rotate(-90deg)" : "rotate(0deg)");
        Grid.SetColumn(caret, 3);
        row.Children.Add(caret);
        var head = run[0];
        var press = Ui.Press(row, () => ToggleMcpGroup(head), (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent,
            collapsed ? L.T("Ver los pasos") : L.T("Resumir los pasos"));
        press.CornerRadius = new CornerRadius(7);
        press.Margin = new Thickness(-6, 0, 0, 0);
        press.Padding = new Thickness(6, 0, 4, 0);
        return press;
    }

    /// <summary>Abre un grupo resumido o resume uno abierto. Lo que la persona eligió queda: uno abierto a mano no se vuelve a cerrar solo.</summary>
    internal void ToggleMcpGroup(AgentBlock head)
    {
        if (McpRun(head) is not { } run || run[0] != head) return;
        if (McpCollapsed(run))
        {
            _mcpClosed.Remove(head);
            _mcpOpened.Add(head);
        }
        else
        {
            _mcpOpened.Remove(head);
            _mcpClosed.Add(head);
        }
        RefreshMcpRun(run, appear: true);
    }

    /// <summary>Lo que ve la prueba: si el bloque se ve en la sesión.</summary>
    internal bool BlockShown(AgentBlock block) => _views.TryGetValue(block, out var view) && view.IsVisible;

    /// <summary>Lo que hicieron los pasos de un grupo: sus verbos distintos («Ajustó la voz», «Leyó el canvas, editó el canvas»).</summary>
    static string McpSummary(List<AgentBlock> run)
    {
        var verbs = run.Select(AgentSteps.Verb).Where(v => v.Length > 0).Distinct().ToList();
        var text = verbs.Count <= 2 ? string.Join(", ", verbs) : string.Join(", ", verbs.Take(2)) + " " + L.T("y {0} más", verbs.Count - 2);
        return text.Length > 0 ? char.ToUpper(text[0]) + text[1..] : text;
    }

    /// <summary>El ícono del servidor en su color, sobre un fondo suave del mismo color, y su nombre.</summary>
    Control McpChip(McpLabel label)
    {
        var tint = McpTint(label.Tint);
        var icon = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(5),
            Background = Ui.Translucent(tint, _ink.Dark ? 0.18 : 0.13),
            Child = Ui.Icon(McpIcon(label.Icon), tint, 11, 2),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var name = Ui.Text(label.Server, 12, _ink.Text, FontWeight.SemiBold);
        name.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { icon, name } };
    }

    /// <summary>La fila de un paso: su marca, el servidor (si va solo), lo que hace, sus etiquetas y lo que tardó; abre su detalle.</summary>
    Control McpRow(AgentBlock block, McpLabel label, bool chip)
    {
        var state = Shown(block);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,Auto,Auto,*,Auto"), Height = 26 };
        row.Children.Add(McpMark(block, state));
        if (chip)
        {
            var server = McpChip(label);
            if (server is StackPanel panel) panel.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(server, 1);
            row.Children.Add(server);
        }
        var verbText = AgentSteps.Verb(block);
        var verb = Ui.Text(verbText.Length > 0 ? char.ToUpper(verbText[0]) + verbText[1..] : verbText, 12.5,
            state is StepState.Running or StepState.Waiting ? _ink.Text : _ink.Secondary);
        verb.VerticalAlignment = VerticalAlignment.Center;
        verb.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(verb, 2);
        row.Children.Add(verb);
        // Las etiquetas se recortan antes que el verbo y lo que tardó.
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        foreach (var text in McpSteps.Chips(block.Args))
        {
            var value = Ui.Text(text, 11.5, _ink.Secondary);
            value.TextTrimming = TextTrimming.CharacterEllipsis;
            value.MaxWidth = 220;
            chips.Children.Add(new Border { Background = _ink.Pill, CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 1), Child = value });
        }
        Grid.SetColumn(chips, 3);
        row.Children.Add(chips);
        if (state is not (StepState.Running or StepState.Waiting) && McpTook(block.Started, block.Finished) is { } took)
        {
            var time = Ui.Text(took, 11.5, _ink.Tertiary);
            time.VerticalAlignment = VerticalAlignment.Center;
            time.Margin = new Thickness(8, 0, 4, 0);
            Grid.SetColumn(time, 4);
            row.Children.Add(time);
        }

        var stack = new StackPanel();
        var hasDetail = block.Args.Count > 0 || !string.IsNullOrEmpty(block.Output);
        Control top = row;
        if (hasDetail)
        {
            var press = Ui.Press(row, () =>
            {
                if (!_mcpDetail.Remove(block)) _mcpDetail.Add(block);
                Rerender(block, appear: false);
            }, (b, on) => b.Background = on ? _ink.Pill : McpBackground(state), verbText);
            press.CornerRadius = new CornerRadius(7);
            press.Margin = new Thickness(-6, 0, 0, 0);
            press.Padding = new Thickness(6, 0, 0, 0);
            press.Background = McpBackground(state);
            ToolTip.SetTip(press, _mcpDetail.Contains(block) ? L.T("Ocultar los datos") : L.T("Ver los datos y lo que devolvió"));
            top = press;
        }
        stack.Children.Add(top);
        if (hasDetail && _mcpDetail.Contains(block))
        {
            var detail = McpDetail(block);
            stack.Children.Add(detail);
            if (Animate) Appear(detail);
        }
        // Lo que falló se lee sin abrir nada.
        if (state == StepState.Failed && block.Output is { Length: > 0 } output && !_mcpDetail.Contains(block))
        {
            var why = Ui.Text(output.ReplaceLineEndings(" ").Trim(), 12, _ink.Danger);
            why.TextTrimming = TextTrimming.CharacterEllipsis;
            why.Margin = new Thickness(24, 0, 0, 4);
            stack.Children.Add(why);
        }
        AddLane(stack, block);
        return stack;
    }

    /// <summary>Un fondo suave mientras trabaja (lo activo, sin franjas).</summary>
    IBrush McpBackground(StepState state) =>
        state is StepState.Running or StepState.Waiting ? Ui.Translucent(_ink.Text, _ink.Dark ? 0.035 : 0.03) : Brushes.Transparent;

    /// <summary>Todos los datos del paso y lo que devolvió.</summary>
    Border McpDetail(AgentBlock block)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var row = 0;
        void Add(string key, string value, bool mono)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var name = Ui.Text(key, 11.5, _ink.Tertiary);
            name.Margin = new Thickness(0, 1, 12, 1);
            Grid.SetRow(name, row);
            grid.Children.Add(name);
            var text = Selectable(value, mono ? Mono : Ink.Sans, 11.5, _ink.Secondary);
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(0, 1);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            row++;
        }
        foreach (var (key, value) in block.Args) Add(key, value, mono: false);
        if (block.Output is { Length: > 0 } output) Add(L.T("devolvió"), output, mono: true);
        return new Border
        {
            Margin = new Thickness(24, 2, 0, 6),
            CornerRadius = new CornerRadius(9),
            Background = _ink.Window,
            Padding = new Thickness(10, 6),
            Child = grid,
        };
    }

    /// <summary>La marca del paso; si acaba de terminar, la de listo se dibuja y la de falló aparece creciendo.</summary>
    Control McpMark(AgentBlock block, StepState state)
    {
        // La primera vez que se dibuja (al abrir la sesión, por ejemplo) no se anima: solo el cambio que se ve pasar.
        var ended = false;
        if (_mcpSeen.TryGetValue(block, out var seen))
        {
            ended = seen.Value is StepState.Running or StepState.Waiting && state is StepState.Done or StepState.Failed;
            seen.Value = state;
        }
        else _mcpSeen.Add(block, new StrongBox<StepState>(state));
        if (!ended || !Animate) return StateIcon(state);
        if (state == StepState.Failed)
        {
            var cross = StateIcon(state);
            PopIn(cross);
            return cross;
        }
        // La marca de listo se dibuja: su trazo recorre la línea en 240 ms.
        var check = new Path
        {
            Data = Geometry.Parse(Icons.Check),
            Stroke = Added,
            StrokeThickness = 2.2,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            StrokeDashArray = [10, 10],
            StrokeDashOffset = 10,
            Width = 24,
            Height = 24,
        };
        var box = new Viewbox { Width = 12, Height = 12, Child = check, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        box.AttachedToVisualTree += (_, _) => _ = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(240),
            Easing = new Avalonia.Animation.Easings.CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Avalonia.Controls.Shapes.Shape.StrokeDashOffsetProperty, 10d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Avalonia.Controls.Shapes.Shape.StrokeDashOffsetProperty, 0d) } },
            },
        }.RunAsync(check);
        PopIn(box);
        return box;
    }

    /// <summary>Aparece creciendo un poco (de 85 % a su tamaño) y aclarándose, sin rebote.</summary>
    static void PopIn(Control view)
    {
        view.Opacity = 0.4;
        view.RenderTransformOrigin = RelativePoint.Center;
        view.RenderTransform = TransformOperations.Parse("scale(0.85)");
        view.Transitions =
        [
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new Avalonia.Animation.Easings.CubicEaseOut() },
            new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new Avalonia.Animation.Easings.CubicEaseOut() },
        ];
        view.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            view.Opacity = 1;
            view.RenderTransform = TransformOperations.Identity;
        }, DispatcherPriority.Render);
    }

    /// <summary>Lo que tardó, corto: «0,4 s», «12 s», «1 min 40 s»; null si no se sabe.</summary>
    internal static string? McpTook(DateTimeOffset? started, DateTimeOffset? finished)
    {
        if (started is not { } from || finished is not { } to || to < from) return null;
        var span = to - from;
        return span.TotalSeconds < 10 ? span.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture) + " s" : Format.Duration(span);
    }

    /// <summary>Vuelve a dibujar un bloque en su lugar.</summary>
    void Rerender(AgentBlock block, bool appear)
    {
        if (!_views.TryGetValue(block, out var old) || _blocks.Children.IndexOf(old) is not (var index and >= 0)) return;
        _blocks.Children[index] = View(block, appear);
    }

    /// <summary>Si un paso va escondido dentro de un grupo resumido (todos menos el primero).</summary>
    bool McpHidden(AgentBlock block) => McpRun(block) is { } run && run[0] != block && McpCollapsed(run);

    /// <summary>
    /// Vuelve a dibujar el encabezado de un grupo (salvo que ya se haya dibujado en esta vuelta: perdería la marca que se
    /// está dibujando) y muestra o esconde sus otros pasos.
    /// </summary>
    void RefreshMcpRun(List<AgentBlock> run, bool appear, bool headDrawn = false)
    {
        if (!headDrawn) Rerender(run[0], appear: false);
        if (_views.TryGetValue(run[0], out var head)) head.IsVisible = true;
        var hidden = McpCollapsed(run);
        foreach (var member in run.Skip(1))
            if (_views.TryGetValue(member, out var view) && view.IsVisible == hidden)
            {
                view.IsVisible = !hidden;
                if (!hidden && appear && Animate) Appear(view);
            }
    }

    /// <summary>
    /// Después de los cambios de la sesión: los grupos que tocan (los de los pasos que cambiaron y el que terminó justo
    /// antes de lo nuevo) se vuelven a armar: un paso que se suma, uno que termina, el agente que pasa a otra cosa.
    /// </summary>
    void RefreshMcpRuns(IReadOnlyList<AgentBlock> blocks, IReadOnlyList<AgentBlock> changed)
    {
        var heads = new HashSet<AgentBlock>();
        var runs = new List<List<AgentBlock>>();
        void Take(AgentBlock block)
        {
            if (McpRun(block) is { } run && heads.Add(run[0])) runs.Add(run);
        }
        foreach (var block in changed)
        {
            Take(block);
            if (IndexOf(blocks, block) is var at and > 0) Take(blocks[at - 1]);
        }
        // El turno terminó: el último grupo puede resumirse.
        if (blocks.Count > 0) Take(blocks[^1]);
        foreach (var run in runs) RefreshMcpRun(run, appear: false, headDrawn: changed.Contains(run[0]));
    }
}
