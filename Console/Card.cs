namespace Claupet;

using Avalonia;
using Avalonia.Controls;

/// <summary>
/// Una tarjeta de la Console: el fondo levantado (Raised), el borde fino (Hairline) y las esquinas redondeadas, como todas.
/// Se usa como un Border (Child, Padding, Width, BoxShadow…); antes cada vista ponía esos cuatro valores a mano.
/// </summary>
sealed class Card : Border
{
    public Card(Ink ink, double radius = 14)
    {
        Background = ink.Raised;
        BorderBrush = ink.Hairline;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(radius);
    }

    /// <summary>Con los estilos de un Border, como antes.</summary>
    protected override Type StyleKeyOverride => typeof(Border);
}
