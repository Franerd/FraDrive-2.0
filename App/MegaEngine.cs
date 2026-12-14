using System.Diagnostics;
using System.Text;
using FraDrive.Core;

namespace FraDrive;

sealed class MegaLoginException(MegaLoginFailure category) : IOException(MegaLogin.Describe(category));

sealed partial class MountEngine
{
    public async Task StartMega(string email, string password, string otp, char letter, bool writable = false)
    {
        MegaSettings.Validate(email, password, otp, letter, Environment.GetLogicalDrives());
        Root = letter + @":\";
        string exe = await EnginePath("rclone.exe");
        ProcessStartInfo Configure(params string[] args)
        {
            var cfg = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var key in cfg.Environment.Keys.Where(k => k.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase)).ToArray())
                cfg.Environment.Remove(key);
            foreach (var arg in args) cfg.ArgumentList.Add(arg);
            return cfg;
        }
        var encode = Configure("obscure", "-", "--config", "NUL");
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
        var cache = writable ? MegaSettings.CacheFor(email) : null;
        if (cache != null)
        {
            Directory.CreateDirectory(cache);
            cacheLock = new FileStream(Path.Combine(cache, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        var mount = Configure(MegaSettings.Arguments(letter, cache));
        mount.Environment["RCLONE_CONFIG_LAB_TYPE"] = "mega";
        mount.Environment["RCLONE_CONFIG_LAB_USE_HTTPS"] = "true";
        mount.Environment["RCLONE_CONFIG_LAB_USER"] = email;
        mount.Environment["RCLONE_CONFIG_LAB_PASS"] = hidden;
        if (otp.Length != 0) mount.Environment["RCLONE_CONFIG_LAB_2FA"] = otp;
        hidden = otp = email = "";
        if (Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
        await Launch(mount, letter, mega: true);
    }
}
