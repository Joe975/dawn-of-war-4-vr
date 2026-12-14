using System.Numerics;

namespace DawnOfWar4Vr.XrStereo;

// Width is the full diameter. Protect anything touching either central cone.
internal readonly record struct AnimationCone(float Width, float Ramp, int Stride, float Padding)
{
    public bool Valid => Width > 0 && Width <= 180 && Ramp > 0 && Width/2 + Ramp <= 180 &&
        Padding >= 0 && float.IsFinite(Padding) && Stride > 1;

    float Angle(CrowdEye eye, Vector3 point)
    {
        var p = Vector3.Transform(point-eye.Centre,eye.Inverse);
        var d = p.Length();
        if (!(d > Padding) || !float.IsFinite(d)) return 0;
        return (MathF.Acos(Math.Clamp(p.Z/d,-1,1)) - MathF.Asin(Padding/d)) * (180/MathF.PI);
    }

    public float Rate(CrowdView pair, Vector3 point)
    {
        if (!Valid || !pair.Left.Valid || !pair.Right.Valid) return 1;
        float angle = Math.Min(Angle(pair.Left,point), Angle(pair.Right,point));
        float t = Math.Clamp((angle - Width/2)/Ramp,0,1);
        float smooth = t*t*(3-2*t);
        return (1-smooth) + smooth/Stride;
    }
}

// Keep the graph's game clock in step even when a pose is held across frames.
internal struct PoseClock
{
    float phase, pending;
    public PoseClock(float initial) { phase=initial; pending=0; }

    public float Advance(float dt, float rate)
    {
        pending += dt;
        phase += rate;
        if (phase < 1) return 0;
        phase -= 1;
        return Take();
    }

    public float Take()
    {
        float dt=pending;
        pending=0;
        return dt;
    }
}

// Unity can stop a running graph when changing its time source. Preserve
// only playback that was active at the moment of the switch.
internal interface IPoseGraph
{
    bool Playing { get; }
    void SetManual(bool manual);
    void Play();
}

internal static class PoseSwitch
{
    public static void Change<T>(T graph, bool manual) where T : IPoseGraph
    {
        bool active = graph.Playing;
        graph.SetManual(manual);
        if (active && !graph.Playing) graph.Play();
        if (graph.Playing != active) throw new InvalidOperationException("Pose playback changed with clock");
    }
}

// Reconcile snapshots of the factory list. A pooled model can disappear
// between sweeps. Release its clock before dropping the last reference.
internal sealed class PoseRoster<T>
{
    readonly Dictionary<IntPtr,T> live=new();
    readonly HashSet<IntPtr> seen=new();
    readonly List<IntPtr> gone=new();
    public int Count => live.Count;
    public Dictionary<IntPtr,T>.ValueCollection Values => live.Values;
    public void Clear() { live.Clear(); seen.Clear(); gone.Clear(); }
    public void Begin() => seen.Clear();
    public bool Track<M>(IntPtr key,M model,Func<M,T> create)
    {
        if (key==IntPtr.Zero || !seen.Add(key)) return false;
        if (!live.ContainsKey(key)) live.Add(key,create(model));
        return true;
    }
    public void End(Action<T> release)
    {
        gone.Clear();
        foreach (var (key,item) in live)
            if (!seen.Contains(key)) { release(item); gone.Add(key); }
        foreach (var key in gone) live.Remove(key);
    }
}
