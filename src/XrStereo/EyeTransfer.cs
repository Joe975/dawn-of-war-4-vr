namespace DawnOfWar4Vr.XrStereo;

internal static class EyeTransfer
{
    // A battle-only timing probe. Preserve the normal order when an
    // intermediate event depends on the left eye being drawn first.
    internal static int FirstEye(bool rightFirst, bool inline, bool separate, bool twoCameras, bool flush) =>
        rightFirst && !inline && separate && twoCameras && !flush ? 1 : 0;

    // The menu layer uses the runtime's original FOV. It has no compositor
    // flip to compensate for the bottom-up D3D11 image.
    internal static string Method(bool menu, string requested) =>
        menu && requested == "Fov" ? "Rows" : requested;
}
