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
}
