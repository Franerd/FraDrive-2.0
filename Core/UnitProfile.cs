namespace FraDrive.Core;

public sealed record UnitProfile(string Id,string Type,string Name,char Letter,bool Write=false,
    string Address="",string User="",string Bucket="",string Region="",string Certificate="",bool ReadCache=false,
    int Bandwidth=0,int Buffer=3,string[]? FolderIds=null,string[]? FolderNames=null,int AccessVersion=0,string? GoogleIdentity=null)
{
    // A fresh revision invalidates an older saved password even on the same endpoint.
    public Guid? ReconnectRevision { get; init; }
    public bool MatchesReconnect(Guid? revision, string address, string user, string certificate,
        bool write, bool readCache, string bucket, string region) =>
        Type is "webdav" or "s3" && ReconnectRevision == revision &&
        Write == write && ReadCache == readCache && Address == address && User == user &&
        Certificate == certificate && (Type != "s3" || (Bucket == bucket && Region == region));

    public string? TeraFingerprint { get; init; }
    public string? OneDriveFingerprint { get; init; }
    public bool ResumeOnOpen { get; init; }
    public string? ResumeGoogle { get; init; }

    public UnitProfile RememberMount(bool mounted,string? refresh) => this with {
        ResumeOnOpen=mounted,
        ResumeGoogle=mounted && Type=="drive" && Write && GoogleIdentity!=null ? refresh : null
    };
    public UnitProfile ClearMount()=>RememberMount(false,null);
    // Google must persist a successful mount immediately, not only on explicit app exit.
    public UnitProfile AfterAttach(string? refresh) => Type=="drive" ? RememberMount(true,refresh) : this;
    public UnitProfile AfterDetach(bool exiting) => Type=="drive" && !exiting ? ClearMount() : this;
    public UnitProfile AfterEdit(UnitProfile? previous) =>
        Type=="drive" && previous!=null && (previous.Write!=Write || previous.Letter!=Letter) ? ClearMount() : this;
    // A temporarily failed restore must not erase the saved Google session.
    public UnitProfile BeforeRestore() => Type=="drive" ? this : ClearMount();
    public UnitProfile AtExit(bool mounted,string? refresh) =>
        Type=="mega" || Type=="drive" && !mounted ? this : RememberMount(mounted,refresh);

    // Older builds wrote only to a private folder. Never widen a saved grant.
    public UnitProfile UpgradeAccess()=>AccessVersion!=0?this:this with {
        AccessVersion=1,Write=Write && Type is not ("drive" or "terabox") };
    public static readonly StorageProvider[] Providers = [
        new("Google Drive","drive",'G',"Google Drive"),new("MEGA","mega",'M',"MEGA"),
        ..StorageProvider.Additional];
    public StorageProvider Provider() => Providers.Single(s=>s.Type==Type);
    public static void Validate(IEnumerable<UnitProfile> units)
    {
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var letters=new HashSet<char>();
        foreach(var u in units)
        {
            if(u is null || !Providers.Any(s=>s.Type==u.Type) ||
               !(Guid.TryParseExact(u.Id,"N",out _) || u.Type=="drive" && u.Id is "primary" or "secondary" ||
                 u.Type is "webdav" or "s3" && u.Id==u.Type) ||
               !ids.Add(u.Id) || string.IsNullOrWhiteSpace(u.Name) || u.Name.Length>48 ||
               u.Name.Any(char.IsControl) || !names.Add(u.Name.Trim()) ||
               u.Letter is < 'D' or > 'Z' || !letters.Add(u.Letter) ||
               u.Bandwidth is <0 or >7 || u.Buffer is <0 or >6)
                throw new InvalidDataException("Confira o nome e escolha uma letra diferente para cada unidade.");
        }
    }
}
