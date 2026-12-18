using FraDrive.Core;
using Xunit;
namespace FraDrive.Tests;
public class MegaTransferLimitTests
{
    [Fact] public void FixedSignalOnlyAndCooldown()
    {
        var s=new MegaTransferLimitState();var now=DateTimeOffset.FromUnixTimeSeconds(1000);
        s.Observe("ERROR : file FRA_MEGA_TRANSFER_LIMIT 1060");
        Assert.Null(s.Notice(now));
        s.Observe("FRA_MEGA_TRANSFER_LIMIT 1060");
        Assert.True(s.Active(now));Assert.Contains("HTTP 509",s.Notice(now));
        Assert.False(s.Active(now.AddMinutes(1)));Assert.Contains("Tente novamente",s.Notice(now.AddMinutes(1)));
        s.Observe("FRA_MEGA_TRANSFER_CLEAR file");Assert.NotNull(s.Notice(now));
        s.Observe("FRA_MEGA_TRANSFER_CLEAR");Assert.Null(s.Notice(now));
    }
    [Theory]
    [InlineData("FRA_MEGA_TRANSFER_LIMIT -1")]
    [InlineData("FRA_MEGA_TRANSFER_LIMIT 999999999999999999")]
    [InlineData("FRA_MEGA_TRANSFER_LIMIT 1060 private")]
    public void RejectsMalformedSignal(string line)
    {
        var s=new MegaTransferLimitState();s.Observe(line);Assert.Null(s.Notice(DateTimeOffset.UtcNow));
    }
}