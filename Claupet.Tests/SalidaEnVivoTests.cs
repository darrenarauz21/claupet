using System.Reflection;
using System.Text.Json;
using Avalonia.VisualTree;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using TextBlock = Avalonia.Controls.TextBlock;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>Lo que va llegando a la Terminal: se pinta junto si llega mucho, y la vista lo sigue por el final.</summary>
public class SalidaEnVivoTests
{
    static void In(Action<TerminalPane, Window, TempDir> body) => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane();
        var window = new Window { Width = 1000, Height = 420, Content = pane };
        window.Show();
        Headless.Frame(window);
        try { body(pane, window, dir); }
        finally { pane.CloseAll(); window.Close(); }
    });

    static ScrollViewer Scroll(TerminalPane pane) => (ScrollViewer)typeof(TerminalPane).GetField("_scroll", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(pane)!;
    static bool Shows(Window window, string text) => window.GetVisualDescendants().OfType<TextBlock>().Any(b => b.IsEffectivelyVisible && b.Text?.Contains(text) == true);
    static bool AtBottom(ScrollViewer s) => s.Extent.Height > s.Viewport.Height && s.Offset.Y >= s.Extent.Height - s.Viewport.Height - 1;

    static (TerminalPane.Tab Tab, Action<string> Write) Running(TerminalPane pane, Window window, TempDir dir)
    {
        var shell = new ShellSession(new ShellChoice(ShellKind.PowerShell, "PowerShell", "pwsh.exe"), dir.Path, a => a());
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), _ => { }), "PowerShell") { Shell = shell };
        pane.Add(tab);
        shell.Transcript.Apply("\x1b]133;A\aPS> \x1b]133;B\a");
        pane.OnShellChanged(tab, [shell.Transcript.Begin("compilar")]);
        shell.Transcript.Apply("compilar\r\n\x1b]133;C\a");
        Headless.Frame(window);
        return (tab, text => pane.OnShellChanged(tab, shell.Transcript.Apply(text)));
    }

    [Fact]
    public void LoPrimeroSeVeAlInstanteYElRestoJunto() => In((pane, window, dir) =>
    {
        var (_, write) = Running(pane, window, dir);
        write("línea uno\r\n");
        Assert.True(Shows(window, "línea uno"));
        write("línea dos\r\n");
        write("línea tres\r\n");
        Headless.Until(() => Shows(window, "línea tres"));
        Assert.True(Shows(window, "línea dos"));
    });

    [Fact]
    public void AlTerminarSeVeTodoSinEsperar() => In((pane, window, dir) =>
    {
        var (_, write) = Running(pane, window, dir);
        write("línea uno\r\n");
        write("última línea\r\n\x1b]133;D;0\a");
        Assert.True(Shows(window, "última línea"));
    });

    [Fact]
    public void LaVistaSigueLaSalidaQueEntraJunta() => In((pane, window, dir) =>
    {
        var (_, write) = Running(pane, window, dir);
        write("línea uno\r\n");
        write(string.Concat(Enumerable.Range(0, 29).Select(i => $"salida {i}\r\n")));
        Headless.Until(() => Shows(window, "salida 28"));
        Headless.Frame(window);
        Assert.True(AtBottom(Scroll(pane)));
    });

    [Fact]
    public void QuienSubioALeerNoSeMueve() => In((pane, window, dir) =>
    {
        var (_, write) = Running(pane, window, dir);
        write(string.Concat(Enumerable.Range(0, 29).Select(i => $"salida {i}\r\n")));
        Headless.Frame(window);
        var scroll = Scroll(pane);
        scroll.Offset = default;
        Headless.Frame(window);
        write("otra línea\r\n");
        Headless.Until(() => Shows(window, "otra línea"));
        Headless.Frame(window);
        Assert.Equal(0, scroll.Offset.Y);
    });

    [Fact]
    public void LaVistaSigueLaRespuestaQueCreceDeGolpe() => In((pane, window, dir) =>
    {
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), a => a()), "cuenta");
        pane.Add(tab);
        tab.Agent.Changed += changed => pane.OnChanged(tab, changed);
        tab.Agent.Received("""{"type":"stream_event","event":{"type":"message_start","message":{"id":"m"}}}""");
        tab.Agent.Received("""{"type":"stream_event","event":{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}}""");
        void Say(string text) => tab.Agent.Received(JsonSerializer.Serialize(new { type = "stream_event", @event = new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text } } }));
        Say("comienzo\n");
        Headless.Until(() => Shows(window, "comienzo"));
        Headless.Frame(window);
        Say(string.Concat(Enumerable.Range(0, 40).Select(i => $"renglón {i}\n")));
        Headless.Until(() => Shows(window, "renglón 39"));
        Headless.Frame(window);
        Assert.True(AtBottom(Scroll(pane)));
    });
}
