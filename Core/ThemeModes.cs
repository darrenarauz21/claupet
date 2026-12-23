namespace Claupet;

/// <summary>El modo de Ajustes › Apariencia › Temas: claro, oscuro o el que tenga el sistema. Vale con cualquier color y tema.</summary>
static class ThemeModes
{
    public const string System = "system", Light = "light", Dark = "dark";

    public static IEnumerable<(string Id, string Label)> Choices() =>
        [(System, L.T("Como el sistema")), (Light, L.T("Claro")), (Dark, L.T("Oscuro"))];

    /// <summary>Ese modo, o el del sistema si no se conoce (un archivo de otra versión).</summary>
    public static string Known(string? mode) => mode is Light or Dark ? mode : System;

    public static string Label(string? mode) => Choices().First(c => c.Id == Known(mode)).Label;
}
