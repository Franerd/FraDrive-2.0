using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Diagnostics;

namespace FraDrive;

record Folder(string Id, string Name)
{
    public override string ToString() => Name;
}
record Grant(string Client, string Secret, string Token, string Refresh, DateTime Expiry);

sealed class DriveAccount : IDisposable
{
    public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FraDrive2Dev");
    public static string Primary => Path.Combine(Home,"google-1.dpapi");
    public static string Secondary => Path.Combine(Home, "google-2.dpapi");
    internal string ClientFile {get;}
    public DriveAccount(bool second):this(second?Secondary:Primary){}
    internal DriveAccount(string file)=>ClientFile=file;
    readonly Lazy<HttpClient> client = new(() => new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(20) });
    HttpClient api => client.Value;
    Grant? current;
    public string? Identity { get; private set; }
    public long Used, Limit;
    public async Task Connect(bool interactive, string? expected = null)
    {
        if (!File.Exists(ClientFile)) throw new FileNotFoundException();
        Identity = null;
        current = null;
        if (interactive)
        {
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "GoogleLab.dll"));
            start.ArgumentList.Add(ClientFile);
            start.RedirectStandardInput = expected != null;
            start.ArgumentList.Add(expected == null ? "--remember" : "--remember-bound");
            using var p = Process.Start(start)!;
            if (expected != null)
            {
                await p.StandardInput.WriteAsync(expected);
                p.StandardInput.Close();
            }
            await p.WaitForExitAsync();
            if (p.ExitCode != 0) throw new UnauthorizedAccessException();
        }
        await Credentials();
        using var about = JsonDocument.Parse(await api.GetByteArrayAsync("https://www.googleapis.com/drive/v3/about?fields=storageQuota,user(permissionId)"));
        Identity = Core.DriveConsent.RequireIdentity(expected, about.RootElement.GetProperty("user").GetProperty("permissionId").GetString());
        var quota = about.RootElement.GetProperty("storageQuota");
        Used = quota.TryGetProperty("usage", out var u) ? long.Parse(u.GetString()!) : 0;
        Limit = quota.TryGetProperty("limit", out var l) ? long.Parse(l.GetString()!) : 0;
    }
    public async Task<Grant> Credentials()
    {
        if (current != null && current.Expiry > DateTime.UtcNow.AddMinutes(3)) return current;
        using var doc = JsonDocument.Parse(LocalSession.Client(ClientFile));
        var a = doc.RootElement.GetProperty("installed");
        string id = a.GetProperty("client_id").GetString()!, secret = a.GetProperty("client_secret").GetString()!;
        string refresh = LocalSession.Load(id);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = id,
            ["client_secret"] = secret,
            ["refresh_token"] = refresh,
            ["grant_type"] = "refresh_token"
        });
        api.DefaultRequestHeaders.Authorization = null;
        using var response = await api.PostAsync("https://oauth2.googleapis.com/token", form);
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest) throw new UnauthorizedAccessException();
        response.EnsureSuccessStatusCode();
        using var result = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
        var json = result.RootElement;
        if (json.GetProperty("scope").GetString() != Core.DriveConsent.ReadScope) throw new UnauthorizedAccessException();
        string token = json.GetProperty("access_token").GetString()!;
        api.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return current = new(id, secret, token, refresh, DateTime.UtcNow.AddSeconds(json.GetProperty("expires_in").GetInt32()));
    }
    public async Task<List<Folder>> Children(Folder parent)
    {
        await Credentials();
        var children = new List<Folder>();
        string? page = null;
        do
        {
            string query = Uri.EscapeDataString($"'{parent.Id}' in parents and trashed=false and mimeType='application/vnd.google-apps.folder'");
            var url = "https://www.googleapis.com/drive/v3/files?pageSize=1000&fields=nextPageToken,files(id,name)&q=" + query;
            if (page != null) url += "&pageToken=" + Uri.EscapeDataString(page);
            using var doc = JsonDocument.Parse(await api.GetByteArrayAsync(url));
            foreach (var file in doc.RootElement.GetProperty("files").EnumerateArray())
                children.Add(new(file.GetProperty("id").GetString()!, file.GetProperty("name").GetString()!));
            page = doc.RootElement.TryGetProperty("nextPageToken", out var next) ? next.GetString() : null;
        } while (page != null);
        return children.OrderBy(f => f.Name).ThenBy(f => f.Id, StringComparer.Ordinal).ToList();
    }
    public void Dispose() { if (client.IsValueCreated) client.Value.Dispose(); }
}