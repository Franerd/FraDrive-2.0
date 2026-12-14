global using System.IO;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using FraDrive.Core;

namespace FraDrive;

record Grant(string Client, string Secret, string Token, string Refresh, DateTime Expiry);
record Folder(string Id);

sealed class Trial
{
    public readonly string Folder = "FraDrive-QA-" + Guid.NewGuid().ToString("N");
    public readonly byte[] Data = RandomNumberGenerator.GetBytes(65536);
    public bool Created;
    public static void Log(string msg) => File.AppendAllText("proof.txt", msg + Environment.NewLine);

    [STAThread]
    static void Main(string[] args)
    {
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        if (args is not ["--local"]) { new Application().Run(new MegaWindow()); return; }
        var path = Directory.CreateTempSubdirectory("FraDriveQA").FullName;
        try
        {
            var trial = new Trial();
            for (int i = 0; i < 2; i++)
                if (trial.Run(path, null).GetAwaiter().GetResult() != (i == 1)) throw new InvalidDataException();
            Directory.Delete(path);
            Log("local PASS");
        }
        catch (Exception ex) { Log(ex.GetType().Name); Environment.ExitCode = 1; }
    }

    public async Task<bool> Run(string? local, Func<MountEngine,Task>? login)
    {
        using var engine = new MountEngine();
        if (Environment.GetLogicalDrives().Intersect(new[]{@"N:\", @"W:\"}).Any())
            throw new IOException();
        if (local != null) await engine.Local(local);
        else await login!(engine);
        try { return await Task.Run(() => engine.Check(this)); }
        finally { await engine.Stop(); Log("N released"); }
    }
}

sealed partial class MountEngine
{
    public MountEngine() => rc.Timeout = TimeSpan.FromSeconds(60);

    public async Task Local(string path)
    {
        Root = @"N:\";
        var exe = Path.GetFullPath("rclone.exe");
        EngineChecks.VerifyBinary(exe);
        var cfg = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var key in cfg.Environment.Keys.Where(k => k.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray())
            cfg.Environment.Remove(key);
        foreach (var arg in MegaSettings.Arguments('N')) cfg.ArgumentList.Add(arg);
        cfg.Environment["RCLONE_CONFIG_LAB_TYPE"] = "alias";
        cfg.Environment["RCLONE_CONFIG_LAB_REMOTE"] = path;
        await Launch(cfg, 'N');
    }

    async Task<JsonElement> Post(string op, object args)
    {
        using var response = await rc.PostAsJsonAsync(op, args);
        if (!response.IsSuccessStatusCode) Trial.Log(op + " HTTP " + (int)response.StatusCode);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
        return doc.RootElement.Clone();
    }

    public async Task<bool> Check(Trial trial)
    {
        if (!Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
        string dir = trial.Folder;
        const string draft = "draft.bin", final = "final.bin", root = @"W:\";
        async Task<string[]> Names(string remote)
        {
            var result = await Post("operations/list", new { fs = "lab:", remote });
            return result.GetProperty("list").EnumerateArray().Select(x => x.GetProperty("Name").GetString()!).ToArray();
        }
        async Task Verify(string file)
        {
            for (int i = 0; i < 60 && !(await Names(dir)).SequenceEqual(new[]{file}); i++)
                await Task.Delay(500);
            if (!(await Names(dir)).SequenceEqual(new[]{file})) throw new IOException();
            var result = await Post("operations/getfile", new { fs = "lab:", remote = dir + "/" + file, base64 = true, count = 65537 });
            var bytes = Convert.FromBase64String(result.GetProperty("result").GetString()!);
            if (!SHA256.HashData(bytes).SequenceEqual(SHA256.HashData(trial.Data))) throw new InvalidDataException();
            Trial.Log("SHA256 OK");
        }
        bool read = trial.Created;
        if (!read)
        {
            var existing = await Names("");
            if (existing.Contains(dir)) throw new IOException();
            await Post("operations/mkdir", new { fs = "lab:", remote = dir });
            trial.Created = true;
            Trial.Log("isolated folder created " + dir);
        }
        if ((await Names("")).Count(x => x == dir) != 1) throw new IOException();
        var names = await Names(dir);
        if (!read && names.Length != 0) throw new IOException();
        if (read && names.Length == 0)
        {
            await Post("operations/rmdir", new { fs = "lab:", remote = dir });
            Trial.Log("empty test folder removed");
            throw new InvalidDataException();
        }
        if (read && (names.Length != 1 || names[0] is not (draft or final))) throw new IOException();
        if (Environment.GetLogicalDrives().Contains(root)) throw new IOException();
        await Post("mount/mount", new { fs = "lab:" + dir, mountPoint = "W:", mountType = "cmount",
            vfsOpt = new { ReadOnly = read, CacheMode = read ? 0 : 2, WriteBack = 1000000000L }, mountOpt = new { VolumeName = "FraDriveQA", NetworkMode = false } });
        try
        {
            for (int i = 0; i < 100 && !Directory.Exists(root); i++) await Task.Delay(100);
            if (!read)
            {
                if (Directory.GetFileSystemEntries(root).Length != 0) throw new IOException();
                using (var stream = new FileStream(root + draft, FileMode.CreateNew, FileAccess.Write))
                    stream.Write(trial.Data);
                await Verify(draft);
                for (int i=0; i<60; i++)
                {
                    var stats = await Post("vfs/stats", new { fs = "lab:" + dir });
                    var disk = stats.GetProperty("diskCache");
                    if (new[]{"uploadsQueued","uploadsInProgress","erroredFiles"}.All(k=>disk.GetProperty(k).GetInt32()==0)) break;
                    if (i == 59) throw new IOException();
                    await Task.Delay(500);
                }
                await Task.Delay(2000);
                File.Move(root + draft, root + final);
                await Verify(final);
                Trial.Log("rename in first session");
            }
            else
            {
                await Verify(names[0]);
                if (!File.ReadAllBytes(root + names[0]).SequenceEqual(trial.Data)) throw new InvalidDataException();
                Trial.Log(names[0] == final ? "persistent rename PASS" : "persistent rename FAIL");
            }
        }
        finally
        {
            await Post("mount/unmount", new { mountPoint = "W:" });
            for (int i = 0; i < 100 && Environment.GetLogicalDrives().Contains(root); i++) await Task.Delay(100);
            if (!DriveIcon.NotifyRemoved(root)) throw new IOException();
            Trial.Log("W released");
        }
        if (!read) return false;
        if (!(await Names(dir)).SequenceEqual(names)) throw new IOException();
        await Verify(names[0]);
        await Post("operations/deletefile", new { fs = "lab:", remote = dir + "/" + names[0] });
        if ((await Names(dir)).Length != 0) throw new IOException();
        await Post("operations/rmdir", new { fs = "lab:", remote = dir });
        if ((await Names("")).Contains(dir)) throw new IOException();
        Trial.Log("cleanup OK");
        return names[0] == final;
    }
}