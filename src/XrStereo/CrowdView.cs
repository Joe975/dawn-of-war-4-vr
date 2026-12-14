using System.Numerics;

namespace DawnOfWar4Vr.XrStereo;

// The native culler runs once for both eyes. At a silhouette a sphere
// just touching either eye still counts. Omit near/far planes on purpose.
internal readonly record struct CrowdEye(Vector3 Centre, Quaternion Inverse, float Left,
    float Right, float Bottom, float Top)
{
    public bool Valid => Left < 0 && Right > 0 && Bottom < 0 && Top > 0 &&
        float.IsFinite(Centre.LengthSquared() + Left + Right + Bottom + Top) &&
        MathF.Abs(Inverse.LengthSquared() - 1) < 0.001f;

    static bool Beyond(float d, float slope, float r) =>
        d > 0 && d*d > r*r*(1 + slope*slope);

    public bool Outside(Vector3 point, float radius)
    {
        var p = Vector3.Transform(point - Centre, Inverse);
        return Beyond(Left*p.Z - p.X, Left, radius) ||
            Beyond(p.X - Right*p.Z, Right, radius) ||
            Beyond(Bottom*p.Z - p.Y, Bottom, radius) ||
            Beyond(p.Y - Top*p.Z, Top, radius);
    }
}

internal enum CrowdChoice { Original, KeepHidden, LowerDetail }

internal readonly record struct CrowdView(CrowdEye Left, CrowdEye Right)
{
    public CrowdChoice Choose(Vector3 point, float radius, bool nativeHidden,
        bool limitRaise, float margin, float distance)
    {
        if (!(radius > 0) || !float.IsFinite(radius + point.LengthSquared()) ||
            !Left.Valid || !Right.Valid) return CrowdChoice.Original;
        if (nativeHidden)
        {
            if (limitRaise && margin >= 0 && Left.Outside(point, radius + margin) &&
                Right.Outside(point, radius + margin)) return CrowdChoice.KeepHidden;
        }
        else if (distance > 0 && Vector3.DistanceSquared(point, Left.Centre) > (distance+radius)*(distance+radius) &&
                 Vector3.DistanceSquared(point, Right.Centre) > (distance+radius)*(distance+radius))
            return CrowdChoice.LowerDetail;
        return CrowdChoice.Original;
    }
}
