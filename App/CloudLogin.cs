using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace FraDrive;

static class CloudLogin
{
    const string Graph = "https://graph.microsoft.com/v1.0/me/drive";
    static ProcessStartInfo Config(string exe,params string[] args)
    {
        var cfg = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var k in cfg.Environment.Keys.Where(k => k.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray()) cfg.Environment.Remove(k);
        foreach (var arg in args) cfg.ArgumentList.Add(arg);
        cfg.ArgumentList.Add("--config"); cfg.ArgumentList.Add("NUL");
        return cfg;
    }
    static async Task<string> Microsoft(string exe,CancellationToken ct, bool write)
    {
        var path = Path.Combine(Path.GetTempPath(), $"FraDrive-{Guid.NewGuid():N}.html");
        using (var template = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            template.Write(System.Text.Encoding.UTF8.GetBytes(Core.ConsentPage.OneDriveTemplate()));
        try { return await AuthorizeMicrosoft(exe,ct,write,path); }
        finally { File.Delete(path); }
    }
    static async Task<string> AuthorizeMicrosoft(string exe,CancellationToken ct,bool write,string path)
    {
        var cfg = Config(exe,"authorize", "onedrive", "--auth-no-open-browser", "--template", path);
        cfg.Environment["RCLONE_ONEDRIVE_ACCESS_SCOPES"]=Core.OneDriveConsent.Scopes(write);
        cfg.RedirectStandardOutput = true;
        using var p = Process.Start(cfg)!;
        var result = p.StandardOutput.ReadToEndAsync();
        var opened = 0;
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not string line) return;
            var match = Regex.Match(line, @"http://127\.0\.0\.1:53682/auth\?state=[A-Za-z0-9_.~%+=-]+");
            if (match.Success && Interlocked.Exchange(ref opened, 1) == 0)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(match.Value) { UseShellExecute = true });

                }
                catch (Exception) { if (!p.HasExited) p.Kill(); }
            }
        };
        p.BeginErrorReadLine();
        try { await p.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromMinutes(5)); }
        finally { if (!p.HasExited) p.Kill(); }
        if (p.ExitCode != 0) throw new UnauthorizedAccessException();
        var match = Regex.Match(await result, @"(?m)^\s*(\{[^\r\n]+\})\s*$");
        if (!match.Success) throw new InvalidDataException();
        return match.Groups[1].Value;
    }
    public static async Task<(string Token,string Id,string Type)> OneDrive(string exe,CancellationToken ct,bool write)
    {
        var raw = await Microsoft(exe,ct,write);
        using var token = JsonDocument.Parse(raw);
        using var api = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30) };
        api.DefaultRequestHeaders.Authorization = new("Bearer", token.RootElement.GetProperty("access_token").GetString());
        using var account = JsonDocument.Parse(await api.GetByteArrayAsync(Graph + "?$select=id,driveType", ct));
        var type = account.RootElement.GetProperty("driveType").GetString();
        if (type is not ("personal" or "business")) throw new InvalidDataException();
        return (raw,account.RootElement.GetProperty("id").GetString()!,type);
    }

    public static async Task<string> TeraBox(Action<BitmapImage?> render, Action<string> ShowState, CancellationToken ct)
    {
        const string host="https://www.terabox.com", page=host+"/ai/index";
        var jar=new CookieContainer();
        using var http=new HttpClient(new HttpClientHandler{CookieContainer=jar,AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(38)};
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/135.0.0.0 Safari/537.36");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.9");

        var html=await http.GetStringAsync(page,ct);
        var browser=jar.GetCookies(new Uri(page))["browserid"]?.Value;
        var field=Regex.Match(html,"\"pcftoken\":\"([^\"]+)\"").Groups[1].Value;
        if(string.IsNullOrEmpty(browser)||field=="")throw new InvalidDataException();
        Dictionary<string,string> form=new(){["browserid"]=browser,["client"]="web",["clientfrom"]="h5",["lang"]="en",["pass_version"]="2.8",["pcftoken"]=field};
        http.DefaultRequestHeaders.Add("Origin",host);http.DefaultRequestHeaders.Referrer=new Uri(page);
        http.DefaultRequestHeaders.Add("X-Requested-With","XMLHttpRequest");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/plain, */*");
        async Task<JsonElement> Post(string route){
            using var res=await http.PostAsync(host+"/passport/qrcode/"+route+"?t="+DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),new FormUrlEncodedContent(form),ct);
            res.EnsureSuccessStatusCode();using var doc=JsonDocument.Parse(await res.Content.ReadAsByteArrayAsync(ct));return doc.RootElement.Clone();
        }
        static int Code(JsonElement x)=>(x.TryGetProperty("code",out var n)?n:x.GetProperty("errno")).GetInt32();
        var result=await Post("get");
        if(Code(result)!=0){ShowState("TeraBox recusou o QR. Código "+Code(result));throw new UnauthorizedAccessException();}
        var data=result.GetProperty("data");
        using var ms=new MemoryStream(Convert.FromBase64String(data.GetProperty("qrcode").GetString()!.Split(',')[1]));
        var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.StreamSource=ms;img.EndInit();render(img);
        form["reg_source"]="web";form["seq"]=data.GetProperty("seq").ToString();form["uuid"]=data.GetProperty("uuid").ToString();form["step"]="0";
        ShowState("Escaneie com o aplicativo TeraBox e confirme o login no celular.");
        var timer=Stopwatch.StartNew();
        while(timer.Elapsed.TotalSeconds<165){
            await Task.Delay(2000,ct);
            var reply=await Post("login");
            int code=Code(reply);
            if(code==39)continue;
            if(code!=0){render(null);ShowState("Login encerrado pelo TeraBox. Código "+code);throw new UnauthorizedAccessException();}
            reply.TryGetProperty("data",out var body);
            foreach(string name in new[]{"v","vcode"}){
                if(reply.TryGetProperty(name,out var val)||body.ValueKind==JsonValueKind.Object&&body.TryGetProperty(name,out val))form["v"]=val.ToString();
            }
            string? ticket=body.ValueKind==JsonValueKind.Object&&body.TryGetProperty("ndus",out var value)?value.GetString():null;
            if(string.IsNullOrEmpty(ticket))ticket=jar.GetCookies(new Uri(page))["ndus"]?.Value;
            render(null);
            if(!string.IsNullOrEmpty(ticket)){return ticket;}
            if(form["step"]=="0"){form["step"]="1";ShowState("Leitura recebida. Confirme no aplicativo TeraBox.");}
        }
        render(null);throw new TimeoutException();
    }
}
