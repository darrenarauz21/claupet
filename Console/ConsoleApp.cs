namespace Claupet;

using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

/// <summary>
/// Claupet Console es un modo de Claupet (--console): otro proceso, que se abre solo cuando se pide y se cierra con su
/// ventana. Es la misma en Windows, Linux y macOS: la atiende la bandeja de cada app por la tubería de ConsoleLink.
/// </summary>
static class ConsoleApp
{
    public const string Flag = ConsoleLink.Flag;

    public static string? Section { get; private set; }

    /// <summary>Los archivos que se pidió abrir en el editor (Claupet.exe --console archivo…).</summary>
    public static IReadOnlyList<string> Files { get; private set; } = [];

    /// <summary>
    /// Por aquí una Console que se abre con otra ya abierta le pide venir al frente (y le pasa sus archivos, uno por
    /// línea). Una tubería con nombre, porque los eventos con nombre solo existen en Windows. La copia de prueba tiene
    /// la suya (PreviewSuffix).
    /// </summary>
    static string WakePipe => "Claupet.ConsoleWake." + Environment.UserName + ConsoleLink.Instance + (_preview ? PreviewSuffix : "");

    /// <summary>
    /// Una copia de prueba (--preview) es una sola ventana aparte: con su propio candado y su propia tubería se abre al
    /// lado de la Console de siempre, en vez de traerla al frente y cerrarse.
    /// </summary>
    const string PreviewSuffix = ".prueba";

    /// <summary>
    /// El ejecutable de esta Console, tomado al abrir: al actualizarse, el archivo se reemplaza, y en Linux la ruta del
    /// proceso pasaría a ser la del archivo viejo («(deleted)»). Con ella se reabre con el nuevo.
    /// </summary>
    public static string? ExePath { get; private set; }

    /// <summary>La abrió otra Console que se cerró para reabrirse con la versión nueva: no vuelve a reiniciarse (sin bucles).</summary>
    public static bool Restarted { get; private set; }

    /// <summary>El modo con que se abre (ThemeModes); los cambios llegan después con «estado».</summary>
    public static string ThemeMode { get; private set; } = ThemeModes.System;

    static bool _preview;

    /// <summary>La abre la Console que se reinicia: espera a que esa termine de cerrarse (como la bandeja).</summary>
    public const string RestartFlag = "--restart";

    /// <summary>La que se reinicia estaba en segundo plano: la nueva también se abre escondida.</summary>
    public const string BackgroundFlag = "--background";

    /// <summary>Se abre en segundo plano, sin mostrar la ventana.</summary>
    public static bool InBackground { get; private set; }

    /// <summary>
    /// El nombre de antes de --restart. Se sigue aceptando: al actualizarse, la bandeja o la Console de la versión anterior
    /// abren la nueva con él.
    /// </summary>
    public const string LegacyRestartFlag = "--reiniciar";

    /// <summary>La abrió otra instancia que se reinicia (con el nombre de ahora o el de antes).</summary>
    public static bool IsRestart(string[] args) => args.Contains(RestartFlag) || args.Contains(LegacyRestartFlag);

    public static int Run(string[] args)
    {
        ExePath = Environment.ProcessPath;
        Restarted = IsRestart(args);
        InBackground = args.Contains(BackgroundFlag);
        _preview = args.Contains(PreviewFlag);
        // --section=<id>: con qué sección de Ajustes se abre (la manda la bandeja).
        Section = ConsoleLink.SectionIn(args);
        Files = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal) && File.Exists(a)).Select(Path.GetFullPath).ToList();
        var settings = SettingsStore.Load(); // solo se lee: los cambios los guarda la bandeja
        L.Use(settings.Language);
        Claupet.Theme.SelectedPalette = settings.Palette;
        ThemeMode = settings.ThemeMode;

        // Una sola ventana: si ya hay una abierta, se le pide que venga al frente (con los archivos) y esta se cierra. La
        // que se reinicia, en cambio, espera a que la anterior termine de cerrarse.
        using var mutex = new Mutex(true, ConsoleLink.ConsoleMutex + (_preview ? PreviewSuffix : ""), out var created);
        if (!created && Restarted) created = WaitFor(mutex);
        if (!created)
        {
            Native.AllowForeground();
            Wake(Files);
            return 0;
        }
        _ = Task.Run(ListenAsync);
        if (!ConsoleLink.Trial) StartTrayIfClosed(args.Contains(PreviewFlag));

        return AppBuilder.Configure<ConsoleApplication>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Espera el candado de la Console que se cierra; si se cerró sin soltarlo, igual queda tomado.</summary>
    static bool WaitFor(Mutex mutex)
    {
        try { return mutex.WaitOne(TimeSpan.FromSeconds(15)); }
        catch (AbandonedMutexException) { return true; }
    }

    /// <summary>
    /// Abre otra Console con el ejecutable de ahora (el nuevo, después de actualizar), que espera a que esta termine
    /// (--restart). section: la sección de Ajustes en que estaba, si estaba en una. background: estaba en segundo plano.
    /// </summary>
    public static void Reopen(string? section, bool background)
    {
        if (ExePath is not { } exe) return;
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        start.ArgumentList.Add(Flag);
        start.ArgumentList.Add(RestartFlag);
        if (background) start.ArgumentList.Add(BackgroundFlag);
        if (_preview) start.ArgumentList.Add(PreviewFlag);
        if (ConsoleLink.Trial) start.ArgumentList.Add(ConsoleLink.TrialFlag);
        if (section is not null) start.ArgumentList.Add(ConsoleLink.SectionFlag + section);
        try { Process.Start(start)?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { ErrorLog.Write(ex); }
    }

    /// <summary>Le pide a la Console abierta que venga al frente, con estos archivos.</summary>
    static void Wake(IReadOnlyList<string> files)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", WakePipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(2000);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { NewLine = "\n" };
            foreach (var file in files) writer.WriteLine(file);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
    }

    /// <summary>Espera los pedidos de otras Console que se abren: viene al frente y abre sus archivos.</summary>
    static async Task ListenAsync()
    {
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(WakePipe, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                using var reader = new StreamReader(pipe, new UTF8Encoding(false));
                var files = new List<string>();
                while (await reader.ReadLineAsync() is { } line)
                    if (File.Exists(line)) files.Add(line);
                Dispatcher.UIThread.Post(() =>
                {
                    ConsoleApplication.Window?.OpenFiles(files);
                    ConsoleApplication.Window?.BringToFront();
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ErrorLog.Write(ex);
                await Task.Delay(1000);
            }
        }
    }

    /// <summary>
    /// Desde un acceso directo, Claupet puede no estar abierto: se abre (el chat y los ajustes los atiende él) y la
    /// Console se conecta en cuanto esté listo.
    /// </summary>
    static void StartTrayIfClosed(bool preview)
    {
        if (ConsoleLink.TrayRunning() || Environment.ProcessPath is not { } exe) return;
        try { Process.Start(TrayStart(exe, preview))?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { ErrorLog.Write(ex); }
    }

    /// <summary>
    /// Cómo se abre la bandeja desde la Console: con este mismo .exe y, si la Console es de prueba (--preview), también de
    /// prueba. Sin eso, la bandeja de una copia de prueba abría el asistente, que la instalaba encima de la instalada.
    /// </summary>
    internal static ProcessStartInfo TrayStart(string exe, bool preview)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        if (preview) start.ArgumentList.Add(PreviewFlag);
        return start;
    }

    /// <summary>Una copia de prueba: abre aunque haya otra Claupet y no toca los hooks, el inicio ni la instalación.</summary>
    public const string PreviewFlag = "--preview";
}

sealed class ConsoleApplication : Application
{
    public static ConsoleWindow? Window { get; private set; }

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new HintStyle());
        // El tema del motor del editor (sus colores los pone EditorPane).
        Styles.Add(new StyleInclude(new Uri("avares://Claupet/")) { Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml") });
        // Las barras de desplazamiento y los globos de ayuda de toda la Console son los del diseño.
        Themes.Register(Resources);
        RequestedThemeVariant = Themes.Variant(ConsoleApp.ThemeMode); // el de Ajustes › Apariencia › Temas
        Name = "Claupet Console";
    }

    public override void OnFrameworkInitializationCompleted()
    {
        StartupTrace.Mark("framework");
        ClipboardPaste.Install();
        // Un error al dibujar una sección queda en el registro de errores y no cierra la ventana.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            ErrorLog.Write(e.Exception);
            e.Handled = true;
        };
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Window = new ConsoleWindow(ConsoleApp.Section);
            // La ventana principal se muestra sola al arrancar: en segundo plano no se le dice cuál es.
            if (!ConsoleApp.InBackground) desktop.MainWindow = Window;
        }
        if (StartupTrace.Enabled && Window is { } window)
        {
            window.Opened += (_, _) => StartupTrace.Mark("console");
            Dispatcher.UIThread.Post(() => StartupTrace.Mark("idle"), DispatcherPriority.ApplicationIdle);
        }
        base.OnFrameworkInitializationCompleted();
    }
}

static class Native
{
    /// <summary>
    /// Deja que Claupet traiga sus ventanas al frente (grabar una tecla, escribir la ciudad…): sin esto, Windows
    /// solo las hace parpadear en la barra de tareas porque la que está al frente es la Console.
    /// </summary>
    public static void AllowForeground()
    {
        if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(-1);
    }

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int processId);
}
