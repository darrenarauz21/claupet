using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Claupet.Tests;

/// <summary>Antes de cualquier prueba: los datos de Claupet van a una carpeta temporal, nunca a los de verdad del usuario.</summary>
static class DatosDePrueba
{
#pragma warning disable CA2255 // en las pruebas es justo lo que hace falta
    [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
    internal static void Separar()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "claupet-pruebas", "datos-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        DataFolder.RootForTests = root;
        // Ni sus agentes: las pruebas que preguntan dicen cuáles hay.
        AgentAsk.Installed = () => [AgentKinds.Claude];
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(root, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
    }
}

/// <summary>
/// Hilos de sobra desde el principio. Las pruebas de la interfaz esperan su turno (Headless.Run) con un hilo del grupo
/// ocupado; con uno por núcleo se ocupaban todos, .NET agrega apenas uno o dos por segundo, y lo que la app hace aparte
/// (Task.Run, un aviso, la respuesta de un proceso) llegó a esperar 48 s: fallaba cualquier prueba que lo aguardara.
/// </summary>
static class HilosDePrueba
{
    const int Bastantes = 200;

#pragma warning disable CA2255 // en las pruebas es justo lo que hace falta
    [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
    internal static void Reservar()
    {
        ThreadPool.GetMinThreads(out var workers, out var io);
        ThreadPool.SetMinThreads(Math.Max(workers, Bastantes), io);
    }
}

/// <summary>
/// Hasta cuándo se espera algo que tiene que pasar (que un proceso arranque, que llegue un aviso). Se sigue apenas pasa: el
/// tope solo decide cuándo darlo por perdido, y va holgado porque con el equipo ocupado un proceso tarda decenas de segundos.
/// </summary>
static class Espera
{
    public static readonly TimeSpan Tope = TimeSpan.FromMinutes(2);

    public static async Task HastaAsync(Func<bool> listo)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!listo() && clock.Elapsed < Tope) await Task.Delay(50);
    }
}

/// <summary>
/// Lo último elegido en el menú de la pestaña nueva empieza de cero y, al terminar, vuelve a lo que había. El archivo es de
/// todas las pruebas: si una dejaba elegida una terminal, a la siguiente no le salía «Más» y fallaba según el orden.
/// </summary>
sealed class RecientesAparte : IDisposable
{
    static string FilePath => DataFolder.In("terminal-recientes.json");
    readonly string? _before = File.Exists(FilePath) ? File.ReadAllText(FilePath) : null;

    public RecientesAparte() => File.Delete(FilePath);

    public void Dispose()
    {
        if (_before is null) File.Delete(FilePath);
        else File.WriteAllText(FilePath, _before);
    }
}

/// <summary>Una carpeta temporal que se borra al terminar la prueba.</summary>
sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "claupet-pruebas", Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string this[string relative] => System.IO.Path.Combine(Path, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public string Write(string relative, string text)
    {
        var file = this[relative];
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text, new UTF8Encoding(false));
        return file;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (Exception) { }
    }

    /// <summary>La borra y espera a que ya no esté: Windows no la suelta mientras un proceso (git, por ejemplo) la tenga abierta.</summary>
    public void Quitar()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (Dispose(); Directory.Exists(Path); Dispose())
        {
            if (clock.Elapsed > Espera.Tope) throw new TimeoutException($"No se pudo borrar {Path}");
            Thread.Sleep(50);
        }
    }
}

/// <summary>Manifiestos, paquetes y claves de prueba.</summary>
static class TestKit
{
    public static string SkillManifest(string id = "prueba.notas", string version = "1.0.0", string extra = "") => $$"""
        {
          "schema": 1,
          "id": "{{id}}",
          "name": { "es": "Notas", "en": "Notes" },
          "version": "{{version}}",
          "author": "Autor de prueba",
          "license": "MIT",
          "provides": ["skill"],
          "runtime": { "type": "process", "command": "bin/notas.cmd" },
          "commands": [ { "name": "notas", "description": "Toma notas" } ],
          "permissions": ["pet", "notices"]{{extra}}
        }
        """;

    /// <summary>Una carpeta con el manifiesto y los archivos dados.</summary>
    public static string Folder(TempDir dir, string manifest, params (string Path, string Text)[] files)
    {
        var folder = System.IO.Path.Combine(dir.Path, "fuente-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(System.IO.Path.Combine(folder, "manifest.json"), manifest);
        foreach (var (path, text) in files)
        {
            var file = System.IO.Path.Combine(folder, path.Replace('/', System.IO.Path.DirectorySeparatorChar));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
        return folder;
    }

    /// <summary>Un .claupet armado con PackageBuilder (firmado si se da quien firma).</summary>
    public static string Package(TempDir dir, string folder, ExtensionSigner? signer = null)
    {
        var output = System.IO.Path.Combine(dir.Path, Guid.NewGuid().ToString("N")[..8] + ".claupet");
        var (digest, errors) = PackageBuilder.Build(folder, output, signer);
        Assert.True(digest is not null, string.Join("\n", errors));
        return output;
    }

    /// <summary>Un zip a mano, con las entradas tal cual (para paquetes hostiles).</summary>
    public static string RawZip(TempDir dir, params (string Name, byte[] Data)[] entries)
    {
        var output = System.IO.Path.Combine(dir.Path, Guid.NewGuid().ToString("N")[..8] + ".claupet");
        using var zip = ZipFile.Open(output, ZipArchiveMode.Create);
        foreach (var (name, data) in entries)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var s = entry.Open();
            s.Write(data);
        }
        return output;
    }

    public static ExtensionSigner NewSigner(string name = "Autor de prueba")
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new ExtensionSigner(key.ExportPkcs8PrivateKeyPem(), null, name);
    }

    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
}
