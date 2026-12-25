using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>
/// El puente de las páginas vivas de Canvas para los motores que no son WebView2 (macOS y Linux, con NativeWebView): las
/// páginas hablan con Claupet por window.chrome.webview, como en Windows, y este guion lo imita con lo que da el control
/// (invokeCSharpAction para lo que la página manda; window.__claupetHost para lo que Claupet le manda). Cada página lleva
/// su clave: lo que llega sin ella, o con otra, no se lee. Aquí también va la regla de a dónde puede ir la página.
/// Código puro: sin Avalonia ni motor.
/// </summary>
static class CanvasBridge
{
    /// <summary>A dónde va una navegación de la página viva.</summary>
    public enum Navigation
    {
        /// <summary>Se queda en la página: la propia (con otra consulta o ancla), about:, data: o blob:.</summary>
        Page,
        /// <summary>Se cancela y se abre en el programa del sistema (http, https, mailto).</summary>
        Outside,
        /// <summary>Se cancela y no se abre (javascript:, otros archivos, otras páginas del mismo servidor).</summary>
        Block,
    }

    /// <summary>Lo que se le puede guardar a la página mientras invokeCSharpAction no está: más, se pierde.</summary>
    const int MaxQueued = 500;

    /// <summary>
    /// Para JS dentro de un &lt;script&gt;: comillas, &lt;, &gt;, &amp;, U+2028 y U+2029 van escapados (\uXXXX), así nada
    /// cierra el guion ni corta la línea.
    /// </summary>
    static readonly JsonSerializerOptions Literal = new() { Encoder = JavaScriptEncoder.Default };

    static readonly Regex Color = new("^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.CultureInvariant);

    /// <summary>Una clave nueva para una página (32 caracteres hexadecimales al azar).</summary>
    public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>Un texto como literal de JS seguro dentro de un &lt;script&gt; (con sus comillas).</summary>
    static string Quote(string text) => JsonSerializer.Serialize(text, Literal);

    /// <summary>
    /// El guion del puente, con la clave de la página. postMessage(m) manda {k: clave, m} por invokeCSharpAction; si
    /// todavía no está, espera en una cola (unos 10 s). addEventListener('message') recibe lo que Claupet manda con
    /// window.__claupetHost(json), como e.data. Si ya hay chrome.webview (WebView2) no se reemplaza: sus mensajes siguen
    /// por él, y solo se anota quién escucha para que __claupetHost también le llegue (así Claupet le habla igual en los
    /// tres sistemas).
    /// </summary>
    public static string Script(string key) => ScriptTemplate
        .Replace("__MAX__", MaxQueued.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("__KEY__", Quote(key), StringComparison.Ordinal);

    const string ScriptTemplate = """
        (function(){
          if (window.__claupetHost) return;
          var c = window.chrome = window.chrome || {}, L = [];
          function on(t, f){ if (t === 'message' && typeof f === 'function' && L.indexOf(f) < 0) L.push(f); }
          function off(t, f){ var i = L.indexOf(f); if (t === 'message' && i >= 0) L.splice(i, 1); }
          Object.defineProperty(window, '__claupetHost', { value: function(json){
            var d; try { d = JSON.parse(json); } catch (e) { return; }
            L.slice().forEach(function(f){ try { f({ data: d }); } catch (e) { setTimeout(function(){ throw e; }); } });
          } });
          if (c.webview) {
            var w = c.webview, add = w.addEventListener, remove = w.removeEventListener;
            try {
              w.addEventListener = function(t, f, o){ on(t, f); return add.call(w, t, f, o); };
              w.removeEventListener = function(t, f, o){ off(t, f); return remove.call(w, t, f, o); };
            } catch (e) {}
            return;
          }
          var K = __KEY__, M = __MAX__, Q = [], T = 0, N = 0;
          function ready(){ return typeof window.invokeCSharpAction === 'function'; }
          function flush(){
            while (Q.length && ready()) window.invokeCSharpAction(Q.shift());
            if (!Q.length || N++ > 200) { clearInterval(T); T = 0; Q = []; }
          }
          function post(m){
            var s = JSON.stringify({ k: K, m: m });
            if (ready() && !Q.length) { window.invokeCSharpAction(s); return; }
            if (Q.length < M) Q.push(s);
            if (!T) { N = 0; T = setInterval(flush, 50); }
          }
          c.webview = { postMessage: post, addEventListener: on, removeEventListener: off };
        })();
        """;

    /// <summary>
    /// La página con el puente puesto antes de cualquier otro guion: después del &lt;head&gt; (o del &lt;html&gt;, o del
    /// doctype) si eso está antes del primer &lt;script&gt;; si no, al principio. Lo que está en un comentario no cuenta.
    /// background: el color de detrás mientras carga (#rgb, #rrggbb o con alfa); otro texto no se pone. sameOrigin: la
    /// página solo puede pedir a su propio origen (el servidor local), data: y blob: (la pizarra y la mesa no salen a
    /// internet, como con el host virtual de WebView2).
    /// </summary>
    public static string Inject(string html, string key, string? background = null, bool sameOrigin = false)
    {
        var tag = new StringBuilder();
        if (sameOrigin) tag.Append("<meta http-equiv=\"Content-Security-Policy\" content=\"").Append(SameOrigin).Append("\">");
        if (background is not null && Color.IsMatch(background)) tag.Append("<style>html{background:").Append(background).Append("}</style>");
        tag.Append("<script>").Append(Script(key)).Append("</script>");
        return html.Insert(InsertAt(html), tag.ToString());
    }

    /// <summary>La política de contenido de una página que no sale de su origen.</summary>
    public const string SameOrigin = "default-src 'self' data: blob: 'unsafe-inline' 'unsafe-eval'";

    /// <summary>Dónde va el puente: lo más tarde posible sin quedar detrás de ningún &lt;script&gt;.</summary>
    static int InsertAt(string html)
    {
        int? head = null, root = null, doctype = null;
        for (var i = html.IndexOf('<'); i >= 0; i = i + 1 < html.Length ? html.IndexOf('<', i + 1) : -1)
        {
            if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
            {
                var end = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                if (end < 0) break;
                i = end + 2;
                continue;
            }
            if (Opens(html, i, "<script")) break;
            if (head is null && Opens(html, i, "<head")) head = TagEnd(html, i);
            else if (root is null && Opens(html, i, "<html")) root = TagEnd(html, i);
            else if (doctype is null && Opens(html, i, "<!doctype")) doctype = TagEnd(html, i);
        }
        return head ?? root ?? doctype ?? 0;
    }

    /// <summary>Si en at empieza la etiqueta name (no &lt;header&gt; por &lt;head&gt;).</summary>
    static bool Opens(string html, int at, string name) =>
        string.Compare(html, at, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0
        && (at + name.Length == html.Length || html[at + name.Length] is '>' or ' ' or '\t' or '\r' or '\n' or '/');

    /// <summary>Justo después del «>» de la etiqueta que empieza en at, o null si no se cierra.</summary>
    static int? TagEnd(string html, int at) => html.IndexOf('>', at) is var end and >= 0 ? end + 1 : null;

    /// <summary>
    /// Lo que mandó la página (el cuerpo que llega por invokeCSharpAction): su mensaje, si es un objeto con la clave de esta
    /// página y un objeto en «m». Si no (sin clave, con otra, JSON roto o que no es un objeto), null.
    /// </summary>
    public static JsonElement? Read(string? body, string key)
    {
        if (string.IsNullOrEmpty(body) || string.IsNullOrEmpty(key)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 64 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("k", out var k) || k.ValueKind != JsonValueKind.String
                || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(k.GetString()!), Encoding.UTF8.GetBytes(key))
                || !root.TryGetProperty("m", out var m) || m.ValueKind != JsonValueKind.Object) return null;
            return m.Clone();
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// El JS que le entrega un mensaje (JSON) a la página: window.__claupetHost("…"), con el JSON como literal seguro. Si
    /// json no es JSON válido, null (no se manda).
    /// </summary>
    public static string? HostCall(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var _ = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
        }
        catch (JsonException) { return null; }
        return "window.__claupetHost&&window.__claupetHost(" + Quote(json) + ")";
    }

    /// <summary>
    /// A dónde va una navegación de la página viva (page: la dirección de la página). La propia, con otra consulta o
    /// ancla, se queda; también about:, data: y blob:. http, https y mailto se abren afuera, salvo otra página del mismo
    /// origen que la propia (el servidor local), que se bloquea. javascript:, otros archivos y lo demás se bloquean.
    /// </summary>
    public static Navigation Navigate(string? target, Uri page)
    {
        if (string.IsNullOrWhiteSpace(target) || !Uri.TryCreate(target, UriKind.Absolute, out var uri)) return Navigation.Block;
        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is "about" or "data" or "blob") return Navigation.Page;
        if (scheme == page.Scheme.ToLowerInvariant())
        {
            if (Uri.Compare(uri, page, UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0)
                return Navigation.Page;
            if (Uri.Compare(uri, page, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0)
                return Navigation.Block;
        }
        return scheme is "http" or "https" or "mailto" ? Navigation.Outside : Navigation.Block;
    }
}
