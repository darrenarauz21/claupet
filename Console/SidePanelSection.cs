namespace Claupet;

using Avalonia.Controls;

/// <summary>
/// Una sección de la Console con un panel propio a su derecha (hoy, la Terminal: Ramas, Cambios, Procesos, Historial).
/// Con el Navegador al lado, la Console se lo pide afuera (SideOutside) y lo pone después del Navegador: [sección]
/// [Navegador] [panel]. Sin el Navegador al lado, el panel vuelve adentro, como siempre. La sección no se rehace por eso:
/// el mismo panel cambia de lugar.
/// </summary>
interface ISidePanelSection
{
    /// <summary>La Console quiere el panel afuera (true) o adentro (false).</summary>
    bool SideOutside { get; set; }

    /// <summary>El panel para poner afuera: null si está cerrado, si lo que se ve no lleva panel o si va adentro.</summary>
    Control? OutsideSide { get; }

    /// <summary>Cambió el panel de afuera (se abrió, se cerró o se rehízo): la Console pone el nuevo (o lo quita).</summary>
    event Action? SideChanged;
}
