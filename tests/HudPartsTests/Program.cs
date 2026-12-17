using System.Numerics;
using DawnOfWar4Vr.XrStereo;

int checks = 0;
void Assert(bool pass, string label)
{
    if (!pass) throw new Exception(label);
    ++checks;
}
void Near(Vector3 a, Vector3 b, string label) => Assert(Vector3.Distance(a,b) < .0001f, label);

var sprites = new List<DashSprite> { DashSprite.Guide(true), DashSprite.Guide(false) };
for (int i = GroupBar.Army; i <= GroupBar.Alert; i++) sprites.Add(DashSprite.Shortcut(i));
foreach (bool portrait in new[] { false, true })
    for (int i = 1; i <= GroupBar.Count; i++) sprites.Add(DashSprite.Slot(i,portrait));
foreach (bool page in new[] { false, true })
    foreach (bool hot in new[] { false, true }) sprites.Add(DashSprite.Grip(page,hot));
sprites.AddRange(new[]{ DashSprite.Reset(false,0), DashSprite.Reset(true,0),
    DashSprite.Reset(true,.5f), DashSprite.Reset(true,1) });
int atlasOffset = 0;
foreach (var sprite in sprites)
{
    Assert(sprite.Y * 1280 + sprite.X == atlasOffset, "ordered dashboard sprite");
    Assert(sprite.Min.X > 0 && sprite.Min.Y > 0 && sprite.Max.X < 1 && sprite.Max.Y < 1 &&
        sprite.Min.X < sprite.Max.X && sprite.Min.Y < sprite.Max.Y, "inset sprite UV");
    Assert(Math.Abs(sprite.Min.Y*1712 - (1712-sprite.Y-sprite.Height+.5f)) < .001f, "bottom-up sprite");
    atlasOffset += sprite.Width;
    if (atlasOffset % 1280 == 0) atlasOffset += (sprite.Height-1)*1280;
}
Assert(atlasOffset == 1280*1712, "full dashboard atlas");

var parts = new HudParts();
var table = new Table();
Vector3 centre = new(0, 0, 1.2f);
Vector2 size = new(1.5f, .84375f);
var identity = Quaternion.Identity;
parts.Anchor(table, false);
parts.Place(centre, identity, size);
int Pick(Vector2 uv)
{
    var p = parts.PointAt(uv);
    int i = parts.Pick(default, Vector3.Normalize(p), _ => true, out var pixel, out var distance);
    Assert(i >= 0 && Vector2.Distance(uv, pixel) < .0001f && Math.Abs(p.Length() - distance) < .0001f, $"pick {uv}");
    return i;
}
for (int i = 0; i < 32; ++i)
for (int j = 0; j < 18; ++j)
{
    Vector2 uv = new((i+.5f)/32, (j+.5f)/18);
    Assert(parts.Tiles.Count(t => t.Contains(uv)) == 1, "complete disjoint layout");
    Near(parts.PointAt(uv), centre + new Vector3((uv - new Vector2(.5f)) * size, 0), "reconstruct");
    Pick(uv);
}
Vector2 map = new(.10f,.105f), order = new(.85f,.175f), roster = new(.56f,.07f);
int m = Pick(map), c = Pick(order);
Assert(m != c && m != Pick(roster), "separate controls");
Assert(parts.Pick(default, Vector3.UnitZ, _ => false, out _, out _) < 0, "transparent passes through");
Assert(parts.Pick(2*centre, -Vector3.UnitZ, _ => true, out _, out _) < 0, "ignore backs");
var p0 = parts.PointAt(map);
var hand = new Hand(true, default, Vector3.Normalize(p0), 0, 1);
Assert(!parts.Step(3, m, c, hand, hand), "both hands scale");
Assert(!parts.Step(1, m, c, hand, hand), "world already owned");
parts.Step(0,-1,-1,default,default);
Assert(!parts.Step(1, -1, -1, hand, hand), "empty space grips world");
Assert(!parts.Step(3, m, c, hand, hand), "no grip theft");
parts.Step(0,-1,-1,default,default);
Assert(parts.Step(2, -1, m, default, hand) && parts.Held == m, "capture map");
var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1.1f);
Vector3 shift = new(.13f,.08f,0);
var moved = hand with { Position = shift, Aim = Vector3.Transform(hand.Aim, yaw) };
Assert(parts.Step(2,-1,-1,default,moved), "hold outside panel");
Vector3 destination = shift + Vector3.Transform(p0,yaw);
Near(parts.PointAt(map),destination,"grabbed pixel stays on ray");
Assert(parts.Step(1,m,-1,hand,default) && parts.Held < 0, "suppress second grip");
Assert(parts.Step(0,-1,-1,default,default), "consume release");
parts.Place(centre * 1.3f, Quaternion.Inverse(yaw), size);
Near(parts.PointAt(map),destination,"tracking lock after head turn");
Assert(Pick(map) == m, "moved pointer roundtrip");
parts.Reset();
parts.Place(centre, identity, size);
Near(parts.PointAt(map),p0,"recenter redocks");
var wrist = hand with { Orientation=identity, Position=new(.11f,.02f,0) };
var roll = Quaternion.CreateFromAxisAngle(hand.Aim,.6f);
var initial = parts.Tiles[m];
parts.Step(2,-1,m,default,wrist);
parts.Step(2,-1,-1,default,wrist with { Orientation=roll, Position=wrist.Position+shift });
Near(parts.Tiles[m].Up,Vector3.Transform(initial.Up,roll),"wrist roll without aim change");
Near(parts.Tiles[m].Centre,wrist.Position+shift+Vector3.Transform(initial.Centre-wrist.Position,roll),"rotate around grip");
parts.Reset();
parts.Place(centre,identity,size);
parts.Anchor(table,true);
parts.Step(1,m,-1,hand,default);
parts.Step(0,-1,-1,default,default);
table.Move(3,-Vector3.UnitX,Vector3.UnitX,Vector3.UnitY,.01f,.02f,4);
table.Move(3,-2*Vector3.UnitZ,2*Vector3.UnitZ,Vector3.UnitY,.01f,.02f,4);
parts.Anchor(table,true);
parts.Place(centre,identity,size);
Near(table.Map(parts.PointAt(map)),p0,"world lock through scale and yaw");
var delta = new Vector3(.05f,.04f,.3f);
var prior = parts.PointAt(map);
table.Rebase(delta);
parts.Anchor(table,true,delta,identity,1);
parts.Place(centre,identity,size);
Near(parts.PointAt(map),prior,"native pan compensated");
parts.Cancel();
Assert(parts.Held < 0, "tracking loss cancels");
parts.Reset();
parts.Anchor(table,false);
parts.Place(centre, identity, size);
var tooltip = new Vector2(.72f,.31f);
var tipPoint = parts.PointAt(tooltip);
var buttonPoint = parts.PointAt(order);
var buttonHand = hand with { Aim = Vector3.Normalize(buttonPoint) };
Assert(parts.Step(1,c,-1,buttonHand,default), "grab command block");
Assert(parts.Step(1,-1,-1,buttonHand,default,shift), "true aim origin can differ from grip");
Near(parts.PointAt(tooltip),tipPoint + shift,"adjoining tooltip moves with commands");
Near(parts.PointAt(map),p0,"independent panels");
Assert(parts.Step(0,-1,-1,default,default), "release command block");
var movedPixel = parts.PointAt(order);
parts.Anchor(table,true,delta,yaw,50);
parts.Place(centre, identity, size);
Near(parts.PointAt(order), movedPixel,"switch anchor mode in place");
parts.Anchor(table,false);
parts.Place(centre,identity,size);
Assert(parts.Step(1,c,-1,buttonHand,default), "re-grab");
Assert(parts.Step(1,-1,-1,default,default) && parts.Held < 0, "invalid hand loses grip");
Assert(parts.Step(1,c,-1,buttonHand,default) && parts.Held < 0, "held control never reclaims");
parts.Step(0,-1,-1,default,default);
parts.Place(centre,identity,size, commandsStart:.85f);
Assert(parts.Tiles.Count(t => t.Contains(new(.82f,.12f))) == 1, "retuning boundaries leaves no duplicates");
parts.Reset();
parts.Place(centre,identity,size);
var closer = new Vector3(0,0,.6f);
var offset = closer-p0;
parts.Step(1,m,-1,hand,default);
parts.Step(1,m,-1,hand with { Position = offset },default);
parts.Step(0,-1,-1,default,default);
int front = parts.Pick(default,Vector3.UnitZ, _ => true,out var frontUv,out _);
Assert(front == m && Vector2.Distance(frontUv,map) < .0001f, "pick closest overlap");
int through = parts.Pick(default,Vector3.UnitZ, uv => uv.X > .3f,out var throughUv,out _);
Assert(through != m && Vector2.Distance(throughUv,new(.50f,.50f)) < .0001f, "pass transparent crop");
parts.Step(0,-1,-1,default,default);
var oldMap = parts.PointAt(map);
Assert(parts.Step(2,-1,HudParts.Whole,default,hand), "right rail grip");
parts.Step(2,-1,-1,default,hand with { Position = shift });
parts.Step(0,-1,-1,default,default);
parts.Place(centre, identity, size);
Near(parts.Page.Centre, centre + shift, "page stays released");
Near(parts.PointAt(map),oldMap + shift,"whole page moves detached minimap too");
Near(parts.PointAt(order),buttonPoint + shift,"whole page moves controls");
parts.Reset();
parts.Place(centre,identity,size);
Near(parts.Page.Centre,centre,"recenter restores entire page");
{
    // Two grips on the whole page (striped handles) scale it about its centre (Joe, 2026-12-15).
    float width0 = parts.Page.Right.Length();
    var mapBefore = parts.PointAt(map);
    var leftHand = hand with { Position = new(-.1f,0,0) };
    var rightHand = hand with { Position = new(.1f,0,0) };
    Assert(parts.Step(2,-1,HudParts.Whole,default,rightHand), "whole page grip for resize");
    parts.Step(3,-1,-1,leftHand,rightHand);
    parts.Step(3,-1,-1,leftHand with { Position = new(-.2f,0,0) },rightHand with { Position = new(.2f,0,0) });
    Assert(Math.Abs(parts.Page.Right.Length() - 2*width0) < 1e-4f, "two grips double the page");
    Near(parts.Page.Centre, centre, "page grows about its centre");
    Near(parts.PointAt(map), centre + 2*(mapBefore - centre), "controls scale with the page");
    parts.Step(3,-1,-1,leftHand with { Position = new(-2f,0,0) },rightHand with { Position = new(2f,0,0) });
    Assert(Math.Abs(parts.Page.Right.Length() - parts.WholeMax*width0) < 1e-3f, "page size clamps at ResizeMax");
    parts.Step(0,-1,-1,default,default);
    parts.Place(centre,identity,size);
    Assert(Math.Abs(parts.Page.Right.Length() - parts.WholeMax*width0) < 1e-3f, "resized page stays after release");
    parts.Reset();
    parts.Place(centre,identity,size);
    Assert(Math.Abs(parts.Page.Right.Length() - width0) < 1e-4f, "recenter restores page size");
}
var remainder = parts.Tiles.ToList();
var labels = new List<HudTile>();
var marker = new HudTile(new(.32f,.46f), new(.36f,.52f), centre + shift, .01f*Vector3.UnitX,.01f*Vector3.UnitY);
HudTile.Extract(remainder, labels, marker);
HudTile.Extract(remainder, labels, marker);
Assert(labels.Count == 2, "one marker across two panes, no duplication");
var sampleUv = new Vector2(.34f,.49f);
Near(labels.Single(t=>t.Contains(sampleUv)).PointAt(sampleUv),centre+shift,"UV goes to label in world");
Assert(!remainder.Any(t=>t.Contains(sampleUv)), "no stale icon on page");
var nextMarker = marker with { Min = new(.34f,.45f), Max = new(.39f,.54f) };
HudTile.Extract(remainder, labels, nextMarker);
float area = remainder.Concat(labels).Sum(t => (t.Max.X-t.Min.X)*(t.Max.Y-t.Min.Y));
Assert(Math.Abs(1-area)<.00001f, "overlapping labels preserve the page area");
Near(remainder.Single(t=>t.Contains(map)).PointAt(map),p0,"minimap stable");
var rear = marker with { Centre = -centre };
var rearPage = parts.Tiles.ToList();
var behind = new List<HudTile>();
HudTile.Extract(rearPage, behind, rear);
Assert(!rearPage.Any(t=>t.Contains(sampleUv)) && rear.Contains(sampleUv), "turning away keeps marker off the page");
Near(behind.Single(t=>t.Contains(sampleUv)).PointAt(sampleUv),-centre,"marker behind viewer stays world bound");
// Bounds measured on the isolated native HUD near the HQ and resource sites.
var screen = new Vector2(2560,1440);
void TestBadge(Badge profile, Vector2 px, Vector2 extents)
{
    var (lo,hi) = profile.Bounds(px,screen);
    Assert(profile.Valid && HudTile.Inside((px - extents) / screen,lo,hi) &&
        HudTile.Inside((px + extents) / screen,lo,hi),"includes full native art");
    var anchor = new Vector3(4,3,6);
    var label = profile.Place(lo,hi,anchor,default,Vector3.UnitX,Vector3.UnitY);
    Near(label.PointAt(px/screen),anchor,"world anchor fixed at native pixel");
    var scaled = profile.Bounds(px*.75f,screen*.75f);
    Assert(Vector2.Distance(scaled.Min,lo)<.00001f && Vector2.Distance(scaled.Max,hi)<.00001f,"1080p same coverage");
}
TestBadge(new(136,108,30,.10f),new(1285,1066),new(45,19));
TestBadge(new(152,176,36,.115f),new(1267,833),new(58,25));
TestBadge(new(152,176,36,.115f),new(1290,822),new(58,25));
var drag = new Cursor(1,new(Surface.World,new(1024,878)),Button.Select,0);
// Project the four corners from the cyclopean eye, not the desktop camera.
{
    var eyeBox = new Vector3(3,7,-2);
    var pointer = new Vector3(8,0,11);
    var startBox = new Vector3(-2,2,5);
    var axis = Vector3.Normalize(pointer-eyeBox);
    var wristUp = Vector3.Normalize(new Vector3(.3f,1,0));
    var horizontal = Vector3.Normalize(Vector3.Cross(wristUp,axis));
    var vertical = Vector3.Cross(axis,horizontal);
    Vector2 ViewBox(Vector3 p)
    {
        var v = p-eyeBox;
        return new Vector2(Vector3.Dot(v,horizontal),Vector3.Dot(v,vertical))/Vector3.Dot(v,axis);
    }
    Assert(HeadBox.TryCreate(eyeBox,wristUp,startBox,pointer,out var box), "oblique drag");
    var a = ViewBox(startBox);
    Assert(box.Start == startBox && box.End == pointer, "both terrain anchors are exact");
    Assert(Vector2.Distance(ViewBox(box.Across),new(0,a.Y)) < 1e-5f &&
        Vector2.Distance(ViewBox(box.Along),new(a.X,0)) < 1e-5f, "both other corners are square in head space");
    Assert(box.Contains((pointer+startBox)/2) && box.Contains(startBox) && box.Contains(pointer) &&
        box.Contains(eyeBox + 3*((pointer+startBox)/2-eyeBox)), "same rays select at any depth");
    Assert(!box.Contains(eyeBox-axis) && !box.Contains(eyeBox+axis-horizontal*a.X), "exclude rear and outside");
    Assert(!HeadBox.TryCreate(eyeBox,wristUp,eyeBox-axis,pointer,out _) &&
        !HeadBox.TryCreate(eyeBox,wristUp,startBox,eyeBox,out _) &&
        !HeadBox.TryCreate(eyeBox,axis,startBox,pointer,out _) &&
        !HeadBox.TryCreate(eyeBox,wristUp,new(float.NaN,1,1),pointer,out _), "invalid geometry falls back");
}
Assert(DragOutline.Requested(drag,true) && !DragOutline.Requested(drag,false) &&
    !DragOutline.Requested(drag with { Button=Button.Up },true) &&
    DragOutline.Requested(drag with { Button=Button.Order },true) &&
    !DragOutline.Requested(drag with { Button=Button.Order, Hit=new(Surface.Ui,default) },true) &&
    !DragOutline.Requested(drag with { Hit=new(Surface.Ui,default) },true),"both world rectangles, no UI");
Assert(DragOutline.Plane(new(10,10,1),Vector3.Normalize(new Vector3(0,-1,1)),2,100,out var plane),"ground fallback");
Near(plane,new(10,2,9),"ray follows native projection");
Assert(!DragOutline.Plane(centre,Vector3.UnitZ,0,50,out _) &&
    !DragOutline.Plane(centre,Vector3.UnitY,-1,50,out _) &&
    !DragOutline.Plane(centre,-Vector3.UnitY,-100,50,out _),"no invalid plane hit");
{
    var dashboard = new Dashboard(1.5f, .045f, .055f, .405f, .56f, .5f, 2.5f, .09f);
    var dash = new HudParts();
    void Layout() => dash.Place(centre, identity, size, dashboard: dashboard);
    Layout();
    Assert(dash.Modular, "dashboard active");
    for (int i = 0; i < 80; ++i)
    for (int j = 0; j < 45; ++j)
    {
        Vector2 uv = new((i+.5f)/80, (j+.5f)/45);
        Assert(dash.Tiles.Count(t => t.Contains(uv)) == 1, "dashboard preserves every pixel once");
    }
    var home = dash.Tiles.ToArray();
    var mapTile = home[HudParts.Map];
    var resource = home[HudParts.Resources];
    var card = home[2];
    var strip = home[HudParts.Roster];
    // A tracked grip starts in a different frame than the pointing ray.
    // Move and roll it with the second hand idle, resize, then resume.
    var turned = wrist with { Orientation=yaw };
    dash.Step(1,HudParts.Map,-1,turned,default,centre);
    Near(dash.Tiles[0].Centre,mapTile.Centre,"no jump on pickup");
    turned = turned with { Position=wrist.Position+shift, Orientation=roll*yaw };
    dash.Step(1,-1,-1,turned,default,centre);
    Near(dash.Tiles[0].Right,Vector3.Transform(mapTile.Right,roll),"relative wrist rotation in dashboard");
    Near(dash.Tiles[2].Centre,card.Centre,"other panel stays parked");
    dash.Step(3,-1,-1,turned,wrist);
    turned = turned with { Orientation=identity };
    dash.Step(3,-1,-1,turned,wrist);
    var resized = dash.Tiles[0];
    dash.Step(1,-1,-1,turned,default);
    Near(dash.Tiles[0].Up,resized.Up,"resize to single grip rebases orientation");
    dash.Step(0,-1,-1,turned,default);
    Layout();
    Near(dash.Tiles[0].Up,resized.Up,"roll persists after release and relayout");
    dash.Reset();
    Layout();
    // r02 squad and HQ tips span x=1649..2059, y=940..1207 from the top.
    // Compare both sides of the native card seam.
    var sideTip = dash.CommandExtension(new(.867f,.291f), new(.64f,.16f));
    Assert(sideTip.HasValue && !dash.CommandExtension(roster, new(.64f,.16f)).HasValue,
        "only an active command hover takes the tooltip gutter");
    foreach (var px in new[] {new Vector2(1649,1440-940),new Vector2(1700,1440-1207)})
    {
        var uv = px / new Vector2(2560,1440);
        Assert(sideTip.Value.Contains(uv),"measured tooltip reaches command extension");
        Near(sideTip.Value.PointAt(uv),card.PointAt(uv),"wide tip continues on command plane");
    }
    // Cinder's Pit, 2560x1440. A tall construction tip crosses a
    // shortened card at y=504, and production crosses its left edge.
    var shortHud = new HudParts();
    shortHud.Place(centre,identity,size,dashboard: dashboard with { CardTop = .35f });
    var construction = new Vector2(.904f,.11f);
    var tipPixels = new Vector2(2560,1440);
    var lo = new Vector2(2051,371)/tipPixels;
    var hi = new Vector2(2486,711)/tipPixels;
    var head = new Vector2(2260,684)/tipPixels;
    var cost = new Vector2(2260,408)/tipPixels;
    var building = shortHud.CommandTooltip(construction,lo,hi);
    var source = shortHud.Tiles.ToList();
    var pieces = new List<HudTile>();
    HudTile.ExtractPopup(source,pieces,building.Value);
    Assert(pieces.Any(t=>t.Contains(head)) && pieces.Any(t=>t.Contains(cost)),
        "building header and cost travel together across the upper card edge");
    Assert(!source.Any(t=>t.Contains(head) || t.Contains(cost)), "no tooltip fragment on original page");
    var shortCard = shortHud.Tiles[2];
    Near(pieces.Single().PointAt(head),shortCard.PointAt(head),"header above command card");
    Near(pieces.Single().PointAt(cost),shortCard.PointAt(cost),"cost on command card");
    source = shortHud.Tiles.Take(HudParts.Modules).ToList();
    pieces.Clear();
    HudTile.ExtractPopup(source,pieces,building.Value);
    Assert(pieces.Single().Contains(head),"a hidden backdrop cannot cut the tooltip");
    Assert(!shortHud.CommandTooltip(roster,lo,hi).HasValue &&
           !shortHud.CommandTooltip(construction,hi,lo).HasValue &&
           !shortHud.CommandTooltip(construction,default,Vector2.One).HasValue,
           "ignore unrelated panels, empty bounds and a root covering the button");
    var production = dash.CommandTooltip(order,new Vector2(1637,232)/tipPixels,new Vector2(2073,500)/tipPixels);
    Assert(production.HasValue && production.Value.Contains(new Vector2(1637,290)/tipPixels),
        "production extends past the old left limit");
    shortHud.Step(1,2,-1,wrist,default,centre);
    shortHud.Step(1,-1,-1,wrist with { Orientation=roll, Position=wrist.Position+shift },default,centre);
    var otherHand = wrist with { Position=wrist.Position + Vector3.UnitX*.2f };
    shortHud.Step(3,-1,-1,wrist,otherHand);
    shortHud.Step(3,-1,-1,wrist,otherHand with { Position=wrist.Position+Vector3.UnitX*.3f });
    var movedTip = shortHud.CommandTooltip(construction,lo,hi).Value;
    Near(movedTip.PointAt(head),shortHud.Tiles[2].PointAt(head),"parked card carries the full title");
    Near(movedTip.Right,Vector3.Transform(building.Value.Right,roll)*1.5f,
        "whole construction tooltip inherits command rotation and scale");
    var edge = new Vector2(card.Min.X,.31f);
    Near(sideTip.Value.PointAt(edge),card.PointAt(edge),"seam coincides exactly");
    Assert(!dash.CommandExtension(order,new(.9f,.16f)).HasValue,"invalid extension disabled");
    // The opening world drag in dashboard-20261213/r01 instead reached
    // these native roster pixels on the original centred strip (2560x1440).
    foreach (var pixel in new[] { new Vector2(1100.0281f,68.554054f), new Vector2(1274.2852f,195.8925f) })
    {
        var previous = strip with { Centre = centre };
        var intercept = previous.PointAt(pixel / new Vector2(2560,1440));
        Assert(intercept.Y > (strip.Centre + strip.Up).Y + (.02f+.09f)*dashboard.Scale,
            "opening battlefield drag clears roster and hotkeys");
    }
    Near(resource.Centre-resource.Up, mapTile.Centre+mapTile.Up+dashboard.Gap*Vector3.UnitY, "resources stacked over minimap");
    Assert(mapTile.Centre.X < strip.Centre.X && strip.Centre.X < card.Centre.X, "left, centre, right");
    Assert(card.Contains(new(.789f,.085f)) && card.Contains(new(.95f,.5f)) &&
        resource.Contains(new(.235f,.98f)) && strip.Contains(new(.48f,.178f)), "measured 16:9 controls inside intended panels");
    for (int i = 0; i < HudParts.Modules; i++)
    {
        var tile = home[i];
        Assert(Math.Abs(dash.Magnification(i)-1.5f)<.0001f, "50% larger control");
        var tab = dash.Tab(i, new(.14f,.032f));
        Assert(tab.Raycast(default, Vector3.Normalize(tab.Centre), out var local, out _) &&
            Vector2.Distance(local, new(.5f)) < .0001f, "grip tab matches geometry");
        foreach (float x in new[] { -.16f, .16f })
        {
            var start = new Vector3(x,-.13f,.08f);
            var uv = Vector2.Lerp(tile.Min,tile.Max,.37f);
            var dir = Vector3.Normalize(dash.PointAt(uv)-start);
            Assert(dash.Pick(start,dir,tile.Contains,out var hit,out _) == i &&
                Vector2.Distance(hit,uv)<.0001f, "either laser targets original native pixel");
        }
    }
    var dragHand = hand with { Aim = Vector3.Normalize(mapTile.Centre) };
    var second = hand with { Position = Vector3.UnitX*.2f };
    Assert(!dash.Step(3,0,0,dragHand,second), "simultaneous grips still zoom world");
    dash.Step(0,-1,-1,default,default);
    Assert(dash.Step(1,0,-1,dragHand,second), "grip first then stretch");
    Assert(dash.Step(3,-1,-1,dragHand,second), "second grip joins panel");
    dash.Step(3,-1,-1,dragHand,second with {Position=Vector3.UnitX*.3f});
    Near(dash.Tiles[0].Right,mapTile.Right*1.5f,"resize isolated panel");
    Near(dash.Tiles[0].Centre,mapTile.Centre,"resize about own centre");
    Near(dash.Tiles[3].Centre,resource.Centre,"resource independent");
    dash.Step(3,-1,-1,dragHand,second with {Position=Vector3.UnitX*2});
    Near(dash.Tiles[0].Right,mapTile.Right*2.5f,"resize upper clamp");
    dash.Step(3,-1,-1,dragHand,second with {Position=Vector3.UnitX*.1f});
    Near(dash.Tiles[0].Right,mapTile.Right*.5f,"resize lower clamp");
    dash.Step(1,0,-1,dragHand,second);
    var behindHand = dragHand with { Aim = Vector3.Transform(dragHand.Aim,yaw), Position = shift };
    dash.Step(1,-1,-1,behindHand,second);
    dash.Step(0,-1,-1,behindHand,second);
    Assert(dash.Changed, "release ready for persistence");
    var data = dash.SaveLayout();
    Assert(!dash.Changed, "write once");
    var parked = dash.PointAt(map);
    var parkedUp = dash.Tiles[0].Up;
    Assert(Math.Abs(parkedUp.Length()-mapTile.Up.Length()*.5f)<.0001f,"carry resized height through laser sweep");
    dash.Reset();
    Layout();
    Near(dash.PointAt(map),mapTile.PointAt(map),"reset original map");
    Assert(!dash.RestoreLayout("bad") && !dash.RestoreLayout("{}"), "invalid saves ignored");
    Assert(dash.RestoreLayout(data),"layout reload");
    Layout();
    Near(dash.PointAt(map),parked,"restored pose and scale");
    Near(dash.Tiles[0].Up,parkedUp,"restore exact released tilt and height");
    dash.Reset();
    Layout();
    var dock = card.Centre + card.Up + resource.Up + Vector3.UnitY*dashboard.Gap;
    dash.Step(2,-1,3,default,hand);
    dash.Step(2,-1,-1,default,hand with {Position=dock-resource.Centre+.01f*Vector3.UnitX});
    dash.Step(0,-1,-1,default,hand);
    Layout();
    Near(dash.Tiles[3].Centre,dock,"snap on release");
    Near(dash.Tiles[2].Centre,card.Centre,"card independent of resources");
    var tip = dash.Popup(new(.73f,.29f), new(.93f,.51f), order,.06f);
    Near(tip.Centre+tip.Right-tip.Up, dash.PointAt(order)-.06f*Vector3.UnitX,"popup beside hovered control");
    var backdrop = dash.Tiles.ToList();
    var floating = new List<HudTile>();
    HudTile.Extract(backdrop,floating,tip);
    Assert(floating.Count >= 2 && Math.Abs(floating.Concat(backdrop).Sum(t =>
        (t.Max.X-t.Min.X)*(t.Max.Y-t.Min.Y))-1)<.00001f,"cross-panel tooltip reassembled once");
    dash.Step(1,1,-1,hand,default);
    dash.Step(1,-1,-1,hand with {Position=shift},default);
    dash.Step(0,-1,-1,hand,default);
    Layout();
    Near(dash.Tiles[1].Centre,strip.Centre+shift,"independent roster");
    {
        // Tactical pause dims the whole HUD; the hidden areas between panels must not catch the laser.
        int back = HudParts.Modules;
        var target = dash.Tiles[back].Centre;
        Assert(dash.Pick(default, Vector3.Normalize(target), _ => true, out _, out _) == back, "backdrop is pickable in play");
        dash.BackdropHidden = true;
        Assert(dash.Pick(default, Vector3.Normalize(target), _ => true, out _, out _) < HudParts.Modules, "paused backdrop never catches the laser");
        Assert(dash.Pick(default, Vector3.Normalize(dash.Tiles[1].Centre), _ => true, out _, out _) == 1, "paused panels stay usable");
        dash.BackdropHidden = false;
    }
    dash.Step(1,HudParts.Whole,-1,hand,default);
    dash.Step(1,-1,-1,hand with {Position=shift},default);
    dash.Step(0,-1,-1,hand,default);
    var all = dash.SaveLayout();
    dash.Reset(); Layout();
    Assert(dash.RestoreLayout(all),"restore page plus individually moved panels");
    Layout();
    Near(dash.Tiles[1].Centre,strip.Centre+2*shift,"roster travels with page");
    Near(dash.Tiles[3].Centre,dock+shift,"snapped resources travel with page");
    Near(dash.Tiles[2].Centre,card.Centre+shift,"unpinned commands travel with page");
    Near(dash.CommandExtension(order,new(.64f,.16f)).Value.PointAt(edge),
        card.PointAt(edge)+shift,"tooltip follows moved card");
    dash.Place(centre,identity,size);
    Assert(!dash.Modular,"disable dashboard");
    Near(dash.PointAt(order),buttonPoint,"native layout restored");
    dash.Reset();
    Layout();
    var hotkeys = new GroupBar(.135f,.021f,strip.Up.Length()+.0975f);
    for (int i = 1; i <= GroupBar.Count; i++)
    {
        var probe = dash.AboveRoster(new(.5f+(i-3)*.104f/size.X,1.077f))-strip.Centre;
        Assert(hotkeys.Pick(new(probe.X,probe.Y))==i,"legacy probes reach enlarged roster hotkeys");
    }
    dash.RosterClearance = hotkeys.Height + hotkeys.Size/2 - strip.Up.Length();
    var aboveKeys = strip.Centre + strip.Up + resource.Up + Vector3.UnitY*(dashboard.Gap+dash.RosterClearance);
    dash.Step(1,HudParts.Resources,-1,hand,default);
    dash.Step(1,-1,-1,hand with {Position=aboveKeys-resource.Centre+.01f*Vector3.UnitX},default);
    dash.Step(0,-1,-1,hand,default);
    Layout();
    Near(dash.Tiles[3].Centre,aboveKeys,"snap above hotkeys");
    var tabAbove = dash.Tab(3,new(.14f,.032f));
    Assert((tabAbove.Centre-tabAbove.Up).Y > strip.Centre.Y+hotkeys.Height+hotkeys.Size/2,"panel tab clears hotkeys");
    dash.Reset();
    Layout();
    dash.Step(1,0,-1,hand,default);
    dash.Step(3,-1,-1,hand,second);
    dash.Step(2,-1,-1,default,second);
    Assert(!dash.Changed && dash.Held < 0 && dash.Step(2,-1,1,default,second),"lost owner cannot save or pass grip to table");
    dash.Step(0,-1,-1,default,default);
    dash.Place(centre,identity,size,dashboard:dashboard with {Scale=float.NaN});
    Assert(!dash.Modular,"invalid dashboard scale falls back");
    dash.Reset();
    var pitch = Quaternion.CreateFromAxisAngle(Vector3.UnitX,38*MathF.PI/180);
    var seat = Vector3.Transform(centre-.05f*Vector3.UnitY,pitch);
    dash.Place(seat,pitch,size,dashboard:dashboard);
    foreach (var tile in dash.Tiles.Take(HudParts.Modules))
    foreach (float eyeX in new[] { -.032f, .032f })
    foreach (float u in new[] { .02f,.98f })
    foreach (float v in new[] { .02f,.98f })
    {
        var o = Vector3.UnitX*eyeX;
        var uv = tile.Min + new Vector2(u,v)*(tile.Max-tile.Min);
        var ray = Vector3.Normalize(tile.PointAt(uv)-o);
        Assert(ray.Z > 0 && ray.Y < 0 && tile.Raycast(o,ray,out var projected,out _) &&
            Vector2.Distance(projected,uv)<.0001f, "both eyes project corners below the horizon");
    }
}
TagStyle Style(float degrees, bool selected=false) =>
    TagStyle.For(Vector3.Transform(Vector3.UnitZ,Quaternion.CreateFromAxisAngle(Vector3.UnitY,degrees*MathF.PI/180)),
        Vector3.UnitZ,selected,60,20,.5f,.4f);
Assert(Style(0)==new TagStyle(1,1) && Style(29)==Style(0),"full detail within half cone");
Assert(Math.Abs(Style(40).Size-.75f)<.0001f && Math.Abs(Style(-40).Alpha-.7f)<.0001f,"smooth rolloff");
Assert(Style(59).Size==.5f && Style(59,true)==Style(0),"keep selection full sized");
Assert(Style(110,true)==default && Style(-110)==default,"reject behind");
Assert(TagStyle.For(Vector3.UnitX,Vector3.UnitZ,false,0,20,.5f,.4f)==Style(0),"off preserves original");
for (int mask=0;mask<32;mask++)
    Assert(TagStyle.AllowExtra((mask&1)!=0,(mask&2)!=0,(mask&4)!=0,(mask&8)!=0,(mask&16)!=0?1:0)==(mask==27),
        "only explicitly visible, active, non-fogged models");
Assert(Style(55).Readable(.82f,.85f)==new TagStyle(.82f,.85f) &&
    Style(110).Readable(.82f,.85f)==default, "readable side labels never revive behind the viewer");
foreach (float distance in new[]{.4f,1f,5f,20f})
{
    var distanceBadge = new Badge(80,82,12,.064f).Place(default,Vector2.One,Vector3.UnitZ*distance,
        default,Vector3.UnitX,Vector3.UnitY);
    Assert(MathF.Abs(2*distanceBadge.Right.Length()/distance-.064f)<.0001f,"constant angular health width");
}
Assert(LabelSet.Progress(.4f,true,-1,0) == .4f, "own capture survives loss of desktop label");
Assert(LabelSet.Progress(.4f,false,.38f,.5f) == .38f, "respect game disclosure for other players");
Assert(LabelSet.Progress(.4f,false,.38f,0) < 0 && LabelSet.Progress(.4f,false,-1,1) < 0,
    "known neutral point cannot disclose hidden opponent progress");
Assert(LabelSet.Progress(-1,true,1,1) < 0, "finished capture immediately drops stale arc");
var liveTags = new LabelSet();
Assert(liveTags.Add(7,true,false,true), "live health survives zero desktop opacity");
Assert(!liveTags.Add(7,true,false,true), "one marker per entity including duplicate models");
liveTags.Consider(7,0,400);
liveTags.Consider(7,1,.1f);
liveTags.Consider(7,2,.1f);
Assert(liveTags.Index(7)==0 && liveTags.Crop(7)==1, "prefer current squad icon to a stale duplicate");
liveTags.Clear();
Assert(liveTags.Index(7)<0, "never reuse the last visible crop");
Assert(!liveTags.Add(7,true,true,true) && !liveTags.Add(7,false,false,true) &&
    !liveTags.Add(7,true,false,false), "fog, lost visibility and dead units disappear immediately");
Assert(liveTags.Add(7,true,false,true), "a visible replacement can appear immediately");
Console.WriteLine($"PASS {checks} HUD parts checks");
