using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Border = Avalonia.Controls.Border;
using Brushes = Avalonia.Media.Brushes;
using Control = Avalonia.Controls.Control;
using Point = Avalonia.Point;
using TextBox = Avalonia.Controls.TextBox;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// La caja de escribir de la Terminal en dos niveles (con Avalonia.Headless): lo escrito arriba y la barra debajo, con el
/// esfuerzo en barras, el ícono de cada modo de permisos y la flecha de enviar siempre después del micrófono; y el
/// micrófono de la bandeja con la clave de la pestaña, que deja lo oído en su caja sin enviarlo.
/// </summary>
public sealed class CajaDosNivelesTests
{
    const string Account = "cuenta-de-prueba";

    [Fact]
    public void ElEsfuerzoSeVeEnBarrasSegunLosNivelesDelAgente()
    {
        Assert.Equal((3, 5), TerminalPane.EffortBars(["low", "medium", "high", "xhigh", "max"], "high")); // Claude Code
        Assert.Equal((4, 4), TerminalPane.EffortBars(["minimal", "low", "medium", "high"], "high"));     // Codex
        Assert.Equal((0, 5), TerminalPane.EffortBars(["low", "medium", "high", "xhigh", "max"], null));  // sin elegir: sin barras
        Assert.Equal((0, 4), TerminalPane.EffortBars(["minimal", "low", "medium", "high"], "max"));      // uno que no tiene
        Assert.Equal((0, 0), TerminalPane.EffortBars([], "high"));                                       // sin esfuerzo (Gemini)
    }

    [Fact]
    public void CadaModoDePermisosTieneSuIcono()
    {
        Assert.Equal(Icons.Ask, TerminalPane.ModeIcon("default"));
        Assert.Equal(Icons.Pen, TerminalPane.ModeIcon("acceptEdits"));
        Assert.Equal(Icons.Plan, TerminalPane.ModeIcon("plan"));
        Assert.Equal(Icons.Bolt, TerminalPane.ModeIcon("auto"));
        // Los parecidos de Gemini y Copilot.
        Assert.Equal(Icons.Pen, TerminalPane.ModeIcon("autoEdit"));
        Assert.Equal(Icons.Bolt, TerminalPane.ModeIcon("yolo"));
        Assert.Equal(Icons.Bolt, TerminalPane.ModeIcon("autopilot"));
        Assert.Equal(Icons.Ask, TerminalPane.ModeIcon("agent"));
        // Uno desconocido, o el de la sesión antes de saberlo.
        Assert.Equal(Icons.Shield, TerminalPane.ModeIcon("otro"));
        Assert.Equal(Icons.Shield, TerminalPane.ModeIcon(null));
    }

    [Fact]
    public void LaFlechaDeEnviarQuedaSiempreDespuesDelMicrofonoYSePintaConTexto() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(1400, 900);
        pane.Add(ClaudeTab(dir.Path));
        Headless.Frame(window);
        try
        {
            var (input, _) = TerminalPaneLayoutTests.Composer(pane);
            var send = (Border)Named(pane, L.T("Enviar"));
            var mic = Named(pane, L.T("Hablar"));

            // Vacía: a la vista, tenue (sin fondo), justo después del micrófono.
            Assert.True(send.IsVisible && send.Bounds.Width > 0);
            Assert.Same(Brushes.Transparent, send.Background);
            Assert.True(In(mic, pane).Right <= In(send, pane).X, "la flecha, después del micrófono");

            // Con algo escrito se pinta (del acento), sin moverse de su lugar.
            var before = In(send, pane);
            input.Text = "hola";
            Headless.Frame(window);
            Assert.NotSame(Brushes.Transparent, send.Background);
            Assert.Equal(before, In(send, pane));
        }
        finally { Close(pane, window); }
    });

    [Fact]
    public void AngostaQuedanLosIconosYElNombreDelModelo() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(520, 700);
        pane.Add(ClaudeTab(dir.Path));
        Headless.Frame(window);
        try
        {
            Assert.True(pane.ComposerNarrow);
            Assert.False(Label(pane, Account).IsVisible);
            // El nombre del modelo queda, salvo que sea tan angosta (el panel de la derecha abierto) que solo cabe su ícono.
            Assert.Equal(!pane.ComposerTiny, Label(pane, L.T("modelo por defecto")).IsVisible);

            window.Width = 380;
            Headless.Frame(window);
            Assert.True(pane.ComposerTiny);
            Assert.False(Label(pane, L.T("modelo por defecto")).IsVisible);

            // Al ensancharse, vuelven los nombres.
            window.Width = 1400;
            Headless.Frame(window);
            Assert.False(pane.ComposerNarrow);
            Assert.False(pane.ComposerTiny);
            Assert.True(Label(pane, Account).IsVisible);
            Assert.True(Label(pane, L.T("modelo por defecto")).IsVisible);
        }
        finally { Close(pane, window); }
    });

    [Fact]
    public void LaFlechaNuncaQuedaFueraDeLaTarjetaAunqueLosNombresSeanLargos() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(1400, 900);
        var longName = "cuenta-de-trabajo-con-un-nombre-bastante-largo";
        pane.Add(new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path, Effort: "high"), a => a()), longName));
        Headless.Frame(window);
        try
        {
            // Con la cuenta larga y el esfuerzo en palabra, la barra no cabe en anchos donde unos nombres cortos sí: sube
            // un escalón y la flecha (y el micrófono) quedan siempre dentro de la tarjeta.
            foreach (var width in new[] { 1400, 760, 650, 560, 450, 380 })
            {
                window.Width = width;
                Headless.Frame(window);
                var send = Named(pane, L.T("Enviar"));
                var card = send.GetVisualAncestors().OfType<Card>().First();
                Assert.True(In(send, pane).Right <= In(card, pane).Right + 0.5, $"la flecha, dentro de la tarjeta a {width}: flecha {In(send, pane)} tarjeta {In(card, pane)}");
                // Después del micrófono: a su derecha o, si ya no cabe ni así (una tarjeta de pocos píxeles), debajo.
                var mic = In(Named(pane, L.T("Hablar")), pane);
                Assert.True(mic.Right <= In(send, pane).X || In(send, pane).Y >= mic.Bottom, $"la flecha, después del micrófono a {width}");
            }
        }
        finally { Close(pane, window); }
    });

    [Fact]
    public void SiLaVistaSeRehaceMientrasSeDictaLoQueDecíaVuelve() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(1400, 900);
        var tab = ClaudeTab(dir.Path);
        pane.Add(tab);
        Headless.Frame(window);
        var key = "";
        pane.AskVoice = (_, k) =>
        {
            key = k;
            return true;
        };
        try
        {
            var (input, _) = TerminalPaneLayoutTests.Composer(pane);
            input.Text = "Oye,";
            Click(window, Named(pane, L.T("Hablar")));
            pane.Voice(Voice(key, ConsoleLink.VoiceListening));
            pane.Voice(Voice(key, ConsoleLink.VoicePartial, "revisa la prueba"));

            // Volver a armar la vista (como al abrir el panel de la derecha o cambiar el tema): la línea sigue diciendo lo mismo.
            pane.Select(tab);
            Headless.Frame(window);
            var runs = pane.GetVisualDescendants().OfType<TextBlock>().SelectMany(t => t.Inlines?.OfType<Run>() ?? []).Select(r => r.Text).ToList();
            Assert.Contains("revisa la prueba", runs);
            Assert.Contains("Oye, ", runs);
            Assert.NotNull(Named(pane, L.T("Terminar (Esc cancela)")));
        }
        finally { Close(pane, window); }
    });

    [Fact]
    public void LoQueSeDictaQuedaEnLaCajaDeEsaPestanaSinEnviarse() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var (pane, window) = Open(1400, 900);
        var first = ClaudeTab(dir.Path);
        pane.Add(first);
        Headless.Frame(window);
        var asked = new List<(string Type, string Key)>();
        pane.AskVoice = (type, key) =>
        {
            asked.Add((type, key));
            return true;
        };
        try
        {
            var (input, _) = TerminalPaneLayoutTests.Composer(pane);
            input.Text = "Oye,";
            Click(window, Named(pane, L.T("Hablar")));
            var (type, key) = Assert.Single(asked);
            Assert.Equal(ConsoleLink.ChatMic, type);
            Assert.True(ConsoleLink.IsTerminalVoice(key));

            // Escuchando: la caja queda en su lugar, invisible y sin dejar escribir; se ve lo que va entendiendo.
            pane.Voice(Voice(key, ConsoleLink.VoiceListening));
            Assert.Equal(0, input.Opacity);
            Assert.True(input.IsReadOnly);
            Assert.NotNull(Named(pane, L.T("Terminar (Esc cancela)")));
            pane.Voice(Voice(key, ConsoleLink.VoiceLevel, "0.4"));
            pane.Voice(Voice(key, ConsoleLink.VoicePartial, "revisa la prueba"));
            Assert.Contains(pane.GetVisualDescendants().OfType<TextBlock>(), t => t.Inlines?.OfType<Run>().Any(r => r.Text == "revisa la prueba") == true);

            // Intro no envía mientras dicta; Esc le pide a la bandeja cancelar.
            input.Focus();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains((ConsoleLink.ChatMicCancel, key), asked);
            Assert.Equal("Oye,", input.Text);

            // Lo oído se suma al final, sin enviarse, y la caja vuelve.
            pane.Voice(Voice(key, ConsoleLink.VoiceConverting));
            pane.Voice(Voice(key, ConsoleLink.VoiceHeard, "revisa la prueba del inicio de sesión"));
            Assert.Equal("Oye, revisa la prueba del inicio de sesión", input.Text);
            Assert.Equal(1, input.Opacity);
            Assert.False(input.IsReadOnly);

            // No entendió nada: lo dice debajo y lo escrito queda igual.
            pane.Voice(Voice(key, ConsoleLink.VoiceListening));
            pane.Voice(Voice(key, ConsoleLink.VoiceHeard, ""));
            Assert.Equal("Oye, revisa la prueba del inicio de sesión", input.Text);
            Assert.True(Label(pane, L.T("No se entendió nada. Pruebe otra vez, más cerca del micrófono.")).IsVisible);

            // Pasaba a texto cuando se abrió otra pestaña: lo oído queda en el borrador de la que lo pidió.
            pane.Voice(Voice(key, ConsoleLink.VoiceListening));
            pane.Voice(Voice(key, ConsoleLink.VoiceConverting));
            pane.Add(ClaudeTab(dir.Path));
            Headless.Frame(window);
            pane.Voice(Voice(key, ConsoleLink.VoiceHeard, "y corra todo"));
            Assert.Equal("Oye, revisa la prueba del inicio de sesión y corra todo", first.Draft);
            Assert.Equal("", TerminalPaneLayoutTests.Composer(pane).Input.Text ?? "");

            // Sin bandeja, el micrófono dice qué falta. Antes, el puntero se aparta: quedó sobre el micrófono desde el primer
            // toque, y con un cuadro más se abre su tooltip, que recibiría el clic.
            window.MouseMove(new Point(5, 5));
            Dispatcher.UIThread.RunJobs();
            Headless.Frame(window);
            pane.AskVoice = (_, _) => false;
            Click(window, Named(pane, L.T("Hablar")));
            Assert.True(Label(pane, L.T("Para dictar hace falta Claupet abierto en la bandeja.")).IsVisible);
        }
        finally { Close(pane, window); }
    });

    // ── Andamio ─────────────────────────────────────────────────────────────────────────────

    static ConsoleMessage Voice(string key, int token, string? value = null) =>
        new() { Type = ConsoleLink.ChatVoice, Key = key, Token = token, Value = value };

    static (TerminalPane Pane, Window Window) Open(double width, double height)
    {
        var pane = new TerminalPane();
        var window = new Window { Width = width, Height = height, Content = pane };
        window.Show();
        Headless.Frame(window);
        return (pane, window);
    }

    static void Close(TerminalPane pane, Window window)
    {
        pane.CloseAll();
        window.Close();
    }

    static TerminalPane.Tab ClaudeTab(string folder) => new(new TerminalAgent(new AgentOptions(folder), a => a()), Account);

    static Control Named(Visual root, string name) =>
        root.GetVisualDescendants().OfType<Control>().First(c => Avalonia.Automation.AutomationProperties.GetName(c) == name);

    static TextBlock Label(Visual root, string text) =>
        root.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == text)
        ?? throw new Xunit.Sdk.XunitException($"No está «{text}». Se ven: {string.Join(" | ", root.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)))}");

    static void Click(Window window, Control control)
    {
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Headless.Frame(window);
    }

    /// <summary>Dónde está un control dentro de otro.</summary>
    static Rect In(Visual visual, Visual root) => new(visual.TranslatePoint(default, root) ?? default, visual.Bounds.Size);
}
