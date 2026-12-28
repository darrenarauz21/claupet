namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// Los errores de la consola de la página (BrowserConsole, que llena BrowserConsoleCapture). En la barra, un contador con
/// los errores (y las advertencias aparte, más discretas), solo si hay alguno. Al tocarlo se abre un cajón abajo con la
/// lista (tipo, mensaje, archivo:línea y hora), los filtros Errores, Advertencias y Todo, y sus acciones: conservar al
/// recargar, copiar, limpiar y «Pasar a la sesión», que deja el resumen en la caja de la sesión de la Terminal sin
/// enviarlo. Lo que dice la página se muestra como texto y nada más.
/// </summary>
sealed partial class BrowserPane
{
    readonly BrowserConsole _pageConsole = new();
    BrowserConsoleCapture _capture = null!;
    ConsoleFilter _filter = ConsoleFilter.All;
    bool _drawerOpen;
    /// <summary>El contador de la barra (rehecho con cada Build) y el cajón de abajo.</summary>
    Border _counter = new();
    readonly Border _drawer = new() { IsVisible = false, Margin = new Thickness(6, 0, 6, 6), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), ClipToBounds = true };
    /// <summary>La lista del cajón: se conserva entre tandas, así no pierde por dónde iba.</summary>
    readonly StackPanel _consoleRows = new();
    readonly ScrollViewer _consoleScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    /// <summary>La lista se rehace una vez por tanda (una página puede mandar muchos seguidos).</summary>
    bool _consoleQueued;
    /// <summary>Con el botón apretado sobre el cajón, se rehace al soltar: si no, el clic se perdía (ver PressGuard).</summary>
    PressGuard _drawerGuard = null!;

    /// <summary>
    /// «Pasar a la sesión»: pone el texto en la caja de la sesión de la Terminal, sin enviarlo. false si no hay una sesión
    /// de agente donde ponerlo. Lo conecta el panel.
    /// </summary>
    public Func<string, bool>? ToSession { get; set; }

    /// <summary>Lo que dijo la consola de la página de esta pestaña (para las herramientas del agente).</summary>
    public BrowserConsole PageConsole => _pageConsole;

    void StartConsole()
    {
        _capture = new BrowserConsoleCapture(_pageConsole);
        _consoleScroll.Content = _consoleRows;
        _drawerGuard = new PressGuard(_drawer, () => { if (_drawerOpen) RenderDrawer(); });
        // Puede llegar desde otro hilo (las herramientas del agente): la vista se rehace en el suyo.
        _pageConsole.Changed += () =>
        {
            if (Dispatcher.UIThread.CheckAccess()) QueueConsole();
            else Dispatcher.UIThread.Post(QueueConsole);
        };
        // El cajón ocupa más o menos un tercio de la pestaña.
        SizeChanged += (_, e) => _drawer.Height = Math.Clamp(e.NewSize.Height * 0.36, 150, 320);
    }

    void QueueConsole()
    {
        if (_consoleQueued) return;
        _consoleQueued = true;
        DispatcherTimer.RunOnce(ShowConsole, TimeSpan.FromMilliseconds(150));
    }

    /// <summary>Pone al día el contador y el cajón con lo que llegó (lo llama el reloj de QueueConsole; las pruebas, a mano).</summary>
    internal void ShowConsole()
    {
        _consoleQueued = false;
        RenderCounter();
        _drawerGuard.Run();
    }

    /// <summary>Abre o cierra el cajón de la consola.</summary>
    public void ToggleConsole()
    {
        _drawerOpen = !_drawerOpen;
        RenderCounter();
        RenderDrawer();
        QueueFit();
    }

    /// <summary>El cajón de la consola está abierto.</summary>
    public bool ConsoleOpen => _drawerOpen;

    // ── El contador de la barra ─────────────────────────────────────────────────────────────

    static string Count(int n) => n > 999 ? "999+" : n.ToString(System.Globalization.CultureInfo.CurrentCulture);

    void RenderCounter()
    {
        var errors = _pageConsole.Errors;
        var warnings = _pageConsole.Warnings;
        _counter.IsVisible = errors > 0 || warnings > 0 || _drawerOpen;
        if (!_counter.IsVisible)
        {
            _counter.Child = null;
            return;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (errors > 0)
        {
            row.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = _ink.Danger, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(Ui.Text(Count(errors), 12, _ink.Danger, FontWeight.SemiBold));
        }
        if (warnings > 0)
        {
            var warn = Ui.Icon(Icons.Warn, _ink.Tertiary, 13);
            if (errors > 0) warn.Margin = new Thickness(3, 0, 0, 0);
            row.Children.Add(warn);
            row.Children.Add(Ui.Text(Count(warnings), 12, _ink.Tertiary));
        }
        if (errors == 0 && warnings == 0) row.Children.Add(Ui.Icon(Icons.Check, _ink.Tertiary, 14, 2));
        _counter.Child = row;
        _counter.Background = _drawerOpen ? _ink.Pill : Brushes.Transparent;
        var tip = errors == 0 && warnings == 0
            ? L.T("Consola de la página: sin errores")
            : L.T("Consola de la página. Errores: {0}. Advertencias: {1}.", Count(errors), Count(warnings));
        ToolTip.SetTip(_counter, tip);
        Ui.AutomationName(_counter, tip);
    }

    // ── El cajón ────────────────────────────────────────────────────────────────────────────

    void RenderDrawer()
    {
        _drawer.IsVisible = _drawerOpen;
        if (!_drawerOpen)
        {
            _drawer.Child = null;
            return;
        }
        _drawer.Background = _ink.Raised;
        _drawer.BorderBrush = _ink.Hairline;
        var entries = _pageConsole.Filter(_filter);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        layout.Children.Add(DrawerHead(entries.Count > 0));

        Control body;
        if (entries.Count == 0)
        {
            var empty = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            empty.Children.Add(Ui.Icon(Icons.Check, _ink.Tertiary, 18, 2));
            empty.Children.Add(Ui.Text(_filter == ConsoleFilter.Warnings ? L.T("Sin advertencias en esta página") : L.T("Sin errores en esta página"),
                13, _ink.Secondary));
            body = empty;
            (_consoleScroll.Parent as Panel)?.Children.Remove(_consoleScroll);
        }
        else
        {
            // Si se estaba viendo el final, sigue viéndose el final con lo que llega; si no, queda donde estaba.
            var atEnd = _consoleScroll.Extent.Height <= _consoleScroll.Viewport.Height + 4
                || _consoleScroll.Offset.Y >= _consoleScroll.Extent.Height - _consoleScroll.Viewport.Height - 4;
            _consoleRows.Children.Clear();
            for (var i = 0; i < entries.Count; i++)
            {
                if (i > 0) _consoleRows.Children.Add(new Border { Height = 1, Background = _ink.Hairline, Margin = new Thickness(12, 0) });
                _consoleRows.Children.Add(Row(entries[i]));
            }
            (_consoleScroll.Parent as Panel)?.Children.Remove(_consoleScroll);
            if (atEnd) Dispatcher.UIThread.Post(_consoleScroll.ScrollToEnd, DispatcherPriority.Background);
            body = _consoleScroll;
        }
        Grid.SetRow(body, 1);
        layout.Children.Add(body);

        // Lo que conviene saber de la lista: que se descartaron mensajes, o que aquí se lee desde que terminó de cargar.
        var notes = new List<string>();
        if (_pageConsole.Dropped > 0) notes.Add(L.T("La página mandaba demasiados mensajes juntos. Descartados: {0}.", Count(_pageConsole.Dropped)));
        if (_web is not null && !_capture.FromStart && !OperatingSystem.IsWindows()) notes.Add(L.T("En este sistema, la consola se lee desde que la página termina de cargar."));
        if (notes.Count > 0)
        {
            var note = Ui.Text(string.Join("  ", notes), 11.5, _ink.Tertiary);
            note.TextWrapping = TextWrapping.Wrap;
            note.TextTrimming = TextTrimming.None;
            note.Margin = new Thickness(12, 4, 12, 8);
            Grid.SetRow(note, 2);
            layout.Children.Add(note);
        }
        _drawer.Child = layout;
    }

    /// <summary>Arriba del cajón: los filtros y, a la derecha, conservar al recargar, copiar, limpiar, pasar a la sesión y cerrar.</summary>
    Control DrawerHead(bool any)
    {
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(8, 6, 6, 4) };
        var filters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        filters.Children.Add(FilterPill(ConsoleFilter.Errors, L.T("Errores"), _pageConsole.Errors));
        filters.Children.Add(FilterPill(ConsoleFilter.Warnings, L.T("Advertencias"), _pageConsole.Warnings));
        filters.Children.Add(FilterPill(ConsoleFilter.All, L.T("Todo"), null));
        head.Children.Add(filters);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var keep = _pageConsole.KeepOnReload;
        actions.Children.Add(Ui.IconButton(_ink, Icons.Pin,
            keep ? L.T("Se conservan al recargar la página. Toque para que se limpien.") : L.T("Conservar al recargar la página"),
            () =>
            {
                _pageConsole.KeepOnReload = !_pageConsole.KeepOnReload;
                RenderDrawer();
            }, size: 28, glyph: 15, radius: 8, color: keep ? _ink.Accent : null, background: keep ? _ink.Pill : null));
        Border? copy = null;
        copy = Ui.IconButton(_ink, Icons.Copy, L.T("Copiar como texto"), () => CopyConsole(copy!), size: 28, glyph: 15, radius: 8);
        Enable(copy, any);
        actions.Children.Add(copy);
        var clear = Ui.IconButton(_ink, Icons.Trash, L.T("Limpiar"), _pageConsole.Clear, size: 28, glyph: 15, radius: 8);
        Enable(clear, _pageConsole.Entries.Count > 0 || _pageConsole.Dropped > 0);
        actions.Children.Add(clear);
        var send = Ui.IconButton(_ink, Icons.Bot, L.T("Pasar a la sesión de la Terminal (queda en su caja, sin enviar)"), PassToSession, size: 28, glyph: 15, radius: 8);
        Enable(send, any);
        actions.Children.Add(send);
        actions.Children.Add(Ui.IconButton(_ink, Icons.Cross, L.T("Cerrar la consola"), ToggleConsole, size: 28, glyph: 14, radius: 8));
        Grid.SetColumn(actions, 2);
        head.Children.Add(actions);
        return head;
    }

    Border FilterPill(ConsoleFilter filter, string label, int? count)
    {
        var on = _filter == filter;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        row.Children.Add(Ui.Text(label, 12.5, on ? _ink.Text : _ink.Secondary, on ? FontWeight.Medium : FontWeight.Normal));
        if (count is > 0) row.Children.Add(Ui.Text(Count(count.Value), 12, _ink.Tertiary));
        var pill = Ui.Press(row, () =>
        {
            _filter = filter;
            _consoleScroll.Offset = default;
            RenderDrawer();
        }, (b, hover) => b.Background = on ? _ink.Pill : hover ? Ui.Translucent(_ink.Pill, 0.6) : Brushes.Transparent, label);
        pill.Background = on ? _ink.Pill : Brushes.Transparent;
        pill.CornerRadius = new CornerRadius(8);
        pill.Padding = new Thickness(10, 0);
        pill.Height = 28;
        return pill;
    }

    /// <summary>Un mensaje: su marca, el texto (hasta cuatro líneas; entero al pasar el mouse) y abajo el tipo, de dónde salió y la hora.</summary>
    Control Row(ConsoleEntry entry)
    {
        var error = entry.Level == ConsoleLevel.Error;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(12, 7, 12, 7) };
        Control icon = error
            ? new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = _ink.Danger, Margin = new Thickness(3, 5, 11, 0) }
            : new Border { Child = Ui.Icon(Icons.Warn, _ink.Warn, 14), Margin = new Thickness(0, 1, 8, 0) };
        icon.VerticalAlignment = VerticalAlignment.Top;
        Ui.AutomationName(icon, entry.LevelLabel);
        row.Children.Add(icon);

        var text = new StackPanel { Spacing = 3 };
        var message = new SelectableTextBlock
        {
            Text = entry.Message.Length > 0 ? entry.Message : entry.KindLabel,
            FontFamily = Ink.Mono,
            FontSize = 12,
            Foreground = error ? _ink.Text : _ink.Secondary,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 4,
            TextTrimming = TextTrimming.CharacterEllipsis,
            SelectionBrush = Ui.Translucent(_ink.Accent, 0.35),
        };
        if (entry.Message.Length > 200 || entry.Message.Contains('\n'))
            ToolTip.SetTip(message, entry.Message.Length > 1200 ? entry.Message[..1200] + "…" : entry.Message);
        text.Children.Add(message);
        var meta = new List<string> { entry.KindLabel };
        if (entry.ShortSource is { } where) meta.Add(where);
        meta.Add(entry.Time.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
        var info = Ui.Text(string.Join("  ·  ", meta), 11.5, _ink.Tertiary);
        info.TextTrimming = TextTrimming.CharacterEllipsis;
        if (entry.Source is { } source) ToolTip.SetTip(info, source);
        text.Children.Add(info);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        if (entry.Count > 1)
        {
            var times = new Border
            {
                Child = Ui.Text("×" + Count(entry.Count), 11.5, _ink.Secondary, FontWeight.Medium),
                Background = _ink.Pill,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(7, 1),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Top,
            };
            ToolTip.SetTip(times, L.T("Se repitió {0} veces seguidas", Count(entry.Count)));
            Grid.SetColumn(times, 2);
            row.Children.Add(times);
        }
        return row;
    }

    /// <summary>Copia lo que se ve, como texto; el botón muestra un momento que se copió.</summary>
    void CopyConsole(Border button)
    {
        var entries = _pageConsole.Filter(_filter);
        if (entries.Count == 0) return;
        _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(BrowserConsole.ToText(entries));
        button.Child = Ui.Icon(Icons.Check, _ink.Accent, 15, 2);
        ToolTip.SetTip(button, L.T("Copiado"));
        DispatcherTimer.RunOnce(() =>
        {
            button.Child = Ui.Icon(Icons.Copy, _ink.Secondary, 15);
            ToolTip.SetTip(button, L.T("Copiar como texto"));
        }, TimeSpan.FromSeconds(1.5));
    }

    /// <summary>«Pasar a la sesión»: el resumen de lo que se ve, en la caja de la sesión de la Terminal (sin enviarlo).</summary>
    void PassToSession()
    {
        var entries = _pageConsole.Filter(_filter);
        if (entries.Count == 0) return;
        var text = BrowserConsole.ForSession(entries, _page ?? _requested, _filter);
        if (ToSession?.Invoke(text) != true)
            ShowNotice((L.T("No hay una sesión de agente elegida en la Terminal. Elija una y vuelva a intentarlo."), true, null));
    }
}
