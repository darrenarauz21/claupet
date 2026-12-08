namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// El ícono de cada archivo según su tipo (código, datos, Markdown, imagen, documento, comprimido…), con el color del
/// lenguaje o del tipo, para reconocerlo de un vistazo en el árbol, en los abiertos, en Ctrl+P y en buscar.
/// </summary>
static class FileKinds
{
    const string File = "M7,3 H14 L19,8 V20 A1,1 0 0 1 18,21 H7 A1,1 0 0 1 6,20 V4 A1,1 0 0 1 7,3 Z M14,3 V8 H19";
    const string Folder = "M3.5,7 A2,2 0 0 1 5.5,5 H9.5 L11.5,7 H18.5 A2,2 0 0 1 20.5,9 V17 A2,2 0 0 1 18.5,19 H5.5 A2,2 0 0 1 3.5,17 Z";
    const string FolderOpen = "M3.5,17 V7 A2,2 0 0 1 5.5,5 H9.5 L11.5,7 H17 A2,2 0 0 1 19,9 V10 M3.5,17 L6,11.4 A1.5,1.5 0 0 1 7.4,10.5 H20.2 A1,1 0 0 1 21.1,11.9 L18.9,17.8 A1.8,1.8 0 0 1 17.2,19 H5.5 A2,2 0 0 1 3.5,17 Z";
    const string Code = "M8.5,7.5 L4,12 L8.5,16.5 M15.5,7.5 L20,12 L15.5,16.5 M13.5,5.5 L10.5,18.5";
    const string Braces = "M9,4.5 C6.5,4.5 7,7.5 7,9.5 C7,11 6,12 4.5,12 C6,12 7,13 7,14.5 C7,16.5 6.5,19.5 9,19.5 "
        + "M15,4.5 C17.5,4.5 17,7.5 17,9.5 C17,11 18,12 19.5,12 C18,12 17,13 17,14.5 C17,16.5 17.5,19.5 15,19.5";
    const string Markdown = "M5.5,6 H18.5 A2,2 0 0 1 20.5,8 V16 A2,2 0 0 1 18.5,18 H5.5 A2,2 0 0 1 3.5,16 V8 A2,2 0 0 1 5.5,6 Z "
        + "M6.5,14.5 V9.5 L9,12 L11.5,9.5 V14.5 M16,9.5 V14.5 M14,12.5 L16,14.5 L18,12.5";
    const string Picture = "M5.5,4.5 H18.5 A2,2 0 0 1 20.5,6.5 V17.5 A2,2 0 0 1 18.5,19.5 H5.5 A2,2 0 0 1 3.5,17.5 V6.5 A2,2 0 0 1 5.5,4.5 Z "
        + "M3.5,16.5 L8.5,11.5 L13,16 L15.5,13.5 L20.5,18.5 M14.5,9 A1.5,1.5 0 1 0 17.5,9 A1.5,1.5 0 1 0 14.5,9 Z";
    const string Lines = File + " M9,12.5 H16 M9,16 H14";
    const string Crate = "M4.5,8.5 H19.5 V18.5 A1.5,1.5 0 0 1 18,20 H6 A1.5,1.5 0 0 1 4.5,18.5 Z M3.5,4.5 H20.5 V8.5 H3.5 Z M10,12 H14";
    const string Git = "M12,3 L21,12 L12,21 L3,12 Z M9.5,9.5 L12,12 V16 M12,12 L14.5,14.5";
    const string Database = "M5,6.5 C5,4.2 19,4.2 19,6.5 C19,8.8 5,8.8 5,6.5 Z M5,6.5 V17.5 C5,19.8 19,19.8 19,17.5 V6.5 M5,12 C5,14.3 19,14.3 19,12";
    const string Music = "M9,17.5 A2.5,2 0 1 1 4,17.5 A2.5,2 0 1 1 9,17.5 Z M9,17.5 V5.5 L19.5,3.5 V15.5 M19.5,15.5 A2.5,2 0 1 1 14.5,15.5 A2.5,2 0 1 1 19.5,15.5 Z M9,9 L19.5,7";
    const string Film = "M5.5,5.5 H18.5 A2,2 0 0 1 20.5,7.5 V16.5 A2,2 0 0 1 18.5,18.5 H5.5 A2,2 0 0 1 3.5,16.5 V7.5 A2,2 0 0 1 5.5,5.5 Z M10,9 L15,12 L10,15 Z";
    const string Prompt = "M5.5,4.5 H18.5 A2,2 0 0 1 20.5,6.5 V17.5 A2,2 0 0 1 18.5,19.5 H5.5 A2,2 0 0 1 3.5,17.5 V6.5 A2,2 0 0 1 5.5,4.5 Z M7.5,9.5 L10.5,12 L7.5,14.5 M12.5,14.5 H16.5";
    const string Cube = "M12,3.5 L19.5,7.5 V16.5 L12,20.5 L4.5,16.5 V7.5 Z M4.5,7.5 L12,11.5 L19.5,7.5 M12,11.5 V20.5";
    const string Lock = "M7,11 H17 A1.5,1.5 0 0 1 18.5,12.5 V18.5 A1.5,1.5 0 0 1 17,20 H7 A1.5,1.5 0 0 1 5.5,18.5 V12.5 A1.5,1.5 0 0 1 7,11 Z M8.5,11 V8 A3.5,3.5 0 0 1 15.5,8 V11";
    const string Key = "M11,12 A4,4 0 1 1 3,12 A4,4 0 1 1 11,12 Z M11,12 H20.5 M17.5,12 V15 M20.5,12 V14.5";
    const string Font = "M5,19 L12,5 L19,19 M8,13.5 H16";

    /// <summary>Lo que el editor muestra como imagen (lo que Avalonia sabe leer). SVG es texto: se abre como código.</summary>
    public static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico" };

    public static bool IsImage(string? path) => path is not null && Images.Contains(Path.GetExtension(path));

    /// <summary>El dibujo y el color (claro, oscuro) de un archivo por su nombre.</summary>
    internal static (string Glyph, string Light, string Dark) Of(string name)
    {
        var lower = name.ToLowerInvariant();
        switch (lower)
        {
            case ".gitignore" or ".gitattributes" or ".gitmodules" or ".gitkeep": return (Git, "#C8502A", "#EE875F");
            case "dockerfile" or "makefile" or "justfile": return (Prompt, "#2F7FC1", "#6FB0E8");
            case "license" or "licence" or "license.md" or "license.txt": return (Lines, "#B0851A", "#E2BE5A");
        }
        if (lower.StartsWith(".env")) return (Key, "#B0851A", "#E2BE5A");
        return Path.GetExtension(lower) switch
        {
            ".cs" or ".csx" => (Code, "#8253C9", "#B892F0"),
            ".fs" or ".fsx" or ".vb" => (Code, "#8253C9", "#B892F0"),
            ".js" or ".mjs" or ".cjs" or ".jsx" => (Code, "#B08A0B", "#E2C34D"),
            ".ts" or ".mts" or ".cts" or ".tsx" => (Code, "#2F6FB8", "#6FA6E8"),
            ".py" or ".pyw" or ".ipynb" => (Code, "#3572A5", "#7FAEDC"),
            ".go" => (Code, "#0A8FA6", "#5CC6D6"),
            ".rs" => (Code, "#B85A2B", "#E39060"),
            ".java" or ".kt" or ".kts" or ".scala" => (Code, "#B8432B", "#E57A62"),
            ".c" or ".h" or ".cpp" or ".cc" or ".hpp" or ".cxx" => (Code, "#4F6BB8", "#8AA0E0"),
            ".swift" or ".dart" => (Code, "#D0532A", "#EE875F"),
            ".php" or ".rb" or ".lua" or ".r" or ".pl" => (Code, "#A2417A", "#DB86B6"),
            ".html" or ".htm" or ".vue" or ".svelte" or ".razor" or ".cshtml" or ".axaml" or ".xaml" => (Code, "#D0532A", "#EE875F"),
            ".css" or ".scss" or ".sass" or ".less" => (Code, "#2F8FD8", "#69B6EE"),
            ".sh" or ".bash" or ".zsh" or ".fish" or ".ps1" or ".psm1" or ".bat" or ".cmd" => (Prompt, "#3F8A3A", "#86C97F"),
            ".json" or ".jsonc" or ".json5" => (Braces, "#B08A0B", "#E2C34D"),
            ".yml" or ".yaml" or ".toml" or ".ini" or ".cfg" or ".conf" or ".editorconfig" => (Braces, "#B0485F", "#E58197"),
            ".xml" or ".csproj" or ".fsproj" or ".vbproj" or ".props" or ".targets" or ".resx" or ".config" or ".plist" => (Braces, "#C26A1F", "#E89B5A"),
            ".svg" => (Picture, "#C26A1F", "#E89B5A"),
            ".sln" or ".slnx" => (Cube, "#8253C9", "#B892F0"),
            ".md" or ".markdown" or ".mdx" => (Markdown, "#2F6FB8", "#6FA6E8"),
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".ico" or ".tif" or ".tiff" or ".avif" or ".heic" or ".psd" => (Picture, "#2E8A5E", "#6CC79A"),
            ".mp4" or ".mov" or ".mkv" or ".webm" or ".avi" => (Film, "#C2417A", "#EB84B0"),
            ".mp3" or ".wav" or ".ogg" or ".flac" or ".m4a" => (Music, "#C2417A", "#EB84B0"),
            ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".tgz" or ".xz" or ".nupkg" => (Crate, "#8A6A3B", "#C8A577"),
            ".pdf" => (Lines, "#C53D3D", "#EB7E7E"),
            ".doc" or ".docx" or ".odt" or ".rtf" => (Lines, "#2F6FB8", "#6FA6E8"),
            ".xls" or ".xlsx" or ".csv" or ".tsv" or ".ods" => (Lines, "#2E8A5E", "#6CC79A"),
            ".sql" or ".db" or ".sqlite" or ".sqlite3" or ".mdb" => (Database, "#B07A12", "#E0B055"),
            ".lock" => (Lock, "#7D7A72", "#A9A69D"),
            ".pem" or ".key" or ".pfx" or ".crt" or ".cer" => (Key, "#B0851A", "#E2BE5A"),
            ".ttf" or ".otf" or ".woff" or ".woff2" => (Font, "#7D7A72", "#A9A69D"),
            ".exe" or ".dll" or ".so" or ".dylib" or ".bin" or ".msi" or ".wasm" => (Cube, "#7D7A72", "#A9A69D"),
            ".txt" or ".log" or ".text" => (Lines, "", ""),
            _ => (File, "", ""),
        };
    }

    /// <summary>El ícono de un archivo (con su color) o de una carpeta (abierta o cerrada, con un relleno suave).</summary>
    public static Viewbox Icon(string name, bool folder, bool open, Ink ink, double size = 15)
    {
        if (folder)
        {
            var color = Color.Parse(ink.Dark ? "#8FA9C8" : "#5B7896");
            var path = Shape(open ? FolderOpen : Folder, new SolidColorBrush(color));
            path.Fill = new SolidColorBrush(color, ink.Dark ? 0.22 : 0.16);
            return Box(path, size);
        }
        var (glyph, light, dark) = Of(name);
        IBrush brush = light.Length == 0 ? ink.Tertiary : new SolidColorBrush(Color.Parse(ink.Dark ? dark : light));
        return Box(Shape(glyph, brush), size);
    }

    static Avalonia.Controls.Shapes.Path Shape(string data, IBrush stroke) => new()
    {
        Data = Geometry.Parse(data),
        Stroke = stroke,
        StrokeThickness = 1.7,
        StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round,
        Width = 24,
        Height = 24,
    };

    static Viewbox Box(Avalonia.Controls.Shapes.Path path, double size) => new()
    {
        Width = size,
        Height = size,
        VerticalAlignment = VerticalAlignment.Center,
        Child = path,
    };
}
