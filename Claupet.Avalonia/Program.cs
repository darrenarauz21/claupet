using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Claupet;

static class Program
{
    public static string[] Args { get; private set; } = [];

    [STAThread]
    static int Main(string[] args)
    {
        StartupTrace.Mark("main");
        Args = args;
        if (args.Contains(ConsoleLink.TrialFlag)) UseTrialData();
        // --hook: lo lanza Claude Code en cada evento, así que va antes que todo lo demás (no usa los ajustes ni el idioma).
        if (args.Contains(HookInstaller.HookFlag)) return HookInstaller.IsApprovals(args) ? Approvals.RunHook() : NoticeDetector.RunHook();
        // --lang <código>: ese idioma solo en esta ejecución (para probar las traducciones sin tocar los ajustes).
        L.Use(Array.IndexOf(args, "--lang") is var li and >= 0 && li + 1 < args.Length ? args[li + 1] : SettingsStore.Load().Language);

        // --uninstall (Windows): lo abre Configuración › Aplicaciones › Claupet › Desinstalar (Installation). Todavía sin
        // Avalonia: los mensajes son los de Windows. Las instalaciones de antes lo registraron como --desinstalar.
        if (OperatingSystem.IsWindows() && (args.Contains(Installation.UninstallFlag) || args.Contains(Installation.LegacyUninstallFlag)))
            return Installation.RunUninstaller(
                text => NativeMessage(text, MbYesNo | MbIconQuestion | MbDefButton2) == IdYes,
                text => NativeMessage(text, MbOk | MbIconInformation));

        // Si este equipo puede dibujar pizarras (WebView2 en Windows): lo usan las exportaciones y, sin una Console abierta,
        // las herramientas board_* del servidor MCP. Se mira recién cuando se necesita.
        LiveIssues.Here = () => CanvasLive.Issue;
        // --canvas-mcp: Claupet Canvas como servidor MCP por stdio, para los agentes (sin ventanas ni bandeja).
        if (args.Contains(CanvasMcp.Flag)) return CanvasMcp.Run();

        // Las extensiones: el anfitrión de una DLL y las herramientas para autores (ExtensionCli).
        if (ExtensionCli.TryRun(args) is { } extensionCode) return extensionCode;
        // Mismos modos de línea de comandos que la app de Windows.
        if (args.Contains("--dump")) return Dump.Run();
        if (args.Contains("--diag"))
        {
            var settings = SettingsStore.Load();
            SettingsStore.DetectNew(settings);
            Console.Write(Diagnostics.Report(settings, new SessionMonitor().Scan(settings.Accounts), 0));
            return 0;
        }
        // Los de prueba sin ventanas (--action, --ask, --answer, --say, --transcribe…): DevCommands.
        if (DevCommands.TryRun(args) is { } devCode) return devCode;

        if (OperatingSystem.IsLinux() && MissingLinuxLibraries() is { Length: > 0 } missing)
        {
            Console.Error.WriteLine(L.T("Claupet no puede abrir su ventana: faltan bibliotecas del sistema ({0}).", missing));
            Console.Error.WriteLine(L.T("Instálelas y vuelva a abrir la app:"));
            Console.Error.WriteLine("  Ubuntu, Debian, Mint:  sudo apt install libice6 libsm6 libfontconfig1");
            Console.Error.WriteLine("  Fedora:                sudo dnf install libICE libSM fontconfig");
            Console.Error.WriteLine("  Arch:                  sudo pacman -S libice libsm fontconfig");
            return 1;
        }

        // --console: Claupet Console, la ventana grande, en su propio proceso (la misma de Windows).
        if (args.Contains(ConsoleApp.Flag)) return ConsoleApp.Run(args);

        // El .exe descargado otra vez, con esta misma versión ya instalada (Windows): se abre la instalada.
        if (OperatingSystem.IsWindows() && args.Length == 0 && Installation.OpenInstalled(Environment.ProcessPath ?? "")) return 0;

        // --preview: abre la ventana aunque ya haya otra instancia (para probar cambios).
        var preview = args.Contains("--preview");
        using var mutex = new Mutex(true, ConsoleLink.TrayMutex, out var created);
        // --restart: la abrió la anterior al cambiar el idioma o al actualizarse; espera a que termine de cerrarse.
        if (!created && ConsoleApp.IsRestart(args)) created = WaitFor(mutex);
        if (!created && !preview)
        {
            if (args.Length > 0) return 0;
            // Abrir Claupet otra vez, sin argumentos, trae Claupet Console, como cualquier app (como en Windows).
            // El mutex se suelta antes: si no, una bandeja que arranque después creería que ya hay otra.
            mutex.Dispose();
            return ConsoleApp.Run(args);
        }
        // Lo que quedó con el nombre de antes de Claupet (la carpeta de datos, la entrada de inicio) pasa a este .exe.
        if (!preview)
        {
            DataFolder.Migrate();
            try { StartupRegistration.Migrate(); } catch (Exception) { }
        }

        // Un error inesperado queda anotado: sirve para el diagnóstico (los de la interfaz, además, no cierran la app: App).
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorLog.Write(e.ExceptionObject as Exception);
        StartupTrace.Mark("avalonia");
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>Espera el mutex de la instancia que se cierra; si se cerró sin soltarlo, igual queda tomado.</summary>
    /// <summary>
    /// --trial: los datos van a %TEMP%\claupet-prueba, con una copia de los ajustes y de los proyectos de verdad (la
    /// primera vez), así se prueba con lo de siempre sin tocarlo.
    /// </summary>
    static void UseTrialData()
    {
        var real = DataFolder.Root;
        var trial = Path.Combine(Path.GetTempPath(), "claupet-prueba");
        Directory.CreateDirectory(trial);
        foreach (var file in new[] { "settings.json", "terminal-proyectos.json", "editor-recientes.json", "proyectos.json" })
        {
            var from = Path.Combine(real, file);
            var to = Path.Combine(trial, file);
            try { if (File.Exists(from) && !File.Exists(to)) File.Copy(from, to); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        DataFolder.RootForTests = trial;
    }

    static bool WaitFor(Mutex mutex)
    {
        try { return mutex.WaitOne(TimeSpan.FromSeconds(15)); }
        catch (AbandonedMutexException) { return true; }
    }

    /// <summary>
    /// En Linux, Avalonia 11 carga siempre libICE y libSM (gestión de sesión de X11) y usa fontconfig.
    /// Vienen en los escritorios habituales, pero no en instalaciones mínimas.
    /// </summary>
    static string MissingLinuxLibraries()
    {
        var missing = new List<string>();
        foreach (var library in new[] { "libICE.so.6", "libSM.so.6", "libfontconfig.so.1" })
        {
            if (System.Runtime.InteropServices.NativeLibrary.TryLoad(library, out var handle))
                System.Runtime.InteropServices.NativeLibrary.Free(handle);
            else missing.Add(library);
        }
        return string.Join(", ", missing);
    }

    const uint MbOk = 0x0, MbYesNo = 0x4, MbIconQuestion = 0x20, MbIconInformation = 0x40, MbDefButton2 = 0x100, MbTopMost = 0x40000;
    const int IdYes = 6;

    /// <summary>Un mensaje de Windows, para el desinstalador (corre sin Avalonia).</summary>
    static int NativeMessage(string text, uint flags) => MessageBoxW(IntPtr.Zero, text, "Claupet", flags | MbTopMost);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .LogToTrace();
}

sealed class App : Application
{
    /// <summary>La bandeja. Nadie la lee: se guarda para que viva mientras corre la app (no se puede quitar).</summary>
    TrayController? _controller;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new HintStyle());
        RequestedThemeVariant = ThemeVariant.Default; // el del sistema, hasta que TrayController lee el elegido en Ajustes
        Name = "Claupet";
    }

    public override void OnFrameworkInitializationCompleted()
    {
        StartupTrace.Mark("framework");
        ClipboardPaste.Install();
        // Un error en la interfaz queda en el registro de errores y la app sigue, como en Claupet Console.
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            ErrorLog.Write(e.Exception);
            e.Handled = true;
        };
        var args = Program.Args;
        var preview = args.Contains("--preview");
        _controller = new TrayController(this,
            showOnStart: preview || args.Contains("--show"),
            sessionsView: args.Contains("--sessions"),
            activityView: args.Contains("--activity"),
            demo: args.Contains("--demo"),
            autoSetup: !preview || args.Contains("--setup"));
        StartupTrace.Mark("tray");
        // Cuando el hilo de la interfaz queda libre: ya corrió todo lo que el arranque dejó en cola.
        if (StartupTrace.Enabled)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => StartupTrace.Mark("idle"), Avalonia.Threading.DispatcherPriority.ApplicationIdle);
        base.OnFrameworkInitializationCompleted();
    }
}
