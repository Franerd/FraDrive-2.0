using Fsp;
using Fsp.Interop;
using System.Runtime.InteropServices;
using FI = Fsp.Interop.FileInfo;

// Flat disposable fixture only. Never expose arbitrary paths or user data.
sealed class LabGate(HttpClient local, string journal) : FileSystemBase
{
    readonly object sync = new();
    int handles;
    bool frozen;
    public bool Frozen { get { lock (sync) return frozen; } }
    public int Count { get { lock (sync) return handles; } }
    public bool Freeze()
    {
        lock (sync)
        {
            if (failed || frozen || handles != 0) return false;
            return frozen = true;
        }
    }
    const int Denied = unchecked((int)0xc0000022), Missing = unchecked((int)0xc0000034);
    static bool Valid(string n) => n is @"\" or @"\seed.bin" or @"\draft.bin" or @"\final.bin" or @"\resume.bin" or @"\late.bin";
    bool failed;
    public void Cancel() { lock (sync) frozen = false; }
    readonly Dictionary<string, MemoryStream> files = new();
    string Pending(string n) => Path.Combine(journal, n[1..] + ".pending");
    bool Persist(Entry e)
    {
        try
        {
            string path = Pending(e.Name);
            using (var f = new FileStream(path + ".new", FileMode.Create, FileAccess.Write, FileShare.None))
            {
                e.Stream!.WriteTo(f);
                f.Flush(true);
            }
            File.Move(path + ".new", path, true);
            e.Dirty = true;
            return true;
        }
        catch (Exception) { failed = true; return false; }
    }
    public async Task Recover()
    {
        foreach (var name in new[] { "draft.bin", "resume.bin", "final.bin", "seed.bin", "late.bin" })
        {
            string path = Pending("\\" + name);
            if (!File.Exists(path)) continue;
            using var body = new ByteArrayContent(await File.ReadAllBytesAsync(path));
            using var r = await local.PutAsync(name, body);
            r.EnsureSuccessStatusCode();
            var restored = new MemoryStream();
            restored.Write(await File.ReadAllBytesAsync(path));
            lock (sync) files["\\" + name] = restored;
            File.Delete(path);
        }
    }
    public async Task Load()
    {
        foreach (var name in new[] { "seed.bin", "final.bin", "resume.bin" })
        {
            using var r = await local.GetAsync(name);
            if (r.StatusCode == System.Net.HttpStatusCode.NotFound) continue;
            r.EnsureSuccessStatusCode();
            var stream = new MemoryStream();
            await r.Content.CopyToAsync(stream);
            files.TryAdd("\\" + name, stream);
        }
    }
    void Save(Entry e)
    {
        if (!e.Dirty) return;
        if (failed) throw new IOException("Journal unavailable");
        using var body = new ByteArrayContent(e.Stream!.ToArray());
        using var response = local.PutAsync(e.Name[1..], body).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        File.Delete(Pending(e.Name));
        e.Dirty = false;
    }
    readonly ulong stamp = (ulong)DateTime.UtcNow.ToFileTimeUtc();
    FI Info(string n)
    {
        ulong size = n.Length == 1 ? 0 : (ulong)files[n].Length;
        return new FI
        {
            FileAttributes = n.Length == 1 ? 16u : 32u,
            FileSize = size,
            AllocationSize = (size + 4095) & ~4095UL,
            CreationTime = stamp,
            ChangeTime = stamp,
            LastAccessTime = stamp,
            LastWriteTime = stamp
        };
    }
    public override int GetVolumeInfo(out VolumeInfo v)
    {
        v = new() { TotalSize = 1UL << 30, FreeSize = 1UL << 29 };
        return 0;
    }
    public override int GetSecurityByName(string n, out uint a, ref byte[] sd)
    {
        lock (sync)
        {
            a = 0;
            if (!Valid(n) || (n.Length > 1 && !files.ContainsKey(n))) return Missing;
            a = n.Length == 1 ? 16u : 32u;
            if (sd != null)
            {
                var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
                var acl = new System.Security.AccessControl.RawSecurityDescriptor($"O:{sid}G:SYD:P(A;;FA;;;{sid})");
                sd = new byte[acl.BinaryLength];
                acl.GetBinaryForm(sd, 0);
            }
            return 0;
        }
    }
    sealed class Entry(string name, MemoryStream? stream)
    {
        public bool Dirty;
        public string Name = name;
        public MemoryStream? Stream = stream;
    }
    int Acquire(string n, bool create, out object node, out object desc, out FI info, out string normal)
    {
        node = desc = null!; info = default; normal = null!;
        lock (sync)
        {
            if (failed || frozen || !Valid(n)) return Denied;
            MemoryStream? f = null;
            try
            {
                if (n.Length > 1)
                {
                    if (create && !files.TryAdd(n, new MemoryStream())) return Denied;
                    if (!files.TryGetValue(n, out f)) return Missing;
                }
                info = Info(n);
                desc = new Entry(n, f) { Dirty = create };
                if (create && !Persist((Entry)desc)) return Denied;
                handles++;
                return 0;
            }
            catch (IOException) { f?.Dispose(); return Missing; }
        }
    }
    public override int Open(string n, uint o, uint a, out object node, out object desc, out FI i, out string norm)
        => Acquire(n, false, out node, out desc, out i, out norm);
    public override int Create(string n, uint o, uint a, uint attr, byte[] sd, ulong len, out object node, out object desc, out FI i, out string norm)
        => Acquire(n, true, out node, out desc, out i, out norm);
    public override void Close(object node, object desc)
    {
        lock (sync)
        {
            try { Save((Entry)desc); }
            catch (Exception) { failed = true; }
            handles--;
        }
    }
    public override int GetFileInfo(object node, object desc, out FI i)
    {
        lock (sync)
        {
            i = Info(((Entry)desc).Name); return 0;
        }
    }
    public override int Read(object node, object desc, IntPtr buf, ulong off, uint len, out uint done)
    {
        lock (sync)
        {
            var b = new byte[len];
            var stream = ((Entry)desc).Stream!;
            stream.Position = (long)off;
            int count = stream.Read(b);
            Marshal.Copy(b, 0, buf, count); done = (uint)count;
            return count == 0 ? unchecked((int)0xc0000011) : 0;
        }
    }
    public override int Write(object node, object desc, IntPtr buf, ulong off, uint len, bool end, bool constrained, out uint done, out FI i)
    {
        lock (sync)
        {
            var f = ((Entry)desc).Stream!;
            if (end) off = (ulong)f.Length;
            if (constrained) len = (uint)Math.Min(len, Math.Max(0, f.Length - (long)off));
            var b = new byte[len];
            Marshal.Copy(buf, b, 0, b.Length);
            f.Position = (long)off;
            f.Write(b);
            if (!Persist((Entry)desc)) { done = 0; i = default; return Denied; }
            done = len;
            return GetFileInfo(node, desc, out i);
        }
    }
    public override int Flush(object node, object desc, out FI i)
    {
        lock (sync)
        {
            i = default;
            if (desc is not Entry e) return 0;
            try { Save(e); } catch (Exception) { failed = true; return Denied; }
            return GetFileInfo(node, desc, out i);
        }
    }
    public override int SetFileSize(object node, object desc, ulong size, bool alloc, out FI i)
    {
        lock (sync)
        {
            var f = ((Entry)desc).Stream!;
            if (!alloc || size < (ulong)f.Length) { f.SetLength((long)size); if (!Persist((Entry)desc)) { i = default; return Denied; } }
            return GetFileInfo(node, desc, out i);
        }
    }
    public override int Rename(object node, object desc, string old, string dest, bool replace)
    {
        lock (sync)
        {
            old = ((Entry)desc).Name;
            if (old != @"\draft.bin" || dest != @"\final.bin") return Denied;

            try
            {
                Save((Entry)desc);
                using var req = new HttpRequestMessage(new HttpMethod("MOVE"), old[1..]);
                req.Headers.Add("Destination", new Uri(local.BaseAddress!, dest[1..]).AbsoluteUri);
                using var response = local.Send(req);
                response.EnsureSuccessStatusCode();
                files[dest] = files[old];
                files.Remove(old);
            }
            catch (Exception) { failed = true; return Denied; }

            ((Entry)desc).Name = dest;
            return 0;
        }
    }
}
