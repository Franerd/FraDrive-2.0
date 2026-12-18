using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FraDrive;

// Prototype for an explicit, finished local file. It never writes a data spool.
// One durable job per mounted account. The normal VFS queue remains unchanged.
internal sealed class MegaDirectJob(string cache,string user,string profileId,string motorGeneration,Func<string,object,Task<JsonElement>> call)
{
    internal const long Limit=4L<<30; // QA gate; increase only after qualification.
    static readonly StringComparison Ord=StringComparison.Ordinal;
    record Job(Guid Key,string Account,string Profile,string Source,string Name,long Size,string Sha,long LastWriteTicks,
        string Phase,string? ParentID=null,string? Attempt=null,string? ID=null);
    record Receipt(string Target,string Temp,string ParentID,string ID,string SHA,string State,long Size,
        bool TemporaryConfirmed,bool FinalConfirmed,string SourceSHA,bool PreCommitSafe,string OldID,string Backup);
    internal sealed record Result(string Folder,string File,string ID,string Sha,long Size);
    string DirectoryPath=>Path.Combine(cache,"direct-v1");
    string Journal=>Path.Combine(DirectoryPath,"job.json");
    string Account=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.Trim().ToLowerInvariant())));
    static string Folder(Job j)=>"FraDrive-Envio-MEGA-"+j.Key.ToString("N");
    static string Target(Job j)=>Folder(j)+"/"+j.Name;
    static bool Hex(string? s)=>s?.Length==64&&s.All(Uri.IsHexDigit);
    static bool Id(string? s)=>s?.Length==8&&s.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'||c=='-');
    static string Digest(Stream s)=>Convert.ToHexString(SHA256.HashData(s));
    static void SafeSource(string p)
    {
        if(!Path.IsPathFullyQualified(p)||p.StartsWith(@"\\",Ord)||new DriveInfo(Path.GetPathRoot(p)!).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new InvalidDataException("MEGA direct requires a local file");
        var leaf=Path.GetFileName(p);
        if(string.IsNullOrWhiteSpace(leaf)||leaf.StartsWith(".fradrive-",StringComparison.OrdinalIgnoreCase)||leaf.EndsWith('.')||leaf.EndsWith(' ')||
           Encoding.UTF8.GetByteCount(leaf)>220||leaf.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            throw new InvalidDataException("MEGA direct filename");
        for(string? part=p;part!=null;part=Path.GetDirectoryName(part))
            if(File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("MEGA direct reparse point");
        if(File.GetAttributes(p).HasFlag(FileAttributes.Directory))throw new InvalidDataException("MEGA direct file required");
    }
    static FileStream LockSource(string p)
    {
        SafeSource(p);
        // Block changes/deletion while both the host and motor reopen the source.
        return new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.Read,1<<20,FileOptions.SequentialScan);
    }
    void Save(Job j)
    {
        var tmp=Journal+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){JsonSerializer.Serialize(f,j);f.Flush(true);}
            File.Move(tmp,Journal,true);
        }finally{File.Delete(tmp);}
    }
    Job Read(string? path=null)
    {
        if(new FileInfo(path??Journal).Length>65536)throw new InvalidDataException("MEGA direct journal");
        var j=JsonSerializer.Deserialize<Job>(File.ReadAllText(path??Journal))??throw new InvalidDataException("MEGA direct journal");
        if(j.Key==Guid.Empty||j.Account!=Account||j.Profile!=profileId||!Path.IsPathFullyQualified(j.Source)||j.Name!=Path.GetFileName(j.Source)||
            j.Size<1||j.Size>Limit||!Hex(j.Sha)||j.Phase is not ("creating" or "ready" or "attempting" or "confirmed")||
            j.Phase!="creating"&&!Id(j.ParentID)||j.Phase is "attempting" or "confirmed"&&string.IsNullOrEmpty(j.Attempt)||
            j.Phase=="confirmed"&&!Id(j.ID))
            throw new InvalidDataException("MEGA direct job identity");
        return j;
    }
    internal sealed record TaskInfo(string Folder,string Name,string Phase,long Size,string Sha,string? ID);
    TaskInfo Info(Job j)=>new(Folder(j),j.Name,j.Phase,j.Size,j.Sha,j.ID);
    internal (TaskInfo? Pending,TaskInfo[] History) Status()
    {
        if(!Directory.Exists(DirectoryPath))return (null,[]);
        return (File.Exists(Journal)?Info(Read()):null,
            Directory.EnumerateFiles(DirectoryPath,"completed-*.json").OrderByDescending(File.GetLastWriteTimeUtc)
            .Take(100).Select(p=>{var j=Read(p);if(j.Phase!="confirmed"||Path.GetFileName(p)!="completed-"+j.Key.ToString("N")+".json")throw new InvalidDataException("MEGA completed identity");return Info(j);})
            .Concat(Directory.EnumerateFiles(DirectoryPath,"uncertain-*.json").OrderByDescending(File.GetLastWriteTimeUtc).Take(100)
            .Select(p=>{var j=Read(p);if(j.Phase!="creating"||Path.GetFileName(p)!="uncertain-"+j.Key.ToString("N")+".json")throw new InvalidDataException("MEGA archived identity");return Info(j) with{Phase="creation-uncertain"};})).ToArray());
    }
    void Archive(Job j,string kind)
    {
        File.Move(Journal,Path.Combine(DirectoryPath,kind+"-"+j.Key.ToString("N")+".json"),false);
    }
    internal void ArchiveCreation()
    {
        using var gate=new FileStream(Path.Combine(DirectoryPath,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var j=Read();
        if(j.Phase!="creating"||j.ParentID!=null||j.Attempt!=null||j.ID!=null||File.Exists(ReceiptPath(j)))
            throw new InvalidOperationException("MEGA only an unattempted creation may be archived");
        Archive(j,"uncertain");
    }
    string ReceiptPath(Job j)=>Path.Combine(cache,"mega-protected-v1",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user+"\0"+Target(j)))).ToLowerInvariant()+".json");
    Receipt? ReadReceipt(Job j)
    {
        var p=ReceiptPath(j);if(!File.Exists(p))return null;
        if(new FileInfo(p).Length>65536)throw new InvalidDataException("MEGA direct receipt");
        var r=JsonSerializer.Deserialize<Receipt>(File.ReadAllText(p))??throw new InvalidDataException("MEGA direct receipt");
        if(r.Target!=Target(j)||r.ParentID!=j.ParentID||r.Size!=j.Size||!string.Equals(r.SourceSHA,j.Sha,StringComparison.OrdinalIgnoreCase)||
           !r.Temp.StartsWith(Folder(j)+"/.fradrive-incomplete-",Ord)||r.Temp.LastIndexOf('/')!=Folder(j).Length||
           !string.IsNullOrEmpty(r.OldID)||!string.IsNullOrEmpty(r.Backup)||
           r.State is not ("uploading" or "finishing" or "verified" or "promoting" or "confirmed")||
           r.State!="uploading"&&!string.Equals(r.SHA,j.Sha,StringComparison.OrdinalIgnoreCase)||
           r.State is "verified" or "promoting" or "confirmed"&&(!r.TemporaryConfirmed||!Id(r.ID)))
            throw new InvalidDataException("MEGA direct receipt mismatch");
        return r;
    }
    async Task<JsonElement[]> List(string folder)=>(await call("operations/list",new{fs="lab:",remote=folder})).GetProperty("list").EnumerateArray().ToArray();
    static string Name(JsonElement x)=>x.GetProperty("Name").GetString()!;
    static string RemoteId(JsonElement x)=>x.GetProperty("ID").GetString()!;
    static bool IsDir(JsonElement x)=>x.GetProperty("IsDir").GetBoolean();
    static bool Exact(JsonElement x,string name,string id,long size)=>!IsDir(x)&&Name(x)==name&&RemoteId(x)==id&&x.GetProperty("Size").GetInt64()==size;
    async Task<string?> FolderId(Job j)
    {
        var rows=(await List("")).Where(x=>Name(x)==Folder(j)).ToArray();
        if(rows.Length==0)return null;
        if(rows.Length!=1||!IsDir(rows[0])||!Id(RemoteId(rows[0])))throw new IOException("MEGA direct destination conflict");
        return RemoteId(rows[0]);
    }
    // For a previously attempted upload, require a durable receipt and a safe
    // shape of the isolated destination. Never start a second upload when an
    // acknowledgement is ambiguous, and never replace an existing file.
    static void CheckShape(Job j,Receipt? r,JsonElement[] rows)
    {
        if(r==null){if(rows.Length!=0)throw new IOException("MEGA direct unexpected remote objects");return;}
        if(r.State=="uploading"){
            if(!r.PreCommitSafe||r.TemporaryConfirmed||r.FinalConfirmed||!string.IsNullOrEmpty(r.ID)||!string.IsNullOrEmpty(r.SHA)||rows.Length!=0)
                throw new IOException("MEGA direct upload state uncertain");
            return;
        }
        if(r.PreCommitSafe||rows.Length!=1)throw new IOException("MEGA direct pending remote identity");
        var row=rows[0];var temp=Path.GetFileName(r.Temp);
        if(r.State=="finishing"){
            if(r.TemporaryConfirmed||r.FinalConfirmed||!string.IsNullOrEmpty(r.ID)||IsDir(row)||Name(row)!=temp||!Id(RemoteId(row))||row.GetProperty("Size").GetInt64()!=j.Size)
                throw new IOException("MEGA direct Finish uncertain");
            return;
        }
        if(r.State=="confirmed"){
            if(!r.FinalConfirmed||!Exact(row,j.Name,r.ID,j.Size))throw new IOException("MEGA direct final changed");
            return;
        }
        if(r.FinalConfirmed||!(Exact(row,temp,r.ID,j.Size)||r.State=="promoting"&&Exact(row,j.Name,r.ID,j.Size)))
            throw new IOException("MEGA direct promotion uncertain");
    }
    internal async Task<Result> Run(string? source)
    {
        Directory.CreateDirectory(DirectoryPath);
        using var gate=new FileStream(Path.Combine(DirectoryPath,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        Job j;FileStream input;
        if(source!=null){
            if(File.Exists(Journal)){var old=Read();if(old.Phase!="confirmed")throw new IOException("MEGA direct job already exists; resume only");Archive(old,"completed");}
            var full=Path.GetFullPath(source);
            input=LockSource(full);
            try{
                if(input.Length<1||input.Length>Limit)throw new InvalidDataException("MEGA direct prototype limit");
                j=new Job(Guid.NewGuid(),Account,profileId,full,Path.GetFileName(full),input.Length,Digest(input),File.GetLastWriteTimeUtc(full).Ticks,"creating");
                Save(j);
            }catch{input.Dispose();throw;}
        }else{
            j=Read();input=LockSource(j.Source);
        }
        using(input){
            input.Position=0;
            if(input.Length!=j.Size||File.GetLastWriteTimeUtc(j.Source).Ticks!=j.LastWriteTicks||!string.Equals(Digest(input),j.Sha,StringComparison.OrdinalIgnoreCase))
                throw new IOException("MEGA direct source changed; preserve journal");
            var parent=await FolderId(j);
            if(j.Phase=="creating"){
                var created=await call("backend/command",new{fs="lab:",command="fra-direct-mkdir",arg=new[]{Folder(j)}});
                var id=created.GetProperty("result").GetProperty("id").GetString();
                parent=await FolderId(j);
                if(!Id(id)||parent!=id||(await List(Folder(j))).Length!=0)throw new IOException("MEGA direct folder creation not confirmed");
                j=j with{ParentID=parent,Phase="ready"};Save(j);
            }
            if(parent!=j.ParentID)throw new IOException("MEGA direct folder identity changed");
            var receipt=ReadReceipt(j);var rows=await List(Folder(j));CheckShape(j,receipt,rows);
            if(j.Phase=="confirmed"&&(receipt?.State!="confirmed"||receipt.ID!=j.ID))
                throw new IOException("MEGA direct saved completion changed");
            if(receipt?.State=="confirmed"){
                if(j.Phase!="attempting"&&j.Phase!="confirmed")throw new IOException("MEGA direct unexpected receipt");
                j=j with{Phase="confirmed",ID=receipt.ID};Save(j);
                return new(Folder(j),j.Name,receipt.ID,j.Sha,j.Size);
            }
            if(j.Phase=="attempting"){
                if(j.Attempt==motorGeneration)throw new IOException("MEGA direct remount before recovery");
                if(receipt==null)throw new IOException("MEGA direct attempt has no durable receipt");
            }else if(receipt!=null)throw new IOException("MEGA direct unexpected prior receipt");
            j=j with{Phase="attempting",Attempt=motorGeneration};Save(j);
            await call("backend/command",new{fs="lab:",command="fra-direct-upload",arg=new[]{Folder(j),j.ParentID!,Path.GetDirectoryName(j.Source)!,j.Name,j.Sha,j.Size.ToString(System.Globalization.CultureInfo.InvariantCulture)}});
            if(await FolderId(j)!=j.ParentID)throw new IOException("MEGA direct folder identity changed");
            receipt=ReadReceipt(j);rows=await List(Folder(j));CheckShape(j,receipt,rows);
            if(receipt?.State!="confirmed"||!receipt.FinalConfirmed||!receipt.TemporaryConfirmed)
                throw new IOException("MEGA direct success without confirmation");
            j=j with{Phase="confirmed",ID=receipt.ID};Save(j);
            return new(Folder(j),j.Name,receipt.ID,j.Sha,j.Size);
        }
    }
}
