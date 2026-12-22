using System.Globalization;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>
/// El alto de ventana que ve una página dentro de un marco que se ajusta a su contenido. Con el alto real, una página con
/// «min-height:100vh» mide lo que mide su marco y el marco mide lo que mide la página: crece sin parar o nunca vuelve a
/// encoger. Aquí «vh», el 100 % de html y window.innerHeight valen siempre lo mismo: el alto de un dispositivo.
/// </summary>
static class CanvasViewport
{
    /// <summary>El alto de una sección viva dentro de un documento.</summary>
    const int Section = 800;

    /// <summary>En la mesa, el alto según el ancho de la pantalla: los mismos de MINH (escritorio, tableta y móvil).</summary>
    static readonly (int MaxWidth, int Height)[] Devices = [(599, 844), (999, 1080)];

    static readonly Regex Styles = new(@"(?<open><style\b[^>]*>)(?<css>.*?)(?<close></style>)|(?<open>\sstyle\s*=\s*"")(?<css>[^""]*)(?<close>"")|(?<open>\sstyle\s*=\s*')(?<css>[^']*)(?<close>')",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    // Lo de url(…) (una fuente en base64 puede traer «8vh») y las condiciones de @media, donde no vale var(), quedan igual.
    static readonly Regex Units = new(@"url\([^)]*\)|@(?:media|container|import)\b[^{;]*|(?<![\w.#-])(?<n>[-+]?(?:\d+\.?\d*|\.\d+))[sdl]?vh\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex FullHeightRoot = new(@"(?:^|[\s,}>])(?:html|:root)\s*(?:,[^{}]*)?\{[^}]*(?<![\w-])(?:min-)?height\s*:\s*100%", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Lo que hace que una página dependa del alto de la ventana. Sin nada de esto, queda tal cual.</summary>
    static readonly Regex Uses = new(@"\d[sdl]?vh\b|innerHeight|clientHeight|height\s*:\s*100%", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly Regex Start = new(@"<head(?:\s[^>]*)?>|<html(?:\s[^>]*)?>|<!doctype[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>La página con su alto de ventana fijo. <paramref name="devices"/>: por el ancho de la pantalla (la mesa).</summary>
    public static string Fix(string html, bool devices)
    {
        if (!Uses.IsMatch(html)) return html;
        var page = Styles.Replace(html, m => m.Groups["open"].Value
            + Units.Replace(m.Groups["css"].Value, u => u.Groups["n"].Success ? $"calc({u.Groups["n"].Value} * var(--claupet-vh))" : u.Value)
            + m.Groups["close"].Value);

        var css = Rule(Section);
        var height = Section.ToString(CultureInfo.InvariantCulture);
        if (devices)
        {
            foreach (var (width, tall) in Devices.OrderByDescending(d => d.MaxWidth)) css += $"@media (max-width:{width}px){{{Rule(tall)}}}";
            height = string.Concat(Devices.Select(d => $"innerWidth<={d.MaxWidth}?{d.Height}:")) + height;
        }
        if (FullHeightRoot.IsMatch(html)) css += "html{height:calc(100 * var(--claupet-vh))!important}";
        var head = $"<style>{css}</style><script>(function(){{var o={{configurable:true,get:function(){{return {height}}}}};"
            + "Object.defineProperty(window,'innerHeight',o);Object.defineProperty(document.documentElement,'clientHeight',o)})()</script>";

        // Antes de los guiones de la página y después de su doctype (delante, el navegador la trataría como una página vieja).
        var at = 0;
        foreach (Match m in Start.Matches(page[..Math.Min(page.Length, 4000)]))
        {
            at = m.Index + m.Length;
            if (m.Value.StartsWith("<head", StringComparison.OrdinalIgnoreCase)) break;
        }
        return page.Insert(at, head);
    }

    static string Rule(int height) => string.Create(CultureInfo.InvariantCulture, $":root{{--claupet-vh:{height / 100.0}px}}");
}
