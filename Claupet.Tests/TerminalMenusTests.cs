using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using TextBox = Avalonia.Controls.TextBox;
using Control = Avalonia.Controls.Control;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;
using Border = Avalonia.Controls.Border;
using Panel = Avalonia.Controls.Panel;
using Point = Avalonia.Point;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Los menús de la caja de la Terminal: los modelos agrupados por familia (o por proveedor) y el de la pestaña nueva en
/// tantas columnas como quepan en la ventana.
/// </summary>
[Collection("Especialistas")]
public sealed class TerminalMenusTests
{
    /// <summary>Los nombres que daría Claude Code (fijos aquí, para no depender de lo que se aprendió en otra prueba).</summary>
    static readonly Dictionary<string, string> Labels = new()
    {
        ["haiku"] = "Haiku 5.5",
        ["sonnet"] = "Sonnet 5.5",
        ["opus"] = "Opus 5.5",
        ["fable"] = "Fable 5.1",
        ["claude-fable-5-2"] = "Fable 5.2",
        ["claude-opus-4-6"] = "Opus 4.6",
        ["opusplan"] = "Opus 5.5 + Sonnet 5.5 (plan)",
    };

    static string Label(string id) => Labels.TryGetValue(id, out var label) ? label : id;

    [Fact]
    public void LosModelosDeClaudeSeAgrupanPorFamiliaDelMasNuevoAlMasViejo()
    {
        var groups = TerminalPane.ModelFamilies(["", "haiku", "sonnet", "claude-opus-4-6", "opus", "fable", "claude-fable-5-2", "opusplan", "o3"], Label);

        Assert.Equal(
            [TerminalPane.ModelGroupKind.Default, TerminalPane.ModelGroupKind.Family, TerminalPane.ModelGroupKind.Family, TerminalPane.ModelGroupKind.Family,
             TerminalPane.ModelGroupKind.Family, TerminalPane.ModelGroupKind.Combined, TerminalPane.ModelGroupKind.Other],
            groups.Select(g => g.Kind));
        Assert.Equal([null, "Haiku", "Sonnet", "Opus", "Fable", null, null], groups.Select(g => g.Name));
        Assert.Equal([""], groups[0].Models);
        // La 5.5 antes que la 4.6 aunque llegó después; la 5.2 (sin alias todavía) antes que «fable» (la 5.1).
        Assert.Equal(["opus", "claude-opus-4-6"], groups[3].Models);
        Assert.Equal(["claude-fable-5-2", "fable"], groups[4].Models);
        Assert.Equal(["opusplan"], groups[5].Models);
        Assert.Equal(["o3"], groups[6].Models);
    }

    [Fact]
    public void LasFamiliasVanPorSuVersionMasNuevaLaMasRecienteArriba()
    {
        var labels = new Dictionary<string, string>
        {
            ["a"] = "Sonnet 4.6", ["b"] = "Haiku 4.5", ["c"] = "Opus 4.6", ["d"] = "Fable 5.2", ["e"] = "Opus 5.5",
            ["plan"] = "Opus 5.5 + Sonnet 4.6 (plan)",
        };
        var groups = TerminalPane.ModelFamilies(["a", "b", "plan", "c", "", "d", "e", "o3"], id => labels.TryGetValue(id, out var l) ? l : id);
        // «por defecto» primero; Opus por su 5.5, aunque llegó después; «Combinados» y «Otros», al final.
        Assert.Equal([null, "Opus", "Fable", "Sonnet", "Haiku", null, null], groups.Select(g => g.Name));
        Assert.Equal(TerminalPane.ModelGroupKind.Default, groups[0].Kind);
        Assert.Equal(["e", "c"], groups[1].Models);
        Assert.Equal([TerminalPane.ModelGroupKind.Combined, TerminalPane.ModelGroupKind.Other], groups.Skip(5).Select(g => g.Kind));
    }

    [Fact]
    public void LaFamiliaSaleDelNombreYSiNoSePuedeVaAOtros()
    {
        Assert.Equal(("Opus", new Version(5, 5)), TerminalPane.FamilyOf("Opus 5.5"));
        Assert.Equal(("gpt", new Version(5, 5)), TerminalPane.FamilyOf("gpt-5.5-codex"));
        Assert.Equal(("Sonnet", new Version(4, 0)), TerminalPane.FamilyOf("Sonnet 4"));
        Assert.Null(TerminalPane.FamilyOf("o3"));
        Assert.Null(TerminalPane.FamilyOf("Default (recommended)"));

        // Codex: sus modelos con nombre de familia juntos; el que no la dice, en «Otros».
        var codex = TerminalPane.ModelFamilies(["gpt-5.5", "o3", "gpt-5.5-codex", "gpt-5.6"], id => id);
        Assert.Equal([TerminalPane.ModelGroupKind.Family, TerminalPane.ModelGroupKind.Other], codex.Select(g => g.Kind));
        Assert.Equal(["gpt-5.6", "gpt-5.5", "gpt-5.5-codex"], codex[0].Models);
    }

    [Fact]
    public void LosDeOtrosAgentesSiguenPorProveedorYLosBotonesNoRepitenElGrupo()
    {
        var groups = TerminalPane.ModelFamilies(["", "opencode/gpt-5.5", "anthropic/claude-opus-5-5", "opencode/claude-fable-5-2"], Label);
        Assert.Equal([TerminalPane.ModelGroupKind.Default, TerminalPane.ModelGroupKind.Provider, TerminalPane.ModelGroupKind.Provider], groups.Select(g => g.Kind));
        Assert.Equal([null, "opencode", "anthropic"], groups.Select(g => g.Name));
        Assert.Equal(["opencode/gpt-5.5", "opencode/claude-fable-5-2"], groups[1].Models);

        Assert.Equal("gpt-5.5", TerminalPane.ModelChipText(groups[1], "opencode/gpt-5.5", Label));
        var claude = TerminalPane.ModelFamilies(["opus", "opusplan"], Label);
        Assert.Equal("5.5", TerminalPane.ModelChipText(claude[0], "opus", Label));
        Assert.Equal("Opus 5.5 + Sonnet 5.5 (plan)", TerminalPane.ModelChipText(claude[1], "opusplan", Label));
        Assert.Equal(L.T("por defecto"), TerminalPane.ModelChipText(groups[0], "", Label));
    }

    [Theory]
    [InlineData(1400, 3, 3)]
    [InlineData(1000, 3, 2)]
    [InlineData(700, 3, 1)]
    [InlineData(1400, 2, 2)] // sin especialistas no hay tercera columna
    [InlineData(300, 3, 1)]
    public void ElMenuDePestanaNuevaLlevaLasColumnasQueCaben(double width, int sections, int expected) =>
        Assert.Equal(expected, TerminalPane.NewTabColumns(width, sections));

    [Fact]
    public void ConUnaColumnaElMenuMideLoDeSiempre() => Assert.Equal(318, TerminalPane.NewTabWidth(1));

    /// <summary>
    /// Abre el menú de pestaña nueva en una ventana de ese ancho, con dos especialistas, Claude Code elegido y el modo
    /// pedido (más opciones o compacto), sin animaciones salvo que se pidan; scene corre con el menú abierto.
    /// </summary>
    static void WithMenu(double width, bool more, Action<TerminalPane, Window> scene, bool animate = false, string? kind = null)
    {
        using var dir = new TempDir();
        var before = (Specialists.Folder, Specialists.FromExtensions, TerminalPane.Animate);
        Specialists.Folder = dir["especialistas"];
        Specialists.FromExtensions = () => [];
        try
        {
            Specialists.Save(new Specialist { Id = "aaaaaaaa1111", Name = "Revisor", Role = "Revisa" });
            Specialists.Save(new Specialist { Id = "bbbbbbbb2222", Name = "Probador", Role = "Prueba" });
            TerminalRecents.Remember(new AgentOptions(dir.Path), kind ?? "agente:" + AgentKinds.Claude);
            TerminalRecents.RememberMoreOptions(more);
            var pane = new TerminalPane();
            pane.SetInk(Ink.For(true));
            // Después de armar la Terminal: al aplicar su aspecto toma lo de Ajustes.
            TerminalPane.Animate = animate;
            var window = new Window { Width = width, Height = 800, Content = new Panel { Children = { pane } } };
            window.Show();
            Headless.Frame(window);
            try
            {
                Click(window, Find(window, L.T("Nueva pestaña"))!);
                scene(pane, window);
            }
            finally
            {
                pane.CloseAll();
                window.Close();
            }
        }
        finally
        {
            (Specialists.Folder, Specialists.FromExtensions, TerminalPane.Animate) = before;
            TerminalRecents.RememberMoreOptions(false);
        }
    }

    static Card CardOf(Window window) => Find(window, L.T("Proyecto"))!.GetVisualAncestors().OfType<Card>().Last();

    [Theory]
    [InlineData(1400, 3)]
    [InlineData(1000, 2)]
    [InlineData(700, 1)]
    public void ConMasOpcionesElMenuSeAcomodaAlAnchoDeLaVentana(double width, int columns) => Headless.Run(() => WithMenu(width, true, (pane, window) =>
    {
        Assert.Equal(columns, pane.NewTabColumnsShown);
        var card = CardOf(window);
        Assert.Equal(TerminalPane.NewTabWidth(columns), card.Bounds.Width, 1);
        Assert.True(In(card, window).Right <= width, $"Con {width} de ancho, el menú termina en {In(card, window).Right}");

        var project = In(Find(window, L.T("Proyecto"))!, window);
        var people = In(Find(window, L.T("Especialistas"))!, window);
        var model = In(Find(window, L.T("Modelo y esfuerzo"))!, window);
        switch (columns)
        {
            case 3:
                // Cada sección en su columna, arriba.
                Assert.True(people.X > project.X + 200 && model.X > people.X + 200);
                Assert.Equal(project.Y, people.Y, 1);
                break;
            case 2:
                // La tercera, debajo de la segunda.
                Assert.True(people.X > project.X + 200);
                Assert.Equal(people.X, model.X, 1);
                Assert.True(model.Y > people.Y);
                break;
            default:
                // Una sola columna, como antes.
                Assert.Equal(project.X, people.X, 1);
                Assert.True(model.Y > people.Y && people.Y > project.Y);
                break;
        }
        // Cada columna se desplaza por su cuenta; desplegado no hay resumen, sino todo.
        Assert.Equal(columns, card.GetVisualDescendants().OfType<ScrollViewer>().Count(s => s.IsEffectivelyVisible && !s.GetVisualAncestors().OfType<TextBox>().Any()));
        Assert.Null(Summary(window));
        Assert.NotNull(Find(window, L.T("Menos opciones")));
    }));

    [Theory]
    [InlineData(1400)]
    [InlineData(700)]
    public void CompactoMuestraElProyectoLosAgentesYUnResumen(double width) => Headless.Run(() => WithMenu(width, false, (_, window) =>
    {
        Assert.Equal(TerminalPane.NewTabWidth(1), CardOf(window).Bounds.Width, 1);
        Assert.NotNull(Find(window, L.T("Proyecto")));
        Assert.NotNull(Find(window, L.T("Abrir con")));
        Assert.NotNull(Find(window, "Claude Code"));
        Assert.NotNull(Find(window, L.T("Abrir")));
        Assert.NotNull(Find(window, L.T("Más opciones")));
        // Lo de más opciones queda recogido: los especialistas, el selector completo y el worktree.
        Assert.Null(Find(window, L.T("Especialistas")));
        Assert.Null(Find(window, L.T("Modelo y esfuerzo")));
        Assert.Null(Find(window, L.T("Worktree propio")));
        // La cuenta, el modelo y el esfuerzo, en una línea.
        Assert.NotNull(Summary(window));
        // Las terminales, siempre detrás de «Más» (sin importar cuántas opciones haya en «Abrir con»).
        if (Shells.Available() is [var shell, ..])
        {
            Assert.NotNull(Find(window, L.T("Más")));
            Assert.Null(Find(window, shell.Label));
        }
    }));

    [Fact]
    public void ConUnaTerminalElegidaLasTerminalesSeVenEnCompacto()
    {
        if (Shells.Available() is not [var shell, ..]) return; // sin terminales en el equipo no hay nada que mostrar
        Headless.Run(() => WithMenu(700, false, (_, window) =>
        {
            Assert.NotNull(Find(window, shell.Label));
            Assert.Null(Find(window, L.T("Más")));
        }, kind: shell.Id));
    }

    [Fact]
    public void MasOpcionesDespliegaLasSeccionesYSeRecuerda() => Headless.Run(() => WithMenu(1400, false, (_, window) =>
    {
        Click(window, Button(window, L.T("Más opciones")));
        Assert.True(TerminalRecents.Load().MoreOptions);
        Assert.NotNull(Find(window, L.T("Especialistas")));
        Assert.NotNull(Find(window, L.T("Modelo y esfuerzo")));
        Assert.Null(Summary(window));
        Assert.Equal(TerminalPane.NewTabWidth(3), CardOf(window).Bounds.Width, 1);

        // Se cierra y se vuelve a abrir: sigue desplegado.
        Click(window, Find(window, L.T("Nueva pestaña"))!);
        Click(window, Find(window, L.T("Nueva pestaña"))!);
        Assert.NotNull(Find(window, L.T("Especialistas")));

        // Y con «Menos opciones» vuelve a compacto, también la próxima vez.
        Click(window, Button(window, L.T("Menos opciones")));
        Assert.False(TerminalRecents.Load().MoreOptions);
        Assert.Null(Find(window, L.T("Especialistas")));
        Assert.NotNull(Summary(window));
        Assert.Equal(TerminalPane.NewTabWidth(1), CardOf(window).Bounds.Width, 1);
    }));

    [Fact]
    public void ElResumenDespliegaSuSeccionPorSuCuenta() => Headless.Run(() => WithMenu(1400, false, (_, window) =>
    {
        Click(window, Summary(window)!);
        // Debajo del resumen, en la misma columna angosta: la cuenta, todos los modelos y el esfuerzo.
        var model = Find(window, L.T("Modelo y esfuerzo"));
        Assert.NotNull(model);
        Assert.Equal(TerminalPane.NewTabWidth(1), CardOf(window).Bounds.Width, 1);
        Assert.True(In(model!, window).Y > In(Summary(window)!, window).Y);
        // Sin pasar a más opciones.
        Assert.False(TerminalRecents.Load().MoreOptions);
        Assert.Null(Find(window, L.T("Especialistas")));
        Click(window, Summary(window)!);
        Assert.Null(Find(window, L.T("Modelo y esfuerzo")));
    }));

    [Fact]
    public void ConElTecladoTabLlegaAMasOpcionesYEspacioLoDespliega() => Headless.Run(() => WithMenu(700, false, (_, window) =>
    {
        var button = Button(window, L.T("Más opciones"));
        Assert.True(button.Focusable && KeyboardNavigation.GetIsTabStop(button));
        button.Focus();
        button.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
        Dispatcher.UIThread.RunJobs();
        Headless.Frame(window);
        Assert.NotNull(Find(window, L.T("Especialistas")));
        Button(window, L.T("Menos opciones")).RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Dispatcher.UIThread.RunJobs();
        Headless.Frame(window);
        Assert.Null(Find(window, L.T("Especialistas")));
        // Intro en «Menos opciones» no abrió ninguna pestaña: el menú sigue abierto.
        Assert.NotNull(Find(window, L.T("Más opciones")));
    }));

    [Fact]
    public void SinAnimacionesCambiaDeGolpe() => Headless.Run(() => WithMenu(700, false, (_, window) =>
    {
        Click(window, Button(window, L.T("Más opciones")));
        var people = Fold(window, L.T("Especialistas"));
        Assert.Null(people.Transitions);
        Assert.True(double.IsNaN(people.Height));
        Assert.Equal(1, people.Opacity);
        Assert.True(people.Bounds.Height > 40);
    }));

    [Fact]
    public void ConAnimacionesCreceConTransicionYQuedaASuMedida() => Headless.Run(() => WithMenu(700, false, (_, window) =>
    {
        // Con el teclado, sin dibujar un cuadro (dibujarlo sin pantalla adelanta el reloj de las animaciones hasta el final).
        Button(window, L.T("Más opciones")).RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
        var people = Fold(window, L.T("Especialistas"));
        // Recién tocado: crece con su transición, y ya se ve.
        Assert.NotNull(people.Transitions);
        Assert.True(people.IsVisible);
        // A mitad de camino tiene un alto entre cero y el final; al terminar queda a su medida, sin alto fijo ni transiciones.
        var heights = new List<double>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (people.Transitions is not null && watch.ElapsedMilliseconds < 3000)
        {
            Thread.Sleep(20);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
            if (people.Transitions is not null) heights.Add(people.Height);
        }
        Assert.Null(people.Transitions);
        Assert.True(double.IsNaN(people.Height));
        Headless.Frame(window);
        var final = people.Bounds.Height;
        Assert.True(final > 40, $"Tiene que quedar con su alto, no con {final}");
        Assert.Contains(heights, h => h > 1 && h < final - 1);
        Assert.Equal(1, people.Opacity);
    }, animate: true));

    /// <summary>
    /// El borde de la tarjeta pegado al ancla (el de arriba si se abrió debajo, el de abajo si se abrió encima) y que no
    /// tape el ancla.
    /// </summary>
    static double PinnedEdge(TerminalPane pane, Window window, Control anchor)
    {
        Headless.Frame(window);
        var card = In(CardOf(window), window);
        var at = In(anchor, window);
        if (pane.NewTabBelow) Assert.True(card.Top >= at.Bottom - 0.5, $"La tarjeta ({card}) tapa el ancla ({at})");
        else Assert.True(card.Bottom <= at.Top + 0.5, $"La tarjeta ({card}) tapa el ancla ({at})");
        Assert.True(card.Top >= -0.5 && card.Bottom <= window.Bounds.Height + 0.5, $"La tarjeta ({card}) se sale de la ventana");
        return pane.NewTabBelow ? card.Top : card.Bottom;
    }

    [Theory]
    [InlineData(1400)]
    [InlineData(1000)]
    [InlineData(700)]
    public void ElMenuNoSaltaDeLadoAlCambiarDeAlto(double width) => Headless.Run(() => WithMenu(width, false, (pane, window) =>
    {
        // Abierto desde el botón del centro de la pantalla vacía: antes Avalonia lo volvía a ubicar en cada cambio.
        var anchor = Find(window, L.T("Nueva pestaña"))!.GetVisualAncestors().OfType<Border>().First();
        var edge = PinnedEdge(pane, window, anchor);

        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None); // otro agente: sin resumen
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(edge, PinnedEdge(pane, window, anchor), 1);
        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(edge, PinnedEdge(pane, window, anchor), 1);

        Click(window, Summary(window)!); // el resumen abierto
        Assert.Equal(edge, PinnedEdge(pane, window, anchor), 1);
        Click(window, Summary(window)!);

        Click(window, Button(window, L.T("Más opciones"))); // desplegado
        Assert.Equal(edge, PinnedEdge(pane, window, anchor), 1);
        Click(window, Button(window, L.T("Menos opciones")));
        Assert.Equal(edge, PinnedEdge(pane, window, anchor), 1);
    }));

    [Fact]
    public void AbiertoDesdeAbajoVaEncimaYNoSeMueve() => Headless.Run(() => WithMenu(1000, false, (pane, window) =>
    {
        // Como «Nueva pestaña aquí» de Proyectos con el proyecto abajo en la ventana: el ancla, cerca del borde de abajo.
        Click(window, Find(window, L.T("Nueva pestaña"))!); // cierra el que abrió WithMenu
        var anchor = new Border { Width = 120, Height = 28, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom, Margin = new Thickness(40, 0, 0, 24) };
        ((Panel)window.Content!).Children.Add(anchor);
        Headless.Frame(window);
        typeof(TerminalPane).GetMethod("ShowNew", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(string), typeof(Control)])!
            .Invoke(pane, [null, anchor]);
        Dispatcher.UIThread.RunJobs();
        Assert.False(pane.NewTabBelow);
        var edge = PinnedEdge(pane, window, anchor);
        Click(window, Summary(window)!);
        Assert.Equal(edge, PinnedEdge(pane, window, anchor), 1);
        Click(window, Button(window, L.T("Más opciones")));
        Assert.Equal(edge, PinnedEdge(pane, window, anchor), 1);
    }));

    [Theory]
    [InlineData(40, 800, 28, 300, true)]    // lugar de sobra debajo
    [InlineData(400, 800, 28, 300, true)]   // cabe debajo: debajo, aunque arriba haya más
    [InlineData(300, 800, 28, 700, true)]   // no cabe en ningún lado: el que tiene más lugar
    [InlineData(600, 800, 28, 300, false)]  // abajo no cabe y arriba sí
    public void ElLadoSeEligeConLoMasAltoQuePuedeLlegarASer(double top, double window, double height, double need, bool below)
    {
        var (down, max) = TerminalPane.NewTabPlacement(top, height, window, need);
        Assert.Equal(below, down);
        Assert.True(max <= window - 12);
    }

    [Fact]
    public void ConElFocoDelTecladoSePintaComoConElMouse() => Headless.Run(() => WithMenu(700, false, (_, window) =>
    {
        var ink = Ink.For(true);
        var more = Button(window, L.T("Más opciones"));
        Assert.Equal(Avalonia.Media.Colors.Transparent, ((Avalonia.Media.ISolidColorBrush)more.Background!).Color);
        more.Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(((Avalonia.Media.ISolidColorBrush)ink.Pill).Color, ((Avalonia.Media.ISolidColorBrush)more.Background!).Color);

        var summary = Summary(window)!;
        summary.Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(((Avalonia.Media.ISolidColorBrush)ink.Pill).Color, ((Avalonia.Media.ISolidColorBrush)summary.Background!).Color);
        // El que perdió el foco vuelve a como estaba.
        Assert.Equal(Avalonia.Media.Colors.Transparent, ((Avalonia.Media.ISolidColorBrush)more.Background!).Color);

        // Con el mouse (o al tocarlo) no queda marcado: solo el foco del teclado.
        more.Focus(NavigationMethod.Pointer);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Avalonia.Media.Colors.Transparent, ((Avalonia.Media.ISolidColorBrush)more.Background!).Color);
    }));

    [Fact]
    public void LoElegidoEnAbrirConLlevaElFondoSuaveDelAcento() => Headless.Run(() => WithMenu(700, false, (_, window) =>
    {
        var ink = Ink.For(true);
        var claude = Button(window, "Claude Code");
        var brush = (Avalonia.Media.ISolidColorBrush)claude.Background!;
        Assert.Equal(((Avalonia.Media.ISolidColorBrush)ink.Accent).Color, brush.Color);
        Assert.True(brush.Opacity is > 0 and < 0.5, $"El fondo suave, no {brush.Opacity}");
        Assert.NotEqual(((Avalonia.Media.ISolidColorBrush)ink.Pill).Color, brush.Color);
    }));

    /// <summary>La línea de resumen de la cuenta y el modelo, si se ve.</summary>
    static Border? Summary(Window window) => window.GetVisualDescendants().OfType<Border>()
        .FirstOrDefault(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b)?.StartsWith(L.T("Cuenta y modelo: {0}", ""), StringComparison.Ordinal) == true);

    static Border Button(Window window, string name) => window.GetVisualDescendants().OfType<Border>()
        .First(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);

    /// <summary>La parte que se despliega y lleva ese texto.</summary>
    static TerminalPane.Fold Fold(Window window, string text) => window.GetVisualDescendants().OfType<TerminalPane.Fold>()
        .Last(f => f.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text));

    static TextBlock? Find(Window window, string text) => window.GetVisualDescendants().OfType<TextBlock>()
        .FirstOrDefault(t => t.Text == text && t.IsEffectivelyVisible);

    static void Click(Window window, Control control)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Headless.Frame(window);
    }

    static Rect In(Visual visual, Visual root) => new(visual.TranslatePoint(default, root) ?? default, visual.Bounds.Size);
}
