namespace Claupet;

using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

/// <summary>
/// Lo que pasa en Avance mientras no se mira: un punto en el ícono de Avance de cada sesión (azul si algo suyo terminó,
/// rojo si algo falló), que se borra al abrir su Avance, y un aviso de la Console cuando algo falla. Lo lee la Console
/// cada 2 s del mismo tablero que la vista (mientras la vista está abierta, la vista se lo pasa).
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>
    /// Un trabajo que falló sin que se mirara Avance: lo que dice el aviso, de qué sesión es (null si no es de ninguna, como
    /// una descarga de Claupet o un script sin pestaña, o si su sesión se cerró sin que esta Console supiera su nombre),
    /// si su sesión ya se cerró y cómo llevar a él.
    /// </summary>
    internal sealed record ProgressFailure(string Key, string Title, string? Detail, string? Session, Action Open, bool Closed = false);

    /// <summary>Un trabajo falló y su sesión no está mirando Avance: la Console lo avisa.</summary>
    public event Action<ProgressFailure>? ProgressFailed;

    /// <summary>Lo que terminó o falló de cada sesión desde la última vez que se miró su Avance.</summary>
    readonly Dictionary<Tab, (int Done, int Failed)> _progressDots = [];
    /// <summary>El título de cada sesión que se vio, por su clave: el aviso de una sesión que ya se cerró lo dice.</summary>
    readonly Dictionary<string, string> _sessionTitles = [];
    /// <summary>El estado de cada trabajo en la lectura anterior: un cambio a terminado o fallido es lo que se cuenta.</summary>
    Dictionary<string, string>? _progressSeen;
    DateTimeOffset _progressSince = DateTimeOffset.Now;
    DispatcherTimer? _progressWatch;
    /// <summary>El punto del ícono de Avance y su botón, en el panel que se ve.</summary>
    Border? _progressDot;
    Border? _progressTabButton;

    /// <summary>Empieza a leer el tablero cada 2 s para el punto y el aviso (lo llama la Console).</summary>
    public void WatchProgressBoard()
    {
        if (_progressWatch is not null) return;
        _progressWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _progressWatch.Tick += (_, _) =>
        {
            if (_progressTimer is not null) return; // la vista ya lo lee y lo pasa
            var board = ProgressBoard.Folder;
            _ = Task.Run(() => ProgressBoard.List(DateTimeOffset.Now, board)).ContinueWith(task =>
            {
                if (task.IsCompletedSuccessfully) Dispatcher.UIThread.Post(() => NoteProgress(task.Result));
            }, TaskScheduler.Default);
        };
        _progressWatch.Start();
    }

    /// <summary>¿Esa sesión está mirando su Avance? (es la elegida, la Terminal se ve y el panel está abierto en Avance).</summary>
    internal bool WatchingProgress(Tab tab) =>
        _current == tab && !_creating && _projects.PanelOpen && _projects.PanelTab == "avance" && tab.SideFile is null && TopLevel.GetTopLevel(this) is not null;

    /// <summary>
    /// Mira qué cambió en el tablero: lo de una sesión que pasó a terminado o fallido sin que ella mirara su Avance suma a
    /// su punto; si falló, además se avisa. Lo que no es de ninguna sesión (una descarga de Claupet, un script sin pestaña)
    /// no tiene pestaña donde poner el punto, ni lo de una sesión que ya se cerró: si falla y no se está mirando Avance, solo
    /// se avisa. La primera lectura solo aprende cómo estaba todo (lo viejo no se cuenta).
    /// </summary>
    internal void NoteProgress(IReadOnlyList<ProgressEntry> entries)
    {
        foreach (var t in _tabs)
            if (t.Shell is null) _sessionTitles[t.Agent.Driver.CanvasKey] = Title(t);
        var first = _progressSeen is null;
        var seen = _progressSeen ?? [];
        var now = new Dictionary<string, string>();
        foreach (var e in entries)
        {
            now[e.Id] = e.State;
            if (e.State is not (ProgressStates.Done or ProgressStates.Failed)) continue;
            // Terminó desde la lectura anterior, o apareció ya terminado pero después de empezar a mirar (fue muy rápido).
            var before = seen.GetValueOrDefault(e.Id);
            var fresh = before is null ? !first && e.Updated >= _progressSince : before != e.State;
            if (!fresh) continue;
            if (ProgressTab(e) is not { } tab)
            {
                // Sin pestaña: no es de ninguna sesión o su sesión se cerró. Se ve en el Avance de cualquier sesión.
                if (e.State == ProgressStates.Failed && !(_current is { } open && WatchingProgress(open)))
                {
                    var loose = e.Id;
                    var closed = e.Session is not null;
                    var name = e.Session is { } session ? _sessionTitles.GetValueOrDefault(session) : null;
                    ProgressFailed?.Invoke(new(loose, e.Title, e.Detail, name, () => ShowProgressInCurrent(loose), closed));
                }
                continue;
            }
            if (WatchingProgress(tab)) continue;
            var (done, failed) = _progressDots.GetValueOrDefault(tab);
            _progressDots[tab] = e.State == ProgressStates.Failed ? (done, failed + 1) : (done + 1, failed);
            if (e.State == ProgressStates.Failed)
            {
                var key = e.Id;
                ProgressFailed?.Invoke(new(key, e.Title, e.Detail, Title(tab), () => ShowProgressOf(tab, key)));
            }
        }
        _progressSeen = now;
        foreach (var gone in _progressDots.Keys.Where(t => !_tabs.Contains(t)).ToList()) _progressDots.Remove(gone);
        PaintProgressDot(animate: true);
    }

    /// <summary>Lo que lleva el punto de una sesión: cuántos terminaron y cuántos fallaron sin mirar.</summary>
    internal (int Done, int Failed) ProgressDot(Tab tab) => _progressDots.GetValueOrDefault(tab);

    /// <summary>Se abrió Avance en esa sesión: su punto se borra (los dos colores).</summary>
    void ClearProgressDot(Tab tab)
    {
        if (!_progressDots.Remove(tab)) return;
        PaintProgressDot(animate: false);
    }

    /// <summary>«Ver en Avance»: elige la sesión, abre el panel en Avance, lleva el trabajo a la vista y borra el punto.</summary>
    internal void ShowProgressOf(Tab tab, string key)
    {
        if (!_tabs.Contains(tab)) return;
        _progressFocus = key;
        tab.SideFile = null;
        _projects.PanelTab = "avance";
        _projects.PanelOpen = true;
        _projects.Save();
        if (_current == tab) Build();
        else Select(tab);
    }

    /// <summary>«Ver en Avance» de un trabajo sin sesión: la pestaña Avance de la sesión activa; sin ninguna, solo la Terminal.</summary>
    internal void ShowProgressInCurrent(string key)
    {
        if (_current is { } tab && _tabs.Contains(tab)) ShowProgressOf(tab, key);
    }

    /// <summary>El texto del ícono de Avance con punto: cuántos fallaron o, si ninguno, cuántos terminaron.</summary>
    internal static string ProgressDotTip((int Done, int Failed) dot) => dot switch
    {
        { Failed: 1 } => L.T("Avance: 1 trabajo falló"),
        { Failed: > 1 } => L.T("Avance: {0} trabajos fallaron", dot.Failed),
        { Done: 1 } => L.T("Avance: 1 trabajo terminó"),
        { Done: > 1 } => L.T("Avance: {0} trabajos terminaron", dot.Done),
        _ => L.T("Avance"),
    };

    /// <summary>El punto de 7 × 7 con su aro de 2 px del color del panel, arriba a la derecha del ícono de Avance.</summary>
    Border ProgressBadge()
    {
        var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5) };
        var ring = new Border
        {
            Width = 11, Height = 11, CornerRadius = new CornerRadius(5.5), Background = _ink.Surface, Child = dot,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 2, 0),
            IsHitTestVisible = false, RenderTransformOrigin = RelativePoint.Center,
        };
        _progressDot = ring;
        PaintProgressDot(animate: false);
        return ring;
    }

    /// <summary>Pinta el punto de la sesión que se ve: rojo si algo falló, azul si solo terminó; aparece con escala de 0 a 1 en 180 ms.</summary>
    void PaintProgressDot(bool animate)
    {
        if (_progressDot is not { Child: Border dot } ring) return;
        var counts = _current is { } tab ? ProgressDot(tab) : default;
        var show = counts.Done + counts.Failed > 0;
        dot.Background = counts.Failed > 0 ? _ink.Danger : ProgressBlue;
        if (_progressTabButton is { } button)
        {
            ToolTip.SetTip(button, ProgressDotTip(counts));
            Ui.AutomationName(button, ProgressDotTip(counts));
        }
        var wasShown = ring.IsVisible && ring.Tag is true;
        ring.Tag = show;
        if (show && !wasShown && animate && Animate)
        {
            ring.IsVisible = true;
            ring.RenderTransform = TransformOperations.Parse("scale(0)");
            ring.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new CubicEaseOut() }];
            Dispatcher.UIThread.Post(() => ring.RenderTransform = TransformOperations.Parse("scale(1)"), DispatcherPriority.Render);
            return;
        }
        ring.Transitions = null;
        ring.RenderTransform = null;
        ring.IsVisible = show;
    }
}
