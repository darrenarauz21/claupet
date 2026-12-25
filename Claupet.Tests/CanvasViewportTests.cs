namespace Claupet.Tests;

/// <summary>Una pantalla con 100vh no puede medir lo que mide su marco: el marco crecería sin parar.</summary>
public class CanvasViewportTests
{
    [Fact]
    public void El_vh_de_los_estilos_pasa_a_ser_el_del_dispositivo()
    {
        var page = CanvasViewport.Fix("<!doctype html><html><head><style>.a{min-height:100vh;top:-2.5dvh;height:calc(100vh - 40px)}</style></head><body style=\"height:50vh\">Mide 100vh</body></html>", devices: true);
        Assert.Contains(".a{min-height:calc(100 * var(--claupet-vh));top:calc(-2.5 * var(--claupet-vh));height:calc(calc(100 * var(--claupet-vh)) - 40px)}", page);
        Assert.Contains("<body style=\"height:calc(50 * var(--claupet-vh))\">Mide 100vh</body>", page); // el texto no se toca
        Assert.Contains(":root{--claupet-vh:8px}@media (max-width:999px){:root{--claupet-vh:10.8px}}@media (max-width:599px){:root{--claupet-vh:8.44px}}", page);
        Assert.Contains("return innerWidth<=599?844:innerWidth<=999?1080:800", page);
        Assert.StartsWith("<!doctype html><html><head><style>:root{", page); // antes de lo suyo, después del doctype
    }

    [Fact]
    public void Las_fuentes_incrustadas_y_las_condiciones_de_media_quedan_igual()
    {
        const string css = "@font-face{src:url(data:font/woff2;base64,AA+8vh/BB)}@media (min-height:80vh){.a{color:red}}.b8vh{color:blue}";
        Assert.Contains(css, CanvasViewport.Fix($"<style>{css}</style>", devices: false));
    }

    [Fact]
    public void Una_pagina_que_no_depende_del_alto_queda_tal_cual() =>
        Assert.Equal("<h1>Inicio</h1>", CanvasViewport.Fix("<h1>Inicio</h1>", devices: true));

    [Fact]
    public void El_cien_por_ciento_de_html_tampoco_sigue_al_marco()
    {
        const string rule = "html{height:calc(100 * var(--claupet-vh))!important}";
        Assert.Contains(rule, CanvasViewport.Fix("<style>html,body{margin:0;height:100%}</style>", devices: true));
        Assert.DoesNotContain(rule, CanvasViewport.Fix("<style>html{margin:0}.a{height:100%}</style>", devices: true));
    }

    [Fact]
    public void Vale_en_la_mesa_en_la_seccion_viva_y_en_la_exportacion()
    {
        using var dir = new TempDir();
        var doc = new CanvasStore(dir.Path).Create("Web", "Claude Code", [new CanvasOp("insert", Kind: "html", Content: "<style>body{min-height:100vh}</style>Hola")]);
        Assert.Contains("--claupet-vh", CanvasDesk.Update(doc));
        Assert.Contains("--claupet-vh", CanvasExport.Live(doc.Sections[0]));
        Assert.DoesNotContain("min-height:100vh", CanvasExport.Live(doc.Sections[0]));
        Assert.DoesNotContain("--claupet-vh", CanvasExport.PrintPage(doc.Sections[0])); // impresa a hoja completa: el alto real
    }
}
