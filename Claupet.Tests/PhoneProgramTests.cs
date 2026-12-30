using System.Text;

namespace Claupet.Tests;

/// <summary>claupet-link sale del ejecutable de Claupet a la carpeta de datos, entero y uno solo.</summary>
public sealed class PhoneProgramTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), "claupet-programa-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    string Install(string content) =>
        PhoneProgram.Install(new MemoryStream(Encoding.UTF8.GetBytes(content)), new MemoryStream("licencias"u8.ToArray()), _folder);

    string[] Files => [.. Directory.GetFiles(_folder).Select(f => Path.GetFileName(f)!).Order()];

    [Fact]
    public void QuedaEnteroYNoSeEscribeDosVeces()
    {
        var file = Install("uno");
        Assert.Equal("uno", File.ReadAllText(file));
        Assert.Equal([Path.GetFileName(file), "LICENCIAS.txt"], Files);

        var written = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, written);
        Assert.Equal(file, Install("uno"));
        Assert.Equal(written, File.GetLastWriteTimeUtc(file));
    }

    [Fact]
    public void SiLoCambiaronVuelveElDeClaupet()
    {
        var file = Install("uno");
        File.WriteAllText(file, "otra cosa");
        Assert.Equal(file, Install("uno"));
        Assert.Equal("uno", File.ReadAllText(file));
    }

    [Fact]
    public void UnaVersiónNuevaReemplazaALaDeAntesAunqueSigaCorriendo()
    {
        var old = Install("uno");
        string file;
        using (File.OpenRead(old)) // como mientras corre: no se deja borrar
        {
            file = Install("dos");
            Assert.Equal("dos", File.ReadAllText(file));
            Assert.True(File.Exists(old));
        }
        Install("dos");
        Assert.Equal([Path.GetFileName(file), "LICENCIAS.txt"], Files);
    }
}
