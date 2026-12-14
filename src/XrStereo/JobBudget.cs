using Unity.Jobs.LowLevel.Unsafe;

namespace DawnOfWar4Vr.XrStereo;

// The Unity worker pool is process-wide. Only change it during an
// explicit battle experiment. Relinquish ownership on external change.
internal sealed class JobBudget
{
    private int saved, applied, lastRequest;

    internal void Update(bool battle, int request)
    {
        int next = battle && request > 0 ? request : 0;
        if (next == lastRequest) return;
        lastRequest = next;
        var current = JobsUtility.JobWorkerCount;
        if (applied != 0 && current != applied) applied = 0;
        if (next > JobsUtility.JobWorkerMaximumCount) next = 0;
        if (next == 0)
        {
            if (applied != 0) JobsUtility.JobWorkerCount = saved;
            applied = 0;
            return;
        }
        if (current == next) return;
        if (applied == 0) saved = current;
        JobsUtility.JobWorkerCount = next;
        applied = next;
    }
}
