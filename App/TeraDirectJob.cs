using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FraDrive;

internal sealed class TeraRecoveryException(string detail):IOException(detail);

// One explicit local-source job per mounted account. No data spool and no
// automatic fallback to a second upload after an uncertain remote operation.
internal sealed class TeraDirectJob(string directory,string motor,string cookie,string account,int rate=0)
{
    const string Temporary=".fradrive-incomplete";
    internal const long Limit=4L<<30;
    sealed record Identity(string Id,long Size,string RawHash,string DecodedHash);
    sealed record Job(Guid Key,string Account,string Source,string Name,long Size,string Sha256,string Blocks,
        string State,Identity? Object=null,string? TaskId=null);
    string Journal=>Path.Combine(directory,"job.json");
    internal bool Pending=>File.Exists(Journal);
    static string Folder(Job j)=>"FraDrive-Envio-"+j.Key.ToString("N");

    static void SafeSource(string path)
    {
        if(!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\",StringComparison.Ordinal) ||
           new DriveInfo(Path.GetPathRoot(path)!).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new InvalidOperationException("Local source required");
        var name=Path.GetFileName(path);
        if(name==Temporary || name.Length==0 || Encoding.UTF8.GetByteCount(name)>220 ||
           name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || name.EndsWith('.') || name.EndsWith(' '))
            throw new InvalidOperationException("Invalid filename");
        for(string? current=path;current!=null;current=Path.GetDirectoryName(current))
            if(File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))throw new InvalidOperationException("Reparse point");
    }
    static async Task<(string Sha,string Blocks)> Digests(Stream input,CancellationToken ct)
    {
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var blocks=new List<string>();
        byte[] buf=new byte[4<<20]; input.Position=0;
        while(true)
        {
            int n=await input.ReadAtLeastAsync(buf,buf.Length,false,ct);
            if(n==0)break;
            sha.AppendData(buf,0,n);
            blocks.Add(Convert.ToHexString(MD5.HashData(buf.AsSpan(0,n))).ToLowerInvariant());
        }
        if(blocks.Count is <1 or >1024)throw new InvalidDataException("Block count");
        string hash=blocks.Count==1?blocks[0]:Convert.ToHexString(MD5.HashData(JsonSerializer.SerializeToUtf8Bytes(blocks))).ToLowerInvariant();
        return (Convert.ToHexString(sha.GetHashAndReset()),hash);
    }
    void Save(Job j)
    {
        string stage=Journal+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            using(var f=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                JsonSerializer.Serialize(f,j);f.Flush(true);
            }
            File.Move(stage,Journal,true);
        }
        finally {if(File.Exists(stage))File.Delete(stage);}
    }
    Job Read(string path)
    {
        if(new FileInfo(path).Length>65536)throw new InvalidDataException("Journal");
        var j=JsonSerializer.Deserialize<Job>(File.ReadAllText(path))??throw new InvalidDataException();
        if(j.Key==Guid.Empty || j.Account!=account || j.Size<=0 || j.Size>Limit ||
           j.Name!=Path.GetFileName(j.Source) || j.Sha256.Length!=64 || j.Blocks.Length!=32 ||
           j.State is not ("creating" or "ready" or "uploading" or "verified" or "submitting" or "submitted" or "confirmed"))
            throw new InvalidDataException("Journal state");
        if(j.State is "verified" or "submitting" or "submitted" or "confirmed")
            if(j.Object==null || !Matches(j,j.Object))throw new InvalidDataException("Journal identity");
        if(j.State=="submitted" && (!long.TryParse(j.TaskId,NumberStyles.None,CultureInfo.InvariantCulture,out var task)||task<0))
            throw new InvalidDataException("Journal task");
        return j;
    }
    async Task<string> Cli(CancellationToken ct,params string[] args)
    {
        ct.ThrowIfCancellationRequested();
        var p=new ProcessStartInfo(motor){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        foreach(var key in p.Environment.Keys.Where(k=>k.StartsWith("RCLONE_",StringComparison.OrdinalIgnoreCase)).ToArray())p.Environment.Remove(key);
        p.Environment["RCLONE_CONFIG_LAB_TYPE"]="terabox";
        p.Environment["RCLONE_CONFIG_LAB_DOMAIN"]="https://www.terabox.com";
        p.Environment["RCLONE_CONFIG_LAB_COOKIE"]=cookie;
        foreach(var arg in args.Concat(["--config","NUL","--retries","1","--timeout","25s"]))p.ArgumentList.Add(arg);
        if(args[0]=="copyto")
        {
            string scratch=Path.Combine(directory,"scratch");Directory.CreateDirectory(scratch);
            p.Environment["TEMP"]=p.Environment["TMP"]=scratch;
            p.ArgumentList.Add("--temp-dir");p.ArgumentList.Add(scratch);
            p.ArgumentList.Add("--cache-dir");p.ArgumentList.Add(scratch);
            if(rate>0){p.ArgumentList.Add("--bwlimit");p.ArgumentList.Add(rate+"M");}
        }
        using var proc=Process.Start(p)??throw new IOException("Motor");
        p.Environment.Clear();
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(args[0]=="copyto"?TimeSpan.FromHours(2):TimeSpan.FromMinutes(2));
        var std=proc.StandardOutput.ReadToEndAsync();var err=proc.StandardError.ReadToEndAsync();
        try
        {
            await proc.WaitForExitAsync(limit.Token);
            var result=await std;await err;
            if(proc.ExitCode!=0 || result.Length>1_048_576)throw new IOException("TeraBox command unconfirmed: "+args[0]);
            return result;
        }
        finally
        {
            if(!proc.HasExited){proc.Kill(true);await proc.WaitForExitAsync();}
        }
    }
    internal sealed record Suspended(Guid Key,string Name,string Folder);
    IEnumerable<(string Path,Job Job)> SuspendedRecords()
    {
        if(!Directory.Exists(directory))yield break;
        var paths=Directory.GetFiles(directory,"suspended-*.json");
        if(paths.Length>128)throw new IOException("Too many suspended jobs");
        foreach(var path in paths)
        {
            var j=Read(path);
            if(Path.GetFileName(path)!="suspended-"+j.Key.ToString("N")+".json")throw new InvalidDataException("Suspended identity");
            yield return(path,j);
        }
    }
    FileStream LockJournal()
    {
        Directory.CreateDirectory(directory);
        return new FileStream(Path.Combine(directory,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }
    internal Suspended[] ListSuspended()
    {
        using var guard=LockJournal();
        return SuspendedRecords().Select(x=>new Suspended(x.Job.Key,x.Job.Name,Folder(x.Job))).ToArray();
    }
    internal Suspended Suspend()
    {
        using var guard=LockJournal();
        var j=Read(Journal);
        if(SuspendedRecords().Count()>=128)throw new IOException("Suspended limit");
        File.Move(Journal,Path.Combine(directory,"suspended-"+j.Key.ToString("N")+".json"),false);
        return new(j.Key,j.Name,Folder(j));
    }
    internal void Restore(Guid key)
    {
        using var guard=LockJournal();
        if(Pending)throw new InvalidOperationException("Active job");
        var item=SuspendedRecords().Single(x=>x.Job.Key==key);
        File.Move(item.Path,Journal,false);
    }
    static bool Matches(Job j,Identity id)=>id.Id.Length>0 && id.Size==j.Size &&
        (string.Equals(id.RawHash,j.Blocks,StringComparison.OrdinalIgnoreCase)||string.Equals(id.DecodedHash,j.Blocks,StringComparison.OrdinalIgnoreCase));
    async Task<JsonElement[]> Entries(Job j,CancellationToken ct)=>
        JsonSerializer.Deserialize<JsonElement[]>(await Cli(ct,"lsjson","lab:"+Folder(j)))??throw new IOException("List");
    async Task<Identity> Stat(Job j,string name,CancellationToken ct)
    {
        var e=JsonSerializer.Deserialize<JsonElement>(await Cli(ct,"backend","fra-stat","lab:"+Folder(j),name));
        return new(e.GetProperty("id").GetString()!,e.GetProperty("size").GetInt64(),e.GetProperty("rawHash").GetString()!,e.GetProperty("decodedHash").GetString()!);
    }
    async Task<Identity> RequireSingle(Job j,string name,CancellationToken ct,bool same)
    {
        var rows=await Entries(j,ct);
        if(rows.Length!=1 || rows[0].GetProperty("IsDir").GetBoolean() || rows[0].GetProperty("Path").GetString()!=name)
            throw new IOException("Unexpected remote names");
        var obj=await Stat(j,name,ct);
        if(!Matches(j,obj) || same && obj!=j.Object)throw new IOException("Remote identity mismatch");
        return obj;
    }

    // Called again after cancellation/restart. Acknowledged tasks are queried;
    // a lost acknowledgement is NEVER resubmitted, even if the temporary remains.
    internal async Task<string> Run(string? selected,Action<string> report,CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        using var guard=new FileStream(Path.Combine(directory,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        bool existing=Pending;
        if(existing && selected!=null || !existing && selected==null)throw new InvalidOperationException("Resume existing job first");
        var j=existing?Read(Journal):null;
        string path=Path.GetFullPath(j?.Source??selected!);
        SafeSource(path);
        using var input=File.OpenRead(path);
        if(input.Length<=0 || input.Length>Limit)throw new InvalidOperationException("Size outside 1 byte to 4 GiB");
        report("Conferindo a origem...");
        var digest=await Digests(input,ct);
        if(j!=null && (input.Length!=j.Size || digest.Sha!=j.Sha256 || digest.Blocks!=j.Blocks))throw new IOException("Source changed");
        if(j==null)
        {
            if(SuspendedRecords().Any(x=>x.Job.Size==input.Length && x.Job.Sha256==digest.Sha))
                throw new TeraRecoveryException("Este conteúdo já tem um envio suspenso. Retome a pendência antes de enviar outra cópia.");
            j=new(Guid.NewGuid(),account,path,Path.GetFileName(path),input.Length,digest.Sha,digest.Blocks,"creating");
            Save(j);
        }
        string remote="lab:"+Folder(j);
        if(j.State=="creating")
        {
            await Cli(ct,"mkdir",remote);
            if((await Entries(j,ct)).Length!=0)throw new IOException("New folder not empty");
            j=j with{State="ready"};Save(j);
        }
        if(j.State=="ready")
        {
            if((await Entries(j,ct)).Length!=0)throw new IOException("Destination changed");
            if(await FreeQuota(ct)<j.Size)throw new IOException("Insufficient free quota");
            j=j with{State="uploading"};Save(j);
            report("Enviando da origem, sem cache integral...");
            await Cli(ct,"copyto",j.Source,remote+"/"+Temporary,"--immutable");
        }
        if(j.State=="uploading")
        {
            // A matching unique temporary may be reconciled after a lost response.
            // Absence or ambiguity is not permission to upload again.
            Identity obj;
            try {obj=await RequireSingle(j,Temporary,ct,false);}
            catch(IOException){throw new TeraRecoveryException("Temporário ausente ou divergente. Não reenviar automaticamente. Suspenda ou retome depois.");}
            j=j with{Object=obj,State="verified"};Save(j);
        }
        if(j.State=="verified")
        {
            await RequireSingle(j,Temporary,ct,true);
            j=j with{State="submitting"};Save(j);
            var ack=JsonSerializer.Deserialize<JsonElement>(await Cli(ct,"backend","fra-submit",remote,Temporary,j.Name,
                j.Object!.Id,j.Size.ToString(CultureInfo.InvariantCulture),j.Blocks));
            if(!ack.GetProperty("accepted").GetBoolean() ||
               !long.TryParse(ack.GetProperty("taskId").GetString(),NumberStyles.None,CultureInfo.InvariantCulture,out var id) || id<0)
                throw new IOException("Invalid acknowledgement");
            j=j with{State="submitted",TaskId=id.ToString(CultureInfo.InvariantCulture)};Save(j);
            report("Promocao aceita; confirmacao pendente.");
            ct.ThrowIfCancellationRequested();
        }
        if(j.State=="submitted" && j.TaskId!="0")
        {
            var until=DateTime.UtcNow.AddMinutes(2);
            while(true)
            {
                ct.ThrowIfCancellationRequested();
                string? status;
                try {status=JsonSerializer.Deserialize<JsonElement>(await Cli(ct,"backend","fra-task",remote,j.TaskId!)).GetProperty("status").GetString();}
                catch(Exception e) when(!ct.IsCancellationRequested && e is IOException or JsonException or OperationCanceledException)
                {report("Consulta indisponível; conferindo identidade final.");break;}
                report("Tarefa remota: "+status);
                if(status=="success")break;
                // An expired or failed task can be reconciled only by exact final identity.
                if(status!="running"){report("Tarefa sem confirmação; conferindo identidade final.");break;}
                if(DateTime.UtcNow>=until)throw new TeraRecoveryException("Promoção ainda pendente. Retome mais tarde.");
                await Task.Delay(1000,ct);
            }
        }
        if(j.State is not ("submitted" or "submitting" or "confirmed"))throw new IOException("Unconfirmed job");
        // Exact final identity is also the safe reconciliation in the no-task-id gap.
        try {await RequireSingle(j,j.Name,ct,true);}
        catch(IOException){throw new TeraRecoveryException("Promoção sem confirmação. Preserve os objetos; retome mais tarde ou suspenda o acompanhamento.");}
        j=j with{State="confirmed"};Save(j);
        File.Move(Journal,Path.Combine(directory,"confirmed-"+j.Key.ToString("N")+".json"),false);
        report("Arquivo confirmado por tamanho e checksum de blocos.");
        return Folder(j)+"/"+j.Name;
    }

    async Task<long> FreeQuota(CancellationToken ct)
    {
        using var http=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler{AllowAutoRedirect=false,UseProxy=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(25)};
        http.DefaultRequestHeaders.Add("Cookie",cookie);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        using var response=await http.GetAsync("https://www.terabox.com/api/quota?checkexpire=1&checkfree=1&app_id=250528&channel=dubox&clienttype=0",ct);
        response.EnsureSuccessStatusCode();
        using var json=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var q=json.RootElement;
        long total=q.GetProperty("total").GetInt64(),used=q.GetProperty("used").GetInt64();
        if(q.GetProperty("errno").GetInt32()!=0 || total<=0 || used<0 || used>total)throw new IOException("Unknown quota");
        return total-used;
    }
}
