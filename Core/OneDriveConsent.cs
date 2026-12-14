using System.Security.Cryptography;
using System.Text;

namespace FraDrive.Core;

public sealed class OneDriveMismatchException : UnauthorizedAccessException { }

public static class OneDriveConsent
{
    public static string Scopes(bool write) => write ? "Files.ReadWrite offline_access" : "Files.Read offline_access";

    public static string Verify(string? expected, string? id, string? type)
    {
        if (type is not ("personal" or "business") || string.IsNullOrWhiteSpace(id)
            || id.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
            throw new InvalidDataException();
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)));
        if (expected != null && expected != fingerprint) throw new OneDriveMismatchException();
        return fingerprint;
    }
}
