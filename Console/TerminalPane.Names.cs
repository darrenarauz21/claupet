namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

/// <summary>
/// El nombre de una pestaña, puesto a mano: con clic derecho o F2 se escribe en su misma fila, como en el árbol del Editor
/// (Intro guarda, Esc lo deja como estaba, vacío vuelve al automático). Desde ahí un pedido nuevo ya no lo cambia, el
/// agente lo sabe si guarda nombres (Claude Code y Codex) y vuelve con la pestaña al abrir la Console.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>La fila donde se escribe un nombre, y de qué pestaña.</summary>
    (Tab Tab, Control Row)? _naming;

    /// <summary>Clic derecho y F2 en lo que muestra una pestaña en la lista.</summary>
    void Renames(Border item, Tab tab)
    {
        item.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            DropList.Show(item, _ink, [new DropList.Entry("nombre", L.T("Cambiar el nombre · F2"))], picked => { if (picked is not null) StartNaming(tab); });
        };
        item.KeyDown += (_, e) =>
        {
            if (e.Key != Key.F2 || e.KeyModifiers != KeyModifiers.None) return;
            e.Handled = true;
            StartNaming(tab);
        };
    }

    /// <summary>En su fila; si no está a la vista o no cabe (solo íconos, acoplada en el editor, el proyecto plegado), en una tarjeta.</summary>
    internal async void StartNaming(Tab tab)
    {
        if (!_tabs.Contains(tab)) return;
        if (_list.IsEffectivelyVisible && !_look.IconsOnly && !_projects.IsFolded(tab.ProjectFolder))
        {
            _naming = (tab, NamingRow(tab));
            RenderList();
            return;
        }
        var before = Title(tab);
        var name = await ConfirmCard.AskText(this, _ink, L.T("Cambiar el nombre"), L.T("Vacío, la sesión vuelve a su nombre automático."),
            before, AutoTitle(tab), L.T("Guardar"), L.T("Cancelar"));
        if (name is not null && name != before && _tabs.Contains(tab)) Rename(tab, name);
        FocusInput();
    }

    Control NamingRow(Tab tab)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("20,*"), Height = 34, Margin = new Thickness(8, 0) };
        var claude = tab.Shell is null && tab.Agent.Options.Kind == AgentKinds.Claude;
        var kind = Ui.Text(KindMark(tab), 11, claude ? _ink.Accent : _ink.Tertiary, family: Mono);
        kind.HorizontalAlignment = HorizontalAlignment.Center;
        kind.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(kind);
        var before = Title(tab);
        var box = new TextBox
        {
            Text = before,
            PlaceholderText = AutoTitle(tab),
            MaxLength = SessionTitles.LongestName,
            FontSize = 13,
            FontFamily = Ink.Sans,
            MinHeight = 0,
            Height = 26,
            Padding = new Thickness(6, 2),
            Margin = new Thickness(3, 0, 0, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            CaretBrush = _ink.Accent,
        };
        Ui.AutomationName(box, L.T("Cambiar el nombre"));
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        var done = false;
        void Finish(bool keep, bool back)
        {
            if (done) return;
            done = true;
            if (_naming?.Row == row) _naming = null;
            // Sin cambiarlo, sigue el automático si lo era.
            if (keep && (box.Text ?? "") != before && _tabs.Contains(tab)) Rename(tab, box.Text);
            else RenderList();
            if (back) FocusInput();
        }
        // Antes que el cuadro: Intro y Esc son de la fila.
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            Finish(keep: e.Key == Key.Enter, back: true);
        }, RoutingStrategies.Tunnel);
        // Clic en otra parte de la Console: se guarda. Cambiar de ventana (Alt+Tab) deja la fila como está.
        box.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (done || box.IsFocused || TopLevel.GetTopLevel(box) is not { } top) return;
            if (top.FocusManager?.GetFocusedElement() is Visual focused && TopLevel.GetTopLevel(focused) == top) Finish(keep: true, back: false);
        });
        box.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            box.BringIntoView();
            box.Focus();
            box.SelectAll();
        }, DispatcherPriority.Loaded);
        return row;
    }

    /// <summary>Le pone ese nombre a la pestaña; vacío, vuelve al automático.</summary>
    internal void Rename(Tab tab, string? name)
    {
        tab.Agent.Rename(name);
        KeepName(tab);
        SaveOpen();
        RenderList();
    }

    /// <summary>Si cambió su nombre (aquí, en un teléfono o con /rename en el agente), lo sabe el historial.</summary>
    void KeepName(Tab tab)
    {
        if (tab.Shell is not null || tab.Agent.Transcript.SessionId is not { } id) return;
        var name = tab.Agent.Name;
        if (tab.NameKept == (id, name) || (tab.NameKept is null && name is null)) return;
        tab.NameKept = (id, name);
        SessionTitles.Give(id, name);
        if (name is not null) ShowTitle(id, name);
        SaveOpen();
    }
}
