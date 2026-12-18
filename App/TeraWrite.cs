using System.Diagnostics;
using System.Text.Json;
using FraDrive.Core;

namespace FraDrive;

sealed class UnknownTeraAccountException : IOException { }

sealed partial class MountEngine
{

    static async Task<string> IdentifyTera(ProcessStartInfo cfg,CancellationToken ct)
    {
        // Identify the authenticated account without creating an object in the user's root.
        using var http=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler{
            AllowAutoRedirect=false,UseCookies=false,UseProxy=false}){Timeout=TimeSpan.FromSeconds(22)};
        http.DefaultRequestHeaders.Add("Cookie",cfg.Environment["RCLONE_CONFIG_LAB_COOKIE"]);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        const string api="https://www.terabox.com/api/";
        string? account=null;
        foreach(var route in new[]{"check/login?app_id=250528&channel=dubox&clienttype=0",
            "gettemplatevariable?fields=%5B%22uk%22%5D&app_id=250528&channel=dubox&clienttype=0"})
        {
            using var response=await http.GetAsync(api+route,ct);
            if(!response.IsSuccessStatusCode)continue;
            using var json=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            account=VolumeAccess.TeraAccount(json.RootElement);
            if(account!=null)break;
        }
        if(account==null)throw new UnknownTeraAccountException();
        return account;
    }

    async Task StartTeraWrite(ProcessStartInfo cfg,char letter,Action<string> status,string account,CancellationToken ct)
    {
        var cache=VolumeAccess.TeraRootCache(account);
        ConfigureTeraDirect(cfg,account,cache);
        try {await MountTeraQueue(cfg,letter,status,cache,"lab:",ct);}
        catch {ClearTeraDirect();throw;}
    }

    async Task MountTeraQueue(ProcessStartInfo cfg,char letter,Action<string> status,string cache,string remote,CancellationToken ct)
    {
        Directory.CreateDirectory(cache);
        ct.ThrowIfCancellationRequested();
        if(Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
        status("Montando "+letter+": …");
        cacheLock=new FileStream(Path.Combine(cache,"session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        cfg.RedirectStandardOutput=false;
        cfg.ArgumentList.Clear();
        foreach(var arg in new[]{"mount",remote,Root[..2],"--config","NUL","--network-mode","--volname",
            @"\\FraDrive\TeraBox "+letter,"--rc","--rc-addr","127.0.0.1:0","--log-level","INFO","--cache-dir",cache,
            "--dir-cache-time","5s","--vfs-write-back","1s","--vfs-cache-mode","writes","--timeout","25s"})
            cfg.ArgumentList.Add(arg);
        await Launch(cfg,letter);
    }
}
