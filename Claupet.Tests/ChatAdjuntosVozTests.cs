using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using A = Avalonia.Controls;
using Point = Avalonia.Point;

namespace Claupet.Tests;

/// <summary>
/// El chat de la Console adjunta archivos (el asistente los lee) y le habla con el micrófono de la bandeja: lo oído queda
/// en la caja.
/// </summary>
public sealed class ChatAdjuntosVozTests
{
    [Fact]
    public void LosAdjuntosQuedanEnLaConversacionYElAsistenteLosLee()
    {
        using var dir = new TempDir();
        var a = dir.Write("informe.md", "# Informe");
        var b = dir.Write("datos.csv", "a,b");
        var other = dir.Write("otra/notas.txt", "x");

        Assert.Equal("¿qué dice?", ChatAttachments.Turn("¿qué dice?", []));
        Assert.Equal("¿qué dice?\n\n" + L.T("Adjunto: {0}", "informe.md"), ChatAttachments.Turn("¿qué dice?", [a]));
        Assert.Equal(L.T("Adjuntos: {0}", "informe.md, datos.csv"), ChatAttachments.Turn("", [a, b]));

        // Uno: lee ese archivo; varios de una carpeta: la carpeta, y se le dice cuáles.
        Assert.Equal(a, ChatAttachments.Target([a]));
        Assert.Equal(dir.Path, ChatAttachments.Target([a, b]));
        Assert.Equal(L.T("Mira estos archivos de la carpeta: {0}", "informe.md, datos.csv") + "\n\ncompáralos", ChatAttachments.Prompt("compáralos", [a, b]));
        // De carpetas distintas: solo el primero (no se le abre una carpeta de arriba entera).
        Assert.Equal(a, ChatAttachments.Target([a, other]));
        Assert.Equal("compáralos", ChatAttachments.Prompt("compáralos", [a, other]));
        // Los que ya no existen no van.
        Assert.Equal([a], ChatAttachments.Usable([a, Path.Combine(dir.Path, "borrado.txt"), a]));
    }

    static (ChatPane Pane, A.Window Window, List<ConsoleMessage> Sent) Open()
    {
        var pane = new ChatPane();
        pane.SetInk(Ink.For(true));
        var window = new A.Window { Width = 1000, Height = 700, Content = pane };
        window.Show();
        var sent = new List<ConsoleMessage>();
        pane.Request += sent.Add;
        pane.Show(new ChatView("c1", "Chat", [], null, false, "Sonnet", false));
        Dispatcher.UIThread.RunJobs();
        Headless.Frame(window);
        return (pane, window, sent);
    }

    static void Click(A.Window window, A.Control control)
    {
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Headless.Frame(window);
    }

    static A.Control Named(ChatPane pane, string name) =>
        pane.GetLogicalDescendants().OfType<A.Control>().First(c => Avalonia.Automation.AutomationProperties.GetName(c) == name);

    [Fact]
    public void LoAdjuntadoVaConElPedidoYSeQuitaConSuX() => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var a = dir.Write("informe.md", "# Informe");
        var b = dir.Write("datos.csv", "a,b");
        var other = dir.Write("otra/notas.txt", "x");
        var (pane, window, sent) = Open();
        try
        {
            pane.AddFiles([a, b]);
            Headless.Frame(window);
            Assert.Equal([a, b], pane.Files);
            Assert.Contains(pane.GetLogicalDescendants().OfType<A.TextBlock>(), t => t.Text == "informe.md");
            // La × lo quita.
            Click(window, Named(pane, L.T("Quitar {0}", "datos.csv")));
            Assert.Equal([a], pane.Files);
            // De otra carpeta: reemplaza a los de antes.
            pane.AddFiles([other]);
            Assert.Equal([other], pane.Files);

            // Sin texto también se envía; los adjuntos van con el pedido y la caja queda vacía.
            var box = pane.GetLogicalDescendants().OfType<A.TextBox>().Single();
            box.Focus();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var send = Assert.Single(sent, m => m.Type == ConsoleLink.ChatSend);
            Assert.Equal(("c1", ""), (send.Key, send.Value));
            Assert.Equal([other], send.Files!);
            Assert.Empty(pane.Files);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void LoQueSeOyeQuedaEnLaCaja() => Headless.Run(() =>
    {
        var (pane, window, sent) = Open();
        try
        {
            Click(window, Named(pane, L.T("Hablar")));
            Assert.Contains(sent, m => m is { Type: ConsoleLink.ChatMic, Key: "c1" });

            pane.Voice(new ConsoleMessage { Type = ConsoleLink.ChatVoice, Key = "c1", Token = ConsoleLink.VoiceListening, Value = "Envía al callar" });
            Assert.Contains(pane.GetLogicalDescendants().OfType<A.TextBlock>(), t => t.Text == L.T("Escuchando… {0}", "Envía al callar"));
            pane.Voice(new ConsoleMessage { Type = ConsoleLink.ChatVoice, Key = "c1", Token = ConsoleLink.VoicePartial, Value = "qué clima" });
            Assert.Contains(pane.GetLogicalDescendants().OfType<A.TextBlock>(), t => t.Text == "«qué clima»");

            var box = pane.GetLogicalDescendants().OfType<A.TextBox>().Single();
            box.Text = "Oye,";
            pane.Voice(new ConsoleMessage { Type = ConsoleLink.ChatVoice, Key = "c1", Token = ConsoleLink.VoiceHeard, Value = "¿qué clima hará hoy?" });
            Assert.Equal("Oye, ¿qué clima hará hoy?", box.Text);
            Assert.Contains(pane.GetLogicalDescendants().OfType<A.TextBlock>(), t => t.Text == L.T("Intro envía · Mayús+Intro, otra línea"));
            // No se envía solo: lo oído espera el Intro.
            Assert.DoesNotContain(sent, m => m.Type == ConsoleLink.ChatSend);

            // Un aviso de la bandeja (sin micrófono) se ve al lado; lo de otra conversación no toca esta caja.
            pane.Voice(new ConsoleMessage { Type = ConsoleLink.ChatVoice, Key = "c1", Token = ConsoleLink.VoiceOff, Value = "Encienda el micrófono." });
            Assert.Contains(pane.GetLogicalDescendants().OfType<A.TextBlock>(), t => t.Text == "Encienda el micrófono.");
            pane.Voice(new ConsoleMessage { Type = ConsoleLink.ChatVoice, Key = "otra", Token = ConsoleLink.VoiceHeard, Value = "nada" });
            Assert.Equal("Oye, ¿qué clima hará hoy?", box.Text);
        }
        finally { window.Close(); }
    });
}
