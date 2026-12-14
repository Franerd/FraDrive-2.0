using System.Text.RegularExpressions;

namespace FraDrive.Core;

public sealed class MissingBucketException : Exception { }

public sealed record StorageProvider(string Name, string Type, char Letter, string Caption)
{
    public static readonly StorageProvider[] Additional =
    [
        new("OneDrive", "onedrive", 'O', "Microsoft • navegador"),
        new("TeraBox", "terabox", 'T', "QR Code • experimental"),
        new("WebDAV", "webdav", 'R', "Servidor HTTPS"),
        new("S3", "s3", 'S', "Bucket • compatível com S3")
    ];
    public bool Network => Type == "webdav";
    public bool EndpointRequired => Type is "webdav" or "s3";
    public static string Https(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.Host.Length == 0)
            throw new ArgumentException("Informe um endereço HTTPS sem credenciais, parâmetros ou fragmentos.");
        return uri.AbsoluteUri;
    }

    public static Exception ProbeFailure(string provider, int exitCode, string error)
    {
        if (Regex.IsMatch(error,@"\b(401|403|AccessDenied|InvalidAccessKeyId|SignatureDoesNotMatch)\b"))
            return new UnauthorizedAccessException();
        if (provider=="s3" && (exitCode==3 || error.Contains("NoSuchBucket",StringComparison.Ordinal)))
            return new MissingBucketException();
        return new System.Net.Http.HttpRequestException();
    }

    public string[] Mount(char letter, string bucket)
    {
        if (letter is < 'D' or > 'Z') throw new ArgumentException();
        if (Type == "s3" && (!Regex.IsMatch(bucket, @"\A[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]\z") || bucket.Contains("..")))
            throw new ArgumentException("Informe apenas o nome do bucket.");
        return ["mount", Type == "s3" ? "lab:" + bucket : "lab:", letter + ":", "--config", "NUL",
            "--read-only", "--network-mode", "--volname", @"\\FraDrive\" + Name + " " + letter,
            "--vfs-cache-mode", "off", "--buffer-size", "1M", "--vfs-read-chunk-size", "1M",
            "--rc", "--rc-addr", "127.0.0.1:0", "--log-level", "INFO", "--retries", "1",
            "--low-level-retries", "2", "--timeout", "25s"];
    }
}