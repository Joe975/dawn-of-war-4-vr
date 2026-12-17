using BepInEx.Configuration;
using UnityEngine;

namespace DawnOfWar4Vr.XrStereo;

// Native input owns drag recognition and cancellation. A trigger box can
// share a head-relative projection with the squad test on release.
internal sealed class SelectionOutline
{
    readonly Vector3[] corners = new Vector3[4];
    ConfigEntry<float> thickness, contrast, fill;
    ConfigEntry<bool> headFacing;
    HeadBox? shown;
    int owner;
    public bool HeadFacing => shown.HasValue;
    CanvasRenderer hidden;
    float originalAlpha;
    bool failed;
    public bool Visible { get; private set; }
    public bool Attack { get; private set; }
    public int TargetCount { get; private set; }

    public void Bind(ConfigFile cfg)
    {
        headFacing = cfg.Bind("Hud", "HeadFacingSelection", true, "Use headset-to-pointer bounds for trigger drag drawing and squad selection.");
        thickness = cfg.Bind("Hud", "SelectionWidth", .006f, "Selection line width relative to distance. Zero uses the native rectangle.");
        contrast = cfg.Bind("Hud", "SelectionBorder", 1.85f, "Width multiplier for the dark rim.");
        fill = cfg.Bind("Hud", "SelectionFill", .12f, "Opacity of the selection tint.");
    }

    public void Clear()
    {
        shown = null;
        Visible = false;
        Attack = false;
        TargetCount = 0;
        if (hidden != null && hidden.GetAlpha() == 0) hidden.SetAlpha(originalAlpha);
        hidden = null;
    }

    public void Update(Camera camera, GamePointer mouse, Cursor cursor, bool battle,
        Vector3 pos, Quaternion rot, float units, Vector3 head, Vector3 headUp, bool cancel)
    {
        try
        {
            bool enabled = !failed && !cancel && thickness.Value > 0 && battle;
            if (enabled && headFacing.Value && shown is HeadBox last && cursor.Owner == owner &&
                cursor.Button == Button.Up && cursor.DragStart == last.Start && cursor.Grips == 0)
                mouse.EndBox(last);
            if (enabled && DragOutline.Requested(cursor, battle))
            {
                var mode = mouse.NativeDrag;
                var attack = mouse.NativeAttack;
                bool attacking = attack != null && attack.Dragging;
                var visual = attacking ? attack._attackRectVisual :
                    mode != null && mode.Dragging ? mode._selectionRectVisual : null;
                if (visual != null && visual.gameObject.activeInHierarchy)
                {
                    HeadBox? projected = null;
                    if (!attacking && headFacing.Value && cursor.DragStart is { } start)
                    {
                        if (cursor.Hit.World is { } end &&
                            HeadBox.TryCreate(Motion.N(pos + rot * head * units), Motion.N(rot * headUp), start, end, out var box) &&
                            (shown.HasValue || mouse.BeginBox(cursor.Shift)))
                            projected = box;
                        else if (cursor.Hit.World == null) projected = shown;
                    }
                    if (projected is HeadBox rect)
                    {
                        var inverse = Quaternion.Inverse(rot);
                        Vector3 Local(System.Numerics.Vector3 world) => inverse * (Motion.U(world)-pos) / units;
                        corners[0] = Local(rect.Start);
                        corners[1] = Local(rect.Across);
                        corners[2] = Local(rect.End);
                        corners[3] = Local(rect.Along);
                    }
                    else if (!Project(camera,visual,attacking ? attack._attackRectangleStartWorldSpace.y :
                        mode._selectionRectangleStartWorldSpace.y,pos,rot,units))
                    {
                        Clear();
                        return;
                    }
                    // Suppress only this visual during the VR drag. Do not
                    // disable its GameObject or change the selection handler.
                    var renderer = visual.GetComponent<CanvasRenderer>();
                    if (renderer != null)
                    {
                        if (renderer != hidden)
                        {
                            Clear();
                            hidden = renderer;
                            originalAlpha = renderer.GetAlpha();
                        }
                        renderer.SetAlpha(0);
                        shown = projected;
                        owner = cursor.Owner;
                        Attack = attacking;
                        int count = attacking ? attack._entitiesToAttack?.Count ?? 0 : 0;
                        if (attacking && !string.IsNullOrEmpty(Motion.ProbeRequest) && (!Visible || TargetCount != count))
                            XrStereoPlugin.L.LogInfo($"Motion native attack rectangle targets={count}");
                        TargetCount = count;
                        Visible = true;
                        return;
                    }
                }
            }
        }
        catch (Exception e)
        {
            failed = true;
            XrStereoPlugin.L.LogWarning($"Using the native selection rectangle: {e.Message}");
        }
        Clear();
    }

    bool Project(Camera camera, RectTransform visual, float floor, Vector3 pos, Quaternion rot, float units)
    {
        var bounds = visual.rect;
        if (bounds.width <= 0 || bounds.height <= 0) return false;
        var inverse = Quaternion.Inverse(rot);
        for (int i = 0; i < 4; i++)
        {
            var screen = visual.TransformPoint(new Vector3(i < 2 ? bounds.xMin : bounds.xMax,
                i is 1 or 2 ? bounds.yMax : bounds.yMin, 0));
            var ray = camera.ScreenPointToRay(screen);
            Vector3 world;
            if (Motion.SurfaceRay(ray, camera, out var hit)) world = hit.point;
            else if (DragOutline.Plane(Motion.N(ray.origin), Motion.N(ray.direction), floor,
                camera.farClipPlane, out var fallback)) world = Motion.U(fallback);
            else return false;
            corners[i] = inverse * (world - pos) / units;
        }
        return true;
    }

    // Called with the overlay's white texture in tracking space. Both eyes
    // share the same four ground points, independent of page placement.
    public void Draw(Vector3 eye)
    {
        if (!Visible) return;
        GL.Begin(GL.QUADS);
        try
        {
            var tint = Attack ? new Color(1,.35f,.07f) : Color.cyan;
            GL.Color(new Color(tint.r,tint.g,tint.b,Mathf.Clamp01(fill.Value)));
            foreach (var point in corners) GL.Vertex(point);
            for (int pass = 0; pass < 2; pass++)
            {
                float halfWidth = thickness.Value * .5f * (pass == 0 ? Math.Max(1, contrast.Value) : 1);
                GL.Color(pass == 0 ? Color.black : tint);
                for (int i = 0; i < corners.Length; i++)
                {
                    var a = corners[i];
                    var b = corners[(i + 1) % 4];
                    var side = Vector3.Cross(b - a, eye - a).normalized * halfWidth;
                    var start = side * (a - eye).magnitude;
                    var end = side * (b - eye).magnitude;
                    GL.Vertex(a - start);
                    GL.Vertex(a + start);
                    GL.Vertex(b + end);
                    GL.Vertex(b - end);
                }
            }
        }
        finally { GL.End(); }
    }
}
