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
            var asked = island.Ask("¿Cómo se llama?", "De la extensión «Prueba»", new AskField("Su nombre…", "An"));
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
            var first = island.Ask("Primera", "", new AskField());
            box.Text = "a medio escribir";
            var choose = island.Choose("¿Sí o no?", "", [("si", "Sí"), ("no", "No")], "si");
            Assert.True(first.IsCompleted);
            Assert.Null(first.Result);
            Assert.Equal("borrador", box.Text);
            island.CancelChoice(choose);
            Assert.Null(choose.Result);

            var second = island.Ask("Segunda", "", new AskField(Value: "algo"));
            island.CancelChoice(second);
            Assert.Null(second.Result);
            Assert.Equal("borrador", box.Text);
        }
        finally { island.Close(); }
    });

    [Fact]
    public void LoSecretoVaOcultoYNoLlegaAlChat() => Headless.Run(() =>
    {
        var island = new IslandWindow();
        try
        {
            var box = Field(island);
            var sent = new List<string>();
            island.Asked += sent.Add;
            box.Text = "borrador";
            var asked = island.Ask("Prueba quiere usar una clave", "", new AskField("PIN", Secret: true, Accept: "Permitir", Cancel: "No permitir"));
            Assert.NotEqual(default, box.PasswordChar);
            box.Text = "2468";

            // Se va al chat sin responder: el campo es el del chat, sin el PIN, y deshacer no lo trae.
            island.FocusChat();
            Assert.Equal("borrador", box.Text);
            Assert.Equal(default, box.PasswordChar);
            box.Undo();
            Assert.DoesNotContain("2468", box.Text);
            box.Text = "hola";
            Enter(box);
            Assert.Equal(["hola"], sent);
            box.Text = "otro borrador";
            Assert.False(asked.IsCompleted);

            // Al volver, el campo empieza vacío y oculto.
            island.ShowPending();
            Assert.Equal("", box.Text);
            Assert.NotEqual(default, box.PasswordChar);
            box.Text = "246810";
            Enter(box);
            Assert.Equal("246810", asked.Result);
            Assert.Equal("otro borrador", box.Text);
            Assert.Equal(default, box.PasswordChar);
            box.Undo();
            Assert.DoesNotContain("2468", box.Text);

            // La descartan estando en el chat: lo escrito ahí se queda.
            var second = island.Ask("Otra", "", new AskField(Secret: true));
            island.FocusChat();
            box.Text = "a medio escribir";
            island.CancelChoice(second);
            Assert.Null(second.Result);
            Assert.Equal("a medio escribir", box.Text);
        }
        finally { island.Close(); }
    });
}
