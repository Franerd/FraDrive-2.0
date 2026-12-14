using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FraDrive.Core;

namespace FraDrive.Lab;

// Disposable local fixtures only. Never use this shutdown path for user data.
internal sealed class LocalMount : IAsyncDisposable
{
    private readonly Process child = new();
    private readonly HttpClient client = new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false
    }) { Timeout = TimeSpan.FromSeconds(3) };
    private readonly string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly TaskCompletionSource<Uri> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool started, verified, secretLogged;
    public string Source { get; } = Directory.CreateTempSubdirectory("FraDriveLab-").FullName;
    public string Root { get; private set; } = "";
    public int Pid => child.Id;

    public async Task Start(string exe, char letter, bool driver, bool dll)
    {
        EngineChecks.VerifyBinary(exe);
        EngineChecks.Check(letter, driver, dll, Environment.GetLogicalDrives());
        Root = $"{letter}:\\";
        var dir = Directory.CreateDirectory(Path.Combine(Source, "data")).FullName;
        File.WriteAllText(Path.Combine(dir, "probe.txt"), letter.ToString());
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            WorkingDirectory = Source
        };
        foreach (var key in info.Environment.Keys.Where(k =>
            k.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray())
            info.Environment.Remove(key);
        info.Environment["RCLONE_RC_USER"] = "lab";
        info.Environment["RCLONE_RC_PASS"] = secret;
        foreach (var arg in new[] { "mount", dir, $"{letter}:", "--config", "NUL",
            "--cache-dir", Path.Combine(Source, "cache"), "--vfs-cache-mode", "writes",
            "--vfs-write-back", "3s", "--rc", "--rc-addr", "127.0.0.1:0", "--log-level", "INFO" })
            info.ArgumentList.Add(arg);
        if (info.ArgumentList.Any(a => a.Contains(secret))) throw new InvalidOperationException();
        child.StartInfo = info;
        child.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not string line) return;
            if (line.Contains(secret)) secretLogged = true;
            var match = Regex.Match(line, @"Serving remote control on (http://127\.0\.0\.1:\d+)");
            if (match.Success) ready.TrySetResult(new Uri(match.Groups[1].Value));
        };
        child.EnableRaisingEvents = true;
        child.Exited += (_, _) => ready.TrySetException(new IOException("Mount exited during start"));
        started = child.Start();
        info.Environment.Remove("RCLONE_RC_PASS");
        child.BeginErrorReadLine();
        client.BaseAddress = await ready.Task.WaitAsync(TimeSpan.FromSeconds(12));
        await Reject(null);
        if ((await Call("core/pid")).GetProperty("pid").GetInt32() != Pid)
            throw new IOException("Unexpected process");
        verified = true;
        if ((await Call("core/version")).GetProperty("version").GetString() != EngineChecks.Version)
            throw new IOException("Unexpected version");
        for (int i = 0; i < 80 && !File.Exists(Root + "probe.txt"); i++) await Task.Delay(100);
        CheckFile();
        Console.WriteLine($"{letter} mounted, pid {Pid}, anonymous denied");
    }

    public void CheckFile()
    {
        if (child.HasExited || File.ReadAllText(Root + "probe.txt") != Root[..1])
            throw new IOException("Marker mismatch");
    }

    private async Task<HttpResponseMessage> Send(string path, string? password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (password != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes("lab:" + password)));
        return await client.SendAsync(request);
    }

    public async Task Reject(LocalMount? other)
    {
        using var response = await Send("core/pid", other?.secret);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            throw new IOException("Expected HTTP 401");
    }

    public async Task<JsonElement> Call(string path)
    {
        if (child.HasExited) throw new IOException("Process exited");
        using var response = await Send(path, secret);
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (started && !child.HasExited)
            {
                if (verified)
                {
                    try { await Call("core/quit"); }
                    catch (HttpRequestException) { }
                    catch (TaskCanceledException) { }
                }
                if (!child.WaitForExit(4000))
                {
                    child.Kill();
                    child.WaitForExit(3000);
                    throw new IOException("Lab cleanup required forced termination");
                }
                child.WaitForExit();
                if (secretLogged) throw new IOException("Credential found in log");
                if (child.ExitCode != 0) throw new IOException("Unclean exit");
                for (int i = 0; i < 40 && Directory.Exists(Root); i++) await Task.Delay(100);
                if (Directory.Exists(Root)) throw new IOException("Letter still occupied");
                Console.WriteLine($"{Root[0]} released");
            }
        }
        finally { client.Dispose(); child.Dispose(); }
    }
}
