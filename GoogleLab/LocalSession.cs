using System.Security.Cryptography;
using System.Text;

static class LocalSession
{
    public static byte[] Client(string path) =>
        path.EndsWith(".dpapi", StringComparison.OrdinalIgnoreCase)
            ? ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy("desktop"), DataProtectionScope.CurrentUser)
            : File.ReadAllBytes(path);

    public static bool MigrateDesktop(string home)
    {
        var source = Path.Combine(home,"google.oauth.json");
        var target = Path.Combine(home,"google-1.dpapi");
        if (File.Exists(target) || !File.Exists(source)) return false;
        Import(null,source,target);
        return true;
    }

    public static void Import(string? original, string selected, string destination)
    {
        if (new FileInfo(selected).Length > 65536) throw new InvalidDataException();
        var bytes = File.ReadAllBytes(selected);
        try
        {
            if (original == null) _ = FraDrive.Core.GoogleProfile.DesktopId(bytes);
            else if (!FraDrive.Core.GoogleProfile.Distinct(Client(original), bytes)) throw new InvalidDataException();
            var encrypted = ProtectedData.Protect(bytes, Entropy("desktop"), DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            string tmp = destination + "." + Guid.NewGuid().ToString("N");
            try { File.WriteAllBytes(tmp, encrypted); File.Move(tmp, destination, false); }
            finally { File.Delete(tmp); }
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    static byte[] Entropy(string client) => SHA256.HashData(Encoding.UTF8.GetBytes("FraDrive.Google.readonly.v1/" + client));
    static string PathFor(string client) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FraDrive2Dev", "Sessions", Convert.ToHexString(Entropy(client)) + ".dpapi");
    public static void SaveVerified(string client, string refresh, string? expected, string? actual)
    {
        FraDrive.Core.DriveConsent.RequireIdentity(expected, actual);
        Save(client, refresh);
    }
    static void Save(string client, string refresh)
    {
        if (string.IsNullOrWhiteSpace(refresh)) throw new InvalidDataException();
        string path = PathFor(client);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var plain = Encoding.UTF8.GetBytes(refresh);
        try
        {
            var blob = ProtectedData.Protect(plain, Entropy(client), DataProtectionScope.CurrentUser);
            var tmp = path + "." + Guid.NewGuid().ToString("N");
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(blob);
                f.Flush(true);
            }
            File.Move(tmp, path, true);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    public static string Load(string client)
    {
        var plain = ProtectedData.Unprotect(File.ReadAllBytes(PathFor(client)), Entropy(client), DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    public static void Forget(string client) => File.Delete(PathFor(client));
    public static void Test()
    {
        var dir = Directory.CreateTempSubdirectory("FraDrive-profile-");
        try
        {
            var source = Path.Combine(dir.FullName,"client.json");
            var target = Path.Combine(dir.FullName,"primary.dpapi");
            File.WriteAllText(source, """{"installed":{"client_id":"test.apps.googleusercontent.com","client_secret":"synthetic"}}""");
            Import(null,source,target);
            if (!Client(target).SequenceEqual(File.ReadAllBytes(source))) throw new InvalidDataException();
            try { Import(target,source,Path.Combine(dir.FullName,"second.dpapi")); throw new Exception("duplicate accepted"); }
            catch (InvalidDataException) { }
            try { Import(null,source,target); throw new Exception("overwrite accepted"); }
            catch (IOException) { }
            var legacy=Path.Combine(dir.FullName,"google.oauth.json");
            var migrated=Path.Combine(dir.FullName,"google-1.dpapi");
            File.Copy(source,legacy);
            if (!MigrateDesktop(dir.FullName) || !Client(migrated).SequenceEqual(File.ReadAllBytes(legacy)))
                throw new InvalidDataException();
            File.WriteAllText(legacy,"invalid");
            if (MigrateDesktop(dir.FullName) || !Client(migrated).SequenceEqual(File.ReadAllBytes(source)))
                throw new InvalidDataException();
            Console.WriteLine("Desktop import and migration OK");
        }
        finally { dir.Delete(true); }
        var id = Guid.NewGuid().ToString();
        try
        {
            var value = Guid.NewGuid().ToString();
            SaveVerified(id, value, "one", "one");
            try { SaveVerified(id, "rejected", "one", "two"); throw new InvalidDataException(); }
            catch (UnauthorizedAccessException) { }
            if (Load(id) != value) throw new InvalidDataException();
            Console.WriteLine("Wrong account rejected before saving");
            if (Load(id) != value) throw new InvalidDataException();
            var bytes = File.ReadAllBytes(PathFor(id));
            bytes[^1] ^= 1;
            File.WriteAllBytes(PathFor(id), bytes);
            try { Load(id); throw new InvalidDataException(); }
            catch (CryptographicException) { Console.WriteLine("DPAPI OK; tamper rejected"); }
        }
        finally { Forget(id); }
    }
}
