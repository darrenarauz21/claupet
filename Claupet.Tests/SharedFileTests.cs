using System.Collections.Concurrent;
using System.Text.Json;

namespace Claupet.Tests;

/// <summary>Varios procesos leen y escriben los mismos canvas y planes: nadie pisa a nadie ni se queda sin guardar.</summary>
public sealed class SharedFileTests
{
    static void Update(string folder, object ops) =>
        PlanTools.Run("plan_update", JsonSerializer.SerializeToElement(new { path = "p.plan.json", ops }), folder, "Codex");

    [Fact]
    public void VariasSesionesQueCambianUnPlanALaVezNoSePisan()
    {
        using var dir = new TempDir();
        PlanTools.CreateEmpty(dir["p.plan.json"], "P");
        var errors = new ConcurrentBag<string>();
        // Se mide que nadie se pise, no lo rápido que es el disco.
        var wait = SharedFile.LockWait;
        SharedFile.LockWait = Espera.Tope;
        try
        {
            Parallel.For(0, 40, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                try { Update(dir.Path, new object[] { new { op = "task", id = $"t{i}", titulo = $"Tarea {i}" } }); }
                catch (Exception ex) { errors.Add(ex.Message); }
            });
        }
        finally { SharedFile.LockWait = wait; }
        Assert.Empty(errors);
        Assert.Equal(40, Plan.Parse(File.ReadAllText(dir["p.plan.json"])).Tasks.Count);
        // Ni el candado ni el temporal quedan en la carpeta de la persona.
        Assert.Equal(["p.plan.json"], Directory.EnumerateFileSystemEntries(dir.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task UnCanvasSeGuardaAunqueOtrosLoEstenLeyendo()
    {
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var doc = store.Create("C", "Codex", [new("insert", Kind: "markdown", Content: new string('x', 400_000))]);
        using var stop = new CancellationTokenSource();
        var missing = 0;
        var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
        {
            var other = new CanvasStore(dir.Path);
            while (!stop.IsCancellationRequested) if (other.Load(doc.Id) is null) Interlocked.Increment(ref missing);
        })).ToArray();
        var errors = new List<string>();
        for (var i = 0; i < 100; i++)
            try { store.Apply(doc.Id, [new("title", Title: "T" + i)], "Codex"); }
            catch (Exception ex) { errors.Add(ex.Message); }
        await stop.CancelAsync();
        await Task.WhenAll(readers);
        Assert.Empty(errors);
        Assert.Equal(0, missing); // y quien lee siempre encuentra un canvas entero
        Assert.Equal(101, store.Load(doc.Id)!.Version);
    }

    /// <summary>Un programa que no comparte el archivo (un editor, el antivirus, una versión anterior de Claupet) y lo suelta.</summary>
    [Fact]
    public void ReemplazarEsperaAQuienLoTieneAbiertoUnMomento()
    {
        using var dir = new TempDir();
        var file = dir.Write("a.json", "antes");
        var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        // En su propio hilo: con la suite entera corriendo, uno del grupo podía tardar más que la espera.
        var free = new Thread(() => { Thread.Sleep(300); held.Dispose(); });
        free.Start();
        SharedFile.Replace(file, "después");
        free.Join();
        Assert.Equal("después", SharedFile.ReadAllText(file));
    }

    [Fact]
    public void SiNoSePuedeEscribirSeAvisaYElCanvasQuedaComoEstaba()
    {
        if (!OperatingSystem.IsWindows()) return; // en Linux y macOS un archivo abierto se puede reemplazar
        using var dir = new TempDir();
        var store = new CanvasStore(dir.Path);
        var doc = store.Create("Antes", "Codex");
        using (new FileStream(dir[doc.Id + ".json"], FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<CanvasException>(() => store.Apply(doc.Id, [new("title", Title: "Después")], "Codex"));
        Assert.Equal("Antes", store.Load(doc.Id)!.Title);
        Assert.Empty(Directory.EnumerateFiles(dir.Path, "*.tmp"));
    }
}
