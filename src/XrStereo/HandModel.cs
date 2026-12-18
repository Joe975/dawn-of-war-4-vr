using System.Globalization;
using System.Numerics;

namespace DawnOfWar4Vr.XrStereo;

// How a game prop sits on a controller's aim pose. Model values are in the prop's own
// units, the rest in metres, in the Unity-handed tracking frame Motion uses
// (x right, y up, z forward along the aim ray).
internal readonly record struct PropFit(Vector3 Pivot, Vector3 Euler, float Scale, Vector3 Offset, Vector3? Muzzle)
{
    // Same order as Unity's Quaternion.Euler: z, then x, then y.
    public Quaternion Turn => Quaternion.CreateFromYawPitchRoll(
        Euler.Y * MathF.PI / 180, Euler.X * MathF.PI / 180, Euler.Z * MathF.PI / 180);

    public bool Valid => Scale > 0 && float.IsFinite(Scale) && Finite(Pivot) && Finite(Euler) && Finite(Offset) &&
        (Muzzle is not Vector3 m || Finite(m));

    static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    // Where a model point lands in aim space.
    public Vector3 Point(Vector3 model) => Offset + Vector3.Transform((model - Pivot) * Scale, Turn);

    // The model root's pose in aim space: position, rotation and uniform scale.
    public Pose Root => new(Offset - Vector3.Transform(Pivot * Scale, Turn), Turn, Scale);

    // How far along the aim ray the beam should start, or 0 without a muzzle.
    public float BeamStart => Muzzle is Vector3 m ? Math.Max(0, Point(m).Z) : 0;
}

internal readonly record struct Pose(Vector3 Position, Quaternion Rotation, float Scale)
{
    public Vector3 Apply(Vector3 p) => Position + Vector3.Transform(p * Scale, Rotation);

    // Child expressed in this pose's space, returned in this pose's parent space.
    public Pose Then(Pose child) =>
        new(Apply(child.Position), Quaternion.Normalize(Rotation * child.Rotation), Scale * child.Scale);
}

internal static class HandModel
{
    // Default prop sizes in metres per prop unit. Joe's headset test 2026-12-18: pistol 50% and
    // fist 20% larger than the first values (.28 and .3).
    public const float PistolScale = .42f, FistScale = .36f;

    // "x,y,z" with invariant decimals. Anything else is null so a typo can't move the prop.
    public static Vector3? ParseVector(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split(',');
        if (parts.Length != 3) return null;
        var v = new float[3];
        for (int i = 0; i < 3; i++)
            if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) ||
                !float.IsFinite(v[i])) return null;
        return new Vector3(v[0], v[1], v[2]);
    }

    public static PropFit? Fit(string pivot, string euler, float scale, string offset, string muzzle)
    {
        if (ParseVector(pivot) is not Vector3 p || ParseVector(euler) is not Vector3 e ||
            ParseVector(offset) is not Vector3 o) return null;
        Vector3? m = null;
        if (!string.IsNullOrWhiteSpace(muzzle))
        {
            if (ParseVector(muzzle) is not Vector3 parsed) return null;
            m = parsed;
        }
        var fit = new PropFit(p, e, scale, o, m);
        return fit.Valid ? fit : null;
    }

    // The aim pose in the world: the tabletop maps tracking metres to game units.
    // Matches Motion's ray mapping, pos + rot * Map(p) * scale and rot * Turn * direction.
    public static Pose AimInWorld(Vector3 cameraPos, Quaternion cameraRot, float scale, Table table,
        Vector3 aimPos, Quaternion aimRot)
    {
        var turn = Quaternion.Normalize(cameraRot * table.Rotation);
        return new(cameraPos + Vector3.Transform(table.Map(aimPos), cameraRot) * scale,
            Quaternion.Normalize(turn * aimRot), scale * table.Scale);
    }

    // Return the first key the game's catalog knows, or null so nothing is loaded.
    public static string PickKey(IEnumerable<string> keys, Func<string, bool> known)
    {
        foreach (var key in keys)
            if (!string.IsNullOrWhiteSpace(key) && known(key)) return key;
        return null;
    }

    // A unit's paint data (its colour, surface and normal maps) sits beside its variants:
    // <package>/<unit>/<unit>_<variant>/prefabs/<prop>.prefab -> <package>/<unit>/shared/<unit>_LOD0.asset.
    // The prop meshes share that unit's UV atlas. Null when the path doesn't have that shape.
    public static string PaintDataKey(string propKey)
    {
        if (string.IsNullOrWhiteSpace(propKey)) return null;
        var parts = propKey.Trim().Replace('\\', '/').Split('/');
        int prefabs = Array.LastIndexOf(parts, "prefabs");
        if (prefabs < 3 || prefabs != parts.Length - 2) return null;
        string unit = parts[prefabs - 2];
        if (unit.Length == 0 || !parts[prefabs - 1].StartsWith(unit + "_", StringComparison.Ordinal)) return null;
        return string.Join("/", parts.Take(prefabs - 1)) + $"/shared/{unit}_LOD0.asset";
    }

    // The game laser's core keeps the beam's state colour (aim, place, blocked) and only
    // lifts it toward white by `white` (0 state colour, 1 white), so colours keep their meaning.
    public static Vector3 BeamCore(Vector3 state, float white)
    {
        float w = float.IsFinite(white) ? Math.Clamp(white, 0, 1) : 0;
        return Vector3.Lerp(state, Vector3.One, w);
    }

    // Which material a prop wears. Game: the unit's own maps on a lit material. Source: the
    // unit's material as the game stores it. Each falls back to the next available look, ending
    // with the plain colour, so a missing texture never hides the prop.
    public static PropLook ChooseLook(string setting, bool texturesReady, bool sourceReady) => setting switch
    {
        "Source" when sourceReady => PropLook.Source,
        "Source" or "Game" when texturesReady => PropLook.Textured,
        _ => PropLook.Plain,
    };
}

internal enum PropLook { Plain, Textured, Source }
