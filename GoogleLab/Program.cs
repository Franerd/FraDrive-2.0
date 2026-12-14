using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Web;
using FraDrive.Core;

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

try
{
    if (args is ["--import-second", var source])
    {
        string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FraDrive2Dev");
        LocalSession.Import(Path.Combine(home, "google.oauth.json"), source, Path.Combine(home, "google-2.dpapi"));
        return 0;
    }
    if (args is ["--onedrive-proof"]) return await OneDriveProof.Run();
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    string redirect = "http://" + listener.LocalEndpoint + "/";
    string state = Nonce(), verifier = Nonce();
    using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
    if (args is ["--self-test"])
    {
        var fake = http.GetAsync(redirect + "?state=" + state + "&code=probe");
        if (await Callback(listener, state, timeout.Token) != "probe" || !(await fake).IsSuccessStatusCode) return 2;
        var denied = http.GetAsync(redirect + "?state=invalid&code=probe");
        try { await Callback(listener, state, timeout.Token); return 2; }
        catch (InvalidDataException) { if ((await denied).StatusCode != HttpStatusCode.BadRequest) return 2; }
        LocalSession.Test();
        Console.WriteLine("Loopback OK: valid accepted, invalid rejected");
        return 0;
    }
    bool bound = args is [_, "--remember-bound"];
    string? expected = null;
    if (bound)
    {
        if (!Console.IsInputRedirected) return 2;
        expected = await Console.In.ReadToEndAsync(timeout.Token);
        if (string.IsNullOrWhiteSpace(expected)) return 2;
    }
    bool remember = bound || args is [_, "--remember"];
    bool preflight = args is [_, "--preflight"];
    bool resume = preflight || args is [_, "--resume"];
    bool revoke = args is [_, "--revoke-test"];
    bool forget = args is [_, "--forget"];
    bool recovery = args is [_, "--recover-proof"];
    bool shell = recovery || args is [_, "--shell-proof"];
    bool mount = remember || resume || args is [_, "--read-only"];
    bool inventory = args is [_, "--inventory"];
    bool write = args is [_, "--write-proof"];
    if (!revoke && !shell && !forget && !mount && !inventory && !write && args.Length != 1) return 2;
    using var doc = JsonDocument.Parse(LocalSession.Client(args[0]));
    var desktop = doc.RootElement.GetProperty("installed");
    string id = desktop.GetProperty("client_id").GetString()!;
    string secret = desktop.GetProperty("client_secret").GetString()!;
    if (!id.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(secret)) return 3;
    if (revoke) return await Revoke.Run(http, id, secret);
    if (forget) { LocalSession.Forget(id); return 0; }
    string? saved = resume ? LocalSession.Load(id) : null;
    if (saved != null) return await Renew(saved);
    var query = HttpUtility.ParseQueryString("");
    query["client_id"] = id;
    query["redirect_uri"] = redirect;
    query["response_type"] = "code";
    query["scope"] = shell || write ? DriveConsent.Scope + ".file" : mount || inventory ? DriveConsent.ReadScope : DriveConsent.Scope;
    query["state"] = state;
    query["code_challenge"] = DriveConsent.Challenge(verifier);
    query["code_challenge_method"] = "S256";
    query["prompt"] = "select_account consent";
    query["access_type"] = mount ? "offline" : "online";
    Process.Start(new ProcessStartInfo("https://accounts.google.com/o/oauth2/v2/auth?" + query) { UseShellExecute = true });
    var code = await Callback(listener, state, timeout.Token);
    listener.Stop();
    using var token = await http.PostAsync("https://oauth2.googleapis.com/token",
        new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = id,
            ["client_secret"] = secret,
            ["code"] = code,
            ["redirect_uri"] = redirect,
            ["code_verifier"] = verifier,
            ["grant_type"] = "authorization_code"
        }));
    token.EnsureSuccessStatusCode();
    using var result = JsonDocument.Parse(await token.Content.ReadAsByteArrayAsync());
    var grant = result.RootElement;
    if (!grant.TryGetProperty("scope", out var scopes) || scopes.GetString() != query["scope"])
    {
        Console.WriteLine("Escopo inesperado ou ausente.");
        return 4;
    }
    http.DefaultRequestHeaders.Authorization = new("Bearer", grant.GetProperty("access_token").GetString());
    if (shell) return await ShellProof.Run(http, grant, recovery);
    if (write) return await WriteProof.Run(http);
    if (inventory) return await ReadMount.Inventory(http);
    if (mount) return await Renew(grant.GetProperty("refresh_token").GetString()!);
    async Task<int> Renew(string refresh)
    {
        http.DefaultRequestHeaders.Authorization = null;
        using var renewed = await http.PostAsync("https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = id,
                ["client_secret"] = secret,
                ["refresh_token"] = refresh,
                ["grant_type"] = "refresh_token"
            }));
        renewed.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await renewed.Content.ReadAsByteArrayAsync());
        var fresh = json.RootElement;
        if (fresh.GetProperty("scope").GetString() != DriveConsent.ReadScope) return 4;
        http.DefaultRequestHeaders.Authorization = new("Bearer", fresh.GetProperty("access_token").GetString());
        if (remember)
        {
            using var about = JsonDocument.Parse(await http.GetByteArrayAsync(
                "https://www.googleapis.com/drive/v3/about?fields=user(permissionId)", timeout.Token));
            var actual = about.RootElement.GetProperty("user").GetProperty("permissionId").GetString();
            LocalSession.SaveVerified(id, refresh, expected, actual);
        }
        Console.WriteLine("readonly refresh OK");
        if (remember) return 0;
        return await ReadMount.Run(http, fresh, id, secret, refresh, preflight);
    }
    async Task<JsonElement> List(string parent)
    {
        string q = Uri.EscapeDataString($"'{parent}' in parents and trashed = false");
        using var r = await http.GetAsync("https://www.googleapis.com/drive/v3/files?spaces=drive&pageSize=100&q=" + q +
            "&fields=nextPageToken,files(id,mimeType)");
        if (!r.IsSuccessStatusCode) throw new HttpRequestException(null, null, r.StatusCode);
        using var page = JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync());
        return page.RootElement.Clone();
    }
    var root = await List("root");
    var files = root.GetProperty("files");
    Console.WriteLine($"drive OK. Primeira pagina de Meu Drive: {files.GetArrayLength()} itens.");
    foreach (var f in files.EnumerateArray())
    {
        if (f.GetProperty("mimeType").GetString() != "application/vnd.google-apps.folder") continue;
        var nested = await List(f.GetProperty("id").GetString()!);
        Console.WriteLine($"Subpasta acessivel: {nested.GetProperty("files").GetArrayLength()} itens na primeira pagina.");
        break;
    }
    return 0;
}
catch (HttpRequestException ex) { Console.WriteLine($"HTTP {ex.StatusCode}"); return 5; }
catch (Exception ex) { Console.WriteLine(ex.GetType().Name); return 6; }
