namespace DawnOfWar4Vr.XrStereo;

// Permit another Unity tick while an old render event is still queued.
// Only Ready permits xrWaitFrame or reuse of an eye target. The hard
// timeout is cumulative across all ticks waiting for the same submit callback.
internal sealed class SubmitGate
{
    public enum Result { Ready, Wait, Defer, Failed }
    double? start;
    public Result Poll(bool pending, double nowMs, int waitMs, int timeoutMs)
    {
        if (!pending)
        {
            start = null;
            return Result.Ready;
        }
        start ??= nowMs;
        double elapsed = nowMs - start.Value;
        if (elapsed >= timeoutMs) return Result.Failed;
        return elapsed >= waitMs ? Result.Defer : Result.Wait;
    }
}
