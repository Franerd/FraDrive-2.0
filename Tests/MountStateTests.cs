using FraDrive.Core;
using Xunit;

namespace FraDrive.Tests;

public class MountStateTests
{
    private static readonly MountState Clean = new(true, true, true, 0, 0, 0, 0);

    [Fact]
    public void ConfirmedIdleMountAllowsRequest() => Assert.True(Clean.CanRequestUnmount);

    public static TheoryData<MountState> Blocked => new()
    {
        default(MountState),
        Clean with { Current = false },
        Clean with { Online = false },
        Clean with { RemoteConfirmed = false },
        Clean with { OpenFiles = 1 },
        Clean with { Pending = 1 },
        Clean with { Active = 1 },
        Clean with { Errors = 1 },
        Clean with { Pending = -1 }
    };

    [Theory]
    [MemberData(nameof(Blocked))]
    public void UnsafeOrUnknownStateBlocksRequest(MountState state) =>
        Assert.False(state.CanRequestUnmount);
}
