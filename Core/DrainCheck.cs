namespace FraDrive.Core;

public readonly record struct DrainCheck(MountState State, bool ExclusiveBarrierHeld)
{
    // Keep the barrier until the mount has disappeared. Unknown counts use -1.
    public bool AllowsUnmountOrUpdate => ExclusiveBarrierHeld && State.CanRequestUnmount;
}
