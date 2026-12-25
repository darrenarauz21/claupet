using Avalonia.Media;

namespace Claupet.Tests;

/// <summary>
/// El contrato de las páginas vivas (ICanvasLivePage, CanvasLive): en Windows todo sigue siendo CanvasLivePage
/// (WebView2), igual que antes de tenerlo.
/// </summary>
public sealed class CanvasLiveTests
{
    [Fact]
    public void En_Windows_Create_devuelve_CanvasLivePage_como_antes() => Headless.Run(() =>
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempDir();
        var file = dir.Write("vista/s1-viva.html", "<p>hola</p>");
        var page = CanvasLive.Create(file, "<p>hola</p>", 200, Colors.Black, () => []);
        var windows = Assert.IsType<CanvasLivePage>(page);
        Assert.Same(windows, page.View);
        Assert.Equal("<p>hola</p>", page.Html);
        Assert.Equal(200, page.Height);
        Assert.False(windows.Fill);

        var board = Assert.IsType<CanvasLivePage>(CanvasLive.Create(file, "<p>hola</p>", 0, Colors.Black, () => [], fill: true, host: "pizarra.claupet", watchReady: true));
        Assert.True(board.Fill);
    });

    [Fact]
    public void Lo_que_dice_el_contrato_es_lo_de_CanvasLivePage()
    {
        Assert.Equal(CanvasLivePage.Available, CanvasLive.Available);
        Assert.Equal(CanvasLivePage.Issue, CanvasLive.Issue);
        if (OperatingSystem.IsWindows()) Assert.NotEqual(LiveIssue.OtherSystem, CanvasLive.Issue);
    }
}
