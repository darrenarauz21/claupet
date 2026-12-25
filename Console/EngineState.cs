namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// El estado «falta la vista web» que comparten el Navegador (sin motor) y las páginas vivas de Canvas (la pizarra y la
/// mesa de trabajo sin WebView2, o si WebView2 falló): un ícono, qué falta, por qué y cómo seguir, con «Descargar
/// WebView2» (en Windows) y «Reintentar».
/// </summary>
static class EngineState
{
    /// <summary>La página de Microsoft para instalar WebView2 (se abre en el navegador del sistema).</summary>
    public const string WebView2Download = "https://developer.microsoft.com/microsoft-edge/webview2/";

    /// <param name="download">Con el botón para descargar WebView2.</param>
    /// <param name="retry">Si va: el botón «Reintentar».</param>
    public static StackPanel Build(Ink ink, string icon, string title, string help, string? detail = null, bool download = false, Action? retry = null)
    {
        var panel = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(Ui.Icon(icon, icon == Icons.Warn ? ink.Warn : ink.Tertiary, 28, 1.6));
        panel.Children.Add(Paragraph(title, ink.Text, 15, FontWeight.SemiBold));
        panel.Children.Add(Paragraph(help, ink.Secondary, 13.5));
        if (detail is { Length: > 0 }) panel.Children.Add(Paragraph(detail, ink.Tertiary, 12));
        if (Buttons(ink, download, retry) is { } buttons)
        {
            buttons.Margin = new Thickness(0, 4, 0, 0);
            panel.Children.Add(buttons);
        }
        return panel;
    }

    /// <summary>«Descargar WebView2» (el principal) y «Reintentar», en una fila; null si no va ninguno.</summary>
    public static StackPanel? Buttons(Ink ink, bool download, Action? retry, bool small = false)
    {
        if (!download && retry is null) return null;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        if (download) row.Children.Add(Button(ink, L.T("Descargar WebView2"), () => Shell.Open(WebView2Download), primary: true, small));
        if (retry is not null) row.Children.Add(Button(ink, L.T("Reintentar"), retry, primary: !download, small));
        return row;
    }

    static Border Button(Ink ink, string label, Action run, bool primary, bool small)
    {
        var button = Ui.Press(Ui.Text(label, small ? 12.5 : 13, primary ? Ink.On(ink.Accent) : ink.Text, FontWeight.SemiBold), run,
            primary ? (b, on) => b.Opacity = on ? 0.88 : 1 : (b, on) => b.Background = on ? ink.Track : ink.Pill, label);
        button.Background = primary ? ink.Accent : ink.Pill;
        button.CornerRadius = new CornerRadius(999);
        button.Height = small ? 28 : 34;
        button.Padding = new Thickness(small ? 12 : 16, 0);
        return button;
    }

    static TextBlock Paragraph(string text, IBrush brush, double size, FontWeight weight = FontWeight.Normal)
    {
        var block = Ui.Text(text, size, brush, weight);
        block.TextWrapping = TextWrapping.Wrap;
        block.TextTrimming = TextTrimming.None;
        block.TextAlignment = TextAlignment.Center;
        block.HorizontalAlignment = HorizontalAlignment.Center;
        return block;
    }
}
