using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using FraDrive.Core;

static class OneDriveProof
{
    const string Root = @"W:\";
    const string Graph = "https://graph.microsoft.com/v1.0/me/drive";
    static readonly string Exe = Path.Combine(AppContext.BaseDirectory, "rclone.exe");
    static ProcessStartInfo Config(params string[] args)
    {
        var cfg = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var k in cfg.Environment.Keys.Where(k => k.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray()) cfg.Environment.Remove(k);
        foreach (var arg in args) cfg.ArgumentList.Add(arg);
        cfg.ArgumentList.Add("--config"); cfg.ArgumentList.Add("NUL");
        cfg.Environment["RCLONE_ONEDRIVE_ACCESS_SCOPES"] = "Files.ReadWrite offline_access";
        return cfg;
    }
    static async Task<string> Login()
    {
        var cfg = Config("authorize", "onedrive", "--auth-no-open-browser");
        cfg.RedirectStandardOutput = true;
        using var p = Process.Start(cfg)!;
        var result = p.StandardOutput.ReadToEndAsync();
        var opened = 0;
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not string line) return;
            var match = Regex.Match(line, @"http://127\.0\.0\.1:53682/auth\?state=[A-Za-z0-9_.~%+=-]+");
            if (match.Success && Interlocked.Exchange(ref opened, 1) == 0)
            {
                try
                {
                    var browser = new ProcessStartInfo("chrome.exe") { UseShellExecute = true };
                    browser.ArgumentList.Add("--new-window");
                    browser.ArgumentList.Add(match.Value);
                    Process.Start(browser);
                    Console.WriteLine("Chrome authorization opened");
                }
                catch (Exception) { Console.WriteLine("Chrome launch failed"); }
            }
        };
        p.BeginErrorReadLine();
        try { await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(5)); }
        finally { if (!p.HasExited) p.Kill(); }
        if (p.ExitCode != 0) throw new UnauthorizedAccessException();
        var match = Regex.Match(await result, @"(?m)^\s*(\{[^\r\n]+\})\s*$");
        if (!match.Success) throw new InvalidDataException();
        return match.Groups[1].Value;
    }
    static async Task Until(Func<Task<bool>> test, int attempts = 100)
    {
        for (int i = 0; i < attempts; i++) { if (await test()) return; await Task.Delay(600); }
        throw new TimeoutException();
    }
    public static async Task<int> Run()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetLogicalDrives().Contains(Root)) return 7;
        EngineChecks.VerifyBinary(Exe);
        var raw = await Login();
        using var token = JsonDocument.Parse(raw);
        using var api = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30) };
        api.DefaultRequestHeaders.Authorization = new("Bearer", token.RootElement.GetProperty("access_token").GetString());
        async Task<JsonElement> Json(HttpResponseMessage response)
        {
            using (response)
            {
                response.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
                return doc.RootElement.Clone();
            }
        }
        Console.WriteLine("Microsoft authorization OK");
        var account = await Json(await api.GetAsync(Graph + "?$select=id,driveType"));
        var driveId = account.GetProperty("id").GetString()!;
        var type = account.GetProperty("driveType").GetString()!;
        if (type is not ("personal" or "business")) return 8;
        string tag = Guid.NewGuid().ToString("N");
        string draft = "draft-" + tag + ".bin", final = "final-" + tag + ".bin";
        foreach (var name in new[] { draft, final })
        {
            using var check = await api.GetAsync(Graph + "/root:/" + name);
            if (check.StatusCode != System.Net.HttpStatusCode.NotFound) throw new IOException();
        }
        var folder = await Json(await api.PostAsJsonAsync(Graph + "/root/children", new Dictionary<string, object>
        {
            ["name"] = "FraDrive-QA-" + tag,
            ["folder"] = new { },
            ["@microsoft.graph.conflictBehavior"] = "fail"
        }));
        string id = folder.GetProperty("id").GetString()!;
        string url = Graph + "/items/" + Uri.EscapeDataString(id);
        byte[] seed = RandomNumberGenerator.GetBytes(32768), first = RandomNumberGenerator.GetBytes(65536),
            next = RandomNumberGenerator.GetBytes(4 * 1024 * 1024);
        Console.WriteLine("folder created");
        JsonElement seeded;
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                using var put = await api.PutAsync(url + ":/seed.bin:/content", new ByteArrayContent(seed));
                if (put.StatusCode == System.Net.HttpStatusCode.NotFound && attempt < 5) { await Task.Delay(1500); continue; }
                seeded = await Json(put);
                break;
            }
        }
        catch
        {
            var current = await Json(await api.GetAsync(url));
            if (current.GetProperty("folder").GetProperty("childCount").GetInt32() == 0)
            {
                using var req = new HttpRequestMessage(HttpMethod.Delete, url);
                req.Headers.TryAddWithoutValidation("If-Match", current.GetProperty("eTag").GetString()!);
                using var removed = await api.SendAsync(req);
                removed.EnsureSuccessStatusCode();
            }
            throw;
        }
        if (id.Contains('#') || driveId.Contains('#')) throw new IOException();
        var seedId = seeded.GetProperty("id").GetString()!;
        Console.WriteLine("isolated folder seeded");
        string local = Directory.CreateTempSubdirectory("FraOneProof-").FullName;
        File.WriteAllBytes(Path.Combine(local, draft), first);
        async Task<JsonElement[]> Children()
        {
            var page = await Json(await api.GetAsync(url + "/children?$select=id,name,size"));
            if (page.TryGetProperty("@odata.nextLink", out _)) throw new IOException();
            return page.GetProperty("value").EnumerateArray().Select(x => x.Clone()).ToArray();
        }
        string Item(string key) => Graph + "/items/" + Uri.EscapeDataString(key);
        async Task Verify(string key, byte[] expected)
        {
            using var r = await api.GetAsync(Item(key) + "/content");
            byte[] bytes;
            if (r.StatusCode == System.Net.HttpStatusCode.Found && r.Headers.Location is { Scheme: "https" } target)
            {
                using var anonymous = new HttpClient();
                bytes = await anonymous.GetByteArrayAsync(target);
            }
            else { r.EnsureSuccessStatusCode(); bytes = await r.Content.ReadAsByteArrayAsync(); }
            if (!SHA256.HashData(expected).SequenceEqual(SHA256.HashData(bytes))) throw new InvalidDataException();
            Console.WriteLine($"Graph SHA256 OK {expected.Length}");
        }
        string? key = null;
        try
        {
            await Verify(seedId, seed);
            using var redirect = await api.GetAsync(Item(seedId) + "/content");
            var downloadHost = redirect.Headers.Location is { Scheme: "https" } target ? target.Host : null;
            var expired = System.Text.Json.Nodes.JsonNode.Parse(raw)!.AsObject();
            if (string.IsNullOrWhiteSpace(expired["refresh_token"]?.ToString())) throw new UnauthorizedAccessException();
            expired["expiry"] = "2001-01-01T00:00:00Z";
            expired["access_token"] = "expired-test";
            for (int stage = 0; stage < 3; stage++)
            {
                if (Environment.GetLogicalDrives().Contains(Root)) return 9;
                using var cut = stage == 0 ? new UploadCut(true, downloadHost) : null;
                var cfg = Config("mount", "qa:", "W:", "--network-mode", "--volname", @"\\FraDrive\QA-" + tag,
                    "--cache-dir", Path.Combine(local, "cache"), "--vfs-cache-mode", "writes", "--vfs-write-back", "1s",
                    "--rc", "--rc-addr", "127.0.0.1:0", "--log-level", "INFO");
                if (stage == 2) cfg.ArgumentList.Add("--read-only");
                if (cut != null) cfg.Environment["RCLONE_HTTP_PROXY"] = cut.Address;
                cfg.Environment["RCLONE_CONFIG_QA_TYPE"] = "onedrive";
                cfg.Environment["RCLONE_CONFIG_QA_DRIVE_ID"] = driveId;
                cfg.Environment["RCLONE_CONFIG_QA_DRIVE_TYPE"] = type;
                cfg.Environment["RCLONE_CONFIG_QA_ROOT_FOLDER_ID"] = driveId + "#" + id;
                // Changing the injected token changes the VFS cache suffix. Renew on the final read-only mount.
                cfg.Environment["RCLONE_CONFIG_QA_TOKEN"] = stage == 2 ? expired.ToJsonString() : raw;
                string pass = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                cfg.Environment["RCLONE_RC_USER"] = "qa";
                cfg.Environment["RCLONE_RC_PASS"] = pass;
                using var rc = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
                rc.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("qa:" + pass)));
                var ready = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var child = new Process { StartInfo = cfg };
                child.ErrorDataReceived += (_, e) =>
                {
                    if (e.Data is not string line) return;
                    var m = Regex.Match(line, @"Serving remote control on (http://127\.0\.0\.1:\d+)");
                    if (m.Success) ready.TrySetResult(new Uri(m.Groups[1].Value));
                    if (line.Contains("ERROR") || line.Contains("Failed to") || line.Contains("failed to"))
                    {
                        var code = Regex.Match(line, @"(?i)\b(40[01349]|429|5\d\d|EOF|timeout|accessDenied|itemNotFound|connection reset|invalidRequest|certificate|proxyconnect|range)\b");
                        if (code.Success) Console.WriteLine("engine diagnostic " + code.Value);
                    }
                    if (line.Contains("CRITICAL")) Console.WriteLine("motor failed");
                };
                async Task<JsonElement> Call(string method) => await Json(await rc.PostAsync(method, null));
                child.Start(); child.BeginErrorReadLine();
                try
                {
                    rc.BaseAddress = await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    if ((await Call("core/pid")).GetProperty("pid").GetInt32() != child.Id) throw new IOException();
                    await Until(() => Task.FromResult(File.Exists(Root + "seed.bin")), 40);
                    await Until(() => Task.FromResult(ReadSeed()), 12);
                    bool ReadSeed()
                    {
                        try { return !child.HasExited && File.ReadAllBytes(Root + "seed.bin").SequenceEqual(seed); }
                        catch (IOException ex) { Console.WriteLine("read " + ex.HResult); return false; }
                    }
                    Console.WriteLine($"stage {stage} seed confirmed");
                    if (cut != null)
                    {
                        if (Directory.GetFileSystemEntries(Root).Length != 1) throw new IOException();
                        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                        shell.NameSpace(local).CopyHere(shell.NameSpace(Root).ParseName("seed.bin"), 1556);
                        await Until(() => Task.FromResult(File.Exists(Path.Combine(local, "seed.bin")) && File.ReadAllBytes(Path.Combine(local, "seed.bin")).SequenceEqual(seed)));
                        shell.NameSpace(Root).CopyHere(shell.NameSpace(local).ParseName(draft), 1556);
                        await Until(async () =>
                        {
                            var items = await Children();
                            key = items.FirstOrDefault(x => x.GetProperty("name").GetString() == draft && x.GetProperty("size").GetInt64() == first.Length)
                                is { ValueKind: JsonValueKind.Object } item ? item.GetProperty("id").GetString() : null;
                            return key != null;
                        });
                        await Verify(key!, first);
                        File.Move(Root + draft, Root + final);
                        await Until(async () => (await Children()).Any(x => x.GetProperty("name").GetString() == final && x.GetProperty("id").GetString() == key));
                        await Verify(key!, first);
                        cut.Armed = true;
                        File.WriteAllBytes(Root + final, next);
                        await cut.Cut.Task.WaitAsync(TimeSpan.FromSeconds(40));
                        var busy = (await Call("vfs/stats")).GetProperty("diskCache");
                        if (!Directory.EnumerateFiles(Path.Combine(local, "cache", "vfs"), final, SearchOption.AllDirectories)
                            .Any(p => File.ReadAllBytes(p).SequenceEqual(next))) throw new IOException();
                        var state = new MountState(true, false, false, 0, busy.GetProperty("uploadsQueued").GetInt32(),
                            busy.GetProperty("uploadsInProgress").GetInt32(), busy.GetProperty("erroredFiles").GetInt32());
                        if (new DrainCheck(state, true).AllowsUnmountOrUpdate) throw new IOException();
                        Console.WriteLine($"TLS cut; cache OK; active={state.Active}; queued={state.Pending}");
                        child.Kill(); child.WaitForExit(6000);
                        await Verify(key!, first);
                    }
                    else
                    {
                        await Until(async () =>
                        {
                            var d = (await Call("vfs/stats")).GetProperty("diskCache");
                            return d.GetProperty("uploadsQueued").GetInt32() == 0 && d.GetProperty("uploadsInProgress").GetInt32() == 0 &&
                                d.GetProperty("erroredFiles").GetInt32() == 0 && (await Children()).Any(x => x.GetProperty("id").GetString() == key && x.GetProperty("size").GetInt64() == next.Length);
                        });
                        await Verify(key!, next);
                        Console.WriteLine($"stage {stage} remote complete");
                        await Call("vfs/forget");
                        await Until(async () =>
                        {
                            var items = await Children();
                            if (items.Length != 2 || !items.Any(x => x.GetProperty("id").GetString() == key && x.GetProperty("name").GetString() == final)) return false;
                            try
                            {
                                if (Directory.GetFileSystemEntries(Root).Length != 2) return false;
                                return File.ReadAllBytes(Root + final).SequenceEqual(next);
                            }
                            catch (IOException) { return false; }
                        }, 30);
                        Console.WriteLine($"stage {stage} listing and mounted bytes confirmed");

                        try { using var q = await rc.PostAsync("core/quit", null); } catch (HttpRequestException) { }
                        if (!child.WaitForExit(15000) || child.ExitCode != 0) throw new IOException();
                        Console.WriteLine("clean exit");
                    }
                }
                finally { if (!child.HasExited) { child.Kill(); child.WaitForExit(6000); } }
                await Until(() => Task.FromResult(!Directory.Exists(Root)));
            }
            await Verify(seedId, seed);
            await Verify(key!, next);
        }
        finally
        {
            if (!Environment.GetLogicalDrives().Contains(Root))
            {
                var owned = new[] { seedId, key };
                var remaining = await Children();
                if (remaining.All(x => owned.Contains(x.GetProperty("id").GetString())))
                {
                    foreach (var entry in remaining)
                    {
                        using var r = await api.DeleteAsync(Item(entry.GetProperty("id").GetString()!));
                        r.EnsureSuccessStatusCode();
                    }
                    if ((await Children()).Length != 0) throw new IOException();
                    using var done = await api.DeleteAsync(url);
                    done.EnsureSuccessStatusCode();
                    Console.WriteLine("Test items removed");
                }
                else throw new IOException();
            }
            else throw new IOException();
        }
        Directory.Delete(local, true);
        Console.WriteLine("OneDrive PASS, W released, test items removed");
        return 0;
    }
}
