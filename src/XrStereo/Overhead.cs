using BepInEx.Configuration;
using Il2CppInterop.Runtime;
using UnityEngine;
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
    bool failed;
    readonly record struct Source(N2 Min, N2 Max, Vector3 World, Badge Layout, bool Selected);
    readonly record struct Extra(Vector3 World, Badge Layout, bool Selected, Color Tint, float Fraction, bool Point);
    readonly List<Extra> extra = new();
    readonly List<(HudTile tile, Extra data, float alpha)> markers = new();
    readonly List<float> alphas = new();
    ConfigEntry<float> cone, edge, peripheralScale, peripheralOpacity;
    ConfigEntry<bool> extended;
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
        Faded = Outside = Denied = 0;
        labels.Clear();
        page.Clear();
    }

    public void Capture(Camera camera)
    {
        Clear();
        if (failed || !enabled.Value) return;
        try
        {
            if (view == null && Time.unscaledTime >= scan)
            {
                scan = Time.unscaledTime + Motion.ScanInterval;
                view = UnityEngine.Object.FindObjectOfType(Il2CppType.Of<DynamicOverheadInfoWindowView>(), false)
                    ?.TryCast<DynamicOverheadInfoWindowView>();
            }
            if (view == null || !view.isActiveAndEnabled) return;
            var bars = view.ViewModel?.DynamicOverheadInfoModule?.HealthBarManager?.TryCast<HealthBarManager>()?._healthBarViewModels;
            if (bars == null) return;
            var pixels = new N2(Screen.width, Screen.height);
            var squad = new Badge(width.Value, height.Value, below.Value, angularWidth.Value);
            var building = new Badge(buildingWidth.Value, buildingHeight.Value, buildingBelow.Value, buildingSize.Value);
            var point = new Badge(pointWidth.Value, pointHeight.Value, pointBelow.Value, pointSize.Value);
            int count = bars.Count;
            bool trace = XrStereoPlugin.HeadPath.Value == "Hold" && !string.IsNullOrEmpty(Motion.ProbeRequest);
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
                    if (!extended.Value) continue;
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
                if (trace)
                    Samples.Add(new(bar.EntityId,bar.IsEnemy,resource != null ? "point" : structure != null ? "structure" : "unit",
                        p.x/Screen.width,p.y/Screen.height,bar.HealthProgressScale.x));
                if (resource != null)
                {
                    Points++;
                    if (resource.ShowCaptureProgress) Progress = resource.CaptureProgress;
                }
                if (structure != null) Structures++;
                sources.Add(new(lo, hi, world, layout,selected));
            }
        }
        catch (Exception e)
        {
            Clear();
            failed = true;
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
        var tooltip = Tooltip(parts, cursor);
        if (!tooltip.HasValue && parts.Modular && Motion.FollowTips.Value &&
            cursor.Owner >= 0 && cursor.Hit.Surface == Surface.Ui)
            tooltip = parts.CommandExtension(cursor.Hit.Pixel / new N2(Screen.width,Screen.height),
                new N2(tipLeft.Value,tipBottom.Value));
        markers.Clear();
        alphas.Clear();
        Faded = 0;
        if (sources.Count == 0 && extra.Count == 0 && !tooltip.HasValue) return;
        if (split) page.AddRange(parts.BackdropHidden && parts.Modular ? parts.Tiles.Take(HudParts.Modules) : parts.Tiles);
        else page.Add(parts.Page);
        if (tooltip.HasValue) HudTile.Extract(page, popup, tooltip.Value);
        var inverse = Quaternion.Inverse(rot);
        var across = facing * Vector3.right;
        var up = facing * Vector3.up;
        var forward = Motion.N(facing * Vector3.forward);
        TagStyle Style(Vector3 anchor,bool selected) => TagStyle.For(Motion.N(anchor-head),forward,
            selected,cone.Value,edge.Value,peripheralScale.Value,peripheralOpacity.Value);
        foreach (var source in sources)
        {
            // Behind the viewer the projection clips the billboard. Still
            // remove its old page pixels so turning cannot put it back.
            var anchor = inverse * (source.World - pos) / units;
            var style = Style(anchor,source.Selected);
            if (style.Alpha > 0 && style.Size < 1) Faded++;
            var layout = source.Layout with { AngularWidth=source.Layout.AngularWidth * style.Size };
            var tile = layout.Place(source.Min, source.Max, Motion.N(anchor),
                Motion.N(head), Motion.N(across), Motion.N(up));
            HudTile.Extract(page, labels, tile);
            while (alphas.Count < labels.Count) alphas.Add(style.Alpha);
        }
        foreach (var data in extra)
        {
            var anchor = inverse * (data.World-pos) / units;
            if (!(Vector3.Dot(anchor-head,facing*Vector3.forward)>0)) continue;
            var style = Style(anchor,data.Selected);
            if (style.Alpha <= 0) continue;
            if (style.Size < 1) Faded++;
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
            HudOverlay.Marker(tile,data.Tint,data.Fraction,data.Point,data.Selected,alpha);
    }
}
