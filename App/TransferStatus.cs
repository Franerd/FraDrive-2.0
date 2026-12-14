using System.Diagnostics;
using System.Text.Json;
namespace FraDrive;

sealed partial class MountEngine
{
    internal static int RateLimit, DiskLimit=2, Retention=1;
    readonly int diskGiB=DiskLimit, minutes=Retention;
    long DiskBytes => diskGiB==0 ? -1L : (long)diskGiB<<30;
    long AgeNs => minutes*60_000_000_000L;
    void ApplyLimits(ProcessStartInfo cfg)
    {
        var args=cfg.ArgumentList;
        if(RateLimit>0 && !args.Contains("--bwlimit"))
        {
            args.Add("--bwlimit"); args.Add(RateLimit+"M");
        }
        if(!Writable || args[0]=="rcd") return;
        args.Add("--vfs-cache-min-free-space");args.Add("15G");
        if(diskGiB>0){args.Add("--vfs-cache-max-size");args.Add(diskGiB+"G");}
        args.Add("--vfs-cache-max-age");args.Add(minutes+"m");
    }

    internal async Task<string> Snapshot()
    {
        var rows=new List<string>{Root[..2]+(Writable?"   Leitura e escrita":"   Somente leitura")};
        try
        {
            if(Writable)
            {
                var disk=(await Call("vfs/stats")).GetProperty("diskCache");
                rows.Add($"Cache • {disk.GetProperty("bytesUsed").GetInt64()/1048576d:N1} MiB   •   {disk.GetProperty("erroredFiles")} com erro");
                rows.Add(Path.GetDirectoryName(cacheLock!.Name)!);
                var items=(await Call("vfs/queue")).GetProperty("queue");
                if(items.ValueKind==JsonValueKind.Array)
                    foreach(var item in items.EnumerateArray()){
                        var status=item.GetProperty("uploading").GetBoolean() ? "Enviando" :
                            item.TryGetProperty("tries",out var n) && n.GetInt32()>0 ? "Nova tentativa" : "Na fila";
                        rows.Add(status+"   "+item.GetProperty("name").GetString());
                    }
            }
            var live=await Stats();
            if(live.Count>0) rows.Add($"Em trânsito   {live.Name}   •   {live.Speed/1048576:N2} MiB/s");
            var history=(await Call("core/transferred")).GetProperty("transferred");
            if(history.ValueKind==JsonValueKind.Array)
                foreach(var entry in history.EnumerateArray().Reverse().Where(x=>!x.TryGetProperty("checked",out var check)||check.ValueKind!=JsonValueKind.True).Take(20)){
                    var ok=entry.TryGetProperty("error",out var error) && (error.ValueKind==JsonValueKind.Null || error.ValueKind==JsonValueKind.String && string.IsNullOrEmpty(error.GetString()));
                    rows.Add((ok?"Concluído":"Erro • confira a conexão e a cota")+"   "+entry.GetProperty("name").GetString());
                }
        }
        catch { rows.Add("Consulta incompleta. Confira a conexão e atualize a fila."); }
        return string.Join(Environment.NewLine,rows);
    }
}
