using System.Security.Cryptography;
using System.Text;

namespace FraDrive.Core;

public static class DriveConsent
{
    public const string Scope = "https://www.googleapis.com/auth/drive";
    public const string ReadScope = Scope + ".readonly";
    public static string RequireIdentity(string? expected, string? actual)
    {
        if (string.IsNullOrWhiteSpace(actual) || (expected != null && expected != actual))
            throw new UnauthorizedAccessException();
        return actual;
    }

    public static bool Full(string granted) =>
        granted.Split(' ',StringSplitOptions.RemoveEmptyEntries).Contains(Scope,StringComparer.Ordinal);
    public static string Challenge(string verifier) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            .TrimEnd('=').Replace('+','-').Replace('/','_');
    public static bool Matches(string state, string? returned, string? code) =>
        state.Length >= 32 && state == returned && !string.IsNullOrWhiteSpace(code);
}
