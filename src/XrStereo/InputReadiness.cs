namespace DawnOfWar4Vr.XrStereo;

// First unmet prerequisite. Never report a simulated press as an XR sync.
internal enum InputGate { Unknown, XrFocus, ProbeIdle, Tracking, WindowFocus, Hud, Pointer, Sync, Probe, Hands }

internal static class InputReadiness
{
    public static InputGate View(bool xrFocus, bool scripted, bool probing, ulong flags) =>
        !xrFocus ? InputGate.XrFocus :
        scripted && !probing ? InputGate.ProbeIdle :
        !scripted && (flags & 15) != 15 ? InputGate.Tracking : InputGate.Unknown;

    public static InputGate Check(bool focused, bool desktop, bool hud, bool pointer,
        bool simulate, bool synced) =>
        !focused ? InputGate.XrFocus :
        !desktop ? InputGate.WindowFocus :
        !hud ? InputGate.Hud :
        !pointer ? InputGate.Pointer :
        simulate ? InputGate.Probe :
        synced ? InputGate.Hands : InputGate.Sync;

    // In menus, only enable panel grips when already moving the page or aiming at a grip rail.
    // Resting fingers on Index grip sensors while aiming at menu buttons must never block clicks.
    public static bool MenuPageGrips(bool menu, bool handles, int held, int leftPicked, int rightPicked) =>
        menu && handles && (held >= 0 || leftPicked >= 0 || rightPicked >= 0);
}

// Lightweight rate-limited watchdog for menu trigger presses that never become routed clicks.
internal sealed class MenuInputWatchdog
{
    public const int BlockedFrameThreshold = 15;
    public const float CooldownSeconds = 5f;
    private int blockedFrames;
    private float lastReport = float.NegativeInfinity;

    public bool ShouldReport(bool menu, bool triggerHeld, Button routedButton, bool panelGrip, float now)
    {
        if (!menu || !triggerHeld || routedButton != Button.Up || panelGrip)
        {
            blockedFrames = 0;
            return false;
        }
        blockedFrames++;
        if (blockedFrames >= BlockedFrameThreshold && (!float.IsFinite(now) || now - lastReport >= CooldownSeconds))
        {
            blockedFrames = 0;
            lastReport = now;
            return true;
        }
        return false;
    }

    public void Reset()
    {
        blockedFrames = 0;
        lastReport = float.NegativeInfinity;
    }
}

// Detects a stuck native mouse button bit in menus (e.g. left down across a load transition)
// without interfering with a short physical mouse click or battle drag.
internal sealed class StuckMouseGuard
{
    public const int ClearFrameThreshold = 15;
    private int blockedFrames;

    public bool ShouldClear(bool menu, Button held, int nativeButtons)
    {
        if (!menu || held != Button.Up || (nativeButtons & 3) == 0)
        {
            blockedFrames = 0;
            return false;
        }
        if (++blockedFrames >= ClearFrameThreshold)
        {
            blockedFrames = 0;
            return true;
        }
        return false;
    }

    public void Reset() => blockedFrames = 0;
}
