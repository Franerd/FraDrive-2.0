namespace FraDrive.Core;

// Only a preliminary check. The engine must still prevent new writes and recheck.
public readonly record struct MountState(
    bool Current, bool Online, bool RemoteConfirmed,
    int OpenFiles, int Pending, int Active, int Errors)
{
    public bool CanRequestUnmount => Current && Online && RemoteConfirmed
        && OpenFiles == 0 && Pending == 0 && Active == 0 && Errors == 0;
}
