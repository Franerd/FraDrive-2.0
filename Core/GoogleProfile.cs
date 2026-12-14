using System.Text.Json;
using System.Text.RegularExpressions;

namespace FraDrive.Core;

public static class GoogleProfile
{
    public static string DesktopId(byte[] json)
    {
        if (json.Length is 0 or > 65536) throw new InvalidDataException();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("installed", out var app) || app.ValueKind != JsonValueKind.Object ||
            !app.TryGetProperty("client_id", out var id) || id.ValueKind != JsonValueKind.String ||
            !app.TryGetProperty("client_secret", out var secret) || secret.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(secret.GetString()) ||
            !Regex.IsMatch(id.GetString()!, @"\A[a-zA-Z0-9_-]+\.apps\.googleusercontent\.com\z"))
            throw new InvalidDataException();
        return id.GetString()!;
    }

    public static bool Distinct(byte[] original, byte[] candidate) =>
        !string.Equals(DesktopId(original), DesktopId(candidate), StringComparison.OrdinalIgnoreCase);
}
