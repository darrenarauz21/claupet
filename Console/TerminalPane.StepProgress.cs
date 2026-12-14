namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// El avance de un comando en segundo plano, en el chat: debajo de su paso, junto a «en segundo plano», el porcentaje,
/// lo que falta y una barra fina, leídos de lo que imprime (lo mismo que la pestaña Avance). Se lee cada 2 s mientras la
/// sesión que se mira tiene un comando así corriendo; si nada cambió de forma, solo se mueven el número y la barra.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Los controles del avance de un paso, para cambiarlos sin rehacer el paso.</summary>
    sealed record StepBar(TextBlock Percent, TextBlock Left, ColumnDefinition Done, ColumnDefinition Rest);

    /// <summary>Lo último que se leyó de cada paso (por su id), con el porcentaje ya recordado.</summary>
    readonly Dictionary<string, ParsedProgress> _stepProgress = [];
    readonly Dictionary<string, StepBar> _stepBars = [];
    DispatcherTimer? _stepTimer;
    /// <summary>Sube con cada lectura: lo que llega de una vieja (otra pestaña) se descarta.</summary>
    int _stepRead;

    /// <summary>Lo que ve la prueba: el avance que muestra el paso con ese id, o null.</summary>
    internal ParsedProgress? StepProgressShown(string stepId) => _stepProgress.GetValueOrDefault(stepId);

    /// <summary>Si la sesión que se mira tiene un comando en segundo plano, empieza a leerlo (una vez; se detiene solo).</summary>
    void WatchStepProgress()
    {
        if (_stepTimer is not null || CurrentCommands().Count == 0) return;
        _stepTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _stepTimer.Tick += (_, _) => ReadStepProgress();
        _stepTimer.Start();
        ReadStepProgress();
    }

    List<(string Key, AgentBlock Step, string File)> CurrentCommands() =>
        _current is { Shell: null } tab && !_creating ? [.. BackgroundCommands(tab).Select(c => (c.Key, c.Step, c.File))] : [];

    void ReadStepProgress()
    {
        var tab = _current;
        var commands = CurrentCommands();
        if (commands.Count == 0)
        {
            _stepTimer?.Stop();
            _stepTimer = null;
            _stepProgress.Clear();
            _stepBars.Clear();
            return;
        }
        var version = ++_stepRead;
        _ = Task.Run(() => commands.Select(c => (c.Key, c.Step, Parsed: ProgressParser.ReadTail(c.File))).ToList()).ContinueWith(read =>
        {
            if (!read.IsCompletedSuccessfully)
            {
                if (read.Exception is { } problem) ErrorLog.Write(problem);
                return;
            }
            Dispatcher.UIThread.Post(() => { if (version == _stepRead && tab == _current) ShowStepProgress(read.Result); });
        }, TaskScheduler.Default);
    }

    void ShowStepProgress(IReadOnlyList<(string Key, AgentBlock Step, ParsedProgress? Parsed)> read)
    {
        foreach (var (key, step, parsed) in read)
        {
            // Un comando que nunca dijo cuánto va no lleva barra (sigue con «en segundo plano»).
            if (CommandPercent(key, parsed?.Percent) is not { } percent) continue;
            var now = new ParsedProgress(percent, parsed?.Line, parsed?.Remaining);
            if (_stepProgress.TryGetValue(step.Id, out var before) && before == now) continue;
            _stepProgress[step.Id] = now;
            if (_stepBars.TryGetValue(step.Id, out var bar) && TopLevel.GetTopLevel(bar.Percent) is not null) FillStepBar(bar, now);
            else Redraw(step); // la primera vez: el paso se rehace con su barra
        }
    }

    /// <summary>
    /// Debajo de «en segundo plano»: el porcentaje y lo que falta en la misma línea (se agregan a header) y una barra fina
    /// (lo que devuelve). Null si ese paso no tiene avance que mostrar.
    /// </summary>
    Control? StepProgressBar(AgentBlock step, StackPanel header)
    {
        if (!_stepProgress.TryGetValue(step.Id, out var progress)) return null;
        var percent = Ui.Text("", 11.5, _ink.Secondary, family: Mono);
        percent.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(percent);
        var left = Ui.Text("", 11.5, _ink.Tertiary);
        left.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(left);
        var done = new ColumnDefinition(0, GridUnitType.Star);
        var rest = new ColumnDefinition(100, GridUnitType.Star);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(done);
        grid.ColumnDefinitions.Add(rest);
        grid.Children.Add(new Border { Background = _ink.Accent, CornerRadius = new CornerRadius(2) });
        var track = new Border
        {
            // Ancho fijo: la barra no cambia de largo con el texto de al lado.
            Width = 320, Height = 3, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2),
            Background = _ink.Track, ClipToBounds = true, Child = grid, Margin = new Thickness(0, 1, 0, 5),
        };
        var bar = new StepBar(percent, left, done, rest);
        _stepBars[step.Id] = bar;
        FillStepBar(bar, progress);
        return track;
    }

    void FillStepBar(StepBar bar, ParsedProgress progress)
    {
        var percent = Math.Clamp(progress.Percent ?? 0, 0, 100);
        bar.Percent.Text = Math.Floor(percent).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " %";
        ToolTip.SetTip(bar.Percent, progress.Line);
        bar.Left.Text = progress.Remaining is { Length: > 0 } remaining ? L.T("faltan {0}", remaining) : "";
        bar.Left.IsVisible = bar.Left.Text.Length > 0;
        bar.Done.Width = new GridLength(percent, GridUnitType.Star);
        bar.Rest.Width = new GridLength(100 - percent, GridUnitType.Star);
    }
}
