namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// El selector de modelo y esfuerzo, con el lenguaje de la caja de escribir: lo usan el menú del modelo de una pestaña
/// (TerminalPane.Agent.cs) y el de la pestaña nueva (TerminalPane.NewTab.cs). Los modelos van por grupo, con su nombre
/// corto a la izquierda: «por defecto» aparte y primero; los de Claude por familia (Opus, Sonnet, Haiku, Fable o las que
/// lleguen), del más nuevo al más viejo; las combinaciones («Opus 5.5 + Sonnet 5.5 (plan)») juntas, y los de otros
/// agentes por su proveedor («opencode/…»). El esfuerzo es una fila: cada opción con sus barras y su palabra. Lo elegido
/// lleva un fondo suave y el texto en Text; lo demás, en Secondary, con el fondo Pill al pasar el mouse.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Qué junta un grupo de modelos: el modo de leer su nombre y el de cada uno de sus botones.</summary>
    internal enum ModelGroupKind { Default, Family, Combined, Other, Provider }

    /// <summary>Un grupo del menú de modelos: su nombre (la familia o el proveedor; null en los demás) y sus modelos.</summary>
    internal sealed record ModelGroup(ModelGroupKind Kind, string? Name, IReadOnlyList<string> Models);

    /// <summary>Un botón de modelo del menú: el valor que se elige ("" es «por defecto») y su nombre completo.</summary>
    sealed record ModelOption(Border Chip, string Value, string Label, Action Paint);

    /// <summary>La lista de modelos ya armada: lo que se ve, sus botones y cómo filtrarla con el buscador.</summary>
    sealed record ModelListView(Control View, IReadOnlyList<ModelOption> Options, Action<string> Filter);

    /// <summary>El ancho de la columna con el nombre corto de cada grupo.</summary>
    const double ModelGroupLabelWidth = 88;

    /// <summary>
    /// Los modelos por grupo, a partir de su ID y del nombre que se ve (label; Format.ModelChoice si no se dice). «por
    /// defecto» ("") va primero, aparte. Los que llevan proveedor («opencode/gpt-5.5») quedan en el grupo de su proveedor,
    /// en el orden en que llegan (ModelGroups). Los demás van por familia, que sale del nombre («Opus 5.5» es de Opus,
    /// «gpt-5.5-codex» de gpt), del más nuevo al más viejo, con las familias por su versión más nueva (la más reciente arriba); después las
    /// combinaciones («Opus 5.5 + Sonnet 5.5 (plan)») y al final los que no dicen su familia («Otros»).
    /// </summary>
    internal static IReadOnlyList<ModelGroup> ModelFamilies(IEnumerable<string> models, Func<string, string>? label = null)
    {
        label ??= Format.ModelChoice;
        var groups = new List<ModelGroup>();
        var hasDefault = false;
        foreach (var (provider, ids) in ModelGroups(models))
        {
            if (provider is not null)
            {
                groups.Add(new ModelGroup(ModelGroupKind.Provider, provider, ids));
                continue;
            }
            var families = new List<(string Key, string Name, List<(string Id, Version Version)> Models)>();
            var combined = new List<string>();
            var other = new List<string>();
            foreach (var id in ids)
            {
                if (id.Length == 0)
                {
                    hasDefault = true;
                    continue;
                }
                var name = label(id);
                if (name.Contains(" + ", StringComparison.Ordinal))
                {
                    combined.Add(id);
                    continue;
                }
                if (FamilyOf(name) is not { } family)
                {
                    other.Add(id);
                    continue;
                }
                var key = family.Name.ToLowerInvariant();
                var index = families.FindIndex(f => f.Key == key);
                if (index < 0) families.Add((key, family.Name, [(id, family.Version)]));
                else families[index].Models.Add((id, family.Version));
            }
            // Las familias, por su versión más nueva (la más reciente arriba); dentro de cada una, del más nuevo al más
            // viejo. Con la misma versión, en el orden en que llegaron (el alias antes que el ID).
            groups.AddRange(families.OrderByDescending(f => f.Models.Max(m => m.Version)).Select(f => new ModelGroup(ModelGroupKind.Family, f.Name,
                [.. f.Models.OrderByDescending(m => m.Version).Select(m => m.Id)])));
            if (combined.Count > 0) groups.Add(new ModelGroup(ModelGroupKind.Combined, null, combined));
            if (other.Count > 0) groups.Add(new ModelGroup(ModelGroupKind.Other, null, other));
        }
        if (hasDefault) groups.Insert(0, new ModelGroup(ModelGroupKind.Default, null, [""]));
        return groups;
    }

    /// <summary>
    /// La familia de un modelo por su nombre: la primera palabra si es solo de letras y la sigue un número («Opus 5.5» →
    /// Opus 5.5; «gpt-5.5-codex» → gpt 5.5). Null si el nombre no la dice («o3», «Default»).
    /// </summary>
    internal static (string Name, Version Version)? FamilyOf(string label)
    {
        var parts = label.Split([' ', '-'], 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !parts[0].All(char.IsLetter) || !char.IsDigit(parts[1][0])) return null;
        var digits = new string([.. parts[1].TakeWhile(c => char.IsDigit(c) || c == '.')]).Trim('.');
        var numbers = digits.Split('.', StringSplitOptions.RemoveEmptyEntries).Take(4).Select(n => int.TryParse(n, out var v) ? v : 0).ToList();
        while (numbers.Count < 2) numbers.Add(0);
        var version = numbers.Count switch
        {
            2 => new Version(numbers[0], numbers[1]),
            3 => new Version(numbers[0], numbers[1], numbers[2]),
            _ => new Version(numbers[0], numbers[1], numbers[2], numbers[3]),
        };
        return (parts[0], version);
    }

    /// <summary>
    /// Lo que dice el botón de un modelo dentro de su grupo: en el de una familia, sin repetirla («5.5» bajo Opus); en el
    /// de un proveedor, sin el proveedor; en los demás, el nombre entero.
    /// </summary>
    internal static string ModelChipText(ModelGroup group, string id, Func<string, string>? label = null)
    {
        label ??= Format.ModelChoice;
        switch (group.Kind)
        {
            case ModelGroupKind.Default:
                return L.T("por defecto");
            case ModelGroupKind.Provider when group.Name is { } provider && id.StartsWith(provider + "/", StringComparison.Ordinal):
                return label(id[(provider.Length + 1)..]);
            case ModelGroupKind.Family when group.Name is { } family:
                var name = label(id);
                if (name.Length > family.Length + 1 && name.StartsWith(family, StringComparison.OrdinalIgnoreCase)
                    && name[family.Length] is ' ' or '-' && char.IsDigit(name[family.Length + 1]))
                    return name[(family.Length + 1)..];
                return name;
            default:
                return label(id);
        }
    }

    /// <summary>El nombre completo de un modelo (el del tooltip, el que lee el lector de pantalla y el que busca el buscador).</summary>
    static string ModelFullName(ModelGroup group, string id) =>
        group.Kind == ModelGroupKind.Default ? L.T("por defecto") : Format.ModelChoice(id);

    /// <summary>El nombre corto del grupo, a la izquierda de sus modelos.</summary>
    static string? ModelGroupName(ModelGroup group) => group.Kind switch
    {
        ModelGroupKind.Combined => L.T("Combinados"),
        ModelGroupKind.Other => L.T("Otros"),
        _ => group.Name,
    };

    /// <summary>
    /// La lista de modelos (models; "" es «por defecto») por grupo. selected dice cuál está elegido ("" o null: por
    /// defecto); choose lo cambia. Los repintados quedan en paints. Filter deja los que tienen todas las palabras en su ID
    /// o en su nombre, esconde los grupos vacíos y dice «Ningún modelo coincide» si no queda ninguno.
    /// </summary>
    ModelListView ModelList(IEnumerable<string> models, Func<string?> selected, Action<string?> choose, List<Action> paints)
    {
        var list = new StackPanel { Spacing = 2 };
        var options = new List<ModelOption>();
        var rows = new List<(Control Row, List<ModelOption> Options)>();
        var groups = ModelFamilies(models);
        Border? rule = null;
        foreach (var group in groups)
        {
            var mine = new List<ModelOption>();
            var chips = new WrapPanel();
            foreach (var id in group.Models)
            {
                var value = id.Length == 0 ? null : id;
                var full = ModelFullName(group, id);
                var option = MenuOption(ModelChipText(group, id), () => (selected() ?? "") == id, () => choose(value), full);
                if (value is not null && full != value) ToolTip.SetTip(option.Chip, full == option.Text ? value : $"{full} · {value}");
                else if (full != option.Text) ToolTip.SetTip(option.Chip, full);
                paints.Add(option.Paint);
                var item = new ModelOption(option.Chip, id, full, option.Paint);
                mine.Add(item);
                options.Add(item);
                chips.Children.Add(option.Chip);
            }
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions($"{ModelGroupLabelWidth},*") };
            if (group.Kind == ModelGroupKind.Default)
            {
                // «por defecto», aparte: empieza donde empiezan los nombres de los grupos.
                Grid.SetColumnSpan(chips, 2);
                row.Children.Add(chips);
            }
            else
            {
                var name = ModelGroupName(group) ?? "";
                var title = Ui.Text(name, 11.5, _ink.Tertiary);
                title.VerticalAlignment = VerticalAlignment.Top;
                // Centrado con la primera fila de botones (de 28).
                title.Margin = new Thickness(10, 6, 6, 0);
                ToolTip.SetTip(title, name);
                row.Children.Add(title);
                Grid.SetColumn(chips, 1);
                row.Children.Add(chips);
            }
            list.Children.Add(row);
            rows.Add((row, mine));
            if (group.Kind == ModelGroupKind.Default && groups.Count > 1)
            {
                rule = MenuRule();
                list.Children.Add(rule);
            }
        }
        var none = Ui.Text(L.T("Ningún modelo coincide"), 12.5, _ink.Tertiary);
        none.Margin = new Thickness(10, 2, 10, 8);
        none.IsVisible = false;
        list.Children.Add(none);

        void Filter(string text)
        {
            // Cada palabra tiene que estar en el ID o en el nombre que se ve: «gpt 5.5», «claude opus».
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var o in options)
                o.Chip.IsVisible = words.All(w => o.Value.Contains(w, StringComparison.OrdinalIgnoreCase)
                    || o.Label.Contains(w, StringComparison.OrdinalIgnoreCase));
            foreach (var (row, mine) in rows) row.IsVisible = mine.Any(o => o.Chip.IsVisible);
            if (rule is not null) rule.IsVisible = rows[0].Row.IsVisible && rows.Skip(1).Any(r => r.Row.IsVisible);
            none.IsVisible = !options.Any(o => o.Chip.IsVisible);
        }
        return new ModelListView(list, options, Filter);
    }

    /// <summary>
    /// El esfuerzo en una fila: cada opción con sus barras (llenas hasta su nivel, tantas como niveles haya) y su palabra.
    /// efforts puede traer null (por defecto: sin barras llenas). selected dice el elegido; choose lo cambia.
    /// </summary>
    Control EffortPicker(IReadOnlyList<string?> efforts, Func<string?> selected, Action<string?> choose, List<Action> paints)
    {
        var levels = efforts.OfType<string>().ToList();
        var row = new SpreadRow { Spacing = 2, Margin = new Thickness(0, 0, 0, 4) };
        foreach (var effort in efforts)
        {
            var (level, count) = EffortBars(levels, effort);
            var bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Height = 12, HorizontalAlignment = HorizontalAlignment.Center };
            var word = Ui.Text(EffortLabel(effort), 12, _ink.Secondary);
            word.HorizontalAlignment = HorizontalAlignment.Center;
            var stack = new StackPanel { Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(bars);
            stack.Children.Add(word);
            var value = effort;
            Border? chip = null;
            void Paint(bool hover)
            {
                var on = selected() == value;
                hover |= _keyboardLit.Contains(chip!);
                chip!.Background = PickBackground(on, hover);
                word.Foreground = on || hover ? _ink.Text : _ink.Secondary;
                DrawBars(bars, level, count, on ? _ink.Accent : hover ? _ink.Text : _ink.Secondary);
            }
            chip = Ui.Press(stack, () => choose(value), (_, on) => Paint(on), EffortLabel(effort));
            chip.Height = 48;
            chip.Padding = new Thickness(6, 0);
            chip.CornerRadius = new CornerRadius(8);
            ToolTip.SetTip(chip, EffortLabel(effort));
            paints.Add(() => Paint(chip.IsPointerOver));
            LightOnFocus(chip, () => Paint(chip.IsPointerOver));
            row.Children.Add(chip);
        }
        return row;
    }

    /// <summary>La sección del esfuerzo de los menús: su título y la fila.</summary>
    Control EffortSection(IReadOnlyList<string?> efforts, Func<string?> selected, Action<string?> choose, List<Action> paints)
    {
        var section = new StackPanel { Spacing = 1 };
        section.Children.Add(MenuLabel(L.T("Esfuerzo")));
        section.Children.Add(EffortPicker(efforts, selected, choose, paints));
        return section;
    }

    /// <summary>
    /// Las barras del esfuerzo (las de la caja y las del selector): count barras que suben de 4 a 12, las primeras level en
    /// fill y las demás en Track.
    /// </summary>
    void DrawBars(Panel bars, int level, int count, IBrush fill)
    {
        bars.Children.Clear();
        for (var i = 0; i < count; i++)
            bars.Children.Add(new Border
            {
                Width = 3,
                Height = count == 1 ? 12 : 4 + 8.0 * i / (count - 1),
                CornerRadius = new CornerRadius(1),
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = i < level ? fill : _ink.Track,
            });
    }

    /// <summary>
    /// Una opción de los menús de la caja: 28 de alto, radio 8 y letra 12,5, con un punto de color si lleva (la cuenta).
    /// Elegida, fondo suave y texto Text; si no, Secondary y el fondo Pill al pasar el mouse. Paint la repinta.
    /// </summary>
    (Border Chip, string Text, Action Paint) MenuOption(string text, Func<bool> selected, Action onClick, string? name = null, IBrush? dot = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (dot is not null)
            row.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = dot, VerticalAlignment = VerticalAlignment.Center });
        var label = Ui.Text(text, 12.5, _ink.Secondary);
        row.Children.Add(label);
        Border? chip = null;
        void Paint(bool hover)
        {
            var on = selected();
            hover |= _keyboardLit.Contains(chip!);
            chip!.Background = PickBackground(on, hover);
            label.Foreground = on || hover ? _ink.Text : _ink.Secondary;
        }
        chip = Ui.Press(row, onClick, (_, on) => Paint(on), name ?? text);
        chip.Height = 28;
        chip.Padding = new Thickness(10, 0);
        chip.Margin = new Thickness(0, 0, 2, 2);
        chip.CornerRadius = new CornerRadius(8);
        Paint(false);
        LightOnFocus(chip, () => Paint(chip.IsPointerOver));
        return (chip, text, () => Paint(chip.IsPointerOver));
    }

    /// <summary>Lo que tiene el foco del teclado (llegó con Tab o las flechas) en los menús de la caja y de la pestaña nueva.</summary>
    readonly HashSet<Control> _keyboardLit = [];

    /// <summary>
    /// Repinta item al recibir o perder el foco del teclado, para que se vea como con el mouse encima. Solo en estos menús:
    /// Ui.Press queda como está para el resto de la app.
    /// </summary>
    void LightOnFocus(Control item, Action paint)
    {
        item.GotFocus += (_, e) =>
        {
            if (e.NavigationMethod is not (NavigationMethod.Tab or NavigationMethod.Directional)) return;
            _keyboardLit.Add(item);
            paint();
        };
        item.LostFocus += (_, _) =>
        {
            if (_keyboardLit.Remove(item)) paint();
        };
    }

    /// <summary>Con el mouse encima o con el foco del teclado: se pinta igual.</summary>
    bool Lit(Control item, bool hover) => hover || _keyboardLit.Contains(item);

    /// <summary>El fondo de lo que se elige en estos menús: elegido, el suave del acento; con el mouse o el foco, Pill; si no, nada.</summary>
    IBrush PickBackground(bool selected, bool lit) =>
        selected ? Ui.Translucent(_ink.Accent, lit ? 0.2 : 0.14) : lit ? _ink.Pill : Brushes.Transparent;

    /// <summary>
    /// Una fila que reparte su ancho entre sus hijos: cada uno mide lo suyo y lo que sobra se reparte en partes iguales;
    /// si no alcanza, todos se achican en proporción. Así el selector del esfuerzo llena la fila sin cortar «muy alto».
    /// </summary>
    sealed class SpreadRow : Panel
    {
        public double Spacing { get; set; }

        protected override Size MeasureOverride(Size availableSize)
        {
            double width = 0, height = 0;
            foreach (var child in Children)
            {
                child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
                width += child.DesiredSize.Width;
                height = Math.Max(height, child.DesiredSize.Height);
            }
            width += Spacing * Math.Max(0, Children.Count - 1);
            return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var shown = Children.Where(c => c.IsVisible).ToList();
            if (shown.Count == 0) return finalSize;
            var room = finalSize.Width - Spacing * (shown.Count - 1);
            var wanted = shown.Sum(c => c.DesiredSize.Width);
            var extra = wanted < room ? (room - wanted) / shown.Count : 0;
            var scale = wanted > room && wanted > 0 ? room / wanted : 1;
            double x = 0;
            foreach (var child in shown)
            {
                var w = child.DesiredSize.Width * scale + extra;
                child.Arrange(new Rect(x, 0, w, finalSize.Height));
                x += w + Spacing;
            }
            return finalSize;
        }
    }
}
