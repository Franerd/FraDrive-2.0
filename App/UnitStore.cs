using FraDrive.Core;
using System.Security.Cryptography;
using System.Text.Json;

namespace FraDrive;

static class UnitStore
{
    internal static string? LabHome { get; set; }
    internal static string Home=>LabHome??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FraDrive2");
    static string Catalog=>Path.Combine(Home,"units.bin");
    internal static string Client(UnitProfile p)=>p.Id switch {
        "primary"=>DriveAccount.Primary,"secondary"=>DriveAccount.Secondary,
        _=>Path.Combine(Home,"Google",p.Id+".dpapi")};

    internal static bool HasCatalog => File.Exists(Catalog);
    internal static List<UnitProfile> Load()
    {
        if(File.Exists(Catalog))
        {
            var data=ProtectedData.Unprotect(File.ReadAllBytes(Catalog),null,DataProtectionScope.CurrentUser);
            try
            {
                var units=JsonSerializer.Deserialize<List<UnitProfile>>(data)??throw new InvalidDataException();
                UnitProfile.Validate(units);
                return units.Select(u=>u.UpgradeAccess()).ToList();
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        var list=new List<UnitProfile>();
        foreach(var spec in StorageProvider.Additional.Where(s=>s.EndpointRequired))
            if(Reconnect.Read(spec.Type) is {} r)
                list.Add(new(spec.Type,spec.Type,spec.Name,r.Letter,r.Write,r.Address,r.User,r.Bucket,r.Region,r.Certificate,r.ReadCache));
        foreach(var (id,client,label,letter) in new[]{("primary",DriveAccount.Primary,"Google Drive",'G'),("secondary",DriveAccount.Secondary,"Google Drive 2",'H')})
            if(File.Exists(client))
            {
                char free=Enumerable.Range('D',23).Select(n=>(char)n).OrderBy(c=>c!=letter).First(c=>list.All(u=>u.Letter!=c));
                list.Add(new(id,"drive",label,free));
            }
        list=list.Select(u=>u.UpgradeAccess()).ToList();
        if(list.Count>0) Save(list);
        return list;
    }
    internal static void Save(List<UnitProfile> units)
    {
        UnitProfile.Validate(units);
        Directory.CreateDirectory(Home);
        var tmp=Catalog+"."+Guid.NewGuid().ToString("N");
        var data=JsonSerializer.SerializeToUtf8Bytes(units);
        try
        {
            File.WriteAllBytes(tmp,ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser));
            File.Move(tmp,Catalog,true);
        }
        finally { CryptographicOperations.ZeroMemory(data);File.Delete(tmp); }
    }
}
