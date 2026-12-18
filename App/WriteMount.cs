using System.Net.Http;
using System.Text.Json;
using System.Diagnostics;
using System.Net.Http.Json;
using FraDrive.Core;
namespace FraDrive;

sealed partial class MountEngine
{
    internal static volatile bool EnableStreaming;
    volatile bool directFailure;
    internal bool DirectFailure => directFailure;
    void ObserveWrite(string line)
    {
        if (!Streaming || !line.Contains("ERROR : ",StringComparison.Ordinal)) return;
        if (line.Contains("seek",StringComparison.OrdinalIgnoreCase) ||
            line.Contains("storageQuotaExceeded",StringComparison.OrdinalIgnoreCase) ||
            line.Contains("insufficient storage",StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Failed to close",StringComparison.OrdinalIgnoreCase) ||
            line.Contains("WriteFileHandle: Flush",StringComparison.OrdinalIgnoreCase) ||
            line.Contains("WriteFileHandle: Close",StringComparison.OrdinalIgnoreCase) ||
            line.Contains("WriteFileHandle.Write:",StringComparison.Ordinal) ||
            line.Contains("Failed to copy",StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Failed to upload",StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Failed to flush",StringComparison.OrdinalIgnoreCase))
        {
            FailDirect();
        }
    }
    UploadRoute route = UploadRoute.Queue;
    internal bool Streaming => route == UploadRoute.Stream;
    internal string RouteText => route switch
    {
        UploadRoute.Stream when protectedMount => "Direto protegido experimental • apenas arquivos novos",
        UploadRoute.Stream => "Direto experimental • somente cópias sequenciais",
        UploadRoute.Recover => "Fila protegida • cache anterior encontrado",
        UploadRoute.ReadCache => "Fila com cache de leitura",
        UploadRoute.Unknown => "Fila • suporte ao envio direto não confirmado",
        _ => "Fila com cache de escrita"
    };

    async Task<bool?> SupportsStreaming(string fs, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            using var r = await rc.PostAsJsonAsync("operations/fsinfo", new { fs }, limit.Token);
            if (!r.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync(limit.Token));
            return UploadPolicy.PutStream(doc.RootElement);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException) { return null; }
    }

    // A new in-memory config per process keeps the VFS name stable across OAuth renewals.
    async Task MountWritable(string type, string label, char letter, string cache,
        Dictionary<string,string> parameters, string bucket = "", string ca = "", int bandwidth = 0, int buffer = 16, bool readCache = false, CancellationToken ct = default)
    {
        var dav = type == "webdav";
        var full = dav && readCache;
        bool protect=EnableProtectedStreaming && type is "drive" or "alias";
        protectedMount=protect;
        protectedJournal=Path.Combine(cache,"protected-v1");
        bool requested = EnableStreaming && (UploadPolicy.StreamingQualified || protect);
        Root = letter + @":\";
        if (letter is < 'D' or > 'Z' || Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
        bool personal = type == "onedrive" && parameters.GetValueOrDefault("drive_type") == "personal";
        var exe = await EnginePath(protect || personal ? "fdprotected.exe" : type=="s3" ? "fdqueue.exe" : "rclone.exe");
        Directory.CreateDirectory(cache);
        refreshAfterRecovery = type is "webdav" or "s3" && Directory.Exists(Path.Combine(cache,"vfsMeta"));
        cacheLock = new FileStream(Path.Combine(cache,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var cfg = new ProcessStartInfo(exe) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true };
        foreach (var k in cfg.Environment.Keys.Where(k=>k.StartsWith("RCLONE_",StringComparison.OrdinalIgnoreCase)).ToArray())
            cfg.Environment.Remove(k);
        foreach (var arg in new[]{"rcd","--config","NUL","--rc-addr","127.0.0.1:0","--log-level","INFO",
            "--cache-dir",cache,"--temp-dir",cache,"--buffer-size",buffer+"M","--timeout","25s"})
            cfg.ArgumentList.Add(arg);
        if (bandwidth>0) { cfg.ArgumentList.Add("--bwlimit"); cfg.ArgumentList.Add(bandwidth+"M"); }
        if (ca.Length>0) { cfg.ArgumentList.Add("--ca-cert"); cfg.ArgumentList.Add(ca); }
        rc.Timeout = TimeSpan.FromSeconds(35);
        try
        {
            await Launch(cfg,letter,attach:async () =>
            {
                UploadPolicy.ConfigureWrite(type, parameters);
                if (type == "drive" && requested) parameters.TryAdd("chunk_size","32Mi");
                if (type == "s3" && requested)
                {
                    // 10,000 parts at 32 MiB cover the planned 210 GB case.
                    parameters["chunk_size"]="32Mi";
                    parameters["upload_concurrency"]="2";
                }
                using var setup=await rc.PostAsJsonAsync("config/create",
                    new { name="volume", type, parameters, opt=new { nonInteractive=true, obscure=dav, noObscure=!dav } },ct);
                setup.EnsureSuccessStatusCode();
                if (dav)
                {
                    // Validate the same remote before exposing the drive or replaying pending writes.
                    using var request = new HttpRequestMessage(HttpMethod.Post,"operations/list")
                    {
                        Content = JsonContent.Create(new { fs="volume:",remote="",opt=new { noModTime=true,noMimeType=true } })
                    };
                    using var response = await rc.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
                    if (!response.IsSuccessStatusCode)
                    {
                        var failure = await response.Content.ReadAsStringAsync(ct);
                        if (System.Text.RegularExpressions.Regex.IsMatch(failure,@"\b(401|403)\b"))
                            throw new UnauthorizedAccessException();
                        throw new HttpRequestException();
                    }
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(35));
                    await response.Content.CopyToAsync(Stream.Null,timeout.Token);
                }
                ct.ThrowIfCancellationRequested();
                if (Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
                bool existing = !full && await Task.Run(() => UploadPolicy.HasFiles(cache), ct);
                bool? supported = requested && !full && !existing
                    ? await SupportsStreaming("volume:"+bucket, ct) : null;
                route = UploadPolicy.Select(requested, full, existing, supported);
                if(protect && requested && !full && !existing && supported==true)route=UploadRoute.Stream;
                if(Streaming && type is "drive" or "s3") verifyFs="volume:"+bucket;
                ct.ThrowIfCancellationRequested();
                if (Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
                using var mount=await rc.PostAsJsonAsync("mount/mount",new {
                    fs="volume:"+bucket,mountPoint=Root[..2],mountType="cmount",
                    vfsOpt=new { FraProtect=protect && Streaming,FraJournalDir=protectedJournal??"",ReadOnly=false,WriteWait=Streaming ? 20_000_000_000L : 1_000_000_000L,CacheMode=UploadPolicy.Mode(route),CacheMaxSize=full && DiskBytes<0 ? 1L<<30 : DiskBytes,CacheMinFreeSpace=15L<<30,CacheMaxAge=AgeNs,CachePollInterval=5_000_000_000L,WriteBack=dav ? 100_000_000L : 500_000_000L },
                    mountOpt=new { NetworkMode=true,DirectIO=Streaming,AttrTimeout=Streaming ? 0L : 1_000_000_000L,VolumeName=@"\\FraDrive\"+label+" "+letter }
                });
                mount.EnsureSuccessStatusCode();
            });
        }
        finally { parameters.Clear(); }
    }

    internal string? GoogleRenewal {get;private set;}
    public async Task<string> StartGoogleWrite(string client,string? identity,char letter,int bandwidth,int buffer,string? refresh=null)
    {
        var (actual,grant)=await GoogleWrite.Authorize(client,identity,refresh);
        try
        {
            using var token=System.Text.Json.JsonDocument.Parse(grant["token"]);
            GoogleRenewal=token.RootElement.GetProperty("refresh_token").GetString();
            await MountWritable("drive","Google Drive",letter,
                WriteCache.DirectoryFor("drive",actual,grant["client_id"],"full-root-v1"),
                grant,bandwidth:bandwidth,buffer:buffer);
            return actual;
        }
        finally {grant.Clear();}
    }
}
