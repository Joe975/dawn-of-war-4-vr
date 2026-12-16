using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UI;

namespace DawnOfWar4Vr.XrStereo;

// Tactical pause lays a translucent black graphic over the whole HUD. In the
// headset that turns the see-through parts of every dashboard panel into dark
// slabs over the battlefield. While the pause lasts, hide the large dark
// graphics (Hud/HidePauseDim) and restore them when it ends.
static class PauseDim
{
    static readonly List<Graphic> hidden = new();
    static readonly HashSet<string> logged = new();
    static bool active;
    public static bool Hiding => active && hidden.Count > 0;
    static float since;

    public static void Step(bool paused, bool enabled)
    {
        bool want = paused && enabled;
        if (want != active)
        {
            active = want;
            since = Time.unscaledTime;
            if (!want) Restore();
        }
        // The dim may fade in after the pause starts: scan for the first few seconds.
        if (active && Time.frameCount % 15 == 0 && Time.unscaledTime - since < 3) Hide();
        foreach (var g in hidden)
            if (g != null && g.enabled) g.enabled = false;
    }

    // Large and dark: covers most of the screen, near-black, partly transparent.
    public static bool IsDim(float width, float height, float screenW, float screenH, Color c) =>
        width >= .9f * screenW && height >= .9f * screenH && c.a > .05f && c.a < .95f &&
        Mathf.Max(c.r, Mathf.Max(c.g, c.b)) < .15f;

    static void Hide()
    {
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Graphic>()))
        {
            var g = o.TryCast<Graphic>();
            if (g == null || !g.isActiveAndEnabled || hidden.Contains(g)) continue;
            var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
            g.rectTransform.GetWorldCorners(corners);
            var canvas = g.canvas;
            var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
            Vector2 b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
            var color = g.color;
            color.a *= g.canvasRenderer.GetInheritedAlpha();
            bool large = Mathf.Abs(b.x - a.x) >= .9f * Screen.width && Mathf.Abs(b.y - a.y) >= .9f * Screen.height;
            if (large && logged.Add(Path(g.transform))) XrStereoPlugin.L.LogInfo($"Pause large graphic {Path(g.transform)} color={color} type={g.GetIl2CppType().Name}");
            if (!IsDim(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y), Screen.width, Screen.height, color)) continue;
            XrStereoPlugin.L.LogInfo($"Pause dim hidden {Path(g.transform)} color={color} size={b - a}");
            g.enabled = false;
            hidden.Add(g);
        }
    }

    static void Restore()
    {
        foreach (var g in hidden)
            if (g != null) g.enabled = true;
        hidden.Clear();
    }

    static string Path(Transform t)
    {
        string path = t.name;
        for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
        return path;
    }
}
