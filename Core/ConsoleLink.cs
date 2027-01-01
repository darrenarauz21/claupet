using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Claupet;

/// <summary>Una opción de una lista que la bandeja le pide elegir a Claupet Console. Danger: en rojo (desinstalar, revocar).</summary>
sealed record ConsoleOption(string Id, string Label, bool Danger = false);

/// <summary>
/// Un mensaje entre Claupet (la bandeja) y Claupet Console, una línea de JSON cada uno.
/// De la bandeja: «estado» (las secciones ya armadas, el idioma y los colores), «opciones» (una lista para
/// elegir, con su número), «mostrar» (traer la ventana al frente, en una sección o en «chat»), «chats» (la lista
/// de conversaciones) y «chat» (la conversación abierta, con lo que va llegando).
/// De la Console: «accion» (se tocó la fila Key; Value: lo escrito en un cuadro o el archivo elegido), «elegir» (Value de la lista Token; sin Value, se cerró sin
/// elegir) y los del chat, con la conversación en Key: «chat-abrir», «chat-nuevo» (con el id que elige la
/// Console), «chat-enviar» (Value: el mensaje), «chat-parar», «chat-borrar» y «chat-limpiar» (vacía la
/// conversación rápida).
/// </summary>
sealed record ConsoleMessage
{
    public string Type { get; init; } = "";
    public string? Key { get; init; }
    public string? Value { get; init; }
    public int Token { get; init; }
    public string? Language { get; init; }
    public string? Palette { get; init; }
    /// <summary>Con «estado»: el tema propio elegido (su id en temas/); sin él, ninguno.</summary>
    public string? CustomTheme { get; init; }
    /// <summary>Con «estado»: claro, oscuro o como el sistema (ThemeModes).</summary>
    public string? ThemeMode { get; init; }
    public IReadOnlyList<SettingsPage>? Pages { get; init; }
    public IReadOnlyList<ConsoleOption>? Options { get; init; }
    /// <summary>Con «estado»: los comandos de las extensiones encendidas, que la Terminal también atiende.</summary>
    public IReadOnlyList<AgentCommand>? Commands { get; init; }
    /// <summary>Con «estado»: las extensiones encendidas con pantalla y cuántas hay instaladas (null: esta bandeja no las carga).</summary>
    public IReadOnlyList<ExtensionScreen>? Screens { get; init; }
    public int? Extensions { get; init; }
    public IReadOnlyList<ChatSummary>? Chats { get; init; }
    public ChatView? Chat { get; init; }
    /// <summary>Con «chat-enviar»: los archivos adjuntos (rutas completas, de una misma carpeta).</summary>
    public IReadOnlyList<string>? Files { get; init; }
    /// <summary>Con «estado»: la versión de la bandeja (con su commit) y su ejecutable, para que la Console note que se actualizó.</summary>
    public string? AppVersion { get; init; }
    public string? AppPath { get; init; }
    /// <summary>Con «estado»: la cápsula de la versión nueva en la barra de arriba; null, ninguna (o se cerró en esta sesión de Claupet).</summary>
    public UpdateBanner? Update { get; init; }
    /// <summary>Con «estado»: hay teléfonos que atender, y la Console debe contar qué sesiones tiene abiertas (PhoneSessions).</summary>
    public bool Phone { get; init; }
    /// <summary>Con PhoneSessions: las sesiones abiertas en la Terminal.</summary>
    public IReadOnlyList<OpenSession>? Sessions { get; init; }
    /// <summary>Con PhoneSessions: con qué se puede abrir otra, con las palabras del protocolo del teléfono (TerminalPane.PhoneStart).</summary>
    public JsonObject? Start { get; init; }
    /// <summary>Con PhoneSessions: lo que se puede elegir en ellas, también con las palabras del protocolo (TerminalPane.PhoneChoices).</summary>
    public JsonObject? Choices { get; init; }
    /// <summary>Con PhoneWatched: las claves de las pestañas que mira algún teléfono. Con PhonesLeft: los teléfonos que siguen vinculados.</summary>
    public IReadOnlyList<string>? Watched { get; init; }
    /// <summary>Con PhoneOrdered: lo que pide el teléfono.</summary>
    public PhoneOrder? Order { get; init; }
    /// <summary>Con PhoneTalk: lo último que se dijo en la sesión, con las palabras del protocolo del teléfono (PhoneTalk).</summary>
    public JsonObject? Talk { get; init; }
    /// <summary>Con PhoneSheets: los planes y los canvas, en resumen, con las palabras del protocolo del teléfono (PhoneSheet).</summary>
    public JsonArray? Plans { get; init; }
    public JsonArray? Canvases { get; init; }
    /// <summary>Con PhoneSheet: el plan o el canvas, entero.</summary>
    public JsonObject? Sheet { get; init; }
}

/// <summary>
/// El canal con Claupet Console: una tubería con nombre que solo abre el mismo usuario de Windows.
/// Solo la bandeja guarda los ajustes; la Console muestra lo que le manda y le pide los cambios.
/// </summary>
static class ConsoleLink
{
    public const string State = "estado", Options = "opciones", Show = "mostrar", Action = "accion", Pick = "elegir";
    public const string Chats = "chats", Chat = "chat", ChatOpen = "chat-abrir", ChatNew = "chat-nuevo", ChatSend = "chat-enviar",
        ChatStop = "chat-parar", ChatDelete = "chat-borrar", ChatClear = "chat-limpiar";

    /// <summary>
    /// Las acciones (Key de «accion») de la cápsula de la versión nueva: su botón hace lo de la fila de Ajustes › Sistema
    /// (UpdateAct) y la ✕ la cierra hasta que Claupet se inicie de nuevo (UpdateClose).
    /// </summary>
    public const string UpdateAct = "update", UpdateClose = "update-close";

    /// <summary>
    /// La voz en el chat de la Console: ChatMic (Console → bandeja, Key: la conversación) empieza a escuchar o termina;
    /// ChatVoice (bandeja → Console) dice cómo va, en Token (Voice*), y lo oído o un aviso en Value.
    /// </summary>
    public const string ChatMic = "chat-microfono", ChatVoice = "chat-voz";

    /// <summary>Console → bandeja (Key: la de ChatMic): deja de escuchar sin pasar nada a texto (Esc); responde VoiceOff.</summary>
    public const string ChatMicCancel = "chat-microfono-cancelar";

    /// <summary>
    /// Cómo va la voz (Token de ChatVoice): apagada (con un aviso, si algo faltó), escuchando, lo que va entendiendo,
    /// pasándolo a texto y lo oído (Value; vacío si no entendió nada). VoiceLevel: el nivel del micrófono (Value, de 0 a 1,
    /// con punto), cada 100 ms mientras escucha; solo para la Terminal, que lo dibuja como onda.
    /// </summary>
    public const int VoiceOff = 0, VoiceListening = 1, VoicePartial = 2, VoiceConverting = 3, VoiceHeard = 4, VoiceLevel = 5;

    /// <summary>
    /// La clave de ChatMic y ChatVoice cuando el micrófono es el de una pestaña de la Terminal (y no un chat): lo oído
    /// vuelve a esa pestaña.
    /// </summary>
    public const string TerminalVoice = "terminal:";

    public static bool IsTerminalVoice(string? key) => key?.StartsWith(TerminalVoice, StringComparison.Ordinal) == true;

    /// <summary>
    /// El micrófono de la barra de la pizarra (Key de ChatMic y de ChatVoice): lo oído vuelve a la pizarra, no a un chat.
    /// </summary>
    public const string BoardVoice = "~pizarra";

    /// <summary>
    /// Leer en voz alta desde la Console (la explicación de una pizarra): Say (Console → bandeja, Key: un id, Value: el
    /// texto) lo dice con la voz elegida en Ajustes; Said (bandeja → Console, el mismo Key) avisa que terminó; SayStop corta.
    /// </summary>
    public const string Say = "decir", Said = "dicho", SayStop = "decir-parar";

    /// <summary>
    /// El título corto de una sesión del historial: la Console manda su id (Key) y su primer pedido (Value); la bandeja
    /// responde con el mismo id y el título (Value null si el asistente no pudo).
    /// </summary>
    public const string SessionTitle = "titulo-sesion";

    /// <summary>
    /// Un «/comando» de una extensión escrito en la Terminal: la Console manda un id (Key) y lo escrito (Value); la bandeja
    /// lo pasa a la extensión y responde con el mismo id y lo que contestó.
    /// </summary>
    public const string ExtensionCommand = "comando-extension";

    /// <summary>
    /// La pantalla de una extensión (Key: su id). Screen: lo que pide su página (Value, un JSON) y, de vuelta, la respuesta.
    /// ScreenReopen: la extensión no responde y la persona la quiere reabrir; la bandeja la detiene y contesta igual cuando
    /// ya se puede volver a abrir la página.
    /// </summary>
    public const string Screen = "pantalla", ScreenReopen = "pantalla-reabrir";

    /// <summary>
    /// Los teléfonos vinculados. PhoneSessions (Console → bandeja, en Sessions y Start): las sesiones abiertas, cada vez que cambia
    /// algo. PhoneClose (bandeja → Console, Key: la clave de la pestaña): un teléfono pidió cerrarla y ya lo confirmó allá.
    /// PhoneClosed (Console → bandeja, el mismo Key): quedó cerrada.
    /// PhoneWatched (bandeja → Console, en Watched): las sesiones que mira algún teléfono; de esas, y solo de esas, la Console
    /// manda PhoneTalk (Key: la clave) al oírlo y cada vez que cambia lo que se dice en ellas.
    /// PhoneOrdered (bandeja → Console, en Order): escribirle a una sesión, cambiarle el nombre u otra cosa, enviar ya o quitar
    /// un mensaje, detener su turno, contestar lo que preguntó o abrir otra; vuelve con el mismo Token y qué pasó en Value (PhoneReply).
    /// PhonesLeft (bandeja → Console, en Watched): los teléfonos vinculados, al empezar y cada vez que cambian.
    /// </summary>
    public const string PhoneSessions = "telefono-sesiones", PhoneClose = "telefono-cerrar", PhoneClosed = "telefono-cerrada",
        PhoneWatched = "telefono-miradas", PhoneTalk = "telefono-conversacion", PhoneOrdered = "telefono-pedido", PhonesLeft = "telefono-quedan";

    /// <summary>
    /// Los planes y los canvas para los teléfonos. PhoneSheets (Console → bandeja, en Plans y Canvases): los que hay, cada vez que
    /// cambia algo. PhoneSheetsWatched (bandeja → Console, en Watched; Key: PhoneSheet.Plan o Canvas): los que mira algún
    /// teléfono; de esos la Console manda PhoneSheet (Key: su id, Value: el tipo, en Sheet) al oírlo y cada vez que cambian.
    /// Mover una tarea y comentar van con PhoneOrdered.
    /// </summary>
    public const string PhoneSheets = "telefono-hojas", PhoneSheetsWatched = "telefono-hojas-miradas", PhoneSheet = "telefono-hoja";

    /// <summary>
    /// Bandeja → Console: Claupet se cierra. Solo la atiende la que quedó en segundo plano (ConsoleWindow.Background.cs): la
    /// que está a la vista sigue abierta, como siempre.
    /// </summary>
    public const string Quit = "salir";

    /// <summary>La conversación de la isla y la nubecita, que la Console muestra arriba de las guardadas.</summary>
    public const string QuickChat = "rapida";

    /// <summary>Ajustes › Consumo, para Show y --section: es de la Console (no una sección de la bandeja).</summary>
    public const string Usage = "consumo";

    /// <summary>Claupet.exe --console: Claupet Console, en su propio proceso.</summary>
    public const string Flag = "--console";

    /// <summary>
    /// --section=&lt;id&gt;: con qué sección de Ajustes se abre la Console. La de antes (--seccion=) también vale: una Console
    /// de una versión anterior se reabre con ella al actualizarse, y la que arranca ya es la nueva.
    /// </summary>
    public const string SectionFlag = "--section=", LegacySectionFlag = "--seccion=";

    /// <summary>La sección que piden los argumentos (con el nombre de ahora o el de antes); null si no piden ninguna.</summary>
    public static string? SectionIn(IEnumerable<string> args) =>
        args.FirstOrDefault(a => a.StartsWith(SectionFlag, StringComparison.Ordinal))?[SectionFlag.Length..]
        ?? args.FirstOrDefault(a => a.StartsWith(LegacySectionFlag, StringComparison.Ordinal))?[LegacySectionFlag.Length..];

    /// <summary>El que toma la bandeja: tomado, Claupet ya está abierto (también la de WinForms de antes de la 2.4).</summary>
    public static readonly string TrayMutex = MutexName("Claupet");

    /// <summary>El de Claupet Console: una sola ventana.</summary>
    public static readonly string ConsoleMutex = MutexName("Claupet-console");

    /// <summary>
    /// En Windows, «Local\» es la sesión de Windows. En Linux y macOS, .NET lo limita a la sesión del proceso (cada
    /// terminal tiene la suya), y la Console abierta desde el menú no vería la bandeja abierta al iniciar: allí va en
    /// «Global\», con el nombre del usuario para que siga siendo uno por persona.
    /// </summary>
    static string MutexName(string name) =>
        (OperatingSystem.IsWindows() ? @"Local\" + name : @"Global\" + name + "." + Environment.UserName) + Instance;

    /// <summary>
    /// --trial: una Console aparte para probar una compilación con Claupet abierto. Sus nombres de instancia llevan
    /// «.prueba» (no despierta a la de siempre ni se conecta con su bandeja) y sus datos van a una carpeta temporal.
    /// </summary>
    public const string TrialFlag = "--trial";

    // Se calcula al pedirlo: los nombres de arriba se inicializan antes que cualquier campo que vaya después.
    public static bool Trial => Environment.GetCommandLineArgs().Contains(TrialFlag);

    /// <summary>Lo que se agrega a los nombres de mutex y tuberías: nada, o «.prueba».</summary>
    public static string Instance => Trial ? ".prueba" : "";

    /// <summary>Si la bandeja está abierta.</summary>
    public static bool TrayRunning()
    {
        if (!Mutex.TryOpenExisting(TrayMutex, out var running)) return false;
        running.Dispose();
        return true;
    }

    /// <summary>Una tubería por usuario: con otra sesión abierta en el equipo, cada una tiene la suya.</summary>
    public static string PipeName => "Claupet.Console." + Environment.UserName + Instance;

    /// <summary>La versión de este ejecutable, con su commit («2.7.1+35814fe…»): dos compilaciones distintas no se confunden.</summary>
    public static string AppVersion { get; } =
        typeof(ConsoleLink).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion
        ?? SemVersion.App.ToString();

    /// <summary>
    /// La Console quedó vieja: la bandeja corre desde el mismo ejecutable pero ya es otra versión (se actualizó y se
    /// reinició mientras la Console seguía abierta con el código de antes). Una copia de prueba, en otra carpeta, no cuenta.
    /// </summary>
    public static bool Outdated(string? trayVersion, string? trayPath, string myVersion, string? myPath) =>
        trayVersion is { Length: > 0 } && trayPath is { Length: > 0 } && myPath is { Length: > 0 }
        && trayVersion != myVersion && Account.SamePath(trayPath, myPath);

    static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Encode(ConsoleMessage message) => JsonSerializer.Serialize(message, Json);

    /// <summary>null si la línea no es un mensaje (no se corta el canal por una línea rota).</summary>
    public static ConsoleMessage? Decode(string line)
    {
        try { return JsonSerializer.Deserialize<ConsoleMessage>(line, Json); }
        catch (JsonException) { return null; }
    }
}

/// <summary>
/// La sesión que la isla o una alerta piden ver en la Terminal de Claupet Console («Abrir en la terminal»). Id: la de Claude
/// Code, la clave de su pestaña o la de su agente (CanvasAgentModel). Va como la sección que se
/// abre («sesion:» y la sesión en JSON), así llega igual con la Console abierta o al abrirla.
/// </summary>
sealed record SessionTarget(string Id, string Folder, string? ConfigDir)
{
    const string Prefix = "sesion:";

    /// <summary>Si no está en ninguna pestaña, no se abre otra: solo se muestra la Terminal (una alerta, TrayController.Alerts.cs).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OnlyOpen { get; init; }

    [JsonIgnore]
    public string Section => Prefix + System.Text.Json.JsonSerializer.Serialize(this);

    public static SessionTarget? Parse(string? section)
    {
        if (section is null || !section.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<SessionTarget>(section[Prefix.Length..]) is { Id.Length: > 0, Folder.Length: > 0 } target ? target : null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
