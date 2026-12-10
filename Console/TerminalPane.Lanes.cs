namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// Los carriles de los subagentes: lo que hace cada uno (Task o Agent) se ve debajo del paso que lo delegó, con sus
/// propios pasos, y no mezclado con lo que responde la sesión. Varios subagentes a la vez tienen cada uno el suyo.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Cuántos pasos de un carril se ven sin desplegarlo (los últimos).</summary>
    internal const int LaneShown = 4;

    /// <summary>Los carriles desplegados, por el paso que delegó (siguen así si se vuelven a dibujar).</summary>
    readonly HashSet<string> _openLanes = [];

    /// <summary>
    /// Los bloques que cambiaron, como se dibujan: lo de un subagente vuelve a dibujar su paso (su carril). Lo que un
    /// subagente va escribiendo o pensando no lo redibuja con cada pedazo: el carril cambia al empezar y al terminar.
    /// </summary>
    static IEnumerable<AgentBlock> InLanes(AgentTranscript transcript, IReadOnlyList<AgentBlock> changed)
    {
        var seen = new HashSet<AgentBlock>();
        foreach (var block in changed)
        {
            if (block.Parent is null)
            {
                if (seen.Add(block)) yield return block;
                continue;
            }
            if (block is { Open: true, Kind: AgentBlockKind.Say } && block.Text.Length > 0) continue;
            if (block is { Open: true, Kind: AgentBlockKind.Think, Tokens: > 0 }) continue;
            if (transcript.StepById(block.Parent) is { } step && seen.Add(step)) yield return step;
        }
    }

    /// <summary>Debajo de un paso que delegó, su carril: cuántos pasos lleva, qué hace ahora y los últimos pasos.</summary>
    void AddLane(StackPanel stack, AgentBlock step)
    {
        if (_current?.Shell is not null || _current?.Agent.Transcript is not { } transcript) return;
        var lane = transcript.Lane(step.Id).ToList();
        if (lane.Count == 0) return;
        var steps = lane.Where(b => b.Kind == AgentBlockKind.Step).ToList();
        var open = _openLanes.Contains(step.Id);
        var rows = new StackPanel { Spacing = 0 };

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Height = 22 };
        header.Children.Add(Caption(steps.Count == 1 ? L.T("1 paso") : L.T("{0} pasos", steps.Count)));
        if (step.State is StepState.Running or StepState.Waiting && lane.LastOrDefault() is { Open: true } now)
        {
            var doing = Caption(now.Kind == AgentBlockKind.Think ? L.T("pensando…") : L.T("escribiendo…"));
            Pulse(doing);
            header.Children.Add(doing);
        }
        if (steps.Count > LaneShown)
        {
            var label = Caption(open ? L.T("Mostrar menos") : L.T("Ver los {0} pasos", steps.Count));
            var more = Ui.Press(label, () =>
            {
                if (!_openLanes.Add(step.Id)) _openLanes.Remove(step.Id);
                Redraw(step);
            }, (b, on) => label.Foreground = on ? _ink.Secondary : _ink.Tertiary, label.Text);
            more.CornerRadius = new CornerRadius(6);
            more.Padding = new Thickness(4, 0);
            header.Children.Add(more);
        }
        rows.Children.Add(header);
        foreach (var child in open ? steps : steps.TakeLast(LaneShown)) rows.Children.Add(LaneStep(child));

        stack.Children.Add(new Border
        {
            BorderBrush = _ink.Hairline,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Margin = new Thickness(9, 0, 0, 4),
            Padding = new Thickness(13, 0, 0, 0),
            Child = rows,
        });
    }

    TextBlock Caption(string text)
    {
        var caption = Ui.Text(text, 11.5, _ink.Tertiary);
        caption.VerticalAlignment = VerticalAlignment.Center;
        return caption;
    }

    /// <summary>Un paso del subagente, en una línea más chica que los de la sesión.</summary>
    Control LaneStep(AgentBlock block)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("20,Auto,*"), Height = 22 };
        row.Children.Add(StateIcon(block.State));
        var verbText = AgentSteps.Verb(block.Tool);
        var verb = Ui.Text(verbText.Length > 0 ? char.ToUpper(verbText[0]) + verbText[1..] : verbText, 11.5, _ink.Tertiary);
        verb.VerticalAlignment = VerticalAlignment.Center;
        verb.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetColumn(verb, 1);
        row.Children.Add(verb);
        var target = Ui.Text(block.Text, 11, _ink.Secondary, family: Mono);
        target.TextTrimming = TextTrimming.CharacterEllipsis;
        target.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(target, block.Output is { Length: > 0 } output ? block.Text + "\n\n" + output : block.Text);
        Grid.SetColumn(target, 2);
        row.Children.Add(target);
        return row;
    }

    /// <summary>Vuelve a dibujar un bloque en su lugar.</summary>
    void Redraw(AgentBlock block)
    {
        if (!_views.TryGetValue(block, out var old) || _blocks.Children.IndexOf(old) is not (var index and >= 0)) return;
        _blocks.Children[index] = View(block, appear: false);
    }
}
