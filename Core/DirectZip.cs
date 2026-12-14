using System.IO.Compression;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace FraDrive.Core;

public static class DirectZip
{
    public static string Folder() => $"FraDrive-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..32];

    static async Task<JsonElement> Call(HttpClient rc,string command,object input)
    {
        using var r=await rc.PostAsJsonAsync(command,input).ConfigureAwait(false);
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
    }

    public static async Task Send(HttpClient rc,string path,string folder,IProgress<string> progress,CancellationToken cancel)
    {
        if (!Path.IsPathFullyQualified(path) || !string.Equals(Path.GetExtension(path),".zip",StringComparison.OrdinalIgnoreCase)
            || !folder.StartsWith("FraDrive-",StringComparison.Ordinal) || folder.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='-'))
            throw new InvalidDataException();
        var name=Path.GetFileName(path);
        var dest=folder+"/"+name;
        using var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024,FileOptions.Asynchronous);
        var size=source.Length;
        using(var zip=new ZipArchive(source,ZipArchiveMode.Read,true))
            if(zip.Entries.Count==0) throw new InvalidDataException();
        source.Position=0;
        cancel.ThrowIfCancellationRequested();
        var group="direct-"+Guid.NewGuid().ToString("N");
        var response=await Call(rc,"operations/copyfile",new {
            srcFs=Path.GetDirectoryName(path)!.Replace('\\','/'),srcRemote=name,
            dstFs="volume:",dstRemote=dest,_async=true,_group=group,
            _config=new { Immutable=true }
        });
        await Wait(rc,response,group,size,progress,cancel);
        progress.Report("Conferindo tamanho e MD5…");
        var check=await Call(rc,"operations/stat",new {fs="volume:",remote=dest,
            opt=new {showHash=true,hashTypes=new[]{"md5"}},_async=true});
        var result=(await Wait(rc,check,null,size,progress,cancel)).GetProperty("output");
        var item=result.GetProperty("item");
        if(item.GetProperty("Size").GetInt64()!=size) throw new IOException("size");
        var remote=item.GetProperty("Hashes").GetProperty("md5").GetString();
        progress.Report("Verificando o ZIP original…");
        var local=Convert.ToHexString(await MD5.HashDataAsync(source,cancel).ConfigureAwait(false));
        if(!string.Equals(local,remote,StringComparison.OrdinalIgnoreCase)) throw new IOException("hash");
        try {await Call(rc,"vfs/refresh",new {});}
        catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException or JsonException) {}
    }

    static async Task<JsonElement> Wait(HttpClient rc,JsonElement response,string? group,long size,IProgress<string> progress,CancellationToken cancel)
    {
        long job=response.GetProperty("jobid").GetInt64();
        int missed=0;
        while(true)
        {
            if(cancel.IsCancellationRequested)
            {
                await Call(rc,"job/stop",new {jobid=job});
                cancel.ThrowIfCancellationRequested();
            }
            await Task.Delay(1000).ConfigureAwait(false);
            JsonElement state;
            try {state=await Call(rc,"job/status",new {jobid=job});missed=0;}
            catch(Exception ex) when((ex is HttpRequestException or TaskCanceledException) && ++missed<4)
            {progress.Report("Verificando o envio…");continue;}
            if(state.GetProperty("finished").GetBoolean())
            {
                if(!state.GetProperty("success").GetBoolean()) throw new IOException("copy");
                return state;
            }
            if(group==null)continue;
            try
            {
                var stats=await Call(rc,"core/stats",new {group});
                var n=stats.GetProperty("bytes").GetInt64();
                progress.Report($"ZIP • {Math.Min(100,100d*n/size):N1}% • {stats.GetProperty("speed").GetDouble()/1048576:N1} MiB/s");
            }
            catch(Exception ex) when(ex is HttpRequestException or TaskCanceledException or KeyNotFoundException)
            {progress.Report("Enviando ZIP…");}
        }
    }
}
