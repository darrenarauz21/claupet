using System.Reflection;
using System.Security.Cryptography;

namespace Claupet;

/// <summary>
/// claupet-link va dentro del ejecutable de Claupet: así llega con el instalador y con cada actualización, que solo
/// cambian ese archivo, y lo cubre la misma firma. Para correr se saca a la carpeta de datos.
/// </summary>
static class PhoneProgram
{
    const string Resource = "telefonos/claupet-link", Notices = "telefonos/LICENCIAS.txt";

    static Assembly Here => typeof(PhoneProgram).Assembly;

    /// <summary>Esta copia lo trae. Las que se compilan sin él (empaquetar.py sin --link) no atienden teléfonos.</summary>
    public static bool Included { get; } = Here.GetManifestResourceInfo(Resource) is not null;

    /// <summary>El servidor de encuentro con el que se compiló (ClaupetServer en el proyecto); null: no hay.</summary>
    public static string? Server { get; } = Here.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "ClaupetServer")?.Value is { Length: > 0 } server ? server : null;

    /// <summary>Lo deja listo para correr y dice dónde.</summary>
    public static string Install()
    {
        using var program = Here.GetManifestResourceStream(Resource) ?? throw new FileNotFoundException(Resource);
        using var notices = Here.GetManifestResourceStream(Notices);
        return Install(program, notices, DataFolder.In("telefonos", "programa"));
    }

    /// <summary>
    /// El nombre lleva la huella: uno nuevo no choca con el de antes, que puede seguir cerrándose. El que ya está se vuelve
    /// a comprobar cada vez, y si no es el mismo se reemplaza.
    /// </summary>
    internal static string Install(Stream program, Stream? notices, string folder)
    {
        Directory.CreateDirectory(folder);
        var hash = SHA256.HashData(program);
        var file = Path.Combine(folder, "claupet-link-" + Convert.ToHexStringLower(hash)[..16] + (OperatingSystem.IsWindows() ? ".exe" : ""));
        if (!Same(file, hash))
        {
            Write(program, file, executable: true);
            if (notices is not null) Write(notices, Path.Combine(folder, "LICENCIAS.txt"), executable: false);
        }
        foreach (var old in Directory.EnumerateFiles(folder, "claupet-link-*"))
        {
            if (old == file) continue;
            try { File.Delete(old); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // todavía corre: la próxima vez
        }
        return file;
    }

    static bool Same(string file, byte[] hash)
    {
        if (!File.Exists(file)) return false;
        using var there = File.OpenRead(file);
        return SHA256.HashData(there).AsSpan().SequenceEqual(hash);
    }

    static void Write(Stream from, string file, bool executable)
    {
        from.Position = 0;
        var temp = file + ".tmp";
        using (var to = File.Create(temp)) from.CopyTo(to);
        if (executable && !OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.Move(temp, file, overwrite: true);
    }
}
