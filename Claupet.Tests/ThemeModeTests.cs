using System.Text.Json;
using Avalonia.Styling;
using Application = Avalonia.Application;

namespace Claupet.Tests;

/// <summary>El modo de Ajustes › Apariencia › Temas: claro, oscuro o como el sistema, para la app y la Console.</summary>
public sealed class ThemeModeTests
{
    [Fact]
    public void El_modo_va_debajo_de_Temas_y_antes_de_las_tarjetas()
    {
        var state = new SettingsState { CustomThemesHere = true, ThemeMode = ThemeModes.Label(ThemeModes.Dark) };
        var rows = SettingsPages.Build(state).Single(p => p.Id == "apariencia").Rows.ToList();
        var mode = rows.FindIndex(r => r.Key == SettingsPages.ThemeModeKey);
        Assert.Equal(L.T("Temas"), rows[mode - 1].Text);
        Assert.Equal(SettingsPages.ThemeKey, rows[mode + 1].Key);
        Assert.Equal((RowKind.Choice, L.T("Oscuro")), (rows[mode].Kind, rows[mode].Value));
    }

    [Fact]
    public void Sin_elegir_sigue_al_sistema_y_un_modo_desconocido_tambien()
    {
        Assert.Equal(ThemeModes.System, new AppSettings().ThemeMode);
        Assert.Equal(ThemeModes.System, JsonSerializer.Deserialize<AppSettings>("""{ "Palette": "bosque" }""")!.ThemeMode);
        Assert.Equal(ThemeModes.System, ThemeModes.Known("sepia"));
        Assert.Equal(ThemeModes.System, ThemeModes.Known(null));
        Assert.Equal(ThemeModes.Label(ThemeModes.System), ThemeModes.Label("sepia"));
        Assert.Equal([ThemeModes.System, ThemeModes.Light, ThemeModes.Dark], ThemeModes.Choices().Select(c => c.Id));
    }

    [Fact]
    public void El_modo_viaja_a_la_Console_con_el_estado()
    {
        var sent = ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.State, ThemeMode = ThemeModes.Light });
        Assert.Equal(ThemeModes.Light, ConsoleLink.Decode(sent)!.ThemeMode);
        // Una app anterior no lo manda: la Console se queda como está.
        Assert.Null(ConsoleLink.Decode("""{"Type":"estado","Language":"es"}""")!.ThemeMode);
    }

    [Fact]
    public void Cada_modo_pone_su_variante_y_el_del_sistema_la_devuelve() => Headless.Run(() =>
    {
        var app = Application.Current!;
        var (before, system) = (app.RequestedThemeVariant, app.ActualThemeVariant);
        try
        {
            app.RequestedThemeVariant = Themes.Variant(ThemeModes.Dark);
            Assert.Equal(ThemeVariant.Dark, app.ActualThemeVariant);
            app.RequestedThemeVariant = Themes.Variant(ThemeModes.Light);
            Assert.Equal(ThemeVariant.Light, app.ActualThemeVariant);
            app.RequestedThemeVariant = Themes.Variant(ThemeModes.System);
            Assert.Equal(system, app.ActualThemeVariant);
        }
        finally { app.RequestedThemeVariant = before; }
    });
}
