using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace FraDrive;

sealed partial class MountEngine
{
    int megaDirectBusy;
    internal bool MegaDirectAvailable=>MegaProtected&&Writable&&Alive&&verified&&MegaSession!=null&&cacheLock!=null;
    MegaDirectJob DirectJournal(string profileId)
    {
        if(!MegaDirectAvailable||!Guid.TryParseExact(profileId,"N",out _))throw new InvalidOperationException("MEGA protected session required");
        return new MegaDirectJob(Path.GetDirectoryName(cacheLock!.Name)!,MegaSession!.Email,profileId,"status",(_,_)=>throw new InvalidOperationException());
    }
    internal (MegaDirectJob.TaskInfo? Pending,MegaDirectJob.TaskInfo[] History) MegaDirectStatus(string profileId)=>DirectJournal(profileId).Status();
    internal void ArchiveMegaDirectCreation(string profileId)
    {
        if(Interlocked.CompareExchange(ref megaDirectBusy,1,0)!=0)throw new IOException("MEGA direct already running");
        try{DirectJournal(profileId).ArchiveCreation();}finally{Volatile.Write(ref megaDirectBusy,0);}
    }
    internal async Task<MegaDirectJob.Result> RunMegaDirect(string profileId,string? source)
    {
        if(!MegaProtected||!Writable||!Alive||!verified||MegaSession==null||cacheLock==null||!Guid.TryParseExact(profileId,"N",out _))
            throw new InvalidOperationException("MEGA direct requires a protected mounted session");
        if(Interlocked.CompareExchange(ref megaDirectBusy,1,0)!=0)throw new IOException("MEGA direct already running");
        try{
            if(MegaTransferRestricted)throw new IOException("MEGA HTTP 509 transfer limit");
            if(await MegaTransportUncertain())throw new IOException("MEGA remount required");
            var vfs=await Call("vfs/stats");var queued=await Pending();var stats=await Stats();
            if(queued.Count!=0||queued.Errors!=0||stats.Count!=0||vfs.GetProperty("fraOpenWriters").GetInt32()!=0||vfs.GetProperty("fraOpenCache").GetInt32()!=0)
                throw new IOException("MEGA direct requires idle queue");
            var cache=Path.GetDirectoryName(cacheLock.Name)!;
            var generation=motor!.Id.ToString()+":"+motor.StartTime.ToUniversalTime().Ticks.ToString();
            async Task<JsonElement> DirectCall(string method,object args)
            {
                if(!Alive)throw new IOException("MEGA direct motor stopped");
                using var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false})
                {BaseAddress=rc.BaseAddress,Timeout=method=="backend/command"?TimeSpan.FromHours(2):TimeSpan.FromSeconds(60)};
                client.DefaultRequestHeaders.Authorization=rc.DefaultRequestHeaders.Authorization;
                using var response=await client.PostAsJsonAsync(method,args);
                if(!response.IsSuccessStatusCode)throw new IOException("MEGA direct operation unconfirmed: "+method);
                var bytes=await response.Content.ReadAsByteArrayAsync();
                return bytes.Length==0?default:JsonSerializer.Deserialize<JsonElement>(bytes);
            }
            return await new MegaDirectJob(cache,MegaSession.Email,profileId,generation,DirectCall).Run(source);
        }finally{Volatile.Write(ref megaDirectBusy,0);}
    }
}
