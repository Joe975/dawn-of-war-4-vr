using BepInEx.Configuration;
using Il2CppInterop.Runtime;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Graphic = UnityEngine.UI.Graphic;
using KingArt.UI.Views;
using KingArt.Ui.Views;
using KingArt.Health;
using KingArt.UI.DynamicElements.HealthBars;
using N2 = System.Numerics.Vector2;

namespace DawnOfWar4Vr.XrStereo;

// Keep native artwork wherever a safe crop exists. The optional fallback
// uses only this tick's visible, non-fogged game models.
internal sealed class Overhead
{
    ConfigEntry<bool> enabled;
    ConfigEntry<float> width, height, below, angularWidth, margin, bottom, top;
    DynamicOverheadInfoWindowView view;
    float scan;
    float retryAfter;
    readonly record struct Source(N2 Min, N2 Max, Vector3 World, Badge Layout, bool Selected, int Id, bool Point);
    readonly record struct Extra(Vector3 World, Badge Layout, bool Selected, Color Tint, float Fraction, bool Point, int Id = -1, Color Team = default);
    readonly List<Extra> extra = new();
    readonly List<(HudTile tile, Extra data, float alpha)> markers = new();
    readonly List<float> alphas = new();
    ConfigEntry<float> cone, edge, peripheralScale, peripheralOpacity;
    ConfigEntry<bool> extended, liveLabels;
    ConfigEntry<float> squadLift, pointLift, minDetail, minAlpha, idleRingSize, pointArtSize;
    ConfigEntry<int> ringSegments;
    public int ExtraCount => markers.Count;
    public int Faded { get; private set; }
    public int Outside { get; private set; }
    public int Denied { get; private set; }
    internal readonly record struct Sample(int Id, bool Enemy, string Kind, float X, float Y, float Health);
    public readonly List<Sample> Samples = new();
    public int Structures { get; private set; }
    public int Points { get; private set; }
    public float Progress { get; private set; }
    ConfigEntry<float> buildingWidth, buildingHeight, buildingBelow, buildingSize;
    ConfigEntry<float> pointWidth, pointHeight, pointBelow, pointSize;
    readonly List<Source> sources = new();
    readonly List<HudTile> page = new(), labels = new();
    readonly List<HudTile> popup = new();
    BaseTooltipView tip;
    ConfigEntry<float> tipLeft, tipBottom;
    string lastTipProbe;
    float nextTipScan;
    bool tipFailed;
    public bool HasPopup => popup.Count != 0;
    public int Count => sources.Count;

    public void Bind(ConfigFile cfg)
    {
        enabled = cfg.Bind("Hud", "WorldLabels", true, "Move native squad, structure and resource labels into the battle.");
        cone = cfg.Bind("Hud", "LabelCone", 0f, "Full detail cone in degrees around headset forward. Try 60. Zero keeps the native size.");
        edge = cfg.Bind("Hud", "LabelFadeAngle", 20f, "Degrees beyond each side of the cone to fade into peripheral detail.");
        peripheralScale = cfg.Bind("Hud", "LabelPeripheralSize", .55f, "Relative size outside the head cone.");
        peripheralOpacity = cfg.Bind("Hud", "LabelPeripheralAlpha", .42f, "Relative opacity outside the head cone.");
        liveLabels = cfg.Bind("Hud", "LiveLabels", true, "Use visible unit and capture actors for reliable extended labels.");
        squadLift = cfg.Bind("Hud", "SquadLift", 6f, "Height above floor when no squad label anchor is available.");
        pointLift = cfg.Bind("Hud", "PointLift", 6f, "Height above floor when no capture anchor is available.");
        minDetail = cfg.Bind("Hud", "LabelMinDetail", .82f, "Minimum relative live marker size at the edge of the view.");
        minAlpha = cfg.Bind("Hud", "LabelMinAlpha", .85f, "Minimum live marker opacity in front of the viewer.");
        idleRingSize = cfg.Bind("Hud", "IdleRingSize", .7f, "Relative ring size for idle points without a native icon.");
        pointArtSize = cfg.Bind("Hud", "PointArtSize", .55f, "Relative native icon size inside a capture ring.");
        ringSegments = cfg.Bind("Hud", "RingSegments", 32, "Number of sides in the live capture progress ring.");
        extended = cfg.Bind("Hud", "ExtendedLabels", false, "Draw simple indicators for visible models beyond the safe native crop.");
        tipLeft = cfg.Bind("Hud", "CardTipLeft", .64f, "Left edge of the adjoining tooltip strip when hovering a command.");
        tipBottom = cfg.Bind("Hud", "CardTipBottom", .16f, "Bottom edge of the adjoining tooltip strip when hovering a command.");
        buildingWidth = cfg.Bind("Hud", "BuildingWidth", 136f, "Building health crop width at 1440p.");
        buildingHeight = cfg.Bind("Hud", "BuildingHeight", 108f, "Building health crop height at 1440p.");
        buildingBelow = cfg.Bind("Hud", "BuildingBelow", 30f, "Crop pixels below the native building anchor.");
        buildingSize = cfg.Bind("Hud", "BuildingSize", .10f, "Width relative to viewer distance.");
        pointWidth = cfg.Bind("Hud", "PointWidth", 152f, "Resource ring crop width at 1440p.");
        pointHeight = cfg.Bind("Hud", "PointHeight", 176f, "Resource ring and upgrade crop height at 1440p.");
        pointBelow = cfg.Bind("Hud", "PointBelow", 36f, "Crop pixels below the native point anchor.");
        pointSize = cfg.Bind("Hud", "PointSize", .115f, "Width relative to viewer distance.");
        width = cfg.Bind("Hud", "LabelWidth", 80f, "Source width at 1440p in pixels.");
        height = cfg.Bind("Hud", "LabelHeight", 82f, "Source height at 1440p in pixels.");
        below = cfg.Bind("Hud", "LabelBelow", 12f, "Source pixels below the unit anchor at 1440p.");
        angularWidth = cfg.Bind("Hud", "LabelSize", .064f, "Billboard width as a fraction of eye distance.");
        margin = cfg.Bind("Hud", "LabelSideMargin", .04f, "Protect the outer HUD edges.");
        bottom = cfg.Bind("Hud", "LabelBottom", .18f, "Keep labels on the page below this screen fraction.");
        top = cfg.Bind("Hud", "LabelTop", .87f, "Keep labels on the page above this screen fraction.");
    }

    public void Clear()
    {
        popup.Clear();
        Structures = Points = 0;
        Progress = -1;
        sources.Clear();
        extra.Clear();
        markers.Clear();
        alphas.Clear();
        Samples.Clear();
        liveIds.Clear();
        live.Clear();
        Readings.Clear();
        Faded = Outside = Denied = 0;
        labels.Clear();
        page.Clear();
    }

    // Rebuild from presentation actors every frame. Never retain a last-known
    // health value or position across visibility, ownership or battle changes.
    readonly LabelSet liveIds = new();
    readonly List<Extra> live = new();
    readonly HashSet<int> drawn = new();
    readonly List<HudTile> stale = new(), discarded = new();
    Il2CppStructArray<int> unitKeys, pointKeys;
    bool liveWarned;
    public readonly List<object> Readings = new();

    void CaptureLive(HealthBarManager manager, HealthBarViewModel provider, Badge squad, Badge point, bool trace)
    {
        var entities = manager.EntityService;
        var combat = manager.CombatSystemService;
        var units = provider.UnitService;
        var conquer = provider.ConquerService;
        var spatial = entities?.SpatialService;
        var battle = entities?.BattleManager?.TryCast<KingArt.Battle.BattleManager>();
        if (battle == null || spatial == null) return;
        var registered = manager._healthBarViewModelsByEntityId;
        var garrison = KingArt.BattleLib.Battle.ManableStructureSystem;
        void Add(int id, bool isPoint)
        {
            var layout = isPoint ? point : squad;
            if (id < 0 || !layout.Valid || liveIds.Contains(id) || !entities.DoesEntityStillExist(id)) return;
            bool visible = entities.IsVisibleInFogOfWar(id, out bool fog);
            if (!visible || fog) { Denied++; return; }
            if (!spatial.TryGetFloorPosition(id, out var floor) || !float.IsFinite(floor.sqrMagnitude)) return;
            bool neutral = battle.IsNeutral(id);
            Color team = neutral ? Color.white : battle.GetBattleSlotColor(entities.GetVisualBattleSlotId(id), false);
            Color tint = team;
            float amount;
            bool ownCapture = false;
            bool selected = manager.CachedMainSelectedEntityId == id;
            if (isPoint)
            {
                if (!conquer.IsConquerable(id, out var key)) return;
                amount = conquer.IsBeingConquered(key) ? conquer.GetConquerProgress(key) : -1;
                if (amount >= 0)
                {
                    var slot = conquer.GetProgressBattleSlotId(key);
                    ownCapture = slot.Equals(battle.LocalPlayerBattleSlotId);
                    tint = battle.GetBattleSlotColor(slot, false);
                }
            }
            else
            {
                if (!entities.IsSelectable(id) || garrison?.IsInManableStructure(id) == true ||
                    !combat.TryGetHealthRatio(id, out amount) || !(amount > 0)) return;
            }
            if (!float.IsFinite(amount)) return;
            var world = floor + Vector3.up * (isPoint ? pointLift.Value : squadLift.Value);
            float opacity = -1, native = -1;
            if (registered != null && registered.ContainsKey(id))
            {
                var list = registered[id];
                for (int i = 0; i < list.Count; i++)
                {
                    var bar = list[i];
                    if (bar == null || bar.EntityId != id) continue;
                    var resource = bar.TryCast<CapturePointHealthBarViewModel>();
                    if (isPoint ? resource == null : bar.TryCast<UnitHealthBarViewModel>() == null) continue;
                    selected |= bar.IsSelected || bar.IsSelectedSecond;
                    if (bar.Opacity <= opacity) continue;
                    opacity = bar.Opacity;
                    var anchor = bar.GetPosition();
                    if (float.IsFinite(anchor.sqrMagnitude) && anchor.y > floor.y)
                        world = new Vector3(floor.x, anchor.y, floor.z);
                    native = isPoint ? (resource.ShowCaptureProgress ? resource.CaptureProgress : -1) :
                        bar.HealthProgressScale.x;
                }
            }
            if (isPoint) amount = LabelSet.Progress(amount, ownCapture, native, opacity);
            if (!liveIds.Add(id, visible, fog, isPoint || amount > 0)) return;
            live.Add(new(world, layout, selected, tint, amount, isPoint, id, team));
            if (trace) Readings.Add(new { id, isPoint, amount, native, opacity, selected,
                x = world.x, y = world.y, z = world.z, owner = entities.IsOwner(id), neutral });
        }
        // Copy integer keys into reusable arrays. Never walk a mutable simulation pool.
        var points = conquer?.ConquerSystemActor?._entityIdToActorId;
        if (points != null && points.Count > 0)
        {
            int count = points.Count;
            if (pointKeys == null || pointKeys.Length < count) pointKeys = new Il2CppStructArray<int>(count);
            points.Keys.CopyTo(pointKeys,0);
            for (int i = 0; i < count; i++) Add(pointKeys[i],true);
        }
        var roster = units?.UnitSystemActor?._entityIdToUnitActorId;
        if (roster != null && combat != null && roster.Count > 0)
        {
            int count = roster.Count;
            if (unitKeys == null || unitKeys.Length < count) unitKeys = new Il2CppStructArray<int>(count);
            roster.Keys.CopyTo(unitKeys,0);
            for (int i = 0; i < count; i++) Add(unitKeys[i],false);
        }
    }

    public void Capture(Camera camera)
    {
        Clear();
        if (Time.unscaledTime < retryAfter || !enabled.Value) return;
        try
        {
            if (view == null && Time.unscaledTime >= scan)
            {
                scan = Time.unscaledTime + Motion.ScanInterval;
                view = UnityEngine.Object.FindObjectOfType(Il2CppType.Of<DynamicOverheadInfoWindowView>(), false)
                    ?.TryCast<DynamicOverheadInfoWindowView>();
            }
            if (view == null || !view.isActiveAndEnabled) return;
            var manager = view.ViewModel?.DynamicOverheadInfoModule?.HealthBarManager?.TryCast<HealthBarManager>();
            var bars = manager?._healthBarViewModels;
            if (bars == null) return;
            var pixels = new N2(Screen.width, Screen.height);
            var squad = new Badge(width.Value, height.Value, below.Value, angularWidth.Value);
            var building = new Badge(buildingWidth.Value, buildingHeight.Value, buildingBelow.Value, buildingSize.Value);
            var point = new Badge(pointWidth.Value, pointHeight.Value, pointBelow.Value, pointSize.Value);
            int count = bars.Count;
            bool trace = XrStereoPlugin.HeadPath.Value == "Hold" && !string.IsNullOrEmpty(Motion.ProbeRequest);
            if (liveLabels.Value && extended.Value && GameBuild.SupportsSquads(XrStereoPlugin.VerifiedBuild) && count > 0)
            {
                try
                {
                    for (int i = 0; i < count; i++)
                    {
                        var provider = bars[i];
                        if (provider == null) continue;
                        CaptureLive(manager, provider, squad, point, trace);
                        break;
                    }
                }
                catch (Exception e)
                {
                    liveIds.Clear();
                    live.Clear();
                    Readings.Clear();
                    if (!liveWarned) XrStereoPlugin.L.LogWarning($"Live labels unavailable: {e.Message}");
                    liveWarned = true;
                }
            }
            for (int i = 0; i < count; i++)
            {
                var bar = bars[i];
                if (bar == null || bar.EntityId < 0 || bar.Opacity <= 0) continue;
                var world = bar.Position;
                var p = camera.WorldToScreenPoint(world);
                // Both requisition and power use the same animated native ring.
                // Follow its replacement model when ownership changes.
                var resource = bar.TryCast<CapturePointHealthBarViewModel>();
                var structure = resource == null ? bar.TryCast<StructureHealthBarViewModel>() : null;
                Badge layout;
                if (resource != null) layout = point;
                else if (structure != null)
                {
                    if (!structure.DisplayOverhead) continue;
                    layout = building;
                }
                else if (bar.TryCast<UnitHealthBarViewModel>() != null) layout = squad;
                else continue;
                if (!layout.Valid) continue;
                var (lo, hi) = layout.Bounds(new(p.x,p.y), pixels);
                // Preserve fixed UI, especially the map, commands, and tooltip column.
                bool outside = !(p.z > 0) || lo.X < margin.Value || hi.X > 1-margin.Value ||
                    lo.Y < bottom.Value || hi.Y > top.Value ||
                    (lo.Y < Motion.ControlCut.Value && (lo.X < Motion.MapCut.Value || hi.X > Motion.TooltipCut.Value));
                bool selected = (cone.Value > 0 || extended.Value) && (bar.IsSelected || bar.IsSelectedSecond);
                if (outside)
                {
                    Outside++;
                    if (!extended.Value || liveIds.Contains(bar.EntityId)) continue;
                    var service = bar.EntityService;
                    if (service == null) continue;
                    bool visible = service.IsVisibleInFogOfWar(bar.EntityId, out bool fog);
                    bool display = resource != null || structure != null || bar.TryCast<UnitHealthBarViewModel>().DisplayOverhead;
                    if (!TagStyle.AllowExtra(extended.Value, visible, fog, display, bar.Opacity)) { Denied++; continue; }
                    float amount = resource != null ? (resource.ShowCaptureProgress ? resource.CaptureProgress : -1) :
                        bar.HasDamageModel ? bar.HealthProgressScale.x : -1;
                    var tint = resource != null ? resource.ResourceIconColor : bar.HealthProgressColor;
                    if (float.IsFinite(amount)) extra.Add(new(world,layout,selected,tint,amount,resource != null));
                    continue;
                }
                int index = liveIds.Index(bar.EntityId);
                if (index >= 0)
                {
                    var current = live[index];
                    liveIds.Consider(bar.EntityId, sources.Count, (current.World - world).sqrMagnitude);
                    world = current.World;
                    selected = current.Selected || current.Point && current.Fraction >= 0;
                }
                if (trace)
                    Samples.Add(new(bar.EntityId,bar.IsEnemy,resource != null ? "point" : structure != null ? "structure" : "unit",
                        p.x/Screen.width,p.y/Screen.height,bar.HealthProgressScale.x));
                if (resource != null)
                {
                    Points++;
                    if (resource.ShowCaptureProgress) Progress = resource.CaptureProgress;
                }
                if (structure != null) Structures++;
                sources.Add(new(lo, hi, world, layout, selected, bar.EntityId, resource != null));
            }
            extra.AddRange(live);
        }
        catch (Exception e)
        {
            Clear();
            view = null;
            retryAfter = Time.unscaledTime + Motion.ScanInterval;
            XrStereoPlugin.L.LogWarning($"Keeping native labels on page: {e.Message}");
        }
    }

    public bool Moved(N2 uv)
    {
        // Pointer sampling precedes Place. Use this capture's UVs, not the
        // list of quads that will be populated later for the stereo pair.
        foreach (var label in sources)
            if (HudTile.Inside(uv, label.Min, label.Max)) return true;
        return false;
    }

    // This canvas has no BaseTooltipView. Its faction-specific outer
    // frame encloses the title, body, costs and production icons. Cache
    // the objects, but measure the frame again as the contents change.
    Canvas commandCanvas;
    Graphic commandFrame;
    Il2CppStructArray<Vector3> corners;
    float nextCommandScan;
    string lastCommandProbe;

    static Canvas FindCommandCanvas()
    {
        // The tooltip itself can be inactive until the hover delay ends.
        foreach (var obj in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Canvas>()))
        {
            if (obj.name != "ContextMenuTooltip_UIArt") continue;
            var canvas = obj.TryCast<Canvas>();
            if (canvas == null) continue;
            var parent = canvas.transform.parent;
            if (parent != null && parent.name == "EntityContextMenu" && parent.gameObject.activeInHierarchy)
                return canvas;
        }
        return null;
    }

    static Graphic FindCommandFrame(Canvas canvas)
    {
        foreach (var obj in canvas.gameObject.GetComponentsInChildren(Il2CppType.Of<Graphic>(), false))
        {
            var g = obj.TryCast<Graphic>();
            if (g == null || !g.isActiveAndEnabled || !g.name.StartsWith("OuterFrame", StringComparison.Ordinal)) continue;
            var parent = g.transform.parent;
            if (parent != null && parent.name == "UIArt_FrameContainer" && parent.parent == canvas.transform)
                return g;
        }
        return null;
    }

    HudTile? CommandTip(HudParts parts, N2 target)
    {
        if (!parts.OnCommandCard(target)) return null;
        try
        {
            if (commandCanvas == null)
            {
                if (Time.unscaledTime < nextCommandScan) return null;
                nextCommandScan = Time.unscaledTime + Motion.ScanInterval;
                commandCanvas = FindCommandCanvas();
            }
            if (commandCanvas == null || !commandCanvas.isActiveAndEnabled ||
                commandCanvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay) return null;
            if (commandFrame == null || !commandFrame.isActiveAndEnabled)
                commandFrame = FindCommandFrame(commandCanvas);
            if (commandFrame == null || commandFrame.canvasRenderer.GetInheritedAlpha() <= 0) return null;

            corners ??= new Il2CppStructArray<Vector3>(4);
            commandFrame.rectTransform.GetWorldCorners(corners);
            var a = corners[0];
            var b = corners[2];
            var size = new N2(Screen.width, Screen.height);
            var tile = parts.CommandTooltip(target, new N2(MathF.Floor(a.x), MathF.Floor(a.y)) / size,
                new N2(MathF.Ceiling(b.x), MathF.Ceiling(b.y)) / size);
            if (tile.HasValue && Motion.ProbeRequest != lastCommandProbe && !string.IsNullOrWhiteSpace(Motion.ProbeRequest))
            {
                lastCommandProbe = Motion.ProbeRequest;
                XrStereoPlugin.L.LogInfo($"HUD command tooltip {commandFrame.name} bounds={a}..{b} at={target}");
            }
            return tile;
        }
        catch (Exception e)
        {
            commandCanvas = null;
            commandFrame = null;
            nextCommandScan = Time.unscaledTime + Motion.ScanInterval;
            XrStereoPlugin.L.LogWarning($"Using fallback command tooltip: {e}");
            return null;
        }
    }

    // Prefer a bounded native overlay view. Place handles command cards
    // that have no independent tooltip view.
    HudTile? Tooltip(HudParts parts, Cursor cursor)
    {
        if (tipFailed || !parts.Modular || !Motion.FollowTips.Value ||
            cursor.Owner < 0 || cursor.Hit.Surface != Surface.Ui) return null;
        try
        {
            if (tip == null || !tip.gameObject.activeInHierarchy)
            {
                if (Time.unscaledTime < nextTipScan) return null;
                nextTipScan = Time.unscaledTime + Motion.ScanInterval;
                tip = UnityEngine.Object.FindObjectOfType(Il2CppType.Of<BaseTooltipView>(), false)?.TryCast<BaseTooltipView>();
            }
            if (tip == null || !tip.gameObject.activeInHierarchy) return null;
            var rect = tip.transform.TryCast<RectTransform>();
            if (rect == null) return null;
            var canvas = tip.GetComponentInParent(Il2CppType.Of<Canvas>())?.TryCast<Canvas>();
            if (canvas == null) return null;
            var bounds = rect.rect;
            if (Motion.ProbeRequest != lastTipProbe && !string.IsNullOrWhiteSpace(Motion.ProbeRequest))
            {
                lastTipProbe = Motion.ProbeRequest;
                XrStereoPlugin.L.LogInfo($"HUD tooltip {tip.name} active={tip.isActiveAndEnabled} mode={canvas.rootCanvas.renderMode} bounds={bounds} pos={rect.position} children={rect.childCount}");
            }
            if (canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay) return null;
            var size = new N2(Screen.width, Screen.height);
            var a = rect.TransformPoint(new Vector3(bounds.xMin, bounds.yMin, 0));
            var b = rect.TransformPoint(new Vector3(bounds.xMax, bounds.yMax, 0));
            // Some layout roots are only anchors. Use the visual children
            // rather than treating an empty root as the tooltip's size.
            if (bounds.width <= 0 || bounds.height <= 0)
            {
                var content = RectTransformUtility.CalculateRelativeRectTransformBounds(rect);
                a = rect.TransformPoint(content.min);
                b = rect.TransformPoint(content.max);
            }
            var min = N2.Max(default, new N2(a.x, a.y) / size);
            var max = N2.Min(N2.One, new N2(b.x, b.y) / size);
            var target = cursor.Hit.Pixel / size;
            if (!(min.X < max.X && min.Y < max.Y) || !HudTile.Inside(target, default, N2.One) ||
                HudTile.Inside(target, min, max)) return null;
            return parts.Popup(min, max, target, Motion.TipGap.Value);
        }
        catch (Exception e)
        {
            tipFailed = true;
            XrStereoPlugin.L.LogWarning($"Keeping native tooltip in place: {e.Message}");
            return null;
        }
    }

    // Compute once per stereo pair, in the same tracking frame as the lasers.
    public void Place(HudParts parts, bool split, Vector3 pos, Quaternion rot, float units, Vector3 head, Quaternion facing, Cursor cursor)
    {
        labels.Clear();
        popup.Clear();
        page.Clear();
        HudTile? tooltip = null;
        if (split && parts.Modular && Motion.FollowTips.Value &&
            cursor.Owner >= 0 && cursor.Hit.Surface == Surface.Ui)
        {
            var target = cursor.Hit.Pixel / new N2(Screen.width, Screen.height);
            tooltip = CommandTip(parts, target) ?? Tooltip(parts, cursor) ??
                parts.CommandExtension(target, new N2(tipLeft.Value, tipBottom.Value));
        }
        markers.Clear();
        alphas.Clear();
        Faded = 0;
        if (sources.Count == 0 && extra.Count == 0 && !tooltip.HasValue) return;
        if (split) page.AddRange(parts.BackdropHidden && parts.Modular ? parts.Tiles.Take(HudParts.Modules) : parts.Tiles);
        else page.Add(parts.Page);
        if (tooltip.HasValue) HudTile.ExtractPopup(page, popup, tooltip.Value);
        var inverse = Quaternion.Inverse(rot);
        var across = facing * Vector3.right;
        var up = facing * Vector3.up;
        var forward = Motion.N(facing * Vector3.forward);
        TagStyle Style(Vector3 anchor,bool selected) => TagStyle.For(Motion.N(anchor-head),forward,
            selected,cone.Value,edge.Value,peripheralScale.Value,peripheralOpacity.Value);
        drawn.Clear();
        stale.Clear();
        for (int i=0; i<sources.Count; ++i)
        {
            var source = sources[i];
            // Behind the viewer the projection clips the billboard. Still
            // remove its old page pixels so turning cannot put it back.
            var anchor = inverse * (source.World - pos) / units;
            var style = Style(anchor,source.Selected);
            bool tracked = liveIds.Contains(source.Id);
            if (tracked) style = style.Readable(minDetail.Value, minAlpha.Value);
            if (style.Alpha > 0 && style.Size < 1) Faded++;
            var layout = source.Layout with { AngularWidth=source.Layout.AngularWidth * style.Size };
            var tile = layout.Place(source.Min, source.Max, Motion.N(anchor),
                Motion.N(head), Motion.N(across), Motion.N(up));
            if (tracked && liveIds.Crop(source.Id) != i)
            {
                // Remove stale desktop pixels without stealing overlapping current art.
                stale.Add(tile);
                continue;
            }
            if (tracked && source.Point)
            {
                float scale = Math.Clamp(pointArtSize.Value, 0, 1);
                tile = tile with { Right = tile.Right*scale, Up = tile.Up*scale };
            }
            int before = labels.Count;
            HudTile.Extract(page, labels, tile);
            if (tracked && labels.Count > before) drawn.Add(source.Id);
            while (alphas.Count < labels.Count) alphas.Add(style.Alpha);
        }
        foreach (var tile in stale)
        {
            discarded.Clear();
            HudTile.Extract(page, discarded, tile);
        }
        foreach (var data in extra)
        {
            var anchor = inverse * (data.World-pos) / units;
            if (!(Vector3.Dot(anchor-head,facing*Vector3.forward)>0)) continue;
            var style = Style(anchor,data.Selected || data.Point && data.Fraction >= 0);
            if (data.Id >= 0) style = style.Readable(minDetail.Value, minAlpha.Value);
            if (style.Alpha <= 0) continue;
            if (style.Size < 1) Faded++;
            if (data.Id >= 0 && data.Point && data.Fraction < 0 && !drawn.Contains(data.Id))
                style = style with { Size = style.Size * Math.Clamp(idleRingSize.Value, 0, 1) };
            var layout = data.Layout with { AngularWidth=data.Layout.AngularWidth * style.Size };
            var tile = layout.Place(default,N2.One,Motion.N(anchor),Motion.N(head),Motion.N(across),Motion.N(up));
            markers.Add((tile,data,style.Alpha));
        }
    }

    public bool HasLabels => labels.Count > 0 || HasPopup;
    public void Draw()
    {
        for (int i=0;i<labels.Count;i++)
            if (alphas[i]>0) HudOverlay.Tile(labels[i],alphas[i]);
        foreach (var tile in page) HudOverlay.Tile(tile);
        foreach (var tile in popup) HudOverlay.Tile(tile);
    }

    public void DrawExtra()
    {
        foreach (var (tile,data,alpha) in markers)
        {
            if (data.Id >= 0)
                HudOverlay.LiveMarker(tile, data.Team, data.Tint, data.Fraction, data.Point, data.Selected,
                    alpha, drawn.Contains(data.Id), Math.Clamp(ringSegments.Value, 8, 128));
            else HudOverlay.Marker(tile,data.Tint,data.Fraction,data.Point,data.Selected,alpha);
        }
    }
}
