using System.Numerics;
using System.Runtime.InteropServices;
using DawnOfWar4Vr.XrStereo;

int checks = 0;
void Check(bool pass, string message)
{
    if (!pass) throw new Exception(message);
    checks++;
}

// A native miss should only be rescued inside one nearby formation.
{
    var tap = new SquadTap(Vector2.Zero, 3);
    tap.Consider(4, new Vector2[] { new(-2, 0), new(2, 0) });
    Check(tap.Choice == 4, "tap between two squad members");
    tap.Consider(3, new Vector2[] { new(-.1f, 0), new(1, 0), new(2, 1) });
    Check(tap.Choice == 4, "nearest collective centre beats the closest model");
    tap.Consider(2, new Vector2[] { new(0, -1), new(0, 1) });
    Check(tap.Choice == 2, "equal centre has a stable tie break");
    var empty = new SquadTap(Vector2.Zero, 3);
    empty.Consider(1, new Vector2[] { new(-5, 0), new(5, 0) });
    empty.Consider(2, new Vector2[] { new(-1, 0), new(-2, 1) });
    empty.Consider(3, new Vector2[] { new(1, 0) });
    Check(empty.Choice == null, "scattered, outside and different squads leave empty ground clear");
    var off = new SquadTap(Vector2.Zero, 0);
    off.Consider(1, new Vector2[] { new(-1, 0), new(1, 0) });
    Check(off.Choice == null, "zero disables assistance");
}

// cg09: a writer holding the config at poll time must not end stereo.
{
    var path = Path.GetTempFileName();
    try
    {
        DateTime stamp = default, initial = new(2026,12,13), next = initial.AddSeconds(1);
        int loads = 0;
        void Reload() { File.ReadAllLines(path); loads++; }
        Check(!LiveConfig.Poll(ref stamp, initial, Reload), "initial config already loaded");
        using (File.Open(path,FileMode.Open,FileAccess.Write,FileShare.None))
            Check(!LiveConfig.Poll(ref stamp,next,Reload) && stamp==initial, "writer overlap defers without consuming the timestamp");
        Check(LiveConfig.Poll(ref stamp,next,Reload) && stamp==next && loads==1, "retry when writer closes");
        Check(!LiveConfig.Poll(ref stamp,next,Reload) && loads==1, "no duplicate reload");
        try {
            LiveConfig.Poll(ref stamp,next.AddSeconds(1),()=>throw new IOException("unrelated"));
            Check(false,"unexpected I/O must propagate");
        } catch (IOException ex) { Check(ex.Message=="unrelated", "preserve unexpected error"); }
    }
    finally { File.Delete(path); }
}

void Layout<T>(int size) => Check(Marshal.SizeOf<T>() == size, typeof(T).Name);
Layout<XrHands.SetInfo>(216);
Layout<XrHands.ActionInfo>(224);
Layout<XrHands.SpaceInfo>(64);
Layout<XrHands.ListInfo>(32);
Layout<XrHands.Suggestions>(40);
Layout<XrHands.Query>(32);
Layout<XrHands.Value>(40);
Layout<XrHands.Location>(56);

Check(GameBuild.Identify(GameBuild.Dec18, GameBuild.Dec18Player, GameBuild.Dec18Metadata) == 27447005,
    "matched 18 December update");
Check(GameBuild.Identify(GameBuild.Current, GameBuild.CurrentPlayer, GameBuild.Dec18Metadata) == 0 &&
    GameBuild.Identify(GameBuild.Dec18, GameBuild.Dec18Player, GameBuild.CurrentMetadata) == 0 &&
    GameBuild.Identify(GameBuild.Previous, GameBuild.PreviousPlayer, GameBuild.Dec18Metadata) == 0,
    "refuse mixed December copies");
Check(GameBuild.SupportsSquads(27447005) && GameBuild.SupportsSquads(27288060) &&
    !GameBuild.SupportsSquads(0) && !GameBuild.SupportsSquads(27209568), "squad API available only on verified builds");
Check(GameBuild.Identify(GameBuild.Current, GameBuild.CurrentPlayer, GameBuild.CurrentMetadata) == 27288060, "matched update");
Check(GameBuild.Identify(GameBuild.Previous, GameBuild.PreviousPlayer, GameBuild.CurrentMetadata) == 0, "mixed old copy and new metadata");
Check(GameBuild.Identify(GameBuild.Current, GameBuild.PreviousPlayer, GameBuild.CurrentMetadata) == 0, "wrong player");
Check(GameBuild.Identify("unknown", GameBuild.CurrentPlayer, GameBuild.CurrentMetadata) == 0, "unknown assembly");
Check(GameBuild.Identify(GameBuild.Current, GameBuild.CurrentPlayer, "changed") == 0, "changed metadata");
var router = new PointerRouter();
var a = new Vector2(12, 34);
var b = new Vector2(80, 45);
Check(InputReadiness.View(true,true,false,15)==InputGate.ProbeIdle, "inactive probe is not focus loss");
Check(InputReadiness.View(true,false,false,3)==InputGate.Tracking, "missing tracked pose while focused");
Check(InputReadiness.View(false,true,true,15)==InputGate.XrFocus, "XR focus takes priority");
Check(InputReadiness.View(true,true,true,0)==InputGate.Unknown, "active probe supplies pose");
Check(InputReadiness.View(true,false,false,15)==InputGate.Unknown, "tracked hands may proceed");
foreach (var (expected, xr, desktop, hud, pointer, sync) in new[] {
    (InputGate.XrFocus,false,true,true,true,true),
    (InputGate.WindowFocus,true,false,true,true,true),
    (InputGate.Hud,true,true,false,true,true),
    (InputGate.Pointer,true,true,true,false,true),
    (InputGate.Sync,true,true,true,true,false)
})
{
    var gated = new PointerRouter();
    Cursor InputFrame(bool on, float trigger)
    {
        var gate = InputReadiness.Check(on || xr, on || desktop, on || hud, on || pointer, false, on || sync);
        if (gate != InputGate.Hands)
        {
            Check(gate == expected, $"blocked at {expected}");
            gated.Cancel();
            return default;
        }
        return gated.Step(new(default,new(true,default,Vector3.UnitZ,trigger,0),default,
            new(Surface.World,a),null,true,91),.65f,.35f,.01f,1);
    }
    InputFrame(true,0);
    Check(InputFrame(true,1).Button == Button.Select, "press before loss");
    InputFrame(false,1);
    Check(InputFrame(true,1).Button == Button.Up, $"held on return from {expected}");
    Check(InputFrame(true,0).Button == Button.Up && InputFrame(true,1).Button == Button.Select,
        $"first deliberate press after {expected}");
}
Check(InputReadiness.Check(true,true,true,true,true,false)==InputGate.Probe,"probe bypasses sync");
Check(InputReadiness.Check(true,true,false,true,true,false)==InputGate.Hud,"probe must wait for captured HUD");

Cursor Step(float trigger = 0, int? selection = null, Surface target = Surface.World,
    bool tracked = true, float other = 0, float grip = 0, long context = 1, bool battle = true,
    bool drag = false, float primary = 0, float modifier = 0, bool occluded = false)
{
    Hand hand = new(tracked, default, Vector3.UnitZ, trigger, grip, primary);
    Hand left = new(true, default, Vector3.UnitZ, other, 0, modifier);
    return router.Step(new(left, hand, new(Surface.World, a), new(target, drag ? b : a, Occluded: occluded),
        selection, battle, context), .65f, .35f, .01f, 1);
}

Check(Step(1).Button == Button.Up, "held on entry");
router.Cancel(); // fresh focus with both hands neutral
Check(Step().Owner == 1, "hover preference");
Check(Step(.64f).Button == Button.Up, "brush");
Check(Step(.7f).Button == Button.Select, "select");
var drag = Step(.5f, other:1, drag:true);
Check(drag.Owner == 1 && drag.Button == Button.Select && drag.Hit.Pixel == b, "drag ownership and hysteresis");
Check(Step().Button == Button.Up, "release");
Check(Step(1).Button == Button.Select, "empty click cannot arm order");
Step();
Check(Step(0, 17, Surface.Ui).Button == Button.Up, "hover without click");
Check(Step(1, 17, Surface.Ui).Button == Button.Select, "command card always left");
Step(0, 17, Surface.Ui);
Check(Step(1, 17).Button == Button.Select, "trigger stays primary after selection");
Check(Step(.9f, 17).Button == Button.Select, "drag remains left");
Step(0, 17);
foreach (var surface in new[] { Surface.World, Surface.World, Surface.Ui })
{
    Check(Step(0,17,surface,primary:1).Button == Button.Up, "defer right click");
    Check(Step(0,17,surface) is { Owner:1, Button:Button.Order, Shift:false }, "explicit repeatable right click");
    Check(Step(0,17,surface).Button == Button.Up, "one pulse");
}
Step(modifier:1);
Check(Step(1,modifier:1) is { Button:Button.Select, Shift:true }, "add to selection");
Check(Step(modifier:1) is { Button:Button.Up, Shift:false }, "release selection");
Check(Step(primary:1,modifier:1) is { Owner:1, Button:Button.Order, Shift:true }, "queue order");
Step(modifier:1);
Check(Step().Button == Button.Up, "modifier does not order on release");
Step(primary:1);
Check(Step(tracked:false).Button == Button.Up && Step(primary:1).Button == Button.Up &&
    Step().Button == Button.Up, "lost tracking cancels tap");
Step(primary:1);
Step(primary:1,grip:1);
Step(primary:1);
Check(Step().Button == Button.Up, "grip cancels order");
Step(primary:1);
Check(Step(target:Surface.Ui).Button == Button.Up, "do not cross surfaces");
Step(primary:1);
Check(Step(context:3).Button == Button.Up, "no order across context change");
Step();
Check(Step(1,target:Surface.Guide).Button == Button.Guide &&
    Step(target:Surface.Guide).ToggleGuide && !Step(target:Surface.Guide).ToggleGuide, "toggle once on release");
Step(1,target:Surface.Guide);
Check(!Step().ToggleGuide, "leaving guide cancels");
var rect = new GuideRect(.32f,.2f,false);
Check(rect.Contains(rect.Centre) && !rect.Contains(new(0,.19f)) && !rect.Contains(new(.17f,.24f)), "guide bounds");
Step(target:Surface.Guide,primary:1);
Check(Step(target:Surface.Guide) is { Button:Button.Up, ToggleGuide:false }, "guide absorbs right clicks");
Step(modifier:1);
Check(Step() is { Button:Button.Order, Owner:0 }, "left hand right click");
Step();
Step(modifier:1);
Check(Step(1,modifier:1) is { Button:Button.Select, Shift:true } &&
    Step(1,drag:true).Shift && Step() is { Shift:false, WorldTap:null }, "modifier locked to drag only");
Step(primary:1);
Check(Step(1,primary:1).Button == Button.Select && Step().Button == Button.Up &&
    Step().Button == Button.Up, "same-hand trigger wins without trailing tap");
Step(0, 18);
Check(Step(1, 18).Button == Button.Select, "another selection");
Check(Step(1, 18, tracked:false).Button == Button.Up, "tracking lost");
Check(Step(1, 18).Button == Button.Up, "tracking restored held");
Step();
Check(Step(1).Button == Button.Select, "deselection");
Check(Step(1, target:Surface.Ui) is { Button:Button.Select, Hit.Surface:Surface.World }, "world capture across UI");
Check(Step(1, target:Surface.Blocked).Button == Button.Select, "hold through blocked projection");
Check(Step(1, target:Surface.None).Button == Button.Select, "hold through terrain gap");
Check(Step(1, drag:true).Hit.Pixel == b, "resume after gap");
Step();
Check(Step(other:1).Owner == 0, "left trigger takes cursor");
Check(Step(other:1, grip:1).Grips == 2, "grip takes priority");
Check(Step(other:1).Button == Button.Up, "held after grip");
Step();
Check(Step(1).Button == Button.Select, "rearmed");
router.Cancel();
Check(Step(1).Button == Button.Up, "focus restored held");
Step();
Check(Step(1, 84).Button == Button.Select, "external selection");
Check(Step(1, 84, Surface.Ui, context:2, battle:false).Button == Button.Up, "pause mid-order");
Step(context:2, battle:false);
Check(Step(1, context:2, battle:false).Button == Button.Up, "menu cannot target world");
Step(context:2, battle:false);
Check(Step(1, target:Surface.Ui, context:2, battle:false).Button == Button.Select, "pause menu button");

Step(context:2, battle:false);
Check(Step(1, target:Surface.None).Button == Button.Up, "trigger started off table");
Check(Step(1).Button == Button.Up, "entering the table held cannot click");
Step();
Check(Step(1, other:1).Owner == 1, "one owner for simultaneous clicks");
Step();
Check(Step(1, grip:1).Grips == 2 && Step(1, grip:1).Button == Button.Up, "no simultaneous grip and trigger");
Step();
Step(0, 42);
Check(Step(1, selection:null).Button == Button.Select, "losing selection disarms right click");
Step();
Check(Step(.65f).Button == Button.Select, "exact activation threshold");
Check(Step(.35f).Button == Button.Up, "exact release threshold");

// UI reset must consume the gesture even when abandoned.
{
    var uiReset = new PointerRouter();
    Cursor HoldUI(float now, float pressure=1, Surface target=Surface.ResetUI, bool valid=true) =>
        uiReset.Step(new(default,new(valid,default,Vector3.UnitZ,pressure,0),default,
            new(target,default),null,true,7),.65f,.35f,.01f,1,now:now,resetSeconds:2);
    HoldUI(0,0);
    Check(HoldUI(1).Button==Button.Guide, "reset button consumes press without selecting");
    Check(!HoldUI(2).ResetUI && uiReset.ResetProgress == .5f, "visible reset progress");
    Check(!HoldUI(2.9f,0).ResetUI && uiReset.ResetProgress == 0, "early release cancels reset");
    HoldUI(3);
    Check(HoldUI(4,target:Surface.World).Button == Button.Up && !HoldUI(6).ResetUI, "leaving reset cancels");
    HoldUI(7,0);
    HoldUI(8);
    Check(!HoldUI(10,valid:false).ResetUI && !HoldUI(11).ResetUI, "tracking loss cancels reset");
    HoldUI(12,0);
    HoldUI(13);
    Check(HoldUI(15).ResetUI && !HoldUI(16).ResetUI && !HoldUI(17,0).ToggleGuide, "complete exactly once");
}

// A hotkey press only commits on release over the same slot.
var bar = new GroupBar(.09f, .014f, .49f);
var guideTab = GuideRect.Place(false, 1.24f, .022f, new(1.26f,.24f), bar);
Check(guideTab.Centre.X < 0 && guideTab.Contains(guideTab.Centre) &&
    !guideTab.Contains(new(0,-.16f)) && guideTab.Bottom + guideTab.Height < -.12f &&
    !guideTab.Contains(new(0,.59f)), "collapsed guide clears unit drag, roster and grip tab");
var guideCard = GuideRect.Place(true,1.24f,.022f,new(1.26f,.24f),bar);
foreach(float zoom in new[]{.5f,1f,2f})
{
    var row = new Shortcuts(.14f*zoom,.022f*zoom,new Vector2(1.26f,.24f)*zoom);
    for (int i = GroupBar.Army; i <= GroupBar.Alert; i++)
    {
        var point = row.Centre(i);
        Check(row.Pick(point)==i && point.X > row.Width/2 && point.Y < -.12f*zoom, "shortcuts stay under right roster");
        Check(row.Pick(point + new Vector2(row.Width*.52f,0)) == 0, "shortcut gap");
        Check((row with { Width=0 }).Pick(point) == 0, "hidden buttons do not intercept");
    }
}
Check(guideCard.Contains(guideCard.Centre) && !guideCard.Contains(bar.Centre(3)), "open guide clears group row");
for (int i = 1; i <= GroupBar.Count; i++) Check(bar.Pick(bar.Centre(i)) == i, "button centres");
Check(bar.Pick((bar.Centre(1)+bar.Centre(2))/2) == 0, "gap");
Check(bar.Pick(new(0,0)) == 0, "HUD below buttons");
Cursor Slot(int id, float value, int? selected = 17, int mask = 2, bool left = false, float now = 0, int stamp = 0)
{
    var h = new Hand(true, default, Vector3.UnitZ, value, 0);
    var hit = new Hit(Surface.Hotkey, default, id);
    return router.Step(new(left ? h : default, left ? default : h, hit, hit,
        selected, true, 1, mask, stamp), .65f, .35f, .01f, 1, now:now, saveSeconds:.75f);
}
router.Cancel();
Step();
Step(1);
Step();
Step(0,17);
Check(Slot(1,1).Button == Button.Hotkey, "button captures before world order");
Check(Slot(1,1).Action == GroupAction.None, "holding never repeats");
Check(Slot(1,0).Action == GroupAction.Recall, "fresh Keep selection must not overwrite defenders");
Step(0,17,primary:1);
Check(Step(0,17).Button == Button.Order, "explicit order after assigning");
Step(0,17);
Slot(1,1);
Check(Slot(1,0).Action == GroupAction.Recall, "recall with no fresh selection");
Check(Step(1,17).Button == Button.Select, "same group recall keeps trigger primary");
Step(0,17);
Step(0,17,primary:1);
Step(0,17);
Step(0,17);
Slot(3,1);
Check(Slot(3,0).Action == GroupAction.None, "empty tap never assigns");
foreach(int id in new[]{1,3}) {
    Slot(id,1,now:1);
    Check(Slot(id,1,now:1.375f).Action == GroupAction.None && router.SaveProgress == .5f, "hold preview");
    Check(Slot(id,0,now:1.75f).Action == GroupAction.Save && Slot(id,0,now:2).Action == GroupAction.None, "release assigns once");
}
Slot(1,1);
Check(Slot(1,0,now:2,stamp:2).Action == GroupAction.None, "member change cancels hold even with same leader");
foreach(var (id,expected) in new[]{(6,GroupAction.Army),(7,GroupAction.Base),(8,GroupAction.Alert)}) {
    Slot(id,1);
    Check(Slot(id,0,now:2).Action == expected, "shortcut never saves");
}
Slot(1,1);
Check(Slot(2,0).Action == GroupAction.None, "drag to another button cancels");
Slot(1,1);
Check(Step(1,17).Button == Button.Up, "leave slot without world input");
Check(Step(0,17).Action == GroupAction.None, "no release action on world");
Slot(3,1);
Check(Slot(3,0,18).Action == GroupAction.None, "changing selection cancels");
Slot(1,1);
router.Cancel();
Check(Slot(1,1).Button == Button.Up && Slot(1,0).Action == GroupAction.None, "tracking restored held");
Slot(2,1,null);
Check(Slot(2,0,null).Action == GroupAction.None, "empty plus no selection does nothing");
Slot(1,0,null,left:true);
Slot(1,1,null,left:true);
Check(Slot(1,0,null,left:true).Action == GroupAction.Recall, "left hand recall");
var table = new Table();
var quick = new Shortcuts(.20f,.015f,new(1.2f,.24f));
for (int id = GroupBar.Army; id <= GroupBar.Alert; id++)
    Check(quick.Pick(quick.Centre(id)) == id, "shortcut pick matches drawing");
Check(quick.Pick((quick.Centre(6)+quick.Centre(7))/2)==0, "space between shortcut buttons");
var jump = new Table();
jump.Snap(default, Vector3.UnitY,1);
jump.Translate(Vector3.One);
var prevTurn = jump.Rotation;
jump.Jump();
Check(jump.Offset==Vector3.Zero && jump.Rotation==prevTurn, "focus removes manual drift");
var x = Vector3.UnitX;
var z = Vector3.UnitZ;
void Move(int grips, Vector3 l, Vector3 r) => table.Move(grips, l, r, Vector3.UnitY, .1f, .25f, 4);
void Same(Vector3 v, Vector3 w, string message) => Check(Vector3.Distance(v,w) < .0001f, message);
Move(1, x, default);
Move(1, x + z, default);
Same(table.Map(x + z), x, "one-hand drag");
Move(3, -x + z, x + z);
Same(table.Map(x + z), x, "second grip no jump");
Move(3, -2*z, 2*z);
Same(table.Map(2*z), x, "spread and quarter turn right anchor");
Same(table.Map(-2*z), -x, "spread and quarter turn left anchor");
Check(Math.Abs(table.Scale - .5f) < .0001, "spreading enlarges world");
Move(2, default, 2*z);
Same(table.Map(2*z), x, "release one without jump");
Move(2, default, z);
Same(table.Map(z), x, "remaining hand keeps control");
Move(0, default, default);
Move(3, default, default);
Move(3, -x, x);
Check(table.Scale == .5f, "coincident hands");
Move(3, -100*x, 100*x);
Check(table.Scale == .25f, "scale clamp");
Move(3, -x, x);
Check(table.Scale == 4, "inverse clamp");

Check(Panel.Intersect(-z, z + .5f*x + .25f*Vector3.UnitY, new(2,1), out var uv, out var length)
    && uv == new Vector2(.75f,.75f) && length == 1, "panel coordinates bottom left");
Check(!Panel.Intersect(-z, x, new(2,1), out _, out _), "parallel");
Check(!Panel.Intersect(-z, -z, new(2,1), out _, out _), "behind");
Check(!Panel.Intersect(-z, 2*x + z, new(2,1), out _, out _), "outside panel");
{
    var baseSize = new Vector2(1.5f, .84375f);
    var menuSize = Panel.DisplaySize(baseSize, true, Panel.DefaultMenuScale);
    Check(menuSize == new Vector2(2.25f, 1.265625f), "pregame width and height increase by half");
    Check(Panel.DisplaySize(baseSize, false, Panel.DefaultMenuScale) == baseSize, "battle keeps its size");
    Check(Panel.DisplaySize(baseSize, true, 1) == baseSize, "original menu scale");
    Check(Panel.DisplaySize(new(1.6f, 1.2f), true, 2) == new Vector2(3.2f, 2.4f), "custom menu aspect and scale");
    foreach (float invalid in new[] { 0, -1, float.NaN, float.PositiveInfinity })
        Check(Panel.DisplaySize(baseSize, true, invalid) == menuSize, "invalid scale keeps menus usable");
    foreach (float handX in new[] { -.16f, .16f })
    {
        var origin = new Vector3(handX, -.08f, -1.12f);
        foreach (var targetUv in new[] { new Vector2(.03f, .06f), new Vector2(.5f), new Vector2(.97f, .94f) })
        {
            var point = new Vector3((targetUv - new Vector2(.5f)) * menuSize, 0);
            Check(Panel.Intersect(origin, Vector3.Normalize(point - origin), menuSize, out var hitUv, out _)
                && Vector2.Distance(hitUv, targetUv) < 1e-5f, "both lasers reach enlarged menu edges and centre");
        }
    }
}
// Aiming at a soldier's feet through successive real-sized spreads.
var ground = new Vector3(.3f, 0, 1.8f);
var up = Vector3.Normalize(new Vector3(0, 1, -1));
var close = new Table();
void Spread(float start, float end)
{
    foreach (float w in new[] { start, end })
        close.Move(3, -w*x, w*x, up, .09f, .04f, 4, new Approach(ground, 1.65f, 3));
    close.Release();
}
Spread(.06f, .3f);
Check(Math.Abs(close.Scale - .2f) < .0001f, "first spread below old floor");
Spread(.06f, .36f);
Check(Math.Abs(close.Scale - .04f) < .0001f, "soldier scale limit");
Same(Vector3.Transform(Vector3.UnitY, close.Rotation), up, "level horizon at eye height");
Same(close.Map(3*z - 1.65f*Vector3.UnitY), ground, "soldier feet in front");
var eye = close.Offset;
Spread(.06f, .36f);
Same(close.Offset, eye, "no drift against limit");
Spread(.3f, .06f);
Spread(.3f, .06f);
Same(close.Offset, default, "pinch back to overhead");
Same(Vector3.Transform(z, close.Rotation), z, "restore pitch");
var life = new Table();
var stance = new Approach(ground, 1.65f, 4);
void ChangeSpan(float w, Approach? target) =>
    life.Move(3, -w*x, w*x, up, .09f, .024f, 4, target);
ChangeSpan(.055f, stance);
ChangeSpan(.41f, stance);
life.Release();
var change = new Vector3(.1f, .3f, -.5f);
life.Rebase(change);
ChangeSpan(.054f, stance with { Target = ground - change });
ChangeSpan(.42f, stance);
life.Release();
Check(MathF.Abs(life.Scale * 50 - 1.2f) < 1e-5f, "default human zoom after two spreads");
Same(life.Map(4*z - 1.65f*Vector3.UnitY) + change, ground, "rebase keeps actual stance");
Same(life.Map(.064f*x) - life.Map(default), .064f * .024f * x, "eye separation uses the same scale");
ChangeSpan(.42f, null);
ChangeSpan(.06f, null);
life.Release();
ChangeSpan(.42f, null);
ChangeSpan(.06f, null);
Check(life.Scale > 1 && life.Level == 0, "can pinch out even when pointing at sky");
Same(Vector3.Transform(z, life.Rotation), z, "pinch out until pitched again");
var beforePan = table.Map(x);
var cameraShift = new Vector3(2, .3f, -1);
table.Rebase(cameraShift);
Same(table.Map(x) + cameraShift, beforePan, "native pan cannot move the table twice");

var probe = new HandProbe();
Check(probe.Start("panel click 0.5 1.077 0.5 1.077"), "script reaches group bar");
Check(!probe.Start("world click NaN 0 0 0") && !probe.Start("panel click 1 0 0 0"), "invalid probe rejected");
const string request = "world drag 0.2 0.4 0.8 0.6";
Check(probe.Start(request), "begin script");
var poses = Enumerable.Range(0, 16).Select(_ => probe.Next(4).Right).ToArray();
Check(poses[0].Trigger == 0 && poses[4].Trigger == 1 && poses[11].Trigger == 1 &&
    poses[12].Trigger == 0 && !probe.Running, "script down through drag then neutral");
Check(poses[4].Target == new Vector2(.2f,.4f) && poses[10].Target == new Vector2(.8f,.6f), "drag endpoints");
Check(!probe.Start(request), "no repeated click");
probe.Suspend(request);
Check(!probe.Start(request), "returning from yaw must not replay a click");
probe.Suspend("");
Check(probe.Start(request), "explicit clear rearms the probe");
Check(probe.Start("panel grab 0.5 0.5 0.6 0.7"), "grip script");
var grabs = Enumerable.Range(0, 16).Select(_ => probe.Next(4)).ToArray();
Check(grabs[4].Left.Grip == 0 && grabs[4].Right.Grip == 1 && grabs[7].Left.Grip == 1 &&
    grabs[11].Left.Grip == 0 && grabs[12].Right.Grip == 0, "grip transitions");
Check(Panel.Rows(true) == (1f, 0f) && Panel.Rows(false) == (0f, 1f), "flip only the D3D menu image");
Check(Panel.UseMenu(true, false, false), "front end without camera");
Check(Panel.UseMenu(true, true, false), "startup camera without gameplay HUD");
Check(Panel.UseMenu(true, true, true, true), "loading screen wins over the early battle HUD");
Check(!Panel.UseMenu(true, true, true), "gameplay owns stereo");
Check(!Panel.UseMenu(false, false, false), "menu disabled");
Check(!Panel.Current(5, 6, false, true) && !Panel.Current(5, 6, true, false),
    "discard previous context image");
Check(Panel.Current(5, 6, true, true) && !Panel.Current(5, 7, true, true), "only previous frame");
Check(Panel.Current(5, 7, false, false, maxAge: 2) && !Panel.Current(5, 8, false, false, maxAge: 2) &&
      !Panel.Current(5, 5, false, false, maxAge: 2), "throttled maxAge accepts exact skipped gap only");
// A texture from the preceding frame can still have the previous window size.
foreach (var (from, to) in new[] { ((2560,1440), (3840,2160)), ((3840,2160), (2560,1440)) })
{
    var recovery = new PointerRouter();
    Cursor Resize(int frame, (int,int) texture, (int,int) screen, float trigger)
    {
        if (!Panel.Current(frame-1, frame, false, false, texture, screen))
        {
            recovery.Cancel();
            return default;
        }
        return recovery.Step(new(default, new(true,default,Vector3.UnitZ,trigger,0),default,
            new(Surface.World,a),null,true,91), .65f,.35f,.01f,1);
    }
    Resize(1,from,from,0);
    Check(Resize(2,from,from,1).Button == Button.Select, "press before resize");
    Resize(3,from,to,1);
    Check(Resize(4,to,to,1).Button == Button.Up, "no synthetic press after resize");
    Check(Resize(5,to,to,0).Button == Button.Up && Resize(6,to,to,1).Button == Button.Select,
        "first neutral press after resize");
}
Check(!Panel.Current(5,6,true,true,(2560,1440),(2560,1600)) &&
      !Panel.Current(5,6,true,true,(2560,1440),(2400,1440)) &&
      !Panel.Current(5,6,true,true,(0,0),(0,0)), "reject one-axis and empty resizes");
router.Cancel();
Step(target: Surface.Ui, context: -2, battle: false);
Check(Step(1, target: Surface.Ui, context: -2, battle: false).Button == Button.Select, "menu click");
Check(Step(1, context: 3, selection: 123).Button == Button.Up, "menu trigger cannot issue order");
Check(Step(1, target: Surface.Ui, context: -2, battle: false).Button == Button.Up, "no click on return");
Check(Step(target: Surface.Ui, context: -2, battle: false, grip: 1).Grips == 0, "menu ignores grab");
Check(probe.Start("world spread 0.34 0.55 0.06 0.36") && probe.TwoHands, "scripted spread");
var spread = Enumerable.Range(0, 16).Select(_ => probe.Next(4)).ToArray();
Check(spread[4].Right.Grip == 1 && spread[4].Left.Grip == 1 && spread[12].Left.Grip == 0, "spread timing");
Same(spread[8].Right.Offset, -spread[8].Left.Offset, "spread is symmetric");
Check(!probe.Start("panel spread 0.5 0.5 0.1 0.4"), "no menu spread");
router.Cancel();
Step(0, 226);
var obstructed = Step(1, 226, Surface.Blocked);
Check(obstructed.Focus && obstructed.Button == Button.Up, "no HUD press at projected position");
Check(Step(.9f, 226).Button == Button.Select, "continue selection after camera catches up");
Step(0,226);
Step(0,226,Surface.Blocked,primary:1);
Check(Step(0,226,Surface.Blocked).Focus && Step(0,226).Button == Button.Order, "retry explicit order once");
Step(0, 226);
Check(Step(1, 226, Surface.Blocked).Focus && Step(1, 226, Surface.Ui).Button == Button.Up,
    "do not transfer pending trigger to HUD");
Step(0, 226);
Check(Step(1, 226, Surface.Blocked).Focus && Step(1, 226, Surface.Blocked).Button == Button.Up
    && Step(1, 226).Button == Button.Up, "blocked once only, never click late");
Step(0, 226);
Check(Step(1, 226, Surface.Blocked).Focus && Step(0, 226).Button == Button.Up, "cancel pending on release");
Step(1, 226, Surface.Blocked);
Check(Step(1, 227).Button == Button.Up, "cancel pending on selection change");
Step(0, 227);
Step(1, 227, Surface.Blocked);
Check(Step(1, 227, tracked:false).Button == Button.Up && Step(1, 227).Button == Button.Up,
    "tracking loss cancels focus retry");
{
    // Occluded presses: pan and retry once, then press even if still occluded. Hover is unaffected.
    var laser = new Vector3(57.4f,-.6f,203.3f);
    Check(GroundPixel.Occluded(laser, new Vector3(76.8f,24.5f,182.3f), 2) && !GroundPixel.Occluded(laser, laser + Vector3.UnitX, 2)
        && !GroundPixel.Occluded(laser, null, 2) && !GroundPixel.Occluded(laser, laser * 2, 0), "occlusion limit");
    router.Cancel();
    Check(Step(0, 230, occluded:true).Button == Button.Up && !Step(0, 230, occluded:true).Focus, "occluded hover is quiet");
    var hidden = Step(1, 230, occluded:true);
    Check(hidden.Focus && hidden.Button == Button.Up, "occluded press pans first");
    Check(Step(1, 230, occluded:true).Button == Button.Select, "retry presses even if still occluded");
    Step(0, 230);
    Step(0,230,primary:1,occluded:true);
    Check(Step(0,230,occluded:true).Focus && Step(0,230).Button == Button.Order, "occluded order pans and retries");
    Step(0, 230);
}
var anchorTable = new Table();
var viewer = new Vector3(.32f, .18f, -.13f);
var feet = anchorTable.Foot(viewer, Vector3.UnitY, 1.3f);
var spectator = anchorTable.Map(feet);
void AnchorMove(Vector3 l, Vector3 r) =>
    anchorTable.Move(3, l, r, Vector3.UnitY, .09f, .024f, 4, stance, feet);
AnchorMove(-.07f*x+z, .07f*x+z);
AnchorMove(-.39f*z+x, .39f*z+x);
Same(anchorTable.Map(feet), spectator, "asymmetric twist and zoom keep the ground fixed");
Same(anchorTable.Map(viewer), spectator + 1.3f*anchorTable.Scale*Vector3.UnitY, "eye height scales with floor");
Check(anchorTable.Scale < .2f && Vector3.Transform(z, anchorTable.Rotation).X > .99f, "still turns and scales");
anchorTable.Release();
AnchorMove(-.05f*x, .05f*x);
AnchorMove(-.4f*x+z, .4f*x+z);
Same(anchorTable.Map(feet), spectator, "regrip at scale clamp does not teleport");
Check(anchorTable.Scale == .024f && anchorTable.Focus == null, "fixed pivot bypasses auto approach");
// Native camera shift observed between the minimap and combined twist captures.
var native = new Table();
var basePos = new Vector3(411.58014f,65.04635f,7.407406f);
var panPos = new Vector3(417.98532f,65.05647f,13.813164f);
var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -.7854f);
Vector3 WorldAt(Vector3 pos) => pos + Vector3.Transform(native.Map(viewer), yaw) * 50;
var originWorld = WorldAt(basePos);
void TurnFrame(int grips, Vector3 pos, Vector3 span)
{
    native.TrackAnchor(grips, pos, yaw, 50);
    native.Move(grips, -span, span, Vector3.UnitY, .09f, .024f, 4, null, viewer);
}
TurnFrame(0, basePos, x);
TurnFrame(3, basePos, x);
TurnFrame(3, panPos, 1.27f*z);
Same(WorldAt(panPos), originWorld, "camera movement cannot carry a two-handed turn away");
TurnFrame(0, panPos, z);
TurnFrame(0, panPos + x, z);
Same(WorldAt(panPos + x), originWorld + x, "normal desktop navigation resumes on release");
native.Release();
TurnFrame(3, panPos, x);
Same(WorldAt(panPos), originWorld, "no stale anchor on tracking return");
Check(Battlefield.ClearFocus(true, false, true, true, 0), "stick descent independent of old zoom level");
var followView = new ViewFollow();
var buildRay = new Vector3(372.253f,.106f,88.398f);
var buildMouse = new Vector3(372.261f,.105f,88.399f);
var footprint = new Vector3(370.224f,.105f,92.176f);
Check(ViewFollow.CurrentPreview(buildRay,buildMouse,footprint,1),"allow a game-adjusted Chapel footprint");
Check(!ViewFollow.CurrentPreview(buildRay,buildMouse+5*x,footprint,1),"no stale preview after moving the laser");
Check(!ViewFollow.CurrentPreview(buildRay,buildMouse,footprint,0) &&
    !ViewFollow.CurrentPreview(buildRay,buildMouse,new(float.NaN,0,0),1),"disabled or invalid preview");
var lookAt = new Vector3(339.62f,-.51f,107.48f);
var mapCentre = new Vector3(391.13f,8.34f,55.98f);
Check(followView.Request(lookAt,mapCentre,0,10,.25f),"r06 headset target left native view");
Check(!followView.Request(lookAt,mapCentre,1,10,.25f),"do not repeat a clamped pan");
Check(!followView.Request(lookAt+12*up,lookAt,2,10,.25f),"roofs do not move the camera");
Check(followView.Request(lookAt,mapCentre,3,10,.25f),"return after a new movement");
followView.Defer(4,1);
Check(!followView.Request(lookAt,mapCentre,4.9f,10,.25f),"leave intentional jumps alone");
Check(!followView.Request(lookAt,mapCentre,6,0,.25f),"disabled follow");
Check(!ViewFollow.CanFollow(obstructedCursor(),false,false),"no follow during blocked press");
Cursor obstructedCursor() => new(1,new(Surface.Blocked,default),Button.Up,0,Focus:true);
var blockedHover = obstructedCursor() with { Focus = false };
Check(ViewFollow.FollowPreview(blockedHover,true) && !ViewFollow.FollowPreview(blockedHover,false) &&
    !ViewFollow.FollowPreview(obstructedCursor(),true),"placement hover before a click only");
var viewing = new Cursor(-1,default,Button.Up,0);
// Frame 7358 of the 2026-12-17 headset run. The router has sent Up but
// Unity still sees the right mouse button down. A pan here moved the order 54 m.
var releaseWorld = new Cursor(1,new(Surface.World,new(1286,691)),Button.Up,0);
Check(!ViewFollow.CanFollow(releaseWorld,false,false,orderHeld:true) &&
    !ViewFollow.CanFollow(viewing,false,false,orderHeld:true),"wait for native order release before following head");
Check(ViewFollow.CanFollow(releaseWorld,false,false,orderHeld:false),
    "resume head follow as soon as native order released");
// Headset frames 40693 and 45051. The mouse-up was queued but Unity
// still saw left down. Head follow moved the target before selection.
var tapRelease = releaseWorld with { WorldTap = new Vector3(356.3f,2.2f,185.2f) };
Check(!ViewFollow.CanFollow(tapRelease,false,false,selectHeld:true),
    "wait for native trigger release before following head");
Check(!ViewFollow.CanFollow(releaseWorld,false,false,selectHeld:true) &&
    !ViewFollow.CanFollow(viewing,false,false,selectHeld:true), "protect box release and lost hover");
Check(ViewFollow.CanFollow(tapRelease,false,false,selectHeld:false),
    "resume head follow on the first frame Unity sees trigger up");
Check(ViewFollow.CanFollow(viewing,false,false) && !ViewFollow.CanFollow(viewing,true,false) &&
    !ViewFollow.CanFollow(viewing with { Button=Button.Select },false,false) &&
    !ViewFollow.CanFollow(viewing with { Hit=new(Surface.Ui,default) },false,false),"no camera chase during placement, drag or UI");
Check(Battlefield.ClearFocus(true, false, true, false, .2f), "laser approach still clears focus");
Check(!Battlefield.ClearFocus(true, true, true, true, 0) &&
    !Battlefield.ClearFocus(true, false, false, true, 1) &&
    !Battlefield.ClearFocus(false, false, true, true, 0), "no menu, opted-out or inactive overrides");
Check(probe.Start("panel dock 0.102 0.105 0.355 0.255") && !probe.TwoHands, "single grip panel test");
var dock = Enumerable.Range(0, 8).Select(_ => probe.Next(2).Right).ToArray();
Check(dock[2].Grip == 1 && dock[4].Dock && dock[7].Grip == 0 && dock[4].Trigger == 0, "panel motion no click");
Same(dock[4].Offset, new(.253f, .15f, 0), "dock shift in metres");
Check(!probe.Start("world dock 0.102 0.105 0.355 0.255"), "no world dock");
Check(probe.Start("panel army .5 .5 .5 .5") && probe.Shortcut == GroupBar.Army &&
    !probe.Start("world base .5 .5 .5 .5"), "dashboard only shortcuts");
Check(probe.Start("world adddrag .25 .39 .40 .61") && probe.TwoHands && !probe.FixedAim, "moving Shift box");
var boxProbe = Enumerable.Range(0,16).Select(_ => probe.Next(4)).ToArray();
Check(boxProbe[4].Left.Confirm && boxProbe[4].Right.Trigger == 0 &&
    boxProbe[5].Right.Trigger == 1 && boxProbe[5].Right.Target == new Vector2(.25f,.39f) &&
    boxProbe[10].Right.Target == new Vector2(.4f,.61f) && boxProbe[11].Right.Trigger == 0 &&
    boxProbe[11].Left.Confirm && !boxProbe[12].Left.Confirm, "Shift brackets the whole drag");
Check(probe.Start("panel resize .267 .07 .16 .24") && probe.TwoHands, "resize a dashboard tile");
var resizeProbe = Enumerable.Range(0,16).Select(_ => probe.Next(4)).ToArray();
Check(resizeProbe[4].Right.Grip == 1 && resizeProbe[4].Left.Grip == 0 &&
    resizeProbe[5].Left.Grip == 1 && resizeProbe[5].Right.Offset == Vector3.Zero &&
    resizeProbe[10].Right.Offset.X > .079f && resizeProbe[10].Left.Offset.X < -.079f &&
    resizeProbe[11].Left.Grip == 0 && resizeProbe[11].Right.Grip == 1 &&
    resizeProbe[12].Right.Grip == 0, "single grip captures before stretching, releases last");
Check(!probe.Start("world resize .267 .07 .16 .24") && !probe.Start("panel resize .267 .07 .16 0") &&
    !probe.Start("panel adddrag .25 .39 .40 .61"), "reject ambiguous gestures");
var drive = new StickDrive();
Vector3 Travel(float horizontal = 0, float forward = 0, float lift = 0, bool valid = true) =>
    drive.Step(valid, new(horizontal, forward), valid, new(0,lift), x - Vector3.UnitY, .2f, 2, 3, .5f, .7f);
Same(Travel(1,1,1), default, "ignore non-neutral sticks on entry");
Same(Travel(.1f,.1f,-.1f), default, "radial dead zone");
Same(Travel(0,1), x, "look right and down, forward stays horizontal");
Same(Travel(1), -z, "head-relative strafe");
Same(Travel(0,0,1), 1.5f*Vector3.UnitY, "right up raises viewer");
Same(Travel(0,0,-.6f), -.75f*Vector3.UnitY, "right down lowers viewer");
Check(Math.Abs(Travel(1,1).Length()-1)<.0001f, "no diagonal speed boost");
Same(Travel(1,0,1,false), default, "tracking loss stops");
Same(Travel(1,0,1), default, "held sticks ignored on tracking return");
Travel();
drive.Cancel();
Same(Travel(1,0,1), default, "context reset must rearm");
Vector3 Flick(float h, float v = 0) => drive.Step(true, default, true, new(h,v), z, .2f, 2, 3, .5f, .7f);
Flick(1);
Check(drive.Turn == 0, "no snap on context return");
Travel();
Flick(.6f);
Check(drive.Turn == 0, "below snap threshold");
Same(Flick(1,.25f), default, "horizontal flick doesn't lift");
Check(drive.Turn == 1, "right snap");
Same(Flick(1,.6f), default, "held turn stays level");
Check(drive.Turn == 0, "no repeat on hold");
Travel();
Flick(-1);
Check(drive.Turn == -1, "left after neutral");
Travel();
Travel(0,0,1);
Flick(1);
Check(drive.Turn == 0, "lifting can't turn until neutral");
foreach (int hz in new[] { 30, 90 })
{
    var smooth = new StickDrive();
    Vector3 Frame(float x, float y = 0, bool valid = true) =>
        smooth.Step(false, default, valid, new(x,y), z, .2f, 2, 3, 1f/hz, .7f, 90);
    Frame(1);
    Check(smooth.Angle(30)==0, "held on entry");
    Frame(0);
    float total = 0;
    for (int i=0; i<hz; i++) { Frame(.6f); total += smooth.Angle(30); }
    Check(Math.Abs(total-45)<.001f, "proportional smooth turn independent of fps");
    Check(Frame(.1f,1)==default && smooth.Angle(30)==0, "turn cannot become lift");
    Frame(0);
    Frame(-1);
    Check(Math.Abs(smooth.Angle(30)*hz+90)<.001f, "smooth left");
    Frame(-1,0,false); Frame(-1);
    Check(smooth.Angle(30)==0, "neutral required after loss");
    Frame(0);
    Check(Frame(0,1).Y>0 && Frame(1).Y==0 && smooth.Angle(30)==0, "lift lock");
    Frame(0); Frame(1); smooth.Cancel();
    Check(smooth.Angle(30)==0, "suppressed on cancel");
}
Check(NativePointer.TryUv(new(960,540), new(1920,1080), out var uvMouse) && uvMouse==new Vector2(.5f), "native mouse centre");
Check(!NativePointer.TryUv(new(-1,0),new(100,100),out _) &&
    !NativePointer.TryUv(new(0,float.NaN),new(100,100),out _) &&
    !NativePointer.TryUv(new(100,0),new(100,100),out _), "ignore outside pixels");
Check(NativePointer.TryUv(new(0,0), new(100,100), out var cornerUv) && cornerUv==default, "bottom left origin");
var turning = new Table();
turning.Snap(viewer,Vector3.UnitY,MathF.PI/2);
Same(turning.Map(viewer),viewer,"leaned snap stays put");
Same(Vector3.Transform(z,turning.Rotation),x,"positive snap faces right");
Check(StickDrive.Boost(.024f,5)==5 && StickDrive.Boost(.25f,5)==2 && StickDrive.Boost(4,5)==1, "faster at human scale");
var viewBefore = anchorTable.Map(viewer);
anchorTable.Translate(x);
Same(anchorTable.Map(viewer) - viewBefore, Vector3.Transform(x, anchorTable.Rotation) * .024f, "speed in physical metres");
Check(probe.Start("world sticks -1 0 0.5 1"), "script travel");
var samples = Enumerable.Range(0, 8).Select(_=>probe.Next(2)).ToArray();
Check(samples[0].Left.Stick == default && samples[3].Left.Stick.X == -1 && samples[3].Right.Stick == new Vector2(1,.5f) &&
    samples[7].Right.Stick == default, "script sticks have neutral ends");
Check(!probe.Start("world sticks -1.2 0 0 0"), "out of range");
// Recorded 2560x1440 Skirmish faction click, then a deliberate drag.
var jitter = new PointerRouter();
Cursor MenuPress(float trigger, float x, float y, bool title = false, float confirm = 0) =>
    jitter.Step(new(default, new(true, default, Vector3.UnitZ, trigger, 0, confirm), default,
        title ? default : new(Surface.Ui, new(x, y)), null, false, title ? 101 : 102),
        .65f, .35f, .012f, 1, 86, 18, title ? new Vector2(1280, 161) : null);
MenuPress(0, 0, 0, true);
Check(MenuPress(1, 0, 0, true).Button == Button.Select, "title trigger with no panel hit");
Check(MenuPress(1, 50, 60).Button == Button.Up, "held title trigger cannot click Home");
MenuPress(0, 0, 0, true);
Check(MenuPress(0, 0, 0, true, 1).Button == Button.Select, "title face button");
MenuPress(0, 1, 1);
Check(MenuPress(0, 10, 20, false, 1).Button == Button.Up, "face button ignored after title");
var pressPoint = MenuPress(1, 1849, 792).Hit.Pixel;
Check(MenuPress(1, 1799, 778).Hit.Pixel == pressPoint, "no drag during squeeze");
Check(MenuPress(0, 1787, 775).Hit.Pixel == pressPoint, "release on faction");
MenuPress(1, 400, 500);
Check(MenuPress(1, 550, 500).Hit.Pixel.X == 550, "deliberate UI drag");
Check(MenuPress(0, 420, 500).Hit.Pixel.X == 420, "drag stays free on return");

var reset = new HoldButton();
bool Hold(bool down, float time, bool tracked = true) => reset.Update(tracked, down, time, 1);
Check(!Hold(true, 0) && !Hold(true, 2), "held at connect ignored");
Check(!Hold(false, 3) && !Hold(true, 4) && !Hold(true, 4.99f) && Hold(true, 5) && !Hold(true, 7), "one reset per hold");
Check(!Hold(false, 8) && !Hold(true, 9) && !Hold(true, 10, false) && !Hold(true, 12), "tracking loss cancels reset");
Check(!Hold(false, 13) && !Hold(true, 14) && Hold(true, 15), "release rearms hold");
Check(!Hold(false,16) && !reset.Tapped, "recenter cannot cancel");
Check(!Hold(true,17) && !Hold(false,17.2f) && reset.Tapped && !Hold(false,18) && !reset.Tapped, "one tap");
var pause = new HoldButton();
Check(!pause.Update(true,false,0,0) && !pause.Update(true,true,1,0) &&
    !pause.Update(true,true,5,0) && !pause.Update(true,false,6,0) && pause.Tapped, "pause click on release");
pause.Update(true,true,7,0);
pause.Update(false,false,8,0);
pause.Update(true,false,9,0);
Check(!pause.Tapped, "no pause after tracking loss");
Check(probe.Start("panel pause 0.5 0.5 0.5 0.5") &&
    Enumerable.Range(0, 8).Count(_ => probe.Next(2).Right.Pause) == 4, "simulate stick click");
foreach(var (verb,id) in new[]{("army",GroupBar.Army),("base",GroupBar.Base),("alert",GroupBar.Alert)})
{
    Check(!probe.Start($"world {verb} 0 0 0 0") && probe.Start($"panel {verb} 0 0 0 0") &&
        probe.Shortcut == id && Enumerable.Range(0,8).Count(_ => probe.Next(2).Right.Trigger == 1) == 4,
        "shortcut drives a normal trigger");
}
var nativeView = Quaternion.CreateFromYawPitchRoll(.7f, 39.423f * MathF.PI / 180, 0);
var upright = Battlefield.Upright(Vector3.Transform(Vector3.UnitZ, nativeView));
Same(Vector3.Transform(Vector3.UnitY, upright), Vector3.UnitY, "gravity aligned");
Same(Vector3.Transform(Vector3.UnitZ, upright), new(MathF.Sin(.7f), 0, MathF.Cos(.7f)), "preserve heading");
// cg07: the right laser starts 6.5 units below the 61.71 anchor and
// intersects a boundary at y=50.974 before it reaches the squad.
float skip = Battlefield.RayStart(61.705784f - 6.5f, -.6f, 50, Battlefield.ClipHighRaysByDefault);
Check(skip > 0 && MathF.Abs(55.205784f - .6f * skip - 50) < .0001f, "start at the playable ceiling");
Check(skip > (55.205784f - 50.974213f) / .6f && skip < (55.205784f + 3.87f) / .6f,
    "cg07 skips the overhead collision and retains the ground");
Check(Battlefield.RayStart(55,-.6f,50,false)==0 && Battlefield.RayStart(1,-.6f,50,true)==0 &&
    Battlefield.RayStart(50,-.6f,50,true)==0, "legacy, soldier and boundary origins unchanged");
Check(Battlefield.RayStart(55,.6f,50,true)==0 && Battlefield.RayStart(55,0,50,true)==0, "no projection for upward or flat rays");
Check(!Battlefield.Playable(0,skip+299,50,300), "a clipped ray keeps its original reach");
Check(!Battlefield.Playable(109.6f, 150, 50, 300) && !Battlefield.Playable(-99.6f, 190, 50, 300)
    && !Battlefield.Playable(1, 1200, 50, 300) && Battlefield.Playable(16.87f, 88, 50, 300), "zoom excludes boundary colliders");
Check(probe.Start("panel reset 0.2 1.2 0.2 1.2") && Enumerable.Range(0, 8).Count(_ => probe.Next(2).Right.Reset) == 4, "simulate button hold");
Check(!probe.Start("world guide 0.5 0.5 0.5 0.5") && probe.Start("panel guide 0.5 0.5 0.5 0.5")
    && probe.Next(2).Right.Guide, "guide is panel only");
Check(probe.Start("world queue 0.4 0.5 0.4 0.5") && probe.TwoHands && probe.FixedAim, "queue pose");
var queued = Enumerable.Range(0, 12).Select(_ => probe.Next(3)).ToArray();
Check(queued[3].Left.Confirm && !queued[3].Right.Confirm && queued[4].Right.Confirm &&
    !queued[8].Right.Confirm && queued[8].Left.Confirm && !queued[9].Left.Confirm, "queue chord bracketed");
foreach (string name in new[] { "left", "leftorder", "add", "twist", "pull" })
{
    Check(probe.Start($"world {name} 0.35 0.4 0.55 0.4"), $"parse {name}");
    var steps = Enumerable.Range(0,16).Select(_ => probe.Next(4)).ToArray();
    var pair = steps[8];
    Check(name switch {
        "left" => pair.Left.Trigger == 1 && pair.Right == default,
        "leftorder" => pair.Left.Confirm && pair.Right == default,
        "add" => pair.Left.Confirm && pair.Right.Trigger == 1 && steps[4].Right.Trigger == 0,
        "pull" => pair.Left == default && pair.Right.Grip == 1 && pair.Right.Offset.X > .19f,
        "twist" => pair.Left.Grip == 1 && pair.Right.Grip == 1 && pair.Left.Offset == -pair.Right.Offset &&
            Math.Abs((pair.Right.Offset + Vector3.UnitX*.16f).Length()-.16f) < .0001f,
        _ => false
    }, $"simulate {name}");
    Check(steps[^1].Left.Grip == 0 && steps[^1].Right.Trigger == 0 && !steps[^1].Left.Confirm, $"neutral {name}");
}
// Replay the cg10 press pixel with the other ray hovering a nearby target.
// These assert pointer dispatch, independently of the game's own picking.
foreach (int side in new[] { 0, 1 })
foreach (int rate in new[] { 15, 30, 60 })
{
    var replay = new PointerRouter();
    Vector2 targetPixel = new(.596f*2560, .685f*1440);
    var neighbour = new Hit(Surface.World, targetPixel + new Vector2(40,0));
    Cursor SampleTap(float pressure, Hit pointerHit, float seconds)
    {
        Hand activeHand = new(true,default,Vector3.UnitZ,pressure,0);
        Hand passive = activeHand with { Trigger=0 };
        return replay.Step(new(side==0 ? activeHand : passive, side==1 ? activeHand : passive,
            side==0 ? pointerHit : neighbour, side==1 ? pointerHit : neighbour, 672,true,71),
            .65f,.35f,.01f,1,86,17,now:seconds,clickTolerance:.04f*1440);
    }
    Hit centreHit = new(Surface.World,targetPixel);
    SampleTap(0,centreHit,0);
    for (int rep=0;rep<20;rep++)
    {
        int releaseFrame=(int)Math.Ceiling(rate*.25);
        for (int frame=0;frame<=releaseFrame;frame++)
        {
            var drift=centreHit with { Pixel=targetPixel + new Vector2(23+rep,rep-10) };
            Hit currentHit=frame==0 ? centreHit : rep%2==1 && frame>=releaseFrame-1 ?
                new(Surface.Ui,new(70,55)) : drift;
            var routed=SampleTap(frame<releaseFrame ? 1 : 0,currentHit,rep+(float)frame/rate);
            Check(routed.Owner==side && routed.Hit==centreHit &&
                routed.Button==(frame<releaseFrame ? Button.Select : Button.Up),
                $"original target through jitter or panel crossing, hand {side} at {rate} Hz rep {rep} frame {frame}");
        }
        Check(SampleTap(0,centreHit,rep+.5f).Button==Button.Up, "no repeat on re-entry");
    }
}
var gestures = new PointerRouter();
Cursor Aim(float x, float trigger=0, float confirm=0, Surface hit=Surface.World, bool valid=true, float time=0) =>
    gestures.Step(new(default,new(valid,default,Vector3.UnitZ,trigger,0,confirm),default,
        new(hit,new(x,500),World:new(x,0,20)),null,true,71),.65f,.35f,.01f,1,86,17,now:time,clickTolerance:.04f*1440);
Aim(100);
Aim(100,1);
Check(Aim(149,1,time:.12f).Hit.Pixel.X == 100 && Aim(137,time:.16f).Hit.Pixel.X == 100, "short trigger wobble stays a click");
Aim(100,1);
Check(Aim(130).WorldTap == new Vector3(100,0,20) && Aim(130).WorldTap == null,
    "only the trigger release offers the original ground point once");
Aim(100,1);
Check(Aim(220,1).DragStart == new Vector3(100,0,20), "use actual trigger-down world point");
Check(Aim(100) is { WorldTap:null, DragStart: not null } && Aim(100).DragStart == null,
    "drag back to start never assists and releases only once");
Aim(100,1);
Aim(220,1);
Check(Aim(220,valid:false).DragStart == null, "tracking loss cannot commit a head box");
Aim(100);
Aim(100,1);
Check(Aim(100,valid:false).WorldTap == null, "tracking loss cancels assist");
Aim(100);
Aim(100,1,hit:Surface.Ui);
Check(Aim(100,hit:Surface.Ui).WorldTap == null, "panel click never assists");
Aim(100,confirm:1);
Aim(100);
Check(Aim(100).WorldTap == null, "order release never assists");
{
    var chord = new PointerRouter();
    Cursor Modified(float trigger, float shift) =>
        chord.Step(new(new(true,default,Vector3.UnitZ,0,0,shift),
            new(true,default,Vector3.UnitZ,trigger,0),default,
            new(Surface.World,new(100,500),World:Vector3.One),null,true,71),.65f,.35f,.01f,1,86,17);
    Modified(0,0);
    Modified(0,1);
    Check(Modified(1,1).Shift && Modified(0,0).WorldTap == null, "shift click never assists");
}
// The first frame beyond the short-tap window can be the release itself.
// No held frame crossed the threshold. A stationary release must not move the click.
foreach (var hz in new[] { 15, 30, 60 })
{
    gestures.Cancel();
    Aim(100);
    Aim(100,1);
    int upFrame=(int)Math.Ceiling(hz*.25);
    for (int frame=1; frame<upFrame; frame++)
        Check(Aim(130,1,time:(float)frame/hz).Hit.Pixel.X==100, $"jitter before release at {hz} Hz");
    Check(Aim(130,time:(float)upFrame/hz) is { Button:Button.Up, Hit.Pixel.X:100 },
        $"release threshold must not displace a tap at {hz} Hz");
    Aim(100,1,time:1);
    Check(Aim(180,time:1.3f) is { Hit.Pixel.X:180, WorldTap:null }, $"large motion on release still drags at {hz} Hz");
}
Aim(100,1);
Check(Aim(130,1,time:.6f).Hit.Pixel.X == 130, "fine drag after settling");
Aim(130);
Aim(100,confirm:1);
Check(Aim(240,confirm:1) is { Button:Button.Order, Hit.Pixel.X:100 }, "right drag starts at down");
Check(Aim(257,confirm:1).Button == Button.Order && Aim(262,confirm:1).Hit.Pixel.X == 262,"right drag follows");
Check(Aim(0,confirm:1,hit:Surface.Ui) is { Button:Button.Order, Hit.Pixel.X:262 }, "right drag crosses HUD");
Check(Aim(275) is { Button:Button.Up, Hit.Pixel.X:275 } && Aim(275).Button==Button.Up,"right drag releases once");
Aim(200,confirm:1);
Check(Aim(226) is { Button:Button.Order, Hit.Pixel.X:200 }, "right tap uses press target");
Aim(226);
Aim(200,confirm:1);
Aim(300,confirm:1);
Check(Aim(301,confirm:1,valid:false).Button==Button.Up && Aim(305,confirm:1).Button==Button.Up &&
    Aim(305).Button==Button.Up,"right drag loss and rearm");
Aim(100,confirm:1,hit:Surface.Ui);
Check(Aim(155,confirm:1,hit:Surface.Ui).Button==Button.Up,"UI right drag uses panel tolerance");
Check(Aim(201,confirm:1,hit:Surface.Ui) is { Button:Button.Order, Hit.Pixel.X:100 } &&
    Aim(206,confirm:1,hit:Surface.Ui).Hit.Pixel.X==206,"held UI right button");
Check(Aim(260,confirm:1).Button==Button.Up && Aim(275).Button==Button.Up,"UI drag cannot escape to world");
{
    // Joe 2026-12-15: the trigger selection box stopped growing when the hand's ground point
    // passed under the game's own screen UI or off screen. A held drag keeps following.
    var size = new Vector2(2560, 1440);
    Check(GroundPixel.Of(new(500,400,10), size, false, false) == new Vector2(500,400), "Ground pixel on open screen");
    Check(GroundPixel.Of(new(100,100,10), size, true, false) == null, "Fresh press never lands on native UI");
    Check(GroundPixel.Of(new(3000,100,10), size, false, false) == null, "Fresh press never lands off screen");
    Check(GroundPixel.Of(new(100,100,10), size, true, true) == new Vector2(100,100), "Held drag follows over native UI");
    Check(GroundPixel.Of(new(3000,-50,10), size, false, true) == new Vector2(2559,0), "Held drag clamps at the screen edge");
    Check(GroundPixel.Of(new(100,100,-1), size, false, true) == null, "Ground behind the camera has no pixel");
}
{
    // Joe 2026-12-15: shift-queued A/X orders while sweeping the pointer. Presses drifted
    // ~100 px before release (log orders-20261215), became right drags and misplaced waypoints.
    var orderRouter = new PointerRouter();
    float orderSlop = .15f*1440;
    Cursor Order(float x, float confirm, float time) =>
        orderRouter.Step(new(default,new(true,default,Vector3.UnitZ,0,0,confirm),default,
            new(Surface.World,new(x,500)),null,true,71),.65f,.35f,.01f,1,86,17,now:time,
            clickTolerance:.04f*1440,orderSlop:orderSlop);
    Order(100,0,0);
    Order(100,1,.05f);
    for (int i=1; i<=10; i++)
    {
        var c = Order(100+10*i,1,.05f+.05f*i);
        Check(c.Button == Button.Up || c.Hit.Pixel.X == 100, $"drifting A never presses away from the press point ({c.Button} at {c.Hit.Pixel.X})");
    }
    var tap = Order(200,0,.6f);
    Check(tap is { Button:Button.Order, Hit.Pixel.X:100 }, $"drifted A orders at the press point ({tap.Button} at {tap.Hit.Pixel.X})");
    Check(Order(200,0,.65f) is { Button:Button.Up }, "then releases");
    Order(200,0,.7f);
    Order(200,1,.75f);
    Order(200+orderSlop+20,1,1.2f);
    Check(Order(200+orderSlop+30,1,1.25f).Hit.Pixel.X > 200+orderSlop, "a big deliberate sweep still drags");
}
Aim(200,1);
Check(gestures.CapturesWorld(1) && !gestures.CapturesWorld(0),"only captured hand bypasses panel");
Check(Aim(0,hit:Surface.None) is { Button:Button.Up, Hit.Pixel.X:200, Hit.Surface:Surface.World }
    && !gestures.CapturesWorld(1),"release over gap ends at last world point");
// Joe 2026-12-14 18:2x: after moving, a head-follow pan between A press and
// release sent the order to the stale screen pixel. Pixels are camera-relative;
// the pressed ground point is not.
{
    var pressedGround = new Vector3(10,0,0);
    float shift = 100; // native camera pan, in pixels, for this ground point
    Vector2? Project(Vector3 w) => new Vector2(w.X*10+shift,500);
    Cursor Panned(float confirm) => gestures.Step(new(default,new(true,default,Vector3.UnitZ,0,0,confirm),default,
        new(Surface.World,Project(pressedGround)!.Value,World:pressedGround),null,true,71,Project:Project),
        .65f,.35f,.01f,1,86,17,now:0,clickTolerance:.04f*1440);
    Panned(0);
    var pressed = Panned(1);
    Check(pressed.Button==Button.Up && pressed.Pending && !ViewFollow.CanFollow(pressed,false,false),
        "no head-follow pan while A is down");
    shift = 180; // the camera moved anyway (an earlier pan still settling)
    var moved = Panned(1);
    Check(moved.Button==Button.Up, "camera motion alone is not a right drag");
    var order = Panned(0);
    Check(order is { Button:Button.Order, Hit.Pixel.X:280 }, "order goes to the pressed ground after a pan");
    Check(Panned(0) is { Button:Button.Up, Hit.Pixel.X:280 }, "order release stays on the pressed ground");
    Panned(0);
}
Cursor NoPose(float trigger, float confirm, bool prompt) =>
    gestures.Step(new(default,new(false,default,default,trigger,0,confirm,PromptActive:true),default,
        new(Surface.World,a),null,!prompt,prompt ? 73 : 72),.65f,.35f,.01f,1,title:prompt ? b : null);
NoPose(0,0,true);
Check(NoPose(1,0,true) is { Button:Button.Select, Hit.Surface:Surface.Ui }, "title accepts trigger without pose");
NoPose(0,0,true);
Check(NoPose(0,1,true).Button==Button.Select,"title accepts A without pose");
NoPose(0,0,false);
Check(NoPose(1,0,false).Button==Button.Up,"no pose never acts in world");
Check(probe.Start("world orderdrag .25 .39 .40 .61"),"right drag probe");
var orders = Enumerable.Range(0,16).Select(_ => probe.Next(4).Right).ToArray();
Check(orders[4].Confirm && orders[10].Confirm && orders[4].Target!=orders[10].Target &&
    !orders[12].Confirm && orders.All(h=>h.Trigger==0),"right drag moves under one held primary");
Check(probe.Start("panel prompt .5 .5 .5 .5") && Enumerable.Range(0,8).Count(_=>probe.Next(2).Right.Confirm)==4,"prompt probe");
Check(!probe.Start("world roll .1 .1 .3 .1") && probe.Start("panel roll .1 .1 .3 .1"),"panel-only wrist probe");
var wristProbe = Enumerable.Range(0,16).Select(_=>probe.Next(4).Right).ToArray();
Check(wristProbe[4].Roll==0 && Math.Abs(wristProbe[9].Roll-36)<.001f && wristProbe[9].Grip==1 &&
    wristProbe[12].Grip==0 && wristProbe.All(p=>p.Target==wristProbe[0].Target && p.Offset==default && p.Dock),
    "roll around a fixed ray");
// Hold the off-hand modifier across eight separate A presses, including the sweeps between them.
{
    var pathRouter = new PointerRouter();
    int starts = 0;
    bool heldOrder = false;
    for (int f = 0; f < 192; ++f)
    {
        int step = f / 24, phase = f % 24;
        bool confirm = phase is >= 10 and < 15;
        Vector2 Waypoint(int index) => new(index % 2 == 0 ? 600 : 1400, 400 + 70 * index);
        var target = Waypoint(step);
        var pointer = Vector2.Lerp(Waypoint(Math.Max(0, step-1)), target, Math.Min(1, phase / 8f));
        var current = pathRouter.Step(new(
            new(true, -Vector3.UnitX, Vector3.UnitZ, 0, 0, f is >= 2 and < 190 ? 1 : 0),
            new(true, Vector3.UnitX, Vector3.Normalize(new Vector3(pointer, 1000)), 0, 0, confirm ? 1 : 0),
            new(Surface.World, new(250, 420)), new(Surface.World, pointer), 42, true, 71),
            .65f, .35f, .01f, 1, 86, 17, now:f/60f, orderSlop:216);
        if (current.Button == Button.Order && !heldOrder) ++starts;
        heldOrder = current.Button == Button.Order;
        Check(confirm ? heldOrder && current.Owner == 1 && current.Shift && current.Hit.Pixel == target
                      : current.Button == Button.Up, $"zigzag at frame {f} routed {current}");
    }
    Check(starts == 8, $"expected eight shifted orders, got {starts}");
}

// A relaxed squeeze after a load used to prevent the trigger from ever arming.
{
    var menu = new PointerRouter();
    Cursor Input(long scene, float t, float g, float a = 0, bool valid = true, bool battle = false) =>
        menu.Step(new(default, new(valid, default,Vector3.UnitZ,t,g,a), default,
            new(battle ? Surface.World : Surface.Ui,new(300,400)),null,battle,scene),
            .65f,.35f,.01f,1,pageGrips:true);
    Input(1,0,0);
    Input(2,0,.4f);
    Check(Input(2,1,.4f).Button == Button.Select, "first menu trigger with resting grip after load");
    Check(Input(3,1,.4f).Button == Button.Up, "trigger cannot carry across load");
    Check(Input(3,1,0).Button == Button.Up, "grip release cannot synthesize trigger");
    Input(3,0,0);
    Check(Input(3,1,0).Button == Button.Select, "released trigger rearmed");
    Input(4,0,1);
    Check(Input(4,0,1).Grips == 0, "held grip cannot grab new layout");
    Input(4,0,0);
    Check(Input(4,0,1).Grips == 2, "new grip can grab");
    Input(4,0,0,valid:false);
    Check(Input(4,1,0).Button == Button.Up, "no synthetic click on tracking return");
    Input(4,0,.4f);
    Check(Input(4,1,.4f).Button == Button.Select, "fresh click after tracking return");
    Input(5,0,.4f,1,battle:true);
    Check(Input(5,0,.4f,0,battle:true).Button == Button.Up, "carried confirm release cannot order");
    Input(5,0,.4f,1,battle:true);
    Check(Input(5,0,.4f,0,battle:true).Button == Button.Order, "fresh order despite resting grip");
}
{
    var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
    using (var trace = new InputTrace(dir, 27288060))
    {
        trace.Write(new { frame = 101, gate = InputGate.Hands,
            hand = new XrHands.Sample(true, new XrPosef { Px = .25f }, XrPosef.Identity, .9f, .4f),
            orders = new[] { InputTrace.Order(71,"Move",true,true,12,-8),
                InputTrace.Order(72,"Move",false,false,0,0) } });
        using var reader = new StreamReader(new FileStream(trace.FileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        var rows = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Check(rows.Length == 2 && rows[0].Contains("27288060"), "read trace during play");
        using var doc = System.Text.Json.JsonDocument.Parse(rows[1]);
        var row = doc.RootElement;
        Check(row.GetProperty("gate").GetString()=="Hands" &&
            row.GetProperty("hand").GetProperty("Aim").GetProperty("Px").GetSingle()==.25f, "raw controller pose");
        var list = row.GetProperty("orders");
        Check(list[0].GetProperty("target").GetProperty("z").GetSingle()==8 &&
            list[1].GetProperty("target").ValueKind == System.Text.Json.JsonValueKind.Null, "convert map Y once, no made-up targets");
    }
    using (var second = new InputTrace(dir, 27288060))
        Check(Directory.GetFiles(dir).Length == 2, "preserve first recording on relaunch");
    foreach (var file in Directory.GetFiles(dir)) File.Delete(file);
    Directory.Delete(dir);
}
// Controller props (2026-12-18): the bolt pistol's muzzle sits on the aim ray, the power
// fist's fingers point along it, and the world pose matches Motion's ray mapping.
{
    bool Near(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 1e-4f;
    Check(HandModel.ParseVector(" 1.5, -2,0.25 ") == new Vector3(1.5f, -2, .25f), "parse vector");
    Check(HandModel.ParseVector("1,2") == null && HandModel.ParseVector("1,x,2") == null &&
        HandModel.ParseVector("1,NaN,2") == null && HandModel.ParseVector("") == null, "reject bad vectors");
    Check(HandModel.Fit("0,0,0", "0,0,0", 0, "0,0,0", "") == null, "zero scale hides the prop");
    Check(HandModel.Fit("0,0,0", "0,0,0", 1, "0,0,0", "1,2") == null, "a typo in the muzzle hides the prop");

    // Pistol: barrel centre line at model y=.17 along +z, muzzle at z=.733.
    var pistol = HandModel.Fit("0,0.17,0", "0,0,0", .28f, "0,0,-0.05", "0,0.17,0.733").Value;
    var muzzle = pistol.Point(new Vector3(0, .17f, .733f));
    Check(Math.Abs(muzzle.X) < 1e-4f && Math.Abs(muzzle.Y) < 1e-4f, "muzzle on the aim ray");
    Check(Math.Abs(pistol.BeamStart - (.733f * .28f - .05f)) < 1e-4f, "beam starts at the muzzle");
    Check(Near(pistol.Root.Apply(new Vector3(0, .17f, .733f)), muzzle), "root pose places the muzzle");
    Check(HandModel.Fit("0,0,0", "0,0,0", 1, "0,0,0", "").Value.BeamStart == 0, "no muzzle, beam from the controller");

    // Power fist hangs at a Terminator's left side: fingers down (-y), forearm up (+y).
    var fist = HandModel.Fit("-0.73,1.15,0.15", "-90,0,0", .3f, "0,0,0", "").Value;
    var fingers = fist.Point(new Vector3(-.73f, .98f, .15f));
    var forearm = fist.Point(new Vector3(-.73f, 2f, .15f));
    Check(fingers.Z > .04f && forearm.Z < -.2f, "fingers forward, forearm back toward the elbow");
    Check(Near(fist.Point(new Vector3(-.73f, 1.15f, .15f)), Vector3.Zero), "pivot on the controller");
    var front = fist.Point(new Vector3(-.73f, 1.15f, 1.15f));
    Check(front.Y > .29f, "the front of the hanging arm becomes the top of the hand");
    Check(Near(fist.Root.Apply(new Vector3(-.73f, .98f, .15f)), fingers), "root pose matches point mapping");

    // World pose: compare with Motion's mapping of a point on the ray, pos + rot * Map(p) * scale.
    var world = new Table();
    world.Snap(new Vector3(.2f, 1.1f, .3f), Vector3.UnitY, .7f);
    world.Translate(new Vector3(.4f, -.1f, .2f));
    var camPos = new Vector3(100, 40, -20);
    var camRot = Quaternion.CreateFromYawPitchRoll(.3f, .9f, 0);
    var aimPos = new Vector3(.25f, 1f, .35f);
    var aimRot = Quaternion.CreateFromYawPitchRoll(-.4f, .2f, .1f);
    float units = 38.1f;
    var aim = HandModel.AimInWorld(camPos, camRot, units, world, aimPos, aimRot);
    var along = aimPos + Vector3.Transform(muzzle, aimRot);
    var expected = camPos + Vector3.Transform(world.Map(along), camRot) * units;
    Check(Near(aim.Then(pistol.Root).Apply(new Vector3(0, .17f, .733f)) / 100, expected / 100), "muzzle in the world on Motion's ray");
    Check(Math.Abs(aim.Then(pistol.Root).Scale - .28f * units * world.Scale) < 1e-3f, "prop scale follows the tabletop");
    var qa = Quaternion.CreateFromAxisAngle(Vector3.UnitX, .5f);
    var qb = Quaternion.CreateFromAxisAngle(Vector3.UnitY, .8f);
    Check(Near(Vector3.Transform(Vector3.UnitZ, qa * qb), Vector3.Transform(Vector3.Transform(Vector3.UnitZ, qb), qa)), "quaternion product applies the right factor first");

    Check(HandModel.PickKey(new[] { "", "a", "b" }, k => k == "b") == "b", "first known key");
    Check(HandModel.PickKey(new[] { "a" }, k => false) == null, "unknown keys load nothing");

    const string spm = "Packages/com.kingart.actors.spacemarines/";
    Check(HandModel.PaintDataKey(spm + "spm_termcptuniq/spm_termcptuniq_base/prefabs/spm_termcptuniq_base_powerfist_LOD0.prefab")
        == spm + "spm_termcptuniq/shared/spm_termcptuniq_LOD0.asset", "fist textures come from the Terminator Captain's paint data");
    Check(HandModel.PaintDataKey(spm + "spm_chaplainuniq/spm_chaplainuniq_base/prefabs/spm_chaplainuniq_base_boltpistol_LOD0.prefab")
        == spm + "spm_chaplainuniq/shared/spm_chaplainuniq_LOD0.asset", "pistol textures come from the Chaplain's paint data");
    Check(HandModel.PaintDataKey("spm_chaplainuniq_base_boltpistol_LOD0") == null, "a bare name has no paint data path");
    Check(HandModel.PaintDataKey(spm + "spm_chaplainuniq/other_base/prefabs/x.prefab") == null, "variant folder must belong to the unit");
    Check(HandModel.PaintDataKey("") == null, "empty prop key has no textures");

    Check(HandModel.ChooseLook("Game", true, true) == PropLook.Textured, "Game look uses the unit's maps");
    Check(HandModel.ChooseLook("Game", false, true) == PropLook.Plain, "missing maps fall back to the plain colour");
    Check(HandModel.ChooseLook("Source", true, true) == PropLook.Source, "Source look uses the game's material");
    Check(HandModel.ChooseLook("Source", true, false) == PropLook.Textured, "missing game material falls back to the maps");
    Check(HandModel.ChooseLook("Plain", true, true) == PropLook.Plain, "Plain keeps the plain colour");
    Check(HandModel.ChooseLook("typo", true, true) == PropLook.Plain, "unknown look is plain");

    // Default sizes after Joe's headset test: pistol 1.5x and fist 1.2x the first fit.
    Check(Math.Abs(HandModel.PistolScale - .28f * 1.5f) < 1e-4f && Math.Abs(HandModel.FistScale - .3f * 1.2f) < 1e-4f, "default prop sizes");
    var bigPistol = HandModel.Fit("0,0.17,0", "0,0,0", HandModel.PistolScale, "0,0,-0.05", "0,0.17,0.733").Value;
    var bigMuzzle = bigPistol.Point(new Vector3(0, .17f, .733f));
    Check(Math.Abs(bigMuzzle.X) < 1e-4f && Math.Abs(bigMuzzle.Y) < 1e-4f, "larger pistol keeps its muzzle on the ray");
    Check(Math.Abs(bigPistol.BeamStart - (.733f * HandModel.PistolScale - .05f)) < 1e-4f && bigPistol.BeamStart > pistol.BeamStart, "larger pistol's beam starts further ahead");
    var bigFist = HandModel.Fit("-0.73,1.15,0.15", "-90,0,0", HandModel.FistScale, "0,0,0", "").Value;
    Check(Near(bigFist.Point(new Vector3(-.73f, 1.15f, .15f)), Vector3.Zero), "larger fist keeps its knuckles on the controller");

    var amber = new Vector3(1, .55f, .1f);
    Check(Near(HandModel.BeamCore(amber, 0), amber), "core 0 keeps the state colour");
    var lifted = HandModel.BeamCore(amber, .3f);
    Check(lifted.X >= lifted.Y && lifted.Y > lifted.Z && lifted.Z < .5f, "default core still reads as the state colour");
    Check(Near(HandModel.BeamCore(amber, 5), Vector3.One), "core clamps at white");
    Check(Near(HandModel.BeamCore(amber, float.NaN), amber), "bad core setting keeps the state colour");
}

// Menu resting-grip fix, inactive squeeze decoupling, watchdog and stuck mouse guard (2026-12-20)
{
    Check(!InputReadiness.MenuPageGrips(true, true, -1, -1, -1), "menu grips disabled when aiming at menu buttons");
    Check(InputReadiness.MenuPageGrips(true, true, -1, 8, -1), "menu grips enabled when left hand aims at handle");
    Check(InputReadiness.MenuPageGrips(true, true, -1, -1, 8), "menu grips enabled when right hand aims at handle");
    Check(InputReadiness.MenuPageGrips(true, true, 8, -1, -1), "menu grips stay enabled while moving page");
    Check(!InputReadiness.MenuPageGrips(false, true, 8, 8, 8), "battle does not use menu pageGrips gate");
    Check(!InputReadiness.MenuPageGrips(true, false, 8, 8, 8), "handles off disables menu pageGrips");

    // Resting Index grip on either hand while aiming at a menu button must never block menu clicks.
    var menuRouter = new PointerRouter();
    var leftRest = new Hand(true, Vector3.Zero, Vector3.UnitZ, 0f, 0.85f);
    var rightNeutral = new Hand(true, Vector3.Zero, Vector3.UnitZ, 0f, 0f);
    var rightClick = new Hand(true, Vector3.Zero, Vector3.UnitZ, 0.9f, 0.85f);
    var uiHit = new Hit(Surface.Ui, new Vector2(560, 1350));
    bool pgButtons = InputReadiness.MenuPageGrips(true, true, -1, -1, -1);
    menuRouter.Step(new(leftRest, rightNeutral, uiHit, uiHit, null, false, -100), .65f, .35f, .01f, 1, pageGrips: pgButtons);
    var clicked = menuRouter.Step(new(leftRest, rightClick, uiHit, uiHit, null, false, -100), .65f, .35f, .01f, 1, pageGrips: pgButtons);
    Check(clicked.Button == Button.Select && clicked.Grips == 0, "resting grip does not block menu click");

    // When pointing at the handle rail, grip DOES grab the panel.
    bool pgHandle = InputReadiness.MenuPageGrips(true, true, -1, -1, 8);
    var menuRouter2 = new PointerRouter();
    menuRouter2.Step(new(default, rightNeutral, default, default, null, false, -100), .65f, .35f, .01f, 1, pageGrips: pgHandle);
    var grabbed = menuRouter2.Step(new(default, new Hand(true, Vector3.Zero, Vector3.UnitZ, 0f, 0.85f), default, default, null, false, -100), .65f, .35f, .01f, 1, pageGrips: pgHandle);
    Check(grabbed.Grips == 2 && grabbed.Button == Button.Up, "handle aim allows menu grip");

    // XrHands.BuildSample: inactive squeeze/value or lagging grip pose must NOT invalidate trigger/aim.
    var poseAim = new XrPosef { Px = 1, Py = 2, Pz = 3, Qw = 1 };
    var poseGrip = new XrPosef { Px = 4, Py = 5, Pz = 6, Qw = 1 };
    var trigActive = new XrHands.Value { Active = 1, Float = 0.9f };
    var sqInactive = new XrHands.Value { Active = 0, Float = 0.8f };
    var sqActive = new XrHands.Value { Active = 1, Float = 0.7f };
    var sInact = XrHands.BuildSample(true, false, poseAim, poseGrip, false, trigActive, default, sqInactive, default, default, default, default);
    Check(sInact.Valid && sInact.Trigger == 0.9f && sInact.Grip == 0f && sInact.InactiveGrip && sInact.GripPose.Px == 1,
          "inactive squeeze keeps hand valid, zeros grip, falls back to aim pose");
    var sBoth = XrHands.BuildSample(true, true, poseAim, poseGrip, false, trigActive, default, sqActive, default, default, default, default);
    Check(sBoth.Valid && sBoth.Grip == 0.7f && !sBoth.InactiveGrip && sBoth.GripPose.Px == 4,
          "active squeeze and grip pose preserve real values");

    // MenuInputWatchdog fires once after threshold, respects cooldown and resets cleanly.
    var wd = new MenuInputWatchdog();
    bool firedEarly = false;
    for (int f = 0; f < MenuInputWatchdog.BlockedFrameThreshold - 1; f++)
        firedEarly |= wd.ShouldReport(true, true, Button.Up, false, 10f);
    Check(!firedEarly, "watchdog waits for threshold frames");
    Check(wd.ShouldReport(true, true, Button.Up, false, 10f), "watchdog fires at threshold");
    bool firedCooldown = false;
    for (int f = 0; f < MenuInputWatchdog.BlockedFrameThreshold + 5; f++)
        firedCooldown |= wd.ShouldReport(true, true, Button.Up, false, 12f);
    Check(!firedCooldown, "watchdog respects cooldown");
    bool firedAfter = false;
    for (int f = 0; f < MenuInputWatchdog.BlockedFrameThreshold; f++)
        firedAfter |= wd.ShouldReport(true, true, Button.Up, false, 16f);
    Check(firedAfter, "watchdog fires again after cooldown");
    Check(!wd.ShouldReport(false, true, Button.Up, false, 30f), "watchdog silent outside menu");

    // StuckMouseGuard clears stuck native button in menu only after threshold, never in battle.
    var sm = new StuckMouseGuard();
    bool clearedEarly = false;
    for (int f = 0; f < StuckMouseGuard.ClearFrameThreshold - 1; f++)
        clearedEarly |= sm.ShouldClear(true, Button.Up, 1);
    Check(!clearedEarly, "stuck mouse guard ignores brief physical clicks");
    Check(sm.ShouldClear(true, Button.Up, 1), "stuck mouse guard clears after threshold in menu");
    bool clearedBattle = false;
    for (int f = 0; f < StuckMouseGuard.ClearFrameThreshold + 5; f++)
        clearedBattle |= sm.ShouldClear(false, Button.Up, 1);
    Check(!clearedBattle, "stuck mouse guard never interferes in battle");
}
Console.WriteLine($"PASS {checks} motion checks");
