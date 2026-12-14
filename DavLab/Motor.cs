using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

sealed partial class Fixture
{
    string? stablePass;
    Link? link;
    const string Drive = @"R:\";
    HttpClient? rc;
    async Task<JsonElement> Call(string method)
    {
        if (motor == null || motor.HasExited) throw new IOException("Motor offline");
        using var response = await rc!.PostAsync(method, null);
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
    }

    LabGate? gate;
    Fsp.FileSystemHost? host;
    string Backing => Path.Combine(root, "inner");
    HttpClient? local;
    void Detach()
    {
        host?.Unmount();
        host?.Dispose();
        host = null;
        gate = null;
        local?.Dispose(); local = null;
    }
    async Task Mount(bool readOnly)
    {
        if (Environment.GetLogicalDrives().Contains(Drive, StringComparer.OrdinalIgnoreCase))
            throw new IOException("Occupied");
        if (stablePass is null)
        {
            var ob = Info("obscure", "-", "--config", "NUL");
            ob.RedirectStandardInput = ob.RedirectStandardOutput = true;
            using var proc = Process.Start(ob)!;
            proc.StandardInput.Write(password);
            proc.StandardInput.Close();
            var pass = proc.StandardOutput.ReadToEnd().Trim();
            if (!proc.WaitForExit(3000) || proc.ExitCode != 0) throw new IOException("obscure");
            stablePass = pass;
        }
        string address = "";
        string[] command;
        if (readOnly) command = ["mount", "dav:", "R:", "--read-only"];
        else
        {
            using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            address = listener.LocalEndpoint.ToString()!;
            command = ["serve", "webdav", "dav:", "--addr", address, "--cert", Cert, "--key", Key];
        }
        var i = Info([..command,"--config","NUL","--ca-cert",Cert,
            "--cache-dir",Path.Combine(root,"cache"),"--vfs-cache-mode","writes",
            "--vfs-write-back","2s","--rc","--rc-addr","127.0.0.1:0",
            "--log-level","INFO","--low-level-retries","1"]);
        if (!readOnly)
        {
            i.Environment["RCLONE_USER"] = "lab";
            i.Environment["RCLONE_PASS"] = Token();
        }
        var token = Token();
        i.Environment["RCLONE_CONFIG_DAV_TYPE"] = "webdav";
        i.Environment["RCLONE_CONFIG_DAV_URL"] = link?.Url ?? url;
        i.Environment["RCLONE_CONFIG_DAV_VENDOR"] = "other";
        i.Environment["RCLONE_CONFIG_DAV_USER"] = "lab";
        i.Environment["RCLONE_CONFIG_DAV_PASS"] = stablePass;
        i.Environment["RCLONE_RC_USER"] = "lab";
        i.Environment["RCLONE_RC_PASS"] = token;
        var ready = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        motor = new Process { StartInfo = i };
        motor.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not string line) return;
            var m = Regex.Match(line, @"Serving remote control on (http://127\.0\.0\.1:\d+)");
            if (m.Success) ready.TrySetResult(new Uri(m.Groups[1].Value));
            if (line.Contains("vfs cache:") && line.Contains("resume.bin")) Console.WriteLine("cache recovery event");
            if (line.Contains("ERROR") || line.Contains("CRITICAL"))
                Console.WriteLine(line.Contains("symlinks not supported") ? "symlinks unsupported" :
                    line.Contains("Failed to stat node: file does not exist") ? "stat: missing node" : "motor error");
        };
        motor.Start();
        motor.BeginErrorReadLine();
        rc = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { BaseAddress = await ready.Task.WaitAsync(TimeSpan.FromSeconds(8)), Timeout = TimeSpan.FromSeconds(3) };
        rc.DefaultRequestHeaders.Authorization = Auth(token);
        if ((await Call("core/pid")).GetProperty("pid").GetInt32() != motor.Id)
            throw new IOException("PID");
        if (readOnly) await Until(() => Task.FromResult(File.Exists(Drive + "seed.bin")), "mount");
        else
        {
            local = Client(new Uri("https://" + address + "/"));
            local.DefaultRequestHeaders.Authorization = Auth(i.Environment["RCLONE_PASS"]!);
            await Until(async () =>
            {
                using var r = await local.GetAsync("seed.bin");
                return r.IsSuccessStatusCode;
            }, "internal DAV");
            gate = new LabGate(local, root);
            await gate.Recover();
            await gate.Load();
            host = new(gate)
            {
                FileSystemName = "FraDavLab",
                SectorSize = 512,
                SectorsPerAllocationUnit = 8,
                CasePreservedNames = true,
                UnicodeOnDisk = true,
                FlushAndPurgeOnCleanup = true,
                FileInfoTimeout = 0
            };
            int result = host.Mount("R:");
            if (result < 0) throw new IOException($"WinFsp {result:X}");
        }
        Console.WriteLine(readOnly ? "read only" : "write lab");
    }

    async Task ExitLab(bool crash = false)
    {
        Detach();
        if (crash) Stop(motor);
        else
        {
            try { await Call("core/quit"); } catch (HttpRequestException) { }
            if (!motor!.WaitForExit(5000) || motor.ExitCode != 0) throw new IOException("exit");
            motor.Dispose();
        }
        motor = null;
        rc!.Dispose(); rc = null;
        await Until(() => Task.FromResult(!Environment.GetLogicalDrives().Contains(Drive)), "release");
        Console.WriteLine("letter released");
    }
}
