using System.Text;

namespace DawnOfWar4Vr.XrStereo;

// OpenXR 1.0, x64. One action set, separate subaction paths per hand.
internal unsafe sealed class XrHands
{
    internal struct SetInfo { public int Type; public IntPtr Next; public fixed byte Name[64], Label[128]; public uint Priority; }
    internal struct ActionInfo
    {
        public int Type; public IntPtr Next; public fixed byte Name[64]; public int Kind;
        public uint Count; public ulong* Hands; public fixed byte Label[128];
    }
    internal struct Binding { public ulong Action, Path; }
    internal struct ListInfo { public int Type; public IntPtr Next; public uint Count; public void* Items; }
    internal struct Suggestions { public int Type; public IntPtr Next; public ulong Profile; public uint Count; public Binding* Items; }
    internal struct SpaceInfo { public int Type; public IntPtr Next; public ulong Action, Hand; public XrPosef Pose; }
    internal struct Location { public int Type; public IntPtr Next; public ulong Flags; public XrPosef Pose; }
    internal struct Query { public int Type; public IntPtr Next; public ulong Action, Hand; }
    internal struct Value { public int Type; public IntPtr Next; public float Float; public uint Changed; public long Time; public uint Active; }
    internal readonly record struct Sample(bool Valid, XrPosef Aim, XrPosef GripPose, float Trigger, float Grip, float Reset = 0, float Confirm = 0, System.Numerics.Vector2 Stick = default, float Pause = 0, bool PromptActive = false, bool InactiveGrip = false);

    readonly ulong session, set, trigger, squeeze, reset, confirm, axisX, axisY, pause;
    readonly ulong[] hands, aims = new ulong[2], grips = new ulong[2];
    readonly delegate* unmanaged<ulong, ListInfo*, int> sync;
    readonly delegate* unmanaged<ulong, Query*, Value*, int> read;
    readonly delegate* unmanaged<ulong, ulong, long, Location*, int> locate;

    static void Name(string name, byte* target)
    {
        Encoding.ASCII.GetBytes(name + "\0", new Span<byte>(target, 64));
    }

    public XrHands(OpenXr xr, ulong instance, ulong session, Action<string> log)
    {
        this.session = session;
        IntPtr Proc(string name) => xr.Proc(instance, name);
        var path = (delegate* unmanaged<ulong, byte*, ulong*, int>)Proc("xrStringToPath");
        var createSet = (delegate* unmanaged<ulong, SetInfo*, ulong*, int>)Proc("xrCreateActionSet");
        var create = (delegate* unmanaged<ulong, ActionInfo*, ulong*, int>)Proc("xrCreateAction");
        var suggest = (delegate* unmanaged<ulong, Suggestions*, int>)Proc("xrSuggestInteractionProfileBindings");
        var attach = (delegate* unmanaged<ulong, ListInfo*, int>)Proc("xrAttachSessionActionSets");
        var space = (delegate* unmanaged<ulong, SpaceInfo*, ulong*, int>)Proc("xrCreateActionSpace");
        sync = (delegate* unmanaged<ulong, ListInfo*, int>)Proc("xrSyncActions");
        read = (delegate* unmanaged<ulong, Query*, Value*, int>)Proc("xrGetActionStateFloat");
        locate = (delegate* unmanaged<ulong, ulong, long, Location*, int>)Proc("xrLocateSpace");

        ulong Path(string name)
        {
            ulong result;
            fixed (byte* bytes = Encoding.ASCII.GetBytes(name + "\0"))
                OpenXr.Check(path(instance, bytes, &result), name);
            return result;
        }
        var info = new SetInfo { Type = 28 };
        Name("tabletop", info.Name);
        Name("Tabletop", info.Label);
        ulong handle;
        OpenXr.Check(createSet(instance, &info, &handle), "xrCreateActionSet");
        set = handle;
        var roots = new[] { "/user/hand/left", "/user/hand/right" };
        hands = new[] { Path(roots[0]), Path(roots[1]) };
        ulong Create(string name, int type)
        {
            fixed (ulong* sub = hands)
            {
                var action = new ActionInfo { Type = 29, Kind = type, Count = 2, Hands = sub };
                Name(name, action.Name);
                Name(name, action.Label);
                ulong result;
                OpenXr.Check(create(set, &action, &result), name);
                return result;
            }
        }
        ulong aim = Create("point", 4), grip = Create("hand", 4);
        trigger = Create("select", 2);
        squeeze = Create("grab", 2);
        reset = Create("recenter", 2);
        confirm = Create("continue", 2);
        axisX = Create("move_x", 2);
        axisY = Create("move_y", 2);
        pause = Create("pause", 2);
        var bindings = stackalloc Binding[17];
        int accepted = 0;
        foreach (var profile in new[] { "oculus/touch_controller", "valve/index_controller",
                                       "htc/vive_controller", "microsoft/motion_controller" })
        {
            bool hasStick = !profile.StartsWith("htc/");
            string button = profile.StartsWith("htc/") || profile.StartsWith("microsoft/") ? "click" : "value";
            for (int i = 0; i < 2; i++)
            {
                string root = roots[i] + "/input/";
                bindings[4*i] = new() { Action = aim, Path = Path(root + "aim/pose") };
                bindings[4*i+1] = new() { Action = grip, Path = Path(root + "grip/pose") };
                bindings[4*i+2] = new() { Action = trigger, Path = Path(root + "trigger/value") };
                bindings[4*i+3] = new() { Action = squeeze, Path = Path(root + "squeeze/" + button) };
                bool touchLeft = profile.StartsWith("oculus/") && i == 0;
                string secondary = profile.StartsWith("htc/") ? "trackpad" :
                    profile.StartsWith("microsoft/") ? "thumbstick" : touchLeft ? "y" : "b";
                string primary = button == "click" ? "menu" : touchLeft ? "x" : "a";
                bindings[8+i] = new() { Action = reset, Path = Path(root + secondary + "/click") };
                bindings[10+i] = new() { Action = confirm, Path = Path(root + primary + "/click") };
                if (hasStick)
                {
                    bindings[12+i] = new() { Action = axisX, Path = Path(root + "thumbstick/x") };
                    bindings[14+i] = new() { Action = axisY, Path = Path(root + "thumbstick/y") };
                }
            }
            bool canPause = hasStick && !profile.StartsWith("microsoft/");
            if (canPause) bindings[16] = new() { Action = pause, Path = Path(roots[1] + "/input/thumbstick/click") };
            var request = new Suggestions { Type = 51, Profile = Path("/interaction_profiles/" + profile), Count = canPause ? 17u : hasStick ? 16u : 12u, Items = bindings };
            int code = suggest(instance, &request);
            log($"Motion profile {profile} result={code}");
            if (code == 0) accepted++;
        }
        if (accepted == 0) throw new InvalidOperationException("No motion profile accepted.");
        var sets = new ListInfo { Type = 60, Count = 1, Items = &handle };
        OpenXr.Check(attach(session, &sets), "xrAttachSessionActionSets");
        ulong Space(ulong action, int i)
        {
            var desc = new SpaceInfo { Type = 38, Action = action, Hand = hands[i], Pose = XrPosef.Identity };
            ulong result;
            OpenXr.Check(space(session, &desc, &result), "xrCreateActionSpace");
            return result;
        }
        for (int i = 0; i < 2; i++) { aims[i] = Space(aim, i); grips[i] = Space(grip, i); }
    }

    public bool Sync()
    {
        var active = new Binding { Action = set }; // XrActiveActionSet, both subactions
        var request = new ListInfo { Type = 61, Count = 1, Items = &active };
        return OpenXr.Check(sync(session, &request), "xrSyncActions") == 0;
    }

    public Sample Get(int i, ulong space, long time, bool prompt)
    {
        Value Read(ulong action)
        {
            var q = new Query { Type = 58, Action = action, Hand = hands[i] };
            var v = new Value { Type = 24 };
            OpenXr.Check(read(session, &q, &v), "xrGetActionStateFloat");
            return v;
        }
        var a = new Location { Type = 42 };
        var g = new Location { Type = 42 };
        bool aimTracked = locate(aims[i], space, time, &a) == 0 && (a.Flags & 15) == 15;
        bool gripTracked = locate(grips[i], space, time, &g) == 0 && (g.Flags & 15) == 15;
        if (!aimTracked && !prompt) return default;
        var t = Read(trigger);
        var c = Read(confirm);
        var s = Read(squeeze);
        var b = Read(reset);
        var x = Read(axisX);
        var y = Read(axisY);
        var p = i == 1 ? Read(pause) : default;
        return BuildSample(aimTracked, gripTracked, a.Pose, g.Pose, prompt, t, c, s, b, x, y, p);
    }

    // Do not invalidate pointing/clicking when squeeze/value is inactive or grip pose lags behind aim.
    internal static Sample BuildSample(bool aimTracked, bool gripTracked, XrPosef aimPose, XrPosef gripPose,
        bool prompt, Value t, Value c, Value s, Value b, Value x, Value y, Value p)
    {
        if (!aimTracked && !prompt) return default;
        // A resting controller can report buttons before poses track.
        if (prompt && (!aimTracked || t.Active == 0))
            return new(false, default, default, t.Active != 0 ? t.Float : 0, 0,
                Confirm: c.Active != 0 ? c.Float : 0, PromptActive: t.Active != 0 || c.Active != 0);
        return new(aimTracked && t.Active != 0, aimPose, gripTracked ? gripPose : aimPose,
            t.Float, s.Active != 0 ? s.Float : 0,
            b.Active != 0 ? b.Float : 0, c.Active != 0 ? c.Float : 0,
            new(x.Active != 0 ? x.Float : 0, y.Active != 0 ? y.Float : 0),
            p.Active != 0 ? p.Float : 0, InactiveGrip: t.Active != 0 && s.Active == 0);
    }
}
