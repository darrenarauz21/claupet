namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// Lo que está corriendo, junto: una cápsula arriba («3 en curso») que abre la lista de todo lo que trabaja en cualquier
/// pestaña (las sesiones, sus subagentes, lo que dejaron en segundo plano, los comandos de las terminales y las
/// corridas de especialistas), con cómo va cada cosa. Un clic lleva a su pestaña. Sin nada corriendo, no se ve.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Algo que corre: qué es, cómo va, en qué pestaña y, si es una corrida de especialista, cuál.</summary>
    internal sealed record InFlightItem(string Title, string Detail, Tab? Tab, SpecialistRun? Run);

    Border? _inFlight;
    TextBlock? _inFlightText;
    Popup? _inFlightMenu;

    /// <summary>Todo lo que corre ahora, en el orden de las pestañas y después las corridas de especialistas.</summary>
    internal IReadOnlyList<InFlightItem> InFlight()
    {
        var items = new List<InFlightItem>();
        foreach (var tab in _tabs)
        {
            if (tab.Shell is { } shell)
            {
                if (shell.Transcript.Blocks.LastOrDefault(b => b.Running) is { } command)
                    items.Add(new(Title(tab), command.Command.ReplaceLineEndings(" ").Trim(), tab, null));
                continue;
            }
            var t = tab.Agent.Transcript;
            if (t.Busy && tab.Agent.Running)
            {
                // Solo lo del turno en curso: desde lo último pedido.
                var blocks = t.Blocks;
                var from = blocks.Count - 1;
                while (from > 0 && blocks[from].Kind != AgentBlockKind.Ask) from--;
                AgentBlock? doing = null;
                var delegated = new List<AgentBlock>();
                for (var i = Math.Max(0, from); i < blocks.Count; i++)
                {
                    var b = blocks[i];
                    if (b.Kind != AgentBlockKind.Step || b.State is not (StepState.Running or StepState.Waiting)) continue;
                    if (b.Parent is null && b.Tool is "Task" or "Agent") delegated.Add(b);
                    else if (b.Parent is null) doing = b;
                }
                items.Add(new(Title(tab), doing is null ? L.T("trabajando") : StepLine(doing), tab, null));
                foreach (var step in delegated)
                {
                    var last = t.Lane(step.Id).LastOrDefault(b => b.Kind == AgentBlockKind.Step);
                    items.Add(new(L.T("Subagente: {0}", step.Text), last is null ? L.T("Empezando…") : StepLine(last), tab, null));
                }
            }
            // Cada tarea en segundo plano por su nombre; las que Claude Code cuenta sin decir cuáles son, juntas.
            var named = t.Tasks.Where(x => x is { Background: true, State: StepState.Running }).ToList();
            foreach (var task in named)
                items.Add(new(task.Description.Length > 0 ? task.Description : Title(tab), TaskState(task), tab, null));
            var unnamed = t.BackgroundTasks - named.Count;
            if (unnamed > 0)
                items.Add(new(Title(tab), unnamed == 1 ? L.T("1 tarea en segundo plano") : L.T("{0} tareas en segundo plano", unnamed), tab, null));
        }
        foreach (var run in _runs.Values.Where(r => !RunStates.Finished(r.State)).OrderBy(r => r.Started))
        {
            var from = _tabs.FirstOrDefault(t => t.Shell is null && t.Agent.Driver.CanvasKey == run.From);
            items.Add(new(run.Name, run.State == RunStates.Waiting ? L.T("pide permiso") : run.Steps.LastOrDefault() ?? L.T("Empezando…"), from, run));
        }
        return items;
    }

    /// <summary>Cómo se deja un aviso para la bandeja (las pruebas ponen otro): título, de qué, detalle, sesión, si falló.</summary>
    internal Action<string, string, string, string?, bool> PostNotice { get; set; } = NoticeDetector.Post;

    /// <summary>
    /// Lo que terminó en segundo plano en esa pestaña se avisa (globo, mascota, sonido) si no se la está mirando: el turno
    /// que Claude Code empieza después solo dice «Terminó», no qué.
    /// </summary>
    void NoticeFinished(Tab tab)
    {
        if (tab.Shell is not null) return;
        var done = tab.Agent.Transcript.TakeFinished();
        if (done.Count == 0) return;
        if (tab == _current && !_creating && TopLevel.GetTopLevel(this) is Window { IsActive: true }) return;
        foreach (var task in done)
        {
            var failed = task.State == StepState.Failed;
            var detail = task.Summary is { Length: > 0 } summary ? summary.ReplaceLineEndings(" ") : Title(tab);
            if (detail.Length > 200) detail = detail[..200] + "…";
            PostNotice(failed ? L.T("Falló en segundo plano") : L.T("Terminó en segundo plano"),
                task.Description.Length > 0 ? task.Description : Title(tab), detail, tab.Agent.Transcript.SessionId, failed);
        }
    }

    static string StepLine(AgentBlock step)
    {
        var verb = AgentSteps.Verb(step.Tool);
        verb = verb.Length > 0 ? char.ToUpper(verb[0]) + verb[1..] : verb;
        return step.Text.Length > 0 ? $"{verb} {step.Text}" : verb;
    }

    /// <summary>La cápsula de arriba; se pinta con PaintInFlight.</summary>
    Control InFlightCapsule()
    {
        _inFlightText = Ui.Text("", 11.5, _ink.Secondary);
        _inFlightText.VerticalAlignment = VerticalAlignment.Center;
        var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = _ink.Accent, VerticalAlignment = VerticalAlignment.Center };
        Pulse(dot);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { dot, _inFlightText } };
        Border? capsule = null;
        capsule = Ui.Press(row, () => ShowInFlight(capsule!), (b, on) => b.Background = on ? _ink.Track : _ink.Pill, L.T("Lo que está corriendo"));
        capsule.Background = _ink.Pill;
        capsule.CornerRadius = new CornerRadius(999);
        capsule.Padding = new Thickness(9, 2);
        capsule.Margin = new Thickness(0, 0, 4, 0);
        capsule.VerticalAlignment = VerticalAlignment.Center;
        _inFlight = capsule;
        PaintInFlight();
        return capsule;
    }

    /// <summary>Cuenta lo que corre: con nada, la cápsula se esconde (y su lista, si estaba abierta, se cierra).</summary>
    void PaintInFlight()
    {
        if (_inFlight is null || _inFlightText is null) return;
        var count = InFlight().Count;
        _inFlight.IsVisible = count > 0;
        _inFlightText.Text = L.T("{0} en curso", count);
        if (count == 0 && _inFlightMenu is { IsOpen: true } open) open.IsOpen = false;
    }

    /// <summary>Lo que ve la prueba: el texto de la cápsula si se ve; null si no.</summary>
    internal string? InFlightShown => _inFlight is { IsVisible: true } ? _inFlightText?.Text : null;

    void ShowInFlight(Control anchor)
    {
        if (Ui.Host(anchor) is not { } host) return;
        var list = new StackPanel { Spacing = 2 };
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.BottomEdgeAlignedRight,
            VerticalOffset = 6,
            IsLightDismissEnabled = true,
            ShouldUseOverlayLayer = true,
        };
        foreach (var item in InFlight()) list.Children.Add(InFlightRow(item, () => popup.IsOpen = false));
        var card = new Card(_ink, 12)
        {
            Child = new ScrollViewer { Content = list, MaxHeight = 420 },
            Padding = new Thickness(5),
            Width = 380,
            BoxShadow = _ink.DialogShadow,
            Focusable = true,
        };
        card.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            popup.IsOpen = false;
        };
        popup.Child = card;
        popup.Closed += (_, _) =>
        {
            host.Children.Remove(popup);
            if (_inFlightMenu == popup) _inFlightMenu = null;
        };
        host.Children.Add(popup);
        _inFlightMenu = popup;
        popup.IsOpen = true;
        Dispatcher.UIThread.Post(() => card.Focus(), DispatcherPriority.Loaded);
    }

    Control InFlightRow(InFlightItem item, Action close)
    {
        var text = new StackPanel { Spacing = 1 };
        var title = Ui.Text(item.Title, 12.5, _ink.Text, FontWeight.Medium);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(title);
        var detail = Ui.Text(item.Detail, 11.5, _ink.Tertiary);
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(detail);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(text);
        if (item.Run is { } run)
        {
            var stop = RunButton(L.T("Detener"), () => SpecialistRunner.RequestStop(run.Id));
            stop.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(stop, 1);
            row.Children.Add(stop);
        }
        var press = Ui.Press(row, () =>
        {
            close();
            if (item.Run is { SessionId: not null } r) OpenRun(r);
            else if (item.Tab is { } tab && _tabs.Contains(tab)) Select(tab);
        }, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, item.Title);
        press.CornerRadius = new CornerRadius(8);
        press.Padding = new Thickness(8, 5);
        return press;
    }
}
