using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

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
    static readonly TerrainBudget terrainBudget = new();
    static readonly OutlineBudget outlineBudget = new();
    static bool terrainLogged, outlinesLogged;
    public static int CascadeProfiles => cascades.Count;
    public static int TerrainsChanged => terrainBudget.Count;
    public static int OutlineVolumesChanged => outlineBudget.VolumesChanged;
    public static int OutlinePassesChanged => outlineBudget.PassesChanged;

    sealed class UnityTerrainAdapter : ITerrainTarget
    {
        readonly Terrain t;
        public UnityTerrainAdapter(Terrain terrain) => t = terrain;
        public object Key => t != null ? t.Pointer : null;
        public bool Alive => t != null;
        public float HeightmapPixelError { get => t.heightmapPixelError; set => t.heightmapPixelError = value; }
        public int HeightmapMaximumLOD { get => t.heightmapMaximumLOD; set => t.heightmapMaximumLOD = value; }
        public bool DrawInstanced { get => t.drawInstanced; set => t.drawInstanced = value; }
        public int ShadowCastingMode { get => (int)t.shadowCastingMode; set => t.shadowCastingMode = (UnityEngine.Rendering.ShadowCastingMode)value; }
    }

    sealed class UnityOutlinePassAdapter : IOutlinePassTarget
    {
        readonly CustomPass pass;
        readonly IntPtr fieldPtr;
        public UnityOutlinePassAdapter(CustomPass p, IntPtr f) { pass = p; fieldPtr = f; }
        public object Key => pass != null ? pass.Pointer : null;
        public bool Alive => pass != null && fieldPtr != IntPtr.Zero;
        public unsafe int LayerMask
        {
            get { int v = 0; IL2CPP.il2cpp_field_get_value(pass.Pointer, fieldPtr, &v); return v; }
            set { IL2CPP.il2cpp_field_set_value(pass.Pointer, fieldPtr, &value); }
        }
    }

    sealed class UnityOutlineVolumeAdapter : IOutlineVolumeTarget
    {
        readonly CustomPassVolume vol;
        readonly List<IOutlinePassTarget> passes = new();
        public UnityOutlineVolumeAdapter(CustomPassVolume v)
        {
            vol = v;
            var list = v?.customPasses;
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (p == null) continue;
                var klass = IL2CPP.il2cpp_object_get_class(p.Pointer);
                var field = klass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(klass, "_layerMask") : IntPtr.Zero;
                if (field != IntPtr.Zero) passes.Add(new UnityOutlinePassAdapter(p, field));
            }
        }
        public object Key => vol != null ? vol.Pointer : null;
        public bool Alive => vol != null;
        public string Name => vol != null ? vol.name : "";
        public bool Enabled { get => vol.enabled; set => vol.enabled = value; }
        public IEnumerable<IOutlinePassTarget> Passes => passes;
    }

    static IEnumerable<ITerrainTarget> ActiveTerrains()
    {
        var arr = Terrain.activeTerrains;
        if (arr == null) yield break;
        for (int i = 0; i < arr.Length; i++)
            if (arr[i] != null) yield return new UnityTerrainAdapter(arr[i]);
    }

    static int ActiveTerrainLayerBits()
    {
        int bits = 0;
        var arr = Terrain.activeTerrains;
        if (arr == null) return 0;
        for (int i = 0; i < arr.Length; i++)
            if (arr[i] != null) bits |= 1 << arr[i].gameObject.layer;
        return bits;
    }

    static IEnumerable<IOutlineVolumeTarget> ActiveOutlineVolumes()
    {
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<CustomPassVolume>()))
        {
            var v = o.TryCast<CustomPassVolume>();
            if (v != null) yield return new UnityOutlineVolumeAdapter(v);
        }
    }

    static void LogTerrainsOnce()
    {
        var arr = Terrain.activeTerrains;
        if (terrainLogged || arr == null || arr.Length == 0) return;
        terrainLogged = true;
        var items = new List<string>();
        for (int i = 0; i < arr.Length; i++)
        {
            var t = arr[i];
            if (t == null) continue;
            var td = t.terrainData;
            var res = td != null ? $"{td.heightmapResolution} ({td.size.x:0}x{td.size.z:0})" : "noData";
            items.Add($"{t.name}[layer={t.gameObject.layer}({LayerMask.LayerToName(t.gameObject.layer)}),pe={t.heightmapPixelError:0.#},maxLod={t.heightmapMaximumLOD},inst={t.drawInstanced},shad={t.shadowCastingMode},baseDist={t.basemapDistance:0},hm={res}]");
        }
        XrStereoPlugin.L.LogInfo($"Terrains ({arr.Length}): {string.Join("; ", items)}");
    }

    static void LogOutlinesOnce()
    {
        if (outlinesLogged) return;
        var items = new List<string>();
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<CustomPassVolume>()))
        {
            var v = o.TryCast<CustomPassVolume>();
            if (v == null) continue;
            var pDesc = new List<string>();
            var list = v.customPasses;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var p = list[i];
                    if (p == null) continue;
                    var klass = IL2CPP.il2cpp_object_get_class(p.Pointer);
                    var field = klass != IntPtr.Zero ? IL2CPP.il2cpp_class_get_field_from_name(klass, "_layerMask") : IntPtr.Zero;
                    string maskStr = "-";
                    if (field != IntPtr.Zero)
                    {
                        int m = 0;
                        unsafe { IL2CPP.il2cpp_field_get_value(p.Pointer, field, &m); }
                        maskStr = $"0x{m:X8}";
                    }
                    pDesc.Add($"{p.GetIl2CppType().Name}(en={p.enabled},mask={maskStr})");
                }
            }
            items.Add($"{v.name}[en={v.enabled},pt={v.injectionPoint},outline={OutlineBudget.IsOutlineVolume(v.name)},passes={string.Join("+", pDesc)}]");
        }
        if (items.Count == 0) return;
        outlinesLogged = true;
        XrStereoPlugin.L.LogInfo($"CustomPassVolumes ({items.Count}): {string.Join("; ", items)}");
    }

    public static void SetBattleCuts(bool battle, TerrainConfig terrainWant, OutlineMode outlineWant)
    {
        if (battle) { LogTerrainsOnce(); LogOutlinesOnce(); }
        else { terrainLogged = false; outlinesLogged = false; }
        var tCfg = battle ? terrainWant : TerrainConfig.Default;
        if (terrainBudget.Update(tCfg, ActiveTerrains))
            XrStereoPlugin.L.LogInfo($"TerrainBudget active={tCfg.Active} pe={tCfg.PixelError} maxLod={tCfg.MaxLod} inst={tCfg.DrawInstanced} noShad={tCfg.DisableShadows}: {terrainBudget.Count} terrains.");
        var oMode = battle ? outlineWant : OutlineMode.Default;
        int tBits = battle ? ActiveTerrainLayerBits() : 0;
        if (outlineBudget.Update(oMode, tBits, ActiveOutlineVolumes))
            XrStereoPlugin.L.LogInfo($"OutlineBudget mode={oMode} terrainBits=0x{tBits:X8}: {outlineBudget.VolumesChanged} volumes, {outlineBudget.PassesChanged} passes.");
    }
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
