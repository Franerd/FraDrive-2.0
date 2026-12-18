using System.Text.Json;

namespace FraDrive.Core;

public sealed record QueueOptions(int Rate, int Disk, int Minutes)
{
    public static QueueOptions Default => new(0, 2, 1);
    static bool Allowed(int n) => n is 0 or 1 or 2 or 5 or 10 or 25 or 50 or 100;
    bool Valid => Allowed(Rate) && Allowed(Disk) && Minutes is 1 or 5 or 15 or 30 or 60 or 180;

    public static QueueOptions Load(string file)
    {
        try
        {
            var value=JsonSerializer.Deserialize<QueueOptions>(File.ReadAllBytes(file));
            if (value is { Valid:true }) return value;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return Default;
    }

    public void Save(string file)
    {
        if (!Valid) throw new InvalidDataException();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp=file+"."+Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(this));
            File.Move(tmp,file,true);
        }
        finally { File.Delete(tmp); }
    }
}
