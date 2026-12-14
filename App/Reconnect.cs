using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;
using FraDrive.Core;

namespace FraDrive;

internal sealed record Reconnect(char Letter, string Address, string User, string Password,
    string Bucket, string Region, string Certificate, bool Write, bool ReadCache = false, Guid? Revision = null)
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "FraDrive2";
    static string FileFor(string type) => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"FraDrive2","Startup",type+".bin");
    internal static bool Exists(string key)=>File.Exists(FileFor(key));
    internal static bool Any
    {
        get
        {
            var dir=Path.GetDirectoryName(FileFor("webdav"))!;
            return Directory.Exists(dir)&&Directory.EnumerateFiles(dir,"*.bin").Any(file=>{
                var id=Path.GetFileNameWithoutExtension(file);
                return id is "webdav" or "s3" || Guid.TryParseExact(id,"N",out _);
            });
        }
    }
    internal static Reconnect? Read(string type)
    {
        string path = FileFor(type);
        if (!File.Exists(path)) return null;
        var data = ProtectedData.Unprotect(File.ReadAllBytes(path),System.Text.Encoding.UTF8.GetBytes(type),DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<Reconnect>(data) ?? throw new InvalidDataException(); }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    internal static void Set(string type, Reconnect? profile)
    {
        string path = FileFor(type);
        if (profile == null)
        {
            // A first manual mount has no saved preference or Startup directory.
            try { File.Delete(path); }
            catch (DirectoryNotFoundException) { return; }
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var data = JsonSerializer.SerializeToUtf8Bytes(profile);
            string temp = path + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp,ProtectedData.Protect(data,System.Text.Encoding.UTF8.GetBytes(type),DataProtectionScope.CurrentUser));
                File.Move(temp,path,true);
            }
            finally { CryptographicOperations.ZeroMemory(data); File.Delete(temp); }
        }
        using var key = Registry.CurrentUser.CreateSubKey(Run);
        if (!Any) key.DeleteValue(Name,false);
        else key.SetValue(Name,"\"" + Path.Combine(AppContext.BaseDirectory,"FraDrive.exe") + "\" --startup");
    }
}
