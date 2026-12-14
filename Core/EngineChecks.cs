using System.Security.Cryptography;

namespace FraDrive.Core;

public static class EngineChecks
{
    public const string Version = "v1.76.1";
    public const string WindowsX64Hash =
        "A85E45EA173C71FBA29698C784A2AF6173A3BAAFC522E67B409C3DE6C4AD80C7";

    public static void VerifyBinary(string path)
    {
        using var file = File.OpenRead(path);
        if (Convert.ToHexString(SHA256.HashData(file)) != WindowsX64Hash)
            throw new InvalidDataException("Unexpected rclone binary");
    }

    public static void Check(char letter, bool driverRegistered, bool libraryPresent,
        IEnumerable<string> drives)
    {
        if (!char.IsAsciiLetterUpper(letter))
            throw new ArgumentException("Invalid drive letter");
        if (!driverRegistered || !libraryPresent)
            throw new InvalidOperationException("WinFsp unavailable");
        if (drives.Any(d => d.StartsWith($"{letter}:", StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Drive letter already occupied");
    }
}
