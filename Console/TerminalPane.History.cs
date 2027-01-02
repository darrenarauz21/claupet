namespace Claupet;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

/// <summary>
/// Retomar y pegar en una pestaña de agente: el historial de Claude Code (la pestaña Historial del panel o /resume) abre
/// la sesión elegida con --resume y con lo de antes a la vista; /clear y /new abren una pestaña nueva como esta; Ctrl+V
/// con una imagen la suma al pedido («[Imagen #1]»), como Claude Code en una terminal.
/// </summary>
sealed partial class TerminalPane
{
    /// <summary>Los comandos de la caja que hace la Terminal (los demás le llegan al agente). True si lo hizo.</summary>
    internal bool Command(Tab tab, string text)
    {
        switch (text.ToLowerInvariant())
        {
            case "/resume":
                // El historial, en el panel de la derecha.
                _projects.PanelOpen = true;
                _projects.PanelTab = "historial";
                _projects.Save();
                Build();
                return true;
            case "/clear" or "/new":
                // Una pestaña nueva como esta (la de ahora sigue, con lo suyo).
                var o = tab.Agent.Options;
                var account = Accounts().FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, o.ConfigDir ?? ""));
                OpenAgent(o.Kind, o.Folder, account, o.Model, tab.Agent.Effort ?? o.Effort);
                return true;
            default:
                return ExtensionCommand(tab, text);
        }
    }

    /// <summary>Los de Command que abren algo en esta ventana: desde un teléfono no sirven.</summary>
    static bool OnlyHere(string text) => text.ToLowerInvariant() is "/resume" or "/clear" or "/new";

    /// <summary>Es un comando de Command: el agente no se entera. agents: los del agente.</summary>
    bool NotForAgent(string text, IReadOnlyList<AgentCommand> agents) => OnlyHere(text) || OfExtension(text, agents);

    /// <summary>Los comandos de las extensiones encendidas, que dice la bandeja; vacío sin ella.</summary>
    public IReadOnlyList<AgentCommand> ExtensionCommands { get; set; } = [];

    /// <summary>Le pide a la bandeja que la extensión atienda ese comando (un id y lo escrito); false: no está.</summary>
    public Func<string, string, bool>? AskExtension { get; set; }

    readonly Dictionary<string, Tab> _extensionAsks = [];

    /// <summary>Es «/comando …» de una extensión. Si el agente tiene uno igual, es de él.</summary>
    bool OfExtension(string text, IReadOnlyList<AgentCommand> agents)
    {
        if (text.Length < 2 || text[0] != '/') return false;
        var name = text[1..].Split(' ', '\n')[0];
        bool Has(IEnumerable<AgentCommand> commands) => commands.Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return Has(ExtensionCommands) && !Has(agents);
    }

    /// <summary>El comando de una extensión: lo contesta ella en la pestaña, y el agente no se entera.</summary>
    bool ExtensionCommand(Tab tab, string text)
    {
        if (!OfExtension(text, tab.Agent.Driver.Commands)) return false;
        var id = Guid.NewGuid().ToString("N");
        if (AskExtension?.Invoke(id, text) != true) return false;
        _extensionAsks[id] = tab;
        OnChanged(tab, [tab.Agent.Transcript.Aside(AgentBlockKind.Ask, text)]);
        Dispatcher.UIThread.Post(_scroll.ScrollToEnd, DispatcherPriority.Background);
        return true;
    }

    /// <summary>Contestó la extensión: su respuesta, en la pestaña donde se escribió el comando.</summary>
    public void ExtensionAnswered(string id, string answer)
    {
        if (_extensionAsks.Remove(id, out var tab) && _tabs.Contains(tab)) OnChanged(tab, [tab.Agent.Transcript.Aside(AgentBlockKind.Notice, answer)]);
    }

    /// <summary>La bandeja se cerró: lo que esperaba una extensión ya no va a llegar.</summary>
    public void ExtensionsLost()
    {
        ExtensionCommands = [];
        foreach (var id in _extensionAsks.Keys.ToList()) ExtensionAnswered(id, L.T("Claupet se cerró antes de que la extensión contestara."));
    }

    /// <summary>
    /// Retoma una sesión anterior de Claude Code en una pestaña nueva: primero se lee su conversación (para verla) y
    /// después se abre Claude Code con --resume, con la cuenta, el modelo y el esfuerzo de la pestaña desde la que se pidió.
    /// Si ya está abierta en otra pestaña, se va a esa.
    /// </summary>
    void Resume(Tab from, PastSession past, bool replace = false, string draft = "")
    {
        if (past.Kind != AgentKinds.Claude)
        {
            ResumeOther(from.Agent.Options.Folder, past);
            return;
        }
        if (_tabs.FirstOrDefault(t => (!replace || t != from) && t.Shell is null && (t.Agent.Transcript.SessionId == past.Id || t.Agent.Options.Resume == past.Id)) is { } open)
        {
            Select(open);
            // La conversación ya estaba abierta en otra pestaña: sigue ahí, con lo escrito si se escribió algo.
            if (replace) ReplaceEnded(from, open, draft.Length > 0 ? draft : _input.Text ?? "");
            return;
        }
        var o = from.Agent.Options;
        var configDir = o.ConfigDir ?? global::Claupet.Account.DefaultDir;
        var account = Accounts().FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, configDir));
        AgentOptions options;
        if (from.Shell is null)
            options = new AgentOptions(o.Folder, o.ConfigDir, from.Agent.ChosenModel, from.Agent.Effort ?? o.Effort,
                ModeToReopen(from), AgentKinds.Claude, past.Id);
        else
        {
            // Desde una pestaña de shell (su historial es el de la cuenta de siempre): el modelo y el modo recordados.
            var last = TerminalRecents.Load();
            options = new AgentOptions(o.Folder, account?.ConfigDir, last.Model, last.Effort, null, AgentKinds.Claude, past.Id);
        }
        StartResumed(options, account?.Label ?? L.T("cuenta por defecto"), past, replace ? tab => ReplaceEnded(from, tab, draft) : null);
    }

    /// <summary>
    /// Retoma la sesión de otro agente (Codex, Gemini CLI, Copilot CLI, OpenCode) en una pestaña nueva: el agente la abre
    /// con lo suyo (thread/resume, session/load) y repite lo de antes. Si ya está abierta en otra pestaña, se va a esa.
    /// </summary>
    void ResumeOther(string folder, PastSession past)
    {
        if (_tabs.FirstOrDefault(t => t.Shell is null && (t.Agent.Transcript.SessionId == past.Id || t.Agent.Options.Resume == past.Id)) is { } open)
        {
            Select(open);
            return;
        }
        if (!Directory.Exists(folder)) return;
        OtherHistory.Forget(past.Kind, folder);
        var agent = NewAgent(new AgentOptions(folder, Kind: past.Kind, Resume: past.Id));
        agent.RestoreName(SessionTitles.GivenTo(past.Id));
        var tab = new Tab(agent, AgentKinds.Label(past.Kind));
        agent.Changed += changed => OnChanged(tab, changed);
        Add(tab);
        agent.Start();
        _input.Focus();
    }

    /// <summary>Lee la conversación de antes (aparte) y abre la pestaña que la sigue con --resume.</summary>
    void StartResumed(AgentOptions options, string label, PastSession past, Action<Tab>? placed = null)
    {
        var agent = NewAgent(options);
        _ = Task.Run(() =>
        {
            ClaudeHistory.Replay(past.Path, agent.Transcript);
            agent.RestoreName(SessionTitles.GivenTo(past.Id));
            agent.Transcript.Notice(L.T("Sesión retomada: lo de arriba es lo de antes. Siga escribiendo abajo."));
            Dispatcher.UIThread.Post(() =>
            {
                var tab = new Tab(agent, label);
                agent.Changed += changed => OnChanged(tab, changed);
                Add(tab);
                agent.Start();
                placed?.Invoke(tab);
                _input.Focus();
            });
        });
    }

    /// <summary>
    /// Lo que pidió la isla («Abrir en la terminal»): la pestaña donde ya está esa sesión o, si no está en ninguna, la
    /// sesión retomada en una pestaña nueva, con la cuenta de la sesión y el modelo de la última pestaña. Mientras se
    /// restauran las pestañas de antes se espera (puede ser una de ellas).
    /// </summary>
    public void OpenSession(SessionTarget target)
    {
        if (_restoring)
        {
            DispatcherTimer.RunOnce(() => OpenSession(target), TimeSpan.FromMilliseconds(200));
            return;
        }
        if (_tabs.FirstOrDefault(t => t.Shell is null && (t.Agent.Transcript.SessionId == target.Id || t.Agent.Options.Resume == target.Id
            || t.Key == target.Id || t.Agent.Driver.CanvasKey == target.Id)) is { } open)
        {
            Select(open);
            return;
        }
        if (target.OnlyOpen) return;
        var configDir = target.ConfigDir ?? global::Claupet.Account.DefaultDir;
        _ = Task.Run(() =>
        {
            var past = ClaudeHistory.Find(configDir, target.Folder, target.Id);
            Dispatcher.UIThread.Post(() =>
            {
                if (past is null || !Directory.Exists(target.Folder))
                {
                    // No hay de dónde retomarla: una pestaña nueva en su carpeta, si sigue existiendo.
                    if (Directory.Exists(target.Folder))
                        OpenAgent(AgentKinds.Claude, target.Folder, Accounts().FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, configDir)), null, null);
                    return;
                }
                var account = Accounts().FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, configDir));
                var last = TerminalRecents.Load();
                var options = new AgentOptions(target.Folder, account?.ConfigDir ?? target.ConfigDir, last.Model, last.Effort, null, AgentKinds.Claude, past.Id);
                StartResumed(options, account?.Label ?? L.T("cuenta por defecto"), past);
            });
        });
    }

    // ── Una sesión que terminó ──────────────────────────────────────────────────────────────

    /// <summary>La franja sobre la caja de una sesión que terminó: qué pasó y cómo seguir (antes, Intro no hacía nada).</summary>
    Grid EndedBar(string text, string action, Action reopen, Action? fresh = null)
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(16, 0, 14, 8) };
        var message = Ui.Text(text, 12.5, _ink.Secondary);
        message.TextWrapping = TextWrapping.Wrap;
        message.Margin = new Thickness(0, 0, 10, 0);
        bar.Children.Add(message);
        var button = Pill(action, _ink.Accent, Ink.On(_ink.Accent), reopen);
        Grid.SetColumn(button, 2);
        bar.Children.Add(button);
        if (fresh is null) return bar;
        var other = Pill(L.T("Abrir una nueva"), _ink.Pill, _ink.Text, fresh);
        other.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetColumn(other, 1);
        bar.Children.Add(other);
        return bar;
    }

    /// <summary>«Retomar la sesión» sigue la misma conversación; si no, se abre una nueva.</summary>
    static bool Resumes(TerminalAgent agent) =>
        agent.Options.Kind == AgentKinds.Claude ? (agent.Transcript.SessionId ?? agent.Options.Resume) is not null
            : agent.Paused ? agent.Options.Resume is not null : agent.Driver.Resumable && agent.Transcript.Blocks.Any(b => b.Kind == AgentBlockKind.Ask);

    /// <summary>Para qué estado de la pestaña se armó la franja.</summary>
    (Tab, bool, bool, string?)? _endedFor;

    static (Tab, bool, bool, string?) EndedState(Tab tab) => (tab, tab.Agent.Paused, tab.Hibernated, tab.Agent.ResumeProblem);

    Grid EndedOf(Tab tab)
    {
        var agent = tab.Agent;
        var text = !agent.Paused ? L.T("Esta sesión terminó: lo que escriba no llega hasta retomarla.")
            : agent.ResumeProblem is not null ? L.T("No se pudo retomar la conversación de antes. Lo escrito en la caja se queda.")
            : tab.Hibernated ? L.T("En pausa por estar quieta: se retoma al abrirla.")
            : agent.Options.Kind != AgentKinds.Claude && Resumes(agent)
                ? L.T("En pausa desde que se cerró Claupet Console: al retomarla vuelve la conversación de antes.")
                : L.T("En pausa desde que se cerró Claupet Console: lo que escriba no llega hasta retomarla.");
        var bar = EndedBar(text, Resumes(agent) ? L.T("Retomar la sesión") : L.T("Abrir de nuevo"), () => Reopen(tab),
            agent.ResumeProblem is not null ? () => OpenFresh(tab) : null);
        bar.IsVisible = agent.Ended;
        return bar;
    }

    /// <summary>La franja, al día con la pestaña: se rehace solo si cambió por qué no corre.</summary>
    void PaintEnded(Tab tab)
    {
        if (tab.Shell is null && _endedFor is { } before && before != EndedState(tab) && _ended.Parent is Panel holder)
        {
            var bar = EndedOf(tab);
            holder.Children[holder.Children.IndexOf(_ended)] = bar;
            (_ended, _endedFor) = (bar, EndedState(tab));
        }
        _ended.IsVisible = tab.Shell?.Ended ?? tab.Agent.Ended;
    }

    /// <summary>
    /// Sigue en una pestaña nueva lo que terminó, en la misma carpeta y con lo escrito en la caja (no se envía solo): Claude
    /// Code retoma su conversación si la tiene guardada; lo demás abre de nuevo. Una pestaña en pausa (volvió al abrir la
    /// Console) se retoma en ella misma.
    /// </summary>
    internal void Reopen(Tab tab)
    {
        if (tab.Reopening) return;
        var o = tab.Agent.Options;
        if (!Directory.Exists(o.Folder))
        {
            if (_ended.Children.OfType<TextBlock>().FirstOrDefault() is { } message)
                message.Text = L.T("La carpeta «{0}» ya no existe: no se puede abrir de nuevo aquí.", o.Folder);
            return;
        }
        if (tab.Agent.Paused || o.Kind != AgentKinds.Claude && CanResume(tab) && tab.Agent.PauseEnded(tab.FollowsSession))
        {
            ResumePaused(tab);
            return;
        }
        tab.Reopening = true;
        var draft = _input.Text ?? "";
        if (tab.Shell is { } shell)
        {
            OpenShell(shell.Shell, o.Folder, tab.Agent.Name);
            ReplaceEnded(tab, _current, draft);
            return;
        }
        var configDir = o.ConfigDir ?? global::Claupet.Account.DefaultDir;
        if (o.Kind == AgentKinds.Claude && (tab.Agent.Transcript.SessionId ?? o.Resume) is { } id
            && ClaudeHistory.List(configDir, o.Folder).FirstOrDefault(p => p.Id == id) is { } past)
        {
            Resume(tab, past, replace: true, draft);
            return;
        }
        OpenFresh(tab);
    }

    /// <summary>Una sesión nueva del mismo agente en lugar de esa pestaña, con lo escrito en su caja.</summary>
    internal void OpenFresh(Tab tab)
    {
        tab.Reopening = true;
        var o = tab.Agent.Options;
        var draft = _input.Text ?? "";
        var configDir = o.ConfigDir ?? global::Claupet.Account.DefaultDir;
        var account = Accounts().FirstOrDefault(a => global::Claupet.Account.SamePath(a.ConfigDir, configDir));
        OpenAgent(o.Kind, o.Folder, account, tab.Agent.ChosenModel, tab.Agent.Effort ?? o.Effort);
        ReplaceEnded(tab, _current, draft);
    }

    internal void ReplaceEnded(Tab ended, Tab? opened, string draft)
    {
        opened?.Images.AddRange(ended.Images);
        if (opened is not null && opened != ended && ended.Agent.Name is { } name) opened.Agent.Rename(name);
        // Sigue con el mismo especialista: una conversación retomada ya tiene su nota (salvo que no haya llegado a salir);
        // una nueva la recibe con el próximo pedido.
        if (opened is not null && opened != ended && ended.Role is { } role && opened.Agent.Options.Specialist is null)
        {
            opened.Role = role;
            opened.RoleRestore = ended.RoleRestore;
            opened.RoleNote = ended.RoleNote ?? (opened.Agent.Options.Resume is null ? SpecialistTools.RoleNote(role, null) : null);
            // El suyo o el que la persona eligió después.
            if (opened.Agent.Options.Kind == AgentKinds.Claude && opened.Agent.ChosenModel != ended.Agent.ChosenModel) opened.Agent.SetModel(ended.Agent.ChosenModel);
        }
        if (opened is not null && opened != ended && ended.Team.Count > 1 && opened.Agent.Options.Specialist is null) opened.Team = [.. ended.Team];
        if (opened is not null && opened != ended && opened.Agent.Options.Resume is not null)
        {
            opened.PhoneModeWas = PhoneModeToKeep(ended);
            RestorePhoneMode(opened);
        }
        // Queda en el lugar de la que reemplaza, no al final de la lista.
        if (opened is not null && opened != ended && _tabs.Remove(opened)) _tabs.Insert(_tabs.IndexOf(ended), opened);
        CloseTab(ended);
        if (opened is not null && opened.Role is not null && opened == _current) Select(opened);
        _input.Text = draft;
        _input.CaretIndex = draft.Length;
    }

    /// <summary>
    /// Pegar en la caja de un agente (Ctrl+V o el menú de la caja): una imagen copiada, o la ruta o la URL de una imagen, se
    /// suma al pedido como «[Imagen #N]» (como en Rider o en otras consolas), y los demás archivos copiados entran con su
    /// ruta. Un texto largo entra como «[Texto #N · 240 líneas]» y se manda entero al enviar (la caja no carga con él); el
    /// corto se pega como siempre, donde está el cursor y en lugar de lo elegido.
    /// </summary>
    async Task PasteIntoComposerAsync(Tab tab)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        string? text = null;
        try { text = await clipboard.TryGetTextAsync(); }
        catch (Exception) { }
        string? added = null;
        if (string.IsNullOrEmpty(text))
        {
            if (await ClipboardImageAsync(clipboard) is { } copied) added = Attach(tab, copied);
            else if (await ClipboardPaste.PathsAsync(clipboard) is { Count: > 0 } paths) added = await FilesForComposerAsync(paths, image => Attach(tab, image));
        }
        else if (PastedImages.Reference(text, tab.Agent.Options.Folder) is { } reference && await PastedImages.LoadAsync(reference) is { } image)
            added = Attach(tab, image);
        else added = LongText.IsLongPaste(text) ? AttachText(tab, text) : text;
        if (added is null) return;
        // Si mientras se leía el portapapeles se cambió de pestaña, la marca (y su texto) ya no van a esta caja.
        if (_current != tab) return;
        InsertInBox(added);
    }

    /// <summary>Pone el texto en la caja, donde está el cursor y en lugar de lo elegido, y deja el foco ahí (sin enviarlo).</summary>
    void InsertInBox(string added)
    {
        var current = _input.Text ?? "";
        var start = Math.Clamp(Math.Min(_input.SelectionStart, _input.SelectionEnd), 0, current.Length);
        var end = Math.Clamp(Math.Max(_input.SelectionStart, _input.SelectionEnd), start, current.Length);
        _input.Text = current[..start] + added + current[end..];
        _input.CaretIndex = start + added.Length;
        _input.Focus();
    }

    /// <summary>El texto largo va con el pedido; devuelve su marca para la caja («[Texto #1 · 240 líneas]», LongText).</summary>
    static string AttachText(Tab tab, string text)
    {
        var marker = LongText.PasteMarker(tab.Pastes.Count + 1, text);
        tab.Pastes.Add((marker, text));
        return marker + " ";
    }

    /// <summary>La imagen va con el pedido; devuelve su marca para la caja.</summary>
    static string Attach(Tab tab, AgentImage image)
    {
        tab.Images.Add(image);
        return $"[Imagen #{tab.Images.Count}] ";
    }

    /// <summary>Lo que entra a la caja por unos archivos copiados: las imágenes, con su marca (attach); lo demás, con su ruta.</summary>
    internal static async Task<string> FilesForComposerAsync(IEnumerable<string> paths, Func<AgentImage, string> attach)
    {
        var text = "";
        foreach (var path in paths)
            text += await ImageFileAsync(path) is { } image ? attach(image) : ClipboardPaste.Quote(path) + " ";
        return text;
    }

    /// <summary>El archivo, si es una imagen que se pueda mandar; null si no.</summary>
    static async Task<AgentImage?> ImageFileAsync(string path)
    {
        try
        {
            return ImageType(path) is { } type && new FileInfo(path) is { Exists: true, Length: < 20_000_000 }
                ? new AgentImage(type, Convert.ToBase64String(await File.ReadAllBytesAsync(path)))
                : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>La imagen del portapapeles (una captura, «Copiar imagen»); null si no hay.</summary>
    static async Task<AgentImage?> ClipboardImageAsync(IClipboard clipboard)
    {
        try
        {
            if (await clipboard.TryGetBitmapAsync() is { } bitmap)
            {
                using var png = new MemoryStream();
                bitmap.Save(png, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                bitmap.Dispose();
                return new AgentImage("image/png", Convert.ToBase64String(png.ToArray()));
            }
        }
        catch (Exception) { }
        return null;
    }

    static string? ImageType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        _ => null,
    };
}
