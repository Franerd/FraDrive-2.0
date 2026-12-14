using FraDrive.Core;
using Xunit;

public class DetachTests
{
    static readonly DetachRequest Request = new("arquivo.bin", new(true,true,false,0,0,1,0),true,true,true);

    [Fact]
    public void ConfirmOnlyReleasesLetter()
    {
        Assert.Contains("arquivo.bin",Request.Message);
        Assert.True(Request.Accept(true,Request));
        Assert.False(Request.Accept(false,Request));
        Assert.False(new DrainCheck(Request.State,true).AllowsUnmountOrUpdate);
    }
    [Fact]
    public void ChangedOrUnsafeStateCannotReuseConsent()
    {
        Assert.False(Request.Accept(true,Request with {FileName="outro.bin"}));
        Assert.False((Request with {Persisted=false}).CanAsk);
        Assert.False((Request with {Frozen=false}).CanAsk);
        Assert.False((Request with {EngineRunning=false}).CanAsk);
        Assert.False((Request with {State=default}).CanAsk);
        Assert.False((Request with {State=Request.State with {OpenFiles=1}}).CanAsk);
    }
}
