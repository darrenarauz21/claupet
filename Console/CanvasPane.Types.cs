namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// Los tipos de canvas (CanvasTypes): el «+» de la lista ofrece Canvas, Mesa de trabajo y Pizarra, cada uno se abre en su
/// vista (el documento, la mesa o la pizarra a pantalla completa), y una mesa o una pizarra se puede insertar en un
/// documento (una sección embed, por referencia).
/// </summary>
sealed partial class CanvasPane
{
    /// <summary>El color de cada tipo, en su ícono: el documento, neutro; la mesa, azul; la pizarra, el acento.</summary>
    IBrush TypeColor(string type) => type switch
    {
        CanvasTypes.Desk => new SolidColorBrush(Color.FromRgb(0x5B, 0xA3, 0xE0)),
        CanvasTypes.Board => _ink.Accent,
        _ => _ink.Secondary,
    };

    static string TypeIcon(string type) => type switch
    {
        CanvasTypes.Desk => Icons.Desk,
        CanvasTypes.Board => Icons.Board,
        _ => Icons.Docx, // una hoja con renglones
    };

    /// <summary>Qué es cada tipo, en una línea (el menú del «+»).</summary>
    static string TypeDescription(string type) => type switch
    {
        CanvasTypes.Desk => L.T("Pantallas HTML y SVG lado a lado, para diseñar"),
        CanvasTypes.Board => L.T("Dibujar, escribir y explicar a mano alzada"),
        _ => L.T("Texto, código, diagramas y más, en secciones"),
    };

    /// <summary>El ícono de un tipo en su cuadro con el color del tipo, apenas teñido.</summary>
    Border TypeTile(string type, double size = 36)
    {
        var color = TypeColor(type);
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.28),
            Background = type == CanvasTypes.Document ? _ink.Pill : WithAlpha(color, 0x2A),
            Child = Ui.Icon(TypeIcon(type), color, size * 0.5),
        };
    }

    /// <summary>
    /// El «+» de la lista: los tipos que se ofrecen (Offers: apagadas en Ajustes, la pizarra y la mesa no salen), cada uno
    /// con su ícono y qué es; si es uno solo, lo crea. Los que este equipo no puede mostrar (TypeOff) van deshabilitados,
    /// con el motivo en vez de qué es.
    /// </summary>
    public void NewMenu(Control anchor)
    {
        var types = CanvasTypes.All.Where(Offers).ToList();
        if (types.Count == 1)
        {
            New(types[0]);
            return;
        }
        var list = new StackPanel { Spacing = 2, Width = 300 };
        foreach (var type in types)
        {
            var off = TypeOff(type);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var tile = TypeTile(type);
            tile.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(tile);
            var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Text(CanvasTypes.Label(type), 14, _ink.Text, FontWeight.SemiBold));
            var about = Ui.Text(off ?? TypeDescription(type), 12, _ink.Tertiary);
            about.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(about);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            var name = off is null ? CanvasTypes.Label(type) : $"{CanvasTypes.Label(type)} · {off}";
            var item = Ui.Press(row, () => { ClosePopover(); New(type); }, (b, on) => b.Background = on ? _ink.Pill : Brushes.Transparent, name);
            item.Padding = new Thickness(8, 8);
            item.CornerRadius = new CornerRadius(10);
            if (off is not null) Unavailable(item, off);
            list.Children.Add(item);
        }
        Popover(anchor, list, new Thickness(6));
    }

    /// <summary>Una opción de menú que aquí no se puede: atenuada, sin responder al mouse ni al teclado, y con su motivo al pasar.</summary>
    static void Unavailable(Control item, string why)
    {
        item.IsEnabled = false;
        item.Opacity = 0.5;
        item.Cursor = Avalonia.Input.Cursor.Default;
        // Deshabilitada no muestra su ayuda si no se le pide: la lleva igual, por si se le acerca el mouse.
        ToolTip.SetTip(item, why);
        ToolTip.SetShowOnDisabled(item, true);
    }

    /// <summary>Uno nuevo de ese tipo, abierto en su vista y con el título listo para cambiar.</summary>
    public void New(string type)
    {
        _pending = false; // el nuevo se dibuja abajo: no hace falta dibujar antes el último
        try
        {
            var doc = type == CanvasTypes.Document
                ? _store.Create(CanvasTypes.Untitled(type), CanvasJson.User, [new CanvasOp("insert", Kind: CanvasKinds.Markdown, Content: "")])
                : _store.Create(null, CanvasJson.User, type: type);
            Reload();
            LeavePast();
            if (_mesa) LeaveMesa();
            _expanded = null;
            _doc = doc;
            _seen.Clear();
            _views.Clear();
            _scroll.Offset = default;
            if (type == CanvasTypes.Document) StartEditing(doc.Sections[0]);
            _renamingTitle = type != CanvasTypes.Desk; // la barra de la mesa no cambia el título
            Render();
            if (type == CanvasTypes.Desk) EnterMesa();
            ListChanged?.Invoke();
        }
        catch (CanvasException ex) { Toast(ex.Message, Icons.Warn); }
    }

    // ── Insertado en un documento ───────────────────────────────────────────────────────

    /// <summary>
    /// Una mesa, una pizarra u otro documento dentro de este: arriba, qué es y «Abrir»; abajo, la pizarra viva (se dibuja
    /// aquí mismo), las pantallas de la mesa o el comienzo del documento.
    /// </summary>
    Control Inserted(CanvasDoc doc, CanvasSection section)
    {
        var id = section.Content.Trim();
        var target = id != doc.Id && CanvasStore.IsId(id) ? _store.Load(id) : null;
        if (target is null)
            return new TextBlock { Text = CanvasExport.EmbedMissing(id), FontSize = 13.5, Foreground = _ink.Tertiary, FontStyle = FontStyle.Italic, TextWrapping = TextWrapping.Wrap };
        var type = CanvasTypes.Of(target);
        var stack = new StackPanel { Spacing = 8 };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var tile = TypeTile(type, 28);
        tile.Margin = new Thickness(0, 0, 10, 0);
        head.Children.Add(tile);
        var name = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        var title = Ui.Text(target.Title, 14, _ink.Text, FontWeight.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Children.Add(title);
        name.Children.Add(Ui.Text(CanvasTypes.Label(type), 11.5, _ink.Tertiary));
        Grid.SetColumn(name, 1);
        head.Children.Add(name);
        var open = Ui.Press(Ui.Text(type == CanvasTypes.Desk ? L.T("Abrir la mesa") : L.T("Abrir"), 12.5, _ink.Text, FontWeight.Medium),
            () => Select(target.Id), (b, on) => b.Background = on ? _ink.Hairline : _ink.Pill, L.T("Abrir"));
        open.Padding = new Thickness(12, 5);
        open.CornerRadius = new CornerRadius(999);
        open.Background = _ink.Pill;
        open.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(open, 2);
        head.Children.Add(open);
        stack.Children.Add(head);

        switch (type)
        {
            case CanvasTypes.Board when target.Sections.FirstOrDefault(s => s.Kind == CanvasKinds.Board) is { } board:
                stack.Children.Add(BoardOrOff(section.Id, target, board));
                break;
            case CanvasTypes.Desk:
                var screens = CanvasDesk.Screens(target).ToList();
                var strip = new WrapPanel { Orientation = Orientation.Horizontal };
                foreach (var screen in screens.Take(12))
                {
                    var chip = new Border
                    {
                        Background = _ink.Pill, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6), Margin = new Thickness(0, 0, 6, 6),
                        Child = Ui.Text(CanvasDesk.Name(target, screen), 12.5, _ink.Secondary),
                    };
                    strip.Children.Add(chip);
                }
                stack.Children.Add(screens.Count == 0
                    ? Ui.Text(L.T("Todavía sin pantallas."), 13, _ink.Tertiary)
                    : strip);
                break;
            default:
                var first = target.Sections.FirstOrDefault(s => s.Kind == CanvasKinds.Markdown && s.Content.Trim().Length > 0)?.Content.Trim() ?? "";
                var excerpt = Ui.Text(first.Length > 280 ? first[..280] + "…" : first, 13, _ink.Secondary);
                excerpt.TextWrapping = TextWrapping.Wrap;
                excerpt.MaxLines = 4;
                stack.Children.Add(excerpt);
                break;
        }
        return new Border
        {
            Background = WithAlpha(_ink.Pill, 0x60),
            BorderBrush = _ink.Hairline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12),
            Child = stack,
        };
    }

    /// <summary>Una mesa o una pizarra nueva, insertada en el documento después de after.</summary>
    void InsertNew(string type, string? after)
    {
        if (_doc is not { } doc || _past is not null) return;
        try
        {
            var target = _store.Create(null, CanvasJson.User, folder: doc.Folder, type: type);
            if (!Apply(new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: target.Id, After: after))) return;
            Render(keepScroll: true);
        }
        catch (CanvasException ex) { Toast(ex.Message, Icons.Warn); }
    }

    /// <summary>Uno que ya existe (menos este), insertado en el documento después de after.</summary>
    void InsertExisting(Control anchor, string? after)
    {
        if (_doc is not { } doc) return;
        var others = _list.Where(s => s.Id != doc.Id).Take(40)
            .Select(s => new DropList.Entry(s.Id, $"{s.Title} · {CanvasTypes.Label(s.Type)}")).ToList();
        if (others.Count == 0)
        {
            Toast(L.T("No hay otros canvas para insertar"), Icons.Warn);
            return;
        }
        DropList.Show(anchor, _ink, others, id =>
        {
            if (id is null || _doc?.Id != doc.Id) return;
            if (Apply(new CanvasOp("insert", Kind: CanvasKinds.Embed, Content: id, After: after))) Render(keepScroll: true);
        });
    }

    /// <summary>El título de los de un tipo dentro de un proyecto, en la lista (solo si el proyecto tiene de varios tipos).</summary>
    Control TypeHead(string type, int count)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(10, 6, 8, 2) };
        var glyph = Ui.Icon(TypeIcon(type), TypeColor(type), 12);
        glyph.Margin = new Thickness(0, 0, 7, 0);
        row.Children.Add(glyph);
        var label = Ui.Text(type switch { CanvasTypes.Desk => L.T("Mesas de trabajo"), CanvasTypes.Board => L.T("Pizarras"), _ => L.T("Documentos") },
            11.5, _ink.Tertiary, FontWeight.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        var number = Ui.Text(count.ToString(), 11, _ink.Tertiary);
        number.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(number, 2);
        row.Children.Add(number);
        return row;
    }
}
