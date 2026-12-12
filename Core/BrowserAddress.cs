using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>Por qué lo escrito en la barra del Navegador no se abre.</summary>
enum AddressProblem { None, Empty, NotAnAddress, Scheme }

/// <summary>Lo que se va a abrir (Address) o por qué no (Problem).</summary>
readonly record struct AddressInput(Uri? Address, AddressProblem Problem);

/// <summary>Por qué no se pudo cargar una página del Navegador.</summary>
enum BrowserFailure { NoServer, CannotConnect, NotFound, Timeout, Certificate, Closed, Other }

/// <summary>
/// Las direcciones del Navegador de la Console: qué abre lo que se escribe en su barra («localhost:5173» va con http://; lo
/// que no parece dirección no se manda a un buscador), cuáles son locales (las de un servidor de desarrollo, que se abren
/// dentro de Claupet) y cómo se muestran.
/// </summary>
static partial class BrowserAddress
{
    /// <summary>Lo que se puede abrir: la web y los archivos del equipo (un sitio armado, un informe).</summary>
    static readonly string[] Schemes = ["http", "https", "file"];

    /// <summary>Un esquema escrito sin «//» («mailto:», «javascript:»); «localhost:5173» no lo es (después del «:» va el puerto).</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]*:(?!\d)")]
    private static partial Regex SchemeOnly();

    /// <summary>Un nombre de equipo de internet: partes de letras, cifras y guiones separadas por puntos, y al final letras.</summary>
    [GeneratedRegex(@"^(?:[A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z][A-Za-z0-9\-]*[A-Za-z0-9]$")]
    private static partial Regex DomainName();

    /// <summary>Un nombre sin puntos (el de un equipo de la red: «miservidor»), que solo vale con su puerto.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9\-]{0,61}[A-Za-z0-9])?$")]
    private static partial Regex PlainName();

    /// <summary>
    /// Lo que abre lo escrito en la barra. Con http://, https:// o file:// va tal cual; una ruta absoluta, como archivo;
    /// localhost, una IP o un equipo con su puerto, con http://; un dominio («ejemplo.com/docs»), con https://. Con espacios,
    /// sin punto ni puerto u otro esquema («mailto:», «javascript:»): no se abre y se dice por qué.
    /// </summary>
    public static AddressInput Parse(string? text)
    {
        var input = (text ?? "").Trim();
        if (input.Length == 0) return new(null, AddressProblem.Empty);
        var scheme = input.IndexOf("://", StringComparison.Ordinal);
        if (scheme > 0 && !input[..scheme].Contains('/'))
        {
            if (!Schemes.Contains(input[..scheme].ToLowerInvariant())) return new(null, AddressProblem.Scheme);
            if (input.Any(char.IsWhiteSpace) && !input.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return new(null, AddressProblem.NotAnAddress);
            return Uri.TryCreate(input, UriKind.Absolute, out var full) && (full.IsFile || full.Host.Length > 0)
                ? new(full, AddressProblem.None)
                : new(null, AddressProblem.NotAnAddress);
        }
        if (IsAbsolutePath(input))
            return Uri.TryCreate(input, UriKind.Absolute, out var file) && file.IsFile ? new(file, AddressProblem.None) : new(null, AddressProblem.NotAnAddress);
        if (input.Any(char.IsWhiteSpace)) return new(null, AddressProblem.NotAnAddress);
        if (SchemeOnly().IsMatch(input)) return new(null, AddressProblem.Scheme);

        var (host, port) = HostOf(input);
        if (host.Length == 0) return new(null, AddressProblem.NotAnAddress);
        string? prefix = null;
        if (IsLocalHost(host) || IpOf(host) is not null) prefix = "http://";
        else if (DomainName().IsMatch(host)) prefix = port ? "http://" : "https://";
        else if (port && PlainName().IsMatch(host)) prefix = "http://";
        if (prefix is null) return new(null, AddressProblem.NotAnAddress);
        return Uri.TryCreate(prefix + input, UriKind.Absolute, out var web) && web.Host.Length > 0
            ? new(web, AddressProblem.None)
            : new(null, AddressProblem.NotAnAddress);
    }

    /// <summary>Una ruta completa del equipo: «C:\…» o «\\servidor\…» en Windows, «/…» en los demás.</summary>
    static bool IsAbsolutePath(string input)
    {
        if (input.Length >= 3 && char.IsAsciiLetter(input[0]) && input[1] == ':' && input[2] is '\\' or '/') return true;
        if (input.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        return !OperatingSystem.IsWindows() && input.StartsWith('/');
    }

    /// <summary>El nombre del equipo (sin corchetes, en minúsculas) y si trae puerto, de algo como «localhost:5173/login».</summary>
    static (string Host, bool Port) HostOf(string input)
    {
        var end = input.IndexOfAny(['/', '?', '#']);
        var authority = end < 0 ? input : input[..end];
        if (authority.Contains('@')) return ("", false); // «usuario@equipo»: no se adivina
        if (authority.StartsWith('['))
        {
            var close = authority.IndexOf(']');
            if (close < 0) return ("", false);
            var rest = authority[(close + 1)..];
            if (rest.Length > 0 && !(rest[0] == ':' && rest.Length > 1 && rest[1..].All(char.IsAsciiDigit))) return ("", false);
            return (authority[1..close].ToLowerInvariant(), rest.Length > 0);
        }
        var colon = authority.LastIndexOf(':');
        if (colon < 0) return (authority.ToLowerInvariant(), false);
        var digits = authority[(colon + 1)..];
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit)) return ("", false);
        return (authority[..colon].ToLowerInvariant(), true);
    }

    /// <summary>
    /// ¿Es una dirección de este equipo? localhost (y *.localhost), 127.x.x.x, ::1 y las de «todas las interfaces» (0.0.0.0 y
    /// ::), que es donde escuchan los servidores de desarrollo.
    /// </summary>
    public static bool IsLocalHost(string? host)
    {
        if (string.IsNullOrEmpty(host)) return false;
        var name = host.Trim('[', ']').ToLowerInvariant();
        if (name is "localhost" || name.EndsWith(".localhost", StringComparison.Ordinal)) return true;
        return IpOf(name) is { } ip && (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any));
    }

    /// <summary>
    /// La IP escrita completa: cuatro números con puntos o una IPv6 (con «:»). «123» o «1.2» no lo son, aunque .NET los
    /// acepte (formas viejas que nadie escribe en una barra).
    /// </summary>
    static IPAddress? IpOf(string host)
    {
        var name = host.Trim('[', ']');
        if (!name.Contains(':') && name.Split('.').Length != 4) return null;
        return IPAddress.TryParse(name, out var ip) ? ip : null;
    }

    /// <summary>¿Es una página web (http o https) de este equipo? Esas se abren en el Navegador de Claupet.</summary>
    public static bool IsLocal(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && IsLocalHost(uri.DnsSafeHost);

    /// <summary>
    /// Los puertos de las páginas web de este equipo entre esas direcciones (las de las pestañas del Navegador): 5173 de
    /// «http://localhost:5173/login», 80 de «http://127.0.0.1/». Las de otros equipos y los archivos no cuentan.
    /// </summary>
    public static IReadOnlySet<int> LocalPorts(IEnumerable<Uri?> addresses)
    {
        var ports = new HashSet<int>();
        foreach (var url in addresses)
            if (url is { IsAbsoluteUri: true } && url.Scheme is "http" or "https" && IsLocalHost(url.DnsSafeHost) && url.Port > 0) ports.Add(url.Port);
        return ports;
    }

    /// <summary>
    /// La dirección que se carga: «0.0.0.0» y «::» (donde escucha el servidor) no se pueden visitar en todos los motores; se
    /// abre localhost, que es el mismo equipo.
    /// </summary>
    public static Uri ForLoading(Uri url)
    {
        if (url.Scheme is not ("http" or "https")) return url;
        var host = url.DnsSafeHost.Trim('[', ']');
        if (host is not ("0.0.0.0" or "::")) return url;
        return new UriBuilder(url) { Host = "localhost" }.Uri;
    }

    /// <summary>La dirección corta para leer: «localhost:5173/login» (sin http:// ni la barra final); un archivo, su ruta.</summary>
    public static string Short(Uri url)
    {
        if (url.IsFile) return url.LocalPath;
        if (url.Scheme is not ("http" or "https")) return url.ToString();
        var rest = url.PathAndQuery == "/" ? "" : Uri.UnescapeDataString(url.PathAndQuery);
        return url.Authority + rest + url.Fragment;
    }

    /// <summary>
    /// Lo que devolvió un script de la página: cada motor lo entrega a su manera (WebView2, como JSON; WebKit, el texto; a
    /// veces el JSON de un JSON). Se desenvuelve hasta llegar a una lista de textos; null si no lo es.
    /// </summary>
    public static IReadOnlyList<string>? ScriptValues(string? raw)
    {
        for (var i = 0; i < 3 && raw is not null; i++)
        {
            try
            {
                using var json = JsonDocument.Parse(raw);
                var root = json.RootElement;
                if (root.ValueKind == JsonValueKind.String)
                {
                    raw = root.GetString();
                    continue;
                }
                if (root.ValueKind != JsonValueKind.Array) return null;
                return root.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.ToString()).ToList();
            }
            catch (JsonException) { return null; }
        }
        return null;
    }

    /// <summary>
    /// El servidor de una dirección, para los avisos: «127.0.0.1:60360» o «ejemplo.com», sin la ruta, la ?consulta ni el
    /// #fragmento (pueden llevar un token o datos de la sesión). Un archivo, su ruta. La barra sí muestra la dirección entera.
    /// </summary>
    public static string Server(Uri url) =>
        url.IsFile ? url.LocalPath
        : url.Authority.Length > 0 ? url.Authority
        : url.Scheme;

    /// <summary>Por qué no se cargó, en una frase para la persona: con el servidor (Server), nunca con la dirección entera.</summary>
    public static string Describe(BrowserFailure failure, Uri? address) => Describe(failure, address is null ? "" : Server(address));

    static string Describe(BrowserFailure failure, string host) => failure switch
    {
        BrowserFailure.NoServer => L.T("Nada responde en {0}. ¿Está corriendo el servidor?", host),
        BrowserFailure.CannotConnect => L.T("No se pudo conectar con {0}.", host),
        BrowserFailure.NotFound => L.T("No se encontró {0}. Revise la dirección.", host),
        BrowserFailure.Timeout => L.T("{0} tardó demasiado en responder.", host),
        BrowserFailure.Certificate => L.T("El certificado de {0} no es válido.", host),
        BrowserFailure.Closed => L.T("La página se cerró de golpe."),
        _ => L.T("No se pudo cargar la página."),
    };

    /// <summary>
    /// ¿Algo escucha en el puerto de esa dirección local? true: sí; false: nada (la conexión se rechaza); null: no se sabe
    /// (tardó más de timeout) o no es local, y entonces se deja probar al motor. Así un servidor apagado se dice en todos
    /// los sistemas, también donde el motor no avisa que falló. Nunca pregunta al DNS ni se conecta a otro equipo: solo a
    /// las direcciones de este (localhost va a 127.0.0.1 y ::1).
    /// </summary>
    public static async Task<bool?> ListensAsync(Uri url, TimeSpan timeout, CancellationToken cancel = default)
    {
        if (!IsLocal(url.AbsoluteUri) || LoopbackOf(url.DnsSafeHost) is not { Length: > 0 } addresses) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        // Las dos a la vez (localhost puede escuchar solo en una): basta con que una conteste.
        var tries = addresses.Select(address => ConnectAsync(new IPEndPoint(address, url.Port), limit.Token)).ToList();
        var unknown = false;
        while (tries.Count > 0)
        {
            var done = await Task.WhenAny(tries);
            tries.Remove(done);
            switch (await done)
            {
                case true:
                    limit.Cancel();
                    return true;
                case null:
                    unknown = true;
                    break;
            }
        }
        return unknown ? null : false;
    }

    /// <summary>
    /// Las direcciones de este equipo de ese nombre, sin pasar por el DNS: localhost (y *.localhost), 127.x.x.x y ::1; las de
    /// «todas las interfaces» (0.0.0.0 y ::) van a su loopback. Vacío si no es de este equipo.
    /// </summary>
    internal static IPAddress[] LoopbackOf(string? host)
    {
        var name = (host ?? "").Trim('[', ']').ToLowerInvariant();
        if (name is "localhost" || name.EndsWith(".localhost", StringComparison.Ordinal)) return [IPAddress.Loopback, IPAddress.IPv6Loopback];
        if (IpOf(name) is not { } ip) return [];
        if (ip.Equals(IPAddress.Any)) return [IPAddress.Loopback];
        if (ip.Equals(IPAddress.IPv6Any)) return [IPAddress.IPv6Loopback];
        return IPAddress.IsLoopback(ip) ? [ip] : [];
    }

    /// <summary>true: se conectó; false: se rechazó (o el sistema no tiene esa familia, como IPv6); null: se acabó el tiempo.</summary>
    static async Task<bool?> ConnectAsync(IPEndPoint endpoint, CancellationToken cancel)
    {
        try
        {
            using var socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(endpoint, cancel);
            return true;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { return false; }
    }

    /// <summary>Un file:// de otro equipo (\\servidor\carpeta, file://servidor/…): abrirlo hace que Windows se presente ante él.</summary>
    public static bool IsRemoteFile(Uri url) => url.IsFile && (url.IsUnc || url.Host.Length > 0);

    /// <summary>
    /// Si el Navegador puede cargar ese archivo. asked: el que pidió la persona (en la barra, la página recordada o
    /// Reintentar), que se abre siempre, también si es de otro equipo; current: la página que se ve. Si no lo pidió ella,
    /// solo cuando la página de ahora ya es un archivo de este equipo y el nuevo también: una página web no abre archivos
    /// del equipo (window.open, una redirección), y uno de otro equipo haría que Windows se presente ante ese servidor.
    /// </summary>
    public static bool MayOpenFile(Uri file, Uri? asked, Uri? current)
    {
        if (!file.IsFile) return false;
        if (asked is not null && string.Equals(asked.AbsoluteUri, file.AbsoluteUri, StringComparison.OrdinalIgnoreCase)) return true;
        return !IsRemoteFile(file) && current is { IsFile: true } && !IsRemoteFile(current);
    }

    /// <summary>
    /// Lo que se recuerda de una página (la que se ofrece la próxima vez): solo las de este equipo (locales o archivos de
    /// aquí), sin usuario ni clave y sin lo que va después de la ruta (?consulta y #fragmento, que pueden llevar datos de la
    /// sesión). null: no se recuerda.
    /// </summary>
    public static string? ToRemember(Uri url)
    {
        if (!(IsLocal(url.AbsoluteUri) || (url.IsFile && !IsRemoteFile(url)))) return null;
        if (url.IsFile || url.UserInfo.Length == 0) return url.GetLeftPart(UriPartial.Path);
        return new UriBuilder(url) { UserName = "", Password = "", Query = "", Fragment = "" }.Uri.GetLeftPart(UriPartial.Path);
    }
}
