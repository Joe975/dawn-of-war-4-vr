using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace DawnOfWar4Vr.XrStereo;

// Measurement switches for per-pass costs (2026-12-10). EyeFrameSettingsOff turned out to have no
// effect in this game (eye image unchanged with OpaqueObjects "off", corr 0.998), so passes are
// switched at their source instead: deactivate HDRP volume components (VolumeOff) or drop light
// shadows (LightShadowsOff). Both affect every camera; with FlatView=false only the eyes render the
// battlefield. Everything is restored when the setting is cleared.
internal static class Toggles
{
    private static string appliedVolumes = "", appliedShadows = "", appliedCameras = "";
    private static readonly List<Camera> disabledCameras = new();
    private static readonly List<VolumeComponent> disabledComponents = new();
    private static readonly List<Behaviour> disabledBehaviours = new();
    private static bool listedTypes;
    private static readonly List<(Light light, LightShadows shadows)> changedLights = new();

    static readonly ShadowBudget shadowBudget = new();
    static readonly CascadeBudget cascades = new();
    public static int CascadeProfiles => cascades.Count;
    static IEnumerable<UnityEngine.Rendering.HighDefinition.HDShadowSettings> ShadowProfiles()
    {
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Volume>()))
        {
            var v = o.TryCast<Volume>();
            if (v == null || !v.isActiveAndEnabled || v.sharedProfile == null) continue;
            var list = v.sharedProfile.components;
            for (int i = 0; i < list.Count; ++i)
                if (list[i].active && list[i].TryCast<UnityEngine.Rendering.HighDefinition.HDShadowSettings>() is { } s)
                    yield return s;
        }
    }

    public static void SetRange(float factor, int limit = 0)
    {
        if (cascades.Update(limit, ShadowProfiles))
            XrStereoPlugin.L.LogInfo($"ShadowCascades {limit}: {cascades.Count} changed HDRP overrides.");
        if (shadowBudget.Update(factor, ShadowProfiles))
            XrStereoPlugin.L.LogInfo($"ShadowRangeFactor {factor}: {shadowBudget.Count} HDRP overrides.");
    }

    public static void Apply()
    {
        var volumes = XrStereoPlugin.VolumeOff.Value ?? "";
        if (Motion.ClearFocus) volumes += ",DepthOfField";
        if (volumes != appliedVolumes) { ApplyVolumes(volumes); appliedVolumes = volumes; }
        var shadows = XrStereoPlugin.LightShadowsOff.Value ?? "";
        if (shadows != appliedShadows) { ApplyShadows(shadows); appliedShadows = shadows; }
        var cameras = XrStereoPlugin.CamerasOff.Value ?? "";
        if (cameras != appliedCameras) { ApplyCameras(cameras); appliedCameras = cameras; }
    }

    // CamerasOff: disable enabled game cameras by exact name (measuring per-camera cost of the game's
    // own cameras; the battle camera is handled by FlatView).
    private static void ApplyCameras(string list)
    {
        foreach (var c in disabledCameras) if (c != null) c.enabled = true;
        disabledCameras.Clear();
        var want = Names(list);
        if (want.Count == 0) { XrStereoPlugin.L.LogInfo("CamerasOff: all restored."); return; }
        foreach (var c in Camera.allCameras)
        {
            if (c == null || !want.Contains(c.name) || c.name.StartsWith("DoW4VR")) continue;
            c.enabled = false;
            disabledCameras.Add(c);
        }
        XrStereoPlugin.L.LogInfo($"CamerasOff [{list}]: disabled {disabledCameras.Count} cameras.");
    }

    private static HashSet<string> Names(string list) =>
        new(list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

    private static void ApplyVolumes(string list)
    {
        foreach (var c in disabledComponents) if (c != null) c.active = true;
        disabledComponents.Clear();
        foreach (var b in disabledBehaviours) if (b != null) b.enabled = true;
        disabledBehaviours.Clear();
        if (!listedTypes) { listedTypes = true; ListVolumeTypes(); }
        var want = Names(list);
        if (want.Count == 0) { XrStereoPlugin.L.LogInfo("VolumeOff: all restored."); return; }
        var seen = new List<string>();
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Volume>()))
        {
            var v = o.TryCast<Volume>();
            var profile = v?.sharedProfile;
            if (profile == null || !v.isActiveAndEnabled) continue;
            var comps = profile.components;
            for (var i = 0; i < comps.Count; i++)
            {
                var c = comps[i];
                var type = c.GetIl2CppType().Name;
                if (!want.Contains(type) || !c.active) continue;
                c.active = false;
                disabledComponents.Add(c);
                seen.Add($"{v.name}/{type}");
            }
        }
        // CustomPassVolume: the game's own HDRP custom passes (behaviours, not profile components).
        // "CustomPassVolume" switches all; "CustomPassVolume:<name prefix>" only matching objects.
        var prefixes = want.Where(w => w.StartsWith("CustomPassVolume:", StringComparison.OrdinalIgnoreCase)).Select(w => w.Substring(17)).ToList();
        if (want.Contains("CustomPassVolume") || prefixes.Count > 0)
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UnityEngine.Rendering.HighDefinition.CustomPassVolume>()))
            {
                var b = o.TryCast<UnityEngine.Rendering.HighDefinition.CustomPassVolume>();
                if (b == null || !b.enabled) continue;
                if (!want.Contains("CustomPassVolume") && !prefixes.Any(px => b.name.StartsWith(px, StringComparison.OrdinalIgnoreCase))) continue;
                b.enabled = false;
                disabledBehaviours.Add(b);
                seen.Add($"{b.name}/CustomPassVolume");
            }
        XrStereoPlugin.L.LogInfo($"VolumeOff [{list}]: deactivated {seen.Count}: {string.Join(", ", seen)}");
    }

    private static void ListVolumeTypes()
    {
        var types = new SortedSet<string>();
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Volume>()))
        {
            var v = o.TryCast<Volume>();
            var profile = v?.sharedProfile;
            if (profile == null) continue;
            var comps = profile.components;
            for (var i = 0; i < comps.Count; i++) types.Add($"{comps[i].GetIl2CppType().Name}{(comps[i].active ? "" : "(inactive)")}{(v.isActiveAndEnabled ? "" : "@disabledVolume")}");
        }
        var custom = 0;
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UnityEngine.Rendering.HighDefinition.CustomPassVolume>())) custom++;
        XrStereoPlugin.L.LogInfo($"Volume component types: {string.Join(", ", types)}; CustomPassVolume objects: {custom}");
    }

    private static void ApplyShadows(string list)
    {
        foreach (var (light, shadows) in changedLights) if (light != null) light.shadows = shadows;
        changedLights.Clear();
        var want = Names(list);
        if (want.Count == 0) { XrStereoPlugin.L.LogInfo("LightShadowsOff: all restored."); return; }
        int dir = 0, punctual = 0;
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Light>()))
        {
            var l = o.TryCast<Light>();
            if (l == null || l.shadows == LightShadows.None) continue;
            var isDir = l.type == LightType.Directional;
            if (isDir ? !want.Contains("Directional") : !want.Contains("Punctual")) continue;
            changedLights.Add((l, l.shadows));
            l.shadows = LightShadows.None;
            if (isDir) dir++; else punctual++;
        }
        XrStereoPlugin.L.LogInfo($"LightShadowsOff [{list}]: directional {dir}, punctual {punctual} lights changed.");
    }
}
