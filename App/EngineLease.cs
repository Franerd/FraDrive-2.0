using System.IO.Compression;
using System.Security.Cryptography;
using FraDrive.Core;

namespace FraDrive;

internal sealed class EngineLease : IDisposable
{
    internal static readonly Dictionary<string,string> Hashes = new()
    {
        ["rclone.exe"]=EngineChecks.WindowsX64Hash,
        ["fdqueue.exe"]="FF0F3D2ADFE1614412333AA4A3D0ECE0224F12CBCD224DF28B26491091C198A5",
        ["MegaMotor.exe"]="7DD6739A237D930C45455B3B419CD4921649B01BC3064DCA7C6D2918812511E8",
        ["fdprotected.exe"]="BFD8F3F44694858D95EE8574721479F38B7D5F69C174F7737A8E5EC6C0B4BE15",
        ["fdnames.exe"]="093EBA7E76C7309332B1A7ADBB40D9A5569FADC59BB00F21ECFE606A6D394A40",
        ["tera.exe"]="01595DD5F971772070D7D007F6A3B9D30EE66F9660ADCDECAC9F4FE1BC765E07",
        ["TeraMotor.exe"]="A005BC466505AFE8B2E834F0148C9FD3A0901E92E5B6081A047BE02FA8A176CD",
        ["TeraDirect.exe"]="E82C96118BA9AFB9100E5363F2EE3B67270D0428BB55C0C8332D7A766D9A5D1C"
    };
    static readonly string RuntimeDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FraDrive2","Engines");
    static readonly Dictionary<string,EngineLease> active=new();
    readonly FileStream guard;
    readonly string name;
    readonly bool temporary;
    int users;
    internal string FileName => guard.Name;
    internal string EngineName => name;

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
        if (lease != null && lease.EngineName != name)
        {
            if (Alive) throw new InvalidOperationException("Motor em uso");
            lease.Dispose(); lease=null;
        }
        lease ??= await Task.Run(()=>EngineLease.Open(name));
        return lease.FileName;
    }
}
