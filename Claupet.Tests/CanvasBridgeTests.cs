using System.Text.Json;

namespace Claupet.Tests;

/// <summary>
/// El puente de las páginas vivas para los motores que no son WebView2 (CanvasBridge): el guion que imita chrome.webview,
/// dónde se pone, qué mensajes se leen, cómo se le manda algo a la página y a dónde puede ir.
/// </summary>
public sealed class CanvasBridgeTests
{
    const string Key = "0123456789abcdef0123456789abcdef";

    [Fact]
    public void La_clave_es_nueva_cada_vez_y_hexadecimal()
    {
        var a = CanvasBridge.NewKey();
        var b = CanvasBridge.NewKey();
        Assert.NotEqual(a, b);
        Assert.Matches("^[0-9a-f]{32}$", a);
    }

    [Fact]
    public void El_guion_imita_chrome_webview_sin_pisar_el_de_WebView2()
    {
        var js = CanvasBridge.Script(Key);
        // WebView2 ya trae chrome.webview: no se reemplaza, solo se anota quién escucha (para __claupetHost).
        Assert.Contains("if (c.webview) {", js);
        Assert.Contains("add.call(w, t, f, o)", js);
        Assert.Contains("invokeCSharpAction", js);
        Assert.Contains("JSON.stringify({ k: K, m: m })", js);
        Assert.Contains("'__claupetHost'", js);
        Assert.Contains("addEventListener: on", js);
        Assert.Contains($"\"{Key}\"", js);
        Assert.DoesNotContain("__KEY__", js);
        Assert.DoesNotContain("__MAX__", js);
        // Unas 35 líneas.
        Assert.InRange(js.Split('\n').Length, 15, 45);
    }

    [Fact]
    public void Una_clave_rara_no_sale_del_literal()
    {
        var js = CanvasBridge.Script("a\"</script><b>\u2028'");
        Assert.DoesNotContain("</script>", js);
        Assert.DoesNotContain("\u2028", js);
        Assert.DoesNotContain("a\"<", js);
    }

    [Fact]
    public void Va_despues_del_head_y_antes_de_cualquier_guion()
    {
        var html = "<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\"><script>var w=window.chrome&&chrome.webview;</script></head><body></body></html>";
        var page = CanvasBridge.Inject(html, Key);
        var bridge = page.IndexOf("__claupetHost", StringComparison.Ordinal);
        Assert.True(bridge > page.IndexOf("<head>", StringComparison.Ordinal));
        Assert.True(bridge < page.IndexOf("var w=window.chrome", StringComparison.Ordinal));
        Assert.StartsWith("<!doctype html><html lang=\"es\"><head><script>", page);
        // Lo de la página queda igual.
        Assert.Equal(html, page.Remove(page.IndexOf("<script>", StringComparison.Ordinal), page.IndexOf("</script>", StringComparison.Ordinal) + 9 - page.IndexOf("<script>", StringComparison.Ordinal)));
    }

    [Fact]
    public void Si_hay_un_guion_antes_del_head_va_antes_de_ese_guion()
    {
        var page = CanvasBridge.Inject("<!doctype html><script>first()</script><html><head></head></html>", Key);
        Assert.StartsWith("<!doctype html><script>(function(){", page);
        Assert.True(page.IndexOf("__claupetHost", StringComparison.Ordinal) < page.IndexOf("first()", StringComparison.Ordinal));
    }

    [Fact]
    public void Sin_etiquetas_va_al_principio_y_header_no_cuenta_como_head()
    {
        Assert.StartsWith("<script>", CanvasBridge.Inject("<p>hola</p><script>x()</script>", Key));
        Assert.StartsWith("<script>", CanvasBridge.Inject("<header>arriba</header>", Key));
        Assert.StartsWith("<script>", CanvasBridge.Inject("", Key));
    }

    [Fact]
    public void Lo_que_esta_en_un_comentario_no_cuenta()
    {
        var page = CanvasBridge.Inject("<!doctype html><!-- <head> <script> --><html><head></head><body><script>x()</script></body></html>", Key);
        Assert.StartsWith("<!doctype html><!-- <head> <script> --><html><head><script>(function(){", page);
    }

    [Fact]
    public void El_fondo_va_solo_si_es_un_color()
    {
        var page = CanvasBridge.Inject("<html><head></head></html>", Key, "#1e1e1e");
        Assert.Contains("<head><style>html{background:#1e1e1e}</style><script>", page);
        Assert.Contains("background:#abcd", CanvasBridge.Inject("<head></head>", Key, "#abcd"));
        Assert.Contains("background:#11223344", CanvasBridge.Inject("<head></head>", Key, "#11223344"));
        foreach (var bad in new[] { "red;}</style><script>alert(1)</script>", "#12", "#1234567", "url(x)", "" })
            Assert.DoesNotContain("<style>", CanvasBridge.Inject("<head></head>", Key, bad));
    }

    [Fact]
    public void Lee_solo_mensajes_con_su_clave_y_un_objeto()
    {
        var read = CanvasBridge.Read($$$"""{"k":"{{{Key}}}","m":{"t":"ready","n":2}}""", Key);
        Assert.NotNull(read);
        Assert.Equal("ready", read.Value.GetProperty("t").GetString());
        Assert.Equal(2, read.Value.GetProperty("n").GetInt32());

        Assert.Null(CanvasBridge.Read("""{"m":{"t":"ready"}}""", Key));
        Assert.Null(CanvasBridge.Read("""{"k":"otra","m":{"t":"ready"}}""", Key));
        Assert.Null(CanvasBridge.Read($$$"""{"k":"{{{Key}}}x","m":{"t":"ready"}}""", Key));
        Assert.Null(CanvasBridge.Read("""{"k":1,"m":{"t":"ready"}}""", Key));
        Assert.Null(CanvasBridge.Read($$$"""{"k":"{{{Key}}}","m":"ready"}""", Key));
        Assert.Null(CanvasBridge.Read($$$"""{"k":"{{{Key}}}","m":[1]}""", Key));
        Assert.Null(CanvasBridge.Read($$$"""{"k":"{{{Key}}}"}""", Key));
        Assert.Null(CanvasBridge.Read($$$"""["{{{Key}}}"]""", Key));
        Assert.Null(CanvasBridge.Read("\"hola\"", Key));
        Assert.Null(CanvasBridge.Read("{roto", Key));
        Assert.Null(CanvasBridge.Read("", Key));
        Assert.Null(CanvasBridge.Read(null, Key));
        Assert.Null(CanvasBridge.Read("""{"k":"","m":{}}""", ""));
    }

    [Fact]
    public void Lo_leido_sigue_valiendo_despues()
    {
        var read = CanvasBridge.Read($$$"""{"k":"{{{Key}}}","m":{"t":"scene","list":[1,2]}}""", Key)!.Value;
        GC.Collect();
        Assert.Equal(2, read.GetProperty("list").GetArrayLength());
    }

    [Fact]
    public void La_llamada_a_la_pagina_es_un_literal_seguro()
    {
        var call = CanvasBridge.HostCall("""{"t":"scene","text":"</script><script>alert('x')</script>","line":"a\u2028b\u2029c"}""");
        Assert.NotNull(call);
        Assert.StartsWith("window.__claupetHost&&window.__claupetHost(\"", call);
        Assert.EndsWith("\")", call);
        Assert.DoesNotContain("</script>", call);
        Assert.DoesNotContain("<", call);
        Assert.DoesNotContain("'", call);
        Assert.DoesNotContain("\u2028", call);
        Assert.DoesNotContain("\u2029", call);
        // Dentro del paréntesis va un literal de texto JSON que, leído, es el mensaje tal cual.
        var literal = call["window.__claupetHost&&window.__claupetHost(".Length..^1];
        var json = JsonSerializer.Deserialize<string>(literal)!;
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("</script><script>alert('x')</script>", doc.RootElement.GetProperty("text").GetString());
        Assert.Equal("a\u2028b\u2029c", doc.RootElement.GetProperty("line").GetString());
    }

    [Fact]
    public void Un_JSON_roto_no_se_manda()
    {
        Assert.Null(CanvasBridge.HostCall("{\"t\":"));
        Assert.Null(CanvasBridge.HostCall("alert(1)"));
        Assert.Null(CanvasBridge.HostCall(""));
        Assert.Null(CanvasBridge.HostCall(null));
        Assert.NotNull(CanvasBridge.HostCall("""{"t":"done"}"""));
    }

    [Theory]
    // La página propia, también con consulta o ancla.
    [InlineData("http://127.0.0.1:5000/s3cr3t/abc/pizarra.html", CanvasBridge.Navigation.Page)]
    [InlineData("http://127.0.0.1:5000/s3cr3t/abc/pizarra.html?x=1", CanvasBridge.Navigation.Page)]
    [InlineData("http://127.0.0.1:5000/s3cr3t/abc/pizarra.html#arriba", CanvasBridge.Navigation.Page)]
    [InlineData("about:blank", CanvasBridge.Navigation.Page)]
    [InlineData("about:srcdoc", CanvasBridge.Navigation.Page)]
    [InlineData("data:text/html,<p>hola</p>", CanvasBridge.Navigation.Page)]
    [InlineData("blob:http://127.0.0.1:5000/1234-5678", CanvasBridge.Navigation.Page)]
    // Afuera, en el programa del sistema.
    [InlineData("https://example.com/", CanvasBridge.Navigation.Outside)]
    [InlineData("http://example.com/a?b=c", CanvasBridge.Navigation.Outside)]
    [InlineData("mailto:alguien@example.com", CanvasBridge.Navigation.Outside)]
    [InlineData("http://127.0.0.1:5001/s3cr3t/abc/pizarra.html", CanvasBridge.Navigation.Outside)]
    // Bloqueado.
    [InlineData("javascript:alert(1)", CanvasBridge.Navigation.Block)]
    [InlineData("JavaScript:alert(1)", CanvasBridge.Navigation.Block)]
    [InlineData("file:///C:/Windows/win.ini", CanvasBridge.Navigation.Block)]
    [InlineData("file:///etc/passwd", CanvasBridge.Navigation.Block)]
    [InlineData("http://127.0.0.1:5000/s3cr3t/abc/otra.html", CanvasBridge.Navigation.Block)]
    [InlineData("http://127.0.0.1:5000/s3cr3t/abc/../xyz/pizarra.html", CanvasBridge.Navigation.Block)]
    [InlineData("ms-settings:privacy", CanvasBridge.Navigation.Block)]
    [InlineData("vbscript:msgbox(1)", CanvasBridge.Navigation.Block)]
    [InlineData("pizarra.html", CanvasBridge.Navigation.Block)]
    [InlineData("", CanvasBridge.Navigation.Block)]
    public void A_donde_puede_ir_una_pagina_servida(string target, object expected) =>
        Assert.Equal((CanvasBridge.Navigation)expected, CanvasBridge.Navigate(target, new Uri("http://127.0.0.1:5000/s3cr3t/abc/pizarra.html")));

    [Theory]
    [InlineData("file:///C:/datos/vista/s1-viva.html", CanvasBridge.Navigation.Page)]
    [InlineData("file:///C:/datos/vista/s1-viva.html#x", CanvasBridge.Navigation.Page)]
    [InlineData("file:///C:/datos/vista/otra.html", CanvasBridge.Navigation.Block)]
    [InlineData("file:///C:/Windows/win.ini", CanvasBridge.Navigation.Block)]
    [InlineData("https://example.com/", CanvasBridge.Navigation.Outside)]
    [InlineData("javascript:void(0)", CanvasBridge.Navigation.Block)]
    public void A_donde_puede_ir_una_pagina_de_archivo(string target, object expected) =>
        Assert.Equal((CanvasBridge.Navigation)expected, CanvasBridge.Navigate(target, new Uri("file:///C:/datos/vista/s1-viva.html")));
}
