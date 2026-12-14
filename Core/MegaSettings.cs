using System.Net.Mail;

namespace FraDrive.Core;

public static class MegaSettings
{
    public static void Validate(string email, string password, string otp, char letter, IEnumerable<string> drives)
    {
        if (!MailAddress.TryCreate(email, out var mail) || mail.Address != email ||
            password.Length == 0 || password.IndexOfAny(['\r','\n','\0']) >= 0 ||
            (otp.Length > 0 && (otp.Length != 6 || !otp.All(char.IsAsciiDigit))))
            throw new ArgumentException();
        if (letter is < 'D' or > 'Z' || drives.Any(x => x.StartsWith(letter + ":", StringComparison.OrdinalIgnoreCase)))
            throw new IOException();
    }

    public static bool MatchesProfile(string? saved, string email) =>
        string.IsNullOrWhiteSpace(saved) || saved.Trim().ToLowerInvariant() == email.Trim().ToLowerInvariant();

    public static string CacheFor(string email)
    {
        var key = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant()));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FraDrive2", "Cache", "MEGA", Convert.ToHexString(key));
    }

    public static string[] Arguments(char letter, string? cache = null)
    {
        string[] mode = cache == null ? ["--read-only", "--vfs-cache-mode", "off"] :
            ["--vfs-cache-mode", "writes", "--cache-dir", cache, "--vfs-write-back", "1s"];
        return ["mount", "lab:", letter + ":", "--config", "NUL", "--network-mode",
            "--volname", @"\\FraDrive\MEGA " + letter, .. mode, "--rc",
            "--rc-addr", "127.0.0.1:0", "--log-level", "INFO", "--retries", "1", "--low-level-retries", "1"];
    }
}
