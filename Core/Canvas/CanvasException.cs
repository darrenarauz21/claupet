namespace Claupet;

/// <summary>Una operación que no se puede hacer, con un mensaje que le sirve al modelo para corregirla. Aparte, para que cpt (Claupet.Cli) la enlace sola.</summary>
sealed class CanvasException(string message) : Exception(message);
