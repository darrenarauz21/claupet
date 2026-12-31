using System.Security.Cryptography;
using System.Text;

namespace Claupet;

/// <summary>Con qué se nombra una carpeta en el teléfono: siempre igual, y no dice dónde está.</summary>
static class PhoneId
{
    public static string Of(string folder) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(folder).ToLowerInvariant())))[..16];
}
