using System.Security.Cryptography;
if (args is ["--child", var dir])
{
    Fixture.CrashWriter(dir);
    return;
}
if (args.Length != 2 || args[1] is not ("--interactive" or "--qa-cut" or "--qa-finish" or "--qa-cancel"))
    throw new ArgumentException("Use rclone.exe followed by --interactive, --qa-cut, --qa-finish or --qa-cancel");
using var test = new Fixture(args[0]);
await test.Run(args[1]);

sealed partial class Fixture
{
    async Task ShellCopy(byte[] seed)
    {
        string dest = Directory.CreateDirectory(Path.Combine(root, "copy")).FullName;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        dynamic item = shell.NameSpace(Drive).ParseName("seed.bin");
        shell.NameSpace(dest).CopyHere(item, 4 | 16 | 512 | 1024);
        var output = Path.Combine(dest, "seed.bin");
        await Until(() => Task.FromResult(File.Exists(output) && new FileInfo(output).Length == seed.Length), "Shell");
        if (!File.ReadAllBytes(output).SequenceEqual(seed)) throw new IOException("Shell copy");
        Console.WriteLine("Shell copy verified");
    }
    public async Task Run(string mode)
    {
        var seed = RandomNumberGenerator.GetBytes(32768);
        File.WriteAllBytes(Path.Combine(Data, "seed.bin"), seed);
        await Serve();
        await Mount(true);
        await ShellCopy(seed);
        try { File.WriteAllText(Drive + "blocked.txt", "test"); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
        if (File.Exists(Drive + "blocked.txt")) throw new IOException("read-only");
        Console.WriteLine("write denied");
        await ExitLab();
        link = new Link(addr);
        await Mount(false);
        var first = RandomNumberGenerator.GetBytes(65536);
        var next = RandomNumberGenerator.GetBytes(3 * 1024 * 1024);
        using (var file = File.Create(Drive + "draft.bin"))
        {
            file.Write(first);
            file.Flush(true);
            if (gate!.Count == 0 || gate.Freeze()) throw new IOException("Lock while open");
            await RequireBlocked(false);
        }
        await Verify("draft.bin", first);
        File.Move(Drive + "draft.bin", Drive + "final.bin");
        await Verify("final.bin", first);
        first = await JournalProof();
        int port = new Uri(link!.Url).Port;
        link.Armed = true;
        File.WriteAllBytes(Drive + "resume.bin", next);
        await link.Held.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await DetachDuringUpload(mode, next);
        link.Finish = mode is "--qa-finish" or "--interactive";
        link.Release.TrySetResult();
        if (link.Finish)
        {
            await Verify("resume.bin", next);
            await Until(async () =>
            {
                var d = await Disk();
                return d.GetProperty("uploadsQueued").GetInt32() == 0 &&
                    d.GetProperty("uploadsInProgress").GetInt32() == 0 &&
                    d.GetProperty("erroredFiles").GetInt32() == 0;
            }, "background");
            Console.WriteLine("upload completed with " + (gate == null ? "letter released" : "letter retained"));
            if (gate != null) await Until(() => Task.FromResult(gate.Freeze()), "finish");
            await ExitLab();
            link.Dispose();
        }
        else
        {
            await link.Cut.Task.WaitAsync(TimeSpan.FromSeconds(10));
            link.Dispose();
            link = null;
            if (File.Exists(Path.Combine(Data, "resume.bin")) && new FileInfo(Path.Combine(Data, "resume.bin")).Length == next.Length)
                throw new IOException("Interruption too late");
            Console.WriteLine("endpoint interrupted during upload");
            if (gate != null) await RequireBlocked(false);
            await ExitLab(true);
            if (default(FraDrive.Core.DrainCheck).AllowsUnmountOrUpdate) throw new IOException("unknown");
        }
        link = new Link(addr, port);
        await Mount(false);
        await Verify("resume.bin", next);
        await Verify("final.bin", first);
        await Until(async () =>
        {
            var disk = await Disk();
            return disk.GetProperty("uploadsQueued").GetInt32() == 0 &&
                disk.GetProperty("uploadsInProgress").GetInt32() == 0 &&
                disk.GetProperty("erroredFiles").GetInt32() == 0;
        }, "drain");
        using (var live = File.Open(Drive + "final.bin", FileMode.Open, FileAccess.Read))
        {
            if (gate!.Freeze() || gate.Count <= 0) throw new IOException("Open reader missed");
            Console.WriteLine("reader blocked freeze");
        }
        using (File.Open(Drive + "final.bin", FileMode.Open, FileAccess.Write)) { }
        await Until(() => Task.FromResult(gate!.Freeze()), "freeze");
        // Reject a real failed confirmation while all counters are idle.
        using (var request = new HttpRequestMessage(HttpMethod.Get, "final.bin"))
        {
            request.Headers.Authorization = Auth("wrong");
            using var denied = await web.SendAsync(request);
            if (denied.StatusCode != System.Net.HttpStatusCode.Unauthorized) throw new IOException("confirmation");
            await RequireBlocked(false, true);
        }
        gate!.Cancel();
        var replacement = RandomNumberGenerator.GetBytes(first.Length);
        using (var writer = File.Open(Drive + "final.bin", FileMode.Open, FileAccess.Write))
        {
            writer.Write(replacement);
            writer.Flush(true);
            if (await Task.Run(() => gate.Freeze())) throw new IOException("writer missed");
        }
        first = replacement;
        await Until(() => Task.FromResult(gate.Freeze()), "freeze after cancel");
        if (Path.Exists(Backing)) throw new IOException("unexpected inner mount");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async n =>
        {
            using var client = Client(local!.BaseAddress!);
            if (n % 2 == 1) client.DefaultRequestHeaders.Authorization = Auth("wrong");
            using var content = new ByteArrayContent([1]);
            using var r = await client.PutAsync("late.bin", content);
            if (r.StatusCode != System.Net.HttpStatusCode.Unauthorized) throw new IOException("inner write");
        }).Append(Task.Run(ProbeLetter)));
        Console.WriteLine("cancel, rewrite and concurrent denials verified");
        static void ProbeLetter()
        {
            foreach (string name in new[] { "late.bin", "final.bin" })
            {
                try { using var f = File.Open(Drive + name, FileMode.OpenOrCreate, FileAccess.Write); }
                catch (UnauthorizedAccessException) { Console.WriteLine("denied " + name); continue; }
                throw new IOException("Gate bypass");
            }
        }
        await Verify("resume.bin", next);
        await Verify("final.bin", first);
        await Verify("seed.bin", seed);
        var check = await Disk();
        var state = new FraDrive.Core.MountState(true, link != null, true, gate!.Count,
            check.GetProperty("uploadsQueued").GetInt32(), check.GetProperty("uploadsInProgress").GetInt32(),
            check.GetProperty("erroredFiles").GetInt32());
        if (!new FraDrive.Core.DrainCheck(state, true).AllowsUnmountOrUpdate) throw new IOException("drain");
        Console.WriteLine("frozen and confirmed");
        await ExitLab();
        await Mount(true);
        foreach (var (name, bytes) in new[] { ("seed.bin", seed), ("final.bin", first), ("resume.bin", next) })
            if (!File.ReadAllBytes(Drive + name).SequenceEqual(bytes)) throw new IOException("remount");
        string[] expected = ["final.bin", "resume.bin", "seed.bin"];
        foreach (var folder in new[] { Data, Drive })
            if (!Directory.GetFiles(folder).Select(Path.GetFileName).Order().SequenceEqual(expected))
                throw new IOException("Unexpected files");
        Console.WriteLine("remount exact");
        await ExitLab();
        complete = true;
    }

    async Task<System.Text.Json.JsonElement> Disk() =>
        (await Call("vfs/stats")).GetProperty("diskCache");

    async Task RequireBlocked(bool confirmed, bool alreadyFrozen = false)
    {
        bool held = alreadyFrozen || gate!.Freeze();
        var disk = await Disk();
        var state = new FraDrive.Core.MountState(true, link != null, confirmed, gate!.Count,
            disk.GetProperty("uploadsQueued").GetInt32(),
            disk.GetProperty("uploadsInProgress").GetInt32(),
            disk.GetProperty("erroredFiles").GetInt32());
        if (new FraDrive.Core.DrainCheck(state, held).AllowsUnmountOrUpdate)
            throw new IOException("Unsafe");
        Console.WriteLine($"blocked, pending={state.Pending} active={state.Active}");
    }

    async Task Verify(string name, byte[] expected)
    {
        byte[] hash = SHA256.HashData(expected);
        await Until(async () =>
        {
            using var result = await web.GetAsync(name);
            return result.IsSuccessStatusCode &&
                SHA256.HashData(await result.Content.ReadAsByteArrayAsync()).SequenceEqual(hash);
        }, name);
        Console.WriteLine($"SHA256 OK {name} {Convert.ToHexString(hash)}");
    }
}
