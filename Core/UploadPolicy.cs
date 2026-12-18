using System.Text.Json;

namespace FraDrive.Core;

public enum UploadRoute { Stream, Queue, ReadCache, Recover, Unknown }

public static class UploadPolicy
{
    // Unknown-length VFS writes cannot prove completion. Keep Explorer on recoverable cache.
    public static readonly bool StreamingQualified = false;

    // Personal multipart sessions may expose a zero-byte final name on interruption.
    // rclone switches to multipart at the cutoff. Business keeps its versioning defaults.
    public static void ConfigureWrite(string provider, Dictionary<string,string> parameters)
    {
        if (provider == "onedrive" && parameters.GetValueOrDefault("drive_type") == "personal")
            parameters.TryAdd("upload_cutoff", "65Mi");
    }

    public static bool? PutStream(JsonElement info)
    {
        if (info.ValueKind != JsonValueKind.Object ||
            !info.TryGetProperty("Features", out var features) ||
            features.ValueKind != JsonValueKind.Object ||
            !features.TryGetProperty("PutStream", out var flag)) return null;
        return flag.ValueKind switch
        {
            JsonValueKind.True => true, JsonValueKind.False => false, _ => null
        };
    }

    public static UploadRoute Select(bool enabled, bool full, bool existing, bool? supported)
    {
        if (full) return UploadRoute.ReadCache;
        if (existing) return UploadRoute.Recover;
        if (!enabled || !StreamingQualified) return UploadRoute.Queue;
        return supported switch
        {
            true => UploadRoute.Stream, false => UploadRoute.Queue, null => UploadRoute.Unknown
        };
    }

    // Never skip a queue on a cache-mode change, even for a metadata-only remnant.
    public static bool HasFiles(string root)
    {
        foreach (var name in new[] { "vfs", "vfsMeta" })
        {
            var path = Path.Combine(root, name);
            try
            {
                if (Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Any()) return true;
            }
            catch (DirectoryNotFoundException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
        }
        return false;
    }

    public static bool Completed(long bytes,long expected,long actual) =>
        expected>=0 && bytes==expected && actual==expected;

    public static int Mode(UploadRoute route) => route switch
    {
        UploadRoute.Stream => 0, UploadRoute.ReadCache => 3, _ => 2
    };
}
