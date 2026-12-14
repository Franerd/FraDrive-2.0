using System.IO.Compression;
using System.Security.Cryptography;
using FraDrive.Core;

namespace FraDrive;

internal sealed class EngineLease : IDisposable
{
    internal static readonly Dictionary<string,string> Hashes = new()
    {
        ["rclone.exe"]=EngineChecks.WindowsX64Hash,
        ["fdnames.exe"]="AFEFCFB0490C773F6CEBA085A6D119DA392A4A48A33CFBE316D6530C526B76DF",
        ["tera.exe"]="8DC1CC2FFEFA66E9E15504784C9AEF91BC10A0C0438A513A821EA9C5C3D5BBDB",
        ["TeraMotor.exe"]="1734FBD5B7E2B8FFCB3B74D04A192B8859981DB7DEF1044186E27FB6BFF15169"
    };
    static readonly string RuntimeDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FraDrive2","Engines");
    static readonly Dictionary<string,EngineLease> active=new();
    readonly FileStream guard;
    readonly string name;
    readonly bool temporary;
    int users;
    internal string FileName => guard.Name;

    static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static void Sweep()
    {
        if (!Directory.Exists(RuntimeDir)) return;
        try
        {
            foreach (string path in Directory.EnumerateFiles(RuntimeDir,"*.exe"))
            {
                string file=Path.GetFileName(path);
                if (file.Length>33 && file[32]=='-' && Guid.TryParseExact(file[..32],"N",out _) &&
                    Hashes.ContainsKey(file[33..])) Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    static void Verify(string name,Stream input,Stream? output)
    {
        using var hash=output == null ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        var buffer=new byte[65536];
        long total=0;
        int n;
        while ((n=input.Read(buffer))!=0)
        {
            total+=n;
            if (total>128L*1024*1024) throw new InvalidDataException();
            hash?.AppendData(buffer,0,n);
            output?.Write(buffer,0,n);
        }
        if (hash != null && Convert.ToHexString(hash.GetHashAndReset())!=Hashes[name]) throw new InvalidDataException(name);
    }

    internal static void Check(string name,Stream? output=null)
    {
        var path=Path.Combine(AppContext.BaseDirectory,name);
        if (File.Exists(path+".gz"))
        {
            using var raw=File.OpenRead(path+".gz");
            using var zip=new GZipStream(raw,CompressionMode.Decompress);
            Verify(name,zip,output);
        }
        else
        {
            using var raw=File.OpenRead(path);
            Verify(name,raw,output);
        }
    }

    EngineLease(string name)
    {
        this.name=name;
        var path=Path.Combine(AppContext.BaseDirectory,name);
        temporary=File.Exists(path+".gz");
        if (temporary)
        {
            Directory.CreateDirectory(RuntimeDir);
            path=Path.Combine(RuntimeDir,Guid.NewGuid().ToString("N")+"-"+name);
        }
        try
        {
            if (temporary)
            {
                using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                Check(name,output);
            }
            guard=File.OpenRead(path);
            try { Verify(name,guard,null); }
            catch { guard.Dispose(); throw; }
        }
        catch { if(temporary) Delete(path); throw; }
    }

    internal static EngineLease Open(string name)
    {
        if(!Hashes.ContainsKey(name)) throw new InvalidDataException();
        lock(active)
        {
            if (!active.TryGetValue(name,out var item)) active.Add(name,item=new EngineLease(name));
            item.users++;
            return item;
        }
    }
    public void Dispose()
    {
        lock(active)
        {
            if (--users!=0) return;
            active.Remove(name);
            string path=FileName;
            guard.Dispose();
            if(temporary) Delete(path);
        }
    }
}

sealed partial class MountEngine
{
    EngineLease? lease;
    async Task<string> EnginePath(string name)
    {
        lease ??= await Task.Run(()=>EngineLease.Open(name));
        return lease.FileName;
    }
}
