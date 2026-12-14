using System.Text.Json;
namespace FraDrive.Core;

public sealed class TeraMismatchException : UnauthorizedAccessException { }

public static class VolumeAccess
{
    public static string? TeraAccount(JsonElement root)
    {
        if(root.ValueKind!=JsonValueKind.Object ||
           !root.TryGetProperty("errno",out var status) || status.ToString()!="0")return null;
        var data=root.TryGetProperty("data",out var nested)?nested:root;
        foreach(var obj in new[]{root,data})
        {
            if(obj.ValueKind!=JsonValueKind.Object || !obj.TryGetProperty("uk",out var key))continue;
            var value=key.ToString();
            if(ulong.TryParse(value,out var id)&&id>0&&id.ToString()==value)return value;
        }
        return null;
    }
    public static string VerifyTera(string? expected,string account)
    {
        if (!ulong.TryParse(account,out var id) || id==0 || id.ToString()!=account)
            throw new InvalidDataException();
        var pin = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes("FraDrive.TeraBox/" + account)));
        if (expected != null && expected != pin) throw new TeraMismatchException();
        return pin;
    }
    public static string TeraRootCache(string account)=>
        Path.Combine(WriteCache.DirectoryFor("terabox",account),"root-v1");
}