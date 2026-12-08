namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// Arriba del árbol, los archivos abiertos en el editor, con sus grupos de pestañas (el nombre y el color del grupo, y
/// sus archivos debajo), el punto de «sin guardar» y la × para cerrar. Sin carpeta elegida, también los recientes.
/// </summary>
sealed partial class EditorFiles
{
    /// <summary>Un archivo abierto, como lo ve el panel (lo arma el editor).</summary>
    public sealed record OpenFile(string Title, string? Path, bool Dirty, bool Current, string? GroupId, string? GroupName, Color? GroupColor, Action Select, Action Close);

    const string CloseIcon = "M7,7 L17,17 M17,7 L7,17";

    readonly StackPanel _openList = new() { Spacing = 1 };

    /// <summary>Los archivos abiertos, en el orden de las pestañas.</summary>
    public Func<IReadOnlyList<OpenFile>>? OpenFiles { get; set; }
    /// <summary>Los abiertos hace poco (se muestran mientras no hay carpeta elegida).</summary>
    public Func<IReadOnlyList<string>>? RecentFiles { get; set; }

    /// <summary>Vuelve a dibujar los abiertos (se abrió, cerró, guardó o eligió un archivo).</summary>
    public void RenderOpen()
    {
        _openList.Children.Clear();
        var files = _searchMode ? [] : OpenFiles?.Invoke() ?? [];
        _openList.IsVisible = files.Count > 0;
        if (files.Count == 0) return;
        _openList.Children.Add(Caption(L.T("Abiertos"), files.Count, _state.OpenFolded, () =>
        {
            _state.OpenFolded = !_state.OpenFolded;
            _state.Save();
            RenderOpen();
        }));
        if (!_state.OpenFolded)
        {
            var shown = new HashSet<string>();
            foreach (var file in files)
            {
                if (file.GroupId is { } group)
                {
                    if (!shown.Add(group)) continue;
                    _openList.Children.Add(GroupHeader(file));
                    foreach (var member in files.Where(f => f.GroupId == group)) _openList.Children.Add(OpenRow(member, 1));
                }
                else _openList.Children.Add(OpenRow(file, 0));
            }
        }
        if (_root is not null)
            _openList.Children.Add(new Border { Height = 1, Background = _ink.Hairline, Margin = new Thickness(8, 8, 8, 6) });
    }

    /// <summary>«Abiertos» (o «Recientes»), con cuántos hay; con onToggle, un clic lo pliega o despliega.</summary>
    Control Caption(string text, int count, bool folded, Action? onToggle)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (onToggle is not null)
        {
            var chevron = Ui.Icon(ChevronIcon, _ink.Tertiary, 11);
            if (!folded) chevron.RenderTransform = new RotateTransform(90);
            line.Children.Add(chevron);
        }
        line.Children.Add(Ui.Text(text, 12, _ink.Tertiary, FontWeight.Medium));
        line.Children.Add(Ui.Text(count.ToString(), 11.5, _ink.Tertiary));
        if (onToggle is null) return new Border { Child = line, Padding = new Thickness(10, 12, 10, 4) };
        var press = Ui.Press(line, onToggle, null, text);
        press.Padding = new Thickness(8, 8, 10, 4);
        press.CornerRadius = new CornerRadius(7);
        ToolTip.SetTip(press, folded ? L.T("Mostrar los abiertos") : L.T("Ocultar los abiertos"));
        return press;
    }

    /// <summary>El nombre del grupo de pestañas, con su color.</summary>
    Control GroupHeader(OpenFile first)
    {
        var color = first.GroupColor ?? Colors.Gray;
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 6, 10, 2) };
        line.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(Ui.Text(first.GroupName ?? "", 12, new SolidColorBrush(color), FontWeight.SemiBold));
        return line;
    }

    /// <summary>Un archivo abierto: un clic lo trae al frente; la × (o el botón del medio) lo cierra.</summary>
    Border OpenRow(OpenFile file, int depth)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 26 };
        var icon = FileKinds.Icon(file.Path is null ? file.Title + ".txt" : System.IO.Path.GetFileName(file.Path), false, false, _ink);
        icon.Margin = new Thickness(0, 0, 8, 0);
        grid.Children.Add(icon);
        var name = Ui.Text(file.Title, 13, file.Current ? _ink.Text : _ink.Secondary, file.Current ? FontWeight.SemiBold : FontWeight.Normal);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = _ink.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0), IsVisible = file.Dirty };
        ToolTip.SetTip(dot, L.T("Sin guardar"));
        var close = Ui.Press(Ui.Icon(CloseIcon, _ink.Tertiary, 12), file.Close, (b, on) => b.Background = on ? _ink.Track : Brushes.Transparent, L.T("Cerrar"));
        close.Width = close.Height = 20;
        close.CornerRadius = new CornerRadius(6);
        close.IsVisible = false;
        ToolTip.SetTip(close, L.T("Cerrar"));
        var right = new Grid();
        right.Children.Add(dot);
        right.Children.Add(close);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        var row = Ui.Press(grid, file.Select, null, file.Title);
        row.Padding = new Thickness(10 + depth * 14, 0, 4, 0);
        row.CornerRadius = new CornerRadius(7);
        row.Background = file.Current ? _ink.Pill : Brushes.Transparent;
        void Hover(bool on)
        {
            if (!file.Current) row.Background = on ? _ink.Pill : Brushes.Transparent;
            close.IsVisible = on;
            dot.IsVisible = file.Dirty && !on;
        }
        row.PointerEntered += (_, _) => Hover(true);
        row.PointerExited += (_, _) => Hover(false);
        row.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsMiddleButtonPressed) return;
            e.Handled = true;
            file.Close();
        };
        ToolTip.SetTip(row, file.Path ?? file.Title);
        return row;
    }

    /// <summary>Los recientes que siguen en el disco, para el panel sin carpeta.</summary>
    void AddRecents()
    {
        var open = new HashSet<string>((OpenFiles?.Invoke() ?? []).Where(f => f.Path is not null).Select(f => f.Path!), StringComparer.OrdinalIgnoreCase);
        var recents = (RecentFiles?.Invoke() ?? []).Where(p => !open.Contains(p) && File.Exists(p)).Take(10).ToList();
        if (recents.Count == 0) return;
        _rows.Children.Add(Caption(L.T("Recientes"), recents.Count, folded: false, onToggle: null));
        foreach (var path in recents)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            line.Children.Add(FileKinds.Icon(System.IO.Path.GetFileName(path), false, false, _ink));
            line.Children.Add(Ui.Text(System.IO.Path.GetFileName(path), 13, _ink.Secondary));
            var chosen = path;
            var row = Ui.Press(line, () => OpenRequested?.Invoke(chosen, null), (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, path);
            row.Padding = new Thickness(10, 5);
            row.CornerRadius = new CornerRadius(7);
            ToolTip.SetTip(row, path);
            _rows.Children.Add(row);
        }
    }
}
