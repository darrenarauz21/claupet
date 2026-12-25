using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace Claupet.Tests;

/// <summary>
/// La pausa automática y el Navegador: una sesión cuyo agente (o un proceso que abrió) escucha en el puerto de una página
/// local abierta no se pausa, porque al cerrar su proceso se cerraría el servidor. Se prueba la regla y la lectura de cada
/// sistema con texto de ejemplo (la tabla de Windows, /proc/net/tcp de Linux, lsof y ps de macOS) y, al final, la lectura
/// real en este equipo con un socket que escucha solo en la dirección local.
/// </summary>
public sealed class PausaConServidorTests
{
    // ── La regla ─────────────────────────────────────────────────────────────────────────────

    const int Agent = 100, Shell = 101, Server = 102, Other = 900;
    static readonly int[] Session = [Agent, Shell, Server];
    static readonly int[] Vite = [5173];

    [Fact]
    public void SirveLaPaginaSiUnoDeSusProcesosEscuchaEnSuPuerto()
    {
        Assert.True(LocalServers.ServesOpenPage(Session, [new(5173, Server)], Vite));
        // El agente mismo también cuenta.
        Assert.True(LocalServers.ServesOpenPage(Session, [new(5173, Agent)], Vite));
    }

    [Fact]
    public void NoSirveNadaSiEscuchaOtroOEnOtroPuertoOSinPaginasLocales()
    {
        Assert.False(LocalServers.ServesOpenPage(Session, [new(5173, Other)], Vite));   // el servidor es de otro proceso
        Assert.False(LocalServers.ServesOpenPage(Session, [new(3000, Server)], Vite));  // escucha, pero esa página no está abierta
        Assert.False(LocalServers.ServesOpenPage(Session, [new(5173, Server)], []));    // ninguna página local abierta
        Assert.False(LocalServers.ServesOpenPage(null, [], Vite));                      // nadie escucha en ese puerto
    }

    [Fact]
    public void SiNoSeSabeSeDecideDelLadoQueNoCortaNada()
    {
        // No se pudo leer quién escucha: se retiene si la sesión tiene procesos hijos (el agente solo no sirve páginas).
        Assert.True(LocalServers.ServesOpenPage(Session, null, Vite));
        Assert.False(LocalServers.ServesOpenPage([Agent], null, Vite));
        Assert.True(LocalServers.ServesOpenPage(null, null, Vite));
        // No se pudieron leer sus procesos: se retiene si alguien escucha en ese puerto.
        Assert.True(LocalServers.ServesOpenPage(null, [new(5173, Other)], Vite));
        // Sin páginas locales, nada que retener.
        Assert.False(LocalServers.ServesOpenPage(null, null, []));
    }

    // ── Los puertos de las pestañas ─────────────────────────────────────────────────────────

    [Fact]
    public void LosPuertosSonLosDeLasPaginasLocales()
    {
        Uri?[] tabs =
        [
            new("http://localhost:5173/login"),
            new("http://127.0.0.1/"),
            new("https://localhost/"),
            new("http://[::1]:8080/"),
            new("http://0.0.0.0:3000/"),
            new("https://ejemplo.com:4000/"),
            new("file:///C:/informe.html"),
            null,
        ];
        Assert.Equal([80, 443, 3000, 5173, 8080], BrowserAddress.LocalPorts(tabs).Order());
        Assert.Empty(BrowserAddress.LocalPorts([]));
    }

    // ── Windows: la tabla de GetExtendedTcpTable ────────────────────────────────────────────

    /// <summary>Una tabla de ejemplo como la arma Windows: cuántas filas y cada fila con su puerto (orden de red) y su proceso.</summary>
    static byte[] WindowsTable(bool ipv6, params (int Port, uint Pid, ushort Junk)[] rows)
    {
        var (rowSize, portAt, pidAt, stateAt) = ipv6 ? (56, 20, 52, 48) : (24, 8, 20, 0);
        var table = new byte[4 + rows.Length * rowSize];
        BinaryPrimitives.WriteUInt32LittleEndian(table, (uint)rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            var row = table.AsSpan(4 + i * rowSize, rowSize);
            BinaryPrimitives.WriteUInt32LittleEndian(row[stateAt..], 2); // MIB_TCP_STATE_LISTEN
            if (ipv6) row[15] = 1; // ::1
            BinaryPrimitives.WriteUInt16BigEndian(row[portAt..], (ushort)rows[i].Port);
            // Los dos bytes altos del DWORD del puerto pueden traer cualquier cosa.
            BinaryPrimitives.WriteUInt16LittleEndian(row[(portAt + 2)..], rows[i].Junk);
            BinaryPrimitives.WriteUInt32LittleEndian(row[pidAt..], rows[i].Pid);
        }
        return table;
    }

    [Fact]
    public void LeeLaTablaDeWindowsEnIPv4YEnIPv6()
    {
        Assert.Equal([new PortListener(5173, 4242), new PortListener(3000, 77)],
            LocalServers.ParseWindowsTable(WindowsTable(false, (5173, 4242, 0), (3000, 77, 0xABCD)), ipv6: false));
        Assert.Equal([new PortListener(8080, 31337)],
            LocalServers.ParseWindowsTable(WindowsTable(true, (8080, 31337, 0)), ipv6: true));
    }

    [Fact]
    public void UnaTablaCortadaOVaciaNoRompe()
    {
        var table = WindowsTable(false, (5173, 4242, 0), (3000, 77, 0));
        Assert.Equal([new PortListener(5173, 4242)], LocalServers.ParseWindowsTable(table.AsSpan(0, table.Length - 1), ipv6: false));
        Assert.Empty(LocalServers.ParseWindowsTable([], ipv6: false));
        Assert.Empty(LocalServers.ParseWindowsTable(new byte[] { 9, 0, 0, 0 }, ipv6: true));
    }

    // ── Linux: /proc/net/tcp y tcp6, y los sockets de /proc/<pid>/fd ────────────────────────

    const string ProcNetTcp = """
          sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode
           0: 0100007F:1435 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 41234 1 0000000000000000 100 0 0 10 0
           1: 00000000:0BB8 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 41250 1 0000000000000000 100 0 0 10 0
           2: 0100007F:1435 0100007F:C350 01 00000000:00000000 00:00000000 00000000  1000        0 41300 1 0000000000000000 20 4 30 10 -1
        """;

    const string ProcNetTcp6 = """
          sl  local_address                         remote_address                        st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode
           0: 00000000000000000000000001000000:1F90 00000000000000000000000000000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 52001 1 0000000000000000 100 0 0 10 0
        """;

    [Fact]
    public void LeeLosQueEscuchanEnProcNet()
    {
        // La conexión establecida (01) no cuenta: solo los que escuchan (0A).
        Assert.Equal([(5173, 41234L), (3000, 41250L)], LocalServers.ParseProcNet(ProcNetTcp));
        Assert.Equal([(8080, 52001L)], LocalServers.ParseProcNet(ProcNetTcp6));
        Assert.Empty(LocalServers.ParseProcNet(""));
    }

    [Theory]
    [InlineData("socket:[41234]", 41234L)]
    [InlineData("pipe:[123]", null)]
    [InlineData("/dev/null", null)]
    [InlineData("socket:[]", null)]
    [InlineData(null, null)]
    public void ReconoceUnDescriptorQueEsSocket(string? link, long? inode) =>
        Assert.Equal(inode, LocalServers.SocketInode(link));

    // ── macOS: lsof y ps ────────────────────────────────────────────────────────────────────

    [Fact]
    public void LeeLaSalidaDeLsof()
    {
        const string lsof = "p4242\nf23\nn127.0.0.1:5173\nf24\nn[::1]:5173\np77\nf12\nn*:3000\n";
        Assert.Equal([new PortListener(5173, 4242), new PortListener(5173, 4242), new PortListener(3000, 77)], LocalServers.ParseLsof(lsof));
        Assert.Empty(LocalServers.ParseLsof(""));
    }

    [Fact]
    public void LeeLaSalidaDePs()
    {
        const string ps = "    1     0 /sbin/launchd\n  501     1 /Applications/Visual Studio Code.app/Contents/MacOS/Electron\n  600   501 node\nalgo que no es\n";
        Assert.Equal([new ProcInfo(1, 0, "launchd"), new ProcInfo(501, 1, "Electron"), new ProcInfo(600, 501, "node")], ProcessTree.ParsePs(ps));
    }

    // ── En este equipo ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void EnEsteEquipoReconoceAlProcesoQueEscucha()
    {
        // Un socket que escucha solo en la dirección local, en un puerto libre que elige el sistema.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var self = Environment.ProcessId;
            Assert.Contains(self, LocalServers.Serving([self], [port]));
            // Un proceso que no es este (ni su padre) no sirve esa página.
            Assert.DoesNotContain(int.MaxValue - 7, LocalServers.Serving([int.MaxValue - 7], [port]));
        }
        finally { listener.Stop(); }
    }
}
