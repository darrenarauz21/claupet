using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using A = Avalonia.Controls;
using Point = Avalonia.Point;

namespace Claupet.Tests;

/// <summary>
/// La conversación vacía del chat de la Console: el saludo al medio de lo que hay sobre la caja, pedidos para empezar
/// que quedan en la caja al tocarlos, y sin botones que no hacen nada.
/// </summary>
public sealed class ChatVistaTests
{
    [Fact]
    public void UnPedidoParaEmpezarQuedaEnLaCaja() => Headless.Run(() =>
    {
        var pane = new ChatPane();
        pane.SetInk(Ink.For(true));
        var window = new A.Window { Width = 1100, Height = 720, Content = pane };
        window.Show();
        try
        {
            pane.Show(new ChatView(ConsoleLink.QuickChat, "Conversación rápida", [], null, false, "Sonnet", false, "La de la nubecita."));
            Dispatcher.UIThread.RunJobs();
            Headless.Frame(window);
            var texts = pane.GetLogicalDescendants().OfType<A.TextBlock>().ToList();
            var starter = texts.Single(t => t.Text == L.T("¿Qué clima hará hoy?"));
            // El saludo, a media altura (no pegado arriba, con un hueco hasta la caja).
            var title = texts.Single(t => t.Text == L.T("¿En qué le ayudo?"));
            var top = title.TranslatePoint(default, pane)!.Value.Y;
            Assert.True(top > 150, $"El saludo está a {top} del borde de arriba");

            var center = starter.TranslatePoint(new Point(starter.Bounds.Width / 2, starter.Bounds.Height / 2), window)!.Value;
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var box = pane.GetLogicalDescendants().OfType<A.TextBox>().Single();
            Assert.Equal(L.T("¿Qué clima hará hoy?"), box.Text);

            // Adjuntar y el micrófono no se ven mientras no hacen nada.
            Assert.DoesNotContain(pane.GetLogicalDescendants().OfType<A.Control>(),
                c => Avalonia.Automation.AutomationProperties.GetName(c) is "Adjuntar un archivo" or "Hablar");
        }
        finally { window.Close(); }
    });
}
