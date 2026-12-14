using System.Diagnostics;
using System.Runtime.InteropServices;
using FraDrive.Core;

sealed partial class Fixture
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBox(IntPtr owner, string message, string title, uint flags);

    async Task<DetachRequest> Snapshot(byte[] expected)
    {
        var stats = await Call("core/stats");
        var disk = await Disk();
        var names = stats.GetProperty("transferring").EnumerateArray()
            .Select(x => x.GetProperty("name").GetString()).Distinct().ToArray();
        string name = names.Single()!;
        if (name != "resume.bin") throw new IOException("Unexpected transfer " + name);
        var state = new MountState(true, link != null, false, gate!.Count,
            disk.GetProperty("uploadsQueued").GetInt32(), disk.GetProperty("uploadsInProgress").GetInt32(),
            disk.GetProperty("erroredFiles").GetInt32());
        bool persisted = Directory.EnumerateFiles(Path.Combine(root, "cache", "vfs"), name, SearchOption.AllDirectories)
            .Any(p => File.ReadAllBytes(p).SequenceEqual(expected));
        return new(name, state, gate.Frozen, persisted, motor is { HasExited: false });
    }

    async Task DetachDuringUpload(string mode, byte[] expected)
    {
        await Until(() => Task.FromResult(gate!.Freeze()), "hold");
        var request = await Snapshot(expected);
        if (!request.CanAsk) throw new IOException(request.ToString());
        Console.WriteLine(request.Message);
        bool yes = mode is "--qa-cut" or "--qa-finish" || mode == "--interactive" && MessageBox(IntPtr.Zero, request.Message, "FraDrive · R:", 0x124) == 6;
        if (!yes)
        {
            gate!.Cancel();
            if (!File.Exists(Drive + "final.bin")) throw new IOException("Cancel lost drive");
            Console.WriteLine("cancelled, letter retained");
            return;
        }
        if (!request.Accept(yes, await Snapshot(expected))) throw new IOException("State changed");
        Detach();
        await Until(() => Task.FromResult(!Environment.GetLogicalDrives().Contains(Drive)), "release");
        if ((await Disk()).GetProperty("uploadsInProgress").GetInt32() != 1)
            throw new IOException("Motor not active");
        Console.WriteLine("R released during active upload");
    }

    static object WriteProbe(LabGate target, byte[] bytes)
    {
        if (target.Create(@"\final.bin", 0, 0, 0, null!, 0, out _, out var desc, out _, out _) != 0)
            throw new IOException("Create probe");
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            if (target.Write(null!, desc, pin.AddrOfPinnedObject(), 0, (uint)bytes.Length, false, false,
                out var count, out _) != 0 || count != bytes.Length) throw new IOException("Write probe");
        }
        finally { pin.Free(); }
        return desc;
    }

    public static void CrashWriter(string dir)
    {
        if (!Path.GetFileName(dir).StartsWith("FraDav-") || File.Exists(Path.Combine(dir, "final.bin.pending")))
            throw new IOException("Invalid fixture");
        using var local = new HttpClient();
        WriteProbe(new LabGate(local, dir), new byte[16384]);
        Process.GetCurrentProcess().Kill();
        Thread.Sleep(Timeout.Infinite);
    }

    async Task<byte[]> JournalProof()
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        start.ArgumentList.Add(typeof(Fixture).Assembly.Location);
        start.ArgumentList.Add("--child");
        start.ArgumentList.Add(root);
        using var child = Process.Start(start)!;
        if (!child.WaitForExit(8000) || child.ExitCode == 0) throw new IOException("Child");
        string path = Path.Combine(root, "final.bin.pending");
        if (!File.ReadAllBytes(path).SequenceEqual(new byte[16384])) throw new IOException("Lost before flush");
        await gate!.Recover();
        await Verify("final.bin", new byte[16384]);
        using var wrong = Client(local!.BaseAddress!);
        wrong.DefaultRequestHeaders.Authorization = Auth("invalid");
        var other = new LabGate(wrong, root);
        var replacement = System.Security.Cryptography.RandomNumberGenerator.GetBytes(65536);
        other.Close(null!, WriteProbe(other, replacement));
        if (other.Freeze() || !File.ReadAllBytes(path).SequenceEqual(replacement)) throw new IOException("Lost on close");
        await gate.Recover();
        await Verify("final.bin", replacement);
        if (File.Exists(path)) throw new IOException("Journal stale");
        Console.WriteLine("pre-flush crash and rejected close recovered");
        return replacement;
    }
}
