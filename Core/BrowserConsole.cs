using System.Globalization;
using System.Text;

namespace Claupet;

/// <summary>Qué tan grave es lo que dijo la consola de la página.</summary>
enum ConsoleLevel { Error, Warning }

/// <summary>
/// De dónde vino: console.error o console.warn, una excepción que nadie atrapó, una promesa rechazada sin manejar, una
/// petición que falló (4xx, 5xx o de red) o un aviso del propio navegador (una función obsoleta, una política).
/// </summary>
enum ConsoleKind { Console, Exception, Rejection, Request, Browser }

/// <summary>Qué se ve en la lista: solo los errores, solo las advertencias o todo.</summary>
enum ConsoleFilter { Errors, Warnings, All }

/// <summary>
/// Lo que dijo la consola de la página, ya limpio (BrowserConsole.Add): su texto, el archivo y la línea de donde salió, la
/// hora y cuántas veces seguidas se repitió. Todo viene de la página: es texto para leer, nunca algo que se ejecute.
/// </summary>
sealed record ConsoleEntry(ConsoleLevel Level, ConsoleKind Kind, string Message, string? Url, int? Line, DateTimeOffset Time, int Count = 1)
{
    /// <summary>«http://localhost:5173/src/main.ts:10», o null si no se sabe.</summary>
    public string? Source => Url is null ? null : Line is { } line ? $"{Url}:{line}" : Url;

    /// <summary>El archivo y la línea, corto: «main.ts:10» (la dirección completa va en Source).</summary>
    public string? ShortSource
    {
        get
        {
            if (Url is null) return null;
            var name = Url;
            if (Uri.TryCreate(Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "file")
            {
                var last = uri.Segments.Length > 0 ? Uri.UnescapeDataString(uri.Segments[^1]).TrimEnd('/') : "";
                name = last.Length > 0 ? last : uri.Authority.Length > 0 ? uri.Authority : uri.LocalPath;
            }
            return Line is { } line ? $"{name}:{line}" : name;
        }
    }

    /// <summary>Lo que dice su tipo: «console.error», «Excepción», «Petición»…</summary>
    public string KindLabel => Kind switch
    {
        ConsoleKind.Console => Level == ConsoleLevel.Error ? "console.error" : "console.warn",
        ConsoleKind.Exception => L.T("Excepción"),
        ConsoleKind.Rejection => L.T("Promesa rechazada"),
        ConsoleKind.Request => L.T("Petición"),
        _ => L.T("Aviso del navegador"),
    };

    public string LevelLabel => Level == ConsoleLevel.Error ? L.T("Error") : L.T("Advertencia");
}

/// <summary>
/// La consola de una pestaña del Navegador: los errores y las advertencias que deja la página (BrowserConsoleCapture los
/// lee de WebView2 o del script de macOS y Linux con BrowserConsoleEvents). Es aparte de la vista para que la usen también
/// las herramientas del agente, desde otro hilo: todo pasa por un candado y lo que se lee es una copia.
///
/// Límites, porque lo que llega es de la página: guarda los últimos Capacity, recorta cada mensaje a MessageMax, junta
/// los repetidos seguidos (con su cuenta, sin gastar cupo), acepta PerSecond nuevos por segundo y, antes de leer nada,
/// RawPerSecond (Admit): una página que manda cientos por segundo no traba la Console. Lo que se descarta se cuenta en
/// Dropped. Se limpia al navegar a otra página; con KeepOnReload, al recargar la misma se conserva.
/// </summary>
sealed class BrowserConsole
{
    /// <summary>Cuántos se guardan (los más viejos se van).</summary>
    public const int Capacity = 200;
    /// <summary>Lo más largo que se guarda de un mensaje y de una dirección.</summary>
    public const int MessageMax = 2000, UrlMax = 500;
    /// <summary>Cuántos nuevos se aceptan por segundo; los demás se descartan.</summary>
    public const int PerSecond = 50;
    /// <summary>Cuántos se leen por segundo (antes de saber qué son); los demás se descartan sin leerlos.</summary>
    public const int RawPerSecond = 500;
    /// <summary>Cuántos van, como mucho, a la caja de la sesión, y lo más largo de cada uno ahí.</summary>
    public const int SessionMax = 20, SessionMessageMax = 500;

    readonly Lock _lock = new();
    readonly List<ConsoleEntry> _entries = [];
    readonly Func<DateTimeOffset> _clock;
    /// <summary>El segundo que corre y cuántos van en él: los aceptados y los que llegaron.</summary>
    (DateTimeOffset Start, int Count) _accepted = (DateTimeOffset.MinValue, 0), _raw = (DateTimeOffset.MinValue, 0);
    int _dropped;
    bool _keep;

    public BrowserConsole(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.Now);

    /// <summary>Una copia de lo que hay, del más viejo al más nuevo.</summary>
    public IReadOnlyList<ConsoleEntry> Entries
    {
        get { lock (_lock) return _entries.ToArray(); }
    }

    /// <summary>Los errores y las advertencias que hay (contando las repeticiones).</summary>
    public int Errors => Total(ConsoleLevel.Error);
    public int Warnings => Total(ConsoleLevel.Warning);

    int Total(ConsoleLevel level)
    {
        long total = 0;
        lock (_lock)
            foreach (var e in _entries)
                if (e.Level == level) total += e.Count;
        return (int)Math.Min(int.MaxValue, total);
    }

    /// <summary>Los que se descartaron por llegar demasiados juntos (desde que se limpió).</summary>
    public int Dropped
    {
        get { lock (_lock) return _dropped; }
    }

    /// <summary>Al recargar la misma página no se limpia (al ir a otra, sí).</summary>
    public bool KeepOnReload
    {
        get { lock (_lock) return _keep; }
        set { lock (_lock) _keep = value; }
    }

    /// <summary>Cambió algo. Puede llegar muchas veces por segundo (la vista lo junta) y desde cualquier hilo.</summary>
    public event Action? Changed;

    /// <summary>La hora de ahora para los que llegan (en las pruebas, una fija).</summary>
    public DateTimeOffset Now => _clock();

    /// <summary>
    /// Antes de leer lo que llegó de la página: false si ya llegaron RawPerSecond en este segundo (se descarta sin leerlo
    /// y se cuenta en Dropped).
    /// </summary>
    public bool Admit()
    {
        lock (_lock)
        {
            if (Take(ref _raw, RawPerSecond)) return true;
            _dropped++;
        }
        Changed?.Invoke();
        return false;
    }

    /// <summary>Suma uno. false si se descartó por llegar demasiados en el mismo segundo.</summary>
    public bool Add(ConsoleEntry entry)
    {
        var clean = entry with
        {
            Message = Clean(entry.Message, MessageMax, multiline: true),
            Url = Clean(entry.Url, UrlMax, multiline: false) is { Length: > 0 } url ? url : null,
            Line = entry.Line is > 0 ? entry.Line : null,
            Count = 1,
        };
        var added = true;
        lock (_lock)
        {
            if (_entries.Count > 0 && Same(_entries[^1], clean))
            {
                var last = _entries[^1];
                _entries[^1] = last with { Count = last.Count == int.MaxValue ? last.Count : last.Count + 1, Time = clean.Time };
            }
            else if (!Take(ref _accepted, PerSecond))
            {
                _dropped++;
                added = false;
            }
            else
            {
                _entries.Add(clean);
                if (_entries.Count > Capacity) _entries.RemoveRange(0, _entries.Count - Capacity);
            }
        }
        Changed?.Invoke();
        return added;
    }

    /// <summary>El script de la página dice cuántos no mandó por llegar demasiados juntos.</summary>
    public void AddDropped(int count)
    {
        if (count <= 0) return;
        lock (_lock) _dropped = (int)Math.Min(int.MaxValue, (long)_dropped + count);
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_lock)
        {
            if (_entries.Count == 0 && _dropped == 0) return;
            _entries.Clear();
            _dropped = 0;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// La pestaña empieza a cargar next (estaba en current): se limpia. No si solo cambia el #fragmento (es el mismo
    /// documento), ni si es la misma página (recargar) con KeepOnReload.
    /// </summary>
    public void Navigating(Uri? current, Uri? next)
    {
        if (current is not null && next is not null && SamePage(current, next))
        {
            if (next.Fragment.Length > 0 && !string.Equals(current.AbsoluteUri, next.AbsoluteUri, StringComparison.Ordinal)) return;
            if (KeepOnReload) return;
        }
        Clear();
    }

    /// <summary>La misma página, sin contar el #fragmento.</summary>
    internal static bool SamePage(Uri a, Uri b) =>
        string.Equals(a.GetLeftPart(UriPartial.Query), b.GetLeftPart(UriPartial.Query), StringComparison.Ordinal);

    /// <summary>Lo que se ve con ese filtro (una copia).</summary>
    public IReadOnlyList<ConsoleEntry> Filter(ConsoleFilter filter)
    {
        lock (_lock)
            return filter switch
            {
                ConsoleFilter.Errors => _entries.Where(e => e.Level == ConsoleLevel.Error).ToArray(),
                ConsoleFilter.Warnings => _entries.Where(e => e.Level == ConsoleLevel.Warning).ToArray(),
                _ => _entries.ToArray(),
            };
    }

    /// <summary>Todo lo que se ve, como texto (Copiar): una línea por mensaje, con la hora, el tipo y de dónde salió.</summary>
    public static string ToText(IEnumerable<ConsoleEntry> entries)
    {
        var text = new StringBuilder();
        foreach (var e in entries)
        {
            text.Append(e.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)).Append(' ')
                .Append(e.LevelLabel).Append(" · ").Append(e.KindLabel);
            if (e.Count > 1) text.Append(" (×").Append(e.Count.ToString(CultureInfo.InvariantCulture)).Append(')');
            text.Append(": ").Append(e.Message);
            if (e.Source is { } source) text.Append(" (").Append(source).Append(')');
            text.Append('\n');
        }
        return text.ToString().TrimEnd('\n');
    }

    /// <summary>
    /// El resumen para la caja de la sesión de la Terminal («Pasar a la sesión»): qué se pasa, de qué página es y los
    /// mensajes (los primeros SessionMax, cada uno recortado) dentro de un bloque de texto, para que el agente los lea como
    /// datos de la página y no como un pedido. Las direcciones van sin usuario, ?consulta ni #fragmento (Bare), donde puede
    /// ir un token. La persona lo revisa antes de enviarlo.
    /// </summary>
    public static string ForSession(IReadOnlyList<ConsoleEntry> entries, Uri? page, ConsoleFilter filter)
    {
        var text = new StringBuilder();
        text.Append(filter switch
        {
            ConsoleFilter.Errors => L.T("Errores de la consola de la página:"),
            ConsoleFilter.Warnings => L.T("Advertencias de la consola de la página:"),
            _ => L.T("Errores y advertencias de la consola de la página:"),
        });
        if (page is not null) text.Append('\n').Append(L.T("Página: {0}", Fenced(page.IsAbsoluteUri ? Bare(page.AbsoluteUri) : page.ToString())));
        text.Append("\n```text\n");
        foreach (var e in entries.Take(SessionMax))
        {
            text.Append('[').Append(e.LevelLabel).Append(" · ").Append(e.KindLabel).Append("] ")
                .Append(Fenced(Clean(e.Message, SessionMessageMax, multiline: true)));
            if (e.Url is { } url)
                text.Append(" (").Append(Fenced(Bare(url)))
                    .Append(e.Line is { } line ? ":" + line.ToString(CultureInfo.InvariantCulture) : "").Append(')');
            if (e.Count > 1) text.Append(" ×").Append(e.Count.ToString(CultureInfo.InvariantCulture));
            text.Append('\n');
        }
        text.Append("```");
        if (entries.Count > SessionMax) text.Append('\n').Append(L.T("Y {0} más.", entries.Count - SessionMax));
        return text.ToString();
    }

    /// <summary>
    /// Una dirección web o de archivo sin lo que puede llevar datos de la sesión: el usuario y la clave, la ?consulta y el
    /// #fragmento. Lo demás (VM12, webpack-internal:///…) queda igual.
    /// </summary>
    public static string Bare(string url) =>
        // Con el esquema escrito: en macOS y Linux, «/src/main.ts» también se lee como un archivo.
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "file"
            && url.StartsWith(uri.Scheme + ":", StringComparison.OrdinalIgnoreCase)
            ? uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped)
            : url;

    /// <summary>Que el texto de la página no pueda cerrar el bloque (```) y escribir fuera de él.</summary>
    static string Fenced(string text) => text.Replace("```", "'''", StringComparison.Ordinal);

    static bool Same(ConsoleEntry a, ConsoleEntry b) =>
        a.Level == b.Level && a.Kind == b.Kind && a.Line == b.Line
        && string.Equals(a.Message, b.Message, StringComparison.Ordinal) && string.Equals(a.Url, b.Url, StringComparison.Ordinal);

    /// <summary>Cuenta uno en el segundo que corre; false si ya van max.</summary>
    bool Take(ref (DateTimeOffset Start, int Count) window, int max)
    {
        var now = _clock();
        if (now - window.Start >= TimeSpan.FromSeconds(1) || now < window.Start) window = (now, 0);
        if (window.Count >= max) return false;
        window.Count++;
        return true;
    }

    /// <summary>
    /// Lo que llega de la página, como texto limpio: sin caracteres de control (salvo saltos de línea y tabulaciones, si
    /// multiline) ni los que dan vuelta la dirección del texto (harían que se lea otra cosa), y recortado a max con «…».
    /// </summary>
    internal static string Clean(string? text, int max, bool multiline)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var input = text.Length > max * 2 ? text[..(max * 2)] : text;
        var clean = new StringBuilder(Math.Min(input.Length, max + 1));
        foreach (var c in input.ReplaceLineEndings("\n"))
        {
            if (c is '\n' or '\t') clean.Append(multiline ? c : ' ');
            else if (char.IsControl(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' or '\u200E' or '\u200F' or '\u061C')
                clean.Append(' ');
            else clean.Append(c);
        }
        var result = clean.ToString().Trim();
        if (result.Length <= max) return result;
        // Sin partir un carácter que ocupa dos (un emoji, un ideograma poco común).
        var cut = char.IsHighSurrogate(result[max - 1]) ? max - 1 : max;
        return result[..cut].TrimEnd() + "…";
    }
}
