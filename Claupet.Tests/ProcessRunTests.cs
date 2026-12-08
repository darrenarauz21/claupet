using System.Diagnostics;

namespace Claupet.Tests;

/// <summary>
/// ProcessRun: un comando corto sin ventana devuelve su código, su salida y su error; si se pasa del tiempo se cierra, y
/// si el programa no está, null. Con cmd.exe, que siempre está en Windows.
/// </summary>
public sealed class ProcessRunTests
{
    [Fact]
    public void DevuelveLaSalidaElErrorYElCodigo()
    {
        var ok = ProcessRun.Run("cmd.exe", ["/c", "echo hola"], TimeSpan.FromSeconds(10))!;
        Assert.True(ok.Ok);
        Assert.Equal("hola", ok.Output.Trim());

        var error = ProcessRun.Run("cmd.exe", ["/c", "echo malo 1>&2 & exit 3"], TimeSpan.FromSeconds(10))!;
        Assert.Equal(3, error.Code);
        Assert.False(error.Ok);
        Assert.Contains("malo", error.Error);
        Assert.False(error.TimedOut);
    }

    [Fact]
    public void LasVariablesDeEntornoLlegan()
    {
        var result = ProcessRun.Run("cmd.exe", ["/c", "echo %CLAUPET_PRUEBA%"], TimeSpan.FromSeconds(10),
            environment: new Dictionary<string, string> { ["CLAUPET_PRUEBA"] = "valor" })!;
        Assert.Equal("valor", result.Output.Trim());
    }

    [Fact]
    public async Task SiSePasaDelTiempoSeCierra()
    {
        var clock = Stopwatch.StartNew();
        var slow = ProcessRun.Run("cmd.exe", ["/c", "ping -n 20 127.0.0.1 >nul"], TimeSpan.FromMilliseconds(300))!;
        Assert.True(slow.TimedOut);
        Assert.Equal(-1, slow.Code);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), clock.Elapsed.ToString());

        var slowAsync = (await ProcessRun.RunAsync("cmd.exe", ["/c", "ping -n 20 127.0.0.1 >nul"], TimeSpan.FromMilliseconds(300)))!;
        Assert.True(slowAsync.TimedOut);
    }

    [Fact]
    public async Task CancelarLoCierraYLoDice()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ProcessRun.RunAsync("cmd.exe", ["/c", "ping -n 20 127.0.0.1 >nul"], TimeSpan.FromSeconds(30), cancel.Token));
    }

    [Fact]
    public async Task UnProgramaQueNoEstaDaNull()
    {
        Assert.Null(ProcessRun.Run("claupet-no-existe-" + Guid.NewGuid().ToString("N"), [], TimeSpan.FromSeconds(5)));
        Assert.Null(await ProcessRun.RunAsync("claupet-no-existe-" + Guid.NewGuid().ToString("N"), [], TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void LosProgramasLargosVanConLaEntradaYLaSalidaEnUtf8()
    {
        var start = ProcessRun.Piped("C:\\carpeta");
        Assert.Equal("C:\\carpeta", start.WorkingDirectory);
        Assert.True(start.RedirectStandardInput && start.RedirectStandardOutput && start.RedirectStandardError);
        Assert.False(start.UseShellExecute);
        Assert.True(start.CreateNoWindow);
        Assert.Equal("utf-8", start.StandardOutputEncoding!.WebName);
        Assert.Empty(start.StandardInputEncoding!.GetPreamble()); // la entrada sin la marca del principio
    }
}
