using System.Reflection;
using Avalonia.Controls;
using Avalonia.Input;
using TextBox = Avalonia.Controls.TextBox;
using KeyEventArgs = Avalonia.Input.KeyEventArgs;

namespace Claupet.Tests;

/// <summary>
/// La tarjeta de la isla que pide un texto (island/ask de una extensión): Enter o «Enviar» responden lo escrito, sin
/// nada escrito no responde, otra pregunta o descartarla responden null, y el campo vuelve a ser el del chat con lo que
/// tenía.
/// </summary>
public sealed class IslaPreguntaTests
{
    static TextBox Field(IslandWindow island) =>
        (TextBox)typeof(IslandWindow).GetField("_box", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(island)!;

    static void Enter(TextBox box) => box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });

    [Fact]
    public void EnterRespondeLoEscritoYVuelveElBorradorDelChat() => Headless.Run(() =>
    {
        var island = new IslandWindow();
        try
        {
            var box = Field(island);
            box.Text = "borrador del chat";
            var asked = island.Ask("¿Cómo se llama?", "De la extensión «Prueba»", "Su nombre…", "An");
            Assert.Equal("An", box.Text);

            box.Text = "   ";
            Enter(box);
            Assert.False(asked.IsCompleted); // sin nada escrito, sigue esperando

            box.Text = " Ana ";
            Enter(box);
            Assert.True(asked.IsCompleted);
            Assert.Equal("Ana", asked.Result);
            Assert.Equal("borrador del chat", box.Text);
        }
        finally { island.Close(); }
    });

    [Fact]
    public void OtraPreguntaODescartarlaRespondenNull() => Headless.Run(() =>
    {
        var island = new IslandWindow();
        try
        {
            var box = Field(island);
            box.Text = "borrador";
            var first = island.Ask("Primera", "", "…", null);
            box.Text = "a medio escribir";
            var choose = island.Choose("¿Sí o no?", "", [("si", "Sí"), ("no", "No")], "si");
            Assert.True(first.IsCompleted);
            Assert.Null(first.Result);
            Assert.Equal("borrador", box.Text);
            island.CancelChoice(choose);
            Assert.Null(choose.Result);

            var second = island.Ask("Segunda", "", "…", "algo");
            island.CancelChoice(second);
            Assert.Null(second.Result);
            Assert.Equal("borrador", box.Text);
        }
        finally { island.Close(); }
    });
}
