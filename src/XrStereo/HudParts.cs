using System.Numerics;

namespace DawnOfWar4Vr.XrStereo;

// HUD measurements are pixels at 1440p. Each kind has a different native
// origin. Keep the world anchor at the same texel when changing crop size.
internal readonly record struct Badge(float Width, float Height, float Below, float AngularWidth)
{
    public bool Valid => Width > 0 && Height > 0 && Below >= 0 && Below <= Height && AngularWidth > 0;

    public (Vector2 Min, Vector2 Max) Bounds(Vector2 pixel, Vector2 resolution)
    {
        float scale = resolution.Y / 1440f;
        var lo = pixel - new Vector2(Width / 2, Below) * scale;
        return (lo / resolution, (lo + new Vector2(Width, Height) * scale) / resolution);
    }

    public HudTile Place(Vector2 min, Vector2 max, Vector3 anchor, Vector3 head, Vector3 right, Vector3 up)
    {
        float pixel = Vector3.Distance(anchor, head) * AngularWidth / Width;
        return new(min, max, anchor + up * ((Height / 2 - Below) * pixel),
            right * (pixel * Width / 2), up * (pixel * Height / 2));
    }
}

internal readonly record struct TagStyle(float Size, float Alpha)
{
    public static TagStyle For(Vector3 offset, Vector3 facing, bool selected, float cone, float edge, float scale, float opacity)
    {
        if (!(cone > 0 && cone < 180 && edge > 0 && scale > 0 && scale <= 1 && opacity >= 0 && opacity <= 1))
            return new(1,1);
        float cos = Vector3.Dot(Vector3.Normalize(offset), facing);
        if (!(cos > 0)) return default;
        if (selected) return new(1,1);
        float angle = MathF.Acos(Math.Min(1,cos)) * (180 / MathF.PI);
        float t = Math.Clamp((angle - cone/2) / edge, 0, 1);
        t *= t * (3 - 2*t);
        return new(1 + t*(scale-1), 1 + t*(opacity-1));
    }

    public TagStyle Readable(float size, float alpha) => Alpha <= 0 ? default :
        new(Math.Max(Size, Math.Clamp(size,0,1)), Math.Max(Alpha, Math.Clamp(alpha,0,1)));

    public static bool AllowExtra(bool enabled, bool visible, bool fog, bool display, float opacity) =>
        enabled && visible && !fog && display && opacity > 0;
}

// Per stereo pair. A unit can have multiple overhead models (e.g. roster
// and world). A valid live reading does not need an opaque desktop crop.
internal sealed class LabelSet
{
    readonly Dictionary<int,(int Index, int Crop, float Distance)> ids = new();
    public void Clear() => ids.Clear();
    public bool Contains(int id) => ids.ContainsKey(id);
    public bool Add(int id, bool visible, bool fog, bool active) =>
        visible && !fog && active && ids.TryAdd(id, (ids.Count, -1, float.PositiveInfinity));
    public int Index(int id) => ids.TryGetValue(id, out var value) ? value.Index : -1;
    public int Crop(int id) => ids[id].Crop;

    public void Consider(int id, int crop, float distanceSquared)
    {
        // Multiple models can reference one moving unit, including an old position.
        var current = ids[id];
        if (distanceSquared < current.Distance)
            ids[id] = (current.Index, crop, distanceSquared);
    }

    // A globally known resource does not grant sight of its capturer.
    public static float Progress(float amount, bool own, float native, float opacity) =>
        amount < 0 ? -1 : own ? amount : opacity > 0 && native >= 0 ? native : -1;
}

// World-space corners with rectangular edges in the view looking down
// the head-to-pointer ray. Keep both real depths for stereo fusion.
internal readonly record struct HeadBox(Vector3 Eye, Vector3 Forward, Vector3 Right, Vector3 Up,
    Vector3 Start, Vector3 End, Vector3 Across, Vector3 Along, Vector2 Extent)
{
    public static bool TryCreate(Vector3 eye, Vector3 headUp, Vector3 start, Vector3 end, out HeadBox box)
    {
        box = default;
        var forward = Vector3.Normalize(end - eye);
        var side = Vector3.Cross(headUp, forward);
        var delta = start - eye;
        float near = Vector3.Dot(delta, forward), far = Vector3.Distance(end, eye);
        if (!(near > 0 && far > 0 && side.LengthSquared() > 1e-12f)) return false;
        var right = Vector3.Normalize(side);
        var up = Vector3.Cross(forward, right);
        var extent = new Vector2(Vector3.Dot(delta,right), Vector3.Dot(delta,up)) / near;
        // Reciprocal depth varies linearly across a projected plane. Its
        // average at the other corners keeps the four vertices coplanar.
        float depth = 2 / (1/near + 1/far);
        var across = eye + depth * (forward + extent.Y * up);
        var along = eye + depth * (forward + extent.X * right);
        if (!float.IsFinite(across.LengthSquared() + along.LengthSquared())) return false;
        box = new(eye,forward,right,up,start,end,across,along,extent);
        return true;
    }

    public bool Contains(Vector3 point)
    {
        var delta = point - Eye;
        float depth = Vector3.Dot(delta,Forward);
        if (!(depth > 0)) return false;
        var uv = new Vector2(Vector3.Dot(delta,Right), Vector3.Dot(delta,Up)) / depth;
        // Roundoff only, so an anchor on the boundary belongs to the box.
        var epsilon = new Vector2(1e-6f);
        var lo = Vector2.Min(Extent,Vector2.Zero) - epsilon;
        var hi = Vector2.Max(Extent,Vector2.Zero) + epsilon;
        return uv.X >= lo.X && uv.Y >= lo.Y && uv.X <= hi.X && uv.Y <= hi.Y;
    }
}

internal static class DragOutline
{
    public static bool Requested(Cursor cursor, bool battle) =>
        battle && cursor.Owner >= 0 && cursor.Hit.Surface == Surface.World &&
        cursor.Button is Button.Select or Button.Order;

    // Intersect a native camera ray with the drag's starting plane if a
    // terrain sample falls in a gap. Reject parallel or behind-camera hits.
    public static bool Plane(Vector3 origin, Vector3 direction, float y, float range, out Vector3 hit)
    {
        float distance = (y - origin.Y) / direction.Y;
        hit = default;
        if (!(distance > 0 && distance <= range)) return false;
        hit = origin + direction * distance;
        return true;
    }
}

// Native bottom-left UVs. Right and Up are half-edges of the drawn quad.
internal readonly record struct HudTile(Vector2 Min, Vector2 Max, Vector3 Centre, Vector3 Right, Vector3 Up)
{
    public static bool Inside(Vector2 uv, Vector2 min, Vector2 max) =>
        uv.X >= min.X && uv.Y >= min.Y && uv.X < max.X && uv.Y < max.Y;

    public bool Contains(Vector2 uv) => Inside(uv, Min, Max);

    public Vector3 PointAt(Vector2 uv)
    {
        var p = 2 * (uv - Min) / (Max - Min) - Vector2.One;
        return Centre + Right * p.X + Up * p.Y;
    }

    public HudTile Crop(Vector2 min, Vector2 max)
    {
        var fraction = (max - min) / (Max - Min);
        return new(min, max, PointAt((min + max) / 2), Right * fraction.X, Up * fraction.Y);
    }

    // Remove the source texels of a floating label exactly once. Even a label
    // across two panel seams or overlapping a neighbour cannot duplicate pixels.
    public static void Extract(List<HudTile> page, List<HudTile> floating, HudTile label)
    {
        for (int i = page.Count - 1; i >= 0; --i)
        {
            var tile = page[i];
            var lo = Vector2.Max(tile.Min, label.Min);
            var hi = Vector2.Min(tile.Max, label.Max);
            if (lo.X >= hi.X || lo.Y >= hi.Y) continue;
            page.RemoveAt(i);
            floating.Add(label.Crop(lo, hi));
            if (tile.Min.Y < lo.Y) page.Add(tile.Crop(tile.Min, new(tile.Max.X, lo.Y)));
            if (tile.Max.Y > hi.Y) page.Add(tile.Crop(new(tile.Min.X, hi.Y), tile.Max));
            if (tile.Min.X < lo.X) page.Add(tile.Crop(new(tile.Min.X, lo.Y), new(lo.X, hi.Y)));
            if (tile.Max.X > hi.X) page.Add(tile.Crop(new(hi.X, lo.Y), new(tile.Max.X, hi.Y)));
        }
    }

    public static void ExtractPopup(List<HudTile> page, List<HudTile> popup, HudTile tip)
    {
        // Remove all visible source fragments. The HUD texture still has
        // the complete tip, even if the backdrop is hidden during pause.
        Extract(page, popup, tip);
        popup.Clear();
        popup.Add(tip);
    }

    public bool Raycast(Vector3 origin, Vector3 aim, out Vector2 uv, out float length)
    {
        uv = default;
        length = 0;
        Vector3 normal = Vector3.Cross(Right, Up);
        float dot = Vector3.Dot(aim, normal);
        if (!(dot > 0)) return false;
        length = Vector3.Dot(Centre - origin, normal) / dot;
        if (!(length > 0)) return false;
        var p = origin + aim * length - Centre;
        var local = new Vector2(Vector3.Dot(p, Right) / Right.LengthSquared(),
                                Vector3.Dot(p, Up) / Up.LengthSquared());
        uv = Min + (local + Vector2.One) * .5f * (Max - Min);
        return Contains(uv);
    }
}

// Draw from one native texture. A released part is stored in tracking metres or
// in the game frame captured at release. Both eyes use the same placement.
internal sealed partial class HudParts
{
    internal const int Whole = 8;
    public HudTile Page { get; private set; }
    HudTile? pinnedPage;
    // Lower right controls and the adjoining tooltip area move together.
    const int Commands = 2, Tooltip = 3;
    int Group(int i) => !Modular && i == Tooltip ? Commands : i;
    readonly HudTile[] native = new HudTile[7], modules = new HudTile[8];
    public HudTile[] Tiles => Modular ? modules : native;
    readonly HudTile?[] pinned = new HudTile?[8];
    public int Held { get; private set; } = -1;
    int previous, owner;
    bool suppress, world;
    Vector3 lastOrigin, lastAim;
    Quaternion lastOrientation;
    Frame anchor = Frame.Identity;

    readonly record struct Frame(Vector3 Origin, Quaternion Rotation, float Units)
    {
        public static Frame Identity => new(default, Quaternion.Identity, 1);
        public HudTile Map(HudTile t)
        {
            var r = Rotation;
            var s = Units;
            Vector3 Axis(Vector3 v) => Vector3.Transform(v, r) * s;
            return new(t.Min, t.Max, Origin + Axis(t.Centre), Axis(t.Right), Axis(t.Up));
        }

        public Frame Inverse()
        {
            var inverse = Quaternion.Inverse(Rotation);
            return new(Vector3.Transform(-Origin, inverse) / Units, inverse, 1 / Units);
        }
    }

    public void Anchor(Table table, bool inWorld) => Anchor(table, inWorld, default, Quaternion.Identity, 1);

    public void Anchor(Table table, bool inWorld, Vector3 pos, Quaternion rot, float scale)
    {
        anchor = inWorld ? new Frame(pos + Vector3.Transform(table.Offset, rot) * scale,
            rot * table.Rotation, table.Scale * scale) : Frame.Identity;
        if (world == inWorld) return;
        world = inWorld;
        if (pinnedPage.HasValue) pinnedPage = anchor.Map(Page);
        for (int i = 0; i < pinned.Length; i++)
            if (pinned[i].HasValue) pinned[i] = anchor.Map(Tiles[i]);
    }

    (float Map, float Commands, float Roster, float Controls, float Header, float Tooltip)? cuts;

    // Normalized cuts for the 16:9 Skirmish layout. Exposed for live adjustment.
    public void Place(Vector3 centre, Quaternion facing, Vector2 size,
        float mapEnd = .225f, float commandsStart = .796f, float rosterTop = .166f,
        float controlsTop = .48f, float headerStart = .70f, float tooltipStart = .555f,
        Dashboard? dashboard = null)
    {
        var layout = (mapEnd, commandsStart, rosterTop, controlsTop, headerStart, tooltipStart);
        if (!(0 < mapEnd && mapEnd < tooltipStart && tooltipStart < commandsStart && commandsStart < 1 &&
              0 < rosterTop && rosterTop < controlsTop && controlsTop < headerStart && headerStart < 1))
            throw new ArgumentOutOfRangeException(nameof(mapEnd), "HUD boundaries must partition the unit square");
        if (dashboard is not { Valid: true } || dashboard.Value.MapTop >= headerStart ||
            dashboard.Value.ResourceRight <= mapEnd || dashboard.Value.CardTop >= headerStart) dashboard = null;
        if (cuts.HasValue && (layout != cuts.Value || dashboard != dash))
        {
            // A pinned crop with the old bounds would duplicate or hide controls.
            if (Held >= 0) { Held = -1; suppress = true; }
            Array.Clear(pinned, 0, pinned.Length);
            if (dashboard.HasValue != Modular) pinnedPage = null;
            span = 0;
        }
        dash = dashboard;
        cuts = layout;
        var toLocal = anchor.Inverse();
        baseHalfWidth = size.X / 2;
        Page = pinnedPage.HasValue ? toLocal.Map(pinnedPage.Value) :
            new HudTile(default, Vector2.One, centre, Vector3.Transform(Vector3.UnitX * size.X / 2, facing),
                Vector3.Transform(Vector3.UnitY * size.Y / 2, facing));
        void Tile(int i, float x0, float y0, float x1, float y1)
        {
            if (pinned[i] is HudTile saved)
            {
                Tiles[i] = toLocal.Map(saved);
                return;
            }
            var min = new Vector2(x0,y0);
            var max = new Vector2(x1,y1);
            Tiles[i] = new HudTile(min, max, Page.PointAt((min + max) / 2),
                Page.Right * (x1 - x0), Page.Up * (y1 - y0));
        }
        if (dash is Dashboard d)
        {
            Tile(Map, 0, 0, mapEnd, d.MapTop);
            Tile(Roster, mapEnd, 0, d.CardLeft, d.StripTop);
            Tile(Commands, d.CardLeft, 0, 1, d.CardTop);
            Tile(Resources, 0, headerStart, d.ResourceRight, 1);
            // Preserve all remaining native pixels for alerts and contextual UI.
            Tile(4, 0, d.MapTop, mapEnd, headerStart);
            Tile(5, mapEnd, d.StripTop, d.CardLeft, headerStart);
            Tile(6, d.CardLeft, d.CardTop, 1, 1);
            Tile(7, d.ResourceRight, headerStart, d.CardLeft, 1);
            Arrange(d);
            return;
        }
        Tile(0, 0, 0, mapEnd, controlsTop);
        Tile(1, mapEnd, 0, commandsStart, rosterTop);
        Tile(Commands, commandsStart, 0, 1, controlsTop);
        Tile(Tooltip, tooltipStart, rosterTop, commandsStart, controlsTop);
        Tile(4, mapEnd, rosterTop, tooltipStart, controlsTop);
        Tile(5, 0, controlsTop, 1, headerStart);
        Tile(6, 0, headerStart, 1, 1);
    }

    public Vector3 PointAt(Vector2 uv)
    {
        foreach (var tile in Tiles)
            if (tile.Contains(uv)) return tile.PointAt(uv);
        throw new ArgumentOutOfRangeException(nameof(uv));
    }

    // Test the real EventSystem at the original native coordinate, so empty
    // areas don't hide clickable controls or the world behind the crop.
    public int Pick(Vector3 origin, Vector3 direction, Func<Vector2,bool> acceptsUv,
        out Vector2 uv, out float length)
    {
        int picked = -1;
        uv = default;
        length = 0;
        int count = BackdropHidden && Modular ? Modules : Tiles.Length;
        for (int i = 0; i < count; i++)
        {
            if (!Tiles[i].Raycast(origin, direction, out var sample, out var distance)
                || (picked >= 0 && distance >= length) || !acceptsUv(sample)) continue;
            picked = i;
            uv = sample;
            length = distance;
        }
        return picked;
    }

    // Input is the neutral-gated grip mask from PointerRouter. Only a new solo
    // grip on a live control or tab can own a panel. A second hand may resize it.
    public bool Step(int grips, int leftTile, int rightTile, Hand left, Hand right,
        Vector3? leftOrigin = null, Vector3? rightOrigin = null)
    {
        bool begin = previous == 0 && grips is 1 or 2;
        previous = grips;
        if (suppress)
        {
            suppress = grips != 0;
            return true;
        }
        int side = Held >= 0 ? owner : grips;
        Hand hand = side == 1 ? left : right;
        int picked = side == 1 ? leftTile : rightTile;
        bool trackedGrip = hand.Orientation.LengthSquared() > 0;
        var origin = trackedGrip ? hand.Position : (side == 1 ? leftOrigin : rightOrigin) ?? hand.Position;
        bool valid = hand.Valid && hand.Aim.LengthSquared() > 0;
        if (Held < 0)
        {
            if (!begin || !valid || picked < 0 ||
                (picked != Whole && picked >= (Modular ? Modules : Tiles.Length))) return false;
            owner = side;
            Held = picked;
            lastOrientation = hand.Orientation;
            lastOrigin = origin;
            lastAim = Vector3.Normalize(hand.Aim);
        }
        if (!valid || (grips & owner) == 0)
        {
            if (Modular && valid)
            {
                if (Held < Modules) Snap(Held);
                Changed = true;
            }
            span = 0;
            Held = -1;
            suppress = grips != 0;
            return true;
        }
        if (((Modular && Held < Modules) || Held == Whole) && grips == 3 && left.Valid && right.Valid)
        {
            if (Held == Whole) ResizeWhole(Vector3.Distance(left.Position, right.Position));
            else Resize(Vector3.Distance(left.Position, right.Position));
            lastOrientation = hand.Orientation;
            lastOrigin = origin;
            lastAim = Vector3.Normalize(hand.Aim);
            return true;
        }
        span = 0;
        var aim = Vector3.Normalize(hand.Aim);
        // Apply the rigid grip transform, preserving the offset on pickup.
        // Direction-only probes can reproduce pitch and yaw but have no roll.
        var delta = trackedGrip && lastOrientation.LengthSquared() > 0
            ? hand.Orientation * Quaternion.Inverse(lastOrientation)
            : new Quaternion(Vector3.Cross(lastAim, aim), 1 + Vector3.Dot(lastAim, aim));
        lastOrientation = hand.Orientation;
        if (delta.LengthSquared() > 0)
        {
            var rotation = Quaternion.Normalize(delta);
            var change = new Frame(origin - Vector3.Transform(lastOrigin, rotation), rotation, 1);
            for (int i = 0; i < Tiles.Length; i++)
            {
                if (Held != Whole && Group(i) != Group(Held)) continue;
                Tiles[i] = change.Map(Tiles[i]);
                if (Held != Whole || pinned[i].HasValue) pinned[i] = anchor.Map(Tiles[i]);
            }
            if (Held == Whole)
            {
                Page = change.Map(Page);
                pinnedPage = anchor.Map(Page);
            }
        }
        lastAim = aim;
        lastOrigin = origin;
        return true;
    }

    // Two grips on the whole page or layout (the striped handles) scale everything about the
    // page centre. Limits are relative to the page's default size (ResizeMin/ResizeMax).
    // Hidden backdrop areas between dashboard panels must not catch the laser either.
    public bool BackdropHidden;
    public float WholeMin = .5f, WholeMax = 2.5f;
    public float MinSpan = .09f;
    float baseHalfWidth;
    void ResizeWhole(float next)
    {
        if (!(next >= MinSpan) || !float.IsFinite(next) || !(baseHalfWidth > 0)) { span = 0; return; }
        if (span > 0)
        {
            float current = Page.Right.Length() / baseHalfWidth;
            float factor = Math.Clamp(current * next / span, WholeMin, WholeMax) / current;
            var c = Page.Centre;
            HudTile Grow(HudTile t) => t with { Centre = c + (t.Centre - c) * factor, Right = t.Right * factor, Up = t.Up * factor };
            Page = Grow(Page);
            pinnedPage = anchor.Map(Page);
            for (int i = 0; i < Tiles.Length; i++)
            {
                Tiles[i] = Grow(Tiles[i]);
                if (pinned[i].HasValue) pinned[i] = anchor.Map(Tiles[i]);
            }
        }
        span = next;
    }

    public void Cancel()
    {
        Changed = false;
        span = 0;
        Held = -1;
        previous = owner = 0;
        suppress = false;
    }

    public void Reset()
    {
        Cancel();
        dash = null;
        pinnedPage = null;
        Array.Clear(pinned, 0, pinned.Length);
    }
}
