namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// La Terminal abajo (o a la derecha) del editor: es esta misma Terminal, con las mismas sesiones, no una copia. Lo que se
/// escribe ahí sigue en su pestaña de la vista Terminal y al revés. Acoplada va compacta: sin la cabecera de la sesión ni
/// el panel de la derecha; arriba, el editor pone DockTabs (las sesiones abiertas y el + de una nueva) y sus botones.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Las sesiones abiertas, como pestañas chicas, y el + de una nueva (las rehace RenderListNow).</summary>
    readonly StackPanel _dockTabs = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
    bool _docked;

    /// <summary>Va dentro del editor: compacta, sin la cabecera de la sesión ni el panel de la derecha.</summary>
    public bool Docked
    {
        get => _docked;
        set
        {
            if (_docked == value) return;
            _docked = value;
            Build();
            RenderDockTabs();
        }
    }

    /// <summary>Las pestañas de la Terminal acoplada, para la cabecera que arma el editor.</summary>
    public Control DockTabs => _dockTabs;

    void RenderDockTabs()
    {
        _dockTabs.Children.Clear();
        foreach (var tab in _tabs) _dockTabs.Children.Add(DockTab(tab));
        var add = Ui.IconButton(_ink, Icons.Plus, L.T("Nueva pestaña (Ctrl+T)"), ShowNew, 26, 13, 1.8, radius: 8);
        _dockTabs.Children.Add(add);
    }

    /// <summary>Una sesión en la cabecera: su marca, el principio de su título y su punto de estado.</summary>
    Border DockTab(Tab tab)
    {
        var current = tab == _current && !_creating;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var claude = tab.Shell is null && tab.Agent.Options.Kind == AgentKinds.Claude;
        var mark = Ui.Text(KindMark(tab), 11, claude ? _ink.Accent : _ink.Tertiary, family: Mono);
        mark.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(mark);
        var title = Ui.Text(Title(tab), 12.5, current ? _ink.Text : _ink.Secondary);
        title.MaxWidth = 150;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(title);
        var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = Dot(tab), VerticalAlignment = VerticalAlignment.Center };
        if (Busy(tab)) Pulse(dot);
        row.Children.Add(dot);
        var item = Ui.Press(row, () => Select(tab), current ? null : (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, Title(tab));
        item.Height = 26;
        item.Padding = new Thickness(9, 0);
        item.CornerRadius = new CornerRadius(8);
        if (current) item.Background = _ink.Pill;
        ToolTip.SetTip(item, $"{Title(tab)} · {Describe(tab)}");
        Renames(item, tab);
        return item;
    }
}
