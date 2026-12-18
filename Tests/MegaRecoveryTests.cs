using FraDrive.Core;
using Xunit;

public sealed class MegaRecoveryTests
{
    [Theory]
    [InlineData(true,true,0,0,0,0,true)]
    [InlineData(false,true,0,0,0,0,false)]
    [InlineData(true,false,0,0,0,0,false)]
    [InlineData(true,true,1,0,0,0,false)]
    [InlineData(true,true,0,1,0,0,false)]
    [InlineData(true,true,0,0,1,0,false)]
    [InlineData(true,true,0,0,0,1,false)]
    [InlineData(true,true,-1,0,0,0,false)]
    public void RequiresQuietMount(bool uncertain,bool session,int writers,int cache,int transfers,int uploading,bool expected)
        =>Assert.Equal(expected,MegaRecoveryPolicy.CanRemount(uncertain,session,writers,cache,transfers,uploading));

    [Fact]
    public void BoundedRetryWithBackoff()
    {
        Assert.Equal(3,MegaRecoveryPolicy.MaxAttempts);
        Assert.True(MegaRecoveryPolicy.Delay(0)<MegaRecoveryPolicy.Delay(1));
        Assert.True(MegaRecoveryPolicy.Delay(1)<MegaRecoveryPolicy.Delay(2));
    }
}
