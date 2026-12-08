namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// Una pregunta que no se puede pasar por alto, dentro de la ventana: oscurece lo de atrás y ofrece dos caminos. El foco
/// empieza en el que no pierde nada (no), para que un Intro suelto no detenga nada; Esc o tocar afuera también es no.
/// También: un aviso con un solo botón (Tell), un campo para escribir (AskText) y un «trabajando…» mientras algo tarda (Busy).
/// </summary>
static class ConfirmCard
{
    /// <summary>Lo que se ve del texto antes de desplazarse (una lista larga no saca los botones de la ventana).</summary>
    const double TextMaxHeight = 340;

    public static Task<bool> Ask(Control anchor, Ink ink, string title, string text, string yes, string no)
    {
        if (Ui.Host(anchor) is not { } host) return Task.FromResult(true);
        var done = new TaskCompletionSource<bool>();
        Border scrim = null!;
        var stay = Button(no, ink.Pill, ink.Text, () => Finish(false));
        // En oscuro el rojo es claro: la letra va oscura, como en los otros botones de peligro.
        var go = Button(yes, ink.Danger, ink.Dark ? new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x13)) : Brushes.White, () => Finish(true));
        scrim = Show(host, ink, title, Body(ink, text), [go, stay], () => Finish(false));

        void Finish(bool answer)
        {
            host.Children.Remove(scrim);
            done.TrySetResult(answer);
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(() => stay.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
        return done.Task;
    }

    /// <summary>Un aviso con un solo botón (lo que pasó, por qué no se pudo…).</summary>
    public static Task Tell(Control anchor, Ink ink, string title, string text, string ok)
    {
        if (Ui.Host(anchor) is not { } host) return Task.CompletedTask;
        var done = new TaskCompletionSource();
        Border scrim = null!;
        var button = Button(ok, ink.Accent, Ink.On(ink.Accent), () => Finish());
        scrim = Show(host, ink, title, Body(ink, text), [button], Finish);

        void Finish()
        {
            host.Children.Remove(scrim);
            done.TrySetResult();
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(() => button.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
        return done.Task;
    }

    /// <summary>
    /// Un campo para escribir, con su explicación arriba: devuelve lo escrito (puede ser vacío) o null si se canceló. multiline:
    /// varias líneas (Intro agrega una línea y se guarda con el botón o Ctrl+Intro).
    /// </summary>
    public static Task<string?> AskText(Control anchor, Ink ink, string title, string text, string value, string hint, string save, string cancel, bool multiline = false)
    {
        if (Ui.Host(anchor) is not { } host) return Task.FromResult<string?>(null);
        var done = new TaskCompletionSource<string?>();
        Border scrim = null!;
        var box = new TextBox
        {
            Text = value,
            PlaceholderText = hint,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MinHeight = multiline ? 76 : 0,
            MaxHeight = 200,
            FontFamily = Ink.Mono,
            FontSize = 12.5,
        };
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(Body(ink, text));
        body.Children.Add(box);
        var stay = Button(cancel, ink.Pill, ink.Text, () => Finish(null));
        var go = Button(save, ink.Accent, Ink.On(ink.Accent), () => Finish(box.Text ?? ""));
        scrim = Show(host, ink, title, body, [go, stay], () => Finish(null));
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || multiline && !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            e.Handled = true;
            Finish(box.Text ?? "");
        };

        void Finish(string? answer)
        {
            host.Children.Remove(scrim);
            done.TrySetResult(answer);
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            box.CaretIndex = box.Text?.Length ?? 0;
        }, Avalonia.Threading.DispatcherPriority.Loaded);
        return done.Task;
    }

    /// <summary>Un «trabajando…» que cubre la ventana mientras algo tarda; se quita con Dispose.</summary>
    public static IDisposable Busy(Control anchor, Ink ink, string text)
    {
        if (Ui.Host(anchor) is not { } host) return new Done(() => { });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(new ProgressBar { IsIndeterminate = true, Width = 60, MinWidth = 60, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(Ui.Text(text, 13, ink.Secondary));
        var scrim = Show(host, ink, null, row, [], null);
        return new Done(() => host.Children.Remove(scrim));
    }

    sealed class Done(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    static Control Body(Ink ink, string text) => new ScrollViewer
    {
        MaxHeight = TextMaxHeight,
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        Content = new TextBlock { Text = text, FontFamily = Ink.Sans, FontSize = 13, Foreground = ink.Secondary, TextWrapping = TextWrapping.Wrap },
    };

    /// <summary>La tarjeta sobre el fondo oscurecido. dismiss: lo que hacen Esc y tocar afuera (null: nada, como en Busy).</summary>
    static Border Show(Panel host, Ink ink, string? title, Control body, IReadOnlyList<Border> buttons, Action? dismiss)
    {
        var scrim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)), Focusable = true };
        // La ventana puede ser una grilla: la cubre entera, no solo su primera casilla.
        Grid.SetRowSpan(scrim, 99);
        Grid.SetColumnSpan(scrim, 99);
        var panel = new StackPanel { Spacing = 8 };
        if (title is not null)
            panel.Children.Add(new TextBlock { Text = title, FontFamily = Ink.Display, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = ink.Text, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(body);
        if (buttons.Count > 0)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var button in buttons) row.Children.Add(button);
            panel.Children.Add(row);
        }
        var card = new Border
        {
            Child = panel,
            Width = 420,
            Padding = new Thickness(20, 18),
            Margin = new Thickness(16),
            CornerRadius = new CornerRadius(14),
            Background = ink.Raised,
            BorderBrush = ink.Hairline,
            BorderThickness = new Thickness(1),
            BoxShadow = BoxShadows.Parse(ink.Dark ? "0 14 34 0 #40000000" : "0 14 34 0 #24000000"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // Tab queda dentro de la tarjeta, y lo que se toca en ella no cuenta como tocar afuera.
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
        card.PointerPressed += (_, e) => e.Handled = true;
        scrim.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            dismiss?.Invoke();
        };
        scrim.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || dismiss is null) return;
            e.Handled = true;
            dismiss();
        };
        scrim.Child = card;
        host.Children.Add(scrim);
        return scrim;
    }

    static Border Button(string text, IBrush background, IBrush foreground, Action onClick)
    {
        var label = Ui.Text(text, 13, foreground, FontWeight.SemiBold);
        var button = Ui.Press(label, onClick, (b, on) => b.Opacity = on ? 0.88 : 1, text);
        button.Background = background;
        button.Height = 34;
        button.Padding = new Thickness(14, 0);
        button.CornerRadius = new CornerRadius(999);
        return button;
    }
}
