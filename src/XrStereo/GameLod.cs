using HarmonyLib;
using KingArt.Dow.Pool;

namespace DawnOfWar4Vr.XrStereo;

// GameMinLod (2026-12-10). The game picks a visibility LOD per unit/building from its own RTS camera
// (KingArt.Dow.Pool.CameraCullingLODSystem[index]); objects outside that ~26 deg view get None and stop drawing.
// With the eyes locked on the HQ (AnchorLock) and the game camera moved one view up the map, the HQ and the
// squad vanished from the eye image; with None raised to Low they stayed (tools/xr_cull.sh, launch 11).
// About 2900 None results per 5 s at match start. Empty GameMinLod: the game's choice (still counted for the log).
internal static class GameLod
{
    private static bool patched;
    internal static bool StereoActive;
    private static readonly int[] raised = new int[1];
    private static float nextLog;

    public static void EnsurePatched()
    {
        if (patched) return;
        patched = true;
        try
        {
            var h = new Harmony("local.dow4vr.xr-stereo.lod");
            // Direct lookups: AccessTools.TypeByName scans every assembly and logs type-load errors.
            var c = Type.GetType("KingArt.Dow.Pool.CameraCullingLODSystem, Assembly-CSharp", false);
            var g = c == null ? null : AccessTools.Method(c, "get_Item");
            if (g != null) h.Patch(g, postfix: new HarmonyMethod(typeof(GameLod), nameof(ItemPost)));
            XrStereoPlugin.L.LogInfo($"GameMinLod: CameraCullingLODSystem.get_Item {(g != null ? "patched" : "NOT FOUND")}.");
        }
        catch (Exception ex) { XrStereoPlugin.L.LogWarning($"GameMinLod patch failed: {ex}"); }
    }

    private static readonly int[] itemCounts = new int[5];

    // CameraCullingLODSystem[index]: the LOD the game's camera-based culling chose for one object.
    private static void ItemPost(int __0, ref VisibilityLOD __result)
    {
        try
        {
            var i = (int)__result;
            if (i >= 0 && i < itemCounts.Length) itemCounts[i]++;
            var min = XrStereoPlugin.GameMinLod.Value;
            if (StereoActive && !string.IsNullOrEmpty(min) && Enum.TryParse<VisibilityLOD>(min, true, out var want) &&
                !CrowdProfile.Apply(__0, ref __result, want) && __result < want)
            {
                __result = want;
                raised[0]++;
            }
        }
        catch { }
    }

    public static void Log()
    {
        if (UnityEngine.Time.unscaledTime < nextLog) return;
        nextLog = UnityEngine.Time.unscaledTime + 5f;
        if (itemCounts.Sum() == 0) return;
        XrStereoPlugin.L.LogInfo($"Game visibility LOD (5 s): CameraCullingLODSystem[i] None/Low/Med/High/Highest {string.Join("/", itemCounts)}; " +
            $"raised to {XrStereoPlugin.GameMinLod.Value}: {raised[0]}.");
        Array.Clear(itemCounts); raised[0] = 0;
    }
}
