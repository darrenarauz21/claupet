using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
// El proyecto de pruebas también trae WinForms (nombres iguales a los de Avalonia).
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Todas las secciones de Ajustes, con Claupet Console dentro del zoom del tamaño del texto: cada lista se abre junto a su
/// fila, y al cambiar la letra no queda ningún texto con la de antes (el título y la descripción se creaban una vez).
/// </summary>
public sealed class AjustesTodasLasVistasTests
{
    /// <summary>Con todo encendido, para que cada sección muestre todas sus filas.</summary>
    static readonly SettingsState Full = new()
    {
        Chat = true, Island = true, Mic = true, ReadAloud = true, DesktopMascot = true, AgentPets = true, CustomThemesHere = true,
        Phones = PhonesCardTests.View(PhoneStep.Words), AnswerCustom = true, Language = "Español", Palette = "Terracota", ThemeMode = "Como el sistema", Mascot = "Chibi", MascotSize = "Normal",
        TopicEngines = [new("hora", "Hora y fecha", "Sin IA", false)],
        Grants = [new("captura", "Capturas", true)],
        AgentList = [new("codex", "Codex", true, "~/.codex", "Ciel")],
        AccountList = [new("Personal", "Memoria propia")],
        Skills = [new("notas", "Toma notas.", false)],
    };

    static (Window Window, Grid Root, SettingsView View) Open()
    {
        var view = new SettingsView { Width = 700 };
        var root = new Grid { Children = { new ScrollViewer { Content = view } } };
        var window = new Window
        {
            Width = 900,
            Height = 2400,
            Content = new LayoutTransformControl { Child = root, LayoutTransform = new ScaleTransform(1.1, 1.1) },
        };
        window.Show();
        return (window, root, view);
    }

    [Fact]
    public void EnCadaSeccionSeAbrenTodasSusListas() => Headless.Run(() =>
    {
        var pages = new ConsoleText().With(SettingsPages.Build(Full));
        var (window, root, view) = Open();
        try
        {
            var choices = 0;
            foreach (var page in pages)
            {
                view.Show(page, Ink.For(true), rebuild: true);
                Dispatcher.UIThread.RunJobs();
                Headless.Frame(window);
                foreach (var row in page.Rows.Where(r => r.Kind == RowKind.Choice && r.Key.Length > 0))
                {
                    var anchor = view.AnchorFor(row.Key);
                    Assert.True(anchor is not null, $"«{row.Text}» ({page.Id}) no tiene dónde abrir su lista");
                    var options = new ConsoleMessage { Options = [new("a", "Una"), new("b", "Otra")], Value = "a" };
                    string? picked = "sin respuesta";
                    Ui.ShowOptions(options, anchor!, Ink.For(true), value => picked = value);
                    Dispatcher.UIThread.RunJobs();
                    var popup = root.Children.OfType<Popup>().LastOrDefault();
                    Assert.True(popup is { IsOpen: true }, $"La lista de «{row.Text}» ({page.Id}) no se abrió");
                    Assert.Equal("sin respuesta", picked);
                    popup!.IsOpen = false;
                    Dispatcher.UIThread.RunJobs();
                    choices++;
                }
            }
            Assert.True(choices > 20, $"Solo se probaron {choices} listas");
        }
        finally { window.Close(); }
    });

    [Fact]
    public void AlCambiarLaLetraNingunTextoQuedaConLaDeAntes() => Headless.Run(() =>
    {
        var (window, _, view) = Open();
        try
        {
            foreach (var page in SettingsPages.Build(Full))
            {
                Ink.ChosenFont = "Arial";
                window.FontFamily = Ink.Sans; // lo que hace Themes.Paint con la ventana
                view.Show(page, Ink.For(true), rebuild: true);
                Dispatcher.UIThread.RunJobs();

                // Como la Console al elegir otra letra: todo se arma de nuevo.
                Ink.ChosenFont = "Consolas";
                window.FontFamily = Ink.Sans;
                view.Show(page, Ink.For(true), rebuild: true);
                Dispatcher.UIThread.RunJobs();
                Headless.Frame(window);
                // Todos con la elegida, salvo el código (letra fija) y las vistas previas de los temas (cada una con la suya).
                var previews = view.GetLogicalDescendants().OfType<ThemeGallery>().SelectMany(g => g.GetLogicalDescendants()).ToHashSet();
                var stale = view.GetLogicalDescendants().OfType<TextBlock>()
                    .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text) && !previews.Contains(t)
                        && t.FontFamily.FamilyNames[0] is not ("Consolas" or "Cascadia Mono"))
                    .Select(t => $"«{t.Text}» ({t.FontFamily.FamilyNames[0]})").ToList();
                Assert.True(stale.Count == 0, $"{page.Id}: con la letra de antes: {string.Join(" · ", stale)}");
            }
        }
        finally
        {
            Ink.ChosenFont = null;
            window.Close();
        }
    });
}
