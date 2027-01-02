namespace Claupet;

using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

/// <summary>
/// La lista de «Solo íconos». Cada pestaña muestra su cara (las dos primeras letras de su título, con el sello chico de su
/// agente si no es Claude Code), y cada proyecto empieza con una ficha de sus iniciales en un color fijo. El estado se ve
/// de lejos: lo que le necesita a la persona va entero en ámbar, lo que trabaja lleva un trazo que recorre su borde, la que
/// terminó sin que la viera, un punto, y la cerrada queda solo con su contorno. La abierta se marca con un fondo suave
/// (nunca con una franja de color), y al pasar el cursor sale una tarjeta con todo.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Cómo está una pestaña, de lo que más pide atención a lo que menos.</summary>
    internal enum TabMood { Needs, Working, Failed, Unseen, Background, Idle, Closed }

    /// <summary>Solo íconos o con descripción (lo mismo que el botón de la columna; también lo usan las pruebas).</summary>
    internal bool IconsOnly
    {
        get => _look.IconsOnly;
        set { if (value != _look.IconsOnly) ChangeLook(l => l.IconsOnly = value); }
    }

    /// <summary>El estado de la pestaña: el de su agente o, si es una terminal de comandos, el de su comando.</summary>
    static TabMood MoodOf(Tab tab) => tab.Shell is { } shell
        ? shell.Transcript.Busy ? TabMood.Working : shell.Running ? TabMood.Idle : TabMood.Closed
        // La que se pausó sola por estar quieta no está cerrada: se retoma al abrirla.
        : MoodOf(tab.Agent.Transcript, tab.Agent.Running || tab.Hibernated, tab.Unseen);

    /// <summary>
    /// El estado de un agente: le necesita (un permiso o una pregunta sin responder), trabajando, cerrado, el último turno
    /// falló, terminó sin que la persona lo viera, con tareas en segundo plano o sin novedad.
    /// </summary>
    internal static TabMood MoodOf(AgentTranscript t, bool running, bool unseen)
    {
        if (Waiting(t)) return TabMood.Needs;
        if (t.Busy) return TabMood.Working;
        if (!running) return TabMood.Closed;
        if (t.Blocks.LastOrDefault(b => b.Kind is AgentBlockKind.Done or AgentBlockKind.Ask) is { Kind: AgentBlockKind.Done, Failed: true })
            return TabMood.Failed;
        if (unseen) return TabMood.Unseen;
        return t.BackgroundTasks > 0 ? TabMood.Background : TabMood.Idle;
    }

    /// <summary>Palabras que no sirven de cara («la», «de», «please»…): se salta a la siguiente.</summary>
    static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase)
    {
        "el", "la", "los", "las", "un", "una", "unos", "unas", "de", "del", "al", "a", "en", "y", "o", "que", "por", "para", "con", "me", "mi", "se", "lo",
        "the", "an", "of", "to", "and", "or", "in", "on", "for", "please", "can", "you",
    };

    /// <summary>
    /// La cara de una sesión: las dos primeras letras de la primera palabra que diga algo de su título («Revisa los
    /// permisos» → «Re»). Sin título todavía (una sesión recién abierta), null: se ve la marca de su agente.
    /// </summary>
    internal static string? Monogram(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var words = System.Text.RegularExpressions.Regex.Matches(title, @"[\p{L}\p{N}]+").Select(m => m.Value).ToList();
        var word = words.FirstOrDefault(w => !Filler.Contains(w)) ?? words.FirstOrDefault();
        if (word is null) return null;
        var elements = new List<string>();
        var each = System.Globalization.StringInfo.GetTextElementEnumerator(word);
        while (elements.Count < 2 && each.MoveNext()) elements.Add((string)each.Current);
        return elements.Count == 1 ? elements[0].ToUpperInvariant() : elements[0].ToUpperInvariant() + elements[1].ToLowerInvariant();
    }

    /// <summary>
    /// Las iniciales de un proyecto por su carpeta: una por parte del nombre (claude-usage-tray o claudeUsageTray → «CU»),
    /// o las dos primeras letras si es una sola palabra (orbit → «OR»).
    /// </summary>
    internal static string ProjectInitials(string folder)
    {
        var name = Path.GetFileName(folder.TrimEnd('\\', '/'));
        if (name.Length == 0) name = folder;
        var parts = System.Text.RegularExpressions.Regex.Matches(name, @"\p{Lu}?[\p{Ll}\p{N}]+|\p{Lu}+(?![\p{Ll}])").Select(m => m.Value).ToList();
        if (parts.Count >= 2) return (parts[0][..1] + parts[1][..1]).ToUpperInvariant();
        var only = parts.FirstOrDefault() ?? name;
        return (only.Length >= 2 ? only[..2] : only).ToUpperInvariant();
    }

    /// <summary>
    /// El color de un proyecto: uno de la paleta de los especialistas, siempre el mismo para la misma carpeta (no depende
    /// del orden ni de la sesión: el hash es propio, no string.GetHashCode, que cambia en cada arranque).
    /// </summary>
    internal static Color ProjectColor(string folder)
    {
        uint hash = 2166136261;
        foreach (var c in folder.TrimEnd('\\', '/').ToLowerInvariant()) hash = (hash ^ c) * 16777619;
        return Color.Parse(Specialist.Colors[hash % (uint)Specialist.Colors.Length]);
    }

    /// <summary>Un proyecto en la lista de íconos: su ficha y, si no está plegado, sus pestañas.</summary>
    Control IconGroup(string folder, IReadOnlyList<Tab> tabs, bool first)
    {
        var color = ProjectColor(folder);
        var folded = _projects.IsFolded(folder);
        // Los proyectos se separan por su ficha y un espacio, sin línea de color al costado.
        var group = new StackPanel { Spacing = 2, Margin = new Thickness(0, first ? 0 : 12, 0, 0) };
        group.Children.Add(ProjectChip(folder, tabs, folded, color));
        if (folded) return group;
        foreach (var tab in tabs) group.Children.Add(TabIcon(tab));
        return group;
    }

    /// <summary>
    /// La ficha de un proyecto: sus iniciales en su color. Un clic lo pliega o lo despliega; plegado, si alguna de sus
    /// pestañas le necesita (o terminó sin verla), la ficha lo dice con su punto.
    /// </summary>
    Control ProjectChip(string folder, IReadOnlyList<Tab> tabs, bool folded, Color color)
    {
        var name = Path.GetFileName(folder.TrimEnd('\\', '/'));
        var label = Ui.Text(ProjectInitials(folder), 11, new SolidColorBrush(color), FontWeight.Bold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var chip = new Border
        {
            Width = 38,
            Height = 20,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(color, folded ? 0.30 : 0.18),
            Child = label,
        };
        var face = new Panel { Width = 38, Height = 20 };
        face.Children.Add(chip);
        if (folded && tabs.Select(MoodOf).DefaultIfEmpty(TabMood.Idle).Min() is var mood and (TabMood.Needs or TabMood.Failed or TabMood.Unseen))
            face.Children.Add(MoodDot(mood == TabMood.Needs ? _ink.Warn : mood == TabMood.Failed ? _ink.Danger : _ink.Accent, -3));
        var item = Ui.Press(face, () =>
        {
            _projects.SetFolded(folder, !folded);
            _projects.Save();
            RenderList();
        }, (b, on) => b.Opacity = on ? 0.85 : 1, name);
        item.HorizontalAlignment = HorizontalAlignment.Center;
        item.Margin = new Thickness(0, 2, 0, 2);
        ToolTip.SetTip(item, $"{name}\n{(tabs.Count == 1 ? L.T("1 sesión") : L.T("{0} sesiones", tabs.Count))} · {(folded ? L.T("clic para desplegar") : L.T("clic para plegar"))}");
        return item;
    }

    /// <summary>Una pestaña en la lista de íconos: su cara, su estado y, si es la abierta, su fondo suave.</summary>
    Control TabIcon(Tab tab)
    {
        var current = tab == _current && !_creating;
        var mood = MoodOf(tab);
        var specialist = tab.Shell is null ? tab.Agent.Options.Specialist : null;
        Border badge;
        if (mood == TabMood.Needs)
        {
            // Lo único que pide algo de la persona: la pestaña entera en ámbar.
            var mark = Ui.Text("!", 17, _ink.Warn, FontWeight.ExtraBold);
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            badge = new Border { Background = Ui.Translucent(_ink.Warn, 0.16), BorderBrush = _ink.Warn, BorderThickness = new Thickness(1.5), Child = mark };
        }
        else if (specialist is not null)
        {
            var color = new SolidColorBrush(Color.Parse(specialist.Color));
            badge = new Border
            {
                Background = Ui.Translucent(color, 0.22),
                Child = Ui.Icon(SpecialistsPane.Glyphs.TryGetValue(specialist.Glyph, out var glyph) ? glyph : SpecialistsPane.Icon, color, 15, 1.9),
            };
        }
        else
        {
            var monogram = tab.Shell is null ? Monogram(tab.Agent.Name ?? FirstAsk(tab)) : null;
            var closed = mood == TabMood.Closed;
            var ink = current ? _ink.Text : closed ? _ink.Tertiary : _ink.Secondary;
            var face = monogram is { } letters
                ? Ui.Text(letters, 13, ink, FontWeight.SemiBold)
                : Ui.Text(KindMark(tab), tab.Shell is null ? 15 : 12.5, tab.Shell is null && !closed ? _ink.Accent : ink, FontWeight.Bold, Mono);
            face.HorizontalAlignment = HorizontalAlignment.Center;
            // Abierta, con relleno; cerrada, solo el contorno y las letras tenues (sin bajarle la opacidad a todo).
            badge = closed && !current
                ? new Border { Background = Brushes.Transparent, BorderBrush = _ink.Hairline, BorderThickness = new Thickness(1.5), Child = face }
                : new Border { Background = current ? _ink.Raised : _ink.Pill, Child = face };
        }
        badge.Width = 32;
        badge.Height = 32;
        badge.CornerRadius = new CornerRadius(8);
        if (current && mood != TabMood.Needs) badge.Background = _ink.Raised;

        var cell = new Panel { Width = 44, Height = 44 };
        if (mood == TabMood.Working) cell.Children.Add(Trace());
        badge.HorizontalAlignment = HorizontalAlignment.Center;
        badge.VerticalAlignment = VerticalAlignment.Center;
        cell.Children.Add(badge);
        // El agente, en un sello chico abajo a la derecha, solo si no es Claude Code: el de siempre no se marca.
        if (mood != TabMood.Needs && specialist is null && tab.Shell is null && tab.Agent.Options.Kind != AgentKinds.Claude
            && Monogram(tab.Agent.Name ?? FirstAsk(tab)) is not null)
        {
            var seal = Ui.Text(KindMark(tab), 9, _ink.Secondary, FontWeight.Bold, Mono);
            seal.HorizontalAlignment = HorizontalAlignment.Center;
            seal.VerticalAlignment = VerticalAlignment.Center;
            cell.Children.Add(new Border
            {
                MinWidth = 15,
                Height = 15,
                Padding = new Thickness(2, 0),
                CornerRadius = new CornerRadius(5),
                Background = _ink.Window,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 1, 1),
                Child = seal,
            });
        }
        switch (mood)
        {
            case TabMood.Failed: cell.Children.Add(MoodDot(_ink.Danger, 4)); break;
            case TabMood.Unseen:
            case TabMood.Background: cell.Children.Add(MoodDot(_ink.Accent, 4)); break;
        }

        cell.HorizontalAlignment = HorizontalAlignment.Center;
        // La abierta: un fondo suave, como el resto de la Console (nada de franjas de color para marcar lo activo).
        var item = Ui.Press(cell, () => Select(tab), current ? null : (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, Title(tab));
        item.Margin = new Thickness(4, 0);
        item.CornerRadius = new CornerRadius(10);
        item.Background = current ? _ink.Pill : Brushes.Transparent;
        ToolTip.SetTip(item, TabCard(tab, mood));
        Renames(item, tab);
        return item;
    }

    /// <summary>El primer pedido de la pestaña (su título automático); null si todavía no pidió nada.</summary>
    static string? FirstAsk(Tab tab) =>
        tab.Agent.Transcript.Blocks.FirstOrDefault(b => b.Kind == AgentBlockKind.Ask)?.Text is { Length: > 0 } ask ? (ask.Length > 200 ? ask[..200] : ask) : tab.TitleWas;

    /// <summary>Un punto de estado arriba a la derecha, con el borde del fondo de la lista para que se despegue.</summary>
    Border MoodDot(IBrush color, double inset) => new()
    {
        Width = 10,
        Height = 10,
        CornerRadius = new CornerRadius(99),
        Background = color,
        BorderBrush = _ink.Window,
        BorderThickness = new Thickness(2),
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, inset, inset, 0),
    };

    /// <summary>Lado del trazo de «trabajando»: rodea el ícono de 32 a 3 px, con su misma forma.</summary>
    const double TraceSide = 40, TraceStroke = 2.2, TraceRadius = 11;

    /// <summary>Dónde arranca el tramo, en fracción del borde (desfase): sobre la esquina de arriba a la derecha.</summary>
    const double TraceStart = 0.42;

    /// <summary>
    /// El largo del borde del trazo en grosores de línea (Avalonia mide los guiones así): los cuatro lados rectos más las
    /// cuatro esquinas, que juntas son un círculo.
    /// </summary>
    internal static double TraceLength
    {
        get
        {
            var side = TraceSide - TraceStroke;
            var radius = TraceRadius;
            return (4 * (side - 2 * radius) + 2 * Math.PI * radius) / TraceStroke;
        }
    }

    /// <summary>
    /// «Trabajando»: un tramo que recorre el borde redondeado del ícono sobre un contorno tenue, con la misma forma del
    /// ícono para que no se salga de su celda (quieto si las animaciones están apagadas).
    /// </summary>
    Control Trace()
    {
        var trace = new Panel { Width = TraceSide, Height = TraceSide, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        trace.Children.Add(new Avalonia.Controls.Shapes.Rectangle
        {
            Stroke = Ui.Translucent(_ink.Accent, 0.22),
            StrokeThickness = TraceStroke,
            RadiusX = TraceRadius,
            RadiusY = TraceRadius,
        });
        var length = TraceLength;
        var run = new Avalonia.Controls.Shapes.Rectangle
        {
            Stroke = _ink.Accent,
            StrokeThickness = TraceStroke,
            StrokeLineCap = PenLineCap.Round,
            RadiusX = TraceRadius,
            RadiusY = TraceRadius,
            StrokeDashArray = [length * 0.22, length * 0.78],
            // El borde empieza arriba a la izquierda y baja: así el tramo arranca en la esquina de arriba a la derecha, como
            // el arco de antes, y quieto no parece una franja al costado.
            StrokeDashOffset = length * TraceStart,
        };
        trace.Children.Add(run);
        if (Animate)
            run.AttachedToVisualTree += (_, _) =>
            {
                var stop = new CancellationTokenSource();
                run.DetachedFromVisualTree += (_, _) => stop.Cancel();
                _ = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(1400),
                    IterationCount = IterationCount.Infinite,
                    Children =
                    {
                        // Subir el desfase lo lleva hacia atrás en el borde: gira como el reloj.
                        new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Avalonia.Controls.Shapes.Shape.StrokeDashOffsetProperty, length * TraceStart) } },
                        new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Avalonia.Controls.Shapes.Shape.StrokeDashOffsetProperty, length * (TraceStart + 1)) } },
                    },
                }.RunAsync(run, stop.Token);
            };
        return trace;
    }

    /// <summary>Lo que dice la tarjeta del estado, y en qué color.</summary>
    (string Text, IBrush? Color) MoodText(Tab tab, TabMood mood) => mood switch
    {
        TabMood.Needs => (L.T("espera su respuesta"), _ink.Warn),
        TabMood.Working => (tab.Shell is null ? L.T("trabajando") : L.T("corriendo un comando"), _ink.Accent),
        TabMood.Failed => (L.T("el último turno falló"), _ink.Danger),
        TabMood.Unseen => (L.T("terminó y no la ha visto"), _ink.Accent),
        TabMood.Background => (L.T("con tareas en segundo plano"), _ink.Accent),
        TabMood.Closed => (L.T("cerrada"), null),
        _ => (L.T("abierta"), null),
    };

    /// <summary>La tarjeta al pasar el cursor: el título, el proyecto y la rama, cómo corre y su estado en su color.</summary>
    Control TabCard(Tab tab, TabMood mood)
    {
        var card = new StackPanel { Spacing = 3, MaxWidth = 320 };
        card.Children.Add(new TextBlock { Text = Title(tab), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        card.Children.Add(new TextBlock { Text = tab.Project + (tab.Branch is { } branch ? " · " + branch : ""), Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis });
        var (state, color) = MoodText(tab, mood);
        var line = new TextBlock { TextWrapping = TextWrapping.Wrap };
        line.Inlines!.Add(new Avalonia.Controls.Documents.Run(Describe(tab) + " · "));
        var run = new Avalonia.Controls.Documents.Run(state) { FontWeight = FontWeight.SemiBold };
        if (color is not null) run.Foreground = color;
        line.Inlines.Add(run);
        line.Opacity = color is null ? 0.75 : 1;
        card.Children.Add(line);
        return card;
    }
}
