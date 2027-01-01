using System.Diagnostics;

namespace Claupet;

/// <summary>
/// Lo que cada bandeja (la de Windows o la de la app Avalonia) le da a Claupet Console: los ajustes de este sistema, sus
/// acciones y el asistente que responde el chat. El resto (la tubería, las conversaciones, las listas para elegir) es
/// igual en todos los sistemas y lo hace ConsoleHost.
/// </summary>
interface IConsoleApp
{
    /// <summary>Lo que muestra Ajustes, ya listo (sin las filas de lo que este sistema todavía no tiene).</summary>
    SettingsState SettingsState();
    string Palette { get; }
    /// <summary>El tema propio elegido (su id en temas/); null, ninguno.</summary>
    string? CustomTheme => null;
    /// <summary>Claro, oscuro o como el sistema (ThemeModes).</summary>
    string ThemeMode => ThemeModes.System;
    /// <summary>La cápsula de la versión nueva en la barra de la Console; null, ninguna.</summary>
    UpdateBanner? UpdateBanner => null;
    /// <summary>Hace la acción de una fila; si muestra una lista para elegir, la pasa por ConsoleHost.Offer.</summary>
    void Act(string key);
    /// <summary>Lo escrito en un cuadro de Ajustes que no es de una extensión; false si esa clave no espera texto.</summary>
    bool Typed(string key, string value) => false;
    /// <summary>La conversación rápida: la de la isla y la nubecita donde las hay.</summary>
    ChatTarget QuickChat { get; }
    /// <summary>Lo que se ve debajo de «Conversación rápida» mientras está vacía.</summary>
    string QuickHint { get; }
    /// <summary>Lo que dice la conversación rápida abierta y vacía: qué es.</summary>
    string QuickAbout { get; }
    void AskQuick(string text);
    /// <summary>Con archivos adjuntos (de una misma carpeta): el asistente los lee.</summary>
    void AskQuick(string text, IReadOnlyList<string> files) => AskQuick(text);
    void StopQuick();
    void ClearQuick();
    /// <summary>Pregunta en una conversación guardada; lo que llega lo muestra chat.Show.</summary>
    Task AskAsync(ChatTarget chat, string text, CancellationToken cancel);
    /// <summary>Con archivos adjuntos (de una misma carpeta): el asistente los lee.</summary>
    Task AskAsync(ChatTarget chat, string text, IReadOnlyList<string> files, CancellationToken cancel) => AskAsync(chat, text, cancel);
    /// <summary>
    /// El micrófono del chat de la Console: empieza a escuchar para esa conversación (o termina, si ya escuchaba). Cómo va
    /// y lo oído se le cuentan con ConsoleHost.Voice.
    /// </summary>
    void ListenFor(string chat) { }
    /// <summary>Si escucha para ese chat o esa pestaña de la Terminal, deja de escuchar sin pasarlo a texto (Esc).</summary>
    void StopListening(string chat) { }
    /// <summary>Lo dice con la voz elegida en Ajustes; finished corre al terminar (o al cortarse), en cualquier hilo.</summary>
    void Say(string text, Action finished) => finished();
    /// <summary>Corta lo que se esté diciendo.</summary>
    void StopSaying() { }
    /// <summary>Hay teléfonos que atender: la Console cuenta qué sesiones tiene abiertas.</summary>
    bool Phone => false;
    /// <summary>La Console se abrió o se cerró.</summary>
    void ConsoleChanged(bool open) { }
    /// <summary>Las sesiones abiertas en la Terminal, para los teléfonos.</summary>
    void PhoneSessions(IReadOnlyList<OpenSession> sessions, System.Text.Json.Nodes.JsonObject? start, System.Text.Json.Nodes.JsonObject? choices) { }
    /// <summary>La Console cerró la sesión que pidió un teléfono.</summary>
    void PhoneClosed(string key) { }
    /// <summary>Qué pasó con lo que un teléfono pidió en una sesión (PhoneReply).</summary>
    void PhoneOrdered(int token, string reply) { }
    /// <summary>Lo último que se dijo en una sesión que mira un teléfono.</summary>
    void PhoneTalk(string key, System.Text.Json.Nodes.JsonObject talk) { }
    /// <summary>Los planes y los canvas que hay, en resumen, para los teléfonos.</summary>
    void PhoneSheets(System.Text.Json.Nodes.JsonArray plans, System.Text.Json.Nodes.JsonArray canvases) { }
    /// <summary>Un plan o un canvas (PhoneSheet.Plan o Canvas) que mira un teléfono, entero.</summary>
    void PhoneSheet(string kind, string id, System.Text.Json.Nodes.JsonObject sheet) { }
    /// <summary>El modelo que dice la cabecera del chat.</summary>
    string ChatModel { get; }
    bool ReadAloud { get; }
    /// <summary>Corre en el hilo de la interfaz de la bandeja.</summary>
    void Post(Action action);
    /// <summary>Un título corto para una sesión del historial, escrito por el asistente elegido; null si no pudo.</summary>
    Task<string?> SessionTitleAsync(string prompt, CancellationToken cancel) => Task.FromResult<string?>(null);
    /// <summary>Los «/comandos» de las extensiones encendidas.</summary>
    IReadOnlyList<AgentCommand> ExtensionCommands => [];
    /// <summary>Lo que contesta la extensión que atiende ese «/comando …».</summary>
    Task<string> ExtensionCommandAsync(string text) => Task.FromResult("");
    /// <summary>Las extensiones de esta bandeja, con sus pantallas; null si no las carga.</summary>
    ExtensionManager? ExtensionManager => null;
}

/// <summary>
/// La bandeja del lado de Claupet Console, igual en Windows, Linux y macOS: atiende la tubería, le manda las secciones
/// de Ajustes ya armadas y le pide a la bandeja las acciones de sus filas (las listas se muestran allá; solo la bandeja
/// guarda). El chat también se atiende aquí: las conversaciones se guardan en el equipo y responde el asistente de la app.
/// La bandeja que carga extensiones llama a UseExtensions: Ajustes › Extensiones las muestra y las maneja (ExtensionsPanel).
/// </summary>
sealed class ConsoleHost(IConsoleApp app) : IDisposable, IConsoleSurface
{
    readonly ConsoleServer _server = new();
    readonly ConversationStore _conversations = new(ConversationStore.DefaultFolder);
    readonly Dictionary<int, (Action<string> Pick, Action? Closed)> _picks = new();
    /// <summary>Las conversaciones guardadas abiertas o respondiendo, por id.</summary>
    readonly Dictionary<string, ChatTarget> _chats = new();
    readonly Dictionary<string, CancellationTokenSource> _asking = new();
    /// <summary>La acción que se está atendiendo la pidió la Console (y esta es su fila): sus listas se eligen allá.</summary>
    string? _key;
    int _token;
    /// <summary>La conversación que muestra la Console (null: está en otra parte o cerrada).</summary>
    string? _chatId;
    /// <summary>La rápida se borró de la lista (su papelera): no se muestra mientras siga vacía.</summary>
    bool _quickHidden;
    ExtensionsPanel? _extensions;

    public bool IsConnected => _server.IsConnected;

    /// <summary>Ajustes › Extensiones de la Console, para la bandeja que tiene un ExtensionManager. Una vez, al arrancar.</summary>
    public ExtensionsPanel UseExtensions(IExtensionsHost host) => _extensions = new ExtensionsPanel(host, this);

    /// <summary>El panel de las extensiones; null si esta bandeja no las carga.</summary>
    public ExtensionsPanel? Extensions => _extensions;

    public void Start()
    {
        _server.Connected += () => app.Post(() =>
        {
            _chatId = null; // la Console dice cuál abre
            _sentTurns = null; // una Console nueva no tiene ninguna conversación
            app.ConsoleChanged(open: true);
            PushSettings();
        });
        _server.Disconnected += () => app.Post(() => app.ConsoleChanged(open: false));
        _server.Received += message => app.Post(() => OnMessage(message));
        _server.Start();
    }

    public void Dispose() => _server.Dispose();

    void OnMessage(ConsoleMessage message)
    {
        switch (message.Type)
        {
            case ConsoleLink.Action when message.Key is { Length: > 0 } key:
                _key = key;
                try
                {
                    if (_extensions is { } extensions && ExtensionsPanel.Handles(key)) extensions.Act(key, message.Value);
                    else if (message.Value is not { } typed || !app.Typed(key, typed)) app.Act(key);
                }
                finally { _key = null; }
                break;
            case ConsoleLink.Pick when _picks.Remove(message.Token, out var picked):
                if (message.Value is { } value) picked.Pick(value);
                picked.Closed?.Invoke();
                PushSettings();
                break;
            case ConsoleLink.ChatOpen:
                _chatId = message.Key is { Length: > 0 } open && Chat(open) is not null ? open : ConsoleLink.QuickChat;
                _sentTurns = null; // al abrirla, la Console la vuelve a pintar: va entera
                PushChats();
                PushChat(_chatId);
                break;
            case ConsoleLink.ChatNew:
                // La Console pone el id, para saber cuál mostrar sin esperar la respuesta.
                var created = _conversations.Create(message.Key);
                _chats[created.Id] = SavedTarget(created);
                _chatId = created.Id;
                _sentTurns = null;
                PushChats();
                PushChat(created.Id);
                break;
            // Con archivos, el texto puede faltar (el asistente cuenta qué hay en ellos).
            case ConsoleLink.ChatSend when message.Key is { Length: > 0 } id && message.Value is { } text
                && (text.Length > 0 || message.Files is { Count: > 0 }):
                var files = message.Files ?? [];
                if (id == ConsoleLink.QuickChat)
                {
                    if (files.Count > 0) app.AskQuick(text, files);
                    else app.AskQuick(text);
                }
                else if (Chat(id) is { } chat)
                {
                    if (_asking.Remove(id, out var previous)) previous.Cancel();
                    var cancel = _asking[id] = new CancellationTokenSource();
                    _ = files.Count > 0 ? app.AskAsync(chat, text, files, cancel.Token) : app.AskAsync(chat, text, cancel.Token);
                }
                break;
            case ConsoleLink.ChatMic when message.Key is { Length: > 0 } listen:
                app.ListenFor(listen);
                break;
            case ConsoleLink.ChatMicCancel when message.Key is { Length: > 0 } stop:
                app.StopListening(stop);
                break;
            case ConsoleLink.Say when message.Key is { Length: > 0 } say && message.Value is { Length: > 0 } spoken:
                app.Say(spoken.Length > 2000 ? spoken[..2000] : spoken, () => app.Post(() =>
                {
                    if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.Said, Key = say });
                }));
                break;
            case ConsoleLink.SayStop:
                app.StopSaying();
                break;
            case ConsoleLink.ChatStop when message.Key is { Length: > 0 } id:
                if (id == ConsoleLink.QuickChat) app.StopQuick();
                else if (_asking.Remove(id, out var asking)) asking.Cancel();
                break;
            case ConsoleLink.ChatDelete when message.Key == ConsoleLink.QuickChat:
                // La rápida no se borra del disco (siempre existe): se vacía y sale de la lista hasta que se vuelva a usar.
                _quickHidden = true;
                app.ClearQuick();
                PushChats();
                break;
            case ConsoleLink.ChatDelete when message.Key is { Length: > 0 } id:
                if (_asking.Remove(id, out var running)) running.Cancel();
                _chats.Remove(id);
                _conversations.Delete(id);
                if (_chatId == id) _chatId = ConsoleLink.QuickChat;
                PushChats();
                PushChat(_chatId);
                break;
            case ConsoleLink.ChatClear:
                app.ClearQuick();
                PushChats();
                break;
            case ConsoleLink.SessionTitle when message.Key is { Length: > 0 } session && message.Value is { Length: > 0 } prompt:
                _ = TitleAsync(session, prompt);
                break;
            case ConsoleLink.ExtensionCommand when message.Key is { Length: > 0 } asked && message.Value is { Length: > 0 } command:
                _ = CommandAsync(asked, command);
                break;
            case ConsoleLink.Screen when message.Key is { Length: > 0 } screen && message.Value is { Length: > 0 } request && app.ExtensionManager is { } manager:
                _ = ScreenAsync(manager, screen, request);
                break;
            case ConsoleLink.PhoneSessions:
                app.PhoneSessions(message.Sessions ?? [], message.Start, message.Choices);
                break;
            case ConsoleLink.PhoneClosed when message.Key is { Length: > 0 } closed:
                app.PhoneClosed(closed);
                break;
            case ConsoleLink.PhoneOrdered when message.Value is { Length: > 0 } reply:
                app.PhoneOrdered(message.Token, reply);
                break;
            case ConsoleLink.PhoneTalk when message.Key is { Length: > 0 } talking && message.Talk is { } talk:
                app.PhoneTalk(talking, talk);
                break;
            case ConsoleLink.PhoneSheets when message is { Plans: { } plans, Canvases: { } canvases }:
                app.PhoneSheets(plans, canvases);
                break;
            case ConsoleLink.PhoneSheet when message is { Key: { Length: > 0 } shown, Value: PhoneSheet.Plan or PhoneSheet.Canvas, Sheet: { } sheet }:
                app.PhoneSheet(message.Value, shown, sheet);
                break;
            case ConsoleLink.ScreenReopen when message.Key is { Length: > 0 } reopen && app.ExtensionManager is { } stopping:
                _ = ReopenAsync(stopping, reopen);
                break;
        }
    }

    async Task CommandAsync(string id, string text)
    {
        string answer;
        try { answer = await app.ExtensionCommandAsync(text); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write(ex);
            answer = ex.Message;
        }
        if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.ExtensionCommand, Key = id, Value = answer });
    }

    async Task ScreenAsync(ExtensionManager manager, string id, string request)
    {
        try
        {
            var reply = await ExtensionScreens.AnswerAsync(manager, id, request);
            if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.Screen, Key = id, Value = reply });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorLog.Write(ex); }
    }

    async Task ReopenAsync(ExtensionManager manager, string id)
    {
        try { await manager.StopAsync(id); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ErrorLog.Write(ex); }
        if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.ScreenReopen, Key = id });
    }

    /// <summary>De a dos títulos a la vez: un historial largo no abre un montón de consultas juntas.</summary>
    readonly SemaphoreSlim _titling = new(2);

    async Task TitleAsync(string session, string prompt)
    {
        string? title = null;
        await _titling.WaitAsync();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            title = await app.SessionTitleAsync(prompt, limit.Token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        finally { _titling.Release(); }
        if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.SessionTitle, Key = session, Value = title });
    }

    /// <summary>Claupet se cierra: la Console que quedó en segundo plano, también.</summary>
    public void Quit()
    {
        if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.Quit });
    }

    /// <summary>Un teléfono pidió cerrar esa sesión.</summary>
    public void CloseSession(string key)
    {
        if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.PhoneClose, Key = key });
    }

    /// <summary>Un teléfono le escribe a una sesión, detiene su turno, mueve una tarea…</summary>
    public void PhoneOrder(PhoneOrder order)
    {
        if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.PhoneOrdered, Order = order });
    }

    /// <summary>Las sesiones que mira algún teléfono.</summary>
    public void WatchSessions(IReadOnlyList<string> keys)
    {
        if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.PhoneWatched, Watched = keys });
    }

    /// <summary>Cambió la lista de teléfonos vinculados: estos siguen.</summary>
    public void PhonesLeft(IReadOnlyList<string> phones)
    {
        if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.PhonesLeft, Watched = phones });
    }

    /// <summary>Los planes o los canvas (kind: PhoneSheet.Plan o Canvas) que mira algún teléfono.</summary>
    public void WatchSheets(string kind, IReadOnlyList<string> ids)
    {
        if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.PhoneSheetsWatched, Key = kind, Watched = ids });
    }

    /// <summary>Cómo va la voz del chat de la Console (ConsoleLink.Voice*), con lo oído o un aviso.</summary>
    public void Voice(string chat, int state, string? text = null)
    {
        if (_server.IsConnected) _server.Send(new ConsoleMessage { Type = ConsoleLink.ChatVoice, Key = chat, Token = state, Value = text });
    }

    /// <summary>
    /// Si la acción vino de la Console, la lista se le manda para que la muestre junto a su fila y la respuesta llega
    /// como «elegir». false: la bandeja muestra su menú de siempre.
    /// </summary>
    public bool Offer(IEnumerable<(string Id, string Label)> options, string selected, Action<string> pick, Action? onClosed) =>
        Offer(options.Select(o => new ConsoleOption(o.Id, o.Label)).ToList(), selected, pick, onClosed);

    /// <summary>Lo mismo, con opciones que pueden ir en rojo (desinstalar, revocar).</summary>
    public bool Offer(IReadOnlyList<ConsoleOption> options, string selected, Action<string> pick, Action? onClosed = null)
    {
        if (_key is null || !_server.IsConnected) return false;
        var token = ++_token;
        _picks[token] = (pick, onClosed);
        _server.Send(new ConsoleMessage
        {
            Type = ConsoleLink.Options,
            Key = _key,
            Token = token,
            Value = selected,
            Options = options,
        });
        return true;
    }

    /// <summary>Las secciones de Ajustes (con el estado ya armado, si se tiene a mano) y la conversación abierta.</summary>
    public void PushSettings(SettingsState? state = null)
    {
        if (!_server.IsConnected) return;
        var pages = SettingsPages.Build(state ?? app.SettingsState());
        _server.Send(new ConsoleMessage
        {
            Type = ConsoleLink.State,
            Language = L.Language,
            Palette = app.Palette,
            CustomTheme = app.CustomTheme,
            ThemeMode = app.ThemeMode,
            Pages = _extensions is { } extensions ? extensions.Merge(pages) : pages,
            AppVersion = ConsoleLink.AppVersion,
            AppPath = Environment.ProcessPath,
            Update = app.UpdateBanner,
            Phone = app.Phone,
            Commands = app.ExtensionCommands,
            Screens = app.ExtensionManager is { } manager ? ExtensionScreens.Of(manager) : null,
            Extensions = app.ExtensionManager?.Installed.Count,
        });
        // El modelo y «leer en voz alta» también están en la cabecera del chat.
        PushChat(_chatId);
    }

    // Lo que el panel de las extensiones le pide a la Console.
    bool IConsoleSurface.Offer(IReadOnlyList<ConsoleOption> options, string selected, Action<string> pick) => Offer(options, selected, pick);
    void IConsoleSurface.Push() => PushSettings();
    void IConsoleSurface.Post(Action action) => app.Post(action);

    void IConsoleSurface.Show(string section)
    {
        if (Open(section) is { } problem) ErrorLog.Write(new InvalidOperationException(problem));
    }

    /// <summary>Cambió la conversación rápida (la isla respondió, se vació…): se ve en la Console si está abierta.</summary>
    public void QuickChanged(bool asking)
    {
        if (_chatId == ConsoleLink.QuickChat) PushChat(ConsoleLink.QuickChat);
        if (!asking && _chatId is not null) PushChats(); // lo que se ve debajo de «Conversación rápida»
    }

    /// <summary>La conversación con ese id: la rápida o una guardada; null si no existe.</summary>
    ChatTarget? Chat(string id)
    {
        if (id == ConsoleLink.QuickChat) return app.QuickChat;
        if (_chats.TryGetValue(id, out var open)) return open;
        if (_conversations.Load(id) is not { } conversation) return null;
        return _chats[id] = SavedTarget(conversation);
    }

    ChatTarget SavedTarget(Conversation conversation) =>
        new(new SavedChat(conversation, _conversations), AssistantVoice.Console, island: false, asking =>
        {
            PushChat(conversation.Id);
            // Al llegar un turno cambian el título, el orden y lo que se ve debajo en la lista.
            if (!asking) PushChats();
        });

    /// <summary>La lista de conversaciones: la rápida arriba y las guardadas de la más reciente a la más vieja.</summary>
    void PushChats()
    {
        if (!_server.IsConnected) return;
        var quick = app.QuickChat.Log.Turns;
        // Borrada de la lista: vuelve en cuanto tenga mensajes (la isla o la nubecita respondieron, o se escribió en ella).
        if (quick.Count > 0) _quickHidden = false;
        var chats = new List<ChatSummary>();
        if (!_quickHidden)
            chats.Add(new(ConsoleLink.QuickChat, L.T("Conversación rápida"), quick.Count > 0 ? Conversations.PreviewOf(quick) : app.QuickHint,
                DateTimeOffset.Now, Quick: true));
        var saved = _conversations.List();
        // Una nueva sin mensajes todavía no está en disco: se muestra igual mientras está abierta.
        foreach (var open in _chats.Values.Select(c => ((SavedChat)c.Log).Conversation))
            if (open.Turns.Count == 0 && open.Id == _chatId) saved.Insert(0, open);
        chats.AddRange(saved.Select(c => new ChatSummary(c.Id, c.Title.Length > 0 ? c.Title : L.T("Conversación nueva"),
            Conversations.PreviewOf(c.Turns), c.Updated)));
        _server.Send(new ConsoleMessage { Type = ConsoleLink.Chats, Chats = chats });
    }

    /// <summary>La conversación que la Console ya tiene entera y cuántos turnos tenía (null: hay que mandársela entera).</summary>
    (string Id, int Turns)? _sentTurns;

    /// <summary>
    /// La conversación abierta en la Console, con lo que va llegando; solo si es la que muestra. Si desde la última vez solo
    /// cambió lo que llega (los mismos turnos), va sin los turnos (ChatView.StreamOnly).
    /// </summary>
    void PushChat(string? id)
    {
        if (id is null || id != _chatId || !_server.IsConnected || Chat(id) is not { } chat) return;
        var title = chat.Log is SavedChat { Conversation: var c } ? c.Title.Length > 0 ? c.Title : L.T("Conversación nueva") : L.T("Conversación rápida");
        var turns = chat.Log.Turns;
        var streamOnly = chat.Streaming is not null && _sentTurns == (id, turns.Count);
        _server.Send(new ConsoleMessage
        {
            Type = ConsoleLink.Chat,
            Chat = new ChatView(id, title, streamOnly ? [] : turns.ToList(), chat.Streaming, chat.Asking, app.ChatModel, app.ReadAloud,
                id == ConsoleLink.QuickChat ? app.QuickAbout : null) { StreamOnly = streamOnly },
        });
        if (!streamOnly) _sentTurns = (id, turns.Count);
    }

    /// <summary>
    /// Abre Claupet Console o, si ya está abierta, la trae al frente: en una sección de Ajustes, o en el chat si no se
    /// indica. null si se abrió; si no, por qué no se pudo.
    /// </summary>
    public string? Open(string? section = null)
    {
        if (_server.IsConnected)
        {
            _server.Send(new ConsoleMessage { Type = ConsoleLink.Show, Key = section });
            return null;
        }
        // Es el mismo ejecutable, en otro proceso: la bandeja no carga la ventana grande.
        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
            start.ArgumentList.Add(ConsoleLink.Flag);
            if (section is not null) start.ArgumentList.Add(ConsoleLink.SectionFlag + section);
            Process.Start(start)?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            ErrorLog.Write(ex);
            return ex.Message;
        }
    }
}
