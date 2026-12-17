using System.Text.Json;
using System.Text.Json.Serialization;

namespace Claupet;

/// <summary>
/// Los tipos de sección de un canvas. Cada uno es texto (lo que un modelo de cualquier proveedor sabe escribir y leer);
/// lo que cambia es cómo se muestra y cómo se exporta.
/// </summary>
static class CanvasKinds
{
    /// <summary>Markdown: texto con títulos, listas, tablas, enlaces.</summary>
    public const string Markdown = "markdown";
    /// <summary>Código en cualquier lenguaje (Language: «python», «csharp»…).</summary>
    public const string Code = "code";
    /// <summary>Una página o app en HTML (con su CSS y JavaScript): se ve en el navegador, aislada.</summary>
    public const string Html = "html";
    /// <summary>Un diagrama en texto (Language: «mermaid», por ahora el único que se dibuja).</summary>
    public const string Diagram = "diagram";
    /// <summary>Un gráfico vectorial (SVG).</summary>
    public const string Svg = "svg";
    /// <summary>Datos (Language: «json» o «csv»): tablas, configuraciones, resultados.</summary>
    public const string Data = "data";
    /// <summary>Una imagen: una URL https, una ruta de archivo o un «data:image/…;base64,…».</summary>
    public const string Image = "image";

    /// <summary>Un plan de proyecto (JSON con etapas, tareas e hitos, el formato de Core/Plan.cs): se ve como resumen, tablero y cronograma.</summary>
    public const string Plan = "plan";

    /// <summary>Una pizarra a mano alzada: la escena de Excalidraw en JSON (CanvasBoard), que dibujan la persona y los agentes.</summary>
    public const string Board = "board";

    /// <summary>
    /// Otro canvas dentro de este (una mesa de trabajo, una pizarra u otro documento), por referencia: el contenido es su
    /// id. Se ve como ese canvas y se abre entero desde aquí; lo que cambia allá se ve aquí.
    /// </summary>
    public const string Embed = "embed";

    public static readonly string[] All = [Markdown, Code, Html, Diagram, Svg, Data, Image, Plan, Board, Embed];

    public static bool IsValid(string? kind) => kind is not null && All.Contains(kind);

    /// <summary>El nombre que se muestra.</summary>
    public static string Label(string kind) => kind switch
    {
        Markdown => L.T("Texto"),
        Code => L.T("Código"),
        Html => "HTML",
        Diagram => L.T("Diagrama"),
        Svg => "SVG",
        Data => L.T("Datos"),
        Image => L.T("Imagen"),
        Plan => L.T("Plan"),
        Board => L.T("Pizarra"),
        Embed => L.T("Canvas insertado"),
        _ => kind,
    };
}

/// <summary>
/// Los tipos de canvas, que se eligen al crear uno (el «+» de la lista): cada uno se abre en su vista propia y se agrupa
/// aparte en la lista. Lo que se sume más adelante es un tipo más aquí.
/// </summary>
static class CanvasTypes
{
    /// <summary>Un documento de secciones (el canvas de siempre).</summary>
    public const string Document = "document";
    /// <summary>Una mesa de trabajo: pantallas HTML y SVG sobre una mesa que se mueve y se acerca.</summary>
    public const string Desk = "desk";
    /// <summary>Una pizarra a pantalla completa (una sola sección board).</summary>
    public const string Board = "board";

    /// <summary>En el orden en que se ofrecen y se agrupan.</summary>
    public static readonly string[] All = [Document, Desk, Board];

    public static bool IsValid(string? type) => type is not null && All.Contains(type);

    /// <summary>El tipo de un canvas: el de antes de que hubiera tipos es un documento.</summary>
    public static string Of(CanvasDoc doc) => IsValid(doc.Type) ? doc.Type! : Document;

    public static string Label(string type) => type switch
    {
        Desk => L.T("Mesa de trabajo"),
        Board => L.T("Pizarra"),
        _ => "Canvas",
    };

    /// <summary>El título de uno nuevo.</summary>
    public static string Untitled(string type) => type switch
    {
        Desk => L.T("Mesa sin título"),
        Board => L.T("Pizarra sin título"),
        _ => L.T("Canvas sin título"),
    };
}

/// <summary>Un bloque del canvas: un pedazo con su tipo, que se edita y se versiona por separado.</summary>
sealed class CanvasSection
{
    /// <summary>Corto y estable («s1», «s2»…): es lo que los modelos usan para decir qué sección cambian.</summary>
    public string Id { get; set; } = "";
    public string Kind { get; set; } = CanvasKinds.Markdown;
    public string? Language { get; set; }
    public string? Title { get; set; }
    public string Content { get; set; } = "";
    /// <summary>
    /// Solo en una pizarra: cómo se ve, como imagen PNG («data:image/png;base64,…»), para exportarla (HTML, PDF, Markdown,
    /// Word) y mostrarla donde no hay vista web, sin dibujarla otra vez. La hace la Console (la página de la pizarra); un
    /// cambio en Content sin vista nueva la borra, y la Console la rehace al mostrarla.
    /// </summary>
    public string? Preview { get; set; }
    /// <summary>Quién la cambió por última vez («user» es la persona; si no, el agente: «Claude Code», «Codex»…).</summary>
    public string? Author { get; set; }
    /// <summary>El modelo con que la cambió el agente («claude-opus-5-5»), si se sabe; null si fue la persona.</summary>
    public string? Model { get; set; }
    public DateTimeOffset Updated { get; set; }
}

/// <summary>Un comentario sobre una sección (o una respuesta a otro, con ParentId), de la persona o de un agente.</summary>
sealed class CanvasComment
{
    public string Id { get; set; } = "";
    public string SectionId { get; set; } = "";
    public string? ParentId { get; set; }
    /// <summary>El pedazo de texto al que se refiere, si es uno en particular.</summary>
    public string? Quote { get; set; }
    public string Text { get; set; } = "";
    public string? Author { get; set; }
    public DateTimeOffset Created { get; set; }
    public bool Resolved { get; set; }
}

/// <summary>Un cambio guardado: la versión a la que llevó, quién, cuándo y qué tocó.</summary>
sealed class CanvasChange
{
    public int Version { get; set; }
    public string? Author { get; set; }
    /// <summary>El modelo con que trabajaba el agente («claude-opus-5-5», «opencode/gpt-5.5»), si se sabe.</summary>
    public string? Model { get; set; }
    public DateTimeOffset Time { get; set; }
    public string Summary { get; set; } = "";
    public List<string> Sections { get; set; } = [];
    /// <summary>
    /// Un cambio de un agente en una pizarra que no cambió el dibujo (un diagrama Mermaid que espera, un error anotado,
    /// una explicación): no cuenta para «deshacer lo de la IA», que deshace su último cambio visible. Null si cambió algo.
    /// </summary>
    public bool? Unseen { get; set; }
}

/// <summary>
/// Un canvas: un documento vivo, hecho de secciones tipadas, que la persona y cualquier agente editan a la vez. Se
/// guarda como JSON (CanvasStore); cada cambio sube Version y deja una copia de la anterior en el historial.
/// </summary>
sealed class CanvasDoc
{
    /// <summary>La versión del formato del archivo (no la del contenido): para leer bien los de mañana.</summary>
    public int Format { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>Su tipo (CanvasTypes): mesa de trabajo o pizarra; null es un documento, como los de antes.</summary>
    public string? Type { get; set; }
    /// <summary>La carpeta del proyecto con el que se hizo, si se hizo desde uno.</summary>
    public string? Folder { get; set; }
    /// <summary>El plan al que está ligado (la ruta de un *.plan.json), si lo está: Proyectos muestra sus detalles.</summary>
    public string? Plan { get; set; }
    public DateTimeOffset Created { get; set; }
    public DateTimeOffset Updated { get; set; }
    public int Version { get; set; }
    public List<CanvasSection> Sections { get; set; } = [];
    public List<CanvasComment> Comments { get; set; } = [];
    /// <summary>Los últimos cambios (hasta MaxChanges), el más nuevo al final.</summary>
    public List<CanvasChange> Changes { get; set; } = [];

    public const int MaxChanges = 100;

    public CanvasSection? Section(string id) => Sections.FirstOrDefault(s => s.Id == id);

    public CanvasDoc Clone() => JsonSerializer.Deserialize<CanvasDoc>(JsonSerializer.Serialize(this, CanvasJson.Options), CanvasJson.Options)!;
}

static class CanvasJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    /// <summary>Quién es «user» al mostrarlo.</summary>
    public const string User = "user";

    public static string AuthorLabel(string? author) => author is null or User ? L.T("Usted") : author;

    /// <summary>El nombre del modelo: «claude-opus-5-5» → «Opus 5.5»; «opencode/gpt-5.5» → «gpt-5.5» (sin el proveedor).</summary>
    public static string ModelLabel(string model) =>
        Format.ModelChoice(model.LastIndexOf('/') is var slash and >= 0 && slash < model.Length - 1 ? model[(slash + 1)..] : model);

    /// <summary>Quién y con qué modelo, si se sabe: «Claude Code · Opus 5.5».</summary>
    public static string AuthorLabel(string? author, string? model) =>
        model is { Length: > 0 } && author is not (null or User) ? $"{AuthorLabel(author)} · {ModelLabel(model)}" : AuthorLabel(author);
}
