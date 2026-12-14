using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace DawnOfWar4Vr.XrStereo;

// Harmony hooks added on demand from live settings (2026-12-10). No class injection and no IL2CPP
// delegates: class injection crashes this build (crash ledger, 2026-12-09).
//
// HookTimers (comma list) times main-thread work inside HDRP and the game for Bench "cpu:" columns:
//   Render         HDRenderPipeline.Render per call outside our eye renders, labelled by camera
//                  ("rp:<first camera>[+n]"); also brackets the call with GPU timestamps when GpuTiming is on
//   PrepareAndCull HDRenderPipeline.PrepareAndCullCamera: CRASHES coreclr c0000005 +0x1d1fdd when hooked (2026-12-10)
//   TryCull        HDRenderPipeline.TryCull (the culling call itself). CORRUPTS RENDERING: dark stair-stepped terrain
//                  patches for every camera once patched (2026-12-10); timings taken with it are on a damaged scene
//   Execute        HDRenderPipeline.ExecuteRenderRequest (render graph record + execute, per pass)
//   Shadows        HDRenderPipeline.RenderShadows (shadow render graph recording)
//   Lights         HDRenderPipeline.PrepareLightsForGPU (light list, shadow requests and culling splits)
//   GameUpdate     the game's ApplicationUpdateBehaviour.Update (its update loop)
//   GameFixed      ApplicationUpdateBehaviour.FixedUpdate
// Once patched a hook stays; removing it from the list only stops recording.
//
// StereoPath=XrLayout uses two more hooks (see XrRuntime.RenderEyesLayout):
//   XRLayout.AddCamera prefix: for our layout camera, add one XRPass per eye (multipassId 0/1) instead
//   of SRP's single empty pass, and skip the original.
//   HDRenderPipeline.TryCalculateFrameParameters prefix: before HDRP prepares each pass, move the camera to
//   that eye's pose, projection and target, so each pass gets its own HDCamera (history) and view.
//   Passes that share a cullingPassId reuse the first pass's culling results (HDRP 17.3, PrepareAndCullCamera).
internal static class Hooks
{
    private static readonly Harmony H = new("local.dow4vr.xr-stereo.hooks");
    private static readonly HashSet<string> Patched = new();
    private static readonly HashSet<string> Active = new();
    private static string appliedList;

    public static bool TimerOn(string name) => Active.Contains(name);

    public static void ApplyTimers(string list)
    {
        if (list == appliedList) return;
        appliedList = list;
        Active.Clear();
        foreach (var raw in (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Patched.Contains(raw))
            {
                if (!PatchTimer(raw)) continue;
                Patched.Add(raw);
            }
            Active.Add(raw);
        }
        XrStereoPlugin.L.LogInfo($"Hook timers active: [{string.Join(",", Active)}]");
    }

    private static MethodInfo Hdrp(string name) => AccessTools.Method(typeof(HDRenderPipeline), name);

    private static bool PatchTimer(string name)
    {
        try
        {
            MethodBase target = name switch
            {
                "Render" => AccessTools.Method(typeof(HDRenderPipeline), "Render",
                    new[] { typeof(ScriptableRenderContext), typeof(Il2CppSystem.Collections.Generic.List<Camera>) }),
                "PrepareAndCull" => Hdrp("PrepareAndCullCamera"),
                "TryCull" => Hdrp("TryCull"),
                "Execute" => Hdrp("ExecuteRenderRequest"),
                "Shadows" => Hdrp("RenderShadows"),
                "Lights" => Hdrp("PrepareLightsForGPU"),
                "GameUpdate" => AccessTools.Method(UpdaterType(), "Update"),
                "GameFixed" => AccessTools.Method(UpdaterType(), "FixedUpdate"),
                _ => null
            };
            if (target is null) { XrStereoPlugin.L.LogWarning($"Hook timer '{name}': unknown or method not found."); return false; }
            var pre = new HarmonyMethod(typeof(Hooks), name == "Render" ? nameof(RenderPre) : "Pre_" + name);
            var post = new HarmonyMethod(typeof(Hooks), name == "Render" ? nameof(RenderPost) : "Post_" + name);
            H.Patch(target, prefix: pre, postfix: post);
            XrStereoPlugin.L.LogInfo($"Hook timer '{name}' patched: {target.DeclaringType?.Name}.{target.Name}");
            return true;
        }
        catch (Exception ex)
        {
            XrStereoPlugin.L.LogWarning($"Hook timer '{name}' failed: {ex}");
            return false;
        }
    }

    private static Type UpdaterType() =>
        Type.GetType("KingArt.GameCore.Internal.ApplicationUpdater.ApplicationUpdateBehaviour, KingArt.GameCore.Internal", throwOnError: false);

    // ---- simple timers: one start stamp per hook (none of these re-enter) ----
    private static long tPrep, tCull, tExec, tShadows, tLights, tUpdate, tFixed;
    private static void Add(string name, long start) { if (start != 0 && Active.Contains(name)) Bench.AddExtra("cpu:" + name + (XrRuntime.InEyeRender ? ":eye" : ""), Bench.TicksToMsF(Bench.NowTicks - start)); }
    private static void Pre_PrepareAndCull() => tPrep = Bench.NowTicks;
    private static void Post_PrepareAndCull() { Add("PrepareAndCull", tPrep); tPrep = 0; }
    private static void Pre_TryCull() => tCull = Bench.NowTicks;
    private static void Post_TryCull() { Add("TryCull", tCull); tCull = 0; }
    private static void Pre_Execute() => tExec = Bench.NowTicks;
    private static void Post_Execute() { Add("Execute", tExec); tExec = 0; }
    private static void Pre_Shadows() => tShadows = Bench.NowTicks;
    private static void Post_Shadows() { Add("Shadows", tShadows); tShadows = 0; }
    private static void Pre_Lights() => tLights = Bench.NowTicks;
    private static void Post_Lights() { Add("Lights", tLights); tLights = 0; }
    private static void Pre_GameUpdate() => tUpdate = Bench.NowTicks;
    private static void Post_GameUpdate() { Add("GameUpdate", tUpdate); tUpdate = 0; }
    private static void Pre_GameFixed() => tFixed = Bench.NowTicks;
    private static void Post_GameFixed() { Add("GameFixed", tFixed); tFixed = 0; }

    // ---- HDRenderPipeline.Render: per camera batch, outside our eye renders ----
    private static int renderDepth;
    private static long tRender;
    private static string renderLabel;
    private static int renderGpuId = -1;

    private static void RenderPre(Il2CppSystem.Collections.Generic.List<Camera> __1)
    {
        if (renderDepth++ > 0 || XrRuntime.InEyeRender || !Active.Contains("Render")) { renderLabel = null; return; }
        var n = __1?.Count ?? 0;
        renderLabel = "rp:" + (n > 0 && __1[0] != null ? __1[0].name : "none") + (n > 1 ? $"+{n - 1}" : "");
        tRender = Bench.NowTicks;
        if (XrStereoPlugin.GpuTiming.Value && GpuTimer.Ready)
        {
            renderGpuId = GpuTimer.Id(renderLabel);
            GpuTimer.Begin(renderGpuId);
        }
        else renderGpuId = -1;
    }

    private static void RenderPost()
    {
        if (--renderDepth > 0 || renderLabel == null) return;
        Bench.AddExtra("cpu:" + renderLabel, Bench.TicksToMsF(Bench.NowTicks - tRender));
        if (renderGpuId >= 0) GpuTimer.End(renderGpuId);
        renderLabel = null;
    }

    // ---- StereoPath=XrLayout ----
    public static bool LayoutPatched { get; private set; }
    private static bool layoutFailed;
    internal static Camera LayoutCamera;
    internal static readonly Vector3[] EyePos = new Vector3[2];
    internal static readonly Quaternion[] EyeRot = new Quaternion[2];
    internal static readonly Matrix4x4[] EyeProj = new Matrix4x4[2];
    internal static readonly RenderTexture[] EyeTarget = new RenderTexture[2];
    internal static bool SharedCull;
    internal static Matrix4x4 SharedCullMatrix;
    internal static int AddCameraCalls, PassesPrepared;

    public static bool EnsureLayoutHooks()
    {
        if (LayoutPatched) return true;
        if (layoutFailed) return false;
        try
        {
            // History (2026-12-10): XRLayout.AddCamera's prefix never fired (inlined into HDRenderPipeline.Render);
            // hooking XRLayout.AddPass or HDRenderPipeline.PrepareAndCullCamera crashed coreclr. The first working
            // route used a TryCull prefix/postfix, but (1) any Harmony hook on TryCull corrupts the game's
            // rendering for every camera: large stair-stepped dark patches on the terrain, also in the flat
            // view (dark fraction 0.026 -> 0.28-0.32 within 5 s of patching it live, 2026-12-10 launch 3), and
            // (2) HDRP picks each request's render target from camera.targetTexture AFTER TryCull (HDRP 17.3
            // PrepareAndCullCamera), so switching to eye 1 in the TryCull postfix gave pass 0 eye 1's target:
            // both passes drew into the right eye and the left target was never written.
            // Now (XrLayoutEyeSwitch=FrameParams) only HDRenderPipeline.TryCalculateFrameParameters is hooked.
            // Its prefix runs first in PrepareAndCullCamera for each pass: for pass 0 it appends pass 1 to the
            // layout's list (shared cullingPassId, so HDRP reuses pass 0's cull and never calls TryCull for
            // pass 1); for pass 1 it moves the camera to eye 1, after pass 0's request took eye 0's target.
            var tcfp = Hdrp("TryCalculateFrameParameters");
            if (tcfp is null) throw new MissingMethodException("HDRenderPipeline.TryCalculateFrameParameters");
            H.Patch(tcfp, prefix: new HarmonyMethod(typeof(Hooks), nameof(PreparePassPre)));
            LayoutPatched = true;
            XrStereoPlugin.L.LogInfo("XR layout hooks patched (HDRenderPipeline.TryCalculateFrameParameters prefix).");
        }
        catch (Exception ex)
        {
            layoutFailed = true;
            XrStereoPlugin.L.LogWarning($"XR layout hooks failed: {ex}");
        }
        return LayoutPatched;
    }

    // XrLayoutEyeSwitch=TryCull: the old, broken route, patched only on request (it corrupts the game's rendering).
    private static bool legacyPatched;
    public static void EnsureLegacyCullHooks()
    {
        if (legacyPatched) return;
        legacyPatched = true;
        var cull = Hdrp("TryCull");
        if (cull is null) return;
        H.Patch(cull, prefix: new HarmonyMethod(typeof(Hooks), nameof(LayoutCullPre)), postfix: new HarmonyMethod(typeof(Hooks), nameof(LayoutCullPost)));
        XrStereoPlugin.L.LogWarning("XrLayoutEyeSwitch=TryCull: patched the legacy TryCull hooks (known to corrupt terrain rendering).");
    }

    private static bool AddCameraPre(XRLayout __instance, Camera __0)
    {
        try { return AddCamera(__instance, __0); }
        catch (Exception ex)
        {
            if (HookError == null) XrStereoPlugin.L.LogError($"XrLayout AddCamera hook failed: {ex}");
            HookError = ex.Message;
            return true;
        }
    }

    private static bool AddCamera(XRLayout __instance, Camera __0)
    {
        if (HookError != null || LayoutCamera == null || __0 == null || __0.Pointer != LayoutCamera.Pointer) return true;
        AddCameraCalls++;
        inAddPass = true;
        try { for (var eye = 0; eye < 2; eye++) __instance.AddPass(__0, CreatePass(eye)); }
        finally { inAddPass = false; }
        return false;
    }

    internal static int AddPassCalls, Appended;
    private static readonly List<object> KeepAlive = new();
    private static bool inAddPass;

    // XRLayout.AddPass(camera, emptyPass) for our camera: add our two passes instead.
    private static bool AddPassPre(XRLayout __instance, Camera __0, XRPass __1)
    {
        if (inAddPass || LayoutCamera == null || __0 == null || __0.Pointer != LayoutCamera.Pointer) return true;
        AddPassCalls++;
        inAddPass = true;
        try { for (var eye = 0; eye < 2; eye++) __instance.AddPass(__0, CreatePass(eye)); }
        finally { inAddPass = false; }
        return false;
    }

    private static XRPass CreatePass(int eye)
    {
        var rt = EyeTarget[eye];
        var info = new XRPassCreateInfo();
        info.multipassId = eye == 1 && XrStereoPlugin.XrLayoutProbeId.Value == 0 ? 0 : eye; // 0: crash bisect
        info.cullingPassId = SharedCull ? 0 : eye;
        info.isLastCameraPass = eye == 1;
        info.renderTarget = new RenderTargetIdentifier(rt);
        info.renderTargetDesc = rt.descriptor;
        info.renderTargetScaledWidth = rt.width;
        info.renderTargetScaledHeight = rt.height;
        info.occlusionMeshScale = 1f;
        return XRPass.CreateDefault(info);
    }

    // Neither layout hook fired: HDRP is iterating the layout's pass list and has reached our camera's
    // only (empty) pass. Append a second pass (multipassId 1) to that list, restoring the list's
    // version so HDRP's foreach doesn't throw; the enumerator then visits it. EndLayout releases it.
    private static void AppendSecondPass(Camera camera)
    {
        var layout = XRSystem.s_Layout?.top;
        var list = layout?.m_ActivePasses;
        if (list == null) { Trace("append: no list"); return; }
        Trace($"append: list count {list.Count}");
        var pass = CreatePass(1);
        Trace($"append: pass created 0x{(long)pass.Pointer:X}");
        // Write (camera, pass) into the next slot of the list's backing array and bump _size. Copying the
        // tuple through the interop (list.Add of list[i] with Item2 swapped) left a garbage camera and a null
        // pass in the slot, and HDRP crashed on it (2026-12-10 10:24, trace raw entries).
        unsafe
        {
            var items = *(IntPtr*)((byte*)list.Pointer + 0x10);       // List<T>._items
            var capacity = *(long*)((byte*)items + 0x18);              // Il2CppArray max_length
            var count = list.Count;
            if (capacity <= count)
            {
                Trace($"append: no spare capacity ({capacity}); skipped");
                return;
            }
            var slot = (IntPtr*)((byte*)items + 0x20) + 2 * count;    // array data, 2 refs per tuple
            Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_wbarrier_set_field(items, (IntPtr)slot, camera.Pointer);
            Il2CppInterop.Runtime.IL2CPP.il2cpp_gc_wbarrier_set_field(items, (IntPtr)(slot + 1), pass.Pointer);
            *(int*)((byte*)list.Pointer + 0x18) = count + 1;           // _size; _version untouched, so HDRP's foreach continues
        }
        KeepAlive.Add(pass);
        if (KeepAlive.Count > 400) KeepAlive.RemoveRange(0, 200);
        Appended++;
        Trace($"append: added, count {list.Count}");
        unsafe
        {
            // Read the list's backing array directly: IL2CPP array data starts at +0x20; each
            // (Camera, XRPass) tuple is two object pointers.
            var items = *(IntPtr*)((byte*)list.Pointer + 0x10);
            var e0 = (IntPtr*)((byte*)items + 0x20);
            Trace($"raw entries: [0]=(0x{(long)e0[0]:X}, 0x{(long)e0[1]:X}) [1]=(0x{(long)e0[2]:X}, 0x{(long)e0[3]:X}); camera 0x{(long)camera.Pointer:X} pass 0x{(long)pass.Pointer:X}; size {*(int*)((byte*)list.Pointer + 0x18)} version {*(int*)((byte*)list.Pointer + 0x1C)}");
        }
    }

    // A managed exception escaping a Harmony detour kills coreclr (c0000005 +0x1d1fdd), so every hook
    // body catches, logs once and switches the layout path off.
    internal static string HookError;

    // Crash bisect (2026-12-10): synchronous step markers, so the last line survives a coreclr crash.
    private static int traceFrames = 20;
    internal static void Trace(string step)
    {
        if (traceFrames <= 0) return;
        File.AppendAllText(Path.Combine(BepInEx.Paths.BepInExRootPath, "xr-layout-trace.txt"), $"{Time.frameCount} {step}" + Environment.NewLine);
        if (step == "render returned") traceFrames--;
    }

    // TryCull(camera, hdCamera, context, sky, cullingParams, asset, xrPass, ref results): __0 camera, __6 pass.
    private static void LayoutCullPre(Camera __0, XRPass __6)
    {
        if (LayoutCamera != null) Trace($"cull pre entered: pass ptr 0x{(__6 == null ? 0 : (long)__6.Pointer):X}");
        try
        {
            if (HookError != null || LayoutCamera == null || __0 == null || __0.Pointer != LayoutCamera.Pointer || __6 == null) return;
            Trace($"cull pre, pass {__6.multipassId}");
            if (__6.multipassId == 0 && Appended == 0 && XrStereoPlugin.XrLayoutAppend.Value) AppendSecondPass(__0);
            PassesPrepared++;
        }
        catch (Exception ex)
        {
            if (HookError == null) XrStereoPlugin.L.LogError($"XrLayout cull hook failed: {ex}");
            HookError = ex.Message;
        }
    }

    private static void LayoutCullPost(Camera __0, XRPass __6)
    {
        try
        {
            if (HookError != null || LayoutCamera == null || __0 == null || __0.Pointer != LayoutCamera.Pointer || __6 == null || __6.multipassId != 0) return;
            if (XrStereoPlugin.XrLayoutEyeSwitch.Value != "TryCull") return; // FrameParams: PreparePass switches eyes
            // Legacy (broken, kept for the A/B): pass 0 is culled (with the combined matrix); pose the camera for pass 1 before HDRP prepares it.
            __0.transform.SetPositionAndRotation(EyePos[1], EyeRot[1]);
            __0.projectionMatrix = EyeProj[1];
            __0.targetTexture = EyeTarget[1];
            __0.ResetCullingMatrix();
            if (Appended > 0) PassesPrepared++;
            Trace("cull post: posed eye 1");
        }
        catch (Exception ex)
        {
            if (HookError == null) XrStereoPlugin.L.LogError($"XrLayout cull hook failed: {ex}");
            HookError = ex.Message;
        }
    }

    private static void PreparePassPre(Camera __0, XRPass __1)
    {
        try { PreparePass(__0, __1); }
        catch (Exception ex)
        {
            if (HookError == null) XrStereoPlugin.L.LogError($"XrLayout pass hook failed: {ex}");
            HookError = ex.Message;
            LayoutCamera = null;
        }
    }

    private static void PreparePass(Camera __0, XRPass __1)
    {
        if (HookError != null || LayoutCamera == null || __0 == null || __0.Pointer != LayoutCamera.Pointer || __1 == null) return;
        if (XrStereoPlugin.XrLayoutEyeSwitch.Value == "TryCull") return;
        var eye = __1.multipassId;
        Trace($"tcfp pass {eye}");
        if (eye == 0)
        {
            // RenderEyesLayout already posed eye 0 with the combined cull matrix; add pass 1 behind this one.
            if (Appended == 0 && XrStereoPlugin.XrLayoutAppend.Value) AppendSecondPass(__0);
            PassesPrepared++;
            return;
        }
        if (eye != 1) return;
        __0.transform.SetPositionAndRotation(EyePos[1], EyeRot[1]);
        __0.projectionMatrix = EyeProj[1];
        __0.targetTexture = EyeTarget[1];
        __0.ResetCullingMatrix();
        PassesPrepared++;
        Pass1Prepared++;
    }

    internal static int Pass1Prepared;
}
