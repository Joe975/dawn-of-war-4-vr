using Il2CppInterop.Runtime;
using UnityEngine;

namespace DawnOfWar4Vr.XrStereo;

// Diagnostic (2026-12-10): how does the game hide units and buildings outside its camera's view? Touch
// BepInEx/xr-renderer-stats.txt (optional content: a label) and the log gets one line tallying every
// Renderer by type, enabled, forceRenderingOff, shadow casting mode and isVisible, plus the layers of
// the renderers that are enabled but shadows-only or forced off. Compare before and after moving the game camera.
internal static class RendererStats
{
    private static float nextPoll;

    public static void Poll()
    {
        if (Time.unscaledTime < nextPoll) return;
        nextPoll = Time.unscaledTime + 0.5f;
        var path = Path.Combine(BepInEx.Paths.BepInExRootPath, "xr-renderer-stats.txt");
        if (!File.Exists(path)) return;
        var label = File.ReadAllText(path).Trim();
        File.Delete(path);
        var tally = new SortedDictionary<string, int>();
        var layers = new SortedDictionary<string, int>();
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Renderer>()))
        {
            var r = o.TryCast<Renderer>();
            if (r == null) continue;
            var type = r.GetIl2CppType().Name;
            var key = $"{type}|{(r.enabled ? "on" : "off")}|{(r.forceRenderingOff ? "forcedOff" : "-")}|{r.shadowCastingMode}|{(r.isVisible ? "vis" : "notvis")}";
            tally[key] = tally.TryGetValue(key, out var n) ? n + 1 : 1;
            if (r.enabled && (r.forceRenderingOff || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly))
            {
                var lk = $"{LayerMask.LayerToName(r.gameObject.layer)}:{(r.forceRenderingOff ? "forcedOff" : "shadowsOnly")}";
                layers[lk] = layers.TryGetValue(lk, out var m) ? m + 1 : 1;
            }
        }
        XrStereoPlugin.L.LogInfo($"Renderer stats [{label}]: {string.Join("; ", tally.Select(kv => $"{kv.Key}={kv.Value}"))} || hidden-by-layer: {string.Join("; ", layers.Select(kv => $"{kv.Key}={kv.Value}"))}");
    }
}
