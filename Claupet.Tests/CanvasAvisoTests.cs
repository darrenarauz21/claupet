using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using Border = Avalonia.Controls.Border;
using TextBlock = Avalonia.Controls.TextBlock;
using Window = Avalonia.Controls.Window;
using Point = Avalonia.Point;

namespace Claupet.Tests;

/// <summary>
/// Un canvas que un agente crea o pide mostrar ya no hace saltar la Console a Canvas: se avisa, con «Ver canvas» y
/// «Cerrar», cuando la sesión que lo pidió termina su turno. El pedido lleva la sesión y el agente, y dos pedidos
/// seguidos no se pisan.
/// </summary>
public sealed class CanvasAvisoTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "claupet-canvas-aviso-" + Guid.NewGuid().ToString("N"));
    readonly CanvasStore _store;

    public CanvasAvisoTests() => _store = new CanvasStore(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void LosPedidosLlevanLaSesionYNoSePisan()
    {
        var a = _store.Create("Informe", "Claude Code").Id;
        var b = _store.Create("Diseño", "Codex").Id;
        _store.RequestOpen(a, "a1b2c3", "Claude Code");
        _store.RequestOpen(b, null, "Codex");
        _store.RequestOpen(a, "d4e5f6", "Claude\tCode\n"); // el último del mismo canvas vale; sin tabulaciones ni saltos

        var requests = _store.TakeOpenRequests();
        Assert.Equal([new CanvasOpenRequest(b, null, "Codex"), new CanvasOpenRequest(a, "d4e5f6", "ClaudeCode")], requests);
        Assert.Empty(_store.TakeOpenRequests()); // una sola vez
    }

    [Fact]
    public void SeLeeElPedidoDeUnaVersionAnteriorYSeSaltaLoQueNoSirve()
    {
        var a = _store.Create("Viejo", "Claude Code").Id;
        // Una sesión que corre con la versión anterior escribe solo el id, sin salto de línea.
        File.WriteAllText(_store.OpenRequestPath, a, new UTF8Encoding(false));
        Assert.Equal([new CanvasOpenRequest(a, null, null)], _store.TakeOpenRequests());

        File.WriteAllText(_store.OpenRequestPath, "..\\fuera\t\t\nno-existe\t\t\n\n", new UTF8Encoding(false));
        Assert.Empty(_store.TakeOpenRequests());
        Assert.Throws<CanvasException>(() => _store.RequestOpen("../fuera"));
    }

    [Fact]
    public void ElServidorMcpPideMostrarloConSuSesionYSuAgente()
    {
        var server = new CanvasMcp.Server(_store, "Claude Code", _root, "a1b2c3");
        var reply = server.Handle(new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "canvas_create", ["arguments"] = new JsonObject { ["title"] = "Plan" } },
        }.ToJsonString())!;
        var text = JsonDocument.Parse(reply).RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.Contains("tells the user it is ready when your turn ends", text);
        var request = Assert.Single(_store.TakeOpenRequests());
        Assert.Equal(("a1b2c3", "Claude Code"), (request.Session, request.Author));
    }

    // ── Los avisos en la Console ────────────────────────────────────────────────────────────

    /// <summary>Las sesiones de mentira: por su clave, el título de la pestaña y si sigue en su turno.</summary>
    readonly Dictionary<string, (string Title, bool Busy)> _sessions = new();
    string? _viewing;
    readonly List<string> _opened = [];

    CanvasNotices Notices() =>
        new(Ink.For(true), key => _sessions.TryGetValue(key, out var s) ? s : null, () => _viewing, _opened.Add);

    /// <summary>Un clic de verdad (bajar y soltar el botón) en el botón con ese texto, como lo haría la persona.</summary>
    static void Press(Window window, CanvasNotices notices, string label)
    {
        Headless.Frame(window);
        var button = notices.GetVisualDescendants().OfType<Border>().First(b => b.Child is TextBlock t && t.Text == label);
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(point, MouseButton.Left);
        Headless.Frame(window);
    }

    [Fact]
    public void ElAvisoEsperaAQueLaSesionTermineSuTurno() => Headless.Run(() =>
    {
        _sessions["a1"] = ("Sesión 3", true);
        var notices = Notices();
        notices.Offer(new CanvasOpenRequest("c1", "a1", "Claude Code"), "Plan de pruebas");
        Assert.Empty(notices.Shown);
        Assert.Equal(1, notices.Waiting);

        notices.Tick(); // sigue trabajando
        Assert.Empty(notices.Shown);

        _sessions["a1"] = ("Sesión 3", false);
        notices.Tick();
        var shown = Assert.Single(notices.Shown);
        Assert.Equal(("c1", "Plan de pruebas", "«Sesión 3» terminó de trabajar en este canvas."), shown);
        Assert.Equal(0, notices.Waiting);
    });

    [Fact]
    public void SinSaberLaSesionSeAvisaEnseguidaYUnoPorCanvas() => Headless.Run(() =>
    {
        var notices = Notices();
        notices.Offer(new CanvasOpenRequest("c1", null, "Codex"), "Diseño");
        Assert.Equal("Codex lo dejó listo.", Assert.Single(notices.Shown).Detail);
        notices.Offer(new CanvasOpenRequest("c1", null, null), "Diseño v2");
        Assert.Equal(("c1", "Diseño v2", "Un agente lo dejó listo."), Assert.Single(notices.Shown));
        Assert.Single(notices.Children);

        // Una sesión que ya se cerró: se avisa con lo que se sabe.
        notices.Offer(new CanvasOpenRequest("c2", "ffff", "Claude Code"), "Otro");
        Assert.Equal("Claude Code lo dejó listo.", notices.Shown[^1].Detail);

        // Más de 4: se va el más viejo.
        foreach (var n in Enumerable.Range(3, 4)) notices.Offer(new CanvasOpenRequest("c" + n, null, null), "N" + n);
        Assert.Equal(["c3", "c4", "c5", "c6"], notices.Shown.Select(s => s.Id));
    });

    [Fact]
    public void DelCanvasQueSeEstaMirandoNoSeAvisa() => Headless.Run(() =>
    {
        var notices = Notices();
        _viewing = "c1";
        notices.Offer(new CanvasOpenRequest("c1", null, null), "Abierto");
        Assert.Empty(notices.Shown);

        _viewing = null;
        notices.Offer(new CanvasOpenRequest("c2", null, null), "Otro");
        notices.Seen("c2"); // la persona lo abrió por su cuenta
        Assert.Empty(notices.Shown);
    });

    [Fact]
    public void VerCanvasLoAbreYCerrarSoloQuitaElAviso() => Headless.Run(() =>
    {
        var notices = Notices();
        var window = new Window { Content = notices, Width = 800, Height = 600 };
        window.Show();
        notices.Offer(new CanvasOpenRequest("c1", null, null), "Uno");
        notices.Offer(new CanvasOpenRequest("c2", null, null), "Dos");

        Press(window, notices, "Cerrar");
        Assert.Equal(["c2"], notices.Shown.Select(s => s.Id));
        Assert.Empty(_opened);

        Press(window, notices, "Ver canvas");
        Assert.Empty(notices.Shown);
        Assert.Equal(["c2"], _opened);

        // Con otro tema, los avisos que quedan se rehacen con sus colores.
        notices.Offer(new CanvasOpenRequest("c3", null, null), "Tres");
        notices.SetInk(Ink.For(false));
        Assert.Equal(["c3"], notices.Shown.Select(s => s.Id));
        Assert.Single(notices.Children);
        window.Close();
    });
}
