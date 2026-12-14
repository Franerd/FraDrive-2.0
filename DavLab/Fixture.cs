using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using FraDrive.Core;

sealed partial class Fixture : IDisposable
{
    readonly string exe, root, url, addr, password = Token();
    string Data => Path.Combine(root, "data");
    string Cert => Path.Combine(root, "cert.pem");
    string Key => Path.Combine(root, "key.pem");
    readonly HttpClient web;
    Process? server, motor;
    static string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public Fixture(string path)
    {
        exe = Path.GetFullPath(path);
        EngineChecks.VerifyBinary(exe);
        root = Directory.CreateTempSubdirectory("FraDav-").FullName;
        Directory.CreateDirectory(Data);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        addr = listener.LocalEndpoint.ToString()!;
        url = "https://" + addr + "/";
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddHours(1));
        File.WriteAllText(Cert, cert.ExportCertificatePem());
        File.WriteAllText(Key, rsa.ExportPkcs8PrivateKeyPem());
        pin = cert.GetCertHashString(HashAlgorithmName.SHA256);
        web = Client(new Uri(url));
        web.DefaultRequestHeaders.Authorization = Auth(password);
    }
    readonly string pin;
    HttpClient Client(Uri address) => new HttpClient(new HttpClientHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        ServerCertificateCustomValidationCallback = (_, c, _, _) => c?.GetCertHashString(HashAlgorithmName.SHA256) == pin
    })
    { BaseAddress = address, Timeout = TimeSpan.FromSeconds(4) };

    static AuthenticationHeaderValue Auth(string value) =>
        new("Basic", Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("lab:" + value)));

    ProcessStartInfo Info(params string[] args)
    {
        var i = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = root,
            RedirectStandardError = true
        };
        foreach (string k in i.Environment.Keys.Where(k => k.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray())
            i.Environment.Remove(k);
        foreach (string a in args) i.ArgumentList.Add(a);
        return i;
    }

    public async Task Serve()
    {
        var i = Info("serve", "webdav", Data, "--addr", addr, "--cert", Cert, "--key", Key, "--config", "NUL");
        i.Environment["RCLONE_USER"] = "lab";
        i.Environment["RCLONE_PASS"] = password;
        server = Process.Start(i)!;
        server.BeginErrorReadLine();
        await Until(async () =>
        {
            using var response = await web.GetAsync("seed.bin");
            return response.IsSuccessStatusCode;
        }, "HTTPS");
        using var req = new HttpRequestMessage(HttpMethod.Get, "seed.bin");
        req.Headers.Authorization = Auth("incorrect");
        using var denied = await web.SendAsync(req);
        if (denied.StatusCode != HttpStatusCode.Unauthorized) throw new IOException("WebDAV authentication");
        Console.WriteLine("HTTPS authenticated");
    }

    static async Task Until(Func<Task<bool>> ok, string name, int count = 80)
    {
        for (int n = 0; n < count; n++)
        {
            try { if (await ok()) return; }
            catch (HttpRequestException) { }
            await Task.Delay(150);
        }
        throw new IOException("Timeout " + name);
    }

    static void Stop(Process? p)
    {
        if (p == null) return;
        if (!p.HasExited) { p.Kill(); p.WaitForExit(4000); }
        p.Dispose();
    }
    bool complete;
    public void Dispose()
    {
        Detach();
        Stop(motor);
        link?.Dispose();
        Stop(server);
        web.Dispose();
        rc?.Dispose();
        File.Delete(Key);
        if (complete && !Directory.Exists(Backing))
        {
            Directory.Delete(root, true);
            Console.WriteLine("fixture removed");
        }
        else Console.WriteLine("Fixture " + Path.GetFileName(root));
    }
}
