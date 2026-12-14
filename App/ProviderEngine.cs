using System.Diagnostics;
using System.Text;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using FraDrive.Core;

namespace FraDrive;

sealed partial class MountEngine
{

    async Task<string> Obscure(string exe, string password)
    {
        var encode = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var arg in new[]{"obscure","-","--config","NUL"}) encode.ArgumentList.Add(arg);
        encode.RedirectStandardInput = encode.RedirectStandardOutput = true;
        encode.StandardInputEncoding = new UTF8Encoding(false);
        using var helper = Process.Start(encode)!;
        string hidden;
        try
        {
            var stdout = helper.StandardOutput.ReadToEndAsync();
            _ = helper.StandardError.ReadToEndAsync();
            await helper.StandardInput.WriteLineAsync(password);
            helper.StandardInput.Close();
            password = "";
            await helper.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            hidden = (await stdout).Trim();
            if (helper.ExitCode != 0 || hidden.Length == 0) throw new InvalidDataException();
        }
        finally { if (!helper.HasExited) helper.Kill(); }

        return hidden;
    }

    static async Task VerifyEndpoint(ProcessStartInfo mount, CancellationToken ct)
    {
        var probe = new ProcessStartInfo(mount.FileName)
        {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true
        };
        probe.Environment.Clear();
        foreach (var pair in mount.Environment) probe.Environment[pair.Key] = pair.Value;
        foreach (var arg in new[]{"lsf", mount.ArgumentList[1],"--config","NUL","--max-depth","1",
            "--retries","1","--low-level-retries","1","--timeout","15s"})
            probe.ArgumentList.Add(arg);
        int ca = mount.ArgumentList.IndexOf("--ca-cert");
        if (ca >= 0)
        {
            probe.ArgumentList.Add("--ca-cert");
            probe.ArgumentList.Add(mount.ArgumentList[ca+1]);
        }
        using var process = Process.Start(probe)!;
        probe.Environment.Clear();
        var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(35));
            await Task.WhenAll(output,error);
            if (process.ExitCode != 0)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(await error, @"\b(401|403|AccessDenied|InvalidAccessKeyId|SignatureDoesNotMatch)\b"))
                    throw new UnauthorizedAccessException();
                throw new System.Net.Http.HttpRequestException();
            }
        }
        finally { if (!process.HasExited) process.Kill(); }
    }

    internal string? TeraFingerprint { get; private set; }
    internal string? OneDriveFingerprint { get; private set; }

    public async Task StartProvider(StorageProvider spec, char letter, string address, string user,
        string password, string bucket, string region, string ca, bool write, Action<BitmapImage?> render,
        Action<string> status, CancellationToken ct, bool readCache = false, string? expectedOneDrive = null, string? expectedTera = null)
    {
        Root = letter + @":\";
        if (Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
        var args = spec.Mount(letter, bucket);
        var tera = spec.Type == "terabox";
        var exe = await EnginePath(tera ? (write ? "TeraMotor.exe" : "tera.exe") : "rclone.exe");
        var cfg = new ProcessStartInfo(exe) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true };
        foreach (var key in cfg.Environment.Keys.Where(x=>x.StartsWith("RCLONE_",StringComparison.OrdinalIgnoreCase)).ToArray())
            cfg.Environment.Remove(key);
        foreach (var arg in args) cfg.ArgumentList.Add(arg);
        void Set(string key, string value) => cfg.Environment["RCLONE_CONFIG_LAB_"+key] = value;
        Set("TYPE", spec.Type);
        try
        {
            if (spec.EndpointRequired)
            {
                address = StorageProvider.Https(address);
                if (user.Length == 0 || password.Length == 0 || password.IndexOfAny(['\r','\n','\0']) >= 0)
                    throw new ArgumentException("Informe os dados de acesso.");
                if (ca.Length > 0)
                {
                    if (!Path.IsPathFullyQualified(ca) || !File.Exists(ca)) throw new ArgumentException("Certificado PEM inválido.");
                    cfg.ArgumentList.Add("--ca-cert");
                    cfg.ArgumentList.Add(ca);
                }
            }
            switch (spec.Type)
            {
                case "onedrive":
                {
                    status(write ? "Confirme o acesso de leitura e escrita no navegador." : "Confirme o acesso de leitura no navegador.");
                    using var authEngine = await Task.Run(() => EngineLease.Open("fdnames.exe"),ct);
                    var drive = await CloudLogin.OneDrive(authEngine.FileName,ct,write);
                    OneDriveFingerprint = OneDriveConsent.Verify(expectedOneDrive,drive.Id,drive.Type);
                    Set("DRIVE_ID",drive.Id); Set("DRIVE_TYPE",drive.Type); Set("TOKEN",drive.Token);
                    Set("ACCESS_SCOPES",OneDriveConsent.Scopes(write));
                    break;
                }
                case "terabox":
                    status("Solicitando QR ao TeraBox…");
                    var ticket = await CloudLogin.TeraBox(render,status,ct);
                    Set("DOMAIN","https://www.terabox.com");
                    Set("COOKIE","ndus="+ticket+"; lang=en");
                    break;
                case "webdav":
                    Set("URL",address); Set("USER",user); Set("VENDOR","other");
                    if (!write) Set("PASS",await Obscure(exe,password));
                    break;
                case "s3":
                    Set("ENDPOINT",address.TrimEnd('/')); Set("PROVIDER","Other");
                    Set("ACCESS_KEY_ID",user); Set("SECRET_ACCESS_KEY",password);
                    Set("REGION",region.Length > 0 ? region : "us-east-1");
                    Set("FORCE_PATH_STYLE","true"); Set("NO_CHECK_BUCKET","true");
                    break;
                default: throw new ArgumentException();
            }
            if (spec.EndpointRequired && !(write && spec.Type == "webdav"))
            {
                status("Conferindo HTTPS e acesso à pasta…");
                await VerifyEndpoint(cfg,ct);
            }
            ct.ThrowIfCancellationRequested();
            if (Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
            if (tera)
            {
                status("Conferindo a conta TeraBox…");
                var account = await IdentifyTera(cfg,ct);
                TeraFingerprint = VolumeAccess.VerifyTera(expectedTera,account);
                ct.ThrowIfCancellationRequested();
                if (Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
                if (write)
                {
                    await StartTeraWrite(cfg,letter,status,account,ct);
                    return;
                }
            }
            status("Montando "+letter+": …");
            if (write)
            {
                const string prefix = "RCLONE_CONFIG_LAB_";
                var parameters = cfg.Environment.Where(p=>p.Key.StartsWith(prefix) && p.Key!=prefix+"TYPE")
                    .ToDictionary(p=>p.Key[prefix.Length..].ToLowerInvariant(),p=>p.Value!);
                if (spec.Type == "webdav") parameters["pass"] = password;
                var cache = spec.Type switch
                {
                    "onedrive" => WriteCache.DirectoryFor(spec.Type,parameters["drive_id"]),
                    "webdav" => WriteCache.DirectoryFor(spec.Type,address,user),
                    "s3" => WriteCache.DirectoryFor(spec.Type,address,user,bucket,parameters["region"]),
                    _ => throw new InvalidOperationException()
                };
                await MountWritable(spec.Type,spec.Name,letter,cache,parameters,spec.Type=="s3"?bucket:"",ca,readCache:readCache,ct:ct);
            }
            else await Launch(cfg,letter);
        }
        finally { cfg.Environment.Clear(); }
    }
}
