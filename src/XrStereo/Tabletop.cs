using System.Numerics;

namespace DawnOfWar4Vr.XrStereo;

internal enum Surface { None, World, Ui, Hotkey, Blocked, Guide, ResetUI }
internal enum Button { Up, Select, Order, Hotkey, Guide }
internal enum GroupAction { None, Save, Recall, Army, Base, Alert }
// World is the ground point under a world hit. Pixels belong to the native camera
// and go stale when it pans; the router re-projects World through FrameInput.Project.
// Occluded: the native camera's ray through Pixel meets something else before World (a tall
// structure or cliff seen from the native angle), so a press there would land on that instead.
internal readonly record struct Hit(Surface Surface, Vector2 Pixel, int Slot = 0, Vector3? World = null,
    bool Occluded = false);
internal readonly record struct Hand(bool Valid, Vector3 Position, Vector3 Aim, float Trigger, float Grip, float Confirm = 0,
    Quaternion Orientation = default, bool PromptActive = false);
internal readonly record struct FrameInput(Hand Left, Hand Right, Hit LeftHit, Hit RightHit,
    int? Selected, bool Battle, long Context, int Groups = 0, int SelectionStamp = 0,
    Func<Vector3, Vector2?> Project = null);
internal static class GroundPixel
{
    // Native pixel for a ground point seen at `screen` (x, y, depth). A fresh press must not
    // land on the game's own screen UI or off screen. A held world drag already owns the mouse,
    // so it keeps following the hand over native UI and clamps at the screen edge
    // (Joe 2026-12-15: the trigger selection box stopped growing early).
    public static Vector2? Of(Vector3 screen, Vector2 size, bool overUi, bool holding)
    {
        if (screen.Z <= 0) return null;
        bool inside = screen.X >= 0 && screen.X < size.X && screen.Y >= 0 && screen.Y < size.Y;
        if (inside && !overUi) return new(screen.X, screen.Y);
        if (!holding) return null;
        return new(Math.Clamp(screen.X, 0, size.X - 1), Math.Clamp(screen.Y, 0, size.Y - 1));
    }

    // Joe 2026-12-15 session2: 8 of 108 presses landed 1-38 m from the laser because the native
    // ray met a taller object first. Limit is in game metres; zero turns the check off.
    public static bool Occluded(Vector3 laser, Vector3? back, float limit) =>
        limit > 0 && back is Vector3 b && Vector3.Distance(laser, b) > limit;
}
internal readonly record struct Cursor(int Owner, Hit Hit, Button Button, int Grips, GroupAction Action = GroupAction.None,
    bool Focus = false, bool Shift = false, bool ToggleGuide = false, bool Pending = false, Vector3? WorldTap = null, bool ResetUI = false,
    Vector3? DragStart = null);

internal readonly record struct GuideRect(float Width, float Bottom, bool Open, float X = 0)
{
    public float Height => Width * (Open ? .75f : .25f);
    public Vector2 Centre => new(X, Bottom + Height / 2);
    public bool Contains(Vector2 point) => Width > 0 && Math.Abs(point.X - X) <= Width / 2 &&
        point.Y >= Bottom && point.Y <= Bottom + Height;
    public static GuideRect Place(bool open, float width, float gap, Vector2 size, GroupBar bar)
    {
        if (open) return new(width, bar.Height + bar.Size / 2 + gap, true);
        // Leave the world ray clear above groups and the centre grip tab accessible.
        // Share the left side with Reset UI, keeping the central grip clear.
        float tab = Math.Min(width / 4, (size.X / 2 - gap) / 2.5f);
        return new(tab, -size.Y / 2 - gap - tab / 4, false, (tab - size.X) / 2);
    }
}

internal readonly record struct Shortcuts(float Width, float Gap, Vector2 Panel)
{
    public float Height => Width / 4;
    public Vector2 Centre(int id) => new((Panel.X - Width)/2 - (GroupBar.Alert-id)*(Width+Gap),
        -Panel.Y/2 - Gap - Height/2);
    public int Pick(Vector2 point)
    {
        if (Width > 0)
            for (int i = GroupBar.Army; i <= GroupBar.Alert; ++i)
            {
                var d = Vector2.Abs(point - Centre(i));
                if (d.X <= Width/2 && d.Y <= Height/2) return i;
            }
        return 0;
    }
}

// Metres from the centre of the HUD. Hit testing and drawing use identical extents.
internal readonly record struct GroupBar(float Size, float Gap, float Height)
{
    public const int Count = 5;
    public const int Army = Count + 1, Base = Army + 1, Alert = Base + 1;
    public static GroupAction Tap(int id, int groups) => id switch
    {
        Army => GroupAction.Army, Base => GroupAction.Base, Alert => GroupAction.Alert,
        >= 1 and <= Count when Filled(groups, id) => GroupAction.Recall,
        _ => GroupAction.None
    };
    public Vector2 Centre(int slot) => new((slot - (Count + 1) * .5f) * (Size + Gap), Height);
    public int Pick(Vector2 point)
    {
        for (int i = 1; i <= Count; i++)
        {
            var d = Vector2.Abs(point - Centre(i));
            if (d.X <= Size / 2 && d.Y <= Size / 2) return i;
        }
        return 0;
    }
    public static bool Filled(int groups, int slot) => (groups & (1 << slot)) != 0;
}

internal readonly record struct Approach(Vector3 Target, float EyeHeight, float StandOff);

// All positions are in metres relative to the seated centre. Transform the tracking
// space into the miniature's coordinates, so a grabbed point remains stationary.
internal class Table
{
    public Vector3 Offset { get; private set; }
    public Quaternion Rotation { get; private set; } = Quaternion.Identity;
    public float Scale { get; private set; } = 1;
    int previous;
    Vector3? nativePosition;
    Quaternion nativeRotation;
    Vector3 pivot, span, returnArm;
    Approach? approach;
    public Vector3? Focus => approach?.Target;
    public float Level { get; private set; }
    public Vector3 Map(Vector3 p) => Offset + Vector3.Transform(p, Rotation) * Scale;

    // Camera delta in unscaled anchor space. Preserve the tabletop as the native
    // RTS camera catches up with an already applied grab.
    public void Rebase(Vector3 delta)
    {
        nativePosition = null;
        Offset -= delta;
        if (approach is Approach a) approach = a with { Target = a.Target - delta };
    }
    public void Release()
    {
        previous = 0;
        nativePosition = null;
    }

    // While twisting, cancel movement of the underlying desktop camera too.
    // Outside the gesture the game owns pans (including minimap navigation).
    public void TrackAnchor(int grips, Vector3 position, Quaternion rotation, float units)
    {
        if ((grips == 3 || previous == 3) && nativePosition is Vector3 origin)
        {
            var inverse = Quaternion.Inverse(rotation);
            var turn = Quaternion.Normalize(inverse * nativeRotation);
            Offset = Vector3.Transform(origin - position, inverse) / units + Vector3.Transform(Offset, turn);
            Rotation = Quaternion.Normalize(turn * Rotation);
        }
        nativePosition = position;
        nativeRotation = rotation;
    }
    public void Translate(Vector3 metres) => Offset += Vector3.Transform(metres, Rotation) * Scale;

    // Native focus moves the RTS anchor. Clear the accumulated offset without
    // undoing the player's scale or turn.
    public void Jump() { Release(); Offset = Vector3.Zero; }

    // Sample the plane once per gesture. Repeated raycasts can jump between
    // terrain and moving units. The head may still move freely above the pivot.
    public Vector3 Foot(Vector3 head, Vector3 up, float heightMetres) =>
        head - Vector3.Transform(up, Quaternion.Inverse(Rotation)) * heightMetres;

    public void Snap(Vector3 head, Vector3 up, float radians)
    {
        var before = Map(head);
        Rotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(up, radians) * Rotation);
        Offset = before - Vector3.Transform(head, Rotation) * Scale;
    }

    public void Move(int grips, Vector3 left, Vector3 right, Vector3 up, float minSpan, float minScale, float maxScale, Approach? aim = null, Vector3? groundPivot = null)
    {
        Vector3 centre = grips == 3 ? (left + right) / 2 : grips == 1 ? left : right;
        Vector3 line = right - left;
        if (groundPivot.HasValue)
        {
            aim = approach = null;
            Level = 0;
        }
        if (grips == 3 && previous != 3 && (Scale >= 1 || aim != null))
        {
            // Retain a valid focus when pinching away from a level horizon.
            if (aim != null && approach == null) returnArm = (Offset - aim.Value.Target) / Scale;
            approach = aim;
        }
        // Keep the measured span in tracking space as the camera levels.
        var axis = Vector3.Transform(up, Quaternion.Inverse(Rotation));
        Vector3 Horizontal(Vector3 v) => v - axis * Vector3.Dot(v, axis);
        var a = Horizontal(span);
        var b = Horizontal(line);
        if (grips != 0 && grips == previous)
        {
            Vector3? foot = grips == 3 ? groundPivot : null;
            var fixedPoint = Map(foot ?? pivot);
            float old = Scale;
            if (grips == 3 && a.Length() >= minSpan && b.Length() >= minSpan)
            {
                float angle = MathF.Atan2(Vector3.Dot(axis, Vector3.Cross(b, a)), Vector3.Dot(b, a));
                Rotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(up, angle) * Rotation);
                Scale = Math.Clamp(Scale * a.Length() / b.Length(), minScale, maxScale);
            }
            if (approach is Approach zoom && old != Scale && Math.Min(old, Scale) < 1 && minScale < 1)
            {
                // Interpolate the vector from the pointed spot to the eyes in
                // physical metres. Re-gripping continues the same logarithmic arc.
                if (old >= 1) returnArm = (Offset - zoom.Target) / old;
                float t = Math.Clamp(MathF.Log(Scale) / MathF.Log(minScale), 0, 1);
                float pitch = MathF.Atan2(up.Z, up.Y);
                Rotation = Quaternion.Normalize(Rotation *
                    Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * (t - Level)));
                Vector3 forward = Vector3.Normalize(Vector3.Cross(Vector3.Transform(Vector3.UnitX, Rotation), up));
                var end = t > Level ? up * zoom.EyeHeight - forward * zoom.StandOff : returnArm;
                float step = t > Level ? (t - Level) / (1 - Level) : Level > 0 ? (Level - t) / Level : 0;
                var arm = Vector3.Lerp((Offset - zoom.Target) / old, end, step);
                Offset = zoom.Target + arm * Scale + Vector3.Transform(pivot - centre, Rotation) * Scale;
                Level = t;
            }
            else Offset = fixedPoint - Vector3.Transform(foot ?? centre, Rotation) * Scale;
        }
        previous = grips;
        pivot = centre;
        span = line;
    }
}

internal static class Panel
{
    public const float DefaultMenuScale = 1.5f;

    public static Vector2 DisplaySize(Vector2 pageSize, bool menu, float menuScale)
    {
        if (!menu) return pageSize;
        return pageSize * (float.IsFinite(menuScale) && menuScale > 0 ? menuScale : DefaultMenuScale);
    }

    // D3D11 camera-target copies have opposite row order from UGUI.
    public static (float Bottom, float Top) Rows(bool backbuffer) =>
        backbuffer ? (1f, 0f) : (0f, 1f);

    public static bool UseMenu(bool enabled, bool anchor, bool gameplayHud, bool loading = false) =>
        enabled && (loading || !anchor || !gameplayHud);

    public static bool Current(int captured, int now, bool wasMenu, bool menu, int maxAge = 1) =>
        captured >= 0 && now > captured && now - captured <= Math.Max(1, maxAge) && wasMenu == menu;

    public static bool Current(int captured, int now, bool wasMenu, bool menu,
        (int Width, int Height) texture, (int Width, int Height) screen, int maxAge = 1) =>
        Current(captured, now, wasMenu, menu, maxAge) && screen.Width > 0 && screen.Height > 0 && texture == screen;

    // In panel space, +Z points away from the player. Unity mouse coordinates start at bottom left.
    public static bool Intersect(Vector3 origin, Vector3 direction, Vector2 size, out Vector2 uv, out float distance)
    {
        uv = default;
        distance = 0;
        if (direction.Z <= 0 || origin.Z >= 0) return false;
        distance = -origin.Z / direction.Z;
        var p = origin + distance * direction;
        uv = new Vector2(p.X, p.Y) / size + new Vector2(.5f);
        return uv.X >= 0 && uv.X < 1 && uv.Y >= 0 && uv.Y < 1;
    }
}

// Deflections must pass through neutral after tracking or context loss.
internal static class NativePointer
{
    public static bool TryUv(Vector2 pixel, Vector2 size, out Vector2 uv)
    {
        uv = default;
        if (!(pixel.X >= 0 && pixel.Y >= 0 && pixel.X < size.X && pixel.Y < size.Y)) return false;
        uv = pixel / size;
        return true;
    }
}

// Left stick moves the viewer on the horizontal plane. Right Y lifts the viewer.
internal sealed class StickDrive
{
    bool leftReady, rightReady, vertical, turning;
    float smoothAngle;
    public float Angle(float snapDegrees) => Turn * snapDegrees + smoothAngle;
    public int Turn { get; private set; }
    public void Cancel()
    {
        leftReady = rightReady = vertical = turning = false;
        smoothAngle = 0;
        Turn = 0;
    }
    public static float Boost(float ratio, float cap) => Math.Clamp(1 / MathF.Sqrt(ratio), 1, cap);

    public Vector3 Step(bool leftValid, Vector2 left, bool rightValid, Vector2 right, Vector3 facing,
        float dead, float speed, float heightSpeed, float dt, float snapThreshold, float smoothSpeed = 0)
    {
        if (!float.IsFinite(left.LengthSquared())) leftValid = false;
        if (!float.IsFinite(right.LengthSquared())) rightValid = false;
        if (!leftValid) leftReady = false;
        else if (left.LengthSquared() <= dead * dead) leftReady = true;
        Turn = 0;
        smoothAngle = 0;
        if (!rightValid || right.LengthSquared() <= dead * dead)
        {
            rightReady = rightValid;
            vertical = turning = false;
        }
        else if (rightReady && !vertical)
        {
            // Lock the dominant axis for this gesture until neutral.
            if (!turning && Math.Abs(right.Y) > Math.Abs(right.X) && Math.Abs(right.Y) > dead) vertical = true;
            else if (turning || smoothSpeed > 0 && Math.Abs(right.X) > dead)
            {
                turning = true;
                smoothAngle = Math.Sign(right.X) * Axis(right.X) * smoothSpeed * dt;
            }
            else if (Math.Abs(right.X) >= snapThreshold)
            {
                Turn = Math.Sign(right.X);
                rightReady = false;
            }
        }
        float Axis(float v) => Math.Clamp((Math.Abs(v) - dead) / (1 - dead), 0, 1);
        Vector3 delta = default;
        if (leftReady && left.LengthSquared() > dead * dead)
        {
            var stick = Vector2.Normalize(left) * Axis(left.Length());
            delta = Vector3.Transform(new Vector3(stick.X, 0, stick.Y), Battlefield.Upright(facing)) * speed;
        }
        if (vertical) delta.Y = Math.Sign(right.Y) * Axis(right.Y) * heightSpeed;
        return delta * dt;
    }
}

internal sealed class HoldButton
{
    bool armed;
    float? start;
    public bool Tapped { get; private set; }
    public bool Update(bool valid, bool down, float now, float seconds)
    {
        Tapped = false;
        if (!valid || !down)
        {
            Tapped = valid && armed && start.HasValue && (seconds <= 0 || now - start.Value < seconds);
            armed = valid;
            start = null;
            return false;
        }
        if (!armed) return false;
        start ??= now;
        if (seconds <= 0 || now - start.Value < seconds) return false;
        armed = false;
        return true;
    }
}

// A native focus also moves the game's listener and the HUD capture. Don't chase
// head jitter, an intentional minimap jump, or an unreachable map edge.
internal sealed class ViewFollow
{
    // The native placement solver can move a footprint away from the cursor.
    // Never display the last preview as a snap on a different ray.
    public static bool CurrentPreview(Vector3 ray, Vector3 mouse, Vector3 preview, float tolerance) =>
        tolerance > 0 && float.IsFinite(preview.LengthSquared()) &&
        Vector3.DistanceSquared(ray, mouse) <= tolerance * tolerance;

    Vector3? previous;
    float next;
    public void Reset() { previous = null; next = 0; }
    public void Defer(float now, float interval) { previous = null; next = now + interval; }
    public bool Request(Vector3 target, Vector3? centre, float now, float radius, float interval)
    {
        static float Planar(Vector3 a, Vector3 b) => (a.X-b.X)*(a.X-b.X) + (a.Z-b.Z)*(a.Z-b.Z);
        if (!(radius > 0) || now < next || !float.IsFinite(target.LengthSquared())) return false;
        if (centre.HasValue && Planar(target, centre.Value) <= radius*radius) { previous = null; return false; }
        if (previous.HasValue && Planar(target, previous.Value) <= radius*radius) return false;
        previous = target;
        next = now + interval;
        return true;
    }

    public static bool CanFollow(Cursor cursor, bool placing, bool draggingPanel,
        bool orderHeld = false, bool selectHeld = false) =>
        !orderHeld && !selectHeld && !placing && !draggingPanel && !cursor.Focus && !cursor.Pending &&
        cursor.Grips == 0 && cursor.Button == Button.Up &&
        cursor.Action == GroupAction.None && cursor.Hit.Surface is Surface.None or Surface.World;

    public static bool FollowPreview(Cursor cursor, bool placing) =>
        placing && cursor.Owner >= 0 && cursor.Grips == 0 && cursor.Button == Button.Up &&
        !cursor.Focus && !cursor.Pending && cursor.Hit.Surface == Surface.Blocked;
}

internal static class Battlefield
{
    public const bool ClipHighRaysByDefault = true;
    public static float RayStart(float y, float dy, float height, bool clip) =>
        clip && y > height && dy < 0 ? (height - y) / dy : 0;
    public static Quaternion Upright(Vector3 forward) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(forward.X, forward.Z));

    public static bool ClearFocus(bool active, bool menu, bool enabled, bool fixedPivot, float approachLevel) =>
        active && !menu && enabled && (fixedPivot || approachLevel > 0);

    public static bool Playable(float y, float distance, float height, float reach) =>
        MathF.Abs(y) <= height && distance <= reach;
}

internal struct SquadTap
{
    readonly Vector2 point;
    readonly float radiusSquared;
    float best;
    public int? Choice { get; private set; }

    public SquadTap(Vector2 point, float radius)
    {
        this.point = point;
        radiusSquared = float.IsFinite(radius) && radius > 0 ? radius * radius : 0;
        best = float.PositiveInfinity;
        Choice = null;
    }

    // A pair must bracket the tap (angle >= 90 degrees) and both be nearby.
    // This fills local gaps without spanning the empty space out to a straggler.
    public void Consider(int id, IReadOnlyList<Vector2> members)
    {
        if (radiusSquared == 0 || members.Count < 2) return;
        bool inside = false;
        Vector2 sum = default;
        for (int i = 0; i < members.Count; i++)
        {
            var a = members[i] - point;
            sum += a;
            if (inside || a.LengthSquared() > radiusSquared) continue;
            for (int j = 0; j < i; j++)
            {
                var b = members[j] - point;
                if (b.LengthSquared() <= radiusSquared && Vector2.Dot(a, b) <= 0)
                {
                    inside = true;
                    break;
                }
            }
        }
        float distance = (sum / members.Count).LengthSquared();
        if (inside && (distance < best || (distance == best && id < Choice)))
        {
            best = distance;
            Choice = id;
        }
    }
}

internal class PointerRouter
{
    int retry = -1;
    int owner = -1, triggers, grips;
    internal int ArmedTriggers { get; private set; }
    internal int ArmedGrips { get; private set; }
    internal int ArmedPrimary { get; private set; }
    int armedHands => ArmedTriggers | ArmedGrips | ArmedPrimary;
    internal bool Dragging => held != Button.Up && dragging;
    long? context;
    Button held;
    Surface captured;
    Vector2 downPixel, lastWorld;
    Vector3? downWorld, tapWorld;
    float heldSlop;
    public bool CapturesWorld(int hand) => owner == hand && captured == Surface.World &&
        held is Button.Select or Button.Order;
    bool dragging;
    bool shifted, retryOrder;
    int primary, pendingTap;
    Surface tapSurface;
    Vector2 tapPixel;
    int slot;
    int? capturedSelection;
    GroupAction pending;
    int capturedStamp;
    float pressedAt;
    bool resetSent;
    public float ResetProgress { get; private set; }
    public float SaveProgress { get; private set; }
    Vector3 lastLeft, lastRight;

    public void Cancel()
    {
        context = null;
        retry = -1;
        held = Button.Up;
        owner = -1;
        triggers = grips = ArmedTriggers = ArmedGrips = ArmedPrimary = 0;
        primary = pendingTap = 0;
        shifted = false;
        SaveProgress = ResetProgress = 0;
    }

    public Cursor Step(FrameInput f, float press, float release, float motion, int preferred,
        float uiSlop = 0, float worldSlop = 0, Vector2? title = null, bool pageGrips = false,
        float now = 0, float saveSeconds = .75f, float clickTolerance = 0, float clickSeconds = .25f,
        float orderSlop = 0, float resetSeconds = 2)
    {
        if (title is Vector2 prompt && !f.Battle)
        {
            Hand Accept(Hand h) => h with { Valid = h.Valid || h.PromptActive, Trigger = Math.Max(h.Trigger, h.Confirm) };
            Hit target = new(Surface.Ui, prompt);
            f = f with { Left = Accept(f.Left), Right = Accept(f.Right), LeftHit = target, RightHit = target };
        }
        if (context != f.Context) { Cancel(); context = f.Context; }
        int before = triggers, oldGrip = grips, priorPrimary = primary;
        void Sample(Hand h, int bit)
        {
            // Context changes and tracking loss clear every latch. Each control must
            // return to neutral itself. Resting fingers need not release in unison.
            int Arm(int mask, float value) => !h.Valid ? mask & ~bit :
                value <= release ? mask | bit : mask;
            ArmedTriggers = Arm(ArmedTriggers, h.Trigger);
            ArmedGrips = Arm(ArmedGrips, h.Grip);
            ArmedPrimary = Arm(ArmedPrimary, h.Confirm);
            int Update(int mask, float value, int armed)
            {
                bool down = (mask & bit) != 0 ? value > release : value >= press;
                return (armed & bit) != 0 && down ? mask | bit : mask & ~bit;
            }
            triggers = Update(triggers, h.Trigger, ArmedTriggers);
            grips = Update(grips, h.Grip, ArmedGrips);
            primary = Update(primary, f.Battle ? h.Confirm : 0, ArmedPrimary);
        }
        Sample(f.Left, 1);
        Sample(f.Right, 2);
        int down = triggers & ~before;
        if (!f.Battle && !pageGrips) grips = 0;
        SaveProgress = ResetProgress = 0;

        float dl = Vector3.Distance(f.Left.Aim, lastLeft), dr = Vector3.Distance(f.Right.Aim, lastRight);
        lastLeft = f.Left.Aim;
        lastRight = f.Right.Aim;
        Hit Target(int hand) => hand == 0 ? f.LeftHit : f.RightHit;
        // A stored press pixel follows its ground point when the native camera moves.
        Vector2 Current(Vector2 pixel, Vector3? world) =>
            world is Vector3 w && f.Project?.Invoke(w) is Vector2 p ? p : pixel;
        float Slop(Surface surface) => surface == Surface.Ui ? uiSlop :
            now - pressedAt < clickSeconds ? Math.Max(worldSlop, clickTolerance) : worldSlop;
        bool Available(int hand) => hand >= 0 && (armedHands & (1 << hand)) != 0 && Target(hand).Surface != Surface.None;
        // Only the very next frame can complete a press after a focus request.
        int resume = retry;
        retry = -1;
        if (grips != 0 || oldGrip != 0)
        {
            pendingTap = primary = 0;
            ArmedPrimary &= ~(priorPrimary | (f.Left.Confirm >= press ? 1 : 0) | (f.Right.Confirm >= press ? 2 : 0));
            held = Button.Up;
            return new(-1, default, held, grips);
        }
        if (held != Button.Up)
        {
            // A valid controller owns its world press through transient ray misses.
            // Never feed a HUD pixel into a world drag, even on release.
            if ((armedHands & (1 << owner)) == 0 || (Target(owner).Surface != captured && !CapturesWorld(owner)) ||
                (held == Button.Hotkey && (Target(owner).Slot != slot || !f.Battle ||
                    f.Selected != capturedSelection || f.SelectionStamp != capturedStamp ||
                    GroupBar.Tap(slot, f.Groups) != pending)))
            {
                held = Button.Up;
                owner = -1;
                return new(-1, default, held, 0);
            }
            if (held == Button.Hotkey && slot is >= 1 and <= GroupBar.Count && f.Selected.HasValue && saveSeconds > 0)
                SaveProgress = Math.Clamp((now - pressedAt) / saveSeconds, 0, 1);
            if (captured == Surface.ResetUI)
            {
                if ((triggers & (1 << owner)) == 0)
                {
                    held = Button.Up;
                    return new(owner, Target(owner), held, 0);
                }
                if (resetSeconds > 0) ResetProgress = Math.Clamp((now - pressedAt) / resetSeconds, 0, 1);
                bool fire = ResetProgress >= 1 && !resetSent;
                resetSent |= fire;
                return new(owner, Target(owner), held, 0, ResetUI: fire);
            }
            bool orderPress = held == Button.Order;
            if (((orderPress ? primary : triggers) & (1 << owner)) == 0)
            {
                if (held == Button.Guide)
                {
                    held = Button.Up;
                    return new(owner, Target(owner), held, 0, ToggleGuide: true);
                }
                if (held == Button.Hotkey)
                {
                    held = Button.Up;
                    return new(owner, Target(owner), held, 0, SaveProgress >= 1 ? GroupAction.Save : pending);
                }
                held = Button.Up;
            }
            var current = Target(owner);
            if (captured == Surface.World && current.Surface != Surface.World)
                current = new(Surface.World, lastWorld);
            // A release can be the first frame beyond the jitter window.
            // Keep the last held threshold for that frame so a stationary
            // selection cannot become a drag just because time advanced.
            float slop = held == Button.Up && captured == Surface.World && !orderPress
                ? heldSlop : Slop(captured);
            // A/X orders keep a wide threshold: pointer drift while held stays a click at the press
            // point (Joe 2026-12-15, queued orders drifted 100 px); only a big sweep starts a right drag.
            if (orderPress && captured == Surface.World) slop = Math.Max(slop, orderSlop);
            heldSlop = slop;
            if (captured == Surface.World) downPixel = Current(downPixel, downWorld);
            if (!dragging && captured != Surface.Hotkey && slop > 0)
            {
                dragging = Vector2.DistanceSquared(current.Pixel, downPixel) > slop * slop;
                if (!dragging) current = current with { Pixel = downPixel, World = downWorld };
            }
            if (captured == Surface.World) lastWorld = current.Pixel;
            return new(owner, current, held, 0, Shift: shifted && held != Button.Up,
                DragStart: !orderPress && dragging && captured == Surface.World ? downWorld : null,
                WorldTap: held == Button.Up && !orderPress && !shifted && !dragging &&
                    captured == Surface.World && slop > 0 && Target(owner).Surface == Surface.World &&
                    !current.Occluded ? downWorld : null);
        }
        // Defer A/X until release or intentional motion so the other hand
        // can still claim it as Shift without sending a stray order.
        int pressed = primary & ~priorPrimary;
        int right = 0;
        bool chord = false, beginDrag = false;
        if (pendingTap != 0)
        {
            int side = pendingTap == 1 ? 0 : 1;
            if ((armedHands & pendingTap) == 0 || Target(side).Surface != tapSurface)
                pendingTap = 0;
            else if ((primary & pendingTap) == 0)
            {
                if (down == 0 && pressed == 0) right = pendingTap;
                pendingTap = 0;
            }
            else if (triggers == 0 && pressed == 0 && tapSurface is Surface.World or Surface.Ui &&
                Vector2.Distance(Target(side).Pixel, tapPixel = Current(tapPixel, tapWorld)) >
                (tapSurface == Surface.World ? Math.Max(Slop(tapSurface), orderSlop) : Slop(tapSurface)))
            {
                beginDrag = true;
                right = pendingTap;
                pendingTap = 0;
            }
        }
        if (down != 0 || triggers != 0) pendingTap = 0;
        else if (pressed != 0)
        {
            pendingTap = 0;
            if (pressed != 3)
            {
                int side = pressed == 1 ? 0 : 1;
                chord = (primary & ~pressed) != 0;
                if (chord) right = pressed;
                else
                {
                    pendingTap = pressed;
                    pressedAt = now;
                    tapSurface = Target(side).Surface;
                    tapPixel = Target(side).Pixel;
                    tapWorld = tapSurface == Surface.World ? Target(side).World : null;
                }
            }
        }
        down |= right;
        if (!Available(owner)) owner = Available(preferred) ? preferred : Available(1 - preferred) ? 1 - preferred : -1;
        if (dl > motion && dl > dr && Available(0)) owner = 0;
        if (dr > motion && dr > dl && Available(1)) owner = 1;
        if ((down & (1 << preferred)) != 0 && Available(preferred)) owner = preferred;
        else if ((down & (1 << (1 - preferred))) != 0 && Available(1 - preferred)) owner = 1 - preferred;
        bool resumed = resume >= 0 && down == 0 && pressed == 0 && f.Battle &&
            f.Selected == capturedSelection && Available(resume) && Target(resume).Surface == Surface.World &&
            (retryOrder ? triggers == 0 : (triggers & (1 << resume)) != 0);
        if (resumed)
        {
            owner = resume;
            down |= 1 << owner;
            if (retryOrder) right = down;
        }
        if (owner < 0) return new(-1, default, Button.Up, 0);
        var hit = Target(owner);
        if ((down & (1 << owner)) != 0 && (hit.Surface == Surface.Ui || f.Battle))
        {
            if (!resumed) shifted = (primary & (1 << (1-owner))) != 0;
            if (right != 0 && !chord && !resumed && hit.Surface is Surface.Ui or Surface.World)
                hit = hit with { Pixel = Current(tapPixel, tapWorld), World = tapWorld };
            // An occluded world press pans the native camera to the laser point and retries
            // once, like an off-screen one; the retry goes through whatever it sees then.
            if (hit.Surface == Surface.Blocked || (hit.Occluded && !resumed))
            {
                retry = owner;
                retryOrder = right != 0;
                capturedSelection = f.Selected;
                return new(owner, hit, Button.Up, 0, Focus: true);
            }
            captured = hit.Surface;
            downPixel = lastWorld = hit.Pixel;
            downWorld = captured == Surface.World ? hit.World : null;
            pressedAt = now;
            heldSlop = Slop(captured);
            dragging = beginDrag;
            if (captured is Surface.Guide or Surface.ResetUI or Surface.Hotkey)
                shifted = false;
            if (right != 0 && captured is (Surface.Guide or Surface.ResetUI or Surface.Hotkey))
                return new(owner, hit, Button.Up, 0);
            if (captured is Surface.Guide or Surface.ResetUI)
            {
                resetSent = false;
                held = Button.Guide;
            }
            else if (captured == Surface.Hotkey)
            {
                slot = hit.Slot;
                capturedSelection = f.Selected;
                capturedStamp = f.SelectionStamp;
                pressedAt = now;
                pending = GroupBar.Tap(slot, f.Groups);
                held = Button.Hotkey;
            }
            else
            {
                held = right != 0 ? Button.Order : Button.Select;
            }
        }
        return new(owner, hit, held, 0, Shift: shifted && held != Button.Up, Pending: pendingTap != 0);
    }
}
