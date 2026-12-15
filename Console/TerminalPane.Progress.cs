namespace Claupet;

using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// La vista Avance del panel de la derecha: cómo va todo lo que tiene porcentaje, sin tener que preguntarle al agente.
/// Junta las descargas de Claupet (modelo local, voces, extensiones, actualización), lo que el agente informa con
/// progress_update, lo que un script informa con cpt progress y los comandos en segundo plano (y de las terminales) que
/// imprimen su avance. Se lee cada 2 s mientras se ve; si nada cambió de forma, solo cambian los números y las barras.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Un anillo a medio llenar.</summary>
    const string ProgressIcon = "M12,3.5 A8.5,8.5 0 1 1 3.5,12 M12,7.5 A4.5,4.5 0 1 1 7.5,12";

    /// <summary>Algo con avance: qué es, cuánto va, cómo terminó, sus etapas y de qué pestaña es (si es de una).</summary>
    internal sealed record ProgressItem(string Key, string Title, string? Detail, double? Percent, string? Remaining, string State,
        string Source, IReadOnlyList<ProgressStage> Stages, Tab? Tab, DateTimeOffset Updated);

    sealed record ProgressParts(TextBlock Percent, ColumnDefinition Done, ColumnDefinition Left, TextBlock Detail);

    /// <summary>Un comando que se lee: su clave, su título, de qué pestaña es y su salida (un archivo o las últimas líneas).</summary>
    sealed record ProgressSource(string Key, string Title, Tab Tab, string? File, string? Text);

    DispatcherTimer? _progressTimer;
    /// <summary>Lo que se dibujó (en qué panel y con qué forma): si sigue igual, solo cambian los números.</summary>
    (StackPanel Body, string Key)? _progressShown;
    readonly Dictionary<string, ProgressParts> _progressParts = [];
    /// <summary>El último porcentaje que mostró cada comando: si sus últimas líneas no lo dicen, sigue el de antes.</summary>
    readonly Dictionary<string, double> _commandPercent = [];
    /// <summary>Un número propio para cada pestaña y cada comando de terminal: la clave de su fila, sin choques.</summary>
    readonly ConditionalWeakTable<object, string> _progressKeys = new();
    int _progressNext;

    string KeyOf(object owner) => _progressKeys.GetValue(owner, _ => (++_progressNext).ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Lo que ve la prueba: las filas de Avance, en orden.</summary>
    internal IReadOnlyList<ProgressItem> ProgressShown { get; private set; } = [];

    void StartProgress(Tab tab)
    {
        ShowProgress(tab);
        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _progressTimer.Tick += (_, _) => ShowProgress(tab);
        _progressTimer.Start();
    }

    /// <summary>Toma lo que hay que leer (en el hilo de la interfaz), lo lee aparte y lo pinta si la vista sigue siendo la misma.</summary>
    void ShowProgress(Tab tab)
    {
        if (_sideGuard?.Held == true) return; // se intenta en la próxima vuelta
        var version = _sideVersion;
        var sources = ReadableOutputs();
        var board = ProgressBoard.Folder;
        _ = Task.Run(() =>
        {
            var entries = ProgressBoard.List(DateTimeOffset.Now, board);
            var read = sources.Select(s => (s, s.File is { } file ? ProgressParser.ReadTail(file) : ProgressParser.Parse(s.Text ?? ""))).ToList();
            return (entries, read);
        }).ContinueWith(task =>
        {
            if (!task.IsCompletedSuccessfully)
            {
                if (task.Exception is { } problem) ErrorLog.Write(problem);
                return;
            }
            Dispatcher.UIThread.Post(() =>
            {
                if (version != _sideVersion) return;
                PaintProgress(tab, ProgressItems(task.Result.entries, task.Result.read));
            });
        }, TaskScheduler.Default);
    }

    /// <summary>Los comandos en segundo plano de cada sesión (su salida está en un archivo) y lo que corre en cada terminal.</summary>
    List<ProgressSource> ReadableOutputs()
    {
        var sources = new List<ProgressSource>();
        foreach (var t in _tabs)
        {
            if (t.Shell is { } shell)
            {
                if (shell.Transcript.Blocks.LastOrDefault(b => b.Running) is { } block)
                    sources.Add(new("shell-" + KeyOf(block), block.Command.ReplaceLineEndings(" ").Trim(), t, null,
                        string.Join("\n", block.Lines.TakeLast(40))));
                continue;
            }
            foreach (var (key, task, step, file) in BackgroundCommands(t))
            {
                var title = task.Description.Length > 0 ? task.Description : step.Text is { Length: > 0 } text ? text : Title(t);
                sources.Add(new(key, title, t, file, null));
            }
        }
        return sources;
    }

    /// <summary>
    /// Los comandos que una sesión dejó en segundo plano y siguen corriendo, con el paso que los lanzó y el archivo donde
    /// Claude Code guarda lo que imprimen. Los leen la pestaña Avance y el chat (TerminalPane.StepProgress.cs).
    /// </summary>
    IEnumerable<(string Key, AgentTask Task, AgentBlock Step, string File)> BackgroundCommands(Tab tab)
    {
        var transcript = tab.Agent.Transcript;
        foreach (var task in transcript.Tasks)
        {
            if (!task.Background || task.State != StepState.Running) continue;
            if (transcript.StepById(task.StepId) is not { } step || ProgressParser.CommandOutput(step.Output) is not { } file) continue;
            yield return ("command-" + KeyOf(tab) + "-" + task.Id, task, step, file);
        }
    }

    /// <summary>
    /// El porcentaje de un comando: el que acaba de leerse o, si sus últimas líneas no lo dicen, el último que dijo. Null
    /// si nunca dijo cuánto va.
    /// </summary>
    double? CommandPercent(string key, double? read)
    {
        if (read is { } now) return _commandPercent[key] = now;
        return _commandPercent.TryGetValue(key, out var before) ? before : null;
    }

    /// <summary>Junta el tablero con lo leído de los comandos. Un comando que nunca dijo cuánto va no se muestra (está en Procesos).</summary>
    List<ProgressItem> ProgressItems(IReadOnlyList<ProgressEntry> entries, IReadOnlyList<(ProgressSource Source, ParsedProgress? Parsed)> read)
    {
        var items = new List<ProgressItem>();
        var now = DateTimeOffset.Now;
        foreach (var (source, parsed) in read)
        {
            if (CommandPercent(source.Key, parsed?.Percent) is not { } percent) continue;
            items.Add(new(source.Key, source.Title, parsed?.Line, percent, parsed?.Remaining, ProgressStates.Running, ProgressSources.Command, [], source.Tab, now));
        }
        // Los comandos que ya no corren se olvidan.
        foreach (var gone in _commandPercent.Keys.Except(read.Select(r => r.Source.Key)).ToList()) _commandPercent.Remove(gone);
        foreach (var e in entries)
        {
            var tab = e.Session is { } session ? _tabs.FirstOrDefault(t => t.Shell is null && t.Agent.Driver.CanvasKey == session) : null;
            // Un script de fuera de la Terminal: es de la sesión que trabaja en esa carpeta, si hay una.
            if (tab is null && e.Session is null && e.Source == ProgressSources.Script && e.Folder is { } folder)
                tab = _tabs.FirstOrDefault(t => t.Shell is null && SameFolder(t.Agent.Options.Folder, folder));
            items.Add(new(e.Id, e.Title, e.Detail, e.Percent, e.Remaining, e.State, e.Source, e.Stages, tab, e.Updated));
        }
        return items;
    }

    /// <summary>Lo de esta sesión primero, después las descargas de Claupet y al final lo de las otras sesiones.</summary>
    void PaintProgress(Tab current, IReadOnlyList<ProgressItem> items)
    {
        var groups = new (string Title, List<ProgressItem> Items)[]
        {
            (L.T("Esta sesión"), [.. items.Where(i => i.Tab == current)]),
            ("Claupet", [.. items.Where(i => i.Tab is null && i.Source == ProgressSources.Download)]),
            (L.T("Otras sesiones"), [.. items.Where(i => i.Tab != current && !(i.Tab is null && i.Source == ProgressSources.Download))]),
        };
        ProgressShown = [.. groups.SelectMany(g => g.Items)];
        var key = string.Join("|", groups.Select(g => g.Title + ":" + string.Join(",", g.Items.Select(Shape))));
        if (_progressShown is { } shown && shown.Body == _sideBody && shown.Key == key)
        {
            foreach (var item in ProgressShown)
                if (_progressParts.TryGetValue(item.Key, out var parts)) Fill(parts, item, current);
            return;
        }
        if (_sideGuard?.Held == true) return;
        _progressShown = (_sideBody, key);
        _progressParts.Clear();
        _sideBody.Children.Clear();
        if (ProgressShown.Count == 0)
        {
            _sideBody.Children.Add(Hint(L.T("Nada en curso. Aquí aparecen las descargas de Claupet, los comandos que muestran su porcentaje y el avance que informa el agente.")));
            return;
        }
        foreach (var (title, list) in groups)
        {
            if (list.Count == 0) continue;
            var header = Ui.Text(title, 11, _ink.Tertiary, FontWeight.SemiBold);
            header.Margin = new Thickness(8, 10, 8, 2);
            _sideBody.Children.Add(header);
            foreach (var item in list) _sideBody.Children.Add(ProgressRow(item, current));
        }
        _sideBody.Children.Add(Hint(L.T("Se actualiza cada 2 segundos.")));
    }

    /// <summary>La forma de una fila: si cambia (otro estado, otras etapas, otra pestaña), se rehace la lista.</summary>
    string Shape(ProgressItem i) =>
        $"{i.Key}/{i.State}/{i.Percent is null}/{(i.Tab is null ? "" : KeyOf(i.Tab))}/{string.Join(";", i.Stages.Select(s => s.State + ":" + s.Text))}";

    Control ProgressRow(ProgressItem item, Tab current)
    {
        var box = new StackPanel { Spacing = 5 };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        var title = Ui.Text(item.Title, 12.5, _ink.Text);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(title, item.Title);
        head.Children.Add(title);
        var percent = Ui.Text("", 11.5, StateBrush(item.State), family: Mono);
        percent.VerticalAlignment = VerticalAlignment.Center;
        percent.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(percent, 1);
        head.Children.Add(percent);
        // Lo terminado del tablero se puede quitar antes de que se vaya solo.
        if (ProgressStates.Finished(item.State) && item.Source != ProgressSources.Command)
        {
            var remove = Round(Icons.Cross, L.T("Quitar de Avance"), () =>
            {
                ProgressBoard.Remove(item.Key);
                ShowProgress(current);
            });
            remove.Width = 22;
            remove.Height = 22;
            remove.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(remove, 2);
            head.Children.Add(remove);
        }
        box.Children.Add(head);

        var done = new ColumnDefinition(0, GridUnitType.Star);
        var left = new ColumnDefinition(100, GridUnitType.Star);
        var bar = new Grid();
        bar.ColumnDefinitions.Add(done);
        bar.ColumnDefinitions.Add(left);
        var fill = new Border { Background = StateBrush(item.State), CornerRadius = new CornerRadius(2) };
        bar.Children.Add(fill);
        // Sin porcentaje: un tramo que late, para que se vea que sigue.
        if (item.Percent is null && item.State == ProgressStates.Running) Pulse(fill);
        box.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = _ink.Track, ClipToBounds = true, Child = bar });

        var detail = Ui.Text("", 11, _ink.Tertiary);
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        box.Children.Add(detail);
        if (item.Stages.Count > 0)
        {
            var stages = new StackPanel { Spacing = 3, Margin = new Thickness(0, 2, 0, 0) };
            foreach (var stage in item.Stages) stages.Children.Add(StageRow(stage, item.State == ProgressStates.Running));
            box.Children.Add(stages);
        }

        var parts = new ProgressParts(percent, done, left, detail);
        _progressParts[item.Key] = parts;
        Fill(parts, item, current);

        // La de otra pestaña lleva a ella.
        Border holder = item.Tab is { } tab && tab != current
            ? Ui.Press(box, () => { if (_tabs.Contains(tab)) Select(tab); }, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, item.Title)
            : new Border { Child = box };
        if (item.Tab is { } other && other != current) ToolTip.SetTip(holder, L.T("{0}\nTóquelo para ir a su pestaña.", Title(other)));
        holder.Padding = new Thickness(8, 7);
        holder.CornerRadius = new CornerRadius(8);
        return holder;
    }

    /// <summary>Los números, la barra y la línea de abajo de una fila (lo que cambia en cada vuelta).</summary>
    void Fill(ProgressParts parts, ProgressItem item, Tab current)
    {
        // Lo que estima el agente lleva «≈» (al pasar el mouse lo dice); lo medido, el número solo.
        var estimate = item.Source == ProgressSources.Agent && item.State == ProgressStates.Running && item.Percent is not null;
        parts.Percent.Text = item.State switch
        {
            ProgressStates.Done => L.T("Terminado"),
            ProgressStates.Failed => L.T("Falló"),
            ProgressStates.Stopped => L.T("Detenido"),
            _ => item.Percent is { } p ? (estimate ? "≈ " : "") + Math.Floor(p).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " %" : "",
        };
        ToolTip.SetTip(parts.Percent, estimate ? L.T("estimación del agente") : null);
        // Terminado: la barra llena (o hasta donde llegó si falló); sin porcentaje, un tramo.
        var share = Math.Clamp(item.State == ProgressStates.Done ? 100 : item.Percent ?? (item.State == ProgressStates.Running ? 30 : 0), 0, 100);
        parts.Done.Width = new GridLength(share, GridUnitType.Star);
        parts.Left.Width = new GridLength(100 - share, GridUnitType.Star);
        var line = DetailLine(item, current);
        parts.Detail.Text = line;
        parts.Detail.IsVisible = line.Length > 0;
        ToolTip.SetTip(parts.Detail, line.Length > 0 ? line : null);
    }

    /// <summary>Qué hace ahora, lo que falta, de qué sesión es si es de otra y, si calla o ya terminó, desde cuándo.</summary>
    string DetailLine(ProgressItem item, Tab current)
    {
        var pieces = new List<string>();
        if (item.Detail is { Length: > 0 } detail) pieces.Add(detail.ReplaceLineEndings(" "));
        // Lo que falta, si la línea no lo dice ya (la de tqdm lo trae: [01:10<00:51]).
        if (item.Remaining is { Length: > 0 } remaining && item.State == ProgressStates.Running && item.Detail?.Contains(remaining, StringComparison.Ordinal) != true)
            pieces.Add(L.T("faltan {0}", remaining));
        if (item.Tab is { } tab && tab != current) pieces.Add(Title(tab));
        if (ProgressStates.Finished(item.State)) pieces.Add(Format.Ago(item.Updated));
        else if (item.Source is ProgressSources.Agent or ProgressSources.Script && DateTimeOffset.Now - item.Updated > TimeSpan.FromMinutes(2))
            pieces.Add(L.T("actualizado {0}", Format.Ago(item.Updated)));
        return string.Join(" · ", pieces);
    }

    IBrush StateBrush(string state) => state switch
    {
        ProgressStates.Failed => _ink.Danger,
        ProgressStates.Stopped => _ink.Warn,
        _ => _ink.Accent,
    };

    /// <summary>
    /// Una etapa: hecha (una marca), en curso (un punto que late), falló (una cruz) o pendiente (un círculo vacío). live:
    /// el trabajo sigue; si no (se detuvo), la que estaba en curso no late.
    /// </summary>
    Control StageRow(ProgressStage stage, bool live)
    {
        var state = stage.State == ProgressStates.Running && !live ? ProgressStates.Pending : stage.State;
        Control mark = state switch
        {
            ProgressStates.Done => Ui.Icon(Icons.Check, _ink.Accent, 11, 2.2),
            ProgressStates.Failed => Ui.Icon(Icons.Cross, _ink.Danger, 10, 2.2),
            ProgressStates.Running => new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = _ink.Accent },
            _ => new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), BorderBrush = _ink.Tertiary, BorderThickness = new Thickness(1.2) },
        };
        if (state == ProgressStates.Running) Pulse(mark);
        var holder = new Border { Width = 12, Height = 14, Child = mark, VerticalAlignment = VerticalAlignment.Top };
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        var text = Ui.Text(stage.Text, 11.5, state switch
        {
            ProgressStates.Running => _ink.Text,
            ProgressStates.Done => _ink.Secondary,
            ProgressStates.Failed => _ink.Danger,
            _ => _ink.Tertiary,
        });
        text.TextWrapping = TextWrapping.Wrap;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        row.Children.Add(holder);
        Grid.SetColumn(text, 1);
        text.Margin = new Thickness(5, 0, 0, 0);
        row.Children.Add(text);
        return row;
    }
}
