namespace Claupet;

/// <summary>
/// Los íconos de la Console, cada dibujo una sola vez: paths de 24×24 para Ui.Icon. Antes cada vista tenía los suyos y
/// el mismo dibujo estaba copiado con otro nombre (la lupa, cinco veces). Los que usa una sola vista pueden seguir en ella.
/// </summary>
static class Icons
{
    public const string Canvas = "M4,4 H20 A1,1 0 0 1 21,5 V19 A1,1 0 0 1 20,20 H4 A1,1 0 0 1 3,19 V5 A1,1 0 0 1 4,4 Z M3,9 H21 M10,9 V20";
    public const string Plus = "M12,5 V19 M5,12 H19";
    public const string Side = "M6.5,4.5 H17.5 A3,3 0 0 1 20.5,7.5 V16.5 A3,3 0 0 1 17.5,19.5 H6.5 A3,3 0 0 1 3.5,16.5 V7.5 A3,3 0 0 1 6.5,4.5 Z M9,4.5 V19.5";
    public const string Search = "M17,11 A6,6 0 1 1 5,11 A6,6 0 1 1 17,11 Z M15.5,15.5 L20,20";
    public const string History = "M3.5,12 A8.5,8.5 0 1 0 6,6 M3.5,4 V8 H7.5 M12,7.5 V12 L15,14";
    public const string Export = "M12,4 V15 M7.5,8.5 L12,4 L16.5,8.5 M5,14 V19 A1,1 0 0 0 6,20 H18 A1,1 0 0 0 19,19 V14";
    public const string Play = "M8,5.5 V18.5 L18.5,12 Z";
    public const string More = "M3.4,12 A1.6,1.6 0 1 0 6.6,12 A1.6,1.6 0 1 0 3.4,12 Z M10.4,12 A1.6,1.6 0 1 0 13.6,12 A1.6,1.6 0 1 0 10.4,12 Z M17.4,12 A1.6,1.6 0 1 0 20.6,12 A1.6,1.6 0 1 0 17.4,12 Z";
    public const string Grip = "M9,6 H9.01 M15,6 H15.01 M9,12 H9.01 M15,12 H15.01 M9,18 H9.01 M15,18 H15.01";
    public const string Pen = "M4,20 H8 L19,9 L15,5 L4,16 Z M13,7 L17,11";
    public const string Comment = "M5,5 H19 A1,1 0 0 1 20,6 V15 A1,1 0 0 1 19,16 H10 L5,20 V6 A1,1 0 0 1 6,5 Z";
    public const string Spark = "M12,3 L13.8,9.2 L20,11 L13.8,12.8 L12,19 L10.2,12.8 L4,11 L10.2,9.2 Z M19,3 V6 M17.5,4.5 H20.5";
    public const string Copy = "M9,9 H19 A1,1 0 0 1 20,10 V19 A1,1 0 0 1 19,20 H10 A1,1 0 0 1 9,19 Z M15,9 V5 A1,1 0 0 0 14,4 H5 A1,1 0 0 0 4,5 V14 A1,1 0 0 0 5,15 H9";
    public const string Trash = "M4.5,7 H19.5 M9.5,7 V4.5 H14.5 V7 M6.5,7 L7.5,20 H16.5 L17.5,7 M10.5,11 V16 M13.5,11 V16";
    public const string Text = "M5,6 H19 M12,6 V19 M9,19 H15";
    public const string Code = "M8.5,7 L3.5,12 L8.5,17 M15.5,7 L20.5,12 L15.5,17 M13.5,5 L10.5,19";
    public const string Html = "M3.5,5 H20.5 V19 H3.5 Z M3.5,9 H20.5 M6,7 H6.01 M8,7 H8.01";
    public const string Diagram = "M4,4 H10 V9 H4 Z M14,15 H20 V20 H14 Z M7,9 V17.5 H14 M17,15 V7 H10";
    public const string Svg = "M5,19 C7,8 17,16 19,5 M3.5,17.5 H6.5 V20.5 H3.5 Z M17.5,3.5 H20.5 V6.5 H17.5 Z";
    public const string Table = "M3.5,5 H20.5 V19 H3.5 Z M3.5,10 H20.5 M3.5,14.5 H20.5 M10,5 V19";
    public const string Chart = "M4,20 H20 M7,16 V11 M12,16 V6 M17,16 V13";
    public const string Image = "M4,5 H20 V19 H4 Z M4,16 L9,11 L13,15 L15.5,12.5 L20,17 M15.5,9 H15.51";
    public const string PlanSummary = "M5,20 V12 M12,20 V5 M19,20 V15";
    public const string PlanBoard = "M4,5 H8 V19 H4 Z M10,5 H14 V14 H10 Z M16,5 H20 V10 H16 Z";
    public const string PlanTimeline = "M4,7 H11 M8,12 H16 M13,17 H20";
    public const string PlanGraph = PlanPanel.GraphIcon;
    public const string Eye = "M2.5,12 C5,7 8.5,5 12,5 C15.5,5 19,7 21.5,12 C19,17 15.5,19 12,19 C8.5,19 5,17 2.5,12 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12 Z";
    public const string Undo = "M9,14 L4,9 L9,4 M4,9 H14 A6,6 0 0 1 14,21 H11";
    public const string Close = "M6,6 L18,18 M18,6 L6,18";
    public const string Send = Up; // el mismo dibujo: la flecha hacia arriba
    public const string Check = "M5,12.5 L10,17.5 L19,7";
    public const string Up = "M12,19 V5 M6,11 L12,5 L18,11";
    public const string Down = "M12,5 V19 M6,13 L12,19 L18,13";
    public const string Link = "M10,14 A4,4 0 0 0 15.7,14 L18.5,11.2 A4,4 0 0 0 12.8,5.5 L11.5,6.8 M14,10 A4,4 0 0 0 8.3,10 L5.5,12.8 A4,4 0 0 0 11.2,18.5 L12.5,17.2";
    public const string Folder = "M3.5,7 A1.5,1.5 0 0 1 5,5.5 H9.5 L11.5,7.5 H19 A1.5,1.5 0 0 1 20.5,9 V17.5 A1.5,1.5 0 0 1 19,19 H5 A1.5,1.5 0 0 1 3.5,17.5 Z";
    /// <summary>La flecha de un grupo de la lista: abierto (hacia abajo) y plegado (hacia la derecha).</summary>
    public const string Unfolded = "M6,9 L12,15 L18,9";
    public const string Folded = "M9,6 L15,12 L9,18";
    public const string Warn = "M12,4 L21,19.5 H3 Z M12,10 V14 M12,17 H12.01";
    /// <summary>Una hoja con la esquina doblada y una línea gruesa (PDF).</summary>
    public const string Pdf = "M14,3 H6.5 V21 H17.5 V6.5 Z M14,3 V6.5 H17.5 M9,12 H15 M9,15.5 H13";
    /// <summary>Una hoja con renglones (Word).</summary>
    public const string Docx = "M14,3 H6.5 V21 H17.5 V6.5 Z M14,3 V6.5 H17.5 M9,11 H15 M9,14 H15 M9,17 H12.5";
    public const string Json = "M8,4 C6,4 6,6 6,8 C6,10 5,11 4,12 C5,13 6,14 6,16 C6,18 6,20 8,20 M16,4 C18,4 18,6 18,8 C18,10 19,11 20,12 C19,13 18,14 18,16 C18,18 18,20 16,20";

    /// <summary>Una pizarra con un trazo a mano.</summary>
    public const string Board = "M3.5,4.5 H20.5 V16.5 H3.5 Z M8.5,20.5 L12,16.5 L15.5,20.5 M7,12.5 C8.5,8.5 10.5,13.5 12.5,10 C14,7.5 15.5,9.5 17,8";

    public static string Of(string kind) => kind switch
    {
        CanvasKinds.Markdown => Text,
        CanvasKinds.Code => Code,
        CanvasKinds.Html => Html,
        CanvasKinds.Diagram => Diagram,
        CanvasKinds.Svg => Svg,
        CanvasKinds.Data => Table,
        CanvasKinds.Image => Image,
        CanvasKinds.Plan => PlanTimeline,
        CanvasKinds.Board => Board,
        _ => Text,
    };

    // El Navegador de la Console.
    public const string Globe = "M12,3.5 A8.5,8.5 0 1 0 12.01,3.5 Z M3.5,12 H20.5 M12,3.5 C9,6.5 9,17.5 12,20.5 M12,3.5 C15,6.5 15,17.5 12,20.5";
    public const string Forward = "M9,6 L15,12 L9,18";
    /// <summary>Una caja con una flecha que sale: abrir en el navegador del sistema.</summary>
    public const string External = "M13.5,4.5 H19.5 V10.5 M19.5,4.5 L11,13 M17,14 V18.5 A1,1 0 0 1 16,19.5 H5.5 A1,1 0 0 1 4.5,18.5 V8 A1,1 0 0 1 5.5,7 H10";
    /// <summary>Dos flechas hacia las esquinas: ver en grande (el Navegador como sección).</summary>
    public const string Expand = "M14,4.5 H19.5 V10 M19.5,4.5 L13.5,10.5 M10,19.5 H4.5 V14 M4.5,19.5 L10.5,13.5";
    /// <summary>Dónde va el Navegador: una ventana con su parte de la derecha (al lado) o de abajo (abajo).</summary>
    public const string DockRight = "M6.5,4.5 H17.5 A3,3 0 0 1 20.5,7.5 V16.5 A3,3 0 0 1 17.5,19.5 H6.5 A3,3 0 0 1 3.5,16.5 V7.5 A3,3 0 0 1 6.5,4.5 Z M14,4.5 V19.5";
    public const string DockBottom = "M6.5,4.5 H17.5 A3,3 0 0 1 20.5,7.5 V16.5 A3,3 0 0 1 17.5,19.5 H6.5 A3,3 0 0 1 3.5,16.5 V7.5 A3,3 0 0 1 6.5,4.5 Z M3.5,13 H20.5";
    /// <summary>Dos ventanas, una delante de la otra: el Navegador en una ventana aparte.</summary>
    public const string PopOut = "M8,8.5 V6 A1.5,1.5 0 0 1 9.5,4.5 H18.5 A1.5,1.5 0 0 1 20,6 V13 A1.5,1.5 0 0 1 18.5,14.5 H16 "
        + "M5.5,8.5 H14.5 A1.5,1.5 0 0 1 16,10 V18 A1.5,1.5 0 0 1 14.5,19.5 H5.5 A1.5,1.5 0 0 1 4,18 V10 A1.5,1.5 0 0 1 5.5,8.5 Z";
    /// <summary>Lo contrario de External: una flecha que entra en la caja (volver al panel de la Console).</summary>
    public const string DockIn = "M19.5,4.5 L11,13 M11,7.5 V13 H16.5 M17,14 V18.5 A1,1 0 0 1 16,19.5 H5.5 A1,1 0 0 1 4.5,18.5 V8 A1,1 0 0 1 5.5,7 H10";

    // La mesa de diseño de Canvas.
    public const string Desk = "M3.5,5.5 H11 V12 H3.5 Z M13,5.5 H20.5 V9.5 H13 Z M13,11.5 H20.5 V18.5 H13 Z M3.5,14 H11 V18.5 H3.5 Z";
    public const string Back = "M15,18 L9,12 L15,6";
    public const string Desktop = "M3,4.5 H21 V16.5 H3 Z M8,20 H16 M12,16.5 V20";
    public const string Tablet = "M5,3 H19 V21 H5 Z M11,18 H13";
    public const string Phone = "M7,3 H17 V21 H7 Z M11,18 H13";
    /// <summary>Girar (vertical u horizontal): dos flechas que dan la vuelta.</summary>
    public const string Rotate = "M4.5,10.5 A7.5,7.5 0 0 1 18.3,6.8 M18.8,3 V7.3 H14.5 M19.5,13.5 A7.5,7.5 0 0 1 5.7,17.2 M5.2,21 V16.7 H9.5";
    /// <summary>Un alfiler: algo que se conserva (la consola al recargar).</summary>
    public const string Pin = "M9,3.5 H15 M10,3.5 V9.5 L6.5,14 H17.5 L14,9.5 V3.5 M12,14 V20.5";
    public const string Minus = "M6,12 H18";
    /// <summary>Lo contrario de Expand: las flechas hacia adentro (volver a su tamaño).</summary>
    public const string Collapse = "M19.5,4.5 L14,10 M14,5 V10 H19 M4.5,19.5 L10,14 M5,14 H10 V19";
    public const string Split ="M3.5,4.5 H20.5 V19.5 H3.5 Z M14,4.5 V19.5";
    public const string Pointer = "M5,4 L11.5,20 L13.8,13.8 L20,11.5 Z";
    public const string Chat = "M20,11.5 A8,8 0 0 1 8.3,18.6 L4,20 L5.4,15.8 A8,8 0 1 1 20,11.5 Z";
    public const string Arc = "M12,4 A8,8 0 0 1 20,12";

    // La tienda de extensiones.
    static string Circle(double x, double y, double r) =>
        FormattableString.Invariant($"M{x - r},{y} A{r},{r} 0 1 0 {x + r},{y} A{r},{r} 0 1 0 {x - r},{y} Z ");

    public const string Grid = "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z";
    public const string Box = "M21,8 L12,3 L3,8 L12,13 Z M3,8 V16 L12,21 L21,16 V8 M12,13 V21";
    public const string Update = "M12,20 V9 M7,14 L12,9 L17,14 M5,4 H19";
    public const string Download = "M12,4 V15 M7,10 L12,15 L17,10 M5,20 H19";
    public const string Shield = "M12,3 L4.5,6 V12 C4.5,16.5 7.8,19.6 12,21 C16.2,19.6 19.5,16.5 19.5,12 V6 Z M9,12 L11,14 L15,10";
    public static readonly string SearchWide = Circle(11, 11, 7) + "M20,20 L16.5,16.5";
    public static readonly string Gear = Circle(12, 12, 3)
        + "M12,3 V5.5 M12,18.5 V21 M3,12 H5.5 M18.5,12 H21 M5.6,5.6 L7.4,7.4 M16.6,16.6 L18.4,18.4 M5.6,18.4 L7.4,16.6 M16.6,7.4 L18.4,5.6";
    public const string Mic = "M9,6 A3,3 0 0 1 15,6 V11 A3,3 0 0 1 9,11 Z M5,11 A7,7 0 0 0 19,11 M12,18 V21";
    public const string Speaker = "M11,5 L6,9 H3 V15 H6 L11,19 Z M15.5,8.5 A5,5 0 0 1 15.5,15.5 M18.5,5.5 A9,9 0 0 1 18.5,18.5";
    public const string Bot = "M7,8 H17 A3,3 0 0 1 20,11 V17 A3,3 0 0 1 17,20 H7 A3,3 0 0 1 4,17 V11 A3,3 0 0 1 7,8 Z M12,4 V8 M9,14 V14.5 M15,14 V14.5";
    public const string Bolt = "M13,2 L4,14 H11 L10,22 L19,10 H12 Z";
    // La caja de escribir (la Terminal y el Chat): adjuntar, el modelo, el especialista y los modos de permisos.
    public const string Attach = "M20,11.5 L12.5,19 A5,5 0 0 1 5.5,12 L13,4.5 A3.5,3.5 0 0 1 18,9.5 L10.5,17 A2,2 0 0 1 7.5,14 L14.5,7";
    public const string Model = "M8.5,6 H15.5 A2.5,2.5 0 0 1 18,8.5 V15.5 A2.5,2.5 0 0 1 15.5,18 H8.5 A2.5,2.5 0 0 1 6,15.5 V8.5 A2.5,2.5 0 0 1 8.5,6 Z M10,2.5 V5.5 M14,2.5 V5.5 M10,18.5 V21.5 M14,18.5 V21.5 M2.5,10 H5.5 M2.5,14 H5.5 M18.5,10 H21.5 M18.5,14 H21.5";
    public static readonly string Specialist = Circle(10, 8, 3.5) + "M3.5,20 A6.5,6.5 0 0 1 16.5,20 M19,3 V8 M16.5,5.5 H21.5";
    public static readonly string Ask = Circle(12, 12, 9) + "M9.6,9.4 A2.5,2.5 0 1 1 13,11.8 C12.4,12.1 12,12.6 12,13.3 V13.7 M12,17 H12.01";
    public const string Plan = "M7,4 H17 A2,2 0 0 1 19,6 V19 A2,2 0 0 1 17,21 H7 A2,2 0 0 1 5,19 V6 A2,2 0 0 1 7,4 Z M9,3.5 H15 V5.5 H9 Z M9,10 H15 M9,14 H15 M9,18 H12";
    public static readonly string Paw = Circle(7, 10, 2) + Circle(17, 10, 2) + Circle(10, 5.5, 1.8) + Circle(14, 5.5, 1.8)
        + "M8,17 C8,14 10,12 12,12 C14,12 16,14 16,17 C16,20 14,20 12,20 C10,20 8,20 8,17 Z";
    public static readonly string Music = "M9,18 V5 L21,3 V16 " + Circle(6, 18, 3) + Circle(18, 16, 3);
    public const string Wave = "M3,12 H5 M7,8 V16 M11,5 V19 M15,8 V16 M19,11 V13";
    public const string Refresh = "M19.5,12 A7.5,7.5 0 1 1 17.3,6.7 M17.5,3 V7 H13.5";
    public const string Package = "M14,3 H6 A2,2 0 0 0 4,5 V19 A2,2 0 0 0 6,21 H18 A2,2 0 0 0 20,19 V9 Z M14,3 V9 H20 M12,18 V12 M9,15 L12,18 L15,15";
    public const string Sliders = "M4,6 H13 M17,6 H20 M4,12 H7 M11,12 H20 M4,18 H15 M19,18 H20 M15,4 V8 M9,10 V14 M17,16 V20";

    // Los que estaban repetidos en varias vistas.
    public const string CopyText = "M9,9 H18 A1,1 0 0 1 19,10 V19 A1,1 0 0 1 18,20 H9 A1,1 0 0 1 8,19 V10 A1,1 0 0 1 9,9 Z M5,15 V5 A1,1 0 0 1 6,4 H15";
    public const string Stop = "M8.5,7 H15.5 A1.5,1.5 0 0 1 17,8.5 V15.5 A1.5,1.5 0 0 1 15.5,17 H8.5 A1.5,1.5 0 0 1 7,15.5 V8.5 A1.5,1.5 0 0 1 8.5,7 Z";
    public const string CanvasDoc = "M4,4 H20 A1,1 0 0 1 21,5 V19 A1,1 0 0 1 20,20 H4 A1,1 0 0 1 3,19 V5 A1,1 0 0 1 4,4 Z M3,9 H21 M10,9 V20 M13,13 H18 M13,16.5 H16.5";
    public const string Cross = "M7,7 L17,17 M17,7 L7,17";
    public const string UpDown = "M7,9 L12,4 L17,9 M7,15 L12,20 L17,15";
    public const string FileFolder = "M3.5,7 A2,2 0 0 1 5.5,5 H9.5 L11.5,7 H18.5 A2,2 0 0 1 20.5,9 V17 A2,2 0 0 1 18.5,19 H5.5 A2,2 0 0 1 3.5,17 Z";
    public const string File = "M7,3 H14 L19,8 V20 A1,1 0 0 1 18,21 H7 A1,1 0 0 1 6,20 V4 A1,1 0 0 1 7,3 Z M14,3 V8 H19";
    public const string Branch = "M6,3.8 A2.2,2.2 0 1 0 6.01,3.8 Z M6,15.8 A2.2,2.2 0 1 0 6.01,15.8 Z M18,5.8 A2.2,2.2 0 1 0 18.01,5.8 Z M6,8.2 V15.8 M18,10.2 C18,14.2 12,13.2 7,16.2";
    public const string Cube = "M12,3.5 L19.5,7.5 V16.5 L12,20.5 L4.5,16.5 V7.5 Z M4.5,7.5 L12,11.5 L19.5,7.5 M12,11.5 V20.5";
    public const string ArrowRight = "M5,12 H19 M13,6 L19,12 L13,18";
    public const string Blocked = "M12,3 A9,9 0 1 0 12.01,3 Z M5.6,5.6 L18.4,18.4";
}
