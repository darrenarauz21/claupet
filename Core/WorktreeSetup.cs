using System.Diagnostics;
using System.Text;

namespace Claupet;

/// <summary>Cómo terminó la preparación: si salió bien, su código de salida, si pasó el tope de tiempo y lo último que escribió.</summary>
sealed record WorktreeSetupResult(bool Ok, int? ExitCode, bool TimedOut, string Output);

/// <summary>
/// La preparación de un worktree nuevo (instalar dependencias, restaurar paquetes…): el comando que la persona guardó para
/// ese proyecto en los ajustes de Claupet. No se lee del repositorio, así un archivo del repo no corre comandos sin que nadie
/// los apruebe. Corre en el shell por defecto de la Terminal, en la carpeta del worktree, y se corta en el primer paso que
/// falla. En bash y zsh, con «set -e». En PowerShell (también Windows PowerShell 5.1) cada línea es un paso: se corta si
/// la línea da un error o si el programa que corrió termina con un código distinto de 0.
/// </summary>
static class WorktreeSetup
{
    /// <summary>Lo que puede tardar antes de cortarla.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Lo que se espera a que lleguen las últimas líneas después de que el shell terminó. Si algo que abrió la preparación
    /// sigue vivo con la salida abierta (un «npm run dev &amp;»), no se espera más: se detiene.
    /// </summary>
    static readonly TimeSpan Drain = TimeSpan.FromSeconds(3);

    /// <summary>Lo último que escribió y se muestra si falla.</summary>
    const int Tail = 6000;

    /// <summary>Los argumentos para correr command en ese shell, dentro de folder.</summary>
    public static IReadOnlyList<string> Arguments(ShellChoice shell, string command, string folder) => shell.Kind switch
    {
        // Codificado: así las comillas y los $ del comando llegan tal cual, en cualquier PowerShell.
        ShellKind.PowerShell => ["-NoLogo", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(PowerShellScript(command)))],
        ShellKind.Wsl => [.. shell.Distro is { Length: > 0 } distro ? new[] { "-d", distro } : [], "--cd", folder, "-e", "bash", "-lc", "set -e\n" + command],
        _ => ["-lc", "set -e\n" + command],
    };

    /// <summary>
    /// El guion de PowerShell: cada línea (sin las vacías ni los comentarios) va sola en su try, con $ErrorActionPreference
    /// en Stop para los errores de PowerShell, y después se mira $LASTEXITCODE para los programas. Así se corta en el primer
    /// paso que falla también en Windows PowerShell 5.1, donde $PSNativeCommandUseErrorActionPreference no existe. Una línea
    /// es un paso: un bloque de varias líneas (un if con la llave en otra línea) no se admite.
    /// </summary>
    public static string PowerShellScript(string command)
    {
        var script = new StringBuilder("$ErrorActionPreference = 'Stop'\n");
        foreach (var raw in command.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#')) continue;
            // La llave de cierre va en otra línea: un comentario al final del paso no se la come.
            script.Append("$global:LASTEXITCODE = 0\ntry {\n").Append(line).Append("\n} catch { ($_ | Out-String).TrimEnd(); exit 1 }\n")
                .Append("if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }\n");
        }
        return script.ToString();
    }

    /// <summary>
    /// Corre la preparación y espera a que termine (o al tope, o a que se cancele: entonces corta todo lo que abrió en el
    /// momento, aunque quien cancela esté cerrando la app). Lo que la preparación deje corriendo al terminar también se detiene.
    /// </summary>
    public static async Task<WorktreeSetupResult> RunAsync(ShellChoice shell, string folder, string command, TimeSpan limit, CancellationToken cancel = default)
    {
        var start = new ProcessStartInfo(shell.Program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = folder,
        };
        foreach (var arg in Arguments(shell, command, folder)) start.ArgumentList.Add(arg);
        // El bash de Git para Windows, como shell de inicio de sesión, se iría a la carpeta personal sin esto.
        start.Environment["CHERE_INVOKING"] = "1";
        var output = new StringBuilder();
        var outDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Note(string line)
        {
            lock (output)
            {
                output.AppendLine(line);
                if (output.Length > Tail * 2) output.Remove(0, output.Length - Tail);
            }
        }
        void Add(string? line, TaskCompletionSource done)
        {
            if (line is null) done.TrySetResult(); // se cerró esa salida
            else Note(line);
        }
        Process? process = null;
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        // En Windows, todo lo que abra la preparación va en un Job que se cierra al final: nada queda corriendo, aunque su
        // padre ya haya terminado (con Git Bash, el bash de adentro termina y su hijo ya no cuelga del que se abrió).
        using var job = new KillOnCloseJob();
        try
        {
            process = new Process { StartInfo = start, EnableRaisingEvents = true };
            var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            process.Exited += (_, _) => exited.TrySetResult();
            process.OutputDataReceived += (_, e) => Add(e.Data, outDone);
            process.ErrorDataReceived += (_, e) => Add(e.Data, errDone);
            if (!process.Start()) return new WorktreeSetupResult(false, null, false, L.T("No se pudo abrir {0}.", shell.Label));
            job.Add(process);
            var pid = process.Id;
            var running = process;
            // Cancelar corta el árbol ya, en el hilo que cancela (al cerrar la Console no hay un después).
            using var killOnCancel = cancel.Register(() =>
            {
                Assistant.Kill(running);
                StopLeftovers(pid);
            });
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.StandardInput.Close(); // nada de esperar a que alguien escriba
            if (process.HasExited) exited.TrySetResult();

            // Se espera a que el shell termine con su evento: WaitForExitAsync espera además a que se cierre la salida, y un
            // proceso que la preparación dejó corriendo la tendría abierta para siempre.
            wait.CancelAfter(limit);
            var stopped = Task.Delay(Timeout.Infinite, wait.Token);
            if (await Task.WhenAny(exited.Task, stopped) != exited.Task)
            {
                Assistant.Kill(process);
                StopLeftovers(pid);
                return new WorktreeSetupResult(false, null, !cancel.IsCancellationRequested, Text());
            }
            // Terminó: las últimas líneas, con un tope. Si algo que abrió sigue vivo con la salida abierta, se detiene.
            await Task.WhenAny(Task.WhenAll(outDone.Task, errDone.Task), Task.Delay(Drain, CancellationToken.None));
            if (!(outDone.Task.IsCompleted && errDone.Task.IsCompleted))
            {
                StopLeftovers(pid); // en Windows también lo cierra el Job, al final
                Note(L.T("(se detuvo lo que la preparación dejó corriendo)"));
            }
            return new WorktreeSetupResult(process.ExitCode == 0, process.ExitCode, false, Text());
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new WorktreeSetupResult(false, null, false, L.T("No se pudo abrir {0}: {1}", shell.Label, ex.Message));
        }
        finally
        {
            wait.Cancel(); // la espera de arriba no queda colgada
            if (process is not null)
            {
                // Si se salió por un error con el shell vivo, no queda corriendo.
                try { if (!process.HasExited) Assistant.Kill(process); }
                catch (InvalidOperationException) { } // nunca arrancó
                process.Dispose();
            }
        }

        string Text()
        {
            lock (output)
            {
                var text = output.ToString().TrimEnd();
                return text.Length > Tail ? "…" + text[^Tail..] : text;
            }
        }
    }

    /// <summary>
    /// Detiene lo que el shell dejó corriendo (sus hijos siguen diciendo que su padre es él, aunque ya haya terminado). Se
    /// buscan en la lista de procesos (Windows y Linux); devuelve cuántos se detuvieron.
    /// </summary>
    static int StopLeftovers(int pid)
    {
        var left = ProcessTree.Descendants(ProcessTree.Snapshot(), pid);
        foreach (var child in left) ProcessTree.Stop(child.Pid);
        return left.Count;
    }
}
