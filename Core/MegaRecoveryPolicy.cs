namespace FraDrive.Core;

public static class MegaRecoveryPolicy
{
    // Dirty queue items are not open handles. Require a quiet mount before graceful quit.
    public static bool CanRemount(bool uncertain,bool sessionAvailable,int writers,int cacheOpens,int transfers,int uploading)
        =>uncertain && sessionAvailable && writers==0 && cacheOpens==0 && transfers==0 && uploading==0;
    public const int MaxAttempts=3;
    public static TimeSpan Delay(int failures)=>TimeSpan.FromSeconds(failures switch{<=0=>2,1=>10,_=>30});
}
