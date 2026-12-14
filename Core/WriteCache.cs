using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace FraDrive.Core;

public static class WriteCache
{
    public static string DirectoryFor(string type, params string[] keys)
    {
        if (type == "terabox")
        {
            if (keys.Length != 1 || !ulong.TryParse(keys[0],out var id) || id == 0 || id.ToString() != keys[0])
                throw new ArgumentException();
        }
        else if (type is not ("drive" or "onedrive" or "s3" or "webdav") ||
            keys.Length == 0 || keys.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException();
        var digest = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(keys));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FraDrive2", "Cache", type, Convert.ToHexString(digest));
    }
}