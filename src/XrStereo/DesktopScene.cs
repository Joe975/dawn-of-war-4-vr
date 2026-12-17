using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Cameras = Il2CppSystem.Collections.Generic.List<UnityEngine.Camera>;

namespace DawnOfWar4Vr.XrStereo;

// Keep the native camera enabled for UGUI, the viewport and game picking.
// Suppress scene layers during its desktop draw only, after both VR eyes.
internal static class DesktopScene
{
    static ConfigEntry<bool> hudOnly, bare, skip, headset;
    internal static bool HeadsetOnly => headset.Value && !Motion.KeyboardMouse && Motion.Active && !Motion.Menu && XrStereoPlugin.UseRenderEvent;
    internal static string Transfer(string requested) =>
        EyeTransfer.Method(Motion.Menu, HeadsetOnly ? "Fov" : requested);
    static bool Requested => !Motion.KeyboardMouse && (hudOnly.Value || bare.Value || skip.Value || HeadsetOnly);
    internal static int Skipped { get; private set; }
    static bool installed, failed, applied;
    static int frame = -1;
    static Camera armed;
    // Scoped to the synchronous left Camera.Render call. Never enable the
    // eye cameras in Unity's desktop loop or keep them in the caller's list.
    static Camera left, right;
    static bool appended;
    internal static bool StartPair(Camera first, Camera second)
    {
        if (!installed || failed || !HeadsetOnly || left != null || first == null ||
            second == null || first == second || first.targetTexture == null ||
            second.targetTexture == null || first.targetTexture == second.targetTexture) return false;
        left = first;
        right = second;
        appended = false;
        return true;
    }

    internal static bool EndPair()
    {
        left = right = null;
        var result = appended;
        appended = false;
        return result;
    }

    public static void Bind(ConfigFile config)
    {
        headset = config.Bind("Performance", "HeadsetOnly", false,
            "Experimental SteamVR option for motion controls in battle. Use the compositor flip and keep an empty monitor pass for stable terrain shading. " +
            "The monitor no longer shows the battle. Menus and eye resolution are unchanged. Disable to restore the configured transfer and monitor view.");
        skip = config.Bind("Diagnostics", "DesktopSkip", false,
            "Battle test. Leave the RTS camera enabled but omit it from the desktop render batch. Requires another screen camera. Can cause terrain flashes on selection, including in HeadsetOnly mode.");
        bare = config.Bind("Diagnostics", "DesktopBare", false,
            "Battle test. Omit desktop meshes, sky, volume layers and AA only during the monitor render. Keeps native picking and HUD.");
        hudOnly = config.Bind("Performance", "DesktopHudOnly", false,
            "Experimental: omit battlefield meshes on the monitor during tracked stereo gameplay. " +
            "Keeps the game camera, its viewport and HUD active. Does not affect menus or the eyes.");
    }

    public static void Arm(Camera anchor)
    {
        armed = null;
        if (failed || !Requested || !Motion.Active || Motion.Menu || Motion.Overlay == null ||
            anchor == null || Motion.ScreenId != anchor.GetInstanceID()) return;
        try
        {
            if (!installed)
            {
                var render = AccessTools.Method(typeof(HDRenderPipeline), "Render",
                    new[] { typeof(ScriptableRenderContext), typeof(Cameras) });
                new Harmony("local.dow4vr.desktop").Patch(render,
                    prefix: new HarmonyMethod(typeof(DesktopScene), nameof(Before)),
                    postfix: new HarmonyMethod(typeof(DesktopScene), nameof(Restore)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(DesktopScene), nameof(OnExit)));
                installed = true;
                XrStereoPlugin.L.LogInfo("DesktopHudOnly armed for the desktop gameplay camera.");
            }
            frame = Time.frameCount;
            armed = anchor;
        }
        catch (Exception ex) { Fail(ex); }
    }

    static void Fail(Exception ex)
    {
        failed = true;
        armed = null;
        XrStereoPlugin.L.LogWarning($"DesktopHudOnly disabled: {ex}");
    }

    internal struct Draw
    {
        public Camera Camera;
        public Cameras Batch;
        public Camera Added;
        public int Index;
        public int Mask;
        public HDAdditionalCameraData Hd;
        public HDAdditionalCameraData.ClearColorMode Clear;
        public HDAdditionalCameraData.AntialiasingMode Aa;
        public LayerMask Layers;
    }

    internal static void Before(Cameras __1, out Draw __state)
    {
        __state = default;
        if (XrRuntime.InEyeRender && left != null && !appended && __1 != null &&
            __1.Count == 1 && __1[0] == left)
        {
            __1.Add(right);
            __state = new Draw { Batch = __1, Added = right };
            appended = true;
            return;
        }
        if (armed == null || XrRuntime.InEyeRender || frame != Time.frameCount ||
            !Requested || !Motion.Active || Motion.Menu || __1 == null) return;
        try
        {
            for (int i = 0; i < __1.Count; ++i)
            {
                var camera = __1[i];
                if (camera == null || camera != armed || camera.targetTexture != null) continue;
                armed = null;
                if (skip.Value)
                {
                    // Keep screen draws for UGUI. Restore the original list before
                    // HudOverlay.AfterRender looks up the native camera for picking.
                    bool screen = false;
                    for (int j = 0; j < __1.Count; ++j)
                    {
                        if (i == j) continue;
                        var other = __1[j];
                        if (other == camera) return;
                        if (other != null && other.targetTexture == null) screen = true;
                    }
                    if (!screen) return;
                    __1.RemoveAt(i);
                    __state = new Draw { Camera = camera, Batch = __1, Index = i };
                    if (++Skipped == 1)
                        XrStereoPlugin.L.LogInfo($"DesktopSkip first omission: {camera.name}, remaining={__1.Count}");
                    return;
                }
                __state = new Draw { Camera = camera, Mask = camera.cullingMask };
                // Omitting the RTS pass makes ground shading jump in both eyes
                // on selection. Keep its place in the batch without drawing the
                // battlefield a third time. DesktopSkip remains the A/B control.
                if ((HeadsetOnly || bare.Value) && camera.GetComponent<HDAdditionalCameraData>() is { } hd)
                {
                    __state.Clear = hd.clearColorMode;
                    __state.Aa = hd.antialiasing;
                    __state.Layers = hd.volumeLayerMask;
                    __state.Hd = hd;
                    hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                    hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                    hd.volumeLayerMask = 0;
                }
                camera.cullingMask = 0;
                if (!applied)
                {
                    applied = true;
                    XrStereoPlugin.L.LogInfo($"DesktopHudOnly first draw: {camera.name}, mask={__state.Mask:X8} bare={__state.Hd != null}");
                }
                return;
            }
        }
        catch (Exception ex) { Fail(ex); }
    }

    // Harmony state is per invocation. A nested batch cannot restore its caller.
    internal static void Restore(ref Draw __state)
    {
        if (__state.Added != null) __state.Batch.Remove(__state.Added);
        else if (__state.Batch != null)
        {
            var batch = __state.Batch;
            if (!batch.Contains(__state.Camera))
                batch.Insert(Math.Min(__state.Index, batch.Count), __state.Camera);
        }
        else if (__state.Camera != null) __state.Camera.cullingMask = __state.Mask;
        if (__state.Hd != null)
        {
            __state.Hd.clearColorMode = __state.Clear;
            __state.Hd.antialiasing = __state.Aa;
            __state.Hd.volumeLayerMask = __state.Layers;
        }
        __state = default;
    }

    // Also restore when the original render or an earlier postfix threw.
    internal static void OnExit(ref Draw __state) => Restore(ref __state);
}
