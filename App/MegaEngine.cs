using System.Diagnostics;
using System.Text;
using System.Net.Http.Json;
using System.Text.Json;
using FraDrive.Core;

namespace FraDrive;

sealed class MegaLoginException(MegaLoginFailure category) : IOException(MegaLogin.Describe(category));

sealed partial class MountEngine
{
    internal MegaSession? MegaSession {get;private set;}
    internal bool MegaProtected {get;private set;}
    readonly MegaTransferLimitState megaTransferLimit=new();
    internal bool MegaTransferRestricted=>megaTransferLimit.Active(DateTimeOffset.UtcNow);
    internal string? MegaTransferNotice=>megaTransferLimit.Notice(DateTimeOffset.UtcNow);

    public Task StartMega(string email, string password, string otp, char letter, bool writable = false) =>
        StartMegaCore(email,password,otp,letter,writable,writable?MegaSessionStore.Cache(email):null,null,null,false);

    internal Task StartMegaSession(MegaSession session,char letter,bool writable)=>
        StartMegaCore(session.Email,"","",letter,writable,writable?MegaSessionStore.Cache(session.Email):null,session.SessionId,session.MasterKey,false);

    async Task StartMegaCore(string email, string password, string otp, char letter, bool writable, string? cache, string? sessionId, string? masterKey, bool protectedTrial)
    {
        MegaSettings.Validate(email, sessionId==null?password:"session", otp, letter, Environment.GetLogicalDrives());
        if ((sessionId==null)!=(masterKey==null) || sessionId!=null && (sessionId.Length==0 || Convert.FromBase64String(masterKey!).Length!=16)) throw new ArgumentException("Session");
        Root = letter + @":\";
        string exe = await EnginePath("MegaMotor.exe");
        MegaProtected=writable;
        ProcessStartInfo Configure(params string[] args)
        {
            var cfg = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var key in cfg.Environment.Keys.Where(k => k.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("FRA_MEGA_", StringComparison.OrdinalIgnoreCase)).ToArray())
                cfg.Environment.Remove(key);
            foreach (var arg in args) cfg.ArgumentList.Add(arg);
            return cfg;
        }
        string hidden="";
        if(sessionId==null){
            var encode = Configure("obscure", "-", "--config", "NUL");
            encode.RedirectStandardInput = encode.RedirectStandardOutput = true;
            encode.StandardInputEncoding = new UTF8Encoding(false);
            using var helper = Process.Start(encode)!;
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
        }
        if (writable != (cache != null)) throw new ArgumentException("Cache mode");
        if (cache != null)
        {
            Directory.CreateDirectory(cache);
            cacheLock = new FileStream(Path.Combine(cache, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        var mount = Configure(MegaSettings.Arguments(letter, cache));
        mount.Environment["RCLONE_CONFIG_LAB_TYPE"] = "mega";
        mount.Environment["RCLONE_CONFIG_LAB_USE_HTTPS"] = "true";
        mount.Environment["RCLONE_CONFIG_LAB_USER"] = email;
        if(sessionId==null)mount.Environment["RCLONE_CONFIG_LAB_PASS"] = hidden;
        else {mount.Environment["RCLONE_CONFIG_LAB_SESSION_ID"]=sessionId;mount.Environment["RCLONE_CONFIG_LAB_MASTER_KEY"]=masterKey!;}
        if(writable)mount.Environment["FRA_MEGA_PROTECTED_DIR"]=Path.Combine(cache!,"mega-protected-v1");
        if(protectedTrial)mount.Environment["FRA_MEGA_SESSION_EXPORT"]="1";
        if (otp.Length != 0) mount.Environment["RCLONE_CONFIG_LAB_2FA"] = otp;
        hidden = otp = "";
        if (Environment.GetLogicalDrives().Contains(Root)) throw new IOException();
        if(sessionId!=null)MegaSession=new MegaSession(email,sessionId,masterKey!);
        using var channel=protectedTrial?null:new MegaSessionChannel();
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        Task<MegaSession>? received=null;
        if(channel!=null){mount.Environment["FRA_MEGA_SESSION_PIPE"]=channel.Address;received=channel.Receive(email,()=>motor?.Id,cts.Token);}
        email="";
        try{
            await Launch(mount,letter,mega:true,attach:received==null?null:async()=>{MegaSession=await received;});
            refreshAfterRecovery=sessionId!=null&&writable;
        }catch{
            cts.Cancel();
            if(received!=null)try{await received;}catch{}
            throw;
        }
    }

    internal async Task<bool> MegaTransportUncertain()
    {
        if(!MegaProtected||!Alive)return false;
        using var resp=await rc.PostAsJsonAsync("backend/command",new{fs="lab:",command="fra-recovery-status"});
        resp.EnsureSuccessStatusCode();
        using var json=JsonDocument.Parse(await resp.Content.ReadAsByteArrayAsync());
        return json.RootElement.GetProperty("result").GetProperty("uncertain").GetBoolean();
    }

    internal async Task<bool> MegaCanRemount()
    {
        if(Volatile.Read(ref megaDirectBusy)!=0)return false;
        if(!Alive)return true;
        var stats=await Call("vfs/stats");
        var activity=await Stats();
        return MegaRecoveryPolicy.CanRemount(true,MegaSession!=null,
            stats.GetProperty("fraOpenWriters").GetInt32(),stats.GetProperty("fraOpenCache").GetInt32(),
            activity.Count,stats.GetProperty("diskCache").GetProperty("uploadsInProgress").GetInt32());
    }
}
