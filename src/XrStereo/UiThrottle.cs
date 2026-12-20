namespace DawnOfWar4Vr.XrStereo;

// What to do with Canvas.SendWillRenderCanvases calls made inside our own eye renders
// (2026-12-20: Unity makes one per eye Camera.Render plus the player loop's, 3 per frame).
//   Off     no hook for this (default)
//   Time    hook and time every call (cpu:ui_canvas / cpu:ui_canvas:eye), skip nothing
//   Repeat  skip an eye call when a call already ran this frame (eye1 after eye0): no staleness
//   Skip    skip eye calls when the player loop's call ran within the stride window. Eye-camera
//           canvases (world space / screen space camera) then show the previous frame's UI rebuild;
//           overlay canvases are captured after the player loop's call, so they are unaffected.
internal enum UiEyeCanvasMode { Off, Time, Repeat, Skip }

// Pure scheduling policy for throttling UGUI/Canvas rebuilds and HUD overlay captures
// during stereo battle. Defaults off (stride <= 1, eye mode Off). Automatically runs at full rate
// outside battle, during forced Canvas updates, or (stride only) during the interactive boost window
// after HUD hover, clicks, drags, grips or selection changes.
internal sealed class UiThrottlePolicy
{
    public static UiEyeCanvasMode ParseEyeMode(string value) => (value ?? "").Trim().ToLowerInvariant() switch
    {
        "time" => UiEyeCanvasMode.Time,
        "repeat" => UiEyeCanvasMode.Repeat,
        "skip" => UiEyeCanvasMode.Skip,
        _ => UiEyeCanvasMode.Off
    };

    public static int NormalizeStride(int stride) =>
        stride <= 1 ? 1 : Math.Clamp(stride, 2, 6);

    public static float NormalizeBoost(float seconds) =>
        float.IsFinite(seconds) && seconds > 0f ? Math.Clamp(seconds, 0f, 5f) : 0f;

    private bool battle;
    private int stride = 1;
    private UiEyeCanvasMode eyeMode = UiEyeCanvasMode.Off;
    private float boostSeconds = 0.35f;
    private float boostUntil = float.NegativeInfinity;
    private int forceDepth;
    private int lastRanFrame = -1;
    private int lastSkippedFrame = -1;
    private int frameCanvasRan, frameCanvasSkipped, frameCaptureRan, frameCaptureSkipped, frameEyeSkipped;

    public int Stride => stride;
    public bool Active => battle && stride > 1;
    public UiEyeCanvasMode EyeMode => battle ? eyeMode : UiEyeCanvasMode.Off;
    // Whether the Canvas hook is wanted at all (stride throttle or any eye mode, in battle).
    public static bool Wanted(bool battleActive, int requestedStride, UiEyeCanvasMode mode) =>
        battleActive && (NormalizeStride(requestedStride) > 1 || mode != UiEyeCanvasMode.Off);
    public int MaxHudReuseAge => Active ? stride : 1;
    public long TotalCanvasRan { get; private set; }
    public long TotalCanvasSkipped { get; private set; }
    public long TotalCaptureRan { get; private set; }
    public long TotalCaptureSkipped { get; private set; }
    public long TotalEyeSkipped { get; private set; }

    public void Configure(bool battleActive, int requestedStride, float requestedBoostSeconds,
        UiEyeCanvasMode requestedEyeMode = UiEyeCanvasMode.Off)
    {
        battle = battleActive;
        stride = NormalizeStride(requestedStride);
        boostSeconds = NormalizeBoost(requestedBoostSeconds);
        eyeMode = requestedEyeMode;
        if (!Active)
        {
            lastSkippedFrame = -1;
        }
    }

    public void NotifyInteraction(float now)
    {
        if (boostSeconds <= 0f || !float.IsFinite(now)) return;
        float until = now + boostSeconds;
        if (until > boostUntil) boostUntil = until;
    }

    public void BeginForced() => forceDepth++;

    public void EndForced()
    {
        if (forceDepth > 0) forceDepth--;
    }

    public bool ShouldRunCanvas(int frameCount, float now, bool inEyeRender = false)
    {
        if (inEyeRender && forceDepth == 0 && SkipEyeCall(frameCount))
        {
            TotalEyeSkipped++;
            frameEyeSkipped++;
            return false;
        }
        if (!Active || forceDepth > 0 || (float.IsFinite(now) && now < boostUntil) ||
            lastRanFrame < 0 || frameCount <= lastRanFrame || frameCount - lastRanFrame >= stride)
        {
            if (frameCount > lastRanFrame) lastRanFrame = frameCount;
            TotalCanvasRan++;
            frameCanvasRan++;
            return true;
        }

        lastSkippedFrame = frameCount;
        TotalCanvasSkipped++;
        frameCanvasSkipped++;
        return false;
    }

    // Eye calls never mark a frame as skipped for the HUD capture: the capture follows the
    // player loop's call, which eye skipping leaves alone.
    private bool SkipEyeCall(int frameCount)
    {
        if (lastRanFrame < 0 || frameCount < lastRanFrame) return false;
        return EyeMode switch
        {
            UiEyeCanvasMode.Repeat => lastRanFrame == frameCount,
            UiEyeCanvasMode.Skip => frameCount - lastRanFrame <= (Active ? stride : 1),
            _ => false
        };
    }

    public bool ShouldRunHudCapture(int frameCount, bool canReuseExisting)
    {
        if (!Active || !canReuseExisting || lastSkippedFrame != frameCount || lastRanFrame == frameCount)
        {
            TotalCaptureRan++;
            frameCaptureRan++;
            return true;
        }

        TotalCaptureSkipped++;
        frameCaptureSkipped++;
        return false;
    }

    public (int CanvasRan, int CanvasSkipped, int CaptureRan, int CaptureSkipped, int EyeSkipped) TakeFrameStats()
    {
        var result = (frameCanvasRan, frameCanvasSkipped, frameCaptureRan, frameCaptureSkipped, frameEyeSkipped);
        frameCanvasRan = frameCanvasSkipped = frameCaptureRan = frameCaptureSkipped = frameEyeSkipped = 0;
        return result;
    }

    public void Reset()
    {
        battle = false;
        stride = 1;
        eyeMode = UiEyeCanvasMode.Off;
        boostUntil = float.NegativeInfinity;
        forceDepth = 0;
        lastRanFrame = -1;
        lastSkippedFrame = -1;
        frameCanvasRan = frameCanvasSkipped = frameCaptureRan = frameCaptureSkipped = frameEyeSkipped = 0;
    }
}
