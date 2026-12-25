using System.Reflection;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.LogicalTree;
using Window = Avalonia.Controls.Window;
using Control = Avalonia.Controls.Control;
using TextBlock = Avalonia.Controls.TextBlock;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;

namespace Claupet.Tests;

/// <summary>
/// La pestaña Avance como su maqueta: los estados de cada trabajo, qué etapas se ven y cuándo se recogen, el texto de la
/// derecha de la línea de detalle, los grupos de Otras sesiones, el pie cuando la lectura falla, y lo que pasa sin mirar
/// Avance: el punto en su ícono y el aviso cuando algo falla.
/// </summary>
public sealed class AvanceVistaTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.FromHours(-5));

    static TerminalPane.ProgressItem Job(string key, string state, double? percent = 50, string source = ProgressSources.Agent,
        TerminalPane.Tab? tab = null, string? detail = null, string? remaining = null, DateTimeOffset? updated = null,
        (string Text, string State)[]? stages = null, string? session = null, string? folder = null) =>
        new(key, "Trabajo " + key, detail, percent, remaining, state, source,
            [.. (stages ?? []).Select(s => new ProgressStage { Text = s.Text, State = s.State })], tab, updated ?? DateTimeOffset.Now, session, folder);

    static (string, string)[] Stages(int count, int running, string rest = "pending") =>
        [.. Enumerable.Range(0, count).Select(i => ("Etapa " + (i + 1), i < running ? "done" : i == running ? "running" : rest))];

    static TerminalPane.Tab NewTab(string folder, string ask)
    {
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(folder), a => a()), "cuenta-de-prueba");
        tab.Agent.Transcript.Ask(ask);
        return tab;
    }

    /// <summary>La Terminal en una ventana, con la pestaña elegida y el panel en Avance, sin la lectura del tablero (la prueba pinta).</summary>
    static (TerminalPane Pane, Window Window, TerminalPane.Tab Tab) Open(string folder, string tabPanel = "avance")
    {
        var pane = new TerminalPane();
        pane.ProjectSettings.PanelOpen = true;
        pane.ProjectSettings.PanelTab = tabPanel;
        pane.ProjectSettings.PanelWidth = 290;
        var window = new Window { Width = 1400, Height = 1600, Content = pane };
        window.Show();
        var tab = NewTab(folder, "Sesión de prueba");
        pane.Add(tab);
        pane.Select(tab);
        typeof(TerminalPane).GetMethod("StopSide", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(pane, null);
        Headless.Frame(window);
        return (pane, window, tab);
    }

    static List<string> Texts(Window window)
    {
        Headless.Frame(window);
        return [.. window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];
    }

    static void Press(Window window, string name)
    {
        var target = window.GetVisualDescendants().OfType<Control>().First(c => Avalonia.Automation.AutomationProperties.GetName(c) == name);
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
    }

    // ── Lo que se ve de cada trabajo ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("running", "running", false, "running")] // corre: tal cual
    [InlineData("done", "running", false, "done")] // terminó: la que quedó en curso se pinta hecha
    [InlineData("stopped", "running", false, "pending")] // se detuvo: pendiente
    [InlineData("failed", "running", false, "failed")] // falló: fallida
    [InlineData("failed", "running", true, "pending")] // falló y ya hay otra fallida: pendiente
    [InlineData("done", "pending", false, "pending")] // las demás no cambian
    public void UnaEtapaQueQuedoEnCursoSePintaSegunComoTerminoElTrabajo(string job, string stage, bool anyFailed, string expected) =>
        Assert.Equal(expected, TerminalPane.StageShown(job, stage, anyFailed));

    [Fact]
    public void HastaCincoEtapasSeVenTodasYConMasUnaVentanaDeTres()
    {
        string[] Of(int count, int at, string state = "running") =>
            [.. Enumerable.Range(0, count).Select(i => i < at ? "done" : i == at ? state : "pending")];

        Assert.Equal((0, 5, false), TerminalPane.VisibleStages("running", Of(5, 2), open: false));
        // La anterior, la actual y la siguiente.
        Assert.Equal((5, 3, true), TerminalPane.VisibleStages("running", Of(14, 6), open: false));
        // Al principio y al final, la ventana no se sale.
        Assert.Equal((0, 3, true), TerminalPane.VisibleStages("running", Of(9, 0), open: false));
        Assert.Equal((6, 3, true), TerminalPane.VisibleStages("running", Of(9, 8), open: false));
        // Fallido: la ventana va alrededor de la que falló.
        Assert.Equal((2, 3, true), TerminalPane.VisibleStages("failed", Of(8, 3, "failed"), open: false));
        // Desplegada: todas, con la fila para recogerlas.
        Assert.Equal((0, 14, true), TerminalPane.VisibleStages("running", Of(14, 6), open: true));
    }

    [Fact]
    public void LoTerminadoRecogeSusEtapasConCualquierNumero()
    {
        Assert.Equal((0, 0, true), TerminalPane.VisibleStages("done", ["done", "done"], open: false));
        Assert.Equal((0, 0, true), TerminalPane.VisibleStages("done", [.. Enumerable.Repeat("done", 9)], open: false));
        Assert.Equal((0, 9, true), TerminalPane.VisibleStages("done", [.. Enumerable.Repeat("done", 9)], open: true));
        Assert.Equal((0, 0, false), TerminalPane.VisibleStages("done", [], open: false));
    }

    [Fact]
    public void LaCifraDelChipVaSinDecimalesConEspacioDuroYElAgenteConSuAproximado()
    {
        Assert.Equal("≈ 40\u00A0%", TerminalPane.PercentText(40.9, estimate: true));
        Assert.Equal("62\u00A0%", TerminalPane.PercentText(62.99, estimate: false));
    }

    [Fact]
    public void LaDerechaDeLaLineaDiceLoQueFaltaDesdeCuandoCallaOCuandoTermino()
    {
        var now = DateTimeOffset.Now;
        Assert.Equal((L.T("faltan {0}", "25 min"), false), TerminalPane.ProgressRight(Job("a", "running", remaining: "25 min", updated: now), now));
        // La línea de tqdm ya trae lo que falta: no se repite.
        Assert.Equal(("", false), TerminalPane.ProgressRight(Job("b", "running", source: ProgressSources.Command, detail: "40% [00:10<00:15]", remaining: "00:15", updated: now), now));
        // El agente que calla más de 2 min: «actualizado …» gana sobre «faltan …».
        var quiet = TerminalPane.ProgressRight(Job("c", "running", remaining: "25 min", updated: now.AddMinutes(-3)), now);
        Assert.Equal((L.T("actualizado {0}", Format.Ago(now.AddMinutes(-3))), true), quiet);
        // Un comando no «calla»: su lectura es de ahora.
        Assert.Equal(("", false), TerminalPane.ProgressRight(Job("d", "running", source: ProgressSources.Command, updated: now.AddMinutes(-3)), now));
        Assert.Equal((Format.Ago(now.AddMinutes(-4)), true), TerminalPane.ProgressRight(Job("e", "done", updated: now.AddMinutes(-4)), now));
    }

    [Fact]
    public void UnDetenidoSinDetalleDiceQueSuProcesoSeCerro()
    {
        Assert.Equal(L.T("El proceso se cerró antes de terminar."), TerminalPane.ProgressDetail(Job("a", "stopped", detail: null)));
        Assert.Equal("Sin red", TerminalPane.ProgressDetail(Job("b", "stopped", detail: "Sin red")));
        Assert.Equal("", TerminalPane.ProgressDetail(Job("c", "failed", detail: null)));
    }

    [Fact]
    public void LasOtrasSesionesVanAgrupadasPorPestanaYDespuesLasCerradasYLosScripts() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane();
        var current = NewTab(dir.Path, "Esta");
        var first = NewTab(dir.Path, "Primera");
        var second = NewTab(dir.Path, "Segunda");
        pane.Add(current);
        pane.Add(first);
        pane.Add(second);
        try
        {
            var items = new[]
            {
                Job("en-la-segunda", "running", tab: second),
                Job("cerrada", "stopped", session: "otra-clave"),
                Job("mia", "running", tab: current),
                Job("descarga", "running", source: ProgressSources.Download),
                Job("script", "running", source: ProgressSources.Script, folder: @"C:\proyectos\herramientas\"),
                Job("en-la-primera", "running", tab: first),
                Job("suelto", "running", source: ProgressSources.Script),
            };
            var (mine, claupet, others) = pane.ProgressGroups(current, items);
            Assert.Equal(["mia"], mine.Select(i => i.Key));
            Assert.Equal(["descarga"], claupet.Select(i => i.Key));
            Assert.Equal([TerminalPane.ProgressOwner.Session, TerminalPane.ProgressOwner.Session, TerminalPane.ProgressOwner.Closed, TerminalPane.ProgressOwner.Folder, TerminalPane.ProgressOwner.Outside],
                others.Select(g => g.Owner));
            Assert.Same(first, others[0].Tab); // en el orden de las pestañas
            Assert.Same(second, others[1].Tab);
            Assert.Equal("herramientas", others[3].Folder);
        }
        finally { pane.CloseAll(); }
    });

    // ── La vista ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void LaVistaPintaCadaEstadoComoLaMaqueta() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window, tab) = Open(dir.Path);
        try
        {
            string[] nine = ["Lectura del código", "Propuesta", "Maqueta", "Cambio", "Revisión", "Corrección", "Segunda revisión", "Ajustes", "Integración"];
            pane.PaintProgress(tab,
            [
                Job("voces", "running", 40, tab: tab, detail: "Escena 2 de 3", remaining: "25 min", stages: Stages(5, 2)),
                Job("render", "failed", 70, tab: tab, detail: "Falta ffmpeg.", stages: [("Preparar", "done"), ("Renderizar", "running"), ("Subir", "pending")]),
                Job("indice", "stopped", 35, tab: tab),
                Job("revision", "done", 100, tab: tab, stages: [.. nine.Select(t => (t, "done"))]),
                Job("paquetes", "running", null, source: ProgressSources.Script, tab: tab),
            ]);
            var texts = Texts(window);
            Assert.Contains("Esta sesión", texts);
            Assert.Contains(L.T("{0} en curso", 2), texts);
            Assert.Contains("≈ 40\u00A0%", texts);
            Assert.Contains(L.T("faltan {0}", "25 min"), texts);
            Assert.Contains("Falló", texts);
            Assert.Contains("Falta ffmpeg.", texts);
            Assert.Contains("Detenido", texts);
            Assert.Contains(L.T("El proceso se cerró antes de terminar."), texts);
            Assert.Contains("Terminado", texts);
            // Lo terminado recoge sus etapas: solo la fila para verlas.
            Assert.DoesNotContain("Lectura del código", texts);
            Assert.Contains(L.T("Ver las {0} etapas", 9), texts);
            Assert.Contains(L.T("{0} de {1} hechas", 9, 9), texts);
            Assert.Equal(L.T("Se actualiza cada 2 segundos."), pane.ProgressFootText);

            // Se despliegan y se recogen; se recuerda mientras la Console siga abierta.
            Press(window, L.T("Ver las {0} etapas", 9));
            texts = Texts(window);
            Assert.Contains("Lectura del código", texts);
            Assert.Contains(L.T("Mostrar menos"), texts);
            pane.RepaintProgress();
            Assert.Contains("Lectura del código", Texts(window));
            Press(window, L.T("Mostrar menos"));
            Assert.DoesNotContain("Lectura del código", Texts(window));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    [Fact]
    public void ConMasDeCincoEtapasSeVeLaAnteriorLaActualYLaSiguiente() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window, tab) = Open(dir.Path);
        try
        {
            pane.PaintProgress(tab, [Job("pizarra", "running", 55, tab: tab, stages: Stages(14, 6))]);
            var texts = Texts(window);
            Assert.Equal(["Etapa 6", "Etapa 7", "Etapa 8"], texts.Where(t => t.StartsWith("Etapa ", StringComparison.Ordinal)));
            Assert.Contains(L.T("Ver las {0} etapas", 14), texts);
            Assert.Contains(L.T("{0} de {1} hechas", 6, 14), texts);
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    [Fact]
    public void LoQueTerminaBienSeVeLlenoUnMomentoYDespuesSeRecoge() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window, tab) = Open(dir.Path);
        var now = Now;
        pane.Clock = () => now;
        var animate = TerminalPane.Animate;
        TerminalPane.Animate = true;
        try
        {
            pane.PaintProgress(tab, [Job("voces", "running", 80, tab: tab, stages: Stages(4, 3))]);
            pane.PaintProgress(tab, [Job("voces", "done", 100, tab: tab, stages: Stages(4, 3))]);
            // Primero lleno, con todas las etapas hechas y sin «Terminado».
            Assert.True(pane.ProgressSettling("voces"));
            var texts = Texts(window);
            Assert.DoesNotContain("Terminado", texts);
            Assert.Contains("Etapa 4", texts);
            // A los 2,1 s pasa a «Terminado» y las etapas se recogen.
            now += TerminalPane.ProgressSettle;
            pane.RepaintProgress();
            Assert.False(pane.ProgressSettling("voces"));
            texts = Texts(window);
            Assert.Contains("Terminado", texts);
            Assert.Contains(L.T("Ver las {0} etapas", 4), texts);
            Assert.DoesNotContain("Etapa 4", texts);

            // Sin animaciones, todo a la vez.
            TerminalPane.Animate = false;
            pane.PaintProgress(tab, [Job("otra", "running", 30, tab: tab)]);
            pane.PaintProgress(tab, [Job("otra", "done", 100, tab: tab)]);
            Assert.False(pane.ProgressSettling("otra"));
            Assert.Contains("Terminado", Texts(window));
        }
        finally
        {
            TerminalPane.Animate = animate;
            pane.CloseAll();
            window.Close();
        }
    });

    /// <summary>La barra de un trabajo y su chip, en la ventana.</summary>
    static (Border Fill, TextBlock? Word, Avalonia.Controls.Shapes.Path Icon) BarAndChip(Window window, string word)
    {
        Headless.Frame(window);
        var track = window.GetVisualDescendants().OfType<Border>().Single(b => b.Height == 3 && b.Child is Border);
        var chip = window.GetVisualDescendants().OfType<Border>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == word);
        return ((Border)track.Child!, chip.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(t => t.Text == word),
            chip.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single());
    }

    static bool Fades(Avalonia.Animation.Animatable target, Avalonia.AvaloniaProperty property) =>
        target.Transitions?.Any(t => t is Avalonia.Animation.BrushTransition b && b.Property == property) == true;

    [Fact]
    public void AlFallarLaBarraYElChipLleganASuColorEn180Ms() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window, tab) = Open(dir.Path);
        var animate = TerminalPane.Animate;
        TerminalPane.Animate = true;
        try
        {
            pane.PaintProgress(tab, [Job("render", "running", 70, tab: tab)]);
            Headless.Frame(window);
            pane.PaintProgress(tab, [Job("render", "failed", 70, tab: tab, detail: "Falta ffmpeg.")]);
            Headless.Frame(window);
            // Después del primer acomodo, la barra conserva la transición del color; el ícono y la palabra del chip también la llevan.
            var (fill, word, icon) = BarAndChip(window, "Falló");
            Assert.True(Fades(fill, Border.BackgroundProperty));
            Assert.True(Fades(word!, TextBlock.ForegroundProperty));
            Assert.True(Fades(icon, Avalonia.Controls.Shapes.Shape.StrokeProperty));
            Assert.False(fill.Transitions!.Any(t => t is Avalonia.Animation.TransitionBase b && b.Property == Avalonia.Layout.Layoutable.WidthProperty)); // el ancho no cambió: sin transición

            // Sin animaciones, todo cambia de golpe.
            TerminalPane.Animate = false;
            pane.PaintProgress(tab, [Job("otro", "running", 30, tab: tab)]);
            pane.PaintProgress(tab, [Job("otro", "stopped", 30, tab: tab)]);
            (fill, word, icon) = BarAndChip(window, "Detenido");
            Assert.False(Fades(fill, Border.BackgroundProperty));
            Assert.False(Fades(word!, TextBlock.ForegroundProperty));
            Assert.False(Fades(icon, Avalonia.Controls.Shapes.Shape.StrokeProperty));
        }
        finally
        {
            TerminalPane.Animate = animate;
            pane.CloseAll();
            window.Close();
        }
    });

    [Fact]
    public void VacioYLecturaFallida() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window, tab) = Open(dir.Path);
        try
        {
            pane.PaintProgress(tab, []);
            var texts = Texts(window);
            Assert.Contains(L.T("Nada en curso"), texts);
            Assert.Contains(L.T("Para un trabajo largo, pídale al agente que informe su avance."), texts);
            Assert.Null(pane.ProgressFootText);

            pane.PaintProgress(tab, [Job("voces", "running", 40, tab: tab)]);
            // Dos lecturas fallidas no avisan; la tercera sí, y la lista se queda con lo último.
            pane.ProgressReadFailed(tab);
            pane.ProgressReadFailed(tab);
            Assert.Equal(L.T("Se actualiza cada 2 segundos."), pane.ProgressFootText);
            pane.ProgressReadFailed(tab);
            Assert.Equal(L.T("No se pudo leer el avance. Se reintenta cada 2 segundos."), pane.ProgressFootText);
            Assert.Contains("≈ 40\u00A0%", Texts(window));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    // ── Sin mirar Avance: el punto y el aviso ───────────────────────────────────────────────

    static ProgressEntry Entry(string id, string state, string session, string? detail = null) => new()
    {
        Id = id, Title = "Trabajo " + id, State = state, Source = ProgressSources.Agent, Session = session, Detail = detail,
        Started = DateTimeOffset.Now, Updated = DateTimeOffset.Now,
    };

    [Fact]
    public void LoQueTerminaOFallaSinMirarAvancePoneElPuntoYSoloLaFallaAvisa() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane();
        var tab = NewTab(dir.Path, "Video del catálogo");
        pane.Add(tab);
        var key = tab.Agent.Driver.CanvasKey;
        var failures = new List<TerminalPane.ProgressFailure>();
        pane.ProgressFailed += failures.Add;
        try
        {
            // Lo que ya estaba terminado al empezar a mirar no cuenta.
            pane.NoteProgress([Entry("viejo", "done", key), Entry("voces", "running", key), Entry("render", "running", key)]);
            Assert.Equal((0, 0), pane.ProgressDot(tab));

            pane.NoteProgress([Entry("viejo", "done", key), Entry("voces", "done", key), Entry("render", "running", key)]);
            Assert.Equal((1, 0), pane.ProgressDot(tab));
            Assert.Empty(failures); // terminar bien no avisa
            Assert.Equal(L.T("Avance: 1 trabajo terminó"), TerminalPane.ProgressDotTip(pane.ProgressDot(tab)));

            pane.NoteProgress([Entry("viejo", "done", key), Entry("voces", "done", key), Entry("render", "failed", key, "Falta ffmpeg.")]);
            Assert.Equal((1, 1), pane.ProgressDot(tab));
            var failure = Assert.Single(failures);
            Assert.Equal(("render", "Trabajo render", "Falta ffmpeg.", "Video del catálogo"), (failure.Key, failure.Title, failure.Detail, failure.Session));
            // Rojo gana: el texto dice lo que falló.
            Assert.Equal(L.T("Avance: 1 trabajo falló"), TerminalPane.ProgressDotTip(pane.ProgressDot(tab)));
            Assert.Equal(L.T("Avance: {0} trabajos fallaron", 2), TerminalPane.ProgressDotTip((0, 2)));
            Assert.Equal(L.T("Avance: {0} trabajos terminaron", 3), TerminalPane.ProgressDotTip((3, 0)));

            // La misma lectura otra vez no vuelve a contar ni a avisar; si vuelve a fallar tras reintentar, sí.
            pane.NoteProgress([Entry("voces", "done", key), Entry("render", "failed", key)]);
            Assert.Single(failures);
            pane.NoteProgress([Entry("voces", "done", key), Entry("render", "running", key)]);
            pane.NoteProgress([Entry("voces", "done", key), Entry("render", "failed", key)]);
            Assert.Equal(2, failures.Count);
            Assert.Equal((1, 2), pane.ProgressDot(tab));
        }
        finally { pane.CloseAll(); }
    });

    [Fact]
    public void SiLaSesionEstaMirandoAvanceNoHayPuntoNiAvisoYVerEnAvanceLoBorra() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window, tab) = Open(dir.Path);
        var other = NewTab(dir.Path, "Otra sesión");
        pane.Add(other);
        var failures = new List<TerminalPane.ProgressFailure>();
        pane.ProgressFailed += failures.Add;
        try
        {
            pane.Select(tab);
            Headless.Frame(window);
            var mine = tab.Agent.Driver.CanvasKey;
            var theirs = other.Agent.Driver.CanvasKey;
            pane.NoteProgress([Entry("a", "running", mine), Entry("b", "running", theirs)]);
            pane.NoteProgress([Entry("a", "failed", mine), Entry("b", "failed", theirs, "Sin red")]);
            // La sesión que mira su Avance no lleva punto ni aviso; la otra, sí.
            Assert.True(pane.WatchingProgress(tab));
            Assert.Equal((0, 0), pane.ProgressDot(tab));
            Assert.Equal((0, 1), pane.ProgressDot(other));
            var failure = Assert.Single(failures);
            Assert.Equal("b", failure.Key);

            // «Ver en Avance»: elige la sesión, deja el panel en Avance y borra su punto.
            pane.ProjectSettings.PanelTab = "cambios";
            failure.Open();
            Headless.Frame(window);
            Assert.Equal("avance", pane.ProjectSettings.PanelTab);
            Assert.True(pane.WatchingProgress(other));
            Assert.Equal((0, 0), pane.ProgressDot(other));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    [Fact]
    public void LoQueNoEsDeNingunaSesionAvisaSiFallaPeroSinPuntoYLlevaAlAvanceDeLaSesionActiva() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window, tab) = Open(dir.Path, tabPanel: "cambios");
        var failures = new List<TerminalPane.ProgressFailure>();
        pane.ProgressFailed += failures.Add;
        ProgressEntry Loose(string id, string state, string source) => new()
        {
            Id = id, Title = "Trabajo " + id, State = state, Source = source, Detail = "Se cortó la conexión.",
            Started = DateTimeOffset.Now, Updated = DateTimeOffset.Now,
        };
        try
        {
            pane.NoteProgress([Loose("voz", "running", ProgressSources.Download), Loose("firmar", "running", ProgressSources.Script), Loose("modelo", "running", ProgressSources.Download)]);
            pane.NoteProgress([Loose("voz", "failed", ProgressSources.Download), Loose("firmar", "failed", ProgressSources.Script), Loose("modelo", "done", ProgressSources.Download)]);
            // Las dos fallas avisan, sin sesión; lo que terminó bien no avisa; ninguna pone punto.
            Assert.Equal([("voz", null), ("firmar", null)], failures.Select(f => (f.Key, f.Session)));
            Assert.Equal((0, 0), pane.ProgressDot(tab));

            // «Ver en Avance»: la pestaña Avance de la sesión activa.
            failures[0].Open();
            Headless.Frame(window);
            Assert.Equal("avance", pane.ProjectSettings.PanelTab);
            Assert.True(pane.WatchingProgress(tab));

            // Mirando Avance no se avisa.
            pane.NoteProgress([Loose("otra", "running", ProgressSources.Download)]);
            pane.NoteProgress([Loose("otra", "failed", ProgressSources.Download)]);
            Assert.Equal(2, failures.Count);
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }

        // Sin ninguna sesión abierta también avisa; «Ver en Avance» solo abre la Terminal (aquí no hay nada que elegir).
        var empty = new TerminalPane();
        TerminalPane.ProgressFailure? alone = null;
        empty.ProgressFailed += f => alone = f;
        empty.NoteProgress([Loose("voz", "running", ProgressSources.Download)]);
        empty.NoteProgress([Loose("voz", "failed", ProgressSources.Download)]);
        Assert.NotNull(alone);
        alone!.Open();

        // El aviso va sin la línea de la sesión.
        var notices = new CanvasNotices(Ink.For(false), _ => null, () => null, _ => { });
        notices.OfferProgress("voz", "Voz F2", "Se cortó la conexión.", null, () => { });
        var card = (Control)notices.Children.Single();
        Assert.Equal(L.T("Falló «{0}»", "Voz F2") + ". Se cortó la conexión.", Avalonia.Automation.AutomationProperties.GetName(card));
        Assert.DoesNotContain(card.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith(L.T("Sesión «{0}»", "").Split('«')[0], StringComparison.Ordinal) == true);
    });

    [Fact]
    public void LoDeUnaSesionQueSeCerroAvisaSiFallaConSuNombreYSinPunto() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window, tab) = Open(dir.Path, tabPanel: "cambios");
        var gone = NewTab(dir.Path, "Traducir el manual");
        pane.Add(gone);
        var failures = new List<TerminalPane.ProgressFailure>();
        pane.ProgressFailed += failures.Add;
        var key = gone.Agent.Driver.CanvasKey;
        try
        {
            pane.Select(tab);
            pane.NoteProgress([Entry("manual", "running", key), Entry("ajena", "running", "clave-de-otra-console")]);
            // Se cierra la sesión que lo informó; el trabajo falla después.
            pane.RequestClose(gone);
            pane.NoteProgress([Entry("manual", "failed", key, "Sin red"), Entry("ajena", "failed", "clave-de-otra-console")]);
            Assert.Equal([("manual", "Traducir el manual", true), ("ajena", null, true)], failures.Select(f => (f.Key, f.Session, f.Closed)));
            Assert.Equal((0, 0), pane.ProgressDot(tab)); // sin punto: no hay pestaña donde ponerlo

            // El aviso dice de qué sesión era; sin su nombre, «Sesión cerrada».
            var notices = new CanvasNotices(Ink.For(true), _ => null, () => null, _ => { });
            foreach (var f in failures) notices.OfferProgress(f.Key, f.Title, f.Detail, f.Session, f.Open, f.Closed);
            var names = notices.Children.OfType<Control>().Select(c => Avalonia.Automation.AutomationProperties.GetName(c)).ToList();
            Assert.Equal(L.T("Falló «{0}»", "Trabajo manual") + ". Sin red. " + L.T("Sesión «{0}»", "Traducir el manual"), names[0]);
            Assert.EndsWith(". " + L.T("Sesión cerrada"), names[1]);

            // «Ver en Avance»: la pestaña Avance de la sesión activa.
            failures[0].Open();
            Headless.Frame(window);
            Assert.True(pane.WatchingProgress(tab));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    [Fact]
    public void ElAvisoDeUnaFallaVaEnLaPilaDeLosAvisosDeCanvasYReemplazaAlDelMismoTrabajo() => Headless.Run(() =>
    {
        var notices = new CanvasNotices(Ink.For(true), _ => null, () => null, _ => { });
        var opened = 0;
        notices.OfferProgress("render", "Renderizar el video", "Falta ffmpeg.", "Video del catálogo", () => opened++);
        notices.OfferProgress("render", "Renderizar el video", "Otra vez", "Video del catálogo", () => opened++);
        var shown = Assert.Single(notices.Shown);
        Assert.Equal((L.T("Falló «{0}»", "Renderizar el video"), "Otra vez"), (shown.Title, shown.Detail));
        // Comparte el tope de 4 con los de canvas: se va el más viejo.
        for (var i = 0; i < 4; i++) notices.OfferProgress("job" + i, "Trabajo " + i, null, "Sesión", () => { });
        Assert.Equal(4, notices.Shown.Count);
        Assert.DoesNotContain(notices.Shown, n => n.Title == L.T("Falló «{0}»", "Renderizar el video"));
    });
}
