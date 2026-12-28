using Avalonia.Threading;

namespace Claupet;

/// <summary>
/// Las versiones nuevas en esta app (lo de buscar, bajar y comprobar está en Core: Updates). Aquí van el aviso, la fila de
/// Ajustes › Sistema, el permiso antes de bajarla y el cambio al reiniciar: con «Reiniciar ahora» o al salir.
/// </summary>
sealed partial class TrayController
{
    Updates? _updates;
    /// <summary>El aviso de la versión nueva: un clic lleva a Ajustes › Sistema de Claupet Console.</summary>
    Notice? _updateNotice;
    /// <summary>
    /// En qué iba la versión nueva cuando se cerró su cápsula en Claupet Console: no vuelve a salir hasta que Claupet se
    /// inicie de nuevo, salvo que avance (bajándola o lista). No se guarda en disco.
    /// </summary>
    UpdateStep? _bannerClosed;

    UpdateBanner? IConsoleApp.UpdateBanner => _updates?.Banner() is { } banner && banner.Step != _bannerClosed ? banner : null;

    /// <summary>La ✕ de la cápsula.</summary>
    void CloseUpdateBanner()
    {
        _bannerClosed = _updates?.Banner()?.Step;
        PushSettings();
    }

    void StartUpdates()
    {
        var updates = _updates = new Updates(_settings, () => SettingsStore.Save(_settings), action => Dispatcher.UIThread.Post(action));
        updates.Changed += PushSettings;
        updates.Found += release =>
        {
            if (!_settings.Notifications) return;
            ShowNotice(_updateNotice = new Notice(NoticeKind.Extension, L.T("Claupet {0} está disponible", release.Version),
                L.T("Clic para verla en Ajustes › Sistema"), ""));
        };
        // Una copia de prueba (--preview) no busca ni cambia nada: lo hace la app de siempre.
        if (Program.Args.Contains("--preview")) return;
        updates.CleanUp(ExePath);
        updates.Start();
    }

    /// <summary>«Buscar actualizaciones»: al encenderlo, busca ya.</summary>
    void ToggleUpdates()
    {
        _settings.CheckUpdates = !_settings.CheckUpdates;
        SettingsStore.Save(_settings);
        if (_settings.CheckUpdates && _updates is { } updates) _ = updates.CheckAsync();
    }

    /// <summary>La fila de la versión nueva: verla, bajarla (con permiso), cancelar o reiniciar con ella.</summary>
    async Task OnUpdateAsync()
    {
        if (_updates is not { } updates) return;
        switch (updates.Act())
        {
            case UpdateRequest.OpenPage:
                Shell.Open(updates.Page);
                break;
            case UpdateRequest.AskToInstall:
                if (await Dialogs.Confirm(updates.ConfirmText, _theme)) _ = updates.DownloadAsync();
                break;
            case UpdateRequest.Restart:
                if (updates.Apply(ExePath) is { } problem) await Dialogs.Info(L.T("No se pudo instalar la versión nueva: {0}", problem), _theme);
                else Restart();
                break;
        }
    }

    /// <summary>Al salir, la versión nueva ya comprobada toma el lugar de esta: la próxima vez abre la nueva.</summary>
    void ApplyUpdateOnExit()
    {
        _updates?.Apply(ExePath);
        _updates?.Dispose();
        _codexUpdates?.Dispose();
        _claudeUpdates?.Dispose();
    }

    CodexUpdates? _codexUpdates;
    /// <summary>El aviso de Codex: un clic lleva a Ajustes › Sistema, donde está su interruptor.</summary>
    Notice? _codexNotice;

    void StartCodexUpdates()
    {
        var codex = _codexUpdates = new CodexUpdates(_settings, () => SettingsStore.Save(_settings), action => Dispatcher.UIThread.Post(action));
        codex.Changed += PushSettings;
        codex.Notify += (title, detail) =>
        {
            if (_settings.Notifications) ShowNotice(_codexNotice = new Notice(NoticeKind.Extension, title, detail, ""));
        };
        // Una copia de prueba (--preview) muestra el interruptor, pero no instala nada.
        codex.Start(watch: !Program.Args.Contains("--preview"));
    }

    /// <summary>«Mantener Codex al día»: al encenderlo, mira ya.</summary>
    void ToggleCodexUpdates()
    {
        _settings.KeepCodexUpdated = !_settings.KeepCodexUpdated;
        SettingsStore.Save(_settings);
        if (!Program.Args.Contains("--preview")) _ = _codexUpdates?.CheckAsync();
    }

    ClaudeCodeUpdates? _claudeUpdates;
    /// <summary>El aviso de Claude Code: un clic lleva a Ajustes › Sistema, donde está su interruptor y, si espera, su botón.</summary>
    Notice? _claudeNotice;

    void StartClaudeUpdates()
    {
        var claude = _claudeUpdates = new ClaudeCodeUpdates(_settings, () => SettingsStore.Save(_settings), action => Dispatcher.UIThread.Post(action));
        claude.Changed += PushSettings;
        claude.Notify += (title, detail) =>
        {
            if (_settings.Notifications) ShowNotice(_claudeNotice = new Notice(NoticeKind.Extension, title, detail, ""));
        };
        // Una copia de prueba (--preview) muestra el interruptor, pero no instala nada.
        claude.Start(watch: !Program.Args.Contains("--preview"));
    }

    /// <summary>«Mantener Claude Code al día»: al encenderlo, mira ya.</summary>
    void ToggleClaudeUpdates()
    {
        _settings.KeepClaudeUpdated = !_settings.KeepClaudeUpdated;
        SettingsStore.Save(_settings);
        if (!Program.Args.Contains("--preview")) _ = _claudeUpdates?.CheckAsync();
    }
}
