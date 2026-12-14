using System;
using System.IO;

namespace DawnOfWar4Vr.XrStereo;

internal static class LiveConfig
{
    public static bool Poll(ref DateTime previous, DateTime stamp, Action reload)
    {
        if (previous == default) { previous = stamp; return false; }
        if (stamp == previous) return false;
        try { reload(); }
        // A live writer may still own the file. Leave this change pending
        // for the next normal poll, without sleeping on the rendering thread.
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33) { return false; }
        previous = stamp;
        return true;
    }
}