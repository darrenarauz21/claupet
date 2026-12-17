using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>
/// Los elementos de una pizarra, para que varios (la persona y uno o más agentes) la cambien a la vez sin pisarse: cada
/// elemento tiene su id y su versión (como en Excalidraw), y se une elemento por elemento, gana la versión más nueva. Aquí
/// también se arman los elementos que pide un agente con piezas simples (una caja que dice algo, una flecha de una a
/// otra): la página los completa al cargarlos (restoreElements) y los dibuja.
/// </summary>
static class CanvasBoardScene
{
    /// <summary>Quién hizo o cambió por última vez un elemento (en su customData): un agente; sin esto, la persona.</summary>
    public const string AuthorKey = "claupetAuthor";

    static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static JsonObject Parse(string content) =>
        JsonNode.Parse(CanvasBoard.Normalize(content)) as JsonObject ?? throw new CanvasException("bad board");

    static JsonArray Elements(JsonObject scene) => scene["elements"] as JsonArray ?? (JsonArray)(scene["elements"] = new JsonArray());

    static string? IdOf(JsonNode? e) => e is JsonObject o && o["id"] is JsonValue v && v.TryGetValue<string>(out var id) ? id : null;

    static long Num(JsonObject e, string name) => e[name] is JsonValue v && v.TryGetValue<double>(out var d) ? (long)d : 0;

    static bool Deleted(JsonObject e) => e["isDeleted"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>Si a es más nuevo que b: más versión; con la misma, el de versionNonce menor (como Excalidraw).</summary>
    static bool Newer(JsonObject a, JsonObject b) =>
        Num(a, "version") > Num(b, "version") || (Num(a, "version") == Num(b, "version") && Num(a, "versionNonce") < Num(b, "versionNonce"));

    /// <summary>
    /// Une dos escenas de la misma pizarra: la guardada y la que llega (de la página o de un agente). De cada elemento queda
    /// la versión más nueva; los que solo están en una se suman. El estado (fondo, cuadrícula) es el de la que llega, y las
    /// imágenes, las de las dos.
    /// </summary>
    public static string Merge(string stored, string incoming)
    {
        var a = Parse(stored);
        var b = Parse(incoming);
        var byId = new Dictionary<string, JsonObject>();
        var order = new List<string>();
        foreach (var e in Elements(a).OfType<JsonObject>())
            if (IdOf(e) is { } id && byId.TryAdd(id, e)) order.Add(id);
        foreach (var e in Elements(b).OfType<JsonObject>())
        {
            if (IdOf(e) is not { } id) continue;
            if (!byId.TryGetValue(id, out var have)) { byId[id] = e; order.Add(id); }
            else if (Newer(e, have)) byId[id] = e;
        }
        // El orden (de abajo hacia arriba) es el de su índice fraccional, si lo tienen; los que no, al final.
        var sorted = order.Select((id, i) => (Element: byId[id], i))
            .OrderBy(x => x.Element["index"] is JsonValue v && v.TryGetValue<string>(out var s) ? 0 : 1)
            .ThenBy(x => x.Element["index"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "", StringComparer.Ordinal)
            .ThenBy(x => x.i)
            .Select(x => x.Element.DeepClone()).ToArray();
        var result = (JsonObject)b.DeepClone();
        result["elements"] = new JsonArray(sorted);
        // La explicación por pasos y los diagramas Mermaid que esperan no los conoce Excalidraw: la página no los devuelve,
        // así que quedan los guardados.
        if (!result.ContainsKey(StepsKey) && a[StepsKey] is { } steps) result[StepsKey] = steps.DeepClone();
        if (!result.ContainsKey(DiagramsKey) && a[DiagramsKey] is { } diagrams) result[DiagramsKey] = diagrams.DeepClone();
        var files = new JsonObject();
        foreach (var source in new[] { a, b })
            if (source["files"] is JsonObject f)
                foreach (var (key, value) in f) files[key] = value?.DeepClone();
        result["files"] = files;
        return result.ToJsonString(Compact);
    }

    /// <summary>Los agentes que dibujaron algo que se ve en la pizarra (sin repetir).</summary>
    public static IReadOnlyList<string> Authors(string content)
    {
        try
        {
            return [.. Elements(Parse(content)).OfType<JsonObject>().Where(e => !Deleted(e))
                .Select(e => e["customData"]?[AuthorKey] is JsonValue v && v.TryGetValue<string>(out var a) ? a : null).OfType<string>().Distinct()];
        }
        catch (Exception ex) when (ex is JsonException or CanvasException) { return []; }
    }

    /// <summary>Si dos escenas tienen los mismos elementos en la misma versión (aunque el JSON esté escrito distinto).</summary>
    public static bool SameElements(string a, string b)
    {
        static HashSet<(string, long, long)> Of(string content) =>
            [.. Elements(Parse(content)).OfType<JsonObject>().Where(e => IdOf(e) is not null).Select(e => (IdOf(e)!, Num(e, "version"), Num(e, "versionNonce")))];
        return Of(a).SetEquals(Of(b));
    }

    // ── Lo que pide un agente ────────────────────────────────────────────────────────────

    /// <summary>Una pieza que pide un agente: lo mínimo, el resto lo pone Excalidraw.</summary>
    public sealed record Piece(
        string Type, string? Id = null, double? X = null, double? Y = null, double? Width = null, double? Height = null,
        string? Text = null, string? From = null, string? To = null, string? Color = null, string? Fill = null,
        double? FontSize = null, string? Style = null, string? Device = null);

    /// <summary>
    /// Un cambio de un agente sobre un elemento que ya está. Confirmed: la persona aceptó en la conversación que se toque
    /// algo suyo; sin eso, lo de ella no se cambia (Edit).
    /// </summary>
    public sealed record Change(
        string Id, double? X = null, double? Y = null, double? Width = null, double? Height = null, string? Text = null,
        string? Color = null, string? Fill = null, bool Delete = false, bool Confirmed = false);

    /// <summary>Si un elemento es de la persona: lo dibujó en la página (sin claupetAuthor) o lleva su autor.</summary>
    static bool ByPerson(JsonObject e) =>
        !(e["customData"] is JsonObject data && data[AuthorKey] is JsonValue v && v.TryGetValue<string>(out var who) && who != CanvasJson.User);

    static readonly string[] Shapes = ["rectangle", "ellipse", "diamond"];
    public static readonly string[] Types = ["rectangle", "ellipse", "diamond", "text", "arrow", "line", "frame"];

    /// <summary>Los colores con nombre (los de Excalidraw), para el trazo y para el relleno; o un #rrggbb.</summary>
    static string? Stroke(string? color) => color?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "black" or "negro" => "#1e1e1e",
        "red" or "rojo" => "#e03131",
        "green" or "verde" => "#2f9e44",
        "blue" or "azul" => "#1971c2",
        "orange" or "naranja" => "#f08c00",
        "violet" or "purple" or "violeta" => "#6741d9",
        "gray" or "grey" or "gris" => "#868e96",
        var c when System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9a-f]{6}$") => c,
        _ => throw new CanvasException($"Color «{color}» no válido: black, red, green, blue, orange, violet, gray o #rrggbb."),
    };

    static string? Background(string? fill) => fill?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "none" or "transparent" => "transparent",
        "red" or "rojo" => "#ffc9c9",
        "green" or "verde" => "#b2f2bb",
        "blue" or "azul" => "#a5d8ff",
        "orange" or "naranja" or "yellow" or "amarillo" => "#ffec99",
        "violet" or "purple" or "violeta" => "#d0bfff",
        "gray" or "grey" or "gris" => "#e9ecef",
        var c => Stroke(c),
    };

    static int Random32() => RandomNumberGenerator.GetInt32(int.MaxValue);

    static string NewId(HashSet<string> taken)
    {
        while (true)
        {
            var id = "ai" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
            if (taken.Add(id)) return id;
        }
    }

    static JsonObject Base(string type, string id, double x, double y, double w, double h, string author, long now) => new()
    {
        ["id"] = id, ["type"] = type, ["x"] = Math.Round(x, 1), ["y"] = Math.Round(y, 1), ["width"] = Math.Round(w, 1), ["height"] = Math.Round(h, 1),
        ["angle"] = 0, ["strokeColor"] = "#1e1e1e", ["backgroundColor"] = "transparent", ["fillStyle"] = "solid", ["strokeWidth"] = 2,
        ["strokeStyle"] = "solid", ["roughness"] = 1, ["opacity"] = 100, ["groupIds"] = new JsonArray(), ["frameId"] = null,
        ["roundness"] = type == "rectangle" ? new JsonObject { ["type"] = 3 } : null, ["seed"] = Random32(), ["version"] = 1,
        ["versionNonce"] = Random32(), ["isDeleted"] = false, ["boundElements"] = new JsonArray(), ["updated"] = now, ["link"] = null,
        ["locked"] = false, ["customData"] = new JsonObject { [AuthorKey] = author },
    };

    static JsonObject TextElement(string id, string text, double x, double y, double size, string? container, string author, long now)
    {
        var lines = text.Replace("\r", "").Split('\n');
        var width = Math.Max(10, lines.Max(l => l.Length) * size * 0.6);
        var height = lines.Length * size * 1.25;
        var e = Base("text", id, x, y, width, height, author, now);
        e["roundness"] = null;
        e["text"] = text;
        e["originalText"] = text;
        e["fontSize"] = size;
        e["fontFamily"] = 5; // Excalifont, la letra a mano de Excalidraw
        e["textAlign"] = container is null ? "left" : "center";
        e["verticalAlign"] = container is null ? "top" : "middle";
        e["containerId"] = container;
        e["lineHeight"] = 1.25;
        e["autoResize"] = true;
        return e;
    }

    /// <summary>La caja de un elemento (x, y, ancho, alto), para acomodar y para las flechas.</summary>
    static (double X, double Y, double W, double H) Box(JsonObject e) =>
        (e["x"]!.GetValue<double>(), e["y"]!.GetValue<double>(), Math.Abs(e["width"]!.GetValue<double>()), Math.Abs(e["height"]!.GetValue<double>()));

    /// <summary>Dónde corta el borde de la caja la línea que sale de su centro hacia (tx, ty).</summary>
    static (double X, double Y) Edge((double X, double Y, double W, double H) b, double tx, double ty, double gap = 8)
    {
        double cx = b.X + b.W / 2, cy = b.Y + b.H / 2, dx = tx - cx, dy = ty - cy;
        if (Math.Abs(dx) < 0.001 && Math.Abs(dy) < 0.001) return (cx, cy);
        var sx = Math.Abs(dx) < 0.001 ? double.MaxValue : (b.W / 2 + gap) / Math.Abs(dx);
        var sy = Math.Abs(dy) < 0.001 ? double.MaxValue : (b.H / 2 + gap) / Math.Abs(dy);
        var s = Math.Min(sx, sy);
        return (cx + dx * s, cy + dy * s);
    }

    /// <summary>
    /// Suma las piezas de un agente a la pizarra y devuelve la escena nueva y los ids de lo que hizo. Lo que no dice dónde,
    /// va en area (la zona o el punto que señaló la persona: en filas dentro de ella), junto a near (a la derecha) o a la
    /// derecha de todo lo que hay, en fila.
    /// </summary>
    public static (string Content, IReadOnlyList<string> Ids) Draw(string content, IReadOnlyList<Piece> pieces, string author, string? near = null,
        (double X, double Y, double W, double H)? area = null)
    {
        if (pieces.Count == 0) throw new CanvasException("elements está vacío.");
        if (pieces.Count > 200) throw new CanvasException("Hasta 200 elementos por vez.");
        var scene = Parse(content);
        var elements = Elements(scene);
        var live = elements.OfType<JsonObject>().Where(e => !Deleted(e)).ToList();
        var taken = new HashSet<string>(elements.Select(IdOf).OfType<string>());
        var byId = live.Where(e => IdOf(e) is not null).ToDictionary(e => IdOf(e)!);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // Dónde empieza lo que no trae lugar.
        var pad = area is { W: > 0 } ? 16.0 : 0;
        var (cursorX, cursorY) = Origin(live, byId, near, area);

        var row = 0.0; // lo más alto de la fila que se está armando
        var created = new List<string>();
        var arrows = new List<(Piece Piece, JsonObject Arrow)>();
        foreach (var piece in pieces)
        {
            var type = piece.Type.Trim().ToLowerInvariant();
            if (!Types.Contains(type)) throw new CanvasException($"Tipo «{piece.Type}» no válido; puede ser: {string.Join(", ", Types)}.");
            var id = piece.Id is { Length: > 0 } wanted ? wanted : NewId(taken);
            if (piece.Id is { Length: > 0 } && !taken.Add(id)) throw new CanvasException($"Ya hay un elemento {id}: use board_edit para cambiarlo.");
            if (id.Length > 64 || id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))) throw new CanvasException($"Id «{id}» no válido (letras, números, - y _).");
            var size = Math.Clamp(piece.FontSize ?? 20, 8, 120);
            if (type is "arrow" or "line" && (piece.From is not null || piece.To is not null))
            {
                // Se termina cuando ya están las piezas de este mismo pedido (puede unir dos nuevas).
                var arrow = Base(type, id, 0, 0, 0, 0, author, now);
                arrows.Add((piece, arrow));
                elements.Add(arrow);
                created.Add(id);
                continue;
            }
            var (w, h) = type switch
            {
                "text" => (0.0, 0.0),
                "frame" => piece.Device?.ToLowerInvariant() switch { "mobile" => (390.0, 844.0), "tablet" => (834.0, 1194.0), "desktop" => (1440.0, 900.0), _ => (400.0, 300.0) },
                "ellipse" => (160.0, 100.0),
                "diamond" => (170.0, 120.0),
                "arrow" or "line" => (160.0, 0.0),
                _ => (180.0, 80.0),
            };
            w = piece.Width ?? w;
            h = piece.Height ?? h;
            var placed = piece.X is null || piece.Y is null;
            // En una zona: si no cabe en la fila, va a la siguiente.
            if (placed && near is null && area is { W: > 0 } bounds && cursorX > bounds.X + pad && cursorX + w > bounds.X + bounds.W - pad)
            {
                cursorX = bounds.X + pad;
                cursorY += row + 40;
                row = 0;
            }
            var x = piece.X ?? cursorX;
            var y = piece.Y ?? cursorY;
            JsonObject element;
            if (type == "text")
            {
                element = TextElement(id, piece.Text ?? "", x, y, size, null, author, now);
                if (Stroke(piece.Color) is { } c) element["strokeColor"] = c;
            }
            else
            {
                element = Base(type, id, x, y, w, h, author, now);
                if (type is "arrow" or "line")
                {
                    element["points"] = new JsonArray(new JsonArray(0, 0), new JsonArray(Math.Round(w, 1), Math.Round(h, 1)));
                    element["roundness"] = new JsonObject { ["type"] = 2 };
                    element["startArrowhead"] = null;
                    element["endArrowhead"] = type == "arrow" ? "arrow" : null;
                }
                if (type == "frame") element["name"] = piece.Text ?? (piece.Device is null ? null : piece.Device);
                if (Stroke(piece.Color) is { } c) element["strokeColor"] = c;
                if (Background(piece.Fill) is { } f) element["backgroundColor"] = f;
                if (piece.Style is "dashed" or "dotted") element["strokeStyle"] = piece.Style;
            }
            elements.Add(element);
            created.Add(id);
            byId[id] = element;
            // Un texto dentro de la forma: su etiqueta, centrada.
            if (Shapes.Contains(type) && piece.Text is { Length: > 0 } label)
            {
                var textId = NewId(taken);
                var text = TextElement(textId, label, x, y, size, id, author, now);
                ((JsonArray)element["boundElements"]!).Add(new JsonObject { ["type"] = "text", ["id"] = textId });
                elements.Add(text);
            }
            if (placed)
            {
                var b = type == "text" ? Box(element) : (x, y, w, h);
                cursorX = b.Item1 + b.Item3 + 60;
                row = Math.Max(row, b.Item4);
            }
        }

        // Las flechas de una pieza a otra: del borde de una al de la otra, unidas a las dos.
        foreach (var (piece, arrow) in arrows)
        {
            JsonObject? from = piece.From is null ? null : byId.GetValueOrDefault(piece.From) ?? throw new CanvasException($"No hay un elemento {piece.From} (from).");
            JsonObject? to = piece.To is null ? null : byId.GetValueOrDefault(piece.To) ?? throw new CanvasException($"No hay un elemento {piece.To} (to).");
            var fb = from is null ? ((double X, double Y, double W, double H)?)null : Box(from);
            var tb = to is null ? ((double X, double Y, double W, double H)?)null : Box(to);
            (double X, double Y) target(double ox, double oy) => tb is { } t ? Edge(t, ox, oy) : (ox + 160, oy);
            (double X, double Y) start, end;
            if (fb is { } f && tb is { } t2)
            {
                start = Edge(f, t2.X + t2.W / 2, t2.Y + t2.H / 2);
                end = Edge(t2, f.X + f.W / 2, f.Y + f.H / 2);
            }
            else if (fb is { } f2) { start = Edge(f2, f2.X + f2.W + 200, f2.Y + f2.H / 2); end = (start.X + 160, start.Y); }
            else { end = target(cursorX, cursorY); start = (end.X - 160, end.Y); }
            arrow["x"] = Math.Round(start.X, 1);
            arrow["y"] = Math.Round(start.Y, 1);
            var dx = Math.Round(end.X - start.X, 1);
            var dy = Math.Round(end.Y - start.Y, 1);
            arrow["width"] = Math.Abs(dx);
            arrow["height"] = Math.Abs(dy);
            arrow["points"] = new JsonArray(new JsonArray(0, 0), new JsonArray(dx, dy));
            arrow["roundness"] = new JsonObject { ["type"] = 2 };
            arrow["startArrowhead"] = null;
            arrow["endArrowhead"] = arrow["type"]!.GetValue<string>() == "arrow" ? "arrow" : null;
            if (Stroke(piece.Color) is { } c) arrow["strokeColor"] = c;
            if (piece.Style is "dashed" or "dotted") arrow["strokeStyle"] = piece.Style;
            var id = IdOf(arrow)!;
            if (from is not null)
            {
                arrow["startBinding"] = new JsonObject { ["elementId"] = IdOf(from), ["focus"] = 0, ["gap"] = 8 };
                Bound(from).Add(new JsonObject { ["type"] = "arrow", ["id"] = id });
            }
            if (to is not null)
            {
                arrow["endBinding"] = new JsonObject { ["elementId"] = IdOf(to), ["focus"] = 0, ["gap"] = 8 };
                Bound(to).Add(new JsonObject { ["type"] = "arrow", ["id"] = id });
            }
            if (piece.Text is { Length: > 0 } label)
            {
                var textId = NewId(taken);
                elements.Add(TextElement(textId, label, start.X + dx / 2, start.Y + dy / 2, Math.Clamp(piece.FontSize ?? 16, 8, 120), id, author, now));
                ((JsonArray)arrow["boundElements"]!).Add(new JsonObject { ["type"] = "text", ["id"] = textId });
            }
        }
        return (scene.ToJsonString(Compact), created);
    }

    /// <summary>
    /// Dónde empieza lo que un agente dibuja sin decir dónde: en area (con aire adentro si es una zona; desde ahí si es un
    /// punto), a la derecha de near o a la derecha de todo lo que hay.
    /// </summary>
    static (double X, double Y) Origin(List<JsonObject> live, Dictionary<string, JsonObject> byId, string? near, (double X, double Y, double W, double H)? area)
    {
        var pad = area is { W: > 0 } ? 16.0 : 0;
        if (area is { } zone && near is null) return (zone.X + pad, zone.Y + pad);
        if (near is not null)
        {
            if (!byId.TryGetValue(near, out var anchor)) throw new CanvasException($"No hay un elemento {near} en la pizarra.");
            var b = Box(anchor);
            return (b.X + b.W + 80, b.Y);
        }
        if (live.Count > 0)
        {
            var boxes = live.Where(e => e["containerId"] is null || e["containerId"]!.GetValueKind() == JsonValueKind.Null).Select(Box).ToList();
            return (boxes.Max(b => b.X + b.W) + 100, boxes.Min(b => b.Y));
        }
        return (100, 100);
    }

    static JsonArray Bound(JsonObject e) => e["boundElements"] as JsonArray ?? (JsonArray)(e["boundElements"] = new JsonArray());

    // ── Diagramas Mermaid de un agente ───────────────────────────────────────────────────
    //
    // El conversor de Mermaid vive en la página de la pizarra (JavaScript), no aquí. Lo que pide un agente queda en la
    // escena, esperando (DiagramsKey); la Console, cuando tiene esa pizarra abierta, se lo da a la página, que lo convierte,
    // y lo pone en la pizarra como un cambio del agente (PlaceDiagram) o anota el error (FailDiagram). Así se dibuja aunque
    // la persona abra la pizarra después.

    /// <summary>Dónde esperan los diagramas Mermaid de los agentes dentro de la escena (Merge los conserva).</summary>
    public const string DiagramsKey = "claupetMermaid";

    /// <summary>La marca, en el customData de cada elemento que salió de un diagrama, con el id del diagrama.</summary>
    public const string DiagramKey = "claupetDiagram";

    /// <summary>Lo más largo que puede ser un diagrama Mermaid.</summary>
    public const int MaxDiagram = 20_000;

    /// <summary>Un diagrama que espera: su id, el texto, quién lo pidió (y con qué modelo), dónde va y el error, si falló.</summary>
    public sealed record Diagram(string Id, string Code, string By, string? Model, string? Near, (double X, double Y, double W, double H)? Area, string? Error);

    /// <summary>Cómo va un diagrama: esperando, con error o dibujado (Ids: lo que se ve de él, sin las etiquetas).</summary>
    public sealed record DiagramStatus(bool Pending, string? Error, IReadOnlyList<string> Ids);

    static JsonArray DiagramList(JsonObject scene) => scene[DiagramsKey] as JsonArray ?? (JsonArray)(scene[DiagramsKey] = new JsonArray());

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static Diagram? DiagramOf(JsonNode? node)
    {
        if (node is not JsonObject o || Str(o["id"]) is not { } id || Str(o["code"]) is not { } code) return null;
        (double, double, double, double)? area = o["area"] is JsonObject a && a["x"] is JsonValue ax && ax.TryGetValue<double>(out var x)
            && a["y"] is JsonValue ay && ay.TryGetValue<double>(out var y)
            ? (x, y, a["width"] is JsonValue aw && aw.TryGetValue<double>(out var w) ? w : 0, a["height"] is JsonValue ah && ah.TryGetValue<double>(out var h) ? h : 0)
            : null;
        return new Diagram(id, code, Str(o["by"]) ?? "Agent", Str(o["model"]), Str(o["near"]), area, Str(o["error"]));
    }

    /// <summary>Los diagramas Mermaid que esperan en la pizarra (o que fallaron).</summary>
    public static IReadOnlyList<Diagram> Diagrams(string content)
    {
        try { return [.. (Parse(content)[DiagramsKey] as JsonArray ?? []).Select(DiagramOf).OfType<Diagram>()]; }
        catch (Exception ex) when (ex is JsonException or CanvasException) { return []; }
    }

    /// <summary>
    /// Deja un diagrama Mermaid esperando en la pizarra (lo dibuja la Console al tenerla abierta) y devuelve la escena y su
    /// id. Los que fallaron antes se van: el agente ya los está rehaciendo.
    /// </summary>
    public static (string Content, string Id) AddDiagram(string content, string code, string author, string? model = null, string? near = null,
        (double X, double Y, double W, double H)? area = null)
    {
        code = code.Replace("\r\n", "\n").Trim();
        if (code.Length == 0) throw new CanvasException("mermaid is empty.");
        if (code.Length > MaxDiagram) throw new CanvasException($"A Mermaid diagram goes up to {MaxDiagram} characters.");
        var scene = Parse(content);
        var live = Elements(scene).OfType<JsonObject>().Where(e => !Deleted(e)).ToList();
        if (near is not null && !live.Any(e => IdOf(e) == near)) throw new CanvasException($"No hay un elemento {near} en la pizarra.");
        var list = DiagramList(scene);
        foreach (var failed in list.OfType<JsonObject>().Where(o => Str(o["error"]) is not null).ToList()) list.Remove(failed);
        if (list.Count >= 20) throw new CanvasException("There are already 20 Mermaid diagrams waiting on this board: the user has to open it first.");
        var taken = new HashSet<string>(list.Select(d => Str(d?["id"])).OfType<string>());
        string id;
        do id = "md" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant(); while (!taken.Add(id));
        var entry = new JsonObject { ["id"] = id, ["code"] = code, ["by"] = author, ["at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        if (model is not null) entry["model"] = model;
        if (near is not null) entry["near"] = near;
        if (area is { } a) entry["area"] = new JsonObject { ["x"] = a.X, ["y"] = a.Y, ["width"] = a.W, ["height"] = a.H };
        list.Add(entry);
        return (scene.ToJsonString(Compact), id);
    }

    /// <summary>Cómo va ese diagrama; null si no se sabe de él (ni espera ni hay elementos suyos).</summary>
    public static DiagramStatus? StatusOf(string content, string id)
    {
        var scene = Parse(content);
        if ((scene[DiagramsKey] as JsonArray ?? []).Select(DiagramOf).FirstOrDefault(d => d?.Id == id) is { } waiting)
            return new DiagramStatus(waiting.Error is null, waiting.Error, []);
        var ids = Elements(scene).OfType<JsonObject>()
            .Where(e => !Deleted(e) && !Label(e) && Str(e["customData"]?[DiagramKey]) == id)
            .Select(IdOf).OfType<string>().ToList();
        return ids.Count == 0 ? null : new DiagramStatus(false, null, ids);
    }

    /// <summary>Anota que ese diagrama no se pudo dibujar (deja de esperar); si ya no está, la escena queda igual.</summary>
    public static string FailDiagram(string content, string id, string error)
    {
        var scene = Parse(content);
        if (DiagramList(scene).OfType<JsonObject>().FirstOrDefault(o => Str(o["id"]) == id) is not { } entry) return content;
        error = error.ReplaceLineEndings(" ").Trim();
        entry["error"] = error.Length == 0 ? "unknown error" : error.Length > 500 ? error[..500] + "…" : error;
        return scene.ToJsonString(Compact);
    }

    /// <summary>Quita ese diagrama de los que esperan (o fallaron); si ya no está, la escena queda igual.</summary>
    public static string DropDiagram(string content, string id)
    {
        var scene = Parse(content);
        var list = DiagramList(scene);
        if (list.OfType<JsonObject>().FirstOrDefault(o => Str(o["id"]) == id) is not { } entry) return content;
        list.Remove(entry);
        if (list.Count == 0) scene.Remove(DiagramsKey);
        return scene.ToJsonString(Compact);
    }

    /// <summary>Los tipos de elemento de Excalidraw que puede traer un diagrama convertido.</summary>
    static readonly string[] DiagramTypes = ["rectangle", "ellipse", "diamond", "text", "arrow", "line", "freedraw", "image", "frame"];

    /// <summary>
    /// Pone en la pizarra lo que convirtió la página de ese diagrama (result: {"elements": [...], "files": {...}}, los
    /// elementos de Excalidraw) y deja de esperarlo. Lo de adentro lleva ids nuevos (con sus uniones al día), el autor del
    /// pedido y la marca del diagrama, y va donde lo pidió (area, near o a la derecha de lo que hay). Si el diagrama ya no
    /// espera, la escena queda igual; si lo convertido no sirve o está vacío, CanvasException.
    /// </summary>
    public static string PlaceDiagram(string content, string id, string result)
    {
        var scene = Parse(content);
        var list = DiagramList(scene);
        if (list.OfType<JsonObject>().FirstOrDefault(o => Str(o["id"]) == id) is not { } entry || DiagramOf(entry) is not { Error: null } diagram) return content;
        JsonObject converted;
        try { converted = JsonNode.Parse(result) as JsonObject ?? throw new CanvasException("The converted diagram isn't a JSON object."); }
        catch (JsonException) { throw new CanvasException("The converted diagram isn't valid JSON."); }
        var incoming = (converted["elements"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(e => !Deleted(e) && IdOf(e) is not null && Str(e["type"]) is { } type && DiagramTypes.Contains(type)
                && e["x"] is JsonValue x && x.TryGetValue<double>(out _) && e["y"] is JsonValue y && y.TryGetValue<double>(out _))
            .Select(e => (JsonObject)e.DeepClone()).ToList();
        if (incoming.Count == 0) throw new CanvasException("The Mermaid diagram has nothing to draw.");
        if (incoming.Count > 1000) throw new CanvasException("The Mermaid diagram is too big: up to 1000 elements.");

        var elements = Elements(scene);
        var live = elements.OfType<JsonObject>().Where(e => !Deleted(e)).ToList();
        var byId = live.Where(e => IdOf(e) is not null).GroupBy(e => IdOf(e)!).ToDictionary(g => g.Key, g => g.Last());
        // Si el elemento de near ya no está (lo borraron mientras esperaba), va a la derecha de lo que hay.
        var near = diagram.Near is { } n && byId.ContainsKey(n) ? n : null;
        var (originX, originY) = Origin(live, byId, near, diagram.Area);

        // La caja de todo el diagrama, para correrlo entero a su lugar.
        double minX = double.MaxValue, minY = double.MaxValue;
        foreach (var e in incoming)
        {
            var (ex, ey) = (e["x"]!.GetValue<double>(), e["y"]!.GetValue<double>());
            if (e["points"] is JsonArray points && points.Count > 0)
                foreach (var p in points.OfType<JsonArray>().Where(p => p.Count >= 2))
                {
                    minX = Math.Min(minX, ex + (p[0] is JsonValue px && px.TryGetValue<double>(out var dx) ? dx : 0));
                    minY = Math.Min(minY, ey + (p[1] is JsonValue py && py.TryGetValue<double>(out var dy) ? dy : 0));
                }
            else
            {
                minX = Math.Min(minX, ex);
                minY = Math.Min(minY, ey);
            }
        }
        var (shiftX, shiftY) = (originX - minX, originY - minY);

        // Ids nuevos para todo (los de la página podrían repetir los de la pizarra), y los grupos también.
        var taken = new HashSet<string>(elements.Select(IdOf).OfType<string>());
        var ids = new Dictionary<string, string>();
        foreach (var e in incoming) ids.TryAdd(IdOf(e)!, NewId(taken));
        var groups = new Dictionary<string, string>();
        string? Mapped(JsonNode? node) => Str(node) is { } old && ids.TryGetValue(old, out var fresh) ? fresh : null;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var placed = new List<string>();
        foreach (var e in incoming)
        {
            if (!ids.TryGetValue(IdOf(e)!, out var newId) || placed.Contains(newId)) continue;
            e["id"] = newId;
            e["x"] = Math.Round(e["x"]!.GetValue<double>() + shiftX, 1);
            e["y"] = Math.Round(e["y"]!.GetValue<double>() + shiftY, 1);
            if (e.ContainsKey("containerId")) e["containerId"] = Mapped(e["containerId"]);
            if (e.ContainsKey("frameId")) e["frameId"] = Mapped(e["frameId"]);
            if (e["boundElements"] is JsonArray bound)
                e["boundElements"] = new JsonArray([.. bound.OfType<JsonObject>()
                    .Where(b => Mapped(b["id"]) is not null)
                    .Select(b => (JsonNode)new JsonObject { ["type"] = Str(b["type"]) ?? "text", ["id"] = Mapped(b["id"]) })]);
            foreach (var end in new[] { "startBinding", "endBinding" })
                if (e[end] is JsonObject binding)
                {
                    if (Mapped(binding["elementId"]) is { } target) binding["elementId"] = target;
                    else e[end] = null;
                }
            if (e["groupIds"] is JsonArray groupIds)
                e["groupIds"] = new JsonArray([.. groupIds.Select(Str).OfType<string>().Select(g =>
                {
                    if (!groups.TryGetValue(g, out var fresh)) groups[g] = fresh = NewId(taken);
                    return (JsonNode)fresh;
                })]);
            var data = e["customData"] as JsonObject ?? new JsonObject();
            data[AuthorKey] = diagram.By;
            data[DiagramKey] = id;
            e["customData"] = data;
            // El orden lo pone la página al cargarlos (arriba de todo), con sus índices.
            e.Remove("index");
            e["version"] = Math.Max(1, Num(e, "version"));
            e["versionNonce"] = Random32();
            e["updated"] = now;
            elements.Add(e);
            placed.Add(newId);
        }
        if (converted["files"] is JsonObject files && files.Count > 0)
        {
            var have = scene["files"] as JsonObject ?? (JsonObject)(scene["files"] = new JsonObject());
            foreach (var (key, value) in files) if (value is JsonObject) have[key] = value.DeepClone();
        }
        list.Remove(entry);
        if (list.Count == 0) scene.Remove(DiagramsKey);
        return scene.ToJsonString(Compact);
    }

    /// <summary>
    /// Lo que cambia un agente en elementos que ya están (mover, tamaño, texto, color, borrar). Devuelve la escena, los ids
    /// tocados y los que no se tocaron por ser de la persona: lo suyo, o la etiqueta que escribió en una forma si el cambio
    /// la reescribe o la borra, solo se cambia con Confirmed. El resto del pedido se aplica igual.
    /// </summary>
    public static (string Content, IReadOnlyList<string> Ids, IReadOnlyList<string> Refused) Edit(string content, IReadOnlyList<Change> changes, string author)
    {
        if (changes.Count == 0) throw new CanvasException("changes está vacío.");
        var scene = Parse(content);
        var elements = Elements(scene).OfType<JsonObject>().ToList();
        var byId = elements.Where(e => IdOf(e) is not null).ToDictionary(e => IdOf(e)!);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var touched = new List<string>();
        var refused = new List<string>();
        var agent = author != CanvasJson.User;
        void Bump(JsonObject e)
        {
            e["version"] = Num(e, "version") + 1;
            e["versionNonce"] = Random32();
            e["updated"] = now;
            // Lo de la persona sigue siendo suyo aunque un agente lo cambie con su permiso: la próxima vez también se le pregunta.
            if (!agent || !ByPerson(e)) e["customData"] = new JsonObject { [AuthorKey] = author };
            if (IdOf(e) is { } id && !touched.Contains(id)) touched.Add(id);
        }
        foreach (var change in changes)
        {
            if (!byId.TryGetValue(change.Id, out var e) || Deleted(e)) throw new CanvasException($"No hay un elemento {change.Id} en la pizarra (board_view los muestra).");
            var bound = Bound(e).OfType<JsonObject>().Where(b => b["type"]?.GetValue<string>() == "text").Select(IdOf).OfType<string>()
                .Select(id => byId.GetValueOrDefault(id)).OfType<JsonObject>().ToList();
            // Las etiquetas que este cambio borra o reescribe (moverlas con su forma no las cambia).
            IEnumerable<JsonObject> labels = change.Delete ? bound
                : change.Text is null || e["type"]?.GetValue<string>() == "text" ? [] : bound.Take(1);
            if (agent && !change.Confirmed && (ByPerson(e) || labels.Any(ByPerson)))
            {
                if (!refused.Contains(change.Id)) refused.Add(change.Id);
                continue;
            }
            if (change.Delete)
            {
                e["isDeleted"] = true;
                Bump(e);
                foreach (var t in bound) { t["isDeleted"] = true; Bump(t); }
                continue;
            }
            double dx = 0, dy = 0;
            if (change.X is { } x) { dx = x - e["x"]!.GetValue<double>(); e["x"] = Math.Round(x, 1); }
            if (change.Y is { } y) { dy = y - e["y"]!.GetValue<double>(); e["y"] = Math.Round(y, 1); }
            if (change.Width is { } w) e["width"] = Math.Round(w, 1);
            if (change.Height is { } h) e["height"] = Math.Round(h, 1);
            if (Stroke(change.Color) is { } c) e["strokeColor"] = c;
            if (Background(change.Fill) is { } f) e["backgroundColor"] = f;
            if (change.Text is { } text)
            {
                var target = e["type"]?.GetValue<string>() == "text" ? e : bound.FirstOrDefault();
                if (target is null) throw new CanvasException($"{change.Id} no tiene texto; para ponerle uno, dibuje un texto o una forma con text.");
                target["text"] = text;
                target["originalText"] = text;
                if (target != e) Bump(target);
            }
            // Lo que va dentro se mueve con su forma.
            if (dx != 0 || dy != 0)
                foreach (var t in bound)
                {
                    t["x"] = Math.Round(t["x"]!.GetValue<double>() + dx, 1);
                    t["y"] = Math.Round(t["y"]!.GetValue<double>() + dy, 1);
                    Bump(t);
                }
            Bump(e);
        }
        return (scene.ToJsonString(Compact), touched, refused);
    }

    /// <summary>
    /// Lo que lee un agente de la pizarra: una línea por elemento que se ve (id, tipo, caja, su texto, de dónde a dónde va
    /// una flecha y quién la hizo), sin el JSON entero.
    /// </summary>
    public static string Describe(string content)
    {
        var scene = Parse(content);
        var elements = Elements(scene).OfType<JsonObject>().Where(e => !Deleted(e)).ToList();
        var byId = elements.Where(e => IdOf(e) is not null).ToDictionary(e => IdOf(e)!);
        var lines = new List<string>();
        foreach (var e in elements)
        {
            if (e["containerId"] is JsonValue cv && cv.TryGetValue<string>(out var container) && byId.ContainsKey(container)) continue; // va con su forma
            var (x, y, w, h) = Box(e);
            var type = e["type"]?.GetValue<string>() ?? "?";
            var line = $"{IdOf(e)}  {type}  x={x:0} y={y:0} w={w:0} h={h:0}";
            var text = type == "text" ? e["text"]?.GetValue<string>()
                : Bound(e).OfType<JsonObject>().Where(b => b["type"]?.GetValue<string>() == "text").Select(b => IdOf(b) is { } id ? byId.GetValueOrDefault(id)?["text"]?.GetValue<string>() : null).FirstOrDefault(t => t is not null);
            if (text is { Length: > 0 }) line += $"  text=\"{text.ReplaceLineEndings(" ")}\"";
            if (e["startBinding"] is JsonObject s) line += $"  from={s["elementId"]}";
            if (e["endBinding"] is JsonObject en) line += $"  to={en["elementId"]}";
            if (e["name"] is JsonValue n && n.TryGetValue<string>(out var name)) line += $"  name=\"{name}\"";
            line += $"  by={(e["customData"]?[AuthorKey] is JsonValue a && a.TryGetValue<string>(out var who) ? who : "user")}";
            lines.Add(line);
        }
        var text2 = lines.Count == 0 ? "(empty board)" : string.Join('\n', lines);
        if (scene[StepsKey]?["steps"] is JsonArray steps && steps.Count > 0)
            text2 += $"\nExplanation: {steps.Count} step(s) by {scene[StepsKey]?["by"]} (board_present replaces it).";
        foreach (var d in (scene[DiagramsKey] as JsonArray ?? []).Select(DiagramOf).OfType<Diagram>())
            text2 += d.Error is null
                ? $"\nMermaid diagram {d.Id} by {d.By}: waiting; Claupet Console draws it when the user opens this board."
                : $"\nMermaid diagram {d.Id} by {d.By}: not drawn, it has an error: {d.Error}";
        return text2;
    }

    // ── Deshacer lo de un agente ─────────────────────────────────────────────────────────

    static Dictionary<string, JsonObject> ById(JsonObject scene) =>
        Elements(scene).OfType<JsonObject>().Where(e => IdOf(e) is not null).GroupBy(e => IdOf(e)!).ToDictionary(g => g.Key, g => g.Last());

    static bool SameVersion(JsonObject a, JsonObject b) => Num(a, "version") == Num(b, "version") && Num(a, "versionNonce") == Num(b, "versionNonce");

    static bool Label(JsonObject e) => e["containerId"] is JsonValue v && v.TryGetValue<string>(out var c) && c.Length > 0;

    /// <summary>
    /// Deshace lo que hizo un agente en sus versiones (steps: la pizarra antes y después de cada una, de la más vieja a la
    /// más nueva). Cada elemento que cambió vuelve a como estaba antes de que lo tocara, o se borra si lo creó él. Si otro
    /// (la persona u otro agente) lo cambió después, va en Conflicts y solo se deshace con force. Undone y Conflicts no
    /// cuentan las etiquetas (van con su forma). Lo deshecho sube de versión: al unir, gana sobre lo de antes.
    /// </summary>
    public static (string Content, IReadOnlyList<string> Undone, IReadOnlyList<string> Conflicts) Undo(
        string current, IReadOnlyList<(string Before, string After)> steps, bool force)
    {
        var first = new Dictionary<string, JsonObject?>(); // cómo estaba antes de que el agente lo tocara (null: lo creó él)
        var last = new Dictionary<string, JsonObject>();   // cómo lo dejó
        foreach (var (before, after) in steps)
        {
            var was = ById(Parse(before));
            foreach (var (id, e) in ById(Parse(after)))
            {
                was.TryGetValue(id, out var old);
                if (old is not null && SameVersion(old, e)) continue;
                if (!first.ContainsKey(id)) first[id] = old;
                last[id] = e;
            }
        }
        var scene = Parse(current);
        var elements = Elements(scene);
        var undone = new List<string>();
        var conflicts = new List<string>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        for (var i = 0; i < elements.Count; i++)
        {
            if (elements[i] is not JsonObject cur || IdOf(cur) is not { } id || !last.TryGetValue(id, out var left)) continue;
            var target = first[id];
            // Ya está como antes (se deshizo, o lo borró otro y él lo había creado).
            if (target is null ? Deleted(cur) : SameVersion(cur, target)) continue;
            if (!SameVersion(cur, left))
            {
                if (!Label(cur)) conflicts.Add(id);
                if (!force) continue;
            }
            var back = (JsonObject)(target ?? cur).DeepClone();
            if (target is null) back["isDeleted"] = true;
            back["version"] = Num(cur, "version") + 1;
            back["versionNonce"] = Random.Shared.Next(1, int.MaxValue);
            back["updated"] = now;
            elements[i] = back;
            if (!Label(cur)) undone.Add(id);
        }
        return (scene.ToJsonString(Compact), undone, conflicts);
    }

    // ── Explicar por pasos ───────────────────────────────────────────────────────────────

    /// <summary>Dónde va la explicación dentro de la escena: Excalidraw no la conoce y la página no la devuelve (Merge la conserva).</summary>
    public const string StepsKey = "claupetSteps";

    /// <summary>Un paso de la explicación: lo que se dice (el subtítulo), su título corto y los elementos que se iluminan.</summary>
    public sealed record Step(string Text, string? Title = null, IReadOnlyList<string>? Ids = null);

    /// <summary>
    /// Guarda la explicación por pasos de la pizarra (reemplaza la que hubiera; sin pasos, la quita). Cada id tiene que ser
    /// de un elemento que se ve: si no, el error dice cuál, para que el agente lo corrija.
    /// </summary>
    public static string Present(string content, IReadOnlyList<Step> steps, string author)
    {
        if (steps.Count > 40) throw new CanvasException("Hasta 40 pasos.");
        var scene = Parse(content);
        var live = Elements(scene).OfType<JsonObject>().Where(e => !Deleted(e)).Select(IdOf).OfType<string>().ToHashSet();
        if (steps.Count == 0)
        {
            scene.Remove(StepsKey);
            return scene.ToJsonString(Compact);
        }
        var list = new JsonArray();
        foreach (var step in steps)
        {
            var text = step.Text.Trim();
            if (text.Length == 0) throw new CanvasException("Cada paso lleva text (lo que se dice).");
            if (text.Length > 600) throw new CanvasException("El text de un paso va hasta 600 caracteres: uno o dos renglones cortos.");
            var ids = (step.Ids ?? []).Select(i => i.Trim()).Where(i => i.Length > 0).Distinct().ToList();
            if (ids.Count > 30) throw new CanvasException("Hasta 30 elementos por paso.");
            if (ids.FirstOrDefault(i => !live.Contains(i)) is { } missing) throw new CanvasException($"No hay un elemento {missing} en la pizarra (board_view los muestra).");
            var item = new JsonObject { ["text"] = text, ["ids"] = new JsonArray([.. ids.Select(i => (JsonNode)i)]) };
            if (step.Title?.Trim() is { Length: > 0 } title) item["title"] = title.Length > 80 ? title[..80] : title;
            list.Add(item);
        }
        scene[StepsKey] = new JsonObject { ["by"] = author, ["at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["steps"] = list };
        return scene.ToJsonString(Compact);
    }
}
