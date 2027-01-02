using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Claupet;

/// <summary>Un proceso visto desde la Terminal: su id, el de su padre y su nombre.</summary>
sealed record ProcInfo(int Pid, int ParentPid, string Name);

/// <summary>
/// Los procesos que abrió cada sesión de la Terminal (un servidor que dejó corriendo un agente, sus MCP…): los hijos y
/// nietos del proceso de la sesión. En Windows se leen con una instantánea de Toolhelp; en Linux, de /proc; en macOS
/// todavía no para el panel (muestra solo el agente), y con ps para la pausa de las sesiones (ReadAll).
/// </summary>
static class ProcessTree
{
    public static IReadOnlyList<ProcInfo> Snapshot()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return WindowsSnapshot();
            if (OperatingSystem.IsLinux()) return LinuxSnapshot();
        }
        catch (Exception) { }
        return [];
    }

    /// <summary>
    /// Todos los procesos, también en macOS (con ps, esperando como mucho limit), o null si no se pudieron leer. Lo usa la
    /// pausa de las sesiones para saber cuáles sirven una página del Navegador (LocalServers); el panel sigue con Snapshot.
    /// </summary>
    public static IReadOnlyList<ProcInfo>? ReadAll(TimeSpan limit)
    {
        IReadOnlyList<ProcInfo> all = OperatingSystem.IsMacOS()
            ? ProcessRun.Run("/bin/ps", ["-axo", "pid=,ppid=,comm="], limit) is { Ok: true } ps ? ParsePs(ps.Output) : []
            : Snapshot();
        return all.Count > 0 ? all : null;
    }

    /// <summary>
    /// La salida de «ps -axo pid=,ppid=,comm=» (sin encabezado): una línea por proceso, «pid ppid programa». El programa
    /// puede ser una ruta con espacios; queda su nombre. Las líneas que no se entienden se saltan.
    /// </summary>
    internal static List<ProcInfo> ParsePs(string text)
    {
        var list = new List<ProcInfo>();
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var parts = raw.Trim().Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var pid)
                || !int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parent)) continue;
            var name = parts.Length > 2 ? Path.GetFileName(parts[2].Trim().TrimEnd('/')) : "";
            list.Add(new ProcInfo(pid, parent, name));
        }
        return list;
    }

    /// <summary>Los descendientes de root, en orden (primero los hijos), sin repetir y sin el propio root.</summary>
    public static IReadOnlyList<ProcInfo> Descendants(IReadOnlyList<ProcInfo> all, int root)
    {
        var children = all.Where(p => p.Pid != p.ParentPid).ToLookup(p => p.ParentPid);
        var found = new List<ProcInfo>();
        var seen = new HashSet<int> { root };
        var queue = new Queue<int>([root]);
        while (queue.Count > 0)
            foreach (var child in children[queue.Dequeue()])
                if (seen.Add(child.Pid))
                {
                    found.Add(child);
                    queue.Enqueue(child.Pid);
                }
        return found;
    }

    /// <summary>
    /// De esas sesiones (el proceso de cada agente y desde cuándo pudo dejar algo corriendo), las que tienen un proceso
    /// abierto desde entonces. Si no se pueden leer, todas: no se corta nada sin saber. Fuera del hilo de la vista.
    /// </summary>
    public static IReadOnlySet<int> StillRunning(IReadOnlyList<(int Pid, DateTimeOffset Since)> sessions)
    {
        if (sessions.Count == 0) return new HashSet<int>();
        if (ReadAll(TimeSpan.FromSeconds(3)) is not { } all) return sessions.Select(s => s.Pid).ToHashSet();
        return sessions.Where(s => Descendants(all, s.Pid).Any(p => !Helper(p.Name) && StartedAfter(p.Pid, s.Since))).Select(s => s.Pid).ToHashSet();
    }

    /// <summary>
    /// No es trabajo: la consola que Windows le pone a cada programa, y el que OpenCode (2.6) deja abierto desde su primer
    /// comando para correr los demás. Lo que corre dentro de él es hijo suyo y sí cuenta.
    /// </summary>
    internal static bool Helper(string name) => Path.GetFileNameWithoutExtension(name) is "conhost" or "opencode-pty";

    static bool StartedAfter(int pid, DateTimeOffset since)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited && process.StartTime >= since.LocalDateTime;
        }
        catch (ArgumentException) { return false; } // ya terminó
        catch (Exception) { return true; }
    }

    /// <summary>La memoria en uso de un proceso (working set), o null si ya no está.</summary>
    public static long? Memory(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited ? null : process.WorkingSet64;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Detiene el proceso y lo que abrió.</summary>
    public static void Stop(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill(entireProcessTree: true);
        }
        catch (Exception) { }
    }

    static List<ProcInfo> LinuxSnapshot()
    {
        var list = new List<ProcInfo>();
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out var pid)) continue;
            try
            {
                // /proc/<pid>/stat: «pid (nombre) estado ppid …»; el nombre puede tener espacios y paréntesis.
                var stat = File.ReadAllText(Path.Combine(dir, "stat"));
                var close = stat.LastIndexOf(')');
                var name = stat[(stat.IndexOf('(') + 1)..close];
                var rest = stat[(close + 2)..].Split(' ');
                list.Add(new ProcInfo(pid, int.Parse(rest[1]), name));
            }
            catch (Exception) { }
        }
        return list;
    }

    // ── Windows ─────────────────────────────────────────────────────────────────────────────

    const uint TH32CS_SNAPPROCESS = 0x2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    static List<ProcInfo> WindowsSnapshot()
    {
        var list = new List<ProcInfo>();
        var snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return list;
        try
        {
            var entry = new ProcessEntry32 { dwSize = (uint)Marshal.SizeOf<ProcessEntry32>() };
            for (var ok = Process32FirstW(snapshot, ref entry); ok; ok = Process32NextW(snapshot, ref entry))
                list.Add(new ProcInfo((int)entry.th32ProcessID, (int)entry.th32ParentProcessID, Path.GetFileNameWithoutExtension(entry.szExeFile)));
        }
        finally { CloseHandle(snapshot); }
        return list;
    }
}
