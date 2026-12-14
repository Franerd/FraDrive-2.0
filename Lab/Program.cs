using FraDrive.Lab;
using FraDrive.Core;
using Microsoft.Win32;
using System.Diagnostics;

if (args.Length != 1) throw new ArgumentException("Supply the pinned rclone.exe path");
var exe = Path.GetFullPath(args[0]);
var lib = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
    "WinFsp", "bin", "winfsp-x64.dll");
using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
bool driver = services!.GetSubKeyNames().Any(n =>
    n.Equals("WinFsp", StringComparison.OrdinalIgnoreCase) ||
    n.StartsWith("WinFsp+", StringComparison.OrdinalIgnoreCase));
bool dll = File.Exists(lib);
if (dll) Console.WriteLine("WinFsp " + FileVersionInfo.GetVersionInfo(lib).FileVersion);
var drives = Environment.GetLogicalDrives();
try
{
    EngineChecks.Check(drives.First()[0], driver, dll, drives);
    throw new InvalidOperationException("Occupied letter accepted");
}
catch (IOException) { Console.WriteLine("Occupied letter rejected"); }

await using (var b = new LocalMount())
{
    await b.Start(exe, 'Q', driver, dll);
    await using (var a = new LocalMount())
    {
        await a.Start(exe, 'R', driver, dll);
        await a.Reject(b);
        await b.Reject(a);
        Console.WriteLine("Cross-auth denied both ways");
        async Task Stats(string state, int queued)
        {
            var v = await a.Call("vfs/stats");
            // WinFsp can deliver the close event after FileStream.Dispose returns.
            for (int i = 0; i < 40 && state is ("closed" or "done"); i++)
            {
                var cache = v.GetProperty("diskCache");
                if (cache.GetProperty("uploadsQueued").GetInt32() == queued &&
                    cache.GetProperty("uploadsInProgress").GetInt32() == 0) break;
                await Task.Delay(50);
                v = await a.Call("vfs/stats");
            }
            var disk = v.GetProperty("diskCache");
            var pending = disk.GetProperty("uploadsQueued").GetInt32();
            var active = disk.GetProperty("uploadsInProgress").GetInt32();
            var errors = disk.GetProperty("erroredFiles").GetInt32();
            Console.WriteLine($"{state} inUse={v.GetProperty("inUse")} queue={pending} active={active} errors={errors}");
            if (pending != queued || errors != 0 || active != 0)
                throw new IOException("Unexpected VFS state");
        }
        await Stats("idle", 0);
        var payload = System.Security.Cryptography.RandomNumberGenerator.GetBytes(65536);
        using (var file = File.Create(a.Root + "sample.bin"))
        {
            file.Write(payload);
            file.Flush(true);
            await Stats("open", 0);
        }
        await Stats("closed", 1);
        var target = Path.Combine(a.Source, "data", "sample.bin");
        for (int i=0; i<80 && !File.Exists(target); i++) await Task.Delay(100);
        await Stats("done", 0);
        if (!File.ReadAllBytes(target).SequenceEqual(payload) ||
            File.Exists(b.Root + "sample.bin")) throw new IOException("Data mismatch");
    }
    b.CheckFile();
    if ((await b.Call("core/pid")).GetProperty("pid").GetInt32() != b.Pid)
        throw new IOException("Survivor mismatch");
    Console.WriteLine("Survivor OK");
}
Console.WriteLine("PASS");
