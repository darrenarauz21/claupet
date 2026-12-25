using System.Net.Http;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;
using Claupet;

namespace Claupet.Tests;

/// <summary>
/// El motor de las páginas vivas de macOS y Linux (CanvasNativeLivePage): la página que escribe (con el puente, su clave y,
/// en la pizarra y la mesa, la política que no deja salir de su origen), cómo la sirve y qué hace con lo que manda la
/// página. La vista web real no arranca en las pruebas: eso se prueba en cada sistema.
/// </summary>
[Collection("CanvasPageServer")] // usa el servidor compartido, que CanvasPageServerTests apaga
public sealed class CanvasNativoTests
{
    static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public void La_politica_de_un_solo_origen_va_antes_del_puente_y_solo_si_se_pide()
    {
        const string page = "<!doctype html><html><head><title>x</title></head><body><script>var a=1;</script></body></html>";
        var closed = CanvasBridge.Inject(page, "0123456789abcdef0123456789abcdef", "#101010", sameOrigin: true);
        var meta = closed.IndexOf("Content-Security-Policy", StringComparison.Ordinal);
        Assert.True(meta > 0 && meta < closed.IndexOf("invokeCSharpAction", StringComparison.Ordinal));
        Assert.True(meta < closed.IndexOf("var a=1", StringComparison.Ordinal));
        Assert.Contains(CanvasBridge.SameOrigin, closed);
        Assert.DoesNotContain("Content-Security-Policy", CanvasBridge.Inject(page, "0123456789abcdef0123456789abcdef"));
    }

    [Fact]
    public async Task La_pagina_se_sirve_del_servidor_local_con_su_clave_y_su_copia_propia()
    {
        using var dir = new TempDir();
        const string html = "<!doctype html><html><head></head><body>pizarra</body></html>";
        var file = dir.Write("vista/pizarra.html", html);
        var page = new CanvasNativeLivePage(file, html, 0, Colors.Black, () => [], fill: true, host: "canvas.claupet.example");
        var url = page.Write();
        Assert.Equal("127.0.0.1", url.Host);
        // Su propia copia, con su clave: la de siempre no se toca.
        Assert.Equal(html, File.ReadAllText(file));
        using var http = new HttpClient();
        var served = await http.GetStringAsync(url);
        Assert.Contains(page.Key, served);
        Assert.Contains("Content-Security-Policy", served); // con host: no sale de su origen
        Assert.Contains("pizarra", served);
        // Otra carga, otro número: el motor no la toma de su caché.
        Assert.NotEqual(url, page.Write());

        var section = new CanvasNativeLivePage(dir.Write("vista/seccion.html", html), html, 300, Colors.Black, () => []);
        Assert.DoesNotContain("Content-Security-Policy", await http.GetStringAsync(section.Write()));
    }

    [Fact]
    public void Lo_que_manda_la_mesa_espera_al_ready_y_llega_como_mensaje()
    {
        using var dir = new TempDir();
        var page = new CanvasNativeLivePage(dir.Write("mesa.html", "<html></html>"), "<html></html>", 0, Colors.Black, () => [], fill: true);
        var got = new List<string>();
        page.Message += m => got.Add(m.GetProperty("t").GetString()!);
        page.Post("""{"t":"scene"}"""); // antes de «ready»: espera
        page.Take(Json("""{"t":"ready"}"""));
        page.Take(Json("""{"t":"changed"}"""));
        page.Take(Json("""{"sin":"t"}""")); // sin «t»: no es un mensaje de la mesa
        Assert.Equal(["ready", "changed"], got);
    }

    [Fact]
    public void Una_seccion_ajusta_su_alto_y_pasa_la_rueda() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var page = new CanvasNativeLivePage(dir.Write("s.html", "<html></html>"), "<html></html>", 120, Colors.Black, () => []);
        Assert.Equal(120, page.Height);
        page.Take(Json("""{"h":500}"""));
        Assert.Equal(502, page.Height); // más el borde del marco
        page.Take(Json("""{"h":5}"""));
        Assert.Equal(60, page.Height); // lo más bajo
        page.GrowOnly = true;
        page.Take(Json("""{"h":10000}"""));
        Assert.Equal(2400, page.Height); // lo más alto
        page.Take(Json("""{"h":300}"""));
        Assert.Equal(2400, page.Height); // mientras la construye un agente, no se achica
        double wheel = 0;
        page.Wheel += dy => wheel = dy;
        page.Take(Json("""{"w":99999}"""));
        Assert.Equal(4000, wheel);
    });

    [Fact]
    public void En_Windows_el_motor_sigue_siendo_WebView2_salvo_que_se_pida()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable(CanvasNativeLivePage.EngineVariable) is { Length: > 0 }) return;
        Assert.False(CanvasNativeLivePage.Chosen);
        Assert.IsType<CanvasLivePage>(CanvasLive.Create("c:/x.html", "<html></html>", 100, Colors.Black, () => []));
    }
}
