using System.Numerics;

namespace DawnOfWar4Vr.XrStereo;

// Scripted head for unattended tests (2026-12-10). Replaces the located head pose with a scripted
// one and keeps the runtime's per-eye offsets (IPD, eye rotation) and FOVs, so both the eye renders
// and the layer poses sent to OpenXR follow the script. Pure math on OpenXR poses (right-handed,
// -Z forward, +Y up); no Unity types, so tests/ScriptedHeadTests can run it without the game.
//
// Paths (phase = 2*pi*t/period, s = sin(phase)):
//   Hold   the base pose, no motion (static-head control)
//   Sway   head moves sideways by amplitude metres * s
//   Lean   head moves forward by amplitude metres * s
//   Yaw    head turns left/right by amplitude degrees * s
//   Sweep  yaw amplitude * s and pitch amplitude/2 * sin(2*phase): a figure-of-eight over the view
// Pitch (degrees, + looks up) is added to every path. The base is the real head when the path was
// switched on: its position and its yaw only (level), so a headset lying on the desk still gives a
// level scripted head.
internal static class ScriptedHead
{
    public static readonly string[] Paths = { "Off", "Hold", "Sway", "Lean", "Yaw", "Sweep" };

    public static bool IsOn(string path) => !string.IsNullOrEmpty(path) && path != "Off";

    public static float DefaultAmplitude(string path) => path switch
    {
        "Sway" or "Lean" => 0.1f,
        "Yaw" => 30f,
        "Sweep" => 40f,
        _ => 0f
    };

    // Head pose of the path at time t (seconds since the base was taken), relative to the base pose.
    public static (Vector3 offset, Quaternion rotation) Offset(string path, float amplitude, float period, float pitchDeg, double t)
    {
        if (amplitude <= 0f) amplitude = DefaultAmplitude(path);
        var phase = 2.0 * Math.PI * t / Math.Max(0.1f, period);
        var s = (float)Math.Sin(phase);
        var offset = Vector3.Zero;
        float yaw = 0f, pitch = pitchDeg;
        switch (path)
        {
            case "Sway": offset = new Vector3(amplitude * s, 0, 0); break;
            case "Lean": offset = new Vector3(0, 0, -amplitude * s); break;
            case "Yaw": yaw = amplitude * s; break;
            case "Sweep":
                yaw = amplitude * s;
                pitch += 0.5f * amplitude * (float)Math.Sin(2 * phase);
                break;
        }
        // Positive yaw turns left (counter-clockwise seen from above, about +Y); positive pitch looks up (about +X).
        var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Deg(yaw)) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, Deg(pitch));
        return (offset, rot);
    }

    // Base pose from the real head: midpoint of the eyes, yaw of eye 0's forward only.
    public static (Vector3 pos, Quaternion rot) Base(XrPosef eye0, XrPosef eye1)
    {
        var pos = (P(eye0) + P(eye1)) * 0.5f;
        var fwd = Vector3.Transform(-Vector3.UnitZ, Q(eye0));
        fwd.Y = 0;
        var rot = Quaternion.Identity;
        if (fwd.LengthSquared() > 1e-6f)
        {
            fwd = Vector3.Normalize(fwd);
            rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(-fwd.X, -fwd.Z));
        }
        return (pos, rot);
    }

    // Replace both eye poses: same eye offsets and eye rotations relative to the real head (eye 0's
    // orientation, the eye midpoint), applied to the scripted head.
    public static void Apply(ref XrPosef eye0, ref XrPosef eye1, Vector3 basePos, Quaternion baseRot,
        string path, float amplitude, float period, float pitchDeg, double t)
    {
        var realPos = (P(eye0) + P(eye1)) * 0.5f;
        var realInv = Quaternion.Inverse(Q(eye0));
        var (offset, rot) = Offset(path, amplitude, period, pitchDeg, t);
        var headPos = basePos + Vector3.Transform(offset, baseRot);
        var headRot = Quaternion.Normalize(baseRot * rot);
        eye0 = Repose(eye0, realPos, realInv, headPos, headRot);
        eye1 = Repose(eye1, realPos, realInv, headPos, headRot);
    }

    private static XrPosef Repose(XrPosef eye, Vector3 realPos, Quaternion realInv, Vector3 headPos, Quaternion headRot)
    {
        var local = Vector3.Transform(P(eye) - realPos, realInv);
        var localRot = realInv * Q(eye);
        var p = headPos + Vector3.Transform(local, headRot);
        var q = Quaternion.Normalize(headRot * localRot);
        return new XrPosef { Px = p.X, Py = p.Y, Pz = p.Z, Qx = q.X, Qy = q.Y, Qz = q.Z, Qw = q.W };
    }

    public static Vector3 P(XrPosef p) => new(p.Px, p.Py, p.Pz);
    public static Quaternion Q(XrPosef p) => Quaternion.Normalize(new Quaternion(p.Qx, p.Qy, p.Qz, p.Qw));
    private static float Deg(float d) => d * MathF.PI / 180f;
}
