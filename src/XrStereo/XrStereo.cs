using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace DawnOfWar4Vr.XrStereo;

// Seated stereo view of the RTS battle camera through OpenXR on the game's own D3D11 device.
// Each game frame (LateUpdate): xrWaitFrame, locate both eyes, render the battle camera once per eye
// into an offscreen target. A plugin event on Unity's render thread then begins the OpenXR frame,
// copies each eye into its swapchain image and ends the frame (SubmitMode=RenderEvent, 2026-12-09).
// SubmitMode=Inline does all of that on the main thread and needs -force-gfx-direct.
[BepInPlugin(PluginId, "Dawn of War IV XR Stereo", "0.1.4")]
public sealed class XrStereoPlugin : BasePlugin
{
    private const string PluginId = "local.dow4vr.xr-stereo";
    internal static int VerifiedBuild;

    internal static ManualLogSource L;
    internal static ConfigFile Settings;
    internal static ConfigEntry<string> LoaderPath, CameraName, EyeCameraMode;
    internal static ConfigEntry<float> WorldScale, RenderScale, EyeScale;
    internal static ConfigEntry<string> FlipMethod;
    internal static ConfigEntry<bool> Stereo, FlatView, EarlyBegin, FlushAfterEye0, RightFirst, PairBatch;
    internal static ConfigEntry<int> VSync, TargetFrameRate, QueuedFrames, SubmitWaitMs, SubmitTimeoutMs;
    internal static ConfigEntry<int> BattleWorkers;
    internal static ConfigEntry<bool> EarlyLeftCopy;
    internal static ConfigEntry<string> EyeFrameSettingsOff, SubmitMode;
    internal static ConfigEntry<string> StereoPath, XrLayoutCulling, HookTimers, EyeAntialiasing;
    internal static ConfigEntry<bool> GpuTiming, XrLayoutAppend, IgnoreHeadRotation;
    internal static ConfigEntry<int> XrLayoutProbeId;
    internal static ConfigEntry<string> XrLayoutEyeSwitch;
    internal static ConfigEntry<string> VolumeOff, LightShadowsOff, CamerasOff;
    internal static ConfigEntry<float> ShadowRangeFactor;
    internal static ConfigEntry<int> ShadowCascades;
    internal static ConfigEntry<float> TerrainPixelError;
    internal static ConfigEntry<int> TerrainMaxLod;
    internal static ConfigEntry<string> TerrainInstanced, TerrainShadows, OutlineMode;
    internal static ConfigEntry<int> UiThrottleStride;
    internal static ConfigEntry<float> UiThrottleBoostSeconds;
    internal static ConfigEntry<string> UiEyeCanvas;
    internal static ConfigEntry<string> HeadPath;
    internal static ConfigEntry<float> HeadAmplitude, HeadPeriod, HeadPitch;
    internal static ConfigEntry<bool> RenderWhenIdle, AnchorLock;
    internal static ConfigEntry<string> GameMinLod;
    internal static bool GfxDirect;

    // Inline needs Unity's D3D11 work on the main thread; without -force-gfx-direct use the render event.
    internal static bool UseRenderEvent => SubmitMode.Value != "Inline" || !GfxDirect;

    public override void Load()
    {
        static string Digest(string name)
        {
            using var f = File.OpenRead(Path.Combine(Paths.GameRootPath, name));
            using var sha256 = SHA256.Create();
            return Convert.ToHexString(sha256.ComputeHash(f));
        }
        var assembly = Digest("GameAssembly.dll");
        VerifiedBuild = GameBuild.Identify(assembly, Digest("DawnOfWar4.exe"),
            Digest("DawnOfWar4_Data/il2cpp_data/Metadata/global-metadata.dat"));
        Log.LogInfo($"XR build={VerifiedBuild} known={VerifiedBuild != 0} GameAssembly={assembly}");
        if (VerifiedBuild == 0)
        {
            Log.LogWarning("XR stereo refused an unverified GameAssembly.dll.");
            return;
        }

        L = Log;
        Settings = Config;
        Motion.Bind(Config);
        DesktopScene.Bind(Config);
        CrowdProfile.Bind(Config);
        PeripheralPoses.Bind(Config);
        ControllerModels.Bind(Config);
        LoaderPath = Config.Bind("OpenXR", "LoaderPath",
            "C:/Program Files (x86)/Steam/steamapps/common/SteamVR/bin/win64/openxr_loader.dll", "OpenXR loader DLL. The installer writes the active SteamVR path.");
        CameraName = Config.Bind("View", "CameraName", "CAM_Ingame_RTS", "Battle camera object name.");
        WorldScale = Config.Bind("View", "WorldScale", 50f, "Game units per real metre of head movement (sets stereo separation).");
        RenderScale = Config.Bind("View", "RenderScale", 0.6f, "Eye render size as a fraction of the runtime's recommended size.");
        EyeScale = Config.Bind("View", "EyeScale", 1f,
            "Live eye render size as a fraction of the swapchain size (RenderScale, fixed at startup). " +
            "Below 1 the eyes render smaller and the layer shows that sub-rectangle: less GPU work, softer image. 0.3-1.");
        FlipMethod = Config.Bind("View", "FlipMethod", "Rows",
            "Unity's D3D11 render textures are stored bottom-up, so an unflipped eye is upside down in the headset (2026-12-09). " +
            "Rows: copy into the swapchain row by row in reverse with D3D11 CopySubresourceRegion. " +
            "Blit: flip with a Graphics.Blit pass (crashed the NVIDIA driver when a match loaded, twice). " +
            "Projection: mirrored projection + inverted culling (HDRP cancelled the flip and lighting broke). " +
            "Fov: swap the battle layer's up and down angles for a compositor flip. Menus still use Rows. None: no flip.");
        EyeCameraMode = Config.Bind("View", "EyeCameraMode", "Separate",
            "Separate: one cloned camera per eye (own TAA history). Main: render the game's camera twice.");
        Stereo = Config.Bind("Performance", "Stereo", true,
            "Run the OpenXR frame loop. false at startup: no OpenXR session at all (flat baseline with frame timing). " +
            "false while running: the session stays open but no frames are rendered or submitted.");
        FlatView = Config.Bind("Performance", "FlatView", false,
            "Keep rendering the game's own battle camera to the monitor while stereo runs. " +
            "false: disable that camera while stereo is submitting (saves one full scene render per frame; +12.6% fps, 2026-12-09).");
        VSync = Config.Bind("Performance", "VSync", 0,
            "QualitySettings.vSyncCount override (also with Stereo=false, for flat baselines). -1: leave the game's value. " +
            "0: no monitor vsync, so only xrWaitFrame paces the game (+18.9% fps with SubmitMode=RenderEvent, 2026-12-09).");
        SubmitMode = Config.Bind("Performance", "SubmitMode", "RenderEvent",
            "Inline: xrBeginFrame, swapchain copies and xrEndFrame run on the main thread right after the eye renders " +
            "(needs -force-gfx-direct so Unity's D3D11 work is on the main thread too). " +
            "RenderEvent: they run on Unity's render thread via GL.IssuePluginEvent, in order after the eye renders, " +
            "so the game keeps its render thread (+12.6% fps over Inline with -force-gfx-direct, 2026-12-09). " +
            "RenderEvent is also correct with -force-gfx-direct (the event then runs at once). " +
            "Inline without -force-gfx-direct would race Unity's render thread, so it falls back to RenderEvent.");
        EarlyBegin = Config.Bind("Diagnostics", "EarlyBegin", false,
            "RenderEvent test: issue xrBeginFrame on the render thread before the first eye draw. Keep the copy, submission and target reuse gate after both eyes.");
        EarlyLeftCopy = Config.Bind("Diagnostics", "EarlyLeftCopy", false,
            "Battle test. Copy and release the left swapchain image between eye draws. Submit both eyes together.");
        PairBatch = Config.Bind("Diagnostics", "PairBatch", false,
            "Battle experiment. Render both offscreen cameras in one HDRP list. Requires HeadsetOnly, TwoCameras and normal draw order.");
        RightFirst = Config.Bind("Diagnostics", "RightFirst", false,
            "Timing probe. Draw the right battle camera first with separate TwoCameras and RenderEvent. Keeps submission order. Inactive with FlushAfterEye0.");
        FlushAfterEye0 = Config.Bind("Diagnostics", "FlushAfterEye0", false,
            "EarlyBegin battle test. Flush queued D3D11 commands after the first eye. Both eyes still submit together.");
        EyeFrameSettingsOff = Config.Bind("Performance", "EyeFrameSettingsOff", "",
            "NO EFFECT IN THIS GAME (2026-12-10: the eye image is unchanged with OpaqueObjects off, corr 0.998, although the eye " +
            "cameras read back the override; use VolumeOff / LightShadowsOff to switch passes). " +
            "Comma-separated HDRP FrameSettingsField names to turn off on the eye cameras only (e.g. SSAO,SSR,Volumetrics). " +
            "Empty: the eye cameras use the game camera's frame settings. The effective list is logged once per change.");
        SubmitWaitMs = Config.Bind("Performance", "SubmitWaitMs", 500,
            "Wait for the previous render event up to this many ms, then skip XR work until it begins. 0 skips immediately when late.");
        SubmitTimeoutMs = Config.Bind("Performance", "SubmitTimeoutMs", 5000,
            "Total time in ms allowed for one outstanding render event before stopping stereo. Set equal to SubmitWaitMs for the old fail-fast behaviour.");
        BattleWorkers = Config.Bind("Diagnostics", "BattleWorkers", 0,
            "HeadsetOnly experiment. Override Unity's job worker count during battle. Zero restores the original count.");
        QueuedFrames = Config.Bind("Performance", "QueuedFrames", 0,
            "Experimental Unity render queue depth (1-3). 0 preserves the game setting. Lower values can reduce throughput.");
        TargetFrameRate = Config.Bind("Performance", "TargetFrameRate", -1,
            "Application.targetFrameRate override (also with Stereo=false). -2: leave the game's value (60 in battle). -1: uncapped.");
        StereoPath = Config.Bind("View", "StereoPath", "TwoCameras",
            "TwoCameras: one Camera.Render per eye on two cloned cameras (the proven default). " +
            "XrLayout (experimental; before the 2026-12-10 XrLayoutEyeSwitch fix the left eye never updated): one Camera.Render; a hook on HDRP's TryCull appends a second pass to SRP's XR layout " +
            "(multipassId 0/1, own HDCamera history each) and the camera is moved to each eye before HDRP prepares that pass. " +
            "SRP's real XR path (XRPass.enabled, single-pass instancing) is compiled out of this player.");
        XrLayoutCulling = Config.Bind("View", "XrLayoutCulling", "Shared",
            "StereoPath=XrLayout only. Eye0: diagnostic, pass 0 culls with eye 0's own frustum (not the combined one). Only Shared works (2026-12-10): both passes share one cullingPassId, so HDRP culls once with a " +
            "frustum covering both eyes (origin pulled back behind the eyes) and reuses the result. PerEye would need HDRP to call the hooked " +
            "TryCull with the appended pass; it is ignored and Shared is used.");
        XrLayoutAppend = Config.Bind("View", "XrLayoutAppend", true,
            "StereoPath=XrLayout only. When neither XRLayout hook fires (AddCamera is inlined in this build), append the second " +
            "pass to the layout's pass list from inside HDRP's pass loop (list version restored so its foreach continues).");
        XrLayoutProbeId = Config.Bind("View", "XrLayoutProbeId", 1,
            "Crash bisect (2026-12-10): multipassId of the appended second pass. 1 is the real setting (own HDCamera); " +
            "0 makes both passes share eye 0's HDCamera, only to test whether the crash follows multipassId 1.");
        XrLayoutEyeSwitch = Config.Bind("View", "XrLayoutEyeSwitch", "FrameParams",
            "StereoPath=XrLayout only. Where the camera moves to eye 1. FrameParams (fix, 2026-12-10): in a prefix on HDRP's " +
            "TryCalculateFrameParameters for pass 1, after pass 0's render request has taken eye 0's target (pass 1 is appended from the " +
            "same hook for pass 0; no TryCull hook). TryCull: the old TryCull prefix/postfix, which runs before HDRP reads pass 0's target, " +
            "so both passes drew into the right eye (left eye black or frozen), and whose hook darkens terrain for every camera.");
        IgnoreHeadRotation = Config.Bind("Diagnostics", "IgnoreHeadRotation", false,
            "Test only: the eyes keep the battle camera's rotation and only the head position (eye offsets) is applied. " +
            "For automated image checks with the headset lying on the desk at an arbitrary angle. Never on for play.");
        HeadPath = Config.Bind("Diagnostics", "HeadPath", "Off",
            "Test only (2026-12-10): replace the located head with a scripted head, keeping the runtime's per-eye offsets, IPD and FOV; " +
            "the layer poses sent to OpenXR are the scripted ones. Off | Hold (fixed, level head: static control) | Sway (sideways, metres) | " +
            "Lean (forward, metres) | Yaw (turn, degrees) | Sweep (yaw plus pitch figure-of-eight, degrees). The base is the real head's " +
            "position and level yaw when the path is switched on; the view is recentred on it. Never on for play.");
        HeadAmplitude = Config.Bind("Diagnostics", "HeadAmplitude", 0f,
            "HeadPath amplitude: metres for Sway/Lean, degrees for Yaw/Sweep. 0: the path's default (0.1 m, 30 deg, 40 deg).");
        HeadPeriod = Config.Bind("Diagnostics", "HeadPeriod", 4f, "HeadPath period in seconds.");
        HeadPitch = Config.Bind("Diagnostics", "HeadPitch", 0f, "HeadPath: constant head pitch in degrees added to every path (+ looks up, - looks down).");
        RenderWhenIdle = Config.Bind("Diagnostics", "RenderWhenIdle", false,
            "Test only: when OpenXR says shouldRender=0 (nobody wearing the headset), still render the eyes into the eye targets " +
            "so the mod's own snapshots work, but submit no layer.");
        GameMinLod = Config.Bind("View", "GameMinLod", "Low",
            "The game's camera culling (KingArt.Dow.Pool.CameraCullingLODSystem) gives units and buildings outside its RTS camera's " +
            "~26 deg view visibility LOD None, so they vanish from the much wider eye views (2026-12-10, AnchorLock pan test). While " +
            "stereo runs, any lower LOD is raised to this: Low (default), Medium, High or Highest. Empty: the game's choice. " +
            "Fog of war is separate: hidden enemies stayed hidden in the test. A wide projection or fieldOfView on the game camera, " +
            "and CameraCullingSystem.ToggleCulling(false), did not change it.");
        AnchorLock = Config.Bind("Diagnostics", "AnchorLock", false,
            "Test only: the eyes keep the battle camera's pose from when this was set to true, while the game's camera moves on " +
            "(e.g. pan it away to see whether the game culls units or terrain by its own camera's view).");
        ShadowCascades = Config.Bind("Diagnostics", "ShadowCascades", 0,
            "Battle benchmark. Cap active directional shadow cascade overrides at 1 to 3. Zero restores the game setting. May reduce distant shadow detail.");
        ShadowRangeFactor = Config.Bind("Diagnostics", "ShadowRangeFactor", 1f,
            "Battle experiment. Scale active HDRP shadow distance overrides for all cameras by a fraction between 0 and 1. 1 restores original distances.");
        TerrainPixelError = Config.Bind("Diagnostics", "TerrainPixelError", 0f,
            "Battle experiment. Override Terrain.heightmapPixelError (1-200) to reduce CPU terrain quadtree culling. 0 restores original.");
        TerrainMaxLod = Config.Bind("Diagnostics", "TerrainMaxLod", -1,
            "Battle experiment. Override Terrain.heightmapMaximumLOD (0-6) to cap terrain quadtree depth. -1 restores original.");
        TerrainInstanced = Config.Bind("Diagnostics", "TerrainInstanced", "",
            "Battle experiment. Override Terrain.drawInstanced (true/false). Empty restores original.");
        TerrainShadows = Config.Bind("Diagnostics", "TerrainShadows", "",
            "Battle experiment. Set to Off to disable terrain shadow casting. Empty restores original.");
        OutlineMode = Config.Bind("Diagnostics", "OutlineMode", "",
            "Battle experiment. Outline CustomPassVolume mode: Default (empty), NoTerrain (strip terrain layer from outline culls), or Off (disable outline volumes, keeps Fog of War).");
        UiThrottleStride = Config.Bind("Diagnostics", "UiThrottleStride", 0,
            "Battle experiment. Run UGUI Canvas rebuilds and HUD capture every Nth frame (2-6) during steady battle, boosting back to full rate on UI hover/click/selection. 0 or 1 disables.");
        UiThrottleBoostSeconds = Config.Bind("Diagnostics", "UiThrottleBoostSeconds", 0.35f,
            "Seconds of full-rate UGUI/HUD updates after UI hover, click, drag, grip or selection change when UiThrottleStride > 1.");
        UiEyeCanvas = Config.Bind("Diagnostics", "UiEyeCanvas", "",
            "Battle experiment. UGUI rebuild calls Unity makes inside each eye render: empty runs them all (default); Time runs them " +
            "and times every call (cpu:ui_canvas, cpu:ui_canvas:eye); Repeat skips an eye call after one already ran this frame; " +
            "Skip skips eye calls and keeps the player loop's, so world-space canvases in the eyes lag one frame.");
        VolumeOff = Config.Bind("Diagnostics", "VolumeOff", "",
            "Comma list of HDRP volume component types to deactivate in every active volume profile (e.g. Fog, " +
            "ScreenSpaceAmbientOcclusion, ContactShadows, Bloom). For per-pass cost measurements: affects every camera, " +
            "which with FlatView=false means only the eyes. Restored when removed from the list.");
        CamerasOff = Config.Bind("Diagnostics", "CamerasOff", "",
            "Comma list of enabled game camera names to disable (restored when removed). For measuring the game's own " +
            "camera costs; in battle four orthographic cameras named 'New Game Object' (culling mask 0) render to the screen.");
        LightShadowsOff = Config.Bind("Diagnostics", "LightShadowsOff", "",
            "Directional and/or Punctual: set Light.shadows = None on those lights (restored when removed). For measurements.");
        EyeAntialiasing = Config.Bind("Performance", "EyeAntialiasing", "",
            "Empty: the eye cameras keep the game camera's antialiasing. Otherwise an HDAdditionalCameraData.AntialiasingMode " +
            "(None, FastApproximateAntialiasing, TemporalAntialiasing, SubpixelMorphologicalAntiAliasing) for the eye cameras only.");
        GpuTiming = Config.Bind("Diagnostics", "GpuTiming", false,
            "Record GPU timeline spans with D3D11 timestamp queries (eye renders, submit event, the game's own render calls) " +
            "into the bench CSV as gpu:<label> columns.");
        HookTimers = Config.Bind("Diagnostics", "HookTimers", "",
            "Comma list of main-thread timers (Harmony hooks, patched on first use): Render, PrepareAndCull, TryCull, Execute, " +
            "WARNING 2026-12-10: a TryCull hook darkens large stair-stepped terrain areas for every camera until restart; other HDRP hooks unchecked. " +
            "Shadows, Lights, GameUpdate, GameFixed. Recorded as cpu:<name> bench columns. See Hooks.cs.");
        GfxDirect = Environment.CommandLine.Contains("-force-gfx-direct");

        // Class injection crashes this build; tick from the game's parameterless LateUpdate.
        var target = AccessTools.DeclaredMethod(
            Type.GetType("KingArt.GameCore.Internal.ApplicationUpdater.ApplicationUpdateBehaviour, KingArt.GameCore.Internal", throwOnError: false),
            "LateUpdate");
        if (target is null)
        {
            Log.LogWarning("XR tick point unavailable: ApplicationUpdateBehaviour.LateUpdate");
            return;
        }
        new Harmony(PluginId).Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(XrRuntime), nameof(XrRuntime.Tick))));
        Log.LogInfo("XR stereo ready; waiting for a game camera.");
    }
}

public static unsafe class XrRuntime
{
    private const int StereoViewConfig = 2, FormFactorHmd = 1, LocalSpace = 2, OpaqueBlend = 1;
    private const long DxgiR8G8B8A8UnormSrgb = 29;

    private static OpenXr xr;
    private static ulong instance, system, session, space;
    private static readonly ulong[] swapchains = new ulong[2];
    private static readonly IntPtr[][] swapImages = new IntPtr[2][];
    private static readonly RenderTexture[] eyeTargets = new RenderTexture[2];
    private static readonly RenderTexture[] flipTargets = new RenderTexture[2];
    private static readonly IntPtr[] eyeNative = new IntPtr[2], flipNative = new IntPtr[2];
    private static readonly Camera[] eyeCameras = new Camera[2];
    private static Camera eyeSource;
    private static IntPtr device, context;
    private static int width, height, lastFrame = -1;
    private static int eyeW, eyeH; // current eye render size (EyeScale x swapchain size)
    private static bool failed, sessionRunning;
    private static XrSessionState state;
    private static bool haveCentre;
    private static long displayPeriod;
    private static Vector3 centrePos;
    private static Quaternion centreYawInv = Quaternion.identity;
    private static readonly XrView[] views = new XrView[2];
    private static readonly XrCompositionLayerProjectionView[] layerViews = new XrCompositionLayerProjectionView[2];

    // Stats
    private static int submitted, empty, idleRendered, statFrames;
    private static float statStart;
    private static float nextFilePoll, nextConfigPoll;
    private static DateTime configStamp;

    // GPU timer label ids (GpuTimer), and whether our own eye renders are on the stack (Hooks skip them).
    private static int gpuEye0 = -1, gpuEye1 = -1, gpuEyes = -1, gpuSubmit = -1;
    internal static bool InEyeRender;
    static readonly JobBudget workers = new();
    private static string emptyReason = "";
    private static bool layoutWarned, layoutLogged, layoutHdCameraReady;

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

    public static void Tick()
    {
        if (Time.frameCount == lastFrame) return;
        lastFrame = Time.frameCount;
        Bench.BeginTick();
        try
        {
            ReloadConfigIfChanged();
            if (failed) return;
            ApplyFrameRateOverrides(true);
            if (XrStereoPlugin.VerifiedBuild == 27209568) Hooks.ApplyTimers(XrStereoPlugin.HookTimers.Value);
            Toggles.Apply();
            if (XrStereoPlugin.GpuTiming.Value && device != IntPtr.Zero && !GpuTimer.Ready && GpuTimer.Create(device, context))
            {
                gpuEye0 = GpuTimer.Id("eye0"); gpuEye1 = GpuTimer.Id("eye1"); gpuEyes = GpuTimer.Id("eyes_layout"); gpuSubmit = GpuTimer.Id("submit");
            }
            if (instance == 0)
            {
                if (!XrStereoPlugin.Stereo.Value || (Motion.MenuEnabled ?
                    Camera.allCamerasCount == 0 : FindBattleCamera() is null)) return;
                Initialize();
            }
            PollEvents();
            ControllerModels.Show(false);
            var active = sessionRunning && XrStereoPlugin.Stereo.Value;
            bool battle = active && Motion.Active && !Motion.Menu;
            ControllerModels.Tick(battle);
            workers.Update(battle && DesktopScene.HeadsetOnly && XrStereoPlugin.VerifiedBuild == 27288060,
                XrStereoPlugin.BattleWorkers.Value);
            if (battle && Bench.Recording)
                Bench.AddExtra("diag:workers", Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount);
            Toggles.SetRange(battle ? XrStereoPlugin.ShadowRangeFactor.Value : 1,
                battle ? XrStereoPlugin.ShadowCascades.Value : 0);
            Toggles.SetBattleCuts(battle,
                TerrainConfig.Parse(XrStereoPlugin.TerrainPixelError.Value, XrStereoPlugin.TerrainMaxLod.Value,
                    XrStereoPlugin.TerrainInstanced.Value, XrStereoPlugin.TerrainShadows.Value),
                OutlineBudget.Parse(XrStereoPlugin.OutlineMode.Value));
            UiThrottle.Tick(battle, XrStereoPlugin.UiThrottleStride.Value, XrStereoPlugin.UiThrottleBoostSeconds.Value,
                XrStereoPlugin.UiEyeCanvas.Value);
            ApplyFlatView(active);
            GameLod.StereoActive = active;
            GameLod.EnsurePatched();
            GameLod.Log();
            RendererStats.Poll();
            if (active) RunFrame();
            Stats();
        }
        catch (Exception ex)
        {
            failed = true; Motion.Reset();
            workers.Update(false, 0);
            ApplyFrameRateOverrides(false);
            Toggles.SetRange(1);
            Toggles.SetBattleCuts(false, TerrainConfig.Default, OutlineMode.Default);
            UiThrottle.Reset();
            ApplyFlatView(false);
            XrStereoPlugin.L.LogError($"XR stereo stopped: {ex}");
            WriteJson("xr-status.json", new { status = "failed", error = ex.Message });
        }
        finally { PeripheralPoses.EndTick(failed); Motion.EndTick(); Bench.EndTick(); }
    }

    // Game values saved the first time an override applies, restored when the setting goes back to
    // "leave" or the plugin fails. The overrides also apply with Stereo=false, for uncapped flat baselines.
    private static int gameVSync = int.MinValue, gameTargetFps = int.MinValue;
    private static readonly RenderQueueLimit queueLimit = new();
    private static Camera hiddenFlatCamera;

    private static void ApplyFrameRateOverrides(bool active)
    {
        queueLimit.Update(active, XrStereoPlugin.QueuedFrames.Value);
        var vsync = XrStereoPlugin.VSync.Value;
        if (active && vsync >= 0)
        {
            if (gameVSync == int.MinValue) gameVSync = QualitySettings.vSyncCount;
            if (QualitySettings.vSyncCount != vsync) QualitySettings.vSyncCount = vsync;
        }
        else if (gameVSync != int.MinValue)
        {
            QualitySettings.vSyncCount = gameVSync;
            gameVSync = int.MinValue;
        }

        var fps = XrStereoPlugin.TargetFrameRate.Value;
        if (active && fps >= -1)
        {
            if (gameTargetFps == int.MinValue) gameTargetFps = Application.targetFrameRate;
            if (Application.targetFrameRate != fps) Application.targetFrameRate = fps;
        }
        else if (gameTargetFps != int.MinValue)
        {
            Application.targetFrameRate = gameTargetFps;
            gameTargetFps = int.MinValue;
        }

    }

    // FlatView=false: the battle camera stays the pose anchor but stops rendering to the monitor.
    private static void ApplyFlatView(bool active)
    {
        if (active && !XrStereoPlugin.FlatView.Value && !Motion.Active)
        {
            var anchor = FindAnchor();
            if (anchor != null && anchor.enabled)
            {
                anchor.enabled = false;
                hiddenFlatCamera = anchor;
            }
        }
        else if (hiddenFlatCamera != null)
        {
            hiddenFlatCamera.enabled = true;
            hiddenFlatCamera = null;
        }
    }

    // The battle camera, including while FlatView=false keeps it disabled.
    private static Camera FindAnchor()
    {
        if (hiddenFlatCamera != null && hiddenFlatCamera.gameObject.activeInHierarchy) return hiddenFlatCamera;
        return FindBattleCamera();
    }

    private static Camera FindBattleCamera()
    {
        foreach (var camera in Camera.allCameras)
            if (camera.name == XrStereoPlugin.CameraName.Value && camera.isActiveAndEnabled)
                return camera;
        return null;
    }

    private static void Initialize()
    {
        var log = XrStereoPlugin.L;
        xr = new OpenXr(XrStereoPlugin.LoaderPath.Value);

        var ext = Marshal.StringToHGlobalAnsi("XR_KHR_D3D11_enable");
        var extList = stackalloc IntPtr[1];
        extList[0] = ext;
        var create = new XrInstanceCreateInfo { Type = XrType.InstanceCreateInfo, EnabledExtensionCount = 1, EnabledExtensionNames = (IntPtr)extList };
        var name = System.Text.Encoding.ASCII.GetBytes("DawnOfWar4VR");
        for (var i = 0; i < name.Length; i++) create.ApplicationInfo.ApplicationName[i] = name[i];
        create.ApplicationInfo.ApiVersion = 1UL << 48;
        ulong inst;
        OpenXr.Check(xr.CreateInstance(&create, &inst), "xrCreateInstance");
        instance = inst;
        Marshal.FreeHGlobal(ext);
        xr.LoadInstanceFunctions(instance);

        var sysInfo = new XrSystemGetInfo { Type = XrType.SystemGetInfo, FormFactor = FormFactorHmd };
        ulong sys;
        OpenXr.Check(xr.GetSystem(instance, &sysInfo, &sys), "xrGetSystem");
        system = sys;
        var req = new XrGraphicsRequirementsD3D11 { Type = XrType.GraphicsRequirementsD3D11 };
        OpenXr.Check(xr.GetD3D11GraphicsRequirements(instance, system, &req), "xrGetD3D11GraphicsRequirementsKHR");

        // The game's device, from any Unity texture's native resource.
        var probe = new RenderTexture(4, 4, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        probe.Create();
        device = D3D11.DeviceFromResource(probe.GetNativeTexturePtr());
        probe.Release();
        context = D3D11.ImmediateContext(device);
        var protectedMt = D3D11.EnableMultithreadProtection(device);
        log.LogInfo($"D3D11 device 0x{device:X}, multithread protection {(protectedMt ? "on" : "unavailable")}; runtime adapter LUID {req.LuidHigh:X8}:{req.LuidLow:X8}, min feature level 0x{req.MinFeatureLevel:X}.");

        var binding = new XrGraphicsBindingD3D11 { Type = XrType.GraphicsBindingD3D11, Device = device };
        var sessionInfo = new XrSessionCreateInfo { Type = XrType.SessionCreateInfo, Next = (IntPtr)(&binding), SystemId = system };
        ulong sess;
        OpenXr.Check(xr.CreateSession(instance, &sessionInfo, &sess), "xrCreateSession");
        session = sess;

        var spaceInfo = new XrReferenceSpaceCreateInfo { Type = XrType.ReferenceSpaceCreateInfo, ReferenceSpaceType = LocalSpace, Pose = XrPosef.Identity };
        ulong sp;
        OpenXr.Check(xr.CreateReferenceSpace(session, &spaceInfo, &sp), "xrCreateReferenceSpace");
        space = sp;
        Motion.Init(xr, instance, session);

        uint count;
        var configViews = stackalloc XrViewConfigurationView[2];
        configViews[0].Type = configViews[1].Type = XrType.ViewConfigurationView;
        OpenXr.Check(xr.EnumerateViewConfigurationViews(instance, system, StereoViewConfig, 2, &count, configViews), "xrEnumerateViewConfigurationViews");
        var scale = Mathf.Clamp(XrStereoPlugin.RenderScale.Value, 0.2f, 1.5f);
        width = (int)(configViews[0].RecommendedWidth * scale) & ~1;
        height = (int)(configViews[0].RecommendedHeight * scale) & ~1;

        uint formatCount;
        OpenXr.Check(xr.EnumerateSwapchainFormats(session, 0, &formatCount, null), "xrEnumerateSwapchainFormats");
        var formats = stackalloc long[(int)formatCount];
        OpenXr.Check(xr.EnumerateSwapchainFormats(session, formatCount, &formatCount, formats), "xrEnumerateSwapchainFormats");
        var formatList = new List<long>();
        for (var i = 0; i < formatCount; i++) formatList.Add(formats[i]);
        if (!formatList.Contains(DxgiR8G8B8A8UnormSrgb))
            throw new InvalidOperationException($"Runtime lacks R8G8B8A8_UNORM_SRGB; offers {string.Join(",", formatList)}");

        for (var eye = 0; eye < 2; eye++)
        {
            var sc = new XrSwapchainCreateInfo
            {
                Type = XrType.SwapchainCreateInfo, UsageFlags = 0x1 | 0x20, Format = DxgiR8G8B8A8UnormSrgb,
                SampleCount = 1, Width = (uint)width, Height = (uint)height, FaceCount = 1, ArraySize = 1, MipCount = 1
            };
            ulong chain;
            OpenXr.Check(xr.CreateSwapchain(session, &sc, &chain), "xrCreateSwapchain");
            swapchains[eye] = chain;
            uint imageCount;
            OpenXr.Check(xr.EnumerateSwapchainImages(chain, 0, &imageCount, null), "xrEnumerateSwapchainImages");
            var images = new XrSwapchainImageD3D11[imageCount];
            for (var i = 0; i < imageCount; i++) images[i].Type = XrType.SwapchainImageD3D11;
            fixed (XrSwapchainImageD3D11* p = images)
                OpenXr.Check(xr.EnumerateSwapchainImages(chain, imageCount, &imageCount, p), "xrEnumerateSwapchainImages");
            swapImages[eye] = images.Select(i => i.Texture).ToArray();

        }
        EnsureEyeSize();

        statStart = Time.realtimeSinceStartup;
        log.LogInfo($"OpenXR session created: eye {width}x{height} (scale {scale}), {swapImages[0].Length} images per eye, formats [{string.Join(",", formatList)}]; game vSyncCount {QualitySettings.vSyncCount}, targetFrameRate {Application.targetFrameRate}.");
        WriteJson("xr-status.json", new { status = "session-created", width, height });
    }

    private static void PollEvents()
    {
        var buffer = stackalloc byte[4016];
        while (true)
        {
            *(int*)buffer = XrType.EventDataBuffer;
            *(IntPtr*)(buffer + 8) = IntPtr.Zero;
            var result = xr.PollEvent(instance, buffer);
            OpenXr.Check(result, "xrPollEvent");
            if (result != 0) return; // XR_EVENT_UNAVAILABLE
            if (*(int*)buffer != XrType.EventDataSessionStateChanged) continue;
            state = (XrSessionState)(*(int*)(buffer + 24));
            XrStereoPlugin.L.LogInfo($"OpenXR session state: {state}");
            switch (state)
            {
                case XrSessionState.Ready:
                    var begin = new XrSessionBeginInfo { Type = XrType.SessionBeginInfo, PrimaryViewConfigurationType = StereoViewConfig };
                    OpenXr.Check(xr.BeginSession(session, &begin), "xrBeginSession");
                    sessionRunning = true;
                    break;
                case XrSessionState.Stopping:
                    sessionRunning = false;
                    OpenXr.Check(xr.EndSession(session), "xrEndSession");
                    break;
                case XrSessionState.Exiting:
                case XrSessionState.LossPending:
                    sessionRunning = false;
                    failed = true; Motion.Reset();
                    WriteJson("xr-status.json", new { status = "session-" + state });
                    return;
            }
        }
    }

    private static void RunFrame()
    {
        if (renderThreadError != null) throw new InvalidOperationException("render thread: " + renderThreadError);
        if (XrStereoPlugin.UseRenderEvent && !WaitForRenderThread()) return;
        var waitInfo = new XrInfoHeader { Type = XrType.FrameWaitInfo };
        var frameState = new XrFrameState { Type = XrType.FrameState };
        Bench.Mark();
        OpenXr.Check(xr.WaitFrame(session, &waitInfo, &frameState), "xrWaitFrame");
        Bench.Stage(Bench.Wait);
        Bench.SetPeriod(frameState.PredictedDisplayPeriod / 1e6f);
        if (displayPeriod == 0)
        {
            displayPeriod = frameState.PredictedDisplayPeriod;
            Bench.SetContext($"display_period_ms={displayPeriod / 1e6:0.###} vsync={QualitySettings.vSyncCount} target_fps={Application.targetFrameRate} {SettingsSummary()}");
            XrStereoPlugin.L.LogInfo($"Display period {displayPeriod / 1e6:0.###} ms; game vSyncCount {QualitySettings.vSyncCount}, targetFrameRate {Application.targetFrameRate}, screen {Screen.currentResolution}.");
        }
        if (XrStereoPlugin.UseRenderEvent)
        {
            RunFrameRenderEvent(frameState);
            return;
        }
        var beginInfo = new XrInfoHeader { Type = XrType.FrameBeginInfo };
        OpenXr.Check(xr.BeginFrame(session, &beginInfo), "xrBeginFrame");
        Bench.Stage(Bench.Begin);

        var layer = new XrCompositionLayerProjection { Type = XrType.CompositionLayerProjection, Space = space, ViewCount = 2 };
        var layerPtr = stackalloc IntPtr[1];
        uint layerCount = 0;
        fixed (XrCompositionLayerProjectionView* lv = layerViews)
        {
            if (frameState.ShouldRender != 0 && RenderEyes(frameState.PredictedDisplayTime))
            {
                layer.Views = (IntPtr)lv;
                layerPtr[0] = (IntPtr)(&layer);
                layerCount = 1;
                submitted++;
            }
            else empty++;

            var endInfo = new XrFrameEndInfo
            {
                Type = XrType.FrameEndInfo, DisplayTime = frameState.PredictedDisplayTime,
                EnvironmentBlendMode = OpaqueBlend, LayerCount = layerCount, Layers = (IntPtr)layerPtr
            };
            Bench.Mark();
            OpenXr.Check(xr.EndFrame(session, &endInfo), "xrEndFrame");
            Bench.Stage(Bench.End);
        }
    }

    // ---- SubmitMode=RenderEvent ----
    // The main thread waits for the frame, renders both eyes (Unity queues the GPU work for its render
    // thread) and issues a plugin event. Unity runs the event on its render thread after the eye
    // renders, in order. EarlyBegin moves only xrBeginFrame into a preceding event. The final
    // event copies any remaining eyes and ends the frame. With -force-gfx-direct events run immediately.
    private const int Slots = 4;
    private static readonly long[] slotDisplayTime = new long[Slots];
    private static readonly bool[] slotLayer = new bool[Slots], slotRows = new bool[Slots];
    private static string frameFlip;
    private static readonly XrCompositionLayerProjectionView[] slotViews = new XrCompositionLayerProjectionView[Slots * 2];
    private static readonly IntPtr[] slotSource = new IntPtr[Slots * 2];
    // Published before the intermediate event. Never write this from the
    // final event setup, which may run concurrently with that callback.
    private static readonly (IntPtr Source, int W, int H)[] leftSource = new (IntPtr, int, int)[Slots];
    private static readonly int[] slotW = new int[Slots], slotH = new int[Slots];
    private static int nextSlot;
    private static readonly RenderEvents renderEvents = new(Slots);
    private static readonly FramePairing pairing = new(Slots);
    private static long earlyTicks;
    private static volatile int issuedEvents, reachedSubmits, eyeFlushes;
    private static volatile string renderThreadError;
    private static IntPtr renderEventPtr;

    private static void RunFrameRenderEvent(XrFrameState frameState)
    {
        if (renderEventPtr == IntPtr.Zero)
            renderEventPtr = Marshal.GetFunctionPointerForDelegate(renderEventDelegate);
        var slot = nextSlot++ % Slots;
        pairing.Waited(slot, frameState.PredictedDisplayTime);
        bool early = frameState.ShouldRender != 0 && XrStereoPlugin.EarlyBegin.Value;
        if (early) GL.IssuePluginEvent(renderEventPtr, renderEvents.BeginId(slot));
        emptyReason = frameState.ShouldRender != 0 ? "" : "shouldRender=0";
        var ok = frameState.ShouldRender != 0 && RenderEyes(frameState.PredictedDisplayTime, inline: false,
            flushSlot: early && XrStereoPlugin.FlushAfterEye0.Value ? slot : -1,
            copySlot: early && XrStereoPlugin.EarlyLeftCopy.Value ? slot : -1);
        if (frameState.ShouldRender == 0 && XrStereoPlugin.RenderWhenIdle.Value && RenderEyes(frameState.PredictedDisplayTime, inline: false))
        {
            idleRendered++; // eye targets updated for the mod's snapshots; nothing is submitted
            emptyReason = "shouldRender=0 (rendered for snapshots)";
        }
        slotDisplayTime[slot] = frameState.PredictedDisplayTime;
        slotLayer[slot] = ok;
        slotRows[slot] = frameFlip == "Rows";
        if (ok)
        {
            slotViews[slot * 2] = layerViews[0];
            slotViews[slot * 2 + 1] = layerViews[1];
            slotSource[slot * 2] = eyeNative[0];
            slotSource[slot * 2 + 1] = eyeNative[1];
            slotW[slot] = eyeW;
            slotH[slot] = eyeH;
            submitted++;
        }
        else empty++;
        issuedEvents++;
        GL.IssuePluginEvent(renderEventPtr, renderEvents.SubmitId(slot, early));
        Bench.Stage(Bench.End);
    }

    // OpenXR requires xrBeginFrame for frame N before xrWaitFrame for frame N+1 can return. Wait for
    // the render thread to reach the previous frame's event rather than rely on the runtime to block.
    private static readonly SubmitGate gate = new();
    private static int deferred;
    private static bool WaitForRenderThread()
    {
        Bench.Mark();
        int wait = Math.Max(0, XrStereoPlugin.SubmitWaitMs.Value);
        int timeout = Math.Max(1, XrStereoPlugin.SubmitTimeoutMs.Value);
        while (true)
        {
            var result = gate.Poll(issuedEvents != reachedSubmits, Bench.NowMs, wait, timeout);
            if (renderThreadError != null) throw new InvalidOperationException("render thread: " + renderThreadError);
            if (result == SubmitGate.Result.Wait) { Thread.Yield(); continue; }
            Bench.Stage(Bench.RtWait);
            if (result == SubmitGate.Result.Failed)
                throw new TimeoutException($"XR submit event still pending after {timeout} ms");
            if (result == SubmitGate.Result.Defer)
            {
                // Tick's finally releases outgoing input via Motion.EndTick.
                if (++deferred == 1) XrStereoPlugin.L.LogWarning("XR submit delayed, deferring stereo.");
                return false;
            }
            if (deferred != 0)
            {
                XrStereoPlugin.L.LogInfo($"XR submit recovered after {deferred} deferred ticks.");
                deferred = 0;
            }
            return true;
        }
    }

    // A kept-alive delegate, not [UnmanagedCallersOnly]: the interop CoreModule defines its own copy of
    // that attribute in the same namespace, which makes the name ambiguous.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void RenderEventCallback(int eventId);
    private static readonly RenderEventCallback renderEventDelegate = OnRenderEvent;

    private static void OnRenderEvent(int eventId)
    {
        if (failed || renderThreadError != null) return;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        bool submitting = false;
        try
        {
            if (renderEvents.TakeLeft(eventId, out int leftSlot))
            {
                var src = leftSource[leftSlot];
                CopyEyeToSwapchain(0, false, src.Source, src.W, src.H);
                earlyTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                return;
            }
            if (renderEvents.TakeFlush(eventId))
            {
                D3D11.Flush(context);
                ++eyeFlushes;
                return;
            }
            var (slot, begin, submit) = renderEvents.Receive(eventId);
            if (submit)
            {
                GpuTimer.BeginDirect(gpuSubmit);
                submitting = true;
            }
            if (begin)
            {
                var beginInfo = new XrInfoHeader { Type = XrType.FrameBeginInfo };
                int status = OpenXr.Check(xr.BeginFrame(session, &beginInfo), "xrBeginFrame (render thread)");
                pairing.Began(slot, !submit, status);
            }
            if (!submit)
            {
                earlyTicks = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                return;
            }
            // The optional earlier callback cannot authorize eye target reuse.
            reachedSubmits++;
            var lv = stackalloc XrCompositionLayerProjectionView[2];
            var layer = new XrCompositionLayerProjection { Type = XrType.CompositionLayerProjection, Space = space, ViewCount = 2, Views = (IntPtr)lv };
            var layerPtr = stackalloc IntPtr[1];
            layerPtr[0] = (IntPtr)(&layer);
            uint layerCount = 0;
            if (slotLayer[slot])
            {
                for (var eye = 0; eye < 2; eye++)
                {
                    if (eye != 0 || !renderEvents.LeftCopied)
                        CopyEyeToSwapchain(eye, slotRows[slot], slotSource[slot * 2 + eye], slotW[slot], slotH[slot]);
                    lv[eye] = slotViews[slot * 2 + eye];
                }
                layerCount = 1;
            }
            var endInfo = new XrFrameEndInfo
            {
                Type = XrType.FrameEndInfo, DisplayTime = slotDisplayTime[slot],
                EnvironmentBlendMode = OpaqueBlend, LayerCount = layerCount, Layers = (IntPtr)layerPtr
            };
            int endStatus = OpenXr.Check(xr.EndFrame(session, &endInfo), "xrEndFrame (render thread)");
            pairing.Ended(slot, endInfo.DisplayTime, endStatus);
            Bench.LastLeftCopy = renderEvents.LeftCopied && layerCount == 1 ? 1 : 0;
        }
        catch (Exception ex)
        {
            renderThreadError = ex.ToString();
        }
        if (submitting) GpuTimer.EndDirect(gpuSubmit);
        Bench.RenderThreadMs = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - t0 + earlyTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        earlyTicks = 0;
    }

    private static void CopyEyeToSwapchain(int eye, bool rows, IntPtr source, int w, int h)
    {
        var acquire = new XrInfoHeader { Type = XrType.SwapchainImageAcquireInfo };
        uint index;
        OpenXr.Check(xr.AcquireSwapchainImage(swapchains[eye], &acquire, &index), "xrAcquireSwapchainImage");
        var wait = new XrSwapchainImageWaitInfo { Type = XrType.SwapchainImageWaitInfo, Timeout = 100_000_000 };
        try
        {
            OpenXr.Check(xr.WaitSwapchainImage(swapchains[eye], &wait), "xrWaitSwapchainImage");
            if (rows) D3D11.CopyFlippedRows(context, swapImages[eye][index], source, w, h);
            else if (w == width && h == height) D3D11.CopyResource(context, swapImages[eye][index], source);
            else D3D11.CopyRegion(context, swapImages[eye][index], source, w, h);
        }
        finally
        {
            var release = new XrInfoHeader { Type = XrType.SwapchainImageReleaseInfo };
            xr.ReleaseSwapchainImage(swapchains[eye], &release);
        }
    }

    private static InputGate InputFocused(bool scripted, XrViewState viewState) =>
        InputReadiness.View(state == XrSessionState.Focused, scripted,
            scripted && XrStereoPlugin.HeadPath.Value == "Hold" && !string.IsNullOrWhiteSpace(Motion.ProbeRequest),
            viewState.ViewStateFlags);

    private static bool RenderEyes(long displayTime, bool inline = true, int flushSlot = -1, int copySlot = -1)
    {
        var anchor = FindAnchor();
        bool menu = Motion.ChooseMenu(anchor);
        // Resolve once so both eyes, snapshot and queued copy agree across transitions.
        frameFlip = DesktopScene.Transfer(XrStereoPlugin.FlipMethod.Value);
        if (!menu && anchor is null) { emptyReason = "no anchor camera"; return false; }

        var locate = new XrViewLocateInfo { Type = XrType.ViewLocateInfo, ViewConfigurationType = StereoViewConfig, DisplayTime = displayTime, Space = space };
        var viewState = new XrViewState { Type = XrType.ViewState };
        uint count;
        views[0].Type = views[1].Type = XrType.View;
        fixed (XrView* v = views)
            OpenXr.Check(xr.LocateViews(session, &locate, &viewState, 2, &count, v), "xrLocateViews");
        var scripted = ApplyScriptedHead();
        // Orientation + position valid; a scripted head only needs the runtime's eye offsets and FOVs.
        if ((viewState.ViewStateFlags & 0x3) != 0x3 && !(scripted && views[0].Fov.AngleRight > views[0].Fov.AngleLeft))
        { emptyReason = $"view flags 0x{viewState.ViewStateFlags:X}"; return false; }

        if (!haveCentre) Recenter();
        else if (RecenterRequested())
        {
            Motion.ShowHomeReset();
            Recenter();
        }

        if (menu)
        {
            EnsureEyeSize();
            Vector3 pos = default;
            var rot = Quaternion.identity;
            float units = 1;
            Motion.Frame(null, ref pos, ref rot, ref units, centrePos, centreYawInv, views, space,
                displayTime, InputFocused(scripted, viewState));
            if (Motion.Overlay == null) { emptyReason = "waiting for menu image"; return false; }
            for (int eye = 0; eye < 2; eye++)
            {
                var view = views[eye];
                // The HUD shader draws in metres and discards projection depth.
                Motion.Draw(eyeTargets[eye], Projection(view.Fov, 0, 1),
                    centreYawInv * (ToUnityPos(view.Pose) - centrePos), centreYawInv * ToUnityRot(view.Pose));
                layerViews[eye] = new XrCompositionLayerProjectionView
                {
                    Type = XrType.CompositionLayerProjectionView, Pose = view.Pose, Fov = view.Fov,
                    Swapchain = swapchains[eye], ExtentWidth = eyeW, ExtentHeight = eyeH
                };
            }
            MaybeSnapshot();
            return true;
        }
        var anchorPos = anchor.transform.position;
        var anchorRot = anchor.transform.rotation;
        LogAnchorCulling(anchor);
        // AnchorLock (test only): the eyes keep the anchor pose from when the lock was set, so the game's camera
        // can pan away and checks can see whether the game culls by its own camera's frustum.
        if (XrStereoPlugin.AnchorLock.Value)
        {
            if (!anchorLocked) { lockedPos = anchorPos; lockedRot = anchorRot; anchorLocked = true; XrStereoPlugin.L.LogInfo($"Anchor locked at {anchorPos}."); }
            anchorPos = lockedPos; anchorRot = lockedRot;
        }
        else anchorLocked = false;
        var scale = XrStereoPlugin.WorldScale.Value;
        using (new Bench.Sample("cpu:motion"))
            Motion.Frame(anchor, ref anchorPos, ref anchorRot, ref scale, centrePos, centreYawInv, views, space, displayTime,
                InputFocused(scripted, viewState));
        var separate = XrStereoPlugin.EyeCameraMode.Value != "Main";
        EnsureEyeSize();
        if (separate)
        {
            EnsureEyeCameras(anchor);
            ApplyEyeFrameSettings(anchor);
        }

        if (XrStereoPlugin.VerifiedBuild == 27209568 && separate && !inline && XrStereoPlugin.StereoPath.Value == "XrLayout" && Hooks.HookError == null && Hooks.EnsureLayoutHooks())
        {
            if (XrStereoPlugin.XrLayoutEyeSwitch.Value == "TryCull") Hooks.EnsureLegacyCullHooks();
            if (RenderEyesLayout(anchor, anchorPos, anchorRot, scale)) { MaybeSnapshot(); return true; }
        }

        if (PeripheralPoses.Enabled && separate && Motion.Active && !Motion.Menu && !Motion.KeyboardMouse &&
            (scripted || InputFocused(false,viewState)==InputGate.Unknown))
        {
            CrowdEye CurrentEye(int eye)
            {
                var view=views[eye];
                var pos=anchorPos+anchorRot*(centreYawInv*(ToUnityPos(view.Pose)-centrePos)*scale);
                var rot=anchorRot*(XrStereoPlugin.IgnoreHeadRotation.Value ? Quaternion.identity : centreYawInv*ToUnityRot(view.Pose));
                return new(new(pos.x,pos.y,pos.z),new(-rot.x,-rot.y,-rot.z,rot.w),
                    MathF.Tan(view.Fov.AngleLeft),MathF.Tan(view.Fov.AngleRight),
                    MathF.Tan(view.Fov.AngleDown),MathF.Tan(view.Fov.AngleUp));
            }
            PeripheralPoses.Frame(new(CurrentEye(0),CurrentEye(1)));
        }

        // Only change scheduling. All camera, projection, HUD and target
        // indexes stay attached to the physical eye, including bench spans.
        int first = EyeTransfer.FirstEye(XrStereoPlugin.RightFirst.Value, inline, separate,
            XrStereoPlugin.StereoPath.Value == "TwoCameras", XrStereoPlugin.FlushAfterEye0.Value);
        Bench.RecordFirstEye(first);
        bool copyLeft = copySlot >= 0 && flushSlot < 0 && !inline && separate && first == 0 &&
            XrStereoPlugin.VerifiedBuild == 27288060 && DesktopScene.HeadsetOnly &&
            XrStereoPlugin.StereoPath.Value == "TwoCameras" && frameFlip == "Fov" &&
            !XrStereoPlugin.PairBatch.Value;
        bool paired = false;
        bool requestPair = XrStereoPlugin.PairBatch.Value && XrStereoPlugin.VerifiedBuild == 27288060 &&
            !inline && separate && first == 0 && !XrStereoPlugin.FlushAfterEye0.Value &&
            XrStereoPlugin.StereoPath.Value == "TwoCameras" && DesktopScene.HeadsetOnly && frameFlip == "Fov";
        if (requestPair)
        {
            var second = eyeCameras[1];
            var view = views[1];
            var offset = centreYawInv * (ToUnityPos(view.Pose) - centrePos) * scale;
            var rot = XrStereoPlugin.IgnoreHeadRotation.Value ? Quaternion.identity : centreYawInv * ToUnityRot(view.Pose);
            second.CopyFrom(anchor);
            second.enabled = false;
            second.transform.SetPositionAndRotation(anchorPos + anchorRot * offset, anchorRot * rot);
            second.projectionMatrix = Projection(view.Fov, anchor.nearClipPlane, anchor.farClipPlane);
            second.targetTexture = eyeTargets[1];
        }
        // Controller props are visible to the eye cameras only, never the desktop view.
        ControllerModels.Show(true);
        for (var draw = 0; draw < 2; draw++)
        {
            int eye = first ^ draw;
            var pose = views[eye].Pose;
            var localPos = centreYawInv * (ToUnityPos(pose) - centrePos) * scale;
            var localRot = XrStereoPlugin.IgnoreHeadRotation.Value ? Quaternion.identity : centreYawInv * ToUnityRot(pose);
            var camera = separate ? eyeCameras[eye] : anchor;
            if (separate && !paired)
            {
                camera.CopyFrom(anchor);
                camera.enabled = false;
            }
            camera.transform.SetPositionAndRotation(anchorPos + anchorRot * localPos, anchorRot * localRot);
            var flipMethod = frameFlip;
            CrowdProfile.Eye(eye, anchorPos + anchorRot * localPos, anchorRot * localRot, views[eye].Fov);
            var projection = Projection(views[eye].Fov, anchor.nearClipPlane, anchor.farClipPlane);
            if (flipMethod == "Projection")
            {
                projection.m10 = -projection.m10; projection.m11 = -projection.m11;
                projection.m12 = -projection.m12; projection.m13 = -projection.m13;
            }
            camera.projectionMatrix = projection;
            camera.targetTexture = eyeTargets[eye];

            Bench.Stage(Bench.Locate);
            if (!inline)
            {
                GpuTimer.Begin(eye == 0 ? gpuEye0 : gpuEye1);
                InEyeRender = true;
                try
                {
                    using var span = new Bench.Sample(eye == 0 ? "cpu:camera0" : "cpu:camera1");
                    if (flipMethod == "Projection")
                    {
                        GL.invertCulling = true;
                        try { camera.Render(); }
                        finally { GL.invertCulling = false; }
                    }
                    else if (requestPair && eye == 0 && DesktopScene.StartPair(camera, eyeCameras[1]))
                    {
                        try { camera.Render(); }
                        finally { paired = DesktopScene.EndPair(); }
                        // The camera0 span now includes both views. Camera1
                        // retains HUD work only. Count actual appends per row.
                        if (paired) Bench.AddExtra("diag:paired", 1);
                    }
                    else if (!paired) camera.Render();
                }
                finally { InEyeRender = false; }
                using (new Bench.Sample(eye == 0 ? "cpu:hud0" : "cpu:hud1"))
                    Motion.Draw(eyeTargets[eye], projection, centreYawInv * (ToUnityPos(pose) - centrePos), localRot);
                GpuTimer.End(eye == 0 ? gpuEye0 : gpuEye1);
                if (eye == 0 && flushSlot >= 0 && separate)
                    GL.IssuePluginEvent(renderEventPtr, renderEvents.FlushId(flushSlot));
                if (eye == 0 && copyLeft)
                {
                    leftSource[copySlot] = (eyeNative[0], eyeW, eyeH);
                    GL.IssuePluginEvent(renderEventPtr, renderEvents.LeftId(copySlot));
                }
                Bench.Stage(eye == 0 ? Bench.Render0 : Bench.Render1);
                layerViews[eye] = new XrCompositionLayerProjectionView
                {
                    Type = XrType.CompositionLayerProjectionView, Pose = pose, Fov = flipMethod == "Fov" ? UpsideDown(views[eye].Fov) : views[eye].Fov,
                    Swapchain = swapchains[eye], ExtentWidth = eyeW, ExtentHeight = eyeH
                };
                continue;
            }
            var acquire = new XrInfoHeader { Type = XrType.SwapchainImageAcquireInfo };
            uint index;
            OpenXr.Check(xr.AcquireSwapchainImage(swapchains[eye], &acquire, &index), "xrAcquireSwapchainImage");
            var wait = new XrSwapchainImageWaitInfo { Type = XrType.SwapchainImageWaitInfo, Timeout = 100_000_000 };
            try
            {
                OpenXr.Check(xr.WaitSwapchainImage(swapchains[eye], &wait), "xrWaitSwapchainImage");
                if (flipMethod == "Projection")
                {
                    GL.invertCulling = true; // the mirrored projection reverses triangle winding
                    try { camera.Render(); }
                    finally { GL.invertCulling = false; }
                }
                else camera.Render();
                Motion.Draw(eyeTargets[eye], projection, centreYawInv * (ToUnityPos(pose) - centrePos), localRot);
                Bench.Stage(eye == 0 ? Bench.Render0 : Bench.Render1);
                if (flipMethod == "Blit")
                {
                    Graphics.Blit(eyeTargets[eye], flipTargets[eye], new Vector2(1f, -1f), new Vector2(0f, 1f));
                    RenderTexture.active = null; // Blit leaves the flip target bound; the game must not inherit it.
                    D3D11.CopyRegion(context, swapImages[eye][index], flipNative[eye], eyeW, eyeH);
                }
                else if (flipMethod == "Rows")
                    D3D11.CopyFlippedRows(context, swapImages[eye][index], eyeNative[eye], eyeW, eyeH);
                else D3D11.CopyRegion(context, swapImages[eye][index], eyeNative[eye], eyeW, eyeH); // None, Fov
            }
            finally
            {
                var release = new XrInfoHeader { Type = XrType.SwapchainImageReleaseInfo };
                xr.ReleaseSwapchainImage(swapchains[eye], &release);
                Bench.Stage(eye == 0 ? Bench.Copy0 : Bench.Copy1);
            }

            layerViews[eye] = new XrCompositionLayerProjectionView
            {
                Type = XrType.CompositionLayerProjectionView, Pose = pose, Fov = flipMethod == "Fov" ? UpsideDown(views[eye].Fov) : views[eye].Fov,
                Swapchain = swapchains[eye], ExtentWidth = eyeW, ExtentHeight = eyeH
            };
        }
        ControllerModels.Show(false);

        if (!separate)
        {
            anchor.transform.SetPositionAndRotation(anchorPos, anchorRot);
            anchor.ResetProjectionMatrix();
            anchor.targetTexture = null;
        }

        DesktopScene.Arm(anchor);
        MaybeSnapshot();
        return true;
    }

    // StereoPath=XrLayout: one Camera.Render on eye camera 0; Hooks give HDRP one pass per eye and move
    // the camera to each eye before HDRP prepares that pass. Returns false (caller falls back to two
    // cameras for this frame) when the hooks didn't see both passes.
    private static bool RenderEyesLayout(Camera anchor, Vector3 anchorPos, Quaternion anchorRot, float scale)
    {
        var camera = eyeCameras[0];
        camera.CopyFrom(anchor);
        camera.enabled = false;
        var flipMethod = frameFlip;
        for (var eye = 0; eye < 2; eye++)
        {
            var pose = views[eye].Pose;
            Hooks.EyePos[eye] = anchorPos + anchorRot * (centreYawInv * (ToUnityPos(pose) - centrePos) * scale);
            Hooks.EyeRot[eye] = anchorRot * (XrStereoPlugin.IgnoreHeadRotation.Value ? Quaternion.identity : centreYawInv * ToUnityRot(pose));
            Hooks.EyeProj[eye] = Projection(views[eye].Fov, anchor.nearClipPlane, anchor.farClipPlane);
            Hooks.EyeTarget[eye] = eyeTargets[eye];
        }
        // The TryCull-driven route needs the appended pass to share pass 0's culling (HDRP must not call
        // TryCull for it), so culling is always shared now; XrLayoutCulling=PerEye is not available.
        Hooks.SharedCull = true;
        if (Hooks.SharedCull)
            Hooks.SharedCullMatrix = CombinedCullMatrix(Hooks.EyePos[0], Hooks.EyePos[1], Hooks.EyeRot[0], views[0].Fov, views[1].Fov,
                anchor.nearClipPlane, anchor.farClipPlane);
        // Start at eye 0 so anything HDRP reads before the first pass hook is sane.
        camera.transform.SetPositionAndRotation(Hooks.EyePos[0], Hooks.EyeRot[0]);
        camera.projectionMatrix = Hooks.EyeProj[0];
        camera.targetTexture = eyeTargets[0];
        // pass 0's cull serves both eyes. Eye0 (diagnostic, 2026-12-10): cull with eye 0's own frustum, so objects only
        // eye 1 sees can be missing at the right edge; used to test whether the combined cull changes the left image.
        if (Hooks.SharedCull && XrStereoPlugin.XrLayoutCulling.Value != "Eye0") camera.cullingMatrix = Hooks.SharedCullMatrix;
        if (!layoutHdCameraReady)
        {
            // Crash bisect (2026-12-10): create pass 1's HDCamera (camera, multipassId 1) here, outside
            // HDRP's render loop, before HDRP would create it for the appended pass.
            Hooks.Trace("pre-create HDCamera(eye camera, 1)");
            var hd1 = HDCamera.GetOrCreate(camera, 1);
            Hooks.Trace($"pre-created HDCamera 1: {(hd1 != null ? "ok" : "null")}");
            layoutHdCameraReady = true;
        }
        Hooks.AddCameraCalls = Hooks.PassesPrepared = Hooks.AddPassCalls = Hooks.Appended = Hooks.Pass1Prepared = 0;
        Hooks.LayoutCamera = camera;
        Bench.Stage(Bench.Locate);
        GpuTimer.Begin(gpuEyes);
        InEyeRender = true;
        Hooks.Trace("render start");
        try { camera.Render(); }
        finally
        {
            Hooks.Trace("render returned");
            InEyeRender = false;
            Hooks.LayoutCamera = null;
            camera.ResetCullingMatrix();
        }
        GpuTimer.End(gpuEyes);
        Bench.Stage(Bench.Render0);
        if (!layoutLogged && Hooks.PassesPrepared == 2)
        {
            layoutLogged = true;
            XrStereoPlugin.L.LogInfo($"XrLayout working: AddCamera x{Hooks.AddCameraCalls}, AddPass x{Hooks.AddPassCalls}, appended x{Hooks.Appended}, passes prepared x{Hooks.PassesPrepared}.");
        }
        if (Hooks.AddCameraCalls + Hooks.AddPassCalls + Hooks.Appended != 1 || Hooks.PassesPrepared != 2)
        {
            if (!layoutWarned)
            {
                layoutWarned = true;
                XrStereoPlugin.L.LogWarning($"XrLayout: hooks saw AddCamera x{Hooks.AddCameraCalls}, AddPass x{Hooks.AddPassCalls}, appended x{Hooks.Appended}, passes prepared x{Hooks.PassesPrepared} (want one route and 2 passes); using two cameras this frame.");
            }
            return false;
        }
        for (var eye = 0; eye < 2; eye++)
            layerViews[eye] = new XrCompositionLayerProjectionView
            {
                Type = XrType.CompositionLayerProjectionView, Pose = views[eye].Pose, Fov = flipMethod == "Fov" ? UpsideDown(views[eye].Fov) : views[eye].Fov,
                Swapchain = swapchains[eye], ExtentWidth = eyeW, ExtentHeight = eyeH
            };
        return true;
    }

    // A culling matrix whose frustum contains both eye frusta: the union of the eyes' field-of-view
    // tangents, from an origin pulled back behind the eye midpoint far enough that the outer planes
    // still pass outside each eye (parallel eye axes assumed; both eyes share eye 0's rotation).
    internal static Matrix4x4 CombinedCullMatrix(Vector3 p0, Vector3 p1, Quaternion rot, XrFovf f0, XrFovf f1, float near, float far)
    {
        float l = Mathf.Min(Mathf.Tan(f0.AngleLeft), Mathf.Tan(f1.AngleLeft)), r = Mathf.Max(Mathf.Tan(f0.AngleRight), Mathf.Tan(f1.AngleRight));
        float u = Mathf.Max(Mathf.Tan(f0.AngleUp), Mathf.Tan(f1.AngleUp)), d = Mathf.Min(Mathf.Tan(f0.AngleDown), Mathf.Tan(f1.AngleDown));
        var half = (p1 - p0).magnitude * 0.5f;
        var back = half / Mathf.Max(0.05f, Mathf.Min(-l, r));
        var origin = (p0 + p1) * 0.5f - rot * Vector3.forward * back;
        var fov = new XrFovf { AngleLeft = Mathf.Atan(l), AngleRight = Mathf.Atan(r), AngleUp = Mathf.Atan(u), AngleDown = Mathf.Atan(d) };
        var proj = Projection(fov, near, far + back);
        var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(origin, rot, Vector3.one).inverse;
        return proj * view;
    }

    // (Re)create the eye render targets when EyeScale changes. Old targets are released through Unity,
    // so the release is queued after any render-thread event that still copies from them.
    private static void EnsureEyeSize()
    {
        var s = Mathf.Clamp(XrStereoPlugin.EyeScale.Value, 0.3f, 1f);
        var w = Math.Min(width, (int)(width * s) & ~1);
        var h = Math.Min(height, (int)(height * s) & ~1);
        if (w == eyeW && h == eyeH && eyeTargets[0] != null) return;
        for (var eye = 0; eye < 2; eye++)
        {
            if (eyeTargets[eye] != null) { eyeTargets[eye].Release(); UnityEngine.Object.Destroy(eyeTargets[eye]); }
            if (flipTargets[eye] != null) { flipTargets[eye].Release(); UnityEngine.Object.Destroy(flipTargets[eye]); }
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            rt.Create();
            eyeTargets[eye] = rt;
            eyeNative[eye] = rt.GetNativeTexturePtr();
            var flip = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            flip.Create();
            flipTargets[eye] = flip;
            flipNative[eye] = flip.GetNativeTexturePtr();
        }
        eyeW = w;
        eyeH = h;
        XrStereoPlugin.L.LogInfo($"Eye render size {w}x{h} (EyeScale {s}, swapchain {width}x{height}).");
    }

    private static void EnsureEyeCameras(Camera anchor)
    {
        if (eyeSource == anchor && eyeCameras[0] != null && eyeCameras[1] != null) return;
        var anchorHd = anchor.GetComponent<HDAdditionalCameraData>();
        for (var eye = 0; eye < 2; eye++)
        {
            if (eyeCameras[eye] != null) UnityEngine.Object.Destroy(eyeCameras[eye].gameObject);
            var go = new GameObject($"DoW4VR_Eye{eye}");
            UnityEngine.Object.DontDestroyOnLoad(go);
            var camera = go.AddComponent<Camera>();
            camera.CopyFrom(anchor);
            camera.enabled = false;
            var hd = go.AddComponent<HDAdditionalCameraData>();
            if (anchorHd != null) anchorHd.CopyTo(hd);
            eyeCameras[eye] = camera;
        }
        eyeSource = anchor;
        appliedFrameSettings = null;
        XrStereoPlugin.L.LogInfo($"Eye cameras created from {anchor.name} (HD data {(anchorHd != null ? "copied" : "missing")}).");
    }

    // The eye image is stored bottom-up; telling the compositor its top row looks down (and its bottom
    // row looks up) makes the compositor do the flip for free.
    private static XrFovf UpsideDown(XrFovf f) => new() { AngleLeft = f.AngleLeft, AngleRight = f.AngleRight, AngleUp = f.AngleDown, AngleDown = f.AngleUp };

    private static string appliedFrameSettings;
    private static int frameSettingsLogFrame = -1;

    // EyeFrameSettingsOff: start from the game camera's HD data, then force the listed features off.
    private static void ApplyEyeFrameSettings(Camera anchor)
    {
        var aa = XrStereoPlugin.EyeAntialiasing.Value ?? "";
        var want = (XrStereoPlugin.EyeFrameSettingsOff.Value ?? "") + "|" + aa;
        if (want == appliedFrameSettings)
        {
            if (Time.frameCount == frameSettingsLogFrame) LogEyeFrameSettings();
            return;
        }
        var fields = new List<FrameSettingsField>();
        foreach (var name in (XrStereoPlugin.EyeFrameSettingsOff.Value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<FrameSettingsField>(name, true, out var f)) fields.Add(f);
            else XrStereoPlugin.L.LogWarning($"EyeFrameSettingsOff: unknown FrameSettingsField '{name}'.");
        }
        var anchorHd = anchor.GetComponent<HDAdditionalCameraData>();
        for (var eye = 0; eye < 2; eye++)
        {
            var hd = eyeCameras[eye].GetComponent<HDAdditionalCameraData>();
            if (anchorHd != null) anchorHd.CopyTo(hd);
            if (aa.Length > 0 && Enum.TryParse<HDAdditionalCameraData.AntialiasingMode>(aa, true, out var mode)) hd.antialiasing = mode;
            if (fields.Count == 0) continue;
            var mask = hd.renderingPathCustomFrameSettingsOverrideMask;
            var settings = hd.renderingPathCustomFrameSettings;
            if (!hd.customRenderingSettings)
            {
                // Overrides only replace masked fields; start with an empty mask on top of the defaults.
                hd.customRenderingSettings = true;
                mask = new FrameSettingsOverrideMask();
            }
            foreach (var f in fields)
            {
                mask.mask[(uint)f] = true;
                settings.SetEnabled(f, false);
            }
            hd.renderingPathCustomFrameSettingsOverrideMask = mask;
            hd.renderingPathCustomFrameSettings = settings;
            // Read back (2026-12-10: toggles had no effect; find which step loses the change).
            var f0 = fields[0];
            var backMask = hd.renderingPathCustomFrameSettingsOverrideMask;
            var backSettings = hd.renderingPathCustomFrameSettings;
            XrStereoPlugin.L.LogInfo($"Eye {eye} frame settings read-back {f0}: custom={hd.customRenderingSettings} localMaskBit={mask.mask[(uint)f0]} " +
                $"maskBit={backMask.mask[(uint)f0]} enabled={backSettings.IsEnabled(f0)} sameAsAnchor={(anchorHd != null && hd.Pointer == anchorHd.Pointer)} " +
                $"eyeGo={hd.gameObject.name} anchorCustom={anchorHd?.customRenderingSettings}");
        }
        appliedFrameSettings = want;
        frameSettingsLogFrame = Time.frameCount + 2; // after HDRP has rendered with them
        XrStereoPlugin.L.LogInfo($"Eye frame settings off: [{string.Join(",", fields)}] (game camera custom settings: {anchorHd?.customRenderingSettings}).");
    }

    private static void LogEyeFrameSettings()
    {
        var hdCamera = HDCamera.GetOrCreate(eyeCameras[0], 0);
        var on = new List<string>();
        foreach (FrameSettingsField f in Enum.GetValues(typeof(FrameSettingsField)))
            if ((int)f >= 0 && hdCamera.frameSettings.IsEnabled(f)) on.Add(f.ToString());
        XrStereoPlugin.L.LogInfo($"Eye camera effective frame settings on: {string.Join(",", on)}");
    }

    // HeadPath: replace the located eye poses with the scripted head (ScriptedHead.cs). Switching the
    // path on takes the real head as the base and recentres on it; switching it off recentres on the real head.
    private static string headPathApplied = "Off";
    private static System.Numerics.Vector3 headBasePos;
    private static System.Numerics.Quaternion headBaseRot;
    private static double headStart;

    private static bool ApplyScriptedHead()
    {
        var path = XrStereoPlugin.HeadPath.Value ?? "Off";
        if (!ScriptedHead.IsOn(path))
        {
            if (headPathApplied != "Off") { headPathApplied = "Off"; haveCentre = false; XrStereoPlugin.L.LogInfo("Scripted head off; recentring on the real head."); }
            return false;
        }
        if (Array.IndexOf(ScriptedHead.Paths, path) < 0)
        {
            if (headPathApplied != path) XrStereoPlugin.L.LogWarning($"HeadPath '{path}' unknown; use one of {string.Join(",", ScriptedHead.Paths)}.");
            headPathApplied = path;
            return false;
        }
        var fresh = headPathApplied != path;
        if (fresh)
        {
            (headBasePos, headBaseRot) = ScriptedHead.Base(views[0].Pose, views[1].Pose);
            headStart = Time.realtimeSinceStartupAsDouble;
            headPathApplied = path;
        }
        ScriptedHead.Apply(ref views[0].Pose, ref views[1].Pose, headBasePos, headBaseRot, path,
            XrStereoPlugin.HeadAmplitude.Value, XrStereoPlugin.HeadPeriod.Value, XrStereoPlugin.HeadPitch.Value,
            Time.realtimeSinceStartupAsDouble - headStart);
        if (fresh)
        {
            Recenter(keepTable: haveCentre); // a freshness sweep must test the current zoom
            XrStereoPlugin.L.LogInfo($"Scripted head {path}: amplitude {XrStereoPlugin.HeadAmplitude.Value} period {XrStereoPlugin.HeadPeriod.Value} s pitch {XrStereoPlugin.HeadPitch.Value}.");
        }
        return true;
    }

    // Once per few seconds while it changes: does the game camera carry a custom culling matrix (Camera.CopyFrom
    // copies it to the eye cameras, which then cull with the game camera's narrow frustum)?
    private static float nextCullLog;
    private static string lastCullLog;
    private static void LogAnchorCulling(Camera anchor)
    {
        if (Time.unscaledTime < nextCullLog) return;
        nextCullLog = Time.unscaledTime + 5f;
        var implicitM = anchor.projectionMatrix * anchor.worldToCameraMatrix;
        var custom = anchor.cullingMatrix;
        float d = 0;
        for (var i = 0; i < 16; i++) d = Math.Max(d, Math.Abs(custom[i] - implicitM[i]));
        var line = $"custom culling matrix: {(d > 1e-3f ? "YES" : "no")} (max diff {d:0.###}); fov {anchor.fieldOfView:0.#}, far {anchor.farClipPlane:0}, occlusion {anchor.useOcclusionCulling}";
        if (line == lastCullLog) return;
        lastCullLog = line;
        XrStereoPlugin.L.LogInfo($"Game camera {anchor.name}: {line}.");
    }

    private static bool anchorLocked;
    private static Vector3 lockedPos;
    private static Quaternion lockedRot;

    private static bool RecenterRequested()
    {
        if (Motion.ConsumeRecenter()) return true;
        if ((GetAsyncKeyState(0x77) & 1) != 0) return true; // F8
        if (Time.unscaledTime < nextFilePoll) return false;
        nextFilePoll = Time.unscaledTime + 0.5f;
        var path = Path.Combine(Paths.BepInExRootPath, "xr-recenter.txt");
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    private static void Recenter(bool keepTable = false)
    {
        var head = (ToUnityPos(views[0].Pose) + ToUnityPos(views[1].Pose)) * 0.5f;
        var forward = ToUnityRot(views[0].Pose) * Vector3.forward;
        forward.y = 0;
        centreYawInv = forward.sqrMagnitude > 1e-6f ? Quaternion.Inverse(Quaternion.LookRotation(forward.normalized, Vector3.up)) : Quaternion.identity;
        centrePos = head;
        haveCentre = true;
        if (!keepTable) Motion.Reset(preserveLayout: true);
        XrStereoPlugin.L.LogInfo($"Recentred at {head}.");
    }

    private static Vector3 ToUnityPos(XrPosef p) => new(p.Px, p.Py, -p.Pz);
    private static Quaternion ToUnityRot(XrPosef p) => new(-p.Qx, -p.Qy, p.Qz, p.Qw);

    private static Matrix4x4 Projection(XrFovf fov, float near, float far)
    {
        float l = Mathf.Tan(fov.AngleLeft), r = Mathf.Tan(fov.AngleRight), t = Mathf.Tan(fov.AngleUp), b = Mathf.Tan(fov.AngleDown);
        var m = new Matrix4x4();
        m.m00 = 2f / (r - l); m.m02 = (r + l) / (r - l);
        m.m11 = 2f / (t - b); m.m12 = (t + b) / (t - b);
        m.m22 = -(far + near) / (far - near); m.m23 = -2f * far * near / (far - near);
        m.m32 = -1f;
        return m;
    }

    // Snapshot series for the freshness check (tools/freshness_check.py): BepInEx/xr-series.txt holding
    // "<count> <interval frames>" writes BepInEx/xr-series/left-NN.png, right-NN.png and series.json.
    private static int seriesLeft, seriesInterval, seriesIndex, seriesNext;
    private static readonly List<object> seriesEntries = new();
    private static float nextSeriesPoll;

    private static void MaybeSeries()
    {
        var dir = Path.Combine(Paths.BepInExRootPath, "xr-series");
        if (seriesLeft == 0)
        {
            if (Time.unscaledTime < nextSeriesPoll) return;
            nextSeriesPoll = Time.unscaledTime + 0.25f;
            var request = Path.Combine(Paths.BepInExRootPath, "xr-series.txt");
            if (!File.Exists(request)) return;
            var parts = File.ReadAllText(request).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            File.Delete(request);
            seriesLeft = parts.Length > 0 && int.TryParse(parts[0], out var n) ? Math.Clamp(n, 2, 64) : 8;
            seriesInterval = parts.Length > 1 && int.TryParse(parts[1], out var k) ? Math.Clamp(k, 1, 600) : 15;
            seriesIndex = 0;
            seriesNext = Time.frameCount;
            seriesEntries.Clear();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
        }
        if (Time.frameCount < seriesNext) return;
        SavePng(eyeTargets[0], Path.Combine(dir, $"left-{seriesIndex:00}.png"));
        SavePng(eyeTargets[1], Path.Combine(dir, $"right-{seriesIndex:00}.png"));
        var p = views[0].Pose;
        seriesEntries.Add(new { index = seriesIndex, frame = Time.frameCount, time = DateTime.Now.ToString("HH:mm:ss.fff"), state = state.ToString(),
            head = XrStereoPlugin.HeadPath.Value, stereo_path = XrStereoPlugin.StereoPath.Value, eye0 = new[] { p.Px, p.Py, p.Pz, p.Qx, p.Qy, p.Qz, p.Qw } });
        seriesIndex++;
        seriesNext = Time.frameCount + seriesInterval;
        if (--seriesLeft == 0)
            WriteJson(Path.Combine("xr-series", "series.json"), new { count = seriesIndex, interval_frames = seriesInterval, width = eyeW, height = eyeH, captures = seriesEntries });
    }

    private static void MaybeSnapshot()
    {
        MaybeSeries();
        var path = Path.Combine(Paths.BepInExRootPath, "xr-snapshot.txt");
        if (Time.frameCount % 15 != 0 || !File.Exists(path)) return;
        File.Delete(path);
        var dir = Path.Combine(Paths.BepInExRootPath, "xr-snapshot");
        Directory.CreateDirectory(dir);
        var anchor = FindAnchor();
        float? centreHeight = null;
        if (!Motion.Menu && anchor != null && Physics.Raycast(anchor.ViewportPointToRay(new Vector3(.5f,.5f,0)),
            out var point, anchor.farClipPlane))
            centreHeight = (anchor.transform.position.y - point.point.y) / XrStereoPlugin.WorldScale.Value;
        SavePng(eyeTargets[0], Path.Combine(dir, "left.png"));
        SavePng(eyeTargets[1], Path.Combine(dir, "right.png"));
        if (Motion.Overlay != null) SavePng(Motion.Overlay, Path.Combine(dir, "hud.png"));
        WriteJson(Path.Combine("xr-snapshot", "snapshot.json"), new { frame = Time.frameCount, time = DateTime.Now.ToString("HH:mm:ss.fff"), width = eyeW, height = eyeH, flip_method = frameFlip, anchorMetresAboveCentreHit = centreHeight, motion = Motion.Diagnostics });
    }

    private static void SavePng(RenderTexture source, string path)
    {
        RenderTexture.active = source;
        var texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        texture.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
        texture.Apply();
        RenderTexture.active = null;
        var png = ImageConversion.EncodeToPNG(texture);
        var bytes = new byte[png.Length];
        Marshal.Copy(IntPtr.Add(png.Pointer, 4 * IntPtr.Size), bytes, 0, bytes.Length);
        File.WriteAllBytes(path, bytes);
        UnityEngine.Object.Destroy(texture);
    }

    // Every setting is live: edit BepInEx/config/local.dow4vr.xr-stereo.cfg while the game runs.
    private static void ReloadConfigIfChanged()
    {
        if (Time.unscaledTime < nextConfigPoll) return;
        nextConfigPoll = Time.unscaledTime + 1f;
        var stamp = File.GetLastWriteTimeUtc(XrStereoPlugin.Settings.ConfigFilePath);
        if (!LiveConfig.Poll(ref configStamp, stamp, XrStereoPlugin.Settings.Reload)) return;
        XrStereoPlugin.L.LogInfo($"Settings reloaded: {SettingsSummary()}");
        Bench.SetContext($"display_period_ms={displayPeriod / 1e6:0.###} {SettingsSummary()}");
    }

    private static string SettingsSummary() =>
        $"HeadsetOnly={DesktopScene.HeadsetOnly} EyeTransfer={DesktopScene.Transfer(XrStereoPlugin.FlipMethod.Value)} EarlyBegin={XrStereoPlugin.EarlyBegin.Value} FlushAfterEye0={XrStereoPlugin.FlushAfterEye0.Value} RightFirst={XrStereoPlugin.RightFirst.Value} PairBatch={XrStereoPlugin.PairBatch.Value} EarlyLeftCopy={XrStereoPlugin.EarlyLeftCopy.Value} " +
        $"ShadowCascades={XrStereoPlugin.ShadowCascades.Value} CascadeProfiles={Toggles.CascadeProfiles} " +
        $"TerrainPE={XrStereoPlugin.TerrainPixelError.Value} TerrainMaxLod={XrStereoPlugin.TerrainMaxLod.Value} TerrainInst={XrStereoPlugin.TerrainInstanced.Value} TerrainShad={XrStereoPlugin.TerrainShadows.Value} Terrains={Toggles.TerrainsChanged} OutlineMode={XrStereoPlugin.OutlineMode.Value} OutVol={Toggles.OutlineVolumesChanged} OutPass={Toggles.OutlinePassesChanged} " +
        $"UiStride={XrStereoPlugin.UiThrottleStride.Value} UiBoost={XrStereoPlugin.UiThrottleBoostSeconds.Value} UiEye={XrStereoPlugin.UiEyeCanvas.Value} UiPatched={UiThrottle.Patched} UiSkip={UiThrottle.TotalCanvasSkipped}/{UiThrottle.TotalCaptureSkipped}/{UiThrottle.TotalEyeSkipped} " +
        $"Motion={Motion.Active} WorldScale={XrStereoPlugin.WorldScale.Value} RenderScale={XrStereoPlugin.RenderScale.Value} EyeScale={XrStereoPlugin.EyeScale.Value} FlipMethod={XrStereoPlugin.FlipMethod.Value} " +
        $"EyeCameraMode={XrStereoPlugin.EyeCameraMode.Value} Stereo={XrStereoPlugin.Stereo.Value} FlatView={XrStereoPlugin.FlatView.Value} " +
        $"VSync={XrStereoPlugin.VSync.Value} TargetFrameRate={XrStereoPlugin.TargetFrameRate.Value} QueuedFrames={XrStereoPlugin.QueuedFrames.Value} BattleWorkers={XrStereoPlugin.BattleWorkers.Value} SubmitMode={XrStereoPlugin.SubmitMode.Value} " +
        $"EyeFrameSettingsOff=[{XrStereoPlugin.EyeFrameSettingsOff.Value}] EyeAntialiasing={XrStereoPlugin.EyeAntialiasing.Value} StereoPath={XrStereoPlugin.StereoPath.Value} XrLayoutCulling={XrStereoPlugin.XrLayoutCulling.Value} XrLayoutEyeSwitch={XrStereoPlugin.XrLayoutEyeSwitch.Value} GpuTiming={XrStereoPlugin.GpuTiming.Value} GameMinLod={XrStereoPlugin.GameMinLod.Value} {PeripheralPoses.Settings} AnchorLock={XrStereoPlugin.AnchorLock.Value} HeadPath={XrStereoPlugin.HeadPath.Value} HeadAmplitude={XrStereoPlugin.HeadAmplitude.Value} HeadPeriod={XrStereoPlugin.HeadPeriod.Value} HeadPitch={XrStereoPlugin.HeadPitch.Value} RenderWhenIdle={XrStereoPlugin.RenderWhenIdle.Value} HookTimers=[{XrStereoPlugin.HookTimers.Value}] gfx_direct={XrStereoPlugin.GfxDirect} render_event={XrStereoPlugin.UseRenderEvent}";

    private static void Stats()
    {
        statFrames++;
        var elapsed = Time.realtimeSinceStartup - statStart;
        if (elapsed < 5f) return;
        var line = new { state = state.ToString(), running = sessionRunning, fps = statFrames / elapsed, submitted, empty, idle_rendered = idleRendered, head = XrStereoPlugin.HeadPath.Value, last_empty = emptyReason, time = DateTime.Now.ToString("HH:mm:ss") };
        XrStereoPlugin.L.LogInfo($"XR {line}" + (XrStereoPlugin.UseRenderEvent ? $" {pairing} eye_flushes={eyeFlushes}" : "")
            + (GpuTimer.Ready ? " gpu " + GpuTimer.Diag : ""));
        WriteJson("xr-status.json", line);
        statFrames = 0;
        statStart = Time.realtimeSinceStartup;
    }

    private static void WriteJson(string relative, object value) =>
        File.WriteAllText(Path.Combine(Paths.BepInExRootPath, relative), JsonSerializer.Serialize(value));
}
