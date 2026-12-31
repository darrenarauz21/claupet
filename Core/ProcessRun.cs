using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Claupet;

/// <summary>
/// Correr un programa de consola sin ventana: los comandos cortos (git, PowerShell, schtasks, el navegador que imprime un
/// PDF…) esperan su resultado con un tiempo máximo, y los programas largos (los agentes, los asistentes de las
/// extensiones) arrancan con la entrada y la salida conectadas. Antes cada lugar armaba lo mismo a mano.
/// </summary>
static class ProcessRun
{
    /// <summary>
    /// Lo que dejó un comando: su código, lo que escribió en la salida y en el error, y si se pasó del tiempo (entonces se
    /// cerró, con todo lo que había abierto, y Code es -1).
    /// </summary>
    public sealed record Result(int Code, string Output, string Error, bool TimedOut)
    {
        public bool Ok => !TimedOut && Code == 0;
    }

    /// <summary>
    /// Corre el comando y espera su resultado como mucho timeout, sin trabar el hilo. null si no se pudo arrancar (el
    /// programa no está). Si se cancela con cancel, lo cierra y lanza OperationCanceledException. encoding: el de la
    /// salida y el error (por defecto, el de la consola); environment: variables que se suman o cambian.
    /// </summary>
    public static async Task<Result?> RunAsync(string program, IEnumerable<string> args, TimeSpan timeout, CancellationToken cancel = default,
        Encoding? encoding = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        using var process = Start(program, args, encoding, environment);
        return await FinishAsync(process, timeout, cancel).ConfigureAwait(false);
    }

    /// <summary>Lo mismo con un programa ya armado (Piped): se le escribe input, se cierra su entrada y se espera su resultado.</summary>
    public static async Task<Result?> RunAsync(ProcessStartInfo start, string input, TimeSpan timeout, CancellationToken cancel = default)
    {
        using var process = Open(start);
        try
        {
            if (process is not null) await process.StandardInput.WriteAsync(input.AsMemory(), cancel).ConfigureAwait(false);
            process?.StandardInput.Close();
        }
        catch (IOException) { } // se cerró sin leerla: su resultado dice qué pasó
        return await FinishAsync(process, timeout, cancel).ConfigureAwait(false);
    }

    static async Task<Result?> FinishAsync(Process? process, TimeSpan timeout, CancellationToken cancel)
    {
        if (process is null) return null;
        // La salida y el error se leen enteros mientras corre: si se llenan sin leerlos, el programa se queda esperando.
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        try { await process.WaitForExitAsync(limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            Stop(process, output, error);
            cancel.ThrowIfCancellationRequested();
            return new Result(-1, "", "", TimedOut: true);
        }
        return new Result(process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false), TimedOut: false);
    }

    /// <summary>Lo mismo, esperando en este hilo (para lo que ya corre aparte o no puede ser asíncrono).</summary>
    public static Result? Run(string program, IEnumerable<string> args, TimeSpan timeout, Encoding? encoding = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        using var process = Start(program, args, encoding, environment);
        if (process is null) return null;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeout))
        {
            Stop(process, output, error);
            return new Result(-1, "", "", TimedOut: true);
        }
        process.WaitForExit(); // también espera a que terminen de leerse la salida y el error
        return new Result(process.ExitCode, output.Result, error.Result, TimedOut: false);
    }

    /// <summary>
    /// Un programa largo con la entrada, la salida y el error conectados en UTF-8 (la entrada sin la marca del principio),
    /// sin ventana: los agentes y los asistentes de las extensiones. Cada uno pone después su programa, sus argumentos y su
    /// entorno.
    /// </summary>
    public static ProcessStartInfo Piped(string? workingDirectory = null) => new()
    {
        WorkingDirectory = workingDirectory ?? "",
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
        StandardInputEncoding = new UTF8Encoding(false),
    };

    static Process? Start(string program, IEnumerable<string> args, Encoding? encoding, IReadOnlyDictionary<string, string>? environment)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (encoding is not null)
        {
            start.StandardOutputEncoding = encoding;
            start.StandardErrorEncoding = encoding;
        }
        // Cada argumento por separado (ArgumentList): nada pasa por una línea de comandos que haya que entrecomillar.
        foreach (var arg in args) start.ArgumentList.Add(arg);
        if (environment is not null)
            foreach (var (name, value) in environment) start.Environment[name] = value;
        return Open(start);
    }

    static Process? Open(ProcessStartInfo start)
    {
        try { return Process.Start(start); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or PlatformNotSupportedException) { return null; }
    }

    /// <summary>Lo cierra con todo lo que abrió; lo que quedaba por leer ya no importa (y su error no queda suelto).</summary>
    static void Stop(Process process, Task<string> output, Task<string> error)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException) { }
        _ = output.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        _ = error.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }
}
