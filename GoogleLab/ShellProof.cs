using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using FraDrive.Core;

static class ShellProof
{
    const string Root = @"W:\";
    const string Api = "https://www.googleapis.com/drive/v3/files";
    public static async Task<int> Run(HttpClient http, JsonElement grant, bool recovery = false)
    {
        if (!OperatingSystem.IsWindows() || Environment.GetLogicalDrives().Contains(Root)) return 7;
        string exe = Path.Combine(AppContext.BaseDirectory, "rclone.exe");
        EngineChecks.VerifyBinary(exe);
        string tag = Guid.NewGuid().ToString("N");
        string local = Directory.CreateTempSubdirectory("FraDriveProof-").FullName;
        byte[] data = RandomNumberGenerator.GetBytes(1048576);
        string name = tag + ".bin", final = tag + "-ok.bin";
        File.WriteAllBytes(Path.Combine(local, name), data);
        using var created = await http.PostAsJsonAsync(Api, new { name = "FraDrive-QA-" + tag, mimeType = "application/vnd.google-apps.folder" });
        created.EnsureSuccessStatusCode();
        using var folder = JsonDocument.Parse(await created.Content.ReadAsByteArrayAsync());
        string id = folder.RootElement.GetProperty("id").GetString()!;
        if (!Regex.IsMatch(id, @"^[a-zA-Z0-9_-]+$")) return 8;
        async Task<JsonElement[]> Children()
        {
            using var page = JsonDocument.Parse(await http.GetByteArrayAsync(Api + "?q=" + Uri.EscapeDataString($"'{id}' in parents") + "&fields=files(id,name),nextPageToken"));
            if (page.RootElement.TryGetProperty("nextPageToken", out _)) throw new IOException();
            return page.RootElement.GetProperty("files").EnumerateArray().Select(x => x.Clone()).ToArray();
        }
        async Task Verify(string file)
        {
            var bytes = await http.GetByteArrayAsync(Api + "/" + Uri.EscapeDataString(file) + "?alt=media");
            if (!SHA256.HashData(bytes).SequenceEqual(SHA256.HashData(data))) throw new InvalidDataException();
            Console.WriteLine("independent SHA256 OK");
        }
        var cfg = new ProcessStartInfo(exe) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true };
        foreach (var key in cfg.Environment.Keys.Where(k => k.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray())
            cfg.Environment.Remove(key);
        foreach (var arg in new[]{"mount","qa:","W:","--config","NUL","--network-mode","--volname",@"\\FraDrive\QA-"+tag,
            "--cache-dir",Path.Combine(local,"cache"),"--vfs-cache-mode","writes","--vfs-write-back","1s",
            "--rc","--rc-addr","127.0.0.1:0","--log-level","INFO"}) cfg.ArgumentList.Add(arg);
        cfg.Environment["RCLONE_CONFIG_QA_TYPE"] = "drive";
        cfg.Environment["RCLONE_CONFIG_QA_SCOPE"] = "drive.file";
        cfg.Environment["RCLONE_CONFIG_QA_ROOT_FOLDER_ID"] = id;
        cfg.Environment["RCLONE_CONFIG_QA_TOKEN"] = JsonSerializer.Serialize(new
        {
            access_token = grant.GetProperty("access_token").GetString(),
            token_type = "Bearer",
            expiry = DateTime.UtcNow.AddSeconds(grant.GetProperty("expires_in").GetInt32())
        });
        string pass = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        cfg.Environment["RCLONE_RC_USER"] = "qa";
        cfg.Environment["RCLONE_RC_PASS"] = pass;
        using var rc = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        rc.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("qa:" + pass)));
        var ready = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var motor = new Process { StartInfo = cfg };
        motor.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not string line) return;
            var match = Regex.Match(line, @"Serving remote control on (http://127\.0\.0\.1:\d+)");
            if (match.Success) ready.TrySetResult(new Uri(match.Groups[1].Value));
        };
        async Task<JsonElement> Call(string method)
        {
            using var r = await rc.PostAsync(method, null);
            r.EnsureSuccessStatusCode();
            using var body = JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync());
            return body.RootElement.Clone();
        }
        motor.Start(); motor.BeginErrorReadLine();
        rc.BaseAddress = await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
        if ((await Call("core/pid")).GetProperty("pid").GetInt32() != motor.Id) throw new IOException();
        for (int n = 0; n < 60 && !Directory.Exists(Root); n++) await Task.Delay(300);
        if (motor.HasExited || new DriveInfo(Root).DriveType != DriveType.Network || Directory.GetFileSystemEntries(Root).Length != 0)
            throw new IOException("Not empty");
        Console.WriteLine("isolated W ready");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        shell.NameSpace(Root).CopyHere(shell.NameSpace(local).ParseName(name), 4 | 16 | 512 | 1024);
        string? fileId = null;
        for (int n = 0; n < 50; n++)
        {
            await Task.Delay(1000);
            var items = await Children();
            if (items.Length == 0) continue;
            if (items.Length != 1 || items[0].GetProperty("name").GetString() != name) throw new IOException();
            fileId = items[0].GetProperty("id").GetString();
            break;
        }
        if (fileId == null) throw new TimeoutException();
        await Verify(fileId);
        File.Move(Root + name, Root + final);
        var renamed = (await Children()).Single();
        if (renamed.GetProperty("name").GetString() != final || renamed.GetProperty("id").GetString() != fileId) throw new IOException();
        await Verify(fileId);
        Console.WriteLine("rename same ID OK");
        var disk = (await Call("vfs/stats")).GetProperty("diskCache");
        foreach (string field in new[] { "uploadsQueued", "uploadsInProgress", "erroredFiles" })
            if (disk.GetProperty(field).GetInt32() != 0) throw new IOException();
        if (!File.ReadAllBytes(Root + final).SequenceEqual(data)) throw new IOException();
        try { using var r = await rc.PostAsync("core/quit", null); } catch (HttpRequestException) { }
        if (!motor.WaitForExit(8000) || motor.ExitCode != 0 || Directory.Exists(Root)) throw new IOException();
        Console.WriteLine("W released");
        await Verify(fileId);
        if (recovery)
        {
            var original = data;
            data = RandomNumberGenerator.GetBytes(4 * 1024 * 1024);
            async Task Cycle(int stage)
            {
                using var cut = stage == 0 ? new UploadCut() : null;
                if (cut != null) cfg.Environment["RCLONE_HTTP_PROXY"] = cut.Address;
                else cfg.Environment.Remove("RCLONE_HTTP_PROXY");
                if (stage == 2) cfg.ArgumentList.Add("--read-only");
                using var child = new Process { StartInfo = cfg };
                using var control = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(6) };
                control.DefaultRequestHeaders.Authorization = rc.DefaultRequestHeaders.Authorization;
                var endpoint = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
                child.ErrorDataReceived += (_, e) =>
                {
                    if (e.Data is not string line) return;
                    var m = Regex.Match(line, @"Serving remote control on (http://127\.0\.0\.1:\d+)");
                    if (m.Success) endpoint.TrySetResult(new Uri(m.Groups[1].Value));
                };
                async Task<JsonElement> Status(string path)
                {
                    using var response = await control.PostAsync(path, null);
                    response.EnsureSuccessStatusCode();
                    using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
                    return doc.RootElement.Clone();
                }
                if (Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
                child.Start(); child.BeginErrorReadLine();
                try
                {
                    control.BaseAddress = await endpoint.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    if ((await Status("core/pid")).GetProperty("pid").GetInt32() != child.Id) throw new IOException();
                    for (int i = 0; i < 60 && !Directory.Exists(Root); i++) await Task.Delay(250);
                    if (!Directory.Exists(Root) || child.HasExited) throw new IOException();
                    if (cut != null)
                    {
                        if (!File.ReadAllBytes(Root + final).SequenceEqual(original)) throw new IOException();
                        cut.Armed = true;
                        File.WriteAllBytes(Root + final, data);
                        await cut.Cut.Task.WaitAsync(TimeSpan.FromSeconds(35));
                        var busy = (await Status("vfs/stats")).GetProperty("diskCache");
                        int queued = busy.GetProperty("uploadsQueued").GetInt32();
                        int active = busy.GetProperty("uploadsInProgress").GetInt32();
                        var state = new FraDrive.Core.MountState(true, false, false, 0, queued, active, busy.GetProperty("erroredFiles").GetInt32());
                        if (new FraDrive.Core.DrainCheck(state, true).AllowsUnmountOrUpdate) throw new IOException();
                        if (!Directory.EnumerateFiles(Path.Combine(local, "cache", "vfs"), final, SearchOption.AllDirectories)
                            .Any(p => File.ReadAllBytes(p).SequenceEqual(data))) throw new InvalidDataException();
                        Console.WriteLine($"TLS cut at 256 KiB; cache OK; queued={queued} active={active}; update blocked");
                        child.Kill();
                        if (!child.WaitForExit(6000)) throw new TimeoutException();
                        var old = await http.GetByteArrayAsync(Api + "/" + Uri.EscapeDataString(fileId) + "?alt=media");
                        if (!old.SequenceEqual(original)) throw new InvalidDataException();
                        Console.WriteLine("old version intact");
                    }
                    else
                    {
                        for (int i = 0; i < 90; i++)
                        {
                            await Task.Delay(1000);
                            var diskNow = (await Status("vfs/stats")).GetProperty("diskCache");
                            if (diskNow.GetProperty("uploadsQueued").GetInt32() != 0 ||
                               diskNow.GetProperty("uploadsInProgress").GetInt32() != 0 ||
                               diskNow.GetProperty("erroredFiles").GetInt32() != 0) continue;
                            using var meta = JsonDocument.Parse(await http.GetByteArrayAsync(Api + "/" + Uri.EscapeDataString(fileId) + "?fields=size"));
                            if (meta.RootElement.GetProperty("size").GetString() == data.Length.ToString()) break;
                            if (i == 89) throw new TimeoutException();
                        }
                        await Verify(fileId);
                        var item = (await Children()).Single();
                        if (item.GetProperty("id").GetString() != fileId || item.GetProperty("name").GetString() != final ||
                           Directory.GetFiles(Root).Length != 1 || !File.ReadAllBytes(Root + final).SequenceEqual(data)) throw new InvalidDataException();
                        var check = (await Status("vfs/stats")).GetProperty("diskCache");
                        foreach (string field in new[] { "uploadsQueued", "uploadsInProgress", "erroredFiles" })
                            if (check.GetProperty(field).GetInt32() != 0) throw new IOException();
                        Console.WriteLine(stage == 1 ? "recovered 4 MiB; same ID; clean queue" : "readonly remount exact");
                        try { using var q = await control.PostAsync("core/quit", null); } catch (HttpRequestException) { }
                        if (!child.WaitForExit(8000) || child.ExitCode != 0) throw new IOException();
                    }
                }
                finally
                {
                    if (!child.HasExited) { child.Kill(); child.WaitForExit(6000); }
                }
                for (int i = 0; i < 40 && Directory.Exists(Root); i++) await Task.Delay(250);
                if (Directory.Exists(Root)) throw new IOException();
            }
            await Cycle(0);
            await Cycle(1);
            await Cycle(2);
        }
        using var removed = await http.DeleteAsync(Api + "/" + Uri.EscapeDataString(fileId));
        removed.EnsureSuccessStatusCode();
        if ((await Children()).Length != 0) throw new IOException();
        using var clean = await http.DeleteAsync(Api + "/" + id);
        clean.EnsureSuccessStatusCode();
        Directory.Delete(local, true);
        Console.WriteLine("cleanup OK");
        return 0;
    }
}
