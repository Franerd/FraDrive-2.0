using FraDrive.Core;
using Xunit;

namespace FraDrive.Tests;

public class DrainTests
{
    [Theory]
    [InlineData(true, 0, 0, true, true)]
    [InlineData(false, 0, 0, true, false)]
    [InlineData(true, 1, 0, true, false)]
    [InlineData(true, 0, 1, true, false)]
    [InlineData(true, -1, 0, true, false)]
    [InlineData(true, 0, 0, false, false)]
    public void RequireBarrierAndConfirmation(bool locked, int open, int queued, bool confirmed, bool expected)
    {
        var state = new MountState(true, true, confirmed, open, queued, 0, 0);
        Assert.Equal(expected, new DrainCheck(state, locked).AllowsUnmountOrUpdate);
    }

    [Fact]
    public void UnknownBlocksBoth() => Assert.False(default(DrainCheck).AllowsUnmountOrUpdate);
}
