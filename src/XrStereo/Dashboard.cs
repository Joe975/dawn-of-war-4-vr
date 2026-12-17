using System.Numerics;
using System.Text.Json;

namespace DawnOfWar4Vr.XrStereo;

// Pixel rectangles from tools/control_guide.ps1. Convert top-down artwork
// to Unity UVs at texel centres so adjacent sprites never bleed in.
internal readonly record struct DashSprite(int X, int Y, int Width, int Height)
{
    public Vector2 Min => new((X+.5f)/1280, 1-(Y+Height-.5f)/1712);
    public Vector2 Max => new((X+Width-.5f)/1280, 1-(Y+.5f)/1712);
    public static DashSprite Guide(bool open) => open ? new(0,0,1280,960) : Button(0);
    public static DashSprite Shortcut(int id) => Button(1+id-GroupBar.Army);
    public static DashSprite Reset(bool hot, float progress) =>
        new((progress >= 1 ? 3 : progress > 0 ? 2 : hot ? 1 : 0)*320,1632,320,80);
    static DashSprite Button(int index) => new(index*320,960,320,80);
    public static DashSprite Slot(int id, bool portrait) => new((id-1)*256,portrait ? 1296 : 1040,256,256);
    public static DashSprite Grip(bool page, bool hot) => new((page ? 640 : 0)+(hot ? 320 : 0),1552,320,80);
}

internal readonly record struct Dashboard(float Scale, float Gap, float SnapRange, float MapTop,
    float CardTop, float Minimum, float Maximum, float MinSpan,
    float ResourceRight = .245f, float CardLeft = .784f, float StripTop = .1875f, float RosterDrop = .44f)
{
    public bool Valid => Scale > 0 && Gap >= 0 && SnapRange >= 0 && MapTop > 0 && CardTop < 1 &&
        ResourceRight < CardLeft && CardLeft < 1 && StripTop > 0 && StripTop < CardTop &&
        Minimum > 0 && Maximum >= 1 && Minimum <= 1 && MinSpan > 0 &&
        float.IsFinite(Scale + Gap + SnapRange + Maximum + MinSpan) && float.IsFinite(RosterDrop);
}

internal sealed partial class HudParts
{
    internal const int Map = 0, Roster = 1, Resources = 3, Modules = 4;
    Dashboard? dash;
    public bool Modular => dash.HasValue;
    public bool Changed { get; private set; }
    public float RosterClearance { get; set; }
    float span;

    // One tracking-space reference for both eyes. Only the four control modules
    // are rearranged. Residual pixels remain at their native page coordinates.
    void Arrange(Dashboard d)
    {
        var right = Vector3.Normalize(Page.Right);
        var up = Vector3.Normalize(Page.Up);
        float halfWidth(int i) => Page.Right.Length() * (Tiles[i].Max.X - Tiles[i].Min.X) * d.Scale;
        float halfHeight(int i) => Page.Up.Length() * (Tiles[i].Max.Y - Tiles[i].Min.Y) * d.Scale;
        void Put(int i, float x, float y)
        {
            if (pinned[i].HasValue) return;
            Tiles[i] = Tiles[i] with { Centre = Page.Centre + right*x + up*y,
                Right = right*halfWidth(i), Up = up*halfHeight(i) };
        }
        float left = -halfWidth(Roster) - d.Gap - Math.Max(halfWidth(Map), halfWidth(Resources));
        Put(Map, left, -halfHeight(Resources) - d.Gap/2);
        Put(Resources, left, halfHeight(Map) + d.Gap/2);
        // Leave the opening squad and HQ rays above the hotkeys.
        Put(Roster, 0, -d.RosterDrop);
        Put(Commands, halfWidth(Roster) + d.Gap + halfWidth(Commands), 0);
    }

    public float Magnification(int i)
    {
        var t = Tiles[i];
        return t.Right.Length() / ((t.Max.X - t.Min.X) * Page.Right.Length());
    }

    // Probe coordinates above the page encode the old full-page offset.
    // Preserve that scale for scripted hotkey checks after moving the roster.
    public Vector3 AboveRoster(Vector2 uv)
    {
        var t = Tiles[Roster];
        float scale = Magnification(Roster);
        return t.Centre + t.Up +
            Vector3.Normalize(t.Right)*((uv.X-.5f)*2*Page.Right.Length()*scale) +
            Vector3.Normalize(t.Up)*((uv.Y-1)*2*Page.Up.Length()*scale);
    }

    void Resize(float next)
    {
        var d = dash.Value;
        if (!(next >= d.MinSpan) || !float.IsFinite(next)) { span = 0; return; }
        if (span > 0)
        {
            var t = Tiles[Held];
            float current = Magnification(Held) / d.Scale;
            float factor = Math.Clamp(current * next / span, d.Minimum, d.Maximum) / current;
            Tiles[Held] = t with { Right = t.Right * factor, Up = t.Up * factor };
            pinned[Held] = anchor.Map(Tiles[Held]);
        }
        span = next;
    }

    // Snap only on release, to the nearest matching edge centre. A deliberate
    // free placement outside the radius keeps the player's exact orientation.
    void Snap(int i)
    {
        var d = dash.Value;
        var t = Tiles[i];
        float nearest = d.SnapRange;
        for (int j = 0; j < Modules; j++)
        {
            if (i == j) continue;
            var other = Tiles[j];
            var x = Vector3.Normalize(other.Right);
            var y = Vector3.Normalize(other.Up);
            if (Vector3.Dot(Vector3.Cross(x,y), Vector3.Cross(t.Right,t.Up)) <= 0) continue;
            for (int side = -1; side <= 1; side += 2)
            {
                Try(other.Centre + side*x*(other.Right.Length() + t.Right.Length() + d.Gap));
                // The lower panel owns the space directly above its top edge.
                float extra = (side > 0 ? j : i) == Roster ? RosterClearance : 0;
                Try(other.Centre + side*y*(other.Up.Length() + t.Up.Length() + d.Gap + extra));
            }
            void Try(Vector3 target)
            {
                float error = Vector3.Distance(t.Centre, target);
                if (!(error < nearest)) return;
                nearest = error;
                Tiles[i] = t with { Centre = target, Right = x*t.Right.Length(), Up = y*t.Up.Length() };
                pinned[i] = anchor.Map(Tiles[i]);
            }
        }
    }

    // A grip tab is not a native button. Its drawn quad is its hitbox.
    public HudTile Tab(int i, Vector2 metres)
    {
        var t = Tiles[i];
        var up = Vector3.Normalize(t.Up) * (metres.Y/2);
        return new(default, Vector2.One, t.Centre - t.Up - up,
            Vector3.Normalize(t.Right) * Math.Min(t.Right.Length(), metres.X/2), up);
    }

    public bool OnCommandCard(Vector2 target) => Modular && Tiles[Commands].Contains(target);

    // Use the command card's transform for the entire native tooltip,
    // including pixels that would otherwise stay on another panel.
    public HudTile? CommandTooltip(Vector2 target, Vector2 min, Vector2 max)
    {
        min = Vector2.Max(min, Vector2.Zero);
        max = Vector2.Min(max, Vector2.One);
        if (!OnCommandCard(target) || !(min.X < max.X && min.Y < max.Y) ||
            HudTile.Inside(target, min, max)) return null;
        return Tiles[Commands].Crop(min, max);
    }

    // The Skirmish UI also paints squad and production tips directly to
    // the left of the card without an active BaseTooltipView. Extend the
    // same pixel transform across that seam, even on a moved/resized card.
    public HudTile? CommandExtension(Vector2 target, Vector2 min)
    {
        var card = Tiles[Commands];
        if (!Modular || !card.Contains(target) || !(min.X >= 0 && min.X < card.Min.X &&
            min.Y >= 0 && min.Y < card.Max.Y)) return null;
        return card.Crop(min, new Vector2(card.Min.X, card.Max.Y));
    }

    public HudTile Popup(Vector2 min, Vector2 max, Vector2 target, float gap)
    {
        int i = 0;
        while (i < Tiles.Length && !Tiles[i].Contains(target)) i++;
        if (i == Tiles.Length) throw new ArgumentOutOfRangeException(nameof(target));
        var t = Tiles[i];
        var x = t.Right * ((max.X - min.X) / (t.Max.X - t.Min.X));
        var y = t.Up * ((max.Y - min.Y) / (t.Max.Y - t.Min.Y));
        var point = t.PointAt(target);
        // Keep the hovered control exposed and put the tip on the inward side.
        float side = target.X > .5f ? -1 : 1;
        return new(min, max, point + side*(x + Vector3.Normalize(x)*gap) + y, x, y);
    }

    // Store only moved modules and the whole-page pose, in seated metres.
    // Never carry native world coordinates into a different battle.
    static readonly JsonSerializerOptions json = new() { IncludeFields = true };
    internal readonly record struct Layout(int Version, HudTile? Page, HudTile?[] Panels);

    public string SaveLayout()
    {
        var saved = new HudTile?[Modules];
        for (int i = 0; i < Modules; i++)
            if (pinned[i].HasValue) saved[i] = Tiles[i];
        Changed = false;
        return JsonSerializer.Serialize(new Layout(1, pinnedPage.HasValue ? Page : null, saved), json);
    }

    public bool RestoreLayout(string data)
    {
        if (!Modular || string.IsNullOrEmpty(data)) return false;
        Layout saved;
        try { saved = JsonSerializer.Deserialize<Layout>(data, json); }
        catch (JsonException) { return false; }
        if (saved is not { Version: 1, Panels.Length: Modules }) return false;
        static bool Valid(HudTile t, HudTile expected) =>
            t.Min == expected.Min && t.Max == expected.Max && float.IsFinite(t.Centre.LengthSquared()) &&
            t.Right.LengthSquared() > 0 && t.Up.LengthSquared() > 0 &&
            float.IsFinite(t.Right.LengthSquared() + t.Up.LengthSquared()) &&
            Math.Abs(Vector3.Dot(Vector3.Normalize(t.Right), Vector3.Normalize(t.Up))) < .001f;
        if (saved.Page is HudTile page && !Valid(page, Page)) return false;
        for (int i = 0; i < Modules; i++)
            if (saved.Panels[i] is HudTile tile && !Valid(tile, Tiles[i])) return false;
        pinnedPage = saved.Page.HasValue ? anchor.Map(saved.Page.Value) : null;
        for (int i = 0; i < Modules; i++)
            pinned[i] = saved.Panels[i].HasValue ? anchor.Map(saved.Panels[i].Value) : null;
        return true;
    }
}
