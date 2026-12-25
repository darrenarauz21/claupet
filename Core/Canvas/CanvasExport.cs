using System.Net;
using System.Text;
using System.Text.Json;
using Markdig;

namespace Claupet;

/// <summary>
/// Un canvas hacia afuera: para un modelo (ForAgent, con los ids de cada sección), Markdown, una página HTML que se abre
/// sola en cualquier navegador (con su HTML aislado y los diagramas dibujados) y el JSON tal cual.
/// </summary>
static class CanvasExport
{
    public static readonly string[] Formats = ["markdown", "html", "json", "pdf", "docx"];

    public static string Extension(string format) => format switch { "html" => ".html", "json" => ".json", "pdf" => ".pdf", "docx" => ".docx", _ => ".md" };

    /// <summary>PDF y Word son archivos, no texto: solo se guardan (Save), no se devuelven.</summary>
    public static bool IsFile(string format) => format is "pdf" or "docx";

    /// <summary>Guarda el canvas en ese formato (PDF con Edge o Chrome, Word con Open XML; los demás, como texto UTF-8).</summary>
    public static void Save(string format, CanvasDoc doc, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        switch (format)
        {
            case "pdf": CanvasPdf.Write(doc, path); break;
            case "docx": CanvasDocx.Write(doc, path); break;
            default: File.WriteAllText(path, To(format, doc), new UTF8Encoding(false)); break;
        }
    }

    public static string To(string format, CanvasDoc doc) => format switch
    {
        "html" => Html(doc),
        "json" => JsonSerializer.Serialize(doc, CanvasJson.Options),
        "markdown" or "md" => Markdown(doc),
        "pdf" or "docx" => throw new CanvasException(L.T("{0} se guarda como archivo: diga dónde (path).", format.ToUpperInvariant())),
        _ => throw new CanvasException(L.T("Formato «{0}» no válido; puede ser: {1}.", format, string.Join(", ", Formats))),
    };

    /// <summary>
    /// Lo que lee un modelo: cada sección entre etiquetas con su id, tipo y lenguaje, el contenido sin tocar, y los
    /// comentarios abiertos. Así puede citar el texto exacto en un «edit» y decir dónde insertar.
    /// </summary>
    public static string ForAgent(CanvasDoc doc)
    {
        var sb = new StringBuilder();
        sb.Append($"<canvas id=\"{doc.Id}\" version=\"{doc.Version}\" title=\"{Attr(doc.Title)}\" updated=\"{doc.Updated:O}\"");
        if (doc.Plan is { } plan) sb.Append($" plan=\"{Attr(plan)}\"");
        if (doc.Type is { } type) sb.Append($" type=\"{Attr(type)}\"");
        sb.Append(">\n");
        if (doc.Sections.Count == 0) sb.Append("(empty: add sections with canvas_edit op \"insert\")\n");
        foreach (var s in doc.Sections)
        {
            sb.Append($"<section id=\"{s.Id}\" kind=\"{s.Kind}\"");
            if (s.Language is { } lang) sb.Append($" language=\"{Attr(lang)}\"");
            if (s.Title is { } title) sb.Append($" title=\"{Attr(title)}\"");
            if (s.Author is { } author) sb.Append($" author=\"{Attr(author)}\"");
            sb.Append(">\n").Append(s.Content);
            if (!s.Content.EndsWith('\n')) sb.Append('\n');
            sb.Append("</section>\n");
        }
        var open = doc.Comments.Where(c => !c.Resolved).ToList();
        if (open.Count > 0)
        {
            sb.Append("<comments>\n");
            foreach (var c in open)
            {
                sb.Append($"<comment id=\"{c.Id}\" section=\"{c.SectionId}\" author=\"{Attr(CanvasJson.AuthorLabel(c.Author))}\"");
                if (c.ParentId is { } parent) sb.Append($" parent=\"{parent}\"");
                if (c.Quote is { } quote) sb.Append($" quote=\"{Attr(quote)}\"");
                sb.Append('>').Append(c.Text).Append("</comment>\n");
            }
            sb.Append("</comments>\n");
        }
        return sb.Append("</canvas>").ToString();
    }

    static string Attr(string value) => value.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace("\n", " ");

    public static string Markdown(CanvasDoc doc)
    {
        var sb = new StringBuilder($"# {doc.Title}\n\n");
        foreach (var s in doc.Sections)
        {
            if (s.Title is { } title && s.Kind != CanvasKinds.Markdown) sb.Append($"### {title}\n\n");
            sb.Append(s.Kind switch
            {
                CanvasKinds.Markdown => s.Content.TrimEnd(),
                CanvasKinds.Image => $"![{s.Title ?? ""}]({s.Content.Trim()})",
                CanvasKinds.Board when CanvasBoard.IsPreview(s.Preview) => $"![{s.Title ?? CanvasKinds.Label(s.Kind)}]({s.Preview})",
                CanvasKinds.Embed => "> " + EmbedMissing(s.Content),
                _ => Fence(FenceLanguage(s), s.Content),
            }).Append("\n\n");
        }
        return sb.ToString().TrimEnd() + "\n";
    }

    static string FenceLanguage(CanvasSection s) => s.Kind switch
    {
        CanvasKinds.Diagram => s.Language ?? "mermaid",
        CanvasKinds.Html => "html",
        CanvasKinds.Svg => "svg",
        CanvasKinds.Data => s.Language ?? "json",
        CanvasKinds.Plan or CanvasKinds.Board => "json",
        _ => s.Language ?? "",
    };

    /// <summary>Un bloque de código con una cerca más larga que cualquier racha de «`» de adentro.</summary>
    static string Fence(string language, string content)
    {
        var longest = 0;
        for (int i = 0, run = 0; i < content.Length; i++) longest = Math.Max(longest, run = content[i] == '`' ? run + 1 : 0);
        var fence = new string('`', Math.Max(3, longest + 1));
        return $"{fence}{language}\n{content.TrimEnd('\n')}\n{fence}";
    }

    static MarkdownPipeline? _pipeline;
    static MarkdownPipeline Pipeline => _pipeline ??= new MarkdownPipelineBuilder().UseAdvancedExtensions().DisableHtml().Build();

    /// <summary>
    /// Una página que se abre sola. El HTML y el SVG de las secciones van en un iframe aislado (sandbox: sin acceso a la
    /// página ni a los archivos), los diagramas Mermaid se dibujan con el script de la app, que va adentro (sin
    /// internet) solo si hay alguno, y el Markdown no deja pasar HTML crudo.
    /// </summary>
    /// <param name="print">Para el PDF: los diagramas en claro, como el papel, aunque el sistema esté en oscuro.</param>
    public static string Html(CanvasDoc doc, string? only = null, bool print = false) =>
        Html(doc, only is null ? doc.Sections : doc.Sections.Where(s => s.Id == only).ToList(), print, withTitle: true);

    /// <summary>La página de esas secciones; el título del canvas, solo si va (en el PDF, solo en la primera parte).</summary>
    public static string Html(CanvasDoc doc, IReadOnlyList<CanvasSection> sections, bool print, bool withTitle)
    {
        var body = new StringBuilder();
        var mermaid = false;
        var frames = false;
        foreach (var s in sections)
        {
            body.Append($"<section id=\"{s.Id}\" class=\"{s.Kind}\">");
            if (s.Title is { } title && s.Kind != CanvasKinds.Markdown) body.Append($"<h3>{E(title)}</h3>");
            switch (s.Kind)
            {
                case CanvasKinds.Markdown:
                    body.Append(Markdig.Markdown.ToHtml(s.Content, Pipeline));
                    break;
                case CanvasKinds.Html:
                case CanvasKinds.Svg:
                    body.Append($"<iframe sandbox=\"{Sandbox}\" srcdoc=\"{WebUtility.HtmlEncode(CanvasViewport.Fix(FramePage(s), devices: false) + FrameHeight)}\"></iframe>");
                    frames = true;
                    break;
                case CanvasKinds.Diagram when IsMermaid(s):
                    mermaid = true;
                    body.Append($"<pre class=\"mermaid\">{E(s.Content)}</pre>");
                    break;
                case CanvasKinds.Image:
                    var src = s.Content.Trim();
                    if (src.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || src.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        body.Append($"<img src=\"{WebUtility.HtmlEncode(src)}\" alt=\"{E(s.Title ?? "")}\">");
                    else if (File.Exists(src))
                        body.Append($"<img src=\"{WebUtility.HtmlEncode(new Uri(src).AbsoluteUri)}\" alt=\"{E(s.Title ?? "")}\">");
                    else body.Append($"<p class=\"missing\">{E(src)}</p>");
                    break;
                case CanvasKinds.Data when (s.Language ?? "").Equals("csv", StringComparison.OrdinalIgnoreCase):
                    body.Append(CsvTable(s.Content));
                    break;
                // La pizarra, como la imagen que dejó la Console; sin ella, un aviso (su JSON no le sirve a quien lee).
                case CanvasKinds.Board:
                    body.Append(CanvasBoard.IsPreview(s.Preview)
                        ? $"<img src=\"{s.Preview}\" alt=\"{E(s.Title ?? CanvasKinds.Label(s.Kind))}\">"
                        : $"<p class=\"missing\">{E(BoardWithoutPreview)}</p>");
                    break;
                // Lo insertado ya vino reemplazado (CanvasStore.Expanded): si queda, es que ese canvas ya no está.
                case CanvasKinds.Embed:
                    body.Append($"<p class=\"missing\">{E(EmbedMissing(s.Content))}</p>");
                    break;
                default:
                    body.Append($"<pre><code class=\"language-{E(FenceLanguage(s))}\">{E(s.Content)}</code></pre>");
                    break;
            }
            body.Append("</section>\n");
        }
        // deterministicIds: numera los diagramas uno por uno. Sin eso usa la hora, y en el PDF (el navegador imprime con el reloj
        // detenido) varios quedaban con el mismo id: se dibujaban uno sobre otro, diminutos.
        var script = mermaid
            ? MermaidInside() + "<script>mermaid.initialize({startOnLoad:true,securityLevel:'strict',deterministicIds:true,theme:" + (print ? "'default'" : "matchMedia('(prefers-color-scheme: dark)').matches?'dark':'default'") + "});</script>"
            : "";
        if (frames) script += FrameListener;
        return $$"""
            <!doctype html>
            <html lang="{{L.Language}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="generator" content="Claupet Canvas">
            <title>{{E(doc.Title)}}</title>
            {{Style}}
            </head>
            <body>
            {{(withTitle ? $"<h1>{E(doc.Title)}</h1>" : "")}}
            {{body}}{{script}}
            </body>
            </html>
            """;
    }

    static bool IsMermaid(CanvasSection s) =>
        s.Kind == CanvasKinds.Diagram && (s.Language ?? "mermaid").Equals("mermaid", StringComparison.OrdinalIgnoreCase);

    /// <summary>Su página HTML lleva Mermaid adentro: varios megas, que van a un archivo y nunca como respuesta a un agente.</summary>
    public static bool CarriesMermaid(CanvasDoc doc) => doc.Sections.Any(IsMermaid);

    /// <summary>
    /// El Mermaid de la app (el mismo de los diagramas vivos) para llevarlo dentro de la página, que se abre en cualquier
    /// lado y sin internet. Pesa varios megas. Con su licencia: quien comparte la página también lo reparte.
    /// </summary>
    static string MermaidInside() => $"<!-- Mermaid\n{Resource("canvas/mermaid-LICENSE").Trim()}\n-->\n<script>{Resource("canvas/" + MermaidFile)}</script>\n";

    static string Resource(string name)
    {
        using var stream = typeof(CanvasExport).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException(name);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Lo que se muestra de una pizarra que todavía no tiene imagen (la hace la Console al mostrarla). Donde este equipo no
    /// puede dibujarla (LiveIssues.Here), no se pide abrirla aquí.
    /// </summary>
    internal static string BoardWithoutPreview => BoardWithoutPreviewFor(LiveIssues.Here());

    internal static string BoardWithoutPreviewFor(LiveIssue here) => here switch
    {
        LiveIssue.OtherSystem => L.T("Pizarra sin imagen todavía: por ahora, su imagen se hace al abrirla en Claupet para Windows."),
        LiveIssue.NoWebView2 => L.T("Pizarra sin imagen todavía: su imagen se hace al abrirla en Claupet Canvas, que en este equipo necesita WebView2."),
        LiveIssue.NoEngine => L.T("Pizarra sin imagen todavía: su imagen se hace al abrirla en Claupet Canvas, que en este equipo necesita el motor web del sistema."),
        _ => L.T("Pizarra sin imagen todavía: ábrala en Claupet Canvas y vuelva a exportar."),
    };

    /// <summary>Lo que se muestra de un canvas insertado que ya no está.</summary>
    internal static string EmbedMissing(string id) => L.T("Aquí iba el canvas {0}, que ya no está.", id);

    /// <summary>Lo que puede el iframe de una sección: correr sus guiones, formularios, avisos y ventanas; nada de la página ni de los archivos.</summary>
    internal const string Sandbox = "allow-scripts allow-forms allow-modals allow-popups";

    /// <summary>El documento del iframe de una sección HTML o SVG (el SVG, en una página sin márgenes).</summary>
    internal static string FramePage(CanvasSection s) => s.Kind == CanvasKinds.Svg ? $"<!doctype html><body style=\"margin:0\">{s.Content}</body>" : s.Content;

    /// <summary>
    /// Una sección HTML o SVG para el PDF: su propia página, como la imprime el navegador (se reparte en hojas, con sus
    /// colores de fondo), en A4 como el resto del canvas.
    /// </summary>
    public static string PrintPage(CanvasSection s) => FramePage(s)
        + "<style>@page{size:A4}*{-webkit-print-color-adjust:exact;print-color-adjust:exact}h1,h2,h3,h4,h5,h6{break-after:avoid-page}"
        + (s.Kind == CanvasKinds.Svg ? "svg{max-width:100%;height:auto}" : "") + "</style>";

    /// <summary>
    /// Una sección HTML o SVG viva dentro de Claupet Canvas (CanvasLivePage, en Windows): la sección en el mismo iframe
    /// aislado de la exportación, que ocupa todo el alto, y un guion que le pasa a Claupet solo dos números: el alto del
    /// contenido y la rueda que la sección no usó, para que el canvas se siga desplazando con el mouse encima.
    /// </summary>
    public static string Live(CanvasSection s) => $$"""
        <!doctype html>
        <html>
        <head>
        <meta charset="utf-8">
        <meta name="generator" content="Claupet Canvas">
        <style>
        html,body{margin:0;height:100%;overflow:hidden;background:transparent}
        iframe{display:block;box-sizing:border-box;width:100%;height:100%;border:1px solid rgba(127,127,127,.25);border-radius:10px;background:#fff}
        </style>
        </head>
        <body>
        <iframe sandbox="{{Sandbox}}" srcdoc="{{WebUtility.HtmlEncode(CanvasViewport.Fix(FramePage(s), devices: false) + FrameHeight + FrameWheel)}}"></iframe>
        {{LiveRelay}}
        </body>
        </html>
        """;

    /// <summary>El archivo de Mermaid que va al lado de la página de un diagrama vivo (la app lo trae adentro).</summary>
    public const string MermaidFile = "mermaid.min.js";

    /// <summary>La carpeta de la pizarra (Excalidraw armado) al lado de las páginas vivas: la app la trae adentro (canvas/pizarra/…).</summary>
    public const string BoardFolder = "pizarra";

    /// <summary>
    /// La página de una pizarra viva dentro de Claupet Canvas (CanvasPane.Board): Excalidraw, que está en BoardFolder, servida
    /// desde un host virtual (no file://, para que sus fuentes y su exportación sean del mismo origen) y con una CSP que no
    /// la deja salir a internet. Lleva los colores del tema de la Console (su hoja, src/claupet.css, los usa) y el modo:
    /// dentro de un documento o a pantalla completa. No lleva la escena: Canvas se la manda por mensajes, así la página no
    /// cambia al dibujar. Sí lleva sus textos, ya traducidos (BoardTexts): la página no tiene los suyos. head en false: va
    /// insertada en un documento, donde la cabecera es la de Canvas (CanvasPane.Inserted), y la página no pone la suya.
    /// translate es para las pruebas (otro idioma sin cambiar el de la app); si no va, L.T.
    /// </summary>
    public static string LiveBoard(string language, CanvasDesk.Theme theme, string onAccent, bool full, bool head = true,
        Func<string, string>? translate = null)
    {
        // Los colores vienen de la app, pero igual se limpian: solo #hex o rgba(…) de números.
        static string Color(string value, string fallback) =>
            System.Text.RegularExpressions.Regex.IsMatch(value, @"^(#[0-9A-Fa-f]{6}|rgba\(\d{1,3},\d{1,3},\d{1,3},[0-9.]{1,5}\))$") ? value : fallback;
        var lang = new string(language.Where(char.IsAsciiLetter).Take(8).ToArray()) is { Length: > 0 } l ? l : "es";
        Func<string, string> t = translate ?? L.T;
        // Los textos van con <, > y & escapados (lo hace JsonSerializer): no cierran el guion.
        var cfg = JsonSerializer.Serialize(new { lang, theme = theme.Dark ? "dark" : "light", mode = full ? "full" : "inline", head = full || head, text = BoardTexts(t) });
        var vars = $"--cp-window:{Color(theme.Back, "#262624")};--cp-raised:{Color(theme.Raised, "#2F2F2C")};--cp-pill:{Color(theme.Pill, "#3A3A37")};"
            + $"--cp-line:{Color(theme.Line, "rgba(255,255,255,0.07)")};--cp-text:{Color(theme.Text, "#F5F4EF")};--cp-sec:{Color(theme.Secondary, "#BFBDB5")};"
            + $"--cp-ter:{Color(theme.Tertiary, "#9A988F")};--cp-accent:{Color(theme.Accent, "#D97757")};--cp-on-accent:{Color(onAccent, "#1E1E1C")}";
        return $$"""
            <!doctype html>
            <html lang="{{lang}}">
            <head>
            <meta charset="utf-8">
            <meta name="generator" content="Claupet Canvas">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; font-src 'self' data:; img-src 'self' data: blob:; connect-src 'self' data: blob:; worker-src 'self' blob:">
            <link rel="stylesheet" href="{{BoardFolder}}/pizarra.css">
            <style>:root{{{vars}}}</style>
            <script type="application/json" id="cfg">{{cfg}}</script>
            <script>window.EXCALIDRAW_ASSET_PATH = new URL("{{BoardFolder}}/", location.href).href; window.EXCALIDRAW_EXPORT_SOURCE = "claupet";</script>
            </head>
            <body>
            <div id="root"></div>
            <script src="{{BoardFolder}}/pizarra.js"></script>
            </body>
            </html>
            """;
    }

    /// <summary>
    /// Los textos de la página de la pizarra, traducidos con t (L.T en la app). Los que llevan {0}, {1}… los completa la
    /// página; los de «1 …» y «{0} …» son el singular y el plural. Los pedidos de «Explicar» y «Mejorar» van también en el
    /// idioma de la persona: el agente responde en el idioma del pedido, y lo que responde (los subtítulos de la
    /// explicación, que además se leen en voz alta) es para ella. Los nombres de las herramientas (board_present) no se
    /// traducen.
    /// </summary>
    public static Dictionary<string, object> BoardTexts(Func<string, string> t) => new()
    {
        ["board"] = t("Pizarra"), ["open"] = t("Abrir"), ["openTip"] = t("Verla a pantalla completa"), ["done"] = t("Hecho"),
        ["empty"] = t("Pizarra vacía"), ["start"] = t("Doble clic para empezar"), ["hint"] = t("Doble clic para dibujar"),
        ["tools"] = new Dictionary<string, string>
        {
            ["selection"] = t("Seleccionar"), ["hand"] = t("Mover la vista"), ["rectangle"] = t("Rectángulo"), ["ellipse"] = t("Elipse"),
            ["diamond"] = t("Rombo"), ["arrow"] = t("Flecha"), ["line"] = t("Línea"), ["freedraw"] = t("Lápiz"), ["text"] = t("Texto"),
            ["image"] = t("Imagen"), ["frame"] = t("Marco"), ["eraser"] = t("Borrador"), ["laser"] = t("Puntero láser"),
            ["style"] = t("Estilo: color, trazo y texto"), ["mermaid"] = t("Diagrama Mermaid"),
        },
        ["ask"] = t("Preguntar"), ["explain"] = t("Explicar"), ["improve"] = t("Mejorar"),
        ["explainPrompt"] = t("Explícame lo seleccionado paso a paso en la pizarra (board_present): qué es, cómo se relaciona con lo demás y qué le falta."),
        ["improvePrompt"] = t("Mejora lo seleccionado: ordénalo, alinéalo y hazlo más claro, sin cambiar lo que dice."),
        ["explainTip1"] = t("{0} la explica en 1 paso"), ["explainTipN"] = t("{0} la explica en {1} pasos"),
        ["of"] = t("{0} de {1}"), ["prev"] = t("Anterior") + " · ←", ["next"] = t("Siguiente") + " · →",
        ["pause"] = t("Pausar") + " · " + t("Espacio"), ["play"] = t("Seguir") + " · " + t("Espacio"), ["replay"] = t("Desde el comienzo"),
        ["mute"] = t("Sin voz"), ["unmute"] = t("Con voz"), ["exit"] = t("Salir de la explicación"),
        ["who"] = t("Trabajan en esta pizarra"), ["whoTip"] = t("A quién se le pide"), ["chooseAgents"] = t("Elegir agentes"), ["agents"] = t("{0} agentes"),
        ["newSession"] = t("Nueva sesión para esta pizarra"), ["permission"] = t("necesita su permiso"), ["answer"] = t("Responder"),
        ["thinking"] = t("pensando…"), ["stop"] = t("Detener"), ["close"] = t("Cerrar"),
        ["selectionTip"] = t("Va con el pedido: lo que tiene seleccionado en la pizarra"),
        ["elements1"] = t("1 elemento"), ["elementsN"] = t("{0} elementos"), ["here"] = t("Aquí"), ["zone"] = t("Zona"), ["point"] = t("Punto"),
        ["placeTip"] = t("Va con el pedido: dónde quiere que dibuje"), ["remove"] = t("Quitar"),
        ["pointTip"] = t("Señalar dónde (clic: un punto; arrastrar: una zona)"),
        ["pointHint"] = t("Haga clic en un punto o arrastre una zona · Esc para cancelar"),
        ["send"] = t("Enviar") + " · Enter", ["mic"] = t("Hablar"), ["micStop"] = t("Terminar"), ["listening"] = t("Escuchando…"),
        ["undo"] = t("Deshacer"), ["undoTip"] = t("Deshacer lo que hizo en este pedido"), ["undoMenu"] = t("Deshacer lo último de la IA"),
        ["theAi"] = t("la IA"), ["theAiStart"] = t("La IA"),
        ["undone"] = t("Se deshizo lo último de {0}: {1}."), ["nothingToUndo"] = t("No hay nada de la IA para deshacer aquí."),
        ["undoConflict1"] = t("{0} cambió {1} y uno se volvió a tocar después. ¿Qué se deshace?"),
        ["undoConflictN"] = t("{0} cambió {1} y {2} se volvieron a tocar después. ¿Qué se deshace?"),
        ["undoSafe"] = t("Solo lo demás"), ["undoAll"] = t("Todo"), ["cancel"] = t("Cancelar"),
        ["away"] = t("{0} dibuja allá"), ["awayTip"] = t("Llevar la vista allá"),
        ["tooBig"] = string.Format(System.Globalization.CultureInfo.CurrentCulture,t("La pizarra pasa de {0} MB y lo último no se guardó. Quite o achique imágenes."), CanvasEngine.MaxContent >> 20),
        ["notSaved"] = t("Lo último de la pizarra no se guardó: {0}"),
        // El cuadro para dibujar un diagrama Mermaid (y el aviso si el de un agente no se pudo dibujar).
        ["mermaidMenu"] = t("Insertar diagrama Mermaid"), ["mermaidTitle"] = t("Diagrama Mermaid"),
        ["mermaidPlaceholder"] = t("Pegue o escriba un diagrama Mermaid: flowchart, sequenceDiagram, classDiagram…"),
        ["mermaidPreview"] = t("Vista previa"), ["mermaidPreviewEmpty"] = t("La vista previa aparece aquí."),
        ["mermaidError"] = t("El diagrama tiene un error: {0}"), ["mermaidNothing"] = t("El diagrama no tiene nada que dibujar."),
        ["mermaidImage"] = t("Este tipo de diagrama entra como imagen, no como elementos editables."),
        ["mermaidPasted"] = t("Lo que pegó parece un diagrama Mermaid: puede insertarlo como elementos editables."),
        ["mermaidAsText"] = t("Pegar como texto"), ["mermaidInsert"] = t("Insertar"),
        ["mermaidAgentFailed"] = t("{0} no pudo dibujar su diagrama Mermaid: {1}"),
    };

    /// <summary>
    /// Un diagrama de Mermaid que el dibujo propio de Canvas no hace (secuencias, Gantt, clases, estados…), vivo dentro de
    /// Claupet Canvas: lo dibuja Mermaid, que está al lado de la página (MermaidFile), sin internet. El texto del diagrama
    /// es solo dato: va escapado en la página y en el guion, y Mermaid trabaja en modo estricto (sin HTML ni guiones en
    /// las etiquetas). Le pasa a Claupet el alto y la rueda, como las secciones HTML; si no lo puede dibujar, muestra el
    /// texto con el error.
    /// </summary>
    public static string LiveMermaid(CanvasSection s, bool dark, string text)
    {
        var source = s.Content.Trim();
        var js = (string value) => JsonSerializer.Serialize(value); // con <, > y & escapados: no cierra el guion
        return $$"""
            <!doctype html>
            <html>
            <head>
            <meta charset="utf-8">
            <meta name="generator" content="Claupet Canvas">
            <style>
            html,body{margin:0;background:transparent;overflow:hidden}
            body{box-sizing:border-box;padding:10px 6px;text-align:center;color:{{text}};font:13px "Segoe UI",system-ui,sans-serif}
            pre.mermaid{margin:0;background:none}
            svg{max-width:100%;height:auto}
            .note{text-align:left;margin:0 0 8px;color:#E07A6B}
            pre.source{text-align:left;margin:0;white-space:pre-wrap;font:12px Consolas,"Cascadia Mono",monospace;opacity:.85}
            </style>
            </head>
            <body>
            <pre class="mermaid">{{E(source)}}</pre>
            <script src="{{MermaidFile}}"></script>
            <script>(function(){var w=window.chrome&&chrome.webview;
            function size(){if(w)w.postMessage({h:Math.ceil(document.body.getBoundingClientRect().bottom)})}
            function fail(e){var n=document.createElement('p');n.className='note';n.textContent={{js(L.T("No se pudo dibujar el diagrama"))}}+(e&&e.message?': '+e.message:'.');
            var p=document.createElement('pre');p.className='source';p.textContent={{js(source)}};document.body.replaceChildren(n,p);size()}
            if(!window.mermaid){fail();return}
            mermaid.initialize({startOnLoad:false,securityLevel:'strict',theme:{{(dark ? "'dark'" : "'default'")}}});
            mermaid.run({querySelector:'pre.mermaid'}).then(size,fail);
            if(window.ResizeObserver)new ResizeObserver(size).observe(document.body);
            addEventListener('wheel',function(e){if(e.ctrlKey||!e.deltaY||!w)return;w.postMessage({w:e.deltaY*(e.deltaMode===1?40:e.deltaMode===2?800:1)})},{passive:true});
            })()</script>
            </body>
            </html>
            """;
    }

    /// <summary>
    /// Dentro del iframe de la sección viva: la rueda que no desplaza nada de la sección (ni un bloque con su barra ni la
    /// página) se le avisa a la página de afuera, en píxeles. Ctrl+rueda y lo que la sección ya atendió no se avisan.
    /// </summary>
    const string FrameWheel = "<script>(function(){function can(n,dy){for(var e=n&&n.nodeType===1?n:n&&n.parentElement;e;e=e.parentElement){"
        + "var o=getComputedStyle(e).overflowY,root=e===document.scrollingElement;"
        + "if((root?o!=='hidden':o==='auto'||o==='scroll'||o==='overlay')&&e.scrollHeight>e.clientHeight+1"
        + "&&(dy<0?e.scrollTop>0:Math.ceil(e.scrollTop+e.clientHeight)<e.scrollHeight))return true}return false}"
        + "addEventListener('wheel',function(e){if(e.ctrlKey||e.defaultPrevented||!e.deltaY||can(e.target,e.deltaY))return;"
        + "parent.postMessage({claupetWheel:e.deltaY*(e.deltaMode===1?40:e.deltaMode===2?800:1)},'*')},{passive:true})})()</script>";

    /// <summary>
    /// En la página de afuera de la sección viva: pasa a Claupet (chrome.webview) el alto y la rueda que manda su iframe,
    /// y nada más; mensajes de otro lado o que no son números no pasan.
    /// </summary>
    const string LiveRelay = "<script>(function(){var f=document.querySelector('iframe'),w=window.chrome&&chrome.webview;if(!w)return;"
        + "addEventListener('message',function(e){var d=e.data;if(e.source!==f.contentWindow||!d)return;"
        + "if(typeof d.claupetHeight==='number'&&isFinite(d.claupetHeight))w.postMessage({h:d.claupetHeight});"
        + "else if(typeof d.claupetWheel==='number'&&isFinite(d.claupetWheel))w.postMessage({w:d.claupetWheel})})})()</script>";

    /// <summary>
    /// Dentro de cada iframe: avisa a la página su alto (el del contenido), para que el marco mida eso y no deje un hueco
    /// (ni en pantalla ni en el PDF). El iframe sigue aislado: solo manda un número.
    /// </summary>
    internal const string FrameHeight = "<script>(function(){function h(){var b=document.body;if(!b)return;var m=parseFloat(getComputedStyle(b).marginBottom)||0;"
        + "parent.postMessage({claupetHeight:Math.ceil(b.getBoundingClientRect().bottom+m)},'*')}addEventListener('load',h);"
        + "if(window.ResizeObserver)addEventListener('DOMContentLoaded',function(){new ResizeObserver(h).observe(document.body)})})()</script>";

    const string FrameListener = "<script>addEventListener('message',function(e){var n=e.data&&e.data.claupetHeight;if(typeof n!=='number')return;"
        + "for(var f of document.querySelectorAll('iframe'))if(f.contentWindow===e.source){f.style.height=Math.max(40,Math.min(n+2,4000))+'px';break}})</script>";

    const string Style = """
        <style>
        :root{color-scheme:light dark;--bg:#F8F6F1;--fg:#1F1E1D;--muted:#6B6963;--line:#14000000;--code:#ECE9E1}
        @media (prefers-color-scheme: dark){:root{--bg:#262624;--fg:#F5F4EF;--muted:#9A988F;--code:#2F2F2C}}
        body{background:var(--bg);color:var(--fg);font:16px/1.6 "Segoe UI",system-ui,-apple-system,sans-serif;max-width:860px;margin:0 auto;padding:40px 24px}
        h1{font-size:2em;margin:0 0 .6em}section{margin:0 0 28px}h3{font-size:1em;color:var(--muted);margin:0 0 8px}
        pre{background:var(--code);padding:14px 16px;border-radius:10px;overflow:auto;font:13.5px/1.5 "Cascadia Mono",Consolas,monospace}
        code{font-family:"Cascadia Mono",Consolas,monospace}p code{background:var(--code);padding:1px 5px;border-radius:5px}
        iframe{display:block;box-sizing:border-box;width:100%;height:420px;border:1px solid rgba(127,127,127,.25);border-radius:10px;background:#fff}
        img{max-width:100%;border-radius:10px}table{border-collapse:collapse}td,th{border:1px solid rgba(127,127,127,.3);padding:6px 10px}
        pre.mermaid{background:none;text-align:center}blockquote{margin:0 0 1em;padding:2px 0 2px 14px;border-left:3px solid #D97757;color:var(--muted)}.missing{color:var(--muted)}
        @page{size:A4;margin:18mm 16mm}
        @media print{:root{--bg:#fff;--fg:#1F1E1D;--muted:#6B6963;--code:#F1EEE6}body{max-width:none;padding:0;font-size:11.5pt}
        *{-webkit-print-color-adjust:exact;print-color-adjust:exact}section:last-of-type{margin-bottom:0}iframe{margin-bottom:-4px}
        h1,h2,h3,h4,h5{break-after:avoid-page}tr,img,blockquote,pre.mermaid{break-inside:avoid}pre{white-space:pre-wrap;overflow:visible}h1{font-size:22pt}}
        </style>
        """;

    static string CsvTable(string csv)
    {
        var sb = new StringBuilder("<table>");
        var first = true;
        foreach (var line in csv.ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0).Take(2000))
        {
            var tag = first ? "th" : "td";
            sb.Append("<tr>");
            foreach (var cell in SplitCsv(line)) sb.Append($"<{tag}>{E(cell)}</{tag}>");
            sb.Append("</tr>");
            first = false;
        }
        return sb.Append("</table>").ToString();
    }

    /// <summary>Una línea de CSV en celdas (con comillas para las que llevan comas).</summary>
    public static List<string> SplitCsv(string line)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { cells.Add(cell.ToString()); cell.Clear(); }
            else cell.Append(c);
        }
        cells.Add(cell.ToString());
        return cells;
    }

    static string E(string text) => WebUtility.HtmlEncode(text);
}
