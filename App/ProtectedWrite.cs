using System.Text.Json;
namespace FraDrive;

sealed partial class MountEngine
{
    // Opt-in protected copies; the default route remains the recoverable queue.
    internal static volatile bool EnableProtectedStreaming=false;
    internal static bool ProtectedAvailable => File.Exists(Path.Combine(AppContext.BaseDirectory,"fdprotected.exe")) ||
        File.Exists(Path.Combine(AppContext.BaseDirectory,"fdprotected.exe.gz"));
    bool protectedMount;
    string? protectedJournal;
    internal bool ProtectedStreaming => Streaming && protectedMount;
    bool HasProtectedRecords => protectedJournal!=null && Directory.Exists(protectedJournal);
    sealed record ProtectedEntry(string Final,string State,long Expected,long Accepted,string Md5,int Pid,DateTime Updated);
    ProtectedEntry[] ProtectedEntries()
    {
        if(protectedJournal==null || !Directory.Exists(protectedJournal))return [];
        var files=Directory.EnumerateFiles(protectedJournal,"*.json").Take(4097).ToArray();
        if(files.Length>4096)throw new IOException("Too many protected journal records");
        return files.Select(path=>{
            if(new FileInfo(path).Length>65536)throw new IOException("Invalid protected journal");
            using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete);
            using var doc=JsonDocument.Parse(stream);
            var item=doc.RootElement;
            if(item.GetProperty("version").GetInt32()!=1)throw new IOException("Unsupported protected journal");
            var state=item.GetProperty("state").GetString()!;
            var expected=item.GetProperty("expected").GetInt64();
            var accepted=item.GetProperty("accepted").GetInt64();
            var md5=item.GetProperty("md5").GetString()!;
            if(accepted<0 || state is not ("writing" or "confirming" or "promoting" or "confirmed" or "failed" or "uncertain") ||
                state=="confirmed" && (expected<0 || accepted!=expected || md5.Length!=32))
                throw new IOException("Unconfirmed protected write");
            return new ProtectedEntry(item.GetProperty("final").GetString()!,state,expected,accepted,md5,
                item.GetProperty("PID").GetInt32(),item.GetProperty("updated").GetDateTime());
        }).ToArray();
    }
    bool Current(ProtectedEntry item)=>motor!=null && item.Pid==motor.Id &&
        item.Updated>=motor.StartTime.ToUniversalTime().AddSeconds(-1);
    async Task CheckProtected()
    {
        await checkGate.WaitAsync();
        try
        {
            foreach(var item in ProtectedEntries())
                if(item.State is "failed" or "uncertain" ||
                    item.State!="confirmed" && !Current(item))FailDirect();
        }
        catch {FailDirect();}
        finally {checkGate.Release();}
    }
    async Task<(int Count,string File,int Errors)> ProtectedPending()
    {
        var live=await Stats();
        var items=ProtectedEntries();
        var pending=items.Where(x=>Current(x) && (x.State is "writing" or "confirming" or "promoting")).ToArray();
        var errors=items.Count(x=>x.State is "failed" or "uncertain" || x.State!="confirmed"&&!Current(x));
        return (Math.Max(live.Count,pending.Length),pending.FirstOrDefault()?.Final??live.Name,errors);
    }
    IEnumerable<string> ProtectedRows()
    {
        foreach(var item in ProtectedEntries().OrderByDescending(x=>x.Updated).Take(20))
        {
            var status=item.State switch {
                "confirmed"=>"Confirmado • tamanho e MD5",
                "failed"=>"Incompleto • preserve a origem",
                "uncertain"=>"Resultado incerto • confira antes de repetir",
                _ when !Current(item)=>"Interrompido • preserve a origem",
                "promoting"=>"Integridade conferida • renomeando",
                "confirming"=>"Conferindo tamanho e MD5",
                _=>"Enviando com nome provisório"
            };
            yield return status+"   "+item.Final;
        }
    }
}
