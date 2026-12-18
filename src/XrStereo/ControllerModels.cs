using BepInEx.Configuration;
using Il2CppInterop.Runtime;
using KingArt.Dow.ArmyPainter;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using N3 = System.Numerics.Vector3;
using NQ = System.Numerics.Quaternion;

namespace DawnOfWar4Vr.XrStereo;

// Game props on the controllers (2026-12-18): power fist on the left, bolt pistol on the
// right. Loaded at runtime from the player's own install through the game's Addressables.
// A key the catalog doesn't know, a failed load or a bad fit setting leaves that hand
// without a prop; the lasers keep working. The props are world objects lit by the game,
// enabled only while the eye cameras render, so the desktop view never shows them.
internal static class ControllerModels
{
    const string Root = "Packages/com.kingart.actors.spacemarines/";
    const string LaserKey = "Packages/com.kingart.vfx/Prefabs/Shuriken/UnitEffects/WeaponEffects/LaserPointer_Red_Base.prefab";

    sealed class Side
    {
        public string Name;
        public ConfigEntry<string> Key, Pivot, Euler, Offset, Muzzle, Colour, Textures;
        public ConfigEntry<float> Scale;
        public string LoadedKey, State = "idle";
        public AsyncOperationHandle<GameObject> Handle;
        public bool Loading, HasHandle;
        public float LoadStarted, NextLog;
        public GameObject Prefab, Object;
        public Material Material;
        public Renderer[] Renderers = Array.Empty<Renderer>();
        public int PlacedFrame = -1;
        public PropFit? Fit;
        public string FitText;
        // The unit's paint data: its colour, surface and normal maps and the game's material.
        public string TexKey, TexState = "idle";
        public AsyncOperationHandle<ArmyPainterModelData> TexHandle;
        public bool TexLoading, TexHasHandle;
        public float TexStarted, TexNextLog;
        public Material Source;
        public PropLook? Worn;
    }

    static ConfigEntry<string> mode, laserStyle, look;
    static ConfigEntry<float> metallic, smoothness;
    static ConfigEntry<bool> useMask, useNormal;
    internal static ConfigEntry<float> GameLaserRadius, GameLaserCore, GameLaserScroll, GameLaserCoreWhite;
    static readonly Side[] sides = new Side[2];
    static bool faulted;
    static float nextTry;

    // Laser textures from the game's weapon laser sight.
    static AsyncOperationHandle<GameObject> laserHandle;
    static bool laserLoading;
    static string laserState = "idle";
    static float laserStarted, laserLog;
    internal static ConfigEntry<float> LoadWait;

    // True once a load has finished. Logs progress every 2 s. If the handle still
    // isn't done after LoadWait seconds, block once on it (one hitch) and log the result.
    static bool Finished<T>(string what, ref AsyncOperationHandle<T> handle, float started, ref float nextLog) where T : UnityEngine.Object
    {
        if (handle.IsDone) return true;
        float now = Time.unscaledTime;
        if (now >= nextLog)
        {
            nextLog = now + 2;
            XrStereoPlugin.L.LogInfo($"Prop load {what}: waiting {now - started:F1} s valid={handle.IsValid()} " +
                $"status={handle.Status} percent={handle.PercentComplete:F2}");
        }
        if (now - started < LoadWait.Value) return false;
        XrStereoPlugin.L.LogInfo($"Prop load {what}: blocking on completion");
        var result = handle.WaitForCompletion();
        XrStereoPlugin.L.LogInfo($"Prop load {what}: done={handle.IsDone} status={handle.Status} result={(result == null ? "null" : result.name)}");
        return true;
    }
    internal static Texture LaserTexture, LaserNoise;

    internal static void Bind(ConfigFile cfg)
    {
        mode = cfg.Bind("Hands", "HandModels", "Game", "Game shows the power fist and bolt pistol on the controllers. Off shows lasers only.");
        laserStyle = cfg.Bind("Hands", "LaserStyle", "Game", "Game draws the beam with the game's laser sight textures. Flat draws the plain beam.");
        // Live checks 2026-12-18 (runs props-tex-20261218, props-laser-20261218): Source paints the pistol's
        // army-colour regions cyan (the painter's output isn't bound), and the mask map turned parts of the
        // Game look black. Game without the mask map matched the units on the field.
        look = cfg.Bind("Hands", "PropLook", "Game", "Source uses the unit's material as the game stores it (its own shader and textures). " +
            "Game puts the unit's colour, surface and normal maps on a standard lit material. Plain uses PropColour. " +
            "Each falls back to the next if missing.");
        metallic = cfg.Bind("Hands", "PropMetallic", .35f, "Metallic value of the untextured props.");
        smoothness = cfg.Bind("Hands", "PropSmoothness", .45f, "Smoothness of the untextured props.");
        useMask = cfg.Bind("Hands", "PropMaskMap", false, "PropLook=Game: use the unit's mask map (metallic, occlusion, smoothness). " +
            "Off by default: read as HDRP's layout it turned parts of the props black.");
        useNormal = cfg.Bind("Hands", "PropNormalMap", true, "PropLook=Game: use the unit's normal map.");
        GameLaserRadius = cfg.Bind("Hands", "GameLaserRadius", .003f, "Half width in metres of the textured beam.");
        GameLaserCore = cfg.Bind("Hands", "GameLaserCore", .0006f, "Half width in metres of the beam's bright core. 0 for none.");
        GameLaserCoreWhite = cfg.Bind("Hands", "GameLaserCoreWhite", .3f, "How far the core is lifted from the state colour toward white (0-1). " +
            "1 was the first version and hid the state colour.");
        LoadWait = cfg.Bind("Hands", "PropLoadWait", 5f, "Seconds to wait for an asynchronous prop load before blocking on it once.");
        GameLaserScroll = cfg.Bind("Hands", "GameLaserScroll", .6f, "Noise scroll speed along the beam, in texture repeats per second.");
        sides[0] = BindSide(cfg, "Left",
            Root + "spm_termcptuniq/spm_termcptuniq_base/prefabs/spm_termcptuniq_base_powerfist_LOD0.prefab",
            "-0.73,1.15,0.15", "-90,0,0", HandModel.FistScale, "0,0,-0.02", "", "0.50,0.55,0.66");
        sides[1] = BindSide(cfg, "Right",
            Root + "spm_chaplainuniq/spm_chaplainuniq_base/prefabs/spm_chaplainuniq_base_boltpistol_LOD0.prefab",
            "0,0.17,0", "0,0,0", HandModel.PistolScale, "0,0,-0.05", "0,0.17,0.733", "0.62,0.50,0.32");
    }

    static Side BindSide(ConfigFile cfg, string name, string key, string pivot, string euler, float scale,
        string offset, string muzzle, string colour) => new()
    {
        Name = name,
        Key = cfg.Bind("Hands", name + "Prop", key, $"{name} controller prop: game Addressables key of a prefab with a mesh. Empty for none."),
        Pivot = cfg.Bind("Hands", name + "PropPivot", pivot, "Prop point held at the controller, in the prop's units (x,y,z)."),
        Euler = cfg.Bind("Hands", name + "PropRotation", euler, "Prop rotation in degrees (x,y,z, Unity order) relative to the aim pose."),
        Scale = cfg.Bind("Hands", name + "PropScale", scale, "Metres per prop unit."),
        Offset = cfg.Bind("Hands", name + "PropOffset", offset, "Pivot position in metres in the aim pose (x right, y up, z forward)."),
        Muzzle = cfg.Bind("Hands", name + "PropMuzzle", muzzle, "Prop point where the laser starts, in the prop's units (x,y,z). Empty starts the laser at the controller."),
        Colour = cfg.Bind("Hands", name + "PropColour", colour, "Base colour of the untextured prop (r,g,b, 0-1)."),
        Textures = cfg.Bind("Hands", name + "PropTextures", "Auto", "Game Addressables key of the unit paint data whose maps the prop wears. " +
            "Auto derives it from the prop key (<unit>/shared/<unit>_LOD0.asset). Empty for none."),
    };

    internal static string Settings => $"HandModels={mode.Value} LaserStyle={laserStyle.Value} " +
        $"PropLook={look.Value} " + string.Join(" ", sides.Select(s => $"{s.Name}={s.State}/{s.TexState}"));

    static bool Enabled => !faulted && mode.Value == "Game";
    internal static bool GameLaser => !faulted && laserStyle.Value == "Game" && LaserTexture != null;

    // Beam start along the aim ray in metres for HudOverlay, 0 without a placed prop.
    internal static float BeamStart(int index)
    {
        var side = sides[index];
        return Enabled && side.PlacedFrame == Time.frameCount && side.Object != null && side.Fit is PropFit fit
            ? fit.BeamStart : 0;
    }

    static void Fault(Exception e)
    {
        faulted = true;
        XrStereoPlugin.L.LogError($"Controller props disabled: {e}");
        foreach (var side in sides) if (side?.Object != null) side.Object.SetActive(false);
    }

    // Once per frame from the main loop. Starts and finishes loads without blocking.
    // Resolve keys only in battle, when the game's catalogs are certainly loaded.
    internal static void Tick(bool battle)
    {
        if (faulted || !battle) return;
        try
        {
            if (laserStyle.Value == "Game") PollLaser();
            if (!Enabled) return;
            foreach (var side in sides) { Poll(side); PollTextures(side); }
        }
        catch (Exception e) { Fault(e); }
    }

    static List<UnityEngine.AddressableAssets.ResourceLocators.IResourceLocator> Locators()
    {
        var list = new List<UnityEngine.AddressableAssets.ResourceLocators.IResourceLocator>();
        var items = Addressables.ResourceLocators;
        if (items == null) return list;
        var e = items.GetEnumerator();
        var walk = e.Cast<Il2CppSystem.Collections.IEnumerator>();
        while (walk.MoveNext()) list.Add(e.Current);
        return list;
    }

    // The configured path, then the file name, then the bare name.
    static IEnumerable<string> Candidates(string key)
    {
        yield return key;
        var file = System.IO.Path.GetFileName(key);
        if (file != key) yield return file;
        var stem = System.IO.Path.GetFileNameWithoutExtension(file);
        if (stem != file) yield return stem;
    }

    // Diagnostic once per missing key: catalog keys that contain the asset's name.
    static void LogSimilar(string key)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(key).ToLowerInvariant();
        int shown = 0, total = 0;
        foreach (var locator in Locators())
        {
            var keys = locator.Keys;
            if (keys == null) continue;
            var e = keys.GetEnumerator();
            var walk = e.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (walk.MoveNext())
            {
                total++;
                var text = e.Current?.ToString();
                if (text == null || !text.ToLowerInvariant().Contains(stem) || shown >= 8) continue;
                shown++;
                XrStereoPlugin.L.LogInfo($"Catalog key like {stem} in {locator.LocatorId}: {text}");
            }
        }
        XrStereoPlugin.L.LogInfo($"Catalog scan for {stem}: {shown} similar of {total} keys");
    }

    static bool Known(string key) => Known(key, Il2CppType.Of<GameObject>());

    static bool Known(string key, Il2CppSystem.Type type)
    {
        foreach (var locator in Locators())
        {
            Il2CppSystem.Collections.Generic.IList<IResourceLocation> found;
            if (locator.Locate((Il2CppSystem.String)key, type, out found) && found != null)
                return true;
        }
        return false;
    }

    static void Poll(Side side)
    {
        string key = side.Key.Value?.Trim() ?? "";
        if (side.LoadedKey != key)
        {
            Unload(side);
            side.LoadedKey = key;
            side.State = key.Length == 0 ? "none" : "idle";
        }
        if (side.State is "none" or "missing" or "failed") return;
        if (!side.Loading && side.Prefab == null)
        {
            if (Time.unscaledTime < nextTry) return;
            // The catalog may not be loaded yet at the main menu. Check before
            // loading so an unknown key never reaches the game's error log.
            int locators = Locators().Count;
            if (locators == 0) { nextTry = Time.unscaledTime + 2; return; }
            var found = HandModel.PickKey(Candidates(key), Known);
            if (found == null)
            {
                side.State = "missing";
                XrStereoPlugin.L.LogWarning($"Controller prop {side.Name}: catalog has no {key}; no prop on this hand");
                LogSimilar(key);
                return;
            }
            side.Handle = Addressables.LoadAssetAsync<GameObject>((Il2CppSystem.String)found);
            side.HasHandle = side.Loading = true;
            side.State = "loading";
            side.LoadStarted = side.NextLog = Time.unscaledTime;
            XrStereoPlugin.L.LogInfo($"Controller prop {side.Name}: loading {found}");
            return;
        }
        if (side.Loading)
        {
            if (!Finished(side.Name, ref side.Handle, side.LoadStarted, ref side.NextLog)) return;
            side.Loading = false;
            if (side.Handle.Status != AsyncOperationStatus.Succeeded || side.Handle.Result == null)
            {
                side.State = "failed";
                XrStereoPlugin.L.LogWarning($"Controller prop {side.Name}: load {side.Handle.Status}; no prop on this hand");
                return;
            }
            side.Prefab = side.Handle.Result;
        }
        if (side.Object == null) Build(side);
    }

    // Load the unit's paint data beside the prop. Its maps go on the prop's own lit material;
    // its material is kept for PropLook=Source. Failure leaves the plain colour.
    static void PollTextures(Side side)
    {
        string setting = side.Textures.Value?.Trim() ?? "";
        string key = setting == "Auto" ? HandModel.PaintDataKey(side.Key.Value) ?? "" : setting;
        if (look.Value == "Plain" && !side.TexLoading && !side.TexHasHandle) return;
        if (side.TexKey != key)
        {
            UnloadTextures(side);
            side.TexKey = key;
            side.TexState = key.Length == 0 ? "none" : "idle";
        }
        if (side.TexState is "none" or "missing" or "failed" or "ready") return;
        if (!side.TexLoading)
        {
            if (Locators().Count == 0) return;
            var type = Il2CppType.Of<ArmyPainterModelData>();
            var found = HandModel.PickKey(Candidates(key), k => Known(k, type));
            if (found == null)
            {
                side.TexState = "missing";
                XrStereoPlugin.L.LogWarning($"Controller prop {side.Name}: catalog has no paint data {key}; plain colour");
                LogSimilar(key);
                return;
            }
            side.TexHandle = Addressables.LoadAssetAsync<ArmyPainterModelData>((Il2CppSystem.String)found);
            side.TexHasHandle = side.TexLoading = true;
            side.TexState = "loading";
            side.TexStarted = side.TexNextLog = Time.unscaledTime;
            XrStereoPlugin.L.LogInfo($"Controller prop {side.Name}: loading paint data {found}");
            return;
        }
        if (!Finished(side.Name + " paint data", ref side.TexHandle, side.TexStarted, ref side.TexNextLog)) return;
        side.TexLoading = false;
        var data = side.TexHandle.Status == AsyncOperationStatus.Succeeded ? side.TexHandle.Result : null;
        side.Source = data?.SourceMaterial;
        if (side.Source == null)
        {
            side.TexState = "failed";
            XrStereoPlugin.L.LogWarning($"Controller prop {side.Name}: paint data {side.TexHandle.Status}, material " +
                $"{(data == null ? "no data" : "missing")}; plain colour");
            return;
        }
        side.TexState = "ready";
        string Map(string p) => side.Source.HasProperty(p) ? side.Source.GetTexture(p)?.name ?? "none" : "no slot";
        XrStereoPlugin.L.LogInfo($"Controller prop {side.Name}: paint data ready material={side.Source.name} " +
            $"shader={side.Source.shader?.name} colour={Map("_BaseColorMap")} mask={Map("_MaskMap")} normal={Map("_NormalMap")}");
        side.FitText = null; // re-apply the look on the next placement
    }

    static Texture Map(Material m, string property) => m != null && m.HasProperty(property) ? m.GetTexture(property) : null;

    // Put the chosen look on the prop: textures and values on its lit material, or the game's material.
    static void ApplyLook(Side side)
    {
        var colourMap = Map(side.Source, "_BaseColorMap");
        var mask = Map(side.Source, "_MaskMap");
        var normal = Map(side.Source, "_NormalMap");
        var chosen = HandModel.ChooseLook(look.Value, colourMap != null, side.Source != null);
        var m = side.Material;
        bool textured = chosen == PropLook.Textured;
        var c = textured ? N3.One : HandModel.ParseVector(side.Colour.Value) ?? new N3(.5f, .5f, .5f);
        m.SetColor("_BaseColor", new Color(c.X, c.Y, c.Z, 1));
        m.SetTexture("_BaseColorMap", textured ? colourMap : null);
        bool masked = textured && mask != null && useMask.Value;
        m.SetTexture("_MaskMap", masked ? mask : null);
        if (masked) m.EnableKeyword("_MASKMAP"); else m.DisableKeyword("_MASKMAP");
        // With a mask map HDRP reads metallic (R), occlusion (G) and smoothness (A) through these ranges.
        m.SetFloat("_MetallicRemapMin", 0); m.SetFloat("_MetallicRemapMax", 1);
        m.SetFloat("_SmoothnessRemapMin", 0); m.SetFloat("_SmoothnessRemapMax", 1);
        m.SetFloat("_AORemapMin", 0); m.SetFloat("_AORemapMax", 1);
        m.SetFloat("_Metallic", masked ? 1 : metallic.Value);
        m.SetFloat("_Smoothness", masked ? 1 : smoothness.Value);
        bool bumped = textured && normal != null && useNormal.Value;
        m.SetTexture("_NormalMap", bumped ? normal : null);
        m.SetFloat("_NormalScale", 1);
        if (bumped) { m.EnableKeyword("_NORMALMAP"); m.EnableKeyword("_NORMALMAP_TANGENT_SPACE"); }
        else m.DisableKeyword("_NORMALMAP");
        var wear = chosen == PropLook.Source ? side.Source : m;
        foreach (var r in side.Renderers)
        {
            if (r == null) continue;
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = wear;
            r.sharedMaterials = mats;
        }
        if (side.Worn != chosen)
            XrStereoPlugin.L.LogInfo($"Controller prop {side.Name}: look {chosen} (setting {look.Value}, colour map " +
                $"{colourMap?.name ?? "none"}, mask {mask?.name ?? "none"}, normal {normal?.name ?? "none"})");
        side.Worn = chosen;
    }

    static void UnloadTextures(Side side)
    {
        side.Source = null;
        side.Worn = null;
        side.FitText = null;
        if (side.TexHasHandle) Addressables.Release(side.TexHandle);
        side.TexHasHandle = side.TexLoading = false;
    }

    // Copy the prefab's meshes onto fresh objects. The prefab's own scripts and empty
    // material slots stay out of the scene; nothing of the unit is instantiated.
    static void Build(Side side)
    {
        var root = new GameObject($"DawnOfWar4Vr {side.Name} prop");
        UnityEngine.Object.DontDestroyOnLoad(root);
        root.SetActive(false);
        var shader = Shader.Find("HDRP/Lit") ?? throw new InvalidOperationException("HDRP/Lit unavailable");
        side.Material = new Material(shader) { name = $"DawnOfWar4Vr {side.Name} prop" };
        // The battlefield's ground decals would otherwise project dirt onto the props.
        side.Material.SetFloat("_SupportDecals", 0);
        side.Material.EnableKeyword("_DISABLE_DECALS");
        var renderers = new List<Renderer>();
        var origin = side.Prefab.transform.worldToLocalMatrix;
        void Add(Transform source, Mesh mesh)
        {
            if (mesh == null) return;
            var part = new GameObject(mesh.name);
            part.transform.SetParent(root.transform, false);
            var m = origin * source.localToWorldMatrix;
            part.transform.localPosition = m.GetColumn(3);
            part.transform.localRotation = m.rotation;
            part.transform.localScale = m.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = part.AddComponent<MeshRenderer>();
            var mats = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(Math.Max(1, mesh.subMeshCount));
            for (int i = 0; i < mats.Length; i++) mats[i] = side.Material;
            r.sharedMaterials = mats;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            r.enabled = false;
            renderers.Add(r);
            XrStereoPlugin.L.LogInfo($"Controller prop {side.Name}: mesh {mesh.name} bounds {mesh.bounds.center} {mesh.bounds.size} " +
                $"submeshes {mesh.subMeshCount} local {part.transform.localPosition} {part.transform.localEulerAngles} {part.transform.localScale}");
        }
        foreach (var filter in side.Prefab.GetComponentsInChildren<MeshFilter>(true)) Add(filter.transform, filter.sharedMesh);
        foreach (var skinned in side.Prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true)) Add(skinned.transform, skinned.sharedMesh);
        if (renderers.Count == 0)
        {
            UnityEngine.Object.Destroy(root);
            side.State = "failed";
            XrStereoPlugin.L.LogWarning($"Controller prop {side.Name}: prefab has no mesh; no prop on this hand");
            return;
        }
        side.Object = root;
        side.Renderers = renderers.ToArray();
        side.State = "ready";
        root.SetActive(true);
    }

    static void Unload(Side side)
    {
        if (side.Object != null) UnityEngine.Object.Destroy(side.Object);
        side.Object = null;
        side.Renderers = Array.Empty<Renderer>();
        side.Prefab = null;
        // A default handle has no operation behind it; never touch it.
        if (side.HasHandle) Addressables.Release(side.Handle);
        side.HasHandle = side.Loading = false;
        side.Worn = null;
        side.FitText = null; // a rebuilt prop has a fresh material that needs its look
    }

    static void PollLaser()
    {
        if (laserState is "ready" or "missing" or "failed") return;
        if (!laserLoading)
        {
            int locators = Locators().Count;
            if (locators == 0) return;
            var found = HandModel.PickKey(Candidates(LaserKey), Known);
            if (found == null)
            {
                laserState = "missing";
                XrStereoPlugin.L.LogWarning($"Game laser: catalog has no {LaserKey}; plain beam");
                LogSimilar(LaserKey);
                return;
            }
            XrStereoPlugin.L.LogInfo($"Game laser: loading {found}");
            laserHandle = Addressables.LoadAssetAsync<GameObject>((Il2CppSystem.String)found);
            laserLoading = true;
            laserState = "loading";
            laserStarted = laserLog = Time.unscaledTime;
            return;
        }
        if (!Finished("laser", ref laserHandle, laserStarted, ref laserLog)) return;
        laserLoading = false;
        if (laserHandle.Status != AsyncOperationStatus.Succeeded || laserHandle.Result == null)
        {
            laserState = "failed";
            XrStereoPlugin.L.LogWarning($"Game laser: load {laserHandle.Status}; plain beam");
            return;
        }
        foreach (var r in laserHandle.Result.GetComponentsInChildren<Renderer>(true))
        {
            var mat = r.sharedMaterial;
            if (mat == null || !mat.HasProperty("Laser_Texture")) continue;
            LaserTexture = mat.GetTexture("Laser_Texture");
            LaserNoise = mat.HasProperty("_Noise_Overlay_Texture") ? mat.GetTexture("_Noise_Overlay_Texture") : null;
            break;
        }
        laserState = LaserTexture != null ? "ready" : "failed";
        XrStereoPlugin.L.LogInfo($"Game laser: {laserState} texture={LaserTexture?.name} noise={LaserNoise?.name} " +
            $"wrap={LaserNoise?.wrapMode}");
    }

    // Called by Motion for each hand with its aim pose already in the world.
    internal static void Place(int index, Pose aim)
    {
        if (!Enabled) return;
        var side = sides[index];
        if (side.Object == null) return;
        try
        {
            string text = $"{side.Pivot.Value}|{side.Euler.Value}|{side.Scale.Value}|{side.Offset.Value}|{side.Muzzle.Value}|{side.Colour.Value}|{metallic.Value}|{smoothness.Value}|{look.Value}|{useMask.Value}|{useNormal.Value}";
            if (text != side.FitText)
            {
                side.FitText = text;
                side.Fit = HandModel.Fit(side.Pivot.Value, side.Euler.Value, side.Scale.Value, side.Offset.Value, side.Muzzle.Value);
                if (side.Fit == null) XrStereoPlugin.L.LogWarning($"Controller prop {side.Name}: invalid fit settings; prop hidden");
                ApplyLook(side);
            }
            if (side.Fit is not PropFit fit) return;
            var pose = aim.Then(fit.Root);
            var t = side.Object.transform;
            t.SetPositionAndRotation(Motion.U(pose.Position), new Quaternion(pose.Rotation.X, pose.Rotation.Y, pose.Rotation.Z, pose.Rotation.W));
            t.localScale = Vector3.one * pose.Scale;
            side.PlacedFrame = Time.frameCount;
        }
        catch (Exception e) { Fault(e); }
    }

    // Around the eye renders only. Props not placed this frame stay hidden.
    internal static void Show(bool on)
    {
        if (faulted) return;
        try
        {
            foreach (var side in sides)
            {
                if (side?.Object == null) continue;
                bool visible = on && Enabled && side.Fit != null && side.PlacedFrame == Time.frameCount;
                foreach (var r in side.Renderers) if (r != null) r.enabled = visible;
            }
        }
        catch (Exception e) { Fault(e); }
    }
}
