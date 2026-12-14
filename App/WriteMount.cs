using System.Net.Http;
using System.Diagnostics;
using System.Net.Http.Json;
using FraDrive.Core;
namespace FraDrive;

sealed partial class MountEngine
{
    // A new in-memory config per process keeps the VFS name stable across OAuth renewals.
    async Task MountWritable(string type, string label, char letter, string cache,
        Dictionary<string,string> parameters, string bucket = "", string ca = "", int bandwidth = 0, int buffer = 16, bool readCache = false, CancellationToken ct = default)
    {
        var dav = type == "webdav";
        var full = dav && readCache;
        Root = letter + @":\";
        if (letter is < 'D' or > 'Z' || Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
        var exe = await EnginePath("rclone.exe");
        Directory.CreateDirectory(cache);
        refreshAfterRecovery = type is "webdav" or "s3" && Directory.Exists(Path.Combine(cache,"vfsMeta"));
        cacheLock = new FileStream(Path.Combine(cache,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var cfg = new ProcessStartInfo(exe) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true };
        foreach (var k in cfg.Environment.Keys.Where(k=>k.StartsWith("RCLONE_",StringComparison.OrdinalIgnoreCase)).ToArray())
            cfg.Environment.Remove(k);
        foreach (var arg in new[]{"rcd","--config","NUL","--rc-addr","127.0.0.1:0","--log-level","INFO",
            "--cache-dir",cache,"--buffer-size",buffer+"M","--timeout","25s"})
            cfg.ArgumentList.Add(arg);
        if (bandwidth>0) { cfg.ArgumentList.Add("--bwlimit"); cfg.ArgumentList.Add(bandwidth+"M"); }
        if (ca.Length>0) { cfg.ArgumentList.Add("--ca-cert"); cfg.ArgumentList.Add(ca); }
        rc.Timeout = TimeSpan.FromSeconds(35);
        try
        {
            await Launch(cfg,letter,attach:async () =>
            {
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
                using var mount=await rc.PostAsJsonAsync("mount/mount",new {
                    fs="volume:"+bucket,mountPoint=Root[..2],mountType="cmount",
                    vfsOpt=new { ReadOnly=false,CacheMode=full ? 3 : 2,CacheMaxSize=full && DiskBytes<0 ? 1L<<30 : DiskBytes,CacheMinFreeSpace=15L<<30,CacheMaxAge=AgeNs,CachePollInterval=10_000_000_000L,WriteBack=dav ? 100_000_000L : 1_000_000_000L },
                    mountOpt=new { NetworkMode=true,VolumeName=@"\\FraDrive\"+label+" "+letter }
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
