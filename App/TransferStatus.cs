using System.Diagnostics;
using System.Text.Json;
namespace FraDrive;

sealed partial class MountEngine
{
    static readonly string SettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FraDrive2","queue-v1.json");
    static FraDrive.Core.QueueOptions options = FraDrive.Core.QueueOptions.Load(SettingsPath);
    internal static int RateLimit => options.Rate;
    internal static int DiskLimit => options.Disk;
    internal static int Retention => options.Minutes;
    internal static void SaveQueue(FraDrive.Core.QueueOptions next)
    {
        next.Save(SettingsPath);
        options = next;
    }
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
        if(!Writable) return;
        args.Add("--transfers"); args.Add("2");
        if(args[0]=="rcd") return;
        args.Add("--vfs-cache-poll-interval"); args.Add("5s");
        args.Add("--temp-dir");args.Add(Path.GetDirectoryName(cacheLock!.Name)!);
        args.Add("--vfs-cache-min-free-space");args.Add("15G");
        if(diskGiB>0){args.Add("--vfs-cache-max-size");args.Add(diskGiB+"G");}
        args.Add("--vfs-cache-max-age");args.Add(minutes+"m");
    }

    internal async Task<string> Snapshot()
    {
        var rows=new List<string>{Root[..2]+(Writable?"   Leitura e escrita":"   Somente leitura")};
        try
        {
            if(Writable) rows.Add(RouteText);
            if(HasProtectedRecords)rows.AddRange(ProtectedRows());
            if(TeraDirectPending)rows.Add("TeraBox: envio direto pendente. Preserve a origem e use Retomar envio.");
            if(DirectFailure) rows.Add("Falha de escrita direta. Conserve a origem, confira o destino e remonte com fila. O item não foi reenfileirado.");
            if(Writable && !Streaming)
            {
                var disk=(await Call("vfs/stats")).GetProperty("diskCache");
                rows.Add($"Cache • {disk.GetProperty("bytesUsed").GetInt64()/1048576d:N1} MiB   •   {disk.GetProperty("erroredFiles")} com erro");
                var folder=Path.GetDirectoryName(cacheLock!.Name)!;
                rows.Add(folder);
                var free=new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
                rows.Add($"{disk.GetProperty("uploadsQueued")} na fila • {disk.GetProperty("uploadsInProgress")} em envio • {free/1073741824d:N1} GiB livres");
                if(free < (15L<<30) || (disk.TryGetProperty("outOfSpace",out var low) && low.ValueKind==JsonValueKind.True))
                    rows.Add("Espaço baixo. Pause novas cópias e aguarde os envios. Não apague a fila.");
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
                    if(ProtectedStreaming && entry.GetProperty("name").GetString()?.Contains(".fradrive-incomplete-",StringComparison.Ordinal)==true)continue;
                    var ok=entry.TryGetProperty("error",out var error) && (error.ValueKind==JsonValueKind.Null || error.ValueKind==JsonValueKind.String && string.IsNullOrEmpty(error.GetString()));
                    rows.Add((entry.GetProperty("name").GetString()?.Contains(".fradrive-incomplete-",StringComparison.Ordinal)==true ? "Envio provisório • confira a confirmação" : ok ? Streaming ? "Confira o destino" : "Concluído" : "Erro • confira a conexão e a cota")+"   "+entry.GetProperty("name").GetString());
                }
        }
        catch { rows.Add("Consulta incompleta. Confira a conexão e atualize a fila."); }
        return string.Join(Environment.NewLine,rows);
    }
}
