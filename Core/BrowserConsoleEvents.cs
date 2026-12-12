using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Claupet;

/// <summary>
/// Lo que la página dice en su consola, leído de cada motor. En Windows llega por el protocolo de las herramientas de
/// desarrollo de WebView2 (no depende de la página y se ve desde el principio): Runtime.consoleAPICalled,
/// Runtime.exceptionThrown y Log.entryAdded (este trae las peticiones que fallan). En macOS y Linux, de un script que
/// se pone en la página (CaptureScript) y avisa por el puente de mensajes del control (invokeCSharpAction).
/// Todo lo que llega es de la página: se lee como datos y se convierte en texto, nunca se ejecuta.
/// </summary>
static class BrowserConsoleEvents
{
    public const string ConsoleApiCalled = "Runtime.consoleAPICalled", ExceptionThrown = "Runtime.exceptionThrown", LogEntryAdded = "Log.entryAdded";

    /// <summary>Los eventos del protocolo que se escuchan.</summary>
    public static readonly string[] DevToolsEvents = [ConsoleApiCalled, ExceptionThrown, LogEntryAdded];

    /// <summary>Lo más largo que se lee de un evento o de un mensaje del script (uno más largo se descarta sin leerlo).</summary>
    public const int DevToolsMax = 512 * 1024, ScriptMax = 64 * 1024;

    /// <summary>Cuántos argumentos de un console.error se leen.</summary>
    const int ArgumentsMax = 20;

    /// <summary>
    /// Un console.log, console.info o console.debug (Runtime.consoleAPICalled de otro tipo que error, warning o assert),
    /// mirado sin leer el JSON: una página que escribe mucho en su consola no gasta en leerse ni en el cupo por segundo.
    /// Si no tiene la forma de siempre ({"type":"…", primero), no se sabe y se lee entero.
    /// </summary>
    public static bool IsNoise(string method, string? json)
    {
        const string head = "{\"type\":\"";
        if (method != ConsoleApiCalled || json is null || !json.StartsWith(head, StringComparison.Ordinal)) return false;
        var end = json.IndexOf('"', head.Length);
        if (end < 0 || end - head.Length > 20) return false;
        return json.AsSpan(head.Length, end - head.Length) is not ("error" or "warning" or "assert");
    }

    /// <summary>
    /// Un evento del protocolo de las herramientas de desarrollo (su nombre y sus parámetros en JSON): el error o la
    /// advertencia que trae, o null si no es uno (un console.log, un aviso de información) o no se entiende.
    /// </summary>
    public static ConsoleEntry? FromDevTools(string method, string? json, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(json) || json.Length > DevToolsMax) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            return method switch
            {
                ConsoleApiCalled => ConsoleCall(root, now),
                ExceptionThrown => Exception(root, now),
                LogEntryAdded => LogEntry(root, now),
                _ => null,
            };
        }
        catch (JsonException) { return null; }
    }

    /// <summary>console.error, console.warn y console.assert (que falló); los demás (log, info, debug…) no cuentan.</summary>
    static ConsoleEntry? ConsoleCall(JsonElement root, DateTimeOffset now)
    {
        var type = String(root, "type");
        ConsoleLevel? level = type switch
        {
            "error" or "assert" => ConsoleLevel.Error,
            "warning" => ConsoleLevel.Warning,
            _ => null,
        };
        if (level is null) return null;
        var text = root.TryGetProperty("args", out var args) ? Arguments(args) : "";
        // Como lo dice Chrome: «Assertion failed: …».
        if (type == "assert") text = text.Length > 0 ? "Assertion failed: " + text : "Assertion failed";
        var (url, line) = Frame(root);
        return new ConsoleEntry(level.Value, ConsoleKind.Console, text, url, line, now);
    }

    /// <summary>Una excepción que nadie atrapó («Uncaught TypeError: …») o una promesa rechazada sin manejar («Uncaught (in promise) …»).</summary>
    static ConsoleEntry? Exception(JsonElement root, DateTimeOffset now)
    {
        if (!root.TryGetProperty("exceptionDetails", out var details) || details.ValueKind != JsonValueKind.Object) return null;
        var text = String(details, "text") ?? "Uncaught";
        if (details.TryGetProperty("exception", out var exception) && exception.ValueKind == JsonValueKind.Object && Remote(exception) is { Length: > 0 } thrown)
        {
            // Las versiones viejas ya ponen el mensaje en text («Uncaught TypeError: x»): no se repite.
            var first = thrown.Split('\n', 2)[0];
            text = text.Contains(first, StringComparison.Ordinal) ? text + (thrown.Length > first.Length ? thrown[first.Length..] : "") : text + " " + thrown;
        }
        var kind = text.Contains("(in promise)", StringComparison.Ordinal) ? ConsoleKind.Rejection : ConsoleKind.Exception;
        var url = String(details, "url") is { Length: > 0 } at ? at : null;
        int? line = url is not null && Number(details, "lineNumber") is { } zero ? zero + 1 : null;
        if (url is null) (url, line) = Frame(details);
        return new ConsoleEntry(ConsoleLevel.Error, kind, text, url, line, now);
    }

    /// <summary>
    /// Lo que dice el propio navegador: una petición que falló («Failed to load resource: … 404»), un bloqueo de CORS, una
    /// función obsoleta. Solo errores y advertencias.
    /// </summary>
    static ConsoleEntry? LogEntry(JsonElement root, DateTimeOffset now)
    {
        if (!root.TryGetProperty("entry", out var entry) || entry.ValueKind != JsonValueKind.Object) return null;
        ConsoleLevel? level = String(entry, "level") switch
        {
            "error" => ConsoleLevel.Error,
            "warning" => ConsoleLevel.Warning,
            _ => null,
        };
        if (level is null) return null;
        // Lo de console.* llega por Runtime (en algunas versiones también por aquí): no se cuenta dos veces.
        var source = String(entry, "source");
        if (source == "console-api") return null;
        var kind = source == "network" ? ConsoleKind.Request : ConsoleKind.Browser;
        var url = String(entry, "url") is { Length: > 0 } at ? at : null;
        int? line = url is not null && Number(entry, "lineNumber") is { } zero ? zero + 1 : null;
        if (url is null) (url, line) = Frame(entry);
        return new ConsoleEntry(level.Value, kind, String(entry, "text") ?? "", url, line, now);
    }

    /// <summary>El archivo y la línea (desde 1) del primer cuadro de su stackTrace, si lo trae.</summary>
    static (string? Url, int? Line) Frame(JsonElement owner)
    {
        if (!owner.TryGetProperty("stackTrace", out var stack) || stack.ValueKind != JsonValueKind.Object
            || !stack.TryGetProperty("callFrames", out var frames) || frames.ValueKind != JsonValueKind.Array) return (null, null);
        foreach (var frame in frames.EnumerateArray())
        {
            if (frame.ValueKind != JsonValueKind.Object || String(frame, "url") is not { Length: > 0 } url) continue;
            return (url, Number(frame, "lineNumber") is { } zero ? zero + 1 : null);
        }
        return (null, null);
    }

    /// <summary>
    /// Los argumentos de console.error como los muestra la consola: separados por un espacio y, si el primero es un texto
    /// con %s, %d, %i, %f, %o, %O o %c, con los siguientes puestos en su lugar (%c, el estilo, no se muestra).
    /// </summary>
    static string Arguments(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Array) return "";
        var list = args.EnumerateArray().Take(ArgumentsMax).ToList();
        if (list.Count == 0) return "";
        var parts = new List<string>();
        var next = 0;
        if (String(list[0], "type") == "string" && String(list[0], "value") is { } format && format.Contains('%'))
        {
            next = 1;
            var text = new StringBuilder();
            for (var i = 0; i < format.Length; i++)
            {
                if (format[i] != '%' || i + 1 >= format.Length)
                {
                    text.Append(format[i]);
                    continue;
                }
                var spec = format[i + 1];
                if (spec == '%')
                {
                    text.Append('%');
                    i++;
                }
                else if (spec is 's' or 'd' or 'i' or 'f' or 'o' or 'O' or 'c' && next < list.Count)
                {
                    if (spec != 'c') text.Append(Remote(list[next]));
                    next++;
                    i++;
                }
                else text.Append('%');
            }
            parts.Add(text.ToString());
        }
        for (var i = next; i < list.Count; i++) parts.Add(Remote(list[i]));
        return string.Join(" ", parts);
    }

    /// <summary>Un valor de la página (RemoteObject del protocolo) como lo escribe la consola.</summary>
    static string Remote(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return "";
        var description = String(value, "description");
        switch (String(value, "type"))
        {
            case "string":
                return String(value, "value") ?? "";
            case "undefined":
                return "undefined";
            case "number" or "boolean" or "bigint" or "symbol":
                return description ?? Raw(value, "value");
            case "function":
                return (description ?? "function").Split('\n', 2)[0];
            case "object":
                var subtype = String(value, "subtype");
                if (subtype == "null") return "null";
                if (subtype != "error" && value.TryGetProperty("preview", out var preview) && preview.ValueKind == JsonValueKind.Object)
                    return Preview(preview);
                return description ?? String(value, "className") ?? "Object";
            default:
                return description ?? Raw(value, "value");
        }
    }

    /// <summary>La vista previa de un objeto o una lista: «{a: 1, b: "x"}», «[1, 2, 3]» (con «…» si hay más).</summary>
    static string Preview(JsonElement preview)
    {
        var array = String(preview, "subtype") == "array";
        var items = new List<string>();
        if (preview.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Array)
            foreach (var p in properties.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object) continue;
                var shown = String(p, "type") == "string" ? "\"" + String(p, "value") + "\"" : String(p, "value") ?? String(p, "type") ?? "";
                items.Add(array ? shown : $"{String(p, "name")}: {shown}");
            }
        if (preview.TryGetProperty("overflow", out var overflow) && overflow.ValueKind == JsonValueKind.True) items.Add("…");
        return array ? "[" + string.Join(", ", items) + "]" : "{" + string.Join(", ", items) + "}";
    }

    static string? String(JsonElement owner, string name) =>
        owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static int? Number(JsonElement owner, string name) =>
        owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var number) && number is >= 0 and < int.MaxValue ? (int)number : null;

    static string Raw(JsonElement owner, string name) =>
        owner.TryGetProperty(name, out var value) ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.GetRawText() : "";

    // ── macOS y Linux: el script de la página ─────────────────────────────────────────────

    /// <summary>
    /// Un mensaje del script (CaptureScript) por el puente de mensajes: el error o la advertencia que trae, cuántos no
    /// mandó por llegar demasiados juntos (Dropped) o que empezó otro documento en el marco principal (Page: entonces la
    /// consola se limpia, como al navegar en Windows). La página puede llamar al puente por su cuenta y mandar cualquier
    /// cosa: lo que no tiene la forma esperada se descarta, y lo demás es texto, como lo que escribe en su consola (o, con
    /// Page, a lo sumo limpia su propia consola).
    /// </summary>
    public static (ConsoleEntry? Entry, int Dropped, Uri? Page) FromScript(string? body, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(body) || body.Length > ScriptMax) return (null, 0, null);
        try
        {
            // Cada motor lo entrega a su manera: el texto tal cual o el JSON de ese texto.
            for (var i = 0; i < 3; i++)
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.String)
                {
                    body = root.GetString() ?? "";
                    continue;
                }
                return root.ValueKind == JsonValueKind.Object && String(root, "claupet") == "console" ? Script(root, now) : (null, 0, null);
            }
        }
        catch (JsonException) { }
        return (null, 0, null);
    }

    /// <summary>
    /// Puede ser el aviso de otro documento («kind»:"page"), mirado sin leer el JSON: ese pasa aunque la página mande
    /// demasiados (si no, la consola de la página de antes quedaría en la nueva). Uno falso, a lo sumo, limpia la consola.
    /// </summary>
    public static bool MaybePage(string? body) =>
        body is { Length: < 4096 }
        && (body.Contains("\"kind\":\"page\"", StringComparison.Ordinal) || body.Contains("\\\"kind\\\":\\\"page\\\"", StringComparison.Ordinal));

    static (ConsoleEntry? Entry, int Dropped, Uri? Page) Script(JsonElement root, DateTimeOffset now)
    {
        var kind = String(root, "kind");
        if (kind == "dropped") return (null, Number(root, "count") is { } count and > 0 ? count : 0, null);
        if (kind == "page")
            return (null, 0, String(root, "url") is { } location && Uri.TryCreate(location, UriKind.Absolute, out var page)
                && page.Scheme is "http" or "https" or "file" ? page : null);
        ConsoleLevel? level = String(root, "level") switch
        {
            "error" => ConsoleLevel.Error,
            "warning" => ConsoleLevel.Warning,
            _ => null,
        };
        ConsoleKind? type = kind switch
        {
            "console" => ConsoleKind.Console,
            "exception" => ConsoleKind.Exception,
            "rejection" => ConsoleKind.Rejection,
            "request" => ConsoleKind.Request,
            _ => null,
        };
        if (level is null || type is null) return (null, 0, null);
        var text = String(root, "text") ?? "";
        var url = String(root, "url") is { Length: > 0 } at ? at : null;
        int? line = Number(root, "line") is > 0 and var n ? n : null;
        if (type == ConsoleKind.Request)
        {
            // «GET http://localhost:5173/api 404», o «… no se pudo cargar» si no hubo respuesta (sin red, CORS, un <img>). En
            // el texto, la dirección sin ?consulta (puede llevar un token); entera, en su origen.
            var method = Method(String(root, "method"));
            var status = Number(root, "status") ?? 0;
            var where = url is null ? "" : BrowserConsole.Bare(url);
            text = status > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{method} {where} {status}")
                : L.T("{0} {1}: no se pudo cargar", method, where) + (text.Length > 0 ? $" ({text})" : "");
            line = null;
        }
        return (new ConsoleEntry(level.Value, type.Value, text, url, line, now), 0, null);
    }

    /// <summary>El método de una petición (GET, POST…): solo letras, corto; si no, GET.</summary>
    static string Method(string? method) =>
        method is { Length: > 0 and <= 10 } m && m.All(char.IsAsciiLetter) ? m.ToUpperInvariant() : "GET";

    /// <summary>
    /// El script que se pone en la página en macOS y Linux: avisa que empezó un documento (de qué página es la consola que
    /// sigue), envuelve console.error y console.warn (que siguen haciendo lo suyo), escucha los errores sin atrapar, las
    /// promesas rechazadas sin manejar, los recursos que no cargan y las peticiones de fetch y XMLHttpRequest que fallan, y
    /// avisa por el puente del control (invokeCSharpAction). Se pone una sola vez por página aunque se pida de nuevo, solo en
    /// el marco principal, no cambia lo que la página recibe (fetch devuelve la misma respuesta o el mismo error) y manda
    /// como mucho 50 por segundo: de los demás solo dice cuántos fueron.
    /// </summary>
    public const string CaptureScript = """
        (function () {
          if (window.__claupetConsole) return;
          window.__claupetConsole = true;
          var start = 0, sent = 0, dropped = 0, MAX = 50;
          try { post({ claupet: 'console', kind: 'page', url: String(location.href) }); } catch (e) {}
          function post(m) {
            if (typeof invokeCSharpAction === 'function') invokeCSharpAction(JSON.stringify(m));
          }
          function send(m) {
            try {
              var now = Date.now();
              if (now - start >= 1000) {
                if (dropped > 0) { post({ claupet: 'console', kind: 'dropped', count: dropped }); dropped = 0; }
                start = now; sent = 0;
              }
              if (sent >= MAX) { dropped++; return; }
              sent++;
              m.claupet = 'console';
              post(m);
            } catch (e) {}
          }
          function text(a) {
            try {
              if (typeof a === 'string') return a;
              if (a instanceof Error) {
                var head = a.name + ': ' + a.message, stack = String(a.stack || '');
                return stack.indexOf(head) === 0 ? stack : head + (stack ? '\n' + stack : '');
              }
              if (a === undefined) return 'undefined';
              if (a === null) return 'null';
              if (typeof a === 'object') { var s = JSON.stringify(a); return s === undefined ? String(a) : s; }
              return String(a);
            } catch (e) { try { return String(a); } catch (e2) { return '?'; } }
          }
          function join(args) {
            var out = [];
            for (var i = 0; i < args.length && i < 20; i++) out.push(text(args[i]));
            return out.join(' ').slice(0, 4000);
          }
          function full(u) {
            try { return new URL(String(u), location.href).href; } catch (e) { return String(u); }
          }
          function where() {
            try {
              var m = /((?:https?|file):\/\/[^\s()]+?):(\d+)(?::\d+)?(?=[\s)]|$)/m.exec(String(new Error().stack || ''));
              return m ? { url: m[1], line: +m[2] } : {};
            } catch (e) { return {}; }
          }
          ['error', 'warn'].forEach(function (name) {
            var original = console[name];
            if (typeof original !== 'function') return;
            console[name] = function () {
              try { var w = where(); send({ kind: 'console', level: name === 'error' ? 'error' : 'warning', text: join(arguments), url: w.url, line: w.line }); } catch (e) {}
              return original.apply(this, arguments);
            };
          });
          window.addEventListener('error', function (e) {
            try {
              var t = e.target;
              if (t && t !== window && t.tagName) {
                send({ kind: 'request', level: 'error', status: 0, method: 'GET', url: String(t.currentSrc || t.src || t.href || ''), text: String(t.tagName).toLowerCase() });
                return;
              }
              send({ kind: 'exception', level: 'error', text: 'Uncaught ' + (e.error ? text(e.error) : String(e.message || '')), url: e.filename || '', line: e.lineno || 0 });
            } catch (x) {}
          }, true);
          window.addEventListener('unhandledrejection', function (e) {
            try { send({ kind: 'rejection', level: 'error', text: 'Uncaught (in promise) ' + text(e.reason) }); } catch (x) {}
          });
          if (typeof window.fetch === 'function') {
            var originalFetch = window.fetch;
            window.fetch = function (input, init) {
              var method = 'GET', url = '';
              try { method = String((init && init.method) || (input && input.method) || 'GET'); url = full((input && input.url) || input); } catch (e) {}
              return originalFetch.apply(this == null ? window : this, arguments).then(function (r) {
                try { if (r && r.status >= 400) send({ kind: 'request', level: 'error', status: r.status, method: method, url: r.url || url }); } catch (e) {}
                return r;
              }, function (err) {
                try { if (!err || err.name !== 'AbortError') send({ kind: 'request', level: 'error', status: 0, method: method, url: url, text: text(err) }); } catch (e) {}
                throw err;
              });
            };
          }
          if (window.XMLHttpRequest) {
            var proto = XMLHttpRequest.prototype, open = proto.open, sendRequest = proto.send;
            proto.open = function (method, url) {
              try { this.__claupet = { method: String(method || 'GET'), url: full(url) }; } catch (e) {}
              return open.apply(this, arguments);
            };
            proto.send = function () {
              try {
                var x = this, info = x.__claupet;
                if (info && !x.__claupetWatch) {
                  x.__claupetWatch = true;
                  x.addEventListener('load', function () { try { if (x.status >= 400) send({ kind: 'request', level: 'error', status: x.status, method: info.method, url: x.responseURL || info.url }); } catch (e) {} });
                  x.addEventListener('error', function () { send({ kind: 'request', level: 'error', status: 0, method: info.method, url: info.url }); });
                  x.addEventListener('timeout', function () { send({ kind: 'request', level: 'error', status: 0, method: info.method, url: info.url, text: 'timeout' }); });
                }
              } catch (e) {}
              return sendRequest.apply(this, arguments);
            };
          }
        })();
        """;
}
