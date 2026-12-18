using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FraDrive;

record Activity(int Count, string Name, double Speed, long Bytes);
sealed partial class MountEngine : IDisposable
{
    readonly HttpClient rc = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(4) };
    FileStream? cacheLock;
    public bool Writable => cacheLock != null;
    Process? motor;
    DriveIcon? icon;
    Task? removal;
    readonly object removalGate = new();

    Task ReportRemoval()
    {
        lock (removalGate)
            return removal ??= ReportRemovalAsync(Root);
    }

    static async Task ReportRemovalAsync(string root)
    {
        // WinFsp and Explorer finish their teardown independently.
        for (int i = 0; i < 40 && Environment.GetLogicalDrives().Contains(root); i++)
            await Task.Delay(100).ConfigureAwait(false);
        if (!await Task.Run(() => DriveIcon.NotifyRemoved(root)).ConfigureAwait(false)) return;
        await Task.Delay(300).ConfigureAwait(false);
        if (!Environment.GetLogicalDrives().Contains(root)) DriveIcon.RefreshViews();
    }
    bool verified;
    public string Root { get; private set; } = "";
    public bool Alive => motor is { HasExited: false };
    async Task<JsonElement> Call(string method)
    {
        if (!Alive) throw new IOException();
        using var r = await rc.PostAsync(method, null);
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync());
        return doc.RootElement.Clone();
    }
    public async Task<Activity> Stats()
    {
        var json = await Call("core/stats");
        var items = json.TryGetProperty("transferring", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().ToArray() : [];
        return new(items.Length, items.Length > 0 ? items[0].GetProperty("name").GetString() ?? "" : "",
            json.GetProperty("speed").GetDouble(), json.GetProperty("bytes").GetInt64());
    }
    public async Task Start(Grant grant, Folder folder, char letter, int bandwidth, int buffer)
    {
        var exe = await EnginePath("fdnames.exe");
        Root = letter + @":\";
        if (letter < 'D' || letter > 'Z' || Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
        var cfg = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var key in cfg.Environment.Keys.Where(x => x.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray())
            cfg.Environment.Remove(key);
        foreach (var arg in new[]{"mount","lab:",Root[..2],"--config","NUL","--read-only","--vfs-cache-mode","off",
            "--network-mode","--volname",@"\\FraDrive\Google Drive " + letter,"--rc","--rc-addr","127.0.0.1:0","--log-level","INFO",
            "--buffer-size",buffer+"M","--dir-cache-time","1m"}) cfg.ArgumentList.Add(arg);
        if (bandwidth > 0) { cfg.ArgumentList.Add("--bwlimit"); cfg.ArgumentList.Add(bandwidth + "M"); }
        ApplyLimits(cfg);
        var env = cfg.Environment;
        env["FRA_DRIVE_NAMES"] = "1";
        env.Remove("FRA_PROBE");
        env["RCLONE_CONFIG_LAB_TYPE"] = "drive";
        env["RCLONE_CONFIG_LAB_SCOPE"] = "drive.readonly";
        env["RCLONE_CONFIG_LAB_CLIENT_ID"] = grant.Client;
        env["RCLONE_CONFIG_LAB_CLIENT_SECRET"] = grant.Secret;
        if (folder.Id != "root") env["RCLONE_CONFIG_LAB_ROOT_FOLDER_ID"] = folder.Id;
        env["RCLONE_CONFIG_LAB_TOKEN"] = JsonSerializer.Serialize(new { access_token = grant.Token, token_type = "Bearer", refresh_token = grant.Refresh, expiry = grant.Expiry });
        await Launch(cfg, letter);
    }

    async Task Launch(ProcessStartInfo cfg, char letter, bool mega = false, Func<Task>? attach = null)
    {
        ApplyLimits(cfg);
        var env = cfg.Environment;
        string pass = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        env["RCLONE_RC_USER"] = "lab"; env["RCLONE_RC_PASS"] = pass;
        rc.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("lab:" + pass)));
        var ready = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stderrDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = FraDrive.Core.MegaLoginFailure.Unknown;
        motor = new Process { StartInfo = cfg, EnableRaisingEvents = true };
        motor.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not string line) { stderrDone.TrySetResult(); return; }
            ObserveWrite(line);
            if(mega)megaTransferLimit.Observe(line);
            if (mega && failure == FraDrive.Core.MegaLoginFailure.Unknown)
                failure = FraDrive.Core.MegaLogin.Classify(line);
            var m = Regex.Match(line, @"Serving remote control on (http://127\.0\.0\.1:\d+)");
            if (m.Success) ready.TrySetResult(new Uri(m.Groups[1].Value));
        };
        motor.Exited += (_, _) => ready.TrySetException(new IOException());
        try { motor.Start(); }
        finally { cfg.Environment.Clear(); }
        motor.BeginErrorReadLine();
        try
        {
            rc.BaseAddress = await ready.Task.WaitAsync(TimeSpan.FromSeconds(60));
            verified = (await Call("core/pid")).GetProperty("pid").GetInt32() == motor.Id;
            if (!verified) throw new IOException();
            if (attach != null) await attach();
            for (int n = 0; n < 300 && Alive && !Directory.Exists(Root); n++) await Task.Delay(200);
            if (!Alive || !Directory.Exists(Root) || new DriveInfo(Root).DriveType != DriveType.Network) throw new IOException();
            icon = new DriveIcon(letter);
        }
        catch
        {
            if (Alive) { motor.Kill(); await motor.WaitForExitAsync(); }
            if (verified) await ReportRemoval();
            if (mega)
            {
                await Task.WhenAny(stderrDone.Task, Task.Delay(1500));
                if(MegaTransferRestricted)throw new MegaLoginException(FraDrive.Core.MegaLoginFailure.TransferLimit);
                if (stderrDone.Task.IsCompleted && failure != FraDrive.Core.MegaLoginFailure.Unknown)
                    throw new MegaLoginException(failure);
            }
            throw;
        }
    }
    bool refreshAfterRecovery;
    public async Task<(int Count, string File, int Errors)> Pending(bool displayOnly = false)
    {
        if (!Writable) return (0, "", 0);
        if (ProtectedStreaming) return await ProtectedPending();
        if (Streaming)
        {
            var live = await Stats();
            return (live.Count, live.Name, 0);
        }
        var disk = (await Call("vfs/stats")).GetProperty("diskCache");
        var count = disk.GetProperty("uploadsQueued").GetInt32() + disk.GetProperty("uploadsInProgress").GetInt32();
        var errors = disk.GetProperty("erroredFiles").GetInt32();
        if (displayOnly && count == 0 && !refreshAfterRecovery) return (0, "", errors);
        var queue = (await Call("vfs/queue")).GetProperty("queue");
        var file = "";
        if (queue.ValueKind == JsonValueKind.Array && queue.GetArrayLength() > 0)
        {
            count = Math.Max(count, queue.GetArrayLength());
            var first = queue.EnumerateArray().OrderByDescending(x => x.GetProperty("uploading").GetBoolean()).First();
            file = first.GetProperty("name").GetString() ?? "";
        }
        if (refreshAfterRecovery && count == 0 && errors == 0)
        {
            // Re-read remote metadata after the VFS replayed an interrupted upload.
            await Call("vfs/forget");
            refreshAfterRecovery = false;
        }
        return (count, file, errors);
    }

    public async Task Stop(Func<string, bool>? confirm = null)
    {
        if(Volatile.Read(ref megaDirectBusy)!=0)throw new OperationCanceledException("MEGA direct active");
        if(Volatile.Read(ref teraDirectBusy)!=0)throw new OperationCanceledException("Envio direto em andamento");
        if (Alive && verified)
        {
            var activity = await Stats();
            if (Writable)
            {
                var pending = await Pending();
                if (Streaming && (activity.Count > 0 || pending.Count > 0))
                    throw new OperationCanceledException("Envio direto em andamento. Aguarde a confirmação.");
                if(Streaming && verifyFs!=null && !DirectFailure)
                {
                    await CheckDestination();
                    if(uncheckedItems || retries.Count!=0)FailDirect();
                }
                if (activity.Count + pending.Count + pending.Errors > 0)
                {
                    var file = pending.File.Length == 0 ? activity.Name : pending.File;
                    if (confirm == null || !confirm(ProtectedStreaming ? $"Envio protegido sem confirmação · {file}\n\nPreserve a origem. O diário e eventuais arquivos provisórios serão mantidos, mas o conteúdo não fica guardado integralmente no cache e não será retomado automaticamente.\n\nDesmontar agora?" : $"Transferência pendente · {file}\nNa fila ou enviando: {pending.Count}   Erros: {pending.Errors}\n\nDesmontar interrompe as transferências. O cache de escrita será preservado para a próxima montagem com a mesma conta. Feche os arquivos antes de continuar.\n\nDesmontar agora?"))
                        throw new OperationCanceledException();
                }
            }
            else if (activity.Count > 0) throw new InvalidOperationException();
            try { using var r = await rc.PostAsync("core/quit", null); } catch (Exception ex) when(ex is HttpRequestException or TaskCanceledException) { }
            await motor!.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(MegaProtected?35:8));
        }
        for (int i = 0; i < 40 && !Alive && Environment.GetLogicalDrives().Contains(Root); i++)
            await Task.Delay(100);
        if (Alive || Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
        var mounted = icon;
        icon = null;
        try { mounted?.Dispose(); }
        finally
        {
            Dispose();
            if (mounted != null) await ReportRemoval();
        }
    }
    public void Dispose()
    {
        ClearTeraDirect();
        var mounted = icon;
        icon = null;
        try { mounted?.Dispose(); }
        finally
        {
            if (mounted != null && !Alive) _ = ReportRemoval();
            motor?.Dispose();
            motor = null;
            cacheLock?.Dispose();
            rc.Dispose();
            lease?.Dispose();
            lease=null;
        }
    }
}