using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Claupet;

/// <summary>Un proceso que escucha en un puerto TCP de este equipo. Pid 0: de un proceso que no es de ninguna sesión mirada.</summary>
readonly record struct PortListener(int Port, int Pid);

/// <summary>
/// Qué sesiones de la Terminal sirven una página abierta en el Navegador: el agente o uno de sus descendientes (un servidor
/// de desarrollo que dejó corriendo) escucha en el puerto de una pestaña local. Esas no se pausan solas (TerminalPane.Idle.cs):
/// al cerrar el proceso de la sesión se cerraría su servidor y la página dejaría de responder. Quién escucha se lee del
/// sistema: en Windows, de la tabla TCP (GetExtendedTcpTable, IPv4 e IPv6); en Linux, de /proc/net/tcp y tcp6 y de los
/// sockets de /proc/&lt;pid&gt;/fd; en macOS, con lsof. Leer la tabla y la regla son funciones puras; las llamadas al
/// sistema van aparte (Serving), fuera del hilo de la vista.
/// </summary>
static class LocalServers
{
    /// <summary>Lo que se espera a lsof y a ps en macOS: si tardan más, no se sabe (y se decide como si no se pudiera leer).</summary>
    static readonly TimeSpan CommandLimit = TimeSpan.FromSeconds(3);

    // ── La regla ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Si una sesión sirve alguna página abierta. sessionPids: el agente y sus descendientes (null si no se pudieron leer);
    /// listeners: quién escucha (null si no se pudo leer); openPorts: los puertos de las pestañas locales. Sin pestañas
    /// locales, o si nadie escucha en sus puertos, no sirve nada. Si no se sabe algo, se decide del lado que no corta
    /// nada: sin saber sus procesos, se retiene si alguien escucha en esos puertos; sin saber quién escucha, se retiene si
    /// la sesión tiene procesos hijos (el agente solo no sirve páginas).
    /// </summary>
    public static bool ServesOpenPage(IReadOnlyCollection<int>? sessionPids, IReadOnlyList<PortListener>? listeners, IReadOnlyCollection<int> openPorts)
    {
        if (openPorts.Count == 0) return false;
        if (listeners is null) return sessionPids is null || sessionPids.Count > 1;
        var open = listeners.Where(l => openPorts.Contains(l.Port)).ToList();
        if (open.Count == 0) return false;
        return sessionPids is null || open.Any(l => sessionPids.Contains(l.Pid));
    }

    /// <summary>
    /// De esas sesiones (el proceso de cada agente), las que sirven alguna de esas páginas (sus puertos). Lee el sistema:
    /// hay que llamarla fuera del hilo de la vista.
    /// </summary>
    public static IReadOnlySet<int> Serving(IReadOnlyList<int> roots, IReadOnlyCollection<int> ports)
    {
        var serving = new HashSet<int>();
        if (roots.Count == 0 || ports.Count == 0) return serving;
        var all = ProcessTree.ReadAll(CommandLimit);
        var trees = roots.Distinct().ToDictionary(root => root, root => all is null ? null
            : (IReadOnlyCollection<int>)new HashSet<int>([root, .. ProcessTree.Descendants(all, root).Select(p => p.Pid)]));
        var candidates = trees.Values.OfType<IReadOnlyCollection<int>>().SelectMany(t => t).ToHashSet();
        var listeners = Listeners(ports, candidates);
        foreach (var (root, pids) in trees)
            if (ServesOpenPage(pids, listeners, ports)) serving.Add(root);
        return serving;
    }

    /// <summary>Quién escucha en este equipo (en Linux, solo en esos puertos y entre esos procesos); null si no se pudo leer.</summary>
    static List<PortListener>? Listeners(IReadOnlyCollection<int> ports, IReadOnlyCollection<int> candidates)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return WindowsListeners();
            if (OperatingSystem.IsLinux()) return LinuxListeners(ports, candidates);
            if (OperatingSystem.IsMacOS()) return MacListeners();
        }
        catch (Exception) { }
        return null;
    }

    // ── Windows ─────────────────────────────────────────────────────────────────────────────

    const int AfInet = 2, AfInet6 = 23;
    /// <summary>TCP_TABLE_OWNER_PID_LISTENER: solo los sockets que escuchan, con el proceso dueño.</summary>
    const int TcpTableOwnerPidListener = 3;
    const uint NoError = 0, ErrorInsufficientBuffer = 122;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, uint reserved);

    static List<PortListener>? WindowsListeners()
    {
        var v4 = WindowsTable(AfInet);
        var v6 = WindowsTable(AfInet6);
        if (v4 is null && v6 is null) return null;
        return [.. ParseWindowsTable(v4 ?? [], ipv6: false), .. ParseWindowsTable(v6 ?? [], ipv6: true)];
    }

    /// <summary>La tabla tal como la entrega el sistema (MIB_TCPTABLE_OWNER_PID o MIB_TCP6TABLE_OWNER_PID); null si falla.</summary>
    static byte[]? WindowsTable(int family)
    {
        var size = 0;
        // Primero pide el tamaño; si entre una llamada y otra se abre otro socket, la tabla crece y se vuelve a pedir.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var buffer = size > 0 ? Marshal.AllocHGlobal(size) : IntPtr.Zero;
            try
            {
                var result = GetExtendedTcpTable(buffer, ref size, false, family, TcpTableOwnerPidListener, 0);
                if (result == NoError && buffer != IntPtr.Zero)
                {
                    var bytes = new byte[size];
                    Marshal.Copy(buffer, bytes, 0, size);
                    return bytes;
                }
                if (result != ErrorInsufficientBuffer) return null;
            }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            }
        }
        return null;
    }

    /// <summary>
    /// Lee la tabla de Windows: un DWORD con cuántas filas hay y después las filas. En IPv4 (MIB_TCPROW_OWNER_PID, 24 bytes)
    /// el puerto está en el byte 8 y el proceso en el 20; en IPv6 (MIB_TCP6ROW_OWNER_PID, 56 bytes), en el 20 y el 52. El
    /// puerto va en orden de red en los dos primeros bytes de su DWORD; lo demás, en el orden del equipo (little-endian).
    /// </summary>
    internal static List<PortListener> ParseWindowsTable(ReadOnlySpan<byte> table, bool ipv6)
    {
        var list = new List<PortListener>();
        if (table.Length < 4) return list;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(table);
        var (rowSize, portAt, pidAt) = ipv6 ? (56, 20, 52) : (24, 8, 20);
        for (long i = 0; i < count; i++)
        {
            var start = 4 + i * rowSize;
            if (start + rowSize > table.Length) break;
            var row = table.Slice((int)start, rowSize);
            var port = BinaryPrimitives.ReadUInt16BigEndian(row.Slice(portAt, 2));
            var pid = BinaryPrimitives.ReadUInt32LittleEndian(row.Slice(pidAt, 4));
            list.Add(new PortListener(port, (int)pid));
        }
        return list;
    }

    // ── Linux ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Los sockets que escuchan en esos puertos (de /proc/net/tcp y tcp6) y, de cada uno, cuál de los procesos candidatos
    /// lo tiene abierto (sus /proc/&lt;pid&gt;/fd). Los que no son de ningún candidato quedan con pid 0.
    /// </summary>
    static List<PortListener>? LinuxListeners(IReadOnlyCollection<int> ports, IReadOnlyCollection<int> candidates)
    {
        var sockets = new Dictionary<long, int>();
        var read = false;
        foreach (var file in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
        {
            try
            {
                foreach (var (port, inode) in ParseProcNet(File.ReadAllText(file)))
                    if (ports.Contains(port)) sockets[inode] = port;
                read = true;
            }
            catch (Exception) { }
        }
        if (!read) return null;
        var list = new List<PortListener>();
        var owned = new HashSet<long>();
        if (sockets.Count > 0)
            foreach (var pid in candidates)
            {
                try
                {
                    foreach (var fd in Directory.EnumerateFileSystemEntries($"/proc/{pid}/fd"))
                        if (SocketInode(new FileInfo(fd).LinkTarget) is { } inode && sockets.TryGetValue(inode, out var port) && owned.Add(inode))
                            list.Add(new PortListener(port, pid));
                }
                catch (Exception) { }
            }
        foreach (var (inode, port) in sockets)
            if (!owned.Contains(inode)) list.Add(new PortListener(port, 0));
        return list;
    }

    /// <summary>
    /// Lee /proc/net/tcp o tcp6: de cada socket que escucha (estado 0A), su puerto y su inodo. La primera línea es el
    /// encabezado; la dirección local va como «IP:PUERTO» en hexadecimal y el inodo es la décima columna.
    /// </summary>
    internal static List<(int Port, long Inode)> ParseProcNet(string text)
    {
        var list = new List<(int, long)>();
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 10 || f[3] != "0A") continue;
            var colon = f[1].LastIndexOf(':');
            if (colon < 0
                || !int.TryParse(f[1].AsSpan(colon + 1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var port)
                || !long.TryParse(f[9], NumberStyles.None, CultureInfo.InvariantCulture, out var inode) || inode == 0) continue;
            list.Add((port, inode));
        }
        return list;
    }

    /// <summary>El inodo de un descriptor que es un socket: su enlace dice «socket:[12345]». Null si es otra cosa.</summary>
    internal static long? SocketInode(string? linkTarget) =>
        linkTarget is { Length: > 9 } target && target.StartsWith("socket:[", StringComparison.Ordinal) && target.EndsWith(']')
        && long.TryParse(target.AsSpan(8, target.Length - 9), NumberStyles.None, CultureInfo.InvariantCulture, out var inode)
            ? inode : null;

    // ── macOS ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// lsof con lo justo: sin resolver nombres (-nP), solo TCP que escucha y en campos (-Fpn). Sale con 1 y sin nada
    /// escrito cuando no encuentra ninguno; si tarda, falla o no está, no se sabe (null).
    /// </summary>
    static List<PortListener>? MacListeners()
    {
        var run = ProcessRun.Run("/usr/sbin/lsof", ["-nP", "-iTCP", "-sTCP:LISTEN", "-Fpn"], CommandLimit);
        if (run is null || run.TimedOut) return null;
        if (run.Output.Trim().Length > 0) return ParseLsof(run.Output);
        return run.Code is 0 or 1 && run.Error.Trim().Length == 0 ? new List<PortListener>() : null;
    }

    /// <summary>
    /// Lee la salida de «lsof -Fpn»: una línea «p&lt;pid&gt;» abre cada proceso y cada «n&lt;dirección&gt;:&lt;puerto&gt;»
    /// («n*:5173», «n127.0.0.1:3000», «n[::1]:8080») es un socket suyo que escucha. Las demás líneas («f…») se saltan.
    /// </summary>
    internal static List<PortListener> ParseLsof(string text)
    {
        var list = new List<PortListener>();
        var pid = 0;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.Length < 2) continue;
            var value = line.AsSpan(1);
            switch (line[0])
            {
                case 'p':
                    pid = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : 0;
                    break;
                case 'n' when pid > 0 && !value.Contains("->", StringComparison.Ordinal):
                    var colon = value.LastIndexOf(':');
                    if (colon >= 0 && int.TryParse(value[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port))
                        list.Add(new PortListener(port, pid));
                    break;
            }
        }
        return list;
    }
}
