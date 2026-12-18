using System.Net.Http.Json;
using System.Text.Json;
namespace FraDrive;

sealed partial class MountEngine
{
    string? verifyFs;
    readonly HashSet<string> inspected=new();
    readonly Dictionary<string,int> retries=new();
    int alerted;
    internal bool TakeWarning()=>DirectFailure && Interlocked.Exchange(ref alerted,1)==0;
    internal string Warning=>Root[..2]+" Envio sem confirmação. Preserve o original e confira a nuvem, a cota e a conexão.";
    void FailDirect()
    {
        directFailure=true;
        EnableStreaming=false;
    }

    readonly SemaphoreSlim checkGate=new(1,1);
    bool uncheckedItems;
    // A final check must not race the dashboard poll. A stream may report size=-1.
    internal async Task CheckDestination()
    {
        if(ProtectedStreaming){await CheckProtected();return;}
        if(!Streaming || verifyFs==null || DirectFailure)return;
        await checkGate.WaitAsync();
        try { await InspectHistory(); }
        finally { checkGate.Release(); }
    }
    async Task InspectHistory()
    {
        uncheckedItems=false;
        try
        {
            var history=(await Call("core/transferred")).GetProperty("transferred");
            if(history.ValueKind==JsonValueKind.Null){if(retries.Count!=0)FailDirect();return;}
            var active=new HashSet<string>();
            int budget=4;
            foreach(var item in history.EnumerateArray())
            {
                if(!item.TryGetProperty("dstFs",out var fs) || fs.GetString()!=verifyFs ||
                    item.TryGetProperty("checked",out var check) && check.ValueKind==JsonValueKind.True)continue;
                string key=item.GetRawText();
                active.Add(key);
                if(inspected.Contains(key))continue;
                if(!item.TryGetProperty("error",out var error) || !string.IsNullOrEmpty(error.GetString()))
                { FailDirect();return; }
                if(budget--<=0){uncheckedItems=true;continue;}
                var bytes=item.GetProperty("bytes").GetInt64();
                var size=item.GetProperty("size").GetInt64();
                var name=item.GetProperty("name").GetString();
                bool ok=false;
                try
                {
                    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(6));
                    using var response=await rc.PostAsJsonAsync("operations/stat",
                        new {fs=verifyFs,remote=name},timeout.Token);
                    if(response.IsSuccessStatusCode)
                    {
                        var result=await response.Content.ReadFromJsonAsync<JsonElement>(timeout.Token);
                        var file=result.GetProperty("item");
                        ok=FraDrive.Core.UploadPolicy.Completed(bytes,size,file.GetProperty("Size").GetInt64()) &&
                            !file.GetProperty("IsDir").GetBoolean();
                    }
                }
                catch(Exception ex) when(ex is System.Net.Http.HttpRequestException or OperationCanceledException
                    or JsonException or InvalidOperationException or KeyNotFoundException or IOException) {}
                if(ok){inspected.Add(key);retries.Remove(key);}
                else if((retries[key]=retries.GetValueOrDefault(key)+1)>=3){FailDirect();return;}
            }
            if(retries.Keys.Any(k=>!active.Contains(k)))FailDirect();
            inspected.IntersectWith(active);
        }
        catch { FailDirect(); }
    }
}
