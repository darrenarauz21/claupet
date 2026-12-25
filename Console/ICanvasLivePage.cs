namespace Claupet;

using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;

/// <summary>
/// Una página viva de Claupet Canvas (la pizarra, la mesa de trabajo, una sección HTML, SVG o Mermaid, la vista previa
/// del editor), sin importar el motor que la muestra: en Windows, CanvasLivePage (WebView2). Los paneles solo la usan
/// por aquí y la crean con CanvasLive.Create, así otro motor puede tomar su lugar sin cambiarlos.
/// </summary>
interface ICanvasLivePage
{
    /// <summary>El control que se pone en el panel.</summary>
    Control View { get; }

    /// <summary>La página que muestra: si no cambió, el canvas la reusa al redibujarse (sin volver a cargarla).</summary>
    string Html { get; }

    /// <summary>Llena el lugar que le dan (la pizarra, la mesa) en vez de medir su contenido.</summary>
    bool Fill { get; }

    /// <summary>
    /// El archivo que carga: Canvas en vivo lo reescribe y la recarga en su lugar (Reload), así la página anterior queda a
    /// la vista hasta que la nueva está lista.
    /// </summary>
    string File { get; }

    /// <summary>
    /// Mientras un agente la construye (Canvas en vivo), el marco solo crece, en 200 ms. Un motor que no puede animar su
    /// alto lo cambia de una vez; todos tienen que respetar que no se achique.
    /// </summary>
    bool GrowOnly { get; set; }

    /// <summary>El alto que ocupa en el panel (las que no llenan su lugar lo ajustan a su contenido).</summary>
    double Height { get; set; }

    /// <summary>
    /// El radio de sus esquinas de abajo, cuando llega hasta el borde redondeado de su panel (0: rectas). Solo lo hace
    /// CanvasLivePage: los demás motores la dejan recta.
    /// </summary>
    double BottomRadius { get; set; }

    /// <summary>La rueda que la página no usó, en píxeles: el canvas se desplaza eso.</summary>
    event Action<double>? Wheel;

    /// <summary>El motor no arrancó: el canvas apaga todas las páginas vivas.</summary>
    event Action? Failed;

    /// <summary>Esta página sola se cayó o no estuvo lista a tiempo: solo ella vuelve a lo de sin página viva.</summary>
    event Action? PageFailed;

    /// <summary>Un mensaje de una página que llena su lugar (la pizarra, la mesa): un objeto con «t».</summary>
    event Action<JsonElement>? Message;

    /// <summary>El color de detrás (el del panel): se ve mientras la página carga.</summary>
    void SetBackground(Color color);

    /// <summary>Vuelve a medir y a acomodarse: lo que flota encima cambió, o la página se movió.</summary>
    void Refit();

    /// <summary>Vuelve a cargar su página, que ya se reescribió en el disco con html.</summary>
    void Reload(string html);

    /// <summary>Le manda un mensaje (JSON) a la página; si todavía no está lista, cuando lo esté.</summary>
    void Post(string json);

    /// <summary>Le pasa el foco del teclado a la página.</summary>
    void FocusPage();
}
