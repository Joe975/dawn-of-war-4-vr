using HarmonyLib;
using UnityEngine;

namespace DawnOfWar4Vr.XrStereo;

// Lazy Harmony hooks for UnityEngine.Canvas.SendWillRenderCanvases / ForceUpdateCanvases.
// Never installs hooks while UiThrottleStride <= 1 and UiEyeCanvas is Off (the defaults).
// Once patched, every call that runs is timed into Bench as cpu:ui_canvas (player loop and
// ForceUpdateCanvases) or cpu:ui_canvas:eye (inside our eye Camera.Render).
internal static class UiThrottle
{
    private static readonly UiThrottlePolicy Policy = new();
    private static bool attempted, patched;
    private static int lastLoggedStride = 1;
    private static int lastSelectionStamp = -1, lastOrdersSent = -1;

    public static bool Patched => patched;
    public static int MaxHudReuseAge => patched ? Policy.MaxHudReuseAge : 1;
    public static long TotalCanvasSkipped => Policy.TotalCanvasSkipped;
    public static long TotalCaptureSkipped => Policy.TotalCaptureSkipped;
    public static long TotalEyeSkipped => Policy.TotalEyeSkipped;
    private static UiEyeCanvasMode lastLoggedEye = UiEyeCanvasMode.Off;
    private static long canvasStart;

    public static void Tick(bool battle, int requestedStride, float requestedBoostSeconds, string requestedEyeMode = "")
    {
        var stats = Policy.TakeFrameStats();
        if (Bench.Recording && (patched || stats.CanvasRan > 0 || stats.CaptureRan > 0))
        {
            Bench.AddExtra("diag:ui_canvas_ran", stats.CanvasRan);
            Bench.AddExtra("diag:ui_canvas_skip", stats.CanvasSkipped);
            Bench.AddExtra("diag:ui_canvas_eye_skip", stats.EyeSkipped);
            Bench.AddExtra("diag:ui_hud_ran", stats.CaptureRan);
            Bench.AddExtra("diag:ui_hud_skip", stats.CaptureSkipped);
        }

        var eyeMode = UiThrottlePolicy.ParseEyeMode(requestedEyeMode);
        if (!attempted && UiThrottlePolicy.Wanted(battle, requestedStride, eyeMode))
            EnsurePatched();

        bool effectiveBattle = battle && patched;
        Policy.Configure(effectiveBattle, requestedStride, requestedBoostSeconds, eyeMode);

        int effectiveStride = effectiveBattle ? Policy.Stride : 1;
        if (effectiveStride != lastLoggedStride || Policy.EyeMode != lastLoggedEye)
        {
            XrStereoPlugin.L.LogInfo(
                $"UiThrottle stride={effectiveStride} eye={Policy.EyeMode} boost={UiThrottlePolicy.NormalizeBoost(requestedBoostSeconds):0.##}s patched={patched} " +
                $"totals(canvas_ran={Policy.TotalCanvasRan},canvas_skip={Policy.TotalCanvasSkipped},eye_skip={Policy.TotalEyeSkipped}," +
                $"hud_ran={Policy.TotalCaptureRan},hud_skip={Policy.TotalCaptureSkipped})" +
                (effectiveBattle ? $" canvases: {DescribeCanvases()}" : ""));
            lastLoggedStride = effectiveStride;
            lastLoggedEye = Policy.EyeMode;
        }
    }

    public static void NotifyInteraction(float now) => Policy.NotifyInteraction(now);

    public static void ObserveMotion(bool interactive, int selectionStamp, int ordersSent, float now)
    {
        bool changed = (lastSelectionStamp >= 0 && selectionStamp != lastSelectionStamp) ||
                       (lastOrdersSent >= 0 && ordersSent != lastOrdersSent);
        lastSelectionStamp = selectionStamp;
        lastOrdersSent = ordersSent;
        if (interactive || changed) Policy.NotifyInteraction(now);
    }

    public static bool ShouldRunHudCapture(int frameCount, bool canReuseExisting) =>
        !patched || Policy.ShouldRunHudCapture(frameCount, canReuseExisting);

    public static void Reset()
    {
        Policy.Reset();
        lastLoggedStride = 1;
        lastLoggedEye = UiEyeCanvasMode.Off;
        canvasStart = 0;
        lastSelectionStamp = -1;
        lastOrdersSent = -1;
    }

    private static void EnsurePatched()
    {
        attempted = true;
        try
        {
            var send = AccessTools.Method(typeof(Canvas), "SendWillRenderCanvases");
            if (send == null)
            {
                XrStereoPlugin.L.LogWarning("UiThrottle unavailable: Canvas.SendWillRenderCanvases not found.");
                return;
            }
            var harmony = new Harmony("local.dow4vr.uithrottle");
            harmony.Patch(send, prefix: new HarmonyMethod(typeof(UiThrottle), nameof(BeforeSendWillRenderCanvases)),
                postfix: new HarmonyMethod(typeof(UiThrottle), nameof(AfterSendWillRenderCanvases)));
            var force = AccessTools.Method(typeof(Canvas), "ForceUpdateCanvases");
            if (force != null)
            {
                harmony.Patch(force,
                    prefix: new HarmonyMethod(typeof(UiThrottle), nameof(BeforeForceUpdateCanvases)),
                    finalizer: new HarmonyMethod(typeof(UiThrottle), nameof(AfterForceUpdateCanvases)));
            }
            patched = true;
            XrStereoPlugin.L.LogInfo($"UiThrottle hooked Canvas.SendWillRenderCanvases (forceGuard={force != null}).");
        }
        catch (Exception ex)
        {
            patched = false;
            XrStereoPlugin.L.LogWarning($"UiThrottle hook failed: {ex.Message}");
        }
    }

    // Canvas render modes decide what UiEyeCanvas=Skip can make stale: only canvases an eye camera
    // renders (WorldSpace, or ScreenSpaceCamera) show the previous rebuild in the eyes. Counted on each
    // battle mode change: at hook time the match is still loading and reports none (2026-12-20).
    private static string DescribeCanvases()
    {
        try
        {
            int overlay = 0, camera = 0, world = 0;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Canvas>()))
            {
                var cv = o.TryCast<Canvas>();
                if (cv == null || !cv.isActiveAndEnabled || !cv.isRootCanvas) continue;
                switch (cv.renderMode)
                {
                    case RenderMode.ScreenSpaceOverlay: overlay++; break;
                    case RenderMode.ScreenSpaceCamera: camera++; break;
                    default: world++; break;
                }
            }
            return $"enabled root overlay={overlay} camera={camera} world={world}";
        }
        catch (Exception ex) { return "unknown (" + ex.Message + ")"; }
    }

    private static bool BeforeSendWillRenderCanvases()
    {
        bool run = Policy.ShouldRunCanvas(Time.frameCount, Time.unscaledTime, XrRuntime.InEyeRender);
        canvasStart = run && Bench.Recording ? Bench.NowTicks : 0;
        return run;
    }

    // Harmony runs postfixes after a skipping prefix too; canvasStart is 0 then.
    private static void AfterSendWillRenderCanvases()
    {
        if (canvasStart == 0) return;
        if (Bench.Recording)
            Bench.AddExtra(XrRuntime.InEyeRender ? "cpu:ui_canvas:eye" : "cpu:ui_canvas",
                Bench.TicksToMsF(Bench.NowTicks - canvasStart));
        canvasStart = 0;
    }

    private static void BeforeForceUpdateCanvases() => Policy.BeginForced();

    private static void AfterForceUpdateCanvases() => Policy.EndForced();
}
