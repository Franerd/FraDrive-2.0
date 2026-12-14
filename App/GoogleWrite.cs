using System.Diagnostics;
using System.Net;
using System.Net.Http;

using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Web;
using FraDrive.Core;
namespace FraDrive;

static class GoogleWrite
{
    static string Nonce() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    static async Task<string> Callback(TcpListener listener, string state, CancellationToken ct)
    {
        using var client = await listener.AcceptTcpClientAsync(ct);
        using var stream = client.GetStream();
        byte[] buffer = new byte[8192];
        int used = 0;
        while (used < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(used), ct);
            if (n == 0) break;
            used += n;
            if (buffer.AsSpan(0, used).IndexOf("\r\n\r\n"u8) >= 0) break;
        }
        string[] lines = System.Text.Encoding.ASCII.GetString(buffer, 0, used).Split("\r\n");
        string[] parts = lines[0].Split(' ');
        if (parts.Length != 3 || parts[0] != "GET" || !parts[1].StartsWith("/?", StringComparison.Ordinal)
            || !lines.Contains("Host: " + listener.LocalEndpoint, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException();
        var query = HttpUtility.ParseQueryString(parts[1][1..]);
        bool ok = DriveConsent.Matches(state, query["state"], query["code"]) && query["error"] == null;
        await stream.WriteAsync(ConsentPage.Response(ok), ct);
        if (!ok) throw new InvalidDataException();
        return query["code"]!;
    }

    public static async Task<(string Identity,Dictionary<string,string> Parameters)> Authorize(string file,string? identity,string? refresh=null)
    {
        using var doc=JsonDocument.Parse(LocalSession.Client(file));
        var desktop=doc.RootElement.GetProperty("installed");
        var id=desktop.GetProperty("client_id").GetString()!;
        var secret=desktop.GetProperty("client_secret").GetString()!;
        using var http=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false,UseProxy=false }) { Timeout=TimeSpan.FromSeconds(25) };
        var fields=new Dictionary<string,string>{{"client_id",id},{"client_secret",secret}};
        if (refresh!=null)
        {
            if (string.IsNullOrWhiteSpace(identity)) throw new UnauthorizedAccessException();
            fields["grant_type"]="refresh_token";
            fields["refresh_token"]=refresh;
        }
        else
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));
            using var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            string redirect="http://"+listener.LocalEndpoint+"/";
            string state=Nonce(),verifier=Nonce();
            var query = HttpUtility.ParseQueryString("");
            query["client_id"] = id;
            query["redirect_uri"] = redirect;
            query["response_type"] = "code";
            query["scope"] = DriveConsent.Scope;
            query["state"] = state;
            query["code_challenge"] = DriveConsent.Challenge(verifier);
            query["code_challenge_method"] = "S256";
            query["prompt"] = "select_account consent";
            query["access_type"] = "offline";
            Process.Start(new ProcessStartInfo("https://accounts.google.com/o/oauth2/v2/auth?" + query) { UseShellExecute = true });
            var code = await Callback(listener, state, timeout.Token);
            listener.Stop();
            fields["code"]=code;
            fields["redirect_uri"]=redirect;
            fields["code_verifier"]=verifier;
            fields["grant_type"]="authorization_code";
        }
        using var token=await http.PostAsync("https://oauth2.googleapis.com/token",new FormUrlEncodedContent(fields));
        if (token.StatusCode==HttpStatusCode.BadRequest) throw new UnauthorizedAccessException();
        token.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await token.Content.ReadAsByteArrayAsync());
        var grant = result.RootElement;
        if (!grant.TryGetProperty("scope", out var scopes) || scopes.GetString() != DriveConsent.Scope)
        {
            throw new UnauthorizedAccessException();
        }
        http.DefaultRequestHeaders.Authorization = new("Bearer", grant.GetProperty("access_token").GetString());
        const string api="https://www.googleapis.com/drive/v3/";
        using var about=JsonDocument.Parse(await http.GetByteArrayAsync(api+"about?fields=user(permissionId)"));
        var actual=about.RootElement.GetProperty("user").GetProperty("permissionId").GetString();
        if(string.IsNullOrWhiteSpace(actual) || identity!=null && identity!=actual)
            throw new UnauthorizedAccessException();
        return (actual,new Dictionary<string,string>()
        {
            ["client_id"]=id,["client_secret"]=secret,["scope"]="drive",
            ["token"]=JsonSerializer.Serialize(new { access_token=grant.GetProperty("access_token").GetString(),
                refresh_token=grant.TryGetProperty("refresh_token",out var renewed)?renewed.GetString():refresh??throw new UnauthorizedAccessException(),token_type="Bearer",
                expiry=DateTime.UtcNow.AddSeconds(grant.GetProperty("expires_in").GetInt32()) })
        });
    }
}