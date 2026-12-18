using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using FraDrive.Core;

namespace FraDrive;

internal sealed record MegaSession(string Email,string SessionId,string MasterKey);

internal static class MegaSessionStore
{
    static string PathFor(string id)
    {
        if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException("MEGA unit identity");
        return Path.Combine(UnitStore.Home,"MEGA",id+".dpapi");
    }
    static byte[] Entropy(string id)=>SHA256.HashData(Encoding.UTF8.GetBytes("FraDrive.Mega.Session.v1:"+id));
    internal static void Validate(MegaSession s,string email)
    {
        if(!MegaSettings.MatchesProfile(email,s.Email)||string.IsNullOrWhiteSpace(s.Email)||s.SessionId.Length is <1 or >4096||Convert.FromBase64String(s.MasterKey).Length!=16)throw new InvalidDataException("MEGA session");
    }
    internal static bool Exists(string id)=>File.Exists(PathFor(id));
    internal static MegaSession? Read(string id,string email)
    {
        var p=PathFor(id);if(!File.Exists(p))return null;
        if(new FileInfo(p).Length>16384)throw new InvalidDataException("MEGA session");
        var raw=ProtectedData.Unprotect(File.ReadAllBytes(p),Entropy(id),DataProtectionScope.CurrentUser);
        try{var s=JsonSerializer.Deserialize<MegaSession>(raw)??throw new InvalidDataException();Validate(s,email);return s;}
        finally{CryptographicOperations.ZeroMemory(raw);}
    }
    internal static void Save(string id,MegaSession s)
    {
        Validate(s,s.Email);var path=PathFor(id);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N");var raw=JsonSerializer.SerializeToUtf8Bytes(s);
        try{using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(ProtectedData.Protect(raw,Entropy(id),DataProtectionScope.CurrentUser));f.Flush(true);}File.Move(temp,path,true);}
        finally{CryptographicOperations.ZeroMemory(raw);File.Delete(temp);}
    }
    internal static void Forget(string id){var p=PathFor(id);if(File.Exists(p))File.Delete(p);}
    internal static string Cache(string email)=>Path.Combine(UnitStore.Home,"Cache","MEGA",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant()))));
}

internal sealed class MegaSessionChannel : IDisposable
{
    readonly string name="FraDrive-MEGA-"+Guid.NewGuid().ToString("N");
    readonly NamedPipeServerStream pipe;
    internal string Address=>@"\\.\pipe\"+name;
    internal MegaSessionChannel()=>pipe=new(name,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint pid);
    record Wire(string SessionId,string MasterKey);
    internal async Task<MegaSession> Receive(string email,Func<int?> motorId,CancellationToken ct)
    {
        await pipe.WaitForConnectionAsync(ct);
        if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out uint pid)||motorId() is not int expected||pid!=expected)throw new IOException("MEGA session channel");
        var bytes=new byte[8192];int pos=0;
        try{
            while(pos<bytes.Length){var n=await pipe.ReadAsync(bytes.AsMemory(pos),ct);if(n==0)break;pos+=n;}
            if(pos==0||pos==bytes.Length)throw new InvalidDataException("MEGA session channel");
            var w=JsonSerializer.Deserialize<Wire>(bytes.AsSpan(0,pos))??throw new InvalidDataException();
            var result=new MegaSession(email,w.SessionId,w.MasterKey);MegaSessionStore.Validate(result,email);return result;
        }finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    public void Dispose()=>pipe.Dispose();
}
