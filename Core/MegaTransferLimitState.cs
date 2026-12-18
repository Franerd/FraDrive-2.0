using System.Globalization;

namespace FraDrive.Core;

// Read only the dedicated motor signal, never arbitrary filenames or HTTP logs.
public sealed class MegaTransferLimitState
{
    const string Prefix="FRA_MEGA_TRANSFER_LIMIT ";
    long untilUnix;
    public void Observe(string line)
    {
        if(line=="FRA_MEGA_TRANSFER_CLEAR"){Interlocked.Exchange(ref untilUnix,0);return;}
        if(!line.StartsWith(Prefix,StringComparison.Ordinal))return;
        var value=line.AsSpan(Prefix.Length);
        if(!long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var seconds)||seconds<=0||seconds>253402300799L)return;
        Interlocked.Exchange(ref untilUnix,seconds);
    }
    public bool Active(DateTimeOffset now)=>Interlocked.Read(ref untilUnix)>now.ToUnixTimeSeconds();
    public string? Notice(DateTimeOffset now)
    {
        long seconds=Interlocked.Read(ref untilUnix);
        if(seconds==0)return null;
        if(seconds<=now.ToUnixTimeSeconds())return "MEGA HTTP 509: a pausa terminou. Tente novamente; a origem e a fila foram preservadas.";
        var local=DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime();
        return "MEGA HTTP 509: limite de transferência do provedor. Aguarde até "+local.ToString("dd/MM HH:mm",CultureInfo.InvariantCulture)+
            " para tentar novamente. Isso não indica disco cheio. Preserve a origem e a fila.";
    }
}