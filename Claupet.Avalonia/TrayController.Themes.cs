namespace Claupet;

/// <summary>
/// Los temas propios desde Claupet Console (Ajustes › Apariencia › Temas), aparte del color: el prompt del cuadro «Tema
/// nuevo» va al agente elegido, con su modelo y su calidad, y mientras tanto la Console muestra su tarjeta animada (se puede cancelar);
/// el tema validado se guarda en temas/ y queda elegido. Cada tarjeta se usa, se exporta o se borra; un archivo exportado
/// se importa. Elegir un color o la tarjeta de Claupet quita el tema.
/// </summary>
sealed partial class TrayController
{
    /// <summary>Cómo terminó lo último (un error, o el modelo que se usó en lugar del pedido), para la nota bajo el cuadro.</summary>
    string? _themeStatus;
    bool _themeProblem;
    /// <summary>Lo pedido para el tema que se está creando; null, ninguno.</summary>
    string? _themeCreating;
    CancellationTokenSource? _themeCancel;

    bool IConsoleApp.Typed(string key, string value)
    {
        if (SkillTyped(key, value)) return true;
        switch (key)
        {
            case SettingsPages.ThemeCreateKey: _ = CreateThemeAsync(value.Trim(), ThemeChoice.Of(_settings)); return true;
            case SettingsPages.ThemeImportKey: ImportTheme(value); return true;
        }
        if (!key.StartsWith(SettingsPages.ThemeExportKey, StringComparison.Ordinal)) return false;
        ThemeDone(CustomThemes.Export(key[SettingsPages.ThemeExportKey.Length..], value) is { } problem
            ? (problem, true) : (L.T("Tema exportado: {0}", Path.GetFileName(value)), false));
        return true;
    }

    /// <summary>Las acciones de las tarjetas y de la calidad; false si la clave no es de los temas.</summary>
    bool ThemeAction(string key)
    {
        if (key.StartsWith(SettingsPages.ThemeUseKey, StringComparison.Ordinal))
        {
            var id = key[SettingsPages.ThemeUseKey.Length..];
            SetCustomTheme(id.Length == 0 ? null : id);
            ThemeDone(null);
        }
        else if (key.StartsWith(SettingsPages.ThemeDeleteKey, StringComparison.Ordinal)) DeleteTheme(key[SettingsPages.ThemeDeleteKey.Length..]);
        else if (key == SettingsPages.ThemeCancelKey) _themeCancel?.Cancel();
        else if (key == SettingsPages.ThemeQualityKey)
            Choose(CustomThemes.Qualities.Select(q => (q.Id, QualityLabel(q))), CustomThemes.Quality(_settings.ThemeQuality).Id, id =>
            {
                _settings.ThemeQuality = id;
                SettingsStore.Save(_settings);
            });
        else if (key == SettingsPages.ThemeAgentKey)
            Choose([("", L.T("Automático")), .. AgentAsk.Installed().Select(k => (k, AgentKinds.Label(k)))], _settings.ThemeAgent ?? "", id =>
            {
                var agent = id.Length == 0 ? null : id;
                // El modelo es de un agente: al cambiarlo, vuelve al que corresponde a la calidad.
                if (agent != _settings.ThemeAgent) _settings.ThemeModel = null;
                _settings.ThemeAgent = agent;
                SettingsStore.Save(_settings);
            });
        else if (key == SettingsPages.ThemeModelKey) _ = ChooseThemeModelAsync();
        else return false;
        return true;
    }

    /// <summary>Los modelos los dice el agente: la primera vez, la lista tarda un momento en salir.</summary>
    async Task ChooseThemeModelAsync()
    {
        var agent = ThemeAgent;
        var models = await AgentAsk.ModelsAsync(agent);
        if (agent != ThemeAgent) return;
        Choose([("", L.T("Según la calidad")), .. models.Select(m => (m.Id, m.Label))], _settings.ThemeModel ?? "", id =>
        {
            _settings.ThemeModel = id.Length == 0 ? null : id;
            SettingsStore.Save(_settings);
        });
    }

    /// <summary>El agente que va a crear el próximo tema: el elegido o el que usa la persona.</summary>
    string ThemeAgent => _settings.ThemeAgent ?? AgentAsk.Order(_settings).FirstOrDefault() ?? AgentKinds.Claude;

    string ThemeAgentText => AgentAsk.Installed() is { } installed && (installed.Count > 1 || _settings.ThemeAgent is not null || installed.Any(k => k != AgentKinds.Claude))
        ? _settings.ThemeAgent is { } chosen ? AgentKinds.Label(chosen) : $"{L.T("Automático")} · {AgentKinds.Label(ThemeAgent)}" : "";

    string ThemeModelText => _settings.ThemeModel is { } model ? (ThemeAgent == AgentKinds.Claude ? ClaudeModels.Label(model) : null) ?? model : L.T("Según la calidad");

    /// <summary>«Media · Opus»: la calidad y el primer modelo que prueba (con Claude y sin un modelo elegido; los demás lo eligen al pedir).</summary>
    string QualityLabel((string Id, string Label, string[] Models) quality) =>
        ThemeAgent == AgentKinds.Claude && _settings.ThemeModel is null ? $"{L.T(quality.Label)} · {AssistantModels.Label(quality.Models[0])}" : L.T(quality.Label);

    string ThemeQualityText => QualityLabel(CustomThemes.Quality(_settings.ThemeQuality));

    /// <summary>phone: el id del pedido, si vino de un teléfono. Ese tema queda en la galería; cuál se usa aquí se elige aquí.</summary>
    async Task CreateThemeAsync(string prompt, ThemeChoice choice, string? phone = null)
    {
        if (prompt.Length == 0 || _themeCreating is not null) return;
        _themeCreating = prompt;
        using var cancel = _themeCancel = new CancellationTokenSource();
        PhoneThemes.Begin(phone, choice.Agent ?? ThemeAgent, DateTimeOffset.Now);
        ThemeDone(null);
        ThemeResult result;
        try
        {
            CustomThemes.FontInstalled = Ink.Installed;
            CustomThemes.InstalledFonts = Ink.Families;
            result = await CustomThemes.CreateAsync(prompt, _settings, cancel.Token, choice, (agent, again) =>
            {
                PhoneThemes.Ask(agent, again);
                PublishThemes();
            });
        }
        catch (Exception ex) { result = new(null, L.T("No se pudo crear el tema: {0}", ex.Message)); }
        finally
        {
            _themeCreating = null;
            _themeCancel = null;
        }
        PhoneThemes.End(result);
        if (result.Theme is not null && phone is null) SetCustomTheme(result.Theme.Id);
        ThemeDone(result.Error is { } error ? (error, true) : result.Note is { } note ? (note, false) : null);
    }

    void ImportTheme(string path)
    {
        var result = CustomThemes.Import(path);
        if (result.Theme is not null) SetCustomTheme(result.Theme.Id);
        ThemeDone(result.Error is { } error ? (error, true) : null);
    }

    /// <summary>Borra el tema; si era el elegido, vuelve a la paleta. false si no se pudo.</summary>
    bool DeleteTheme(string id)
    {
        if (_settings.CustomTheme == id) SetCustomTheme(null);
        var deleted = CustomThemes.Delete(id);
        ThemeDone(deleted ? null : (L.T("No se pudo borrar el tema."), true));
        return deleted;
    }

    /// <summary>Le cambia el nombre al tema, también si es el elegido. false si no se pudo.</summary>
    bool RenameTheme(string id, string name)
    {
        var renamed = CustomThemes.Rename(id, name);
        ThemeDone(renamed ? null : (L.T("No se pudo cambiar el nombre del tema."), true));
        return renamed;
    }

    /// <summary>La nota bajo el cuadro (null: ninguna) y Ajustes al día, en la bandeja y en la Console.</summary>
    void ThemeDone((string Text, bool Problem)? status)
    {
        (_themeStatus, _themeProblem) = status is { } s ? (s.Text, s.Problem) : (null, false);
        PushSettings();
    }

    /// <summary>Elige el tema propio (null: ninguno, manda la paleta) y lo aplica en toda la app.</summary>
    void SetCustomTheme(string? id)
    {
        _settings.CustomTheme = id;
        SettingsStore.Save(_settings);
        Theme.SelectedCustom = id;
        ApplyTheme();
    }
}
