using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using FraDrive.Core;

static class ReadMount
{
    static string Root = @"G:\";
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Proofs = new();
    static bool SaltRequired;
    static readonly string Salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    public static async Task<int> Run(HttpClient api, JsonElement grant, string clientId, string secret, string refresh, bool preflight = false)
    {
        SaltRequired = true;
        if (preflight) Root = @"T:\";
        if (!OperatingSystem.IsWindows() || Environment.GetLogicalDrives().Contains(Root)) return 7;
        var exe = Path.Combine(AppContext.BaseDirectory, "fdnames.exe");
        using (var stream = File.OpenRead(exe))
            if (Convert.ToHexString(SHA256.HashData(stream)) != "093EBA7E76C7309332B1A7ADBB40D9A5569FADC59BB00F21ECFE606A6D394A40") throw new InvalidDataException("motor");
        var end = DateTime.UtcNow.AddHours(4);
        if (end < DateTime.UtcNow.AddMinutes(1)) return 8;
        var cfg = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var key in cfg.Environment.Keys.Where(k => k.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray())
            cfg.Environment.Remove(key);
        foreach (var arg in new[]{"mount","lab:",Root[..2],"--config","NUL","--read-only","--vfs-cache-mode","off",
            "--network-mode","--volname",preflight?@"\\FraDrive\Preflight":@"\\FraDrive\Google Drive","--rc","--rc-addr","127.0.0.1:0","--log-level","INFO"})
            cfg.ArgumentList.Add(arg);
        cfg.Environment["FRA_DRIVE_NAMES"] = "1";
        cfg.Environment["FRA_PROBE"] = Salt;
        cfg.Environment["RCLONE_CONFIG_LAB_TYPE"] = "drive";
        cfg.Environment["RCLONE_CONFIG_LAB_SCOPE"] = "drive.readonly";
        cfg.Environment["RCLONE_CONFIG_LAB_CLIENT_ID"] = clientId;
        cfg.Environment["RCLONE_CONFIG_LAB_CLIENT_SECRET"] = secret;
        cfg.Environment["RCLONE_CONFIG_LAB_TOKEN"] = JsonSerializer.Serialize(new
        {
            access_token = preflight ? "expired-test" : grant.GetProperty("access_token").GetString(),
            token_type = "Bearer",
            refresh_token = refresh,
            expiry = preflight ? DateTime.UtcNow.AddMinutes(-1) : DateTime.UtcNow.AddSeconds(grant.GetProperty("expires_in").GetInt32())
        });
        var pass = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        cfg.Environment["RCLONE_RC_USER"] = "lab";
        cfg.Environment["RCLONE_RC_PASS"] = pass;
        var ready = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var motor = new Process { StartInfo = cfg };
        motor.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not string line) return;
            if (line.StartsWith("FD-MAP ", StringComparison.Ordinal)) { Proofs.TryAdd(line[7..], true); return; }
            var m = Regex.Match(line, @"Serving remote control on (http://127\.0\.0\.1:\d+)");
            if (m.Success) ready.TrySetResult(new Uri(m.Groups[1].Value));
            if (line.Contains("CRITICAL")) Console.WriteLine("Motor critical");
        };
        using var rc = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        rc.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("lab:" + pass)));
        motor.Start();
        motor.BeginErrorReadLine();
        try
        {
            rc.BaseAddress = await ready.Task.WaitAsync(TimeSpan.FromSeconds(12));
            using var pid = await rc.PostAsync("core/pid", null);
            using var check = JsonDocument.Parse(await pid.Content.ReadAsByteArrayAsync());
            if (check.RootElement.GetProperty("pid").GetInt32() != motor.Id) return 9;
            for (int i = 0; i < 80 && !Directory.Exists(Root); i++) await Task.Delay(250);
            if (!Directory.Exists(Root) || motor.HasExited || new DriveInfo(Root).DriveType != DriveType.Network) return 10;
            Console.WriteLine($"readonly {Root[0]} mounted pid={motor.Id} endUTC={end:O}");
            using var icon = preflight ? null : new DriveIcon();
            if (!preflight) Process.Start("explorer.exe", Root);
            try { await Inventory(api); await Compare(api); if (preflight) { Console.WriteLine("preflight OK"); return 0; } }
            catch (Exception e) { Console.WriteLine("Compare: " + e.GetType().Name); if (preflight) return 11; }
            while (DateTime.UtcNow < end && !motor.HasExited && !File.Exists(Path.Combine(AppContext.BaseDirectory, "stop.flag")))
                await Task.Delay(1000);
            return 0;
        }
        finally
        {
            if (!motor.HasExited && rc.BaseAddress != null)
                try { using var quit = await rc.PostAsync("core/quit", null); } catch (HttpRequestException) { }
            if (!motor.WaitForExit(5000)) { motor.Kill(); motor.WaitForExit(3000); }
            if (motor.HasExited) DriveIcon.NotifyRemoved(Root);
        }
    }

    public static async Task<int> Inventory(HttpClient api)
    {
        if (new DriveInfo(Root).DriveType != DriveType.Network) return 10;
        var entries = new List<(string Name, string Type, string Id)>();
        string? token = null;
        do
        {
            var query = Uri.EscapeDataString("'root' in parents and trashed=false");
            var url = "https://www.googleapis.com/drive/v3/files?spaces=drive&pageSize=1000&q=" + query +
                "&fields=nextPageToken,files(id,name,mimeType)";
            if (token != null) url += "&pageToken=" + Uri.EscapeDataString(token);
            using var page = JsonDocument.Parse(await api.GetByteArrayAsync(url));
            foreach (var f in page.RootElement.GetProperty("files").EnumerateArray())
                entries.Add((f.GetProperty("name").GetString()!, f.GetProperty("mimeType").GetString()!, f.GetProperty("id").GetString()!));
            token = page.RootElement.TryGetProperty("nextPageToken", out var next) ? next.GetString() : null;
        } while (token != null);
        var mounted = Directory.GetFileSystemEntries(Root).Select(Path.GetFileName).ToList();
        Console.WriteLine($"api={entries.Count} mounted={mounted.Count} duplicateNames={entries.Count - entries.Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()}");
        var projected = entries.GroupBy(e => e.Name + (e.Type switch
        {
            "application/vnd.google-apps.document" => ".docx",
            "application/vnd.google-apps.spreadsheet" => ".xlsx",
            "application/vnd.google-apps.presentation" => ".pptx",
            _ => ""
        }), StringComparer.OrdinalIgnoreCase).ToList();
        Console.WriteLine($"distinctIds={entries.Select(e => e.Id).Distinct().Count()} projected={projected.Count} matched={projected.Count(g => mounted.Contains(g.Key, StringComparer.OrdinalIgnoreCase))}");
        foreach (var group in projected.Where(g => g.Count() > 1))
            Console.WriteLine($"collision ids={group.Select(e => e.Id).Distinct().Count()} native={group.Count(e => e.Type.StartsWith("application/vnd.google-apps."))}");
        if (Proofs.IsEmpty) { Console.WriteLine("No ID proofs"); if (SaltRequired) throw new InvalidDataException(); return 0; }
        var reserved = projected.Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int mapped = 0, aliases = 0, opened = 0;
        foreach (var group in projected)
        {
            int seq = 2;
            bool first = true;
            foreach (var row in group.OrderBy(x => x.Id, StringComparer.Ordinal))
            {
                string visible = group.Key;
                if (!first)
                {
                    string ext = Path.GetExtension(visible);
                    string stem = Path.GetFileNameWithoutExtension(visible);
                    do visible = $"{stem} ({seq++}){ext}"; while (!reserved.Add(visible));
                    aliases++;
                }
                first = false;
                if (!mounted.Contains(visible, StringComparer.Ordinal)) continue;
                string proof = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Salt + "\0" + row.Id + "\0" + visible))).ToLowerInvariant();
                if (!Proofs.ContainsKey(proof)) continue;
                mapped++;
                if (group.Count() > 1 && row.Type != "application/vnd.google-apps.folder" && Path.GetFileName(visible) == visible)
                {
                    try
                    {
                        using var file = File.OpenRead(Path.Combine(Root, visible));
                        if (file.ReadByte() >= 0) opened++;
                    }
                    catch (IOException) { Console.WriteLine("sample unavailable"); }
                }
            }
        }
        Console.WriteLine($"ID proofs={mapped}/{entries.Count} aliases={aliases} collision files read={opened}");
        if (mapped != entries.Count || mounted.Count != entries.Count) throw new InvalidDataException("inventory mismatch");
        return 0;
    }

    static async Task Compare(HttpClient api)
    {
        const string url = "https://www.googleapis.com/drive/v3/files";
        var folders = new Queue<(string Id, string Path)>();
        folders.Enqueue(("root", Root));
        for (int i = 0; i < 12 && folders.TryDequeue(out var dir); i++)
        {
            var query = Uri.EscapeDataString($"'{dir.Id}' in parents and trashed=false");
            using var page = JsonDocument.Parse(await api.GetByteArrayAsync(url + "?q=" + query +
                "&pageSize=100&fields=files(id,name,mimeType,size,capabilities(canDownload))"));
            foreach (var f in page.RootElement.GetProperty("files").EnumerateArray())
            {
                var name = f.GetProperty("name").GetString()!;
                if (name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                var path = Path.Combine(dir.Path, name);
                var id = f.GetProperty("id").GetString()!;
                var type = f.GetProperty("mimeType").GetString()!;
                if (type == "application/vnd.google-apps.folder") folders.Enqueue((id, path));
                if (type.StartsWith("application/vnd.google-apps.") || !f.TryGetProperty("size", out var size)
                    || !long.TryParse(size.GetString(), out long n) || n is <= 0 or > 8388608
                    || !f.GetProperty("capabilities").GetProperty("canDownload").GetBoolean()
                    || !File.Exists(path) || new FileInfo(path).Length != n) continue;
                var direct = await api.GetByteArrayAsync(url + "/" + Uri.EscapeDataString(id) + "?alt=media");
                var data = await File.ReadAllBytesAsync(path);
                if (!SHA256.HashData(direct).SequenceEqual(SHA256.HashData(data))) throw new InvalidDataException();
                Console.WriteLine($"API vs {Root[0]} SHA256 OK bytes={n}");
                return;
            }
        }
        Console.WriteLine("No sample");
    }
}
