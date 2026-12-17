using System.Globalization;
using System.Numerics;

namespace DawnOfWar4Vr.XrStereo;

// Opt-in single shot for a stationary scripted head. A new line is consumed once.
// "panel" uses normalized bottom-left HUD coordinates, "world" uses the flat viewport.
internal sealed class HandProbe
{
    internal readonly record struct Pose(Vector2 Target, bool Panel, float Trigger, float Grip, Vector3 Offset, bool Reset = false, bool Confirm = false, Vector2 Stick = default, bool Dock = false, bool Guide = false, bool Pause = false, float Roll = 0, bool ResetUI = false);
    string consumed;
    Vector2 start, end;
    string action;
    int frame;
    bool panel;
    public bool FixedAim => action is "click" or "hover" or "confirm" or "queue" or "add" or "left" or "leftorder";
    public bool TwoHands => action is "grab" or "spread" or "sticks" or "queue" or "add" or "adddrag" or "resize" or "twist" or "left" or "leftorder";
    public bool Running { get; private set; }
    public int Shortcut => action switch { "army" => GroupBar.Army, "base" => GroupBar.Base, "alert" => GroupBar.Alert, _ => 0 };

    public bool Start(string request)
    {
        if (consumed == request) return false;
        consumed = request;
        Running = false;
        if (string.IsNullOrWhiteSpace(request)) return false;
        var fields = request.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 6 || fields[0] is not ("panel" or "world") ||
            fields[1] is not ("hover" or "click" or "drag" or "orderdrag" or "prompt" or "grab" or "spread" or "reset" or "confirm" or "sticks" or "dock" or "roll" or "guide" or "resetui" or "queue" or "pause" or "add" or "adddrag" or "resize" or "twist" or "pull" or "left" or "leftorder" or "army" or "base" or "alert")) return false;
        if (fields[1] is "twist" or "pull" or "adddrag" && fields[0] != "world") return false;
        if (fields[1] is "guide" or "resetui" or "army" or "base" or "alert" && fields[0] != "panel") return false;
        bool sticks = fields[1] == "sticks";
        bool Coordinate(string text, out float result) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result)
            && (sticks ? Math.Abs(result) <= 1 : result >= 0);
        if (!Coordinate(fields[2], out start.X) || !Coordinate(fields[3], out start.Y) ||
            !Coordinate(fields[4], out end.X) || !Coordinate(fields[5], out end.Y)) return false;
        float top = fields[0] == "panel" ? 2 : 1; // allow the group row above the HUD
        if (sticks ? fields[0] != "world" :
            start.X >= 1 || end.X >= 1 || start.Y >= top || end.Y >= top) return false;
        if (fields[1] is "dock" or "roll" or "prompt" && fields[0] != "panel") return false;
        if (fields[1] == "spread" && (fields[0] != "world" || end.X <= 0 || end.Y <= 0)) return false;
        if (fields[1] == "resize" && (fields[0] != "panel" || end.X <= 0 || end.Y <= 0 || end.Y >= 1)) return false;
        panel = fields[0] == "panel";
        action = fields[1];
        frame = 0;
        Running = true;
        return true;
    }

    // A head sweep temporarily leaves Hold. Only clearing the request rearms it.
    public void Suspend(string request)
    {
        Running = false;
        if (string.IsNullOrWhiteSpace(request)) consumed = "";
    }

    public void Stop() => Running = false;

    public (Pose Left, Pose Right) Next(int frames)
    {
        if (!Running) throw new InvalidOperationException();
        int n = Math.Max(2, frames);
        float progress = Math.Clamp((frame - n) / (float)n, 0, 1);
        bool pressed = frame >= n && frame < 3*n;
        float trigger = pressed && action is "click" or "drag" ? 1 : 0;
        bool grab = TwoHands;
        float right = grab && pressed ? 1 : 0;
        float left = grab && frame >= n + 1 && frame < 3*n - 1 ? 1 : 0;
        var uv = action is "drag" or "orderdrag" ? Vector2.Lerp(start, end, progress) : start;
        var delta = grab ? new Vector3(end.X - start.X, 0, end.Y - start.Y) * progress : default;
        if (++frame >= 4*n) Running = false;
        if (action is "left" or "leftorder")
            return (new(uv,panel,pressed && action == "left" ? 1 : 0,0,default,
                Confirm:pressed && action == "leftorder"), default);
        // Let the modifier or the first grip settle before starting movement.
        float chordProgress = Math.Clamp((frame - n - 2) / (float)n, 0, 1);
        if (action == "adddrag") uv = Vector2.Lerp(start, end, chordProgress);
        if (action is "add" or "adddrag")
            return (new(uv,panel,0,0,default,Confirm:pressed),
                new(uv,panel,pressed && frame > n+1 && frame < 3*n ? 1 : 0,0,default));
        if (action == "pull")
            return (default, new(start,false,0,pressed ? 1 : 0,new Vector3(end.X-start.X,0,end.Y-start.Y)*progress));
        if (action == "twist")
        {
            float angle = (end.X-start.X)*MathF.PI*progress;
            var shift = new Vector3(MathF.Cos(angle)-1,0,MathF.Sin(angle))*.16f;
            return (new(uv,false,0,pressed ? 1 : 0,-shift), new(uv,false,0,right,shift));
        }
        if (Shortcut != 0)
            return (default, new(uv, true, pressed ? 1 : 0, 0, default));
        if (action == "resetui")
            return (default, new(uv, true, pressed ? 1 : 0, 0, default, ResetUI:true));
        if (action == "guide")
            return (default, new(uv, true, pressed ? 1 : 0, 0, default, Guide:true));
        if (action == "pause")
            return (default, new(uv, true, 0, 0, default, Pause:pressed));
        if (action == "queue")
            return (new(uv,panel,0,0,default,Confirm:pressed),
                new(uv,panel,0,0,default,Confirm:pressed && frame > n+1 && frame < 3*n));
        if (action == "roll")
            return (default,new(start,true,0,pressed ? 1 : 0,default,Dock:true,Roll:(end.X-start.X)*180*progress));
        if (action == "dock")
        {
            var shift = new Vector3(end - start, 0) * progress;
            return (default, new(start, true, 0, pressed ? 1 : 0, shift, Dock: true));
        }
        if (action == "sticks")
        {
            var point = new Vector2(.5f);
            return (new(point, true, 0, 0, default, Stick: pressed ? start : default),
                new(point, true, 0, 0, default, Stick: pressed ? new Vector2(end.Y, end.X) : default));
        }
        if (action == "resize")
        {
            var shift = Vector3.UnitX * (end.X + (end.Y - end.X) * chordProgress - .16f);
            return (new(start, true, 0, left, -shift), new(start, true, 0, right, shift));
        }
        if (action == "spread")
        {
            var shift = Vector3.UnitX * (end.X + (end.Y - end.X) * progress - .16f);
            return (new(uv, false, 0, pressed ? 1 : 0, -shift), new(uv, false, 0, right, shift));
        }
        return (new(uv, panel, 0, left, default), new(uv, panel, trigger, right, delta, pressed && action == "reset",
            pressed && action is "confirm" or "orderdrag" or "prompt"));
    }
}
