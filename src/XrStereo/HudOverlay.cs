using HarmonyLib;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using N2 = System.Numerics.Vector2;

namespace DawnOfWar4Vr.XrStereo;

// Capture UGUI without moving canvases, duplicating the battlefield or changing
// the native event camera. The latest completed flat frame feeds both eyes.
internal sealed class HudOverlay
{
    internal readonly Overhead Overheads = new();
    internal readonly SelectionOutline Selection = new();
    internal readonly HudParts Parts = new();
    internal readonly int[] Picked = { -1, -1 };
    public bool Split, Handles;
    RenderTexture texture;
    Material material;
    CommandBuffer buffer;
    int captured = -1, skippedCaptureFrame = -1, skippedSinceCapture;
    bool wasMenu;
    public int ScreenId { get; private set; }
    static HudOverlay subscribed;
    EventSystem events;
    PointerEventData pointer;
    Il2CppSystem.Collections.Generic.List<RaycastResult> results;
    public int Groups;
    public bool ShowGroups;
    public bool ShowGuide, GuideOpen;
    public float ResetProgress, HomeResetUntil;
    HudTile homeReset;
    bool holdingHome;
    public void UpdateReset(float progress, bool pressing)
    {
        if (!pressing) holdingHome = false;
        else if (Time.unscaledTime < HomeResetUntil) holdingHome = true;
        ResetProgress = progress;
    }
    public bool BattleControls;
    bool ShowReset => BattleControls && Split && Parts.Modular && !GuideOpen && !Motion.Menu &&
        !Motion.KeyboardMouse && Motion.ResetUISeconds.Value > 0 && Motion.ResetUIWidth.Value > 0;
    public HudTile ResetTile
    {
        get
        {
            if (Time.unscaledTime < HomeResetUntil || holdingHome) return homeReset;
            var guideTab = Guide;
            float gap = Motion.GuideGap.Value * Zoom;
            float w = Math.Min(Motion.ResetUIWidth.Value * Zoom, (size.X / 2 - gap) / 2.5f);
            float x = -size.X / 2 + (ShowGuide ? guideTab.Width + gap : 0) + w / 2;
            return ResetButton(centre + rotation * new Vector3(x, -size.Y/2-gap-w/8, 0), rotation, w);
        }
    }

    static HudTile ResetButton(Vector3 p, Quaternion facing, float width) =>
        new(default, N2.One, Motion.N(p), Motion.N(facing * Vector3.right * (width/2)),
            Motion.N(facing * Vector3.up * (width/8)));

    void DrawReset(Cursor cursor)
    {
        var tile = ResetTile;
        var x = Motion.U(tile.Right);
        var y = Motion.U(tile.Up);
        var p = Motion.U(tile.Centre);
        bool hot = cursor.Hit.Surface == Surface.ResetUI;
        if (hot) Quad(p,x*1.04f,y*1.16f,Gold);
        Pass(guide);
        Sprite(p,x,y,DashSprite.Reset(hot,ResetProgress),Color.white);
        Pass(Texture2D.whiteTexture);
        if (ResetProgress > 0)
            Quad(p - y*.86f + x*(ResetProgress-1), x*ResetProgress, y*.11f, Gold);
    }
    Texture2D guide;
    GuideRect Guide => GuideRect.Place(GuideOpen, Motion.GuideWidth.Value * Zoom,
        Motion.GuideGap.Value * Zoom, size, Bar);
    public Vector3 GuidePoint => centre + rotation * new Vector3(Guide.Centre.X, Guide.Centre.Y, 0);
    Shortcuts Quick => new(Math.Min(Motion.ShortcutWidth.Value * Zoom, size.X * .14f),
        Motion.GuideGap.Value * Zoom, size);
    public Vector3 ShortcutPoint(int id)
    {
        var point = Quick.Centre(id);
        return centre + rotation * new Vector3(point.X, point.Y, 0);
    }

    static readonly Color Gold = new(1,.8f,.32f);
    static void Sprite(Vector3 p, Vector3 x, Vector3 y, DashSprite sprite, Color tint) =>
        Quad(p,x,y,tint,false,sprite.Min,sprite.Max);

    void LoadDashboard()
    {
        if (guide == null)
        {
            using var stream = typeof(HudOverlay).Assembly.GetManifestResourceStream("ControlGuide.png");
            using var reader = new BinaryReader(stream);
            var data = reader.ReadBytes(checked((int)stream.Length));
            var atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(atlas, data, true)) throw new InvalidOperationException("Control guide image");
            atlas.wrapMode = TextureWrapMode.Clamp;
            atlas.hideFlags = HideFlags.HideAndDontSave;
            guide = atlas;
        }
    }

    void DrawGuide(Cursor cursor)
    {
        var x = rotation * Vector3.right * (Guide.Width / 2);
        var y = rotation * Vector3.up * (Guide.Height / 2);
        if (cursor.Hit.Surface == Surface.Guide)
            Quad(GuidePoint, x * 1.015f, y + y.normalized * Guide.Width * .0075f, Gold);
        Pass(guide);
        Sprite(GuidePoint, x, y, DashSprite.Guide(GuideOpen), Color.white);
        Pass(Texture2D.whiteTexture);
        if (GuideOpen || Quick.Width <= 0) return;
        x = rotation * Vector3.right * (Quick.Width / 2);
        y = rotation * Vector3.up * (Quick.Height / 2);
        for (int id = GroupBar.Army; id <= GroupBar.Alert; id++)
        {
            var p = ShortcutPoint(id);
            bool alert = id == GroupBar.Alert;
            if (cursor.Hit.Slot == id || alert && AlertPoint.HasValue)
                Quad(p, x * 1.04f, y * 1.16f, cursor.Hit.Slot == id ? Gold : new Color(1,.31f,.04f));
            Pass(guide);
            Sprite(p, x, y, DashSprite.Shortcut(id),
                alert && !AlertPoint.HasValue && cursor.Hit.Slot != id ? Color.gray : Color.white);
            Pass(Texture2D.whiteTexture);
        }
    }
    public float Progress, PulseTime;
    public Vector3? Pulse, AlertPoint;
    public Vector3? Preview;
    public Vector3? MousePoint;
    public bool Placing, Allowed;
    public Vector3 Head, Up;
    Vector3 centre;
    Quaternion rotation;
    N2 size;
    public RenderTexture Snapshot => Ready ? texture : null;
    public bool Ready => texture != null && Panel.Current(captured, Time.frameCount, wasMenu, Motion.Menu,
        (texture.width, texture.height), (Screen.width, Screen.height), 1 + skippedSinceCapture);
    public readonly Vector3[] Starts = new Vector3[2], Ends = new Vector3[2];
    public readonly bool[] Visible = new bool[2], Ground = new bool[2], ValidHit = new bool[2];

    public void Subscribe()
    {
        if (subscribed != null) return;
        // An IL2CPP event delegate triggers broken class injection on this player.
        var render = AccessTools.Method(typeof(HDRenderPipeline), "Render",
            new[] { typeof(ScriptableRenderContext), typeof(Il2CppSystem.Collections.Generic.List<Camera>) });
        new Harmony("local.dow4vr.hud").Patch(render, postfix: new HarmonyMethod(typeof(HudOverlay), nameof(AfterRender)));
        subscribed = this;
    }

    static void AfterRender(ScriptableRenderContext __0, Il2CppSystem.Collections.Generic.List<Camera> __1)
    {
        if (XrRuntime.InEyeRender || subscribed == null || !Motion.Active) return;
        try
        {
            for (int i = 0; i < __1.Count; i++) subscribed.Capture(__0, __1[i]);
        }
        catch (Exception e) { Motion.Fail(e); }
    }

    void Capture(ScriptableRenderContext context, Camera camera)
    {
        if (!Motion.Active || camera == null || camera.targetTexture != null ||
            (!Motion.Menu && camera.name != XrStereoPlugin.CameraName.Value) ||
            captured == Time.frameCount || skippedCaptureFrame == Time.frameCount) return;
        bool canReuse = !Motion.Menu && !wasMenu && texture != null && captured >= 0 &&
            texture.width == Screen.width && texture.height == Screen.height &&
            Time.frameCount - captured < UiThrottle.MaxHudReuseAge;
        if (!UiThrottle.ShouldRunHudCapture(Time.frameCount, canReuse))
        {
            skippedCaptureFrame = Time.frameCount;
            skippedSinceCapture++;
            return;
        }
        try
        {
            if (texture == null || texture.width != Screen.width || texture.height != Screen.height)
            {
                if (texture != null) { texture.Release(); UnityEngine.Object.Destroy(texture); }
                texture = new RenderTexture(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32);
                if (!texture.Create()) throw new InvalidOperationException("HUD target creation failed");
                XrStereoPlugin.L.LogInfo($"HUD capture {texture.width}x{texture.height}");
            }
            using var capture = new Bench.Sample("cpu:capture");
            buffer ??= new CommandBuffer();
            buffer.Clear();
            if (Motion.Menu)
            {
                Overheads.Clear();
                // The menu has a rendered backdrop as well as UGUI. Keep the game's
                // native cameras and event system in charge of the complete screen.
                buffer.Blit(new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget),
                    new RenderTargetIdentifier(texture));
            }
            else
            {
                using (new Bench.Sample("cpu:labels")) Overheads.Capture(camera);
                Bench.RecordUnitLabels(Overheads.Count - Overheads.Structures - Overheads.Points);
                buffer.SetRenderTarget(new RenderTargetIdentifier(texture));
                buffer.ClearRenderTarget(true, true, Color.clear);
                buffer.DrawRendererList(context.CreateUIOverlayRendererList(camera));
            }
            buffer.SetRenderTarget(new RenderTargetIdentifier(BuiltinRenderTextureType.CameraTarget));
            context.ExecuteCommandBuffer(buffer);
            context.Submit();
            ScreenId = camera.GetInstanceID();
            wasMenu = Motion.Menu;
            captured = Time.frameCount;
            skippedSinceCapture = 0;
        }
        catch (Exception e) { Motion.Fail(e); }
    }

    static string LayoutPath => Path.ChangeExtension(XrStereoPlugin.Settings.ConfigFilePath, "dashboard.json");
    string session;
    public void ForgetSession() => session = null;
    public void ClearLayout(bool simulation)
    {
        Parts.Reset();
        session = Parts.SaveLayout();
        if (simulation || !Motion.SaveHud.Value) return;
        try { File.Delete(LayoutPath); }
        catch (Exception e) { XrStereoPlugin.L.LogWarning($"Could not clear dashboard: {e.Message}"); }
    }

    public void Released(bool simulation)
    {
        session = Parts.SaveLayout();
        if (simulation || !Motion.SaveHud.Value) return;
        try
        {
            File.WriteAllText(LayoutPath + ".tmp", session);
            File.Move(LayoutPath + ".tmp", LayoutPath, true);
        }
        catch (Exception e) { XrStereoPlugin.L.LogWarning($"Dashboard saved in memory only: {e.Message}"); }
    }

    void Restore()
    {
        if (session == null && Motion.SaveHud.Value)
        {
            try { if (File.Exists(LayoutPath)) session = File.ReadAllText(LayoutPath); }
            catch (Exception e) { XrStereoPlugin.L.LogWarning($"Could not read dashboard: {e.Message}"); }
        }
        if (session != null && !Parts.RestoreLayout(session))
            XrStereoPlugin.L.LogWarning("Dashboard layout incompatible, using defaults.");
    }

    public void Place(Quaternion facing, float distance, float width, float drop)
    {
        rotation = facing;
        centre = facing * new Vector3(0, -drop, distance);
        homeReset = ResetButton(centre + facing * Vector3.down * Motion.ResetUIWidth.Value,
            facing, Motion.ResetUIWidth.Value);
        size = new N2(width, width * Screen.height / Screen.width);
        Picked[0] = Picked[1] = -1;
        if (Split)
        {
            bool entering = !Parts.Modular;
            void Arrange() => Parts.Place(Motion.N(centre), new(facing.x, facing.y, facing.z, facing.w), size,
                Motion.MapCut.Value, Motion.CommandCut.Value, Motion.RosterCut.Value, Motion.ControlCut.Value,
                Motion.HeaderCut.Value, Motion.TooltipCut.Value, Motion.Layout);
            Arrange();
            if (entering && Parts.Modular)
            {
                Restore();
                if (session != null) Arrange();
            }
        }
        else Parts.Place(Motion.N(centre), new(facing.x, facing.y, facing.z, facing.w), size);
        RefreshBar();
        Visible[0] = Visible[1] = false;
        ShowGroups = false;
    }

    public void RefreshBar()
    {
        var page = Parts.Modular ? Parts.Tiles[HudParts.Roster] : Parts.Page;
        centre = Motion.U(page.Centre);
        var up = Motion.U(page.Up);
        rotation = Quaternion.LookRotation(Vector3.Cross(Motion.U(page.Right), up), up);
        // Scale after resolving the saved pose so drawing, laser hits and grip rails
        // agree without baking the multiplier into a grabbed page.
        size = Panel.DisplaySize(new N2(page.Right.Length(), page.Up.Length()) * 2,
            Motion.Menu, Motion.MenuScale.Value);
        if (Parts.Modular)
        {
            var bar = Bar;
            float above = Math.Max(Motion.Hotkeys ? bar.Size : 0, Handles ? Motion.HandleHeight.Value : 0);
            Parts.RosterClearance = above > 0 ? Math.Max(0, bar.Height + above/2 - size.Y/2) : 0;
        }
    }

    public Vector3 PointAt(N2 uv)
    {
        if (Split && uv.Y < 1) return Motion.U(Parts.PointAt(uv));
        if (Parts.Modular) return Motion.U(Parts.AboveRoster(uv));
        return centre + rotation * new Vector3((uv.X - .5f) * size.X, (uv.Y - .5f) * size.Y, 0);
    }

    bool Accept(N2 uv) => IsUi(uv * new N2(Screen.width, Screen.height));

    // Twin rails sit above the page, clear of the group buttons.
    float Zoom => Parts.Modular ? Parts.Magnification(HudParts.Roster) : 1;
    GroupBar Bar => Motion.Bar(size.Y / 2, Zoom);
    float RailWidth => Parts.Modular ? Math.Min(Motion.HandleWidth.Value, size.X * .18f) : Motion.HandleWidth.Value;
    float RailX => size.X / 2 - RailWidth / 2;
    float RailY => Bar.Height;
    bool Tabs => Handles && Parts.Modular && Motion.TabWidth.Value > 0 && Motion.TabHeight.Value > 0;
    HudTile Tab(int i) => Parts.Tab(i, new(Motion.TabWidth.Value, Motion.TabHeight.Value));

    public Hit Pick(int hand, Ray ray, out float distance)
    {
        if (ShowReset && ResetTile.Raycast(Motion.N(ray.origin), Motion.N(ray.direction), out _, out distance))
            return new(Surface.ResetUI, default);
        Quaternion inverse = Quaternion.Inverse(rotation);
        var local = inverse * (ray.origin - centre);
        var direction = inverse * ray.direction;
        if ((ShowGroups || Handles || ShowGuide) && local.z < 0 && direction.z > 0)
        {
            distance = -local.z / direction.z;
            var p = local + distance * direction;
            if (ShowGuide && Guide.Contains(new(p.x,p.y))) return new(Surface.Guide, default);
            if (ShowGuide && !GuideOpen && Quick.Pick(new(p.x,p.y)) is int id && id > 0)
                return new(Surface.Hotkey, default, id);
            int slot = Bar.Pick(new(p.x, p.y));
            if (ShowGroups && slot != 0) return new(Surface.Hotkey, default, slot);
            if (Handles && Math.Abs(Math.Abs(p.x) - RailX) <= RailWidth / 2 &&
                Math.Abs(p.y - RailY) <= Motion.HandleHeight.Value / 2)
            {
                Picked[hand] = HudParts.Whole;
                return default; // grip only, no click through the handle
            }
        }
        if (Split)
        {
            if (Tabs)
                for (int i = 0; i < HudParts.Modules; i++)
                    if (Tab(i).Raycast(Motion.N(ray.origin), Motion.N(ray.direction), out _, out distance))
                    {
                        Picked[hand] = i;
                        return default;
                    }
            int tile = Parts.Pick(Motion.N(ray.origin), Motion.N(ray.direction), Accept, out var panelUv, out distance);
            if (!Parts.Modular || tile < HudParts.Modules) Picked[hand] = tile;
            return tile < 0 ? default : new Hit(Surface.Ui, panelUv * new N2(Screen.width, Screen.height));
        }
        if (!Panel.Intersect(Motion.N(local), Motion.N(direction),
            size, out var uv, out distance)) return default;
        var pixel = uv * new N2(Screen.width, Screen.height);
        return Motion.Menu || IsUi(pixel) ? new(Surface.Ui, pixel) : default;
    }

    public bool IsUi(N2 pixel)
    {
        if (!Motion.Menu && Overheads.Moved(pixel / new N2(Screen.width, Screen.height))) return false;
        if (EventSystem.current == null) throw new InvalidOperationException("Missing EventSystem");
        if (events != EventSystem.current)
        {
            events = EventSystem.current;
            pointer = new PointerEventData(events);
            results = new();
        }
        pointer.Reset();
        pointer.position = new Vector2(pixel.X, pixel.Y);
        results.Clear();
        events.RaycastAll(pointer, results);
        for (int i = 0; i < results.Count; i++)
            if (results[i].module?.TryCast<GraphicRaycaster>() != null) return true;
        return false;
    }

    // Record a raycast candidate, never infer that a button activated from this.
    internal string UiCandidate(N2 pixel)
    {
        try
        {
            if (IsUi(pixel))
                for (int i = 0; i < results.Count; i++)
                    if (results[i].module?.TryCast<GraphicRaycaster>() != null)
                        return results[i].gameObject?.name;
        }
        catch (Exception e) { return "unavailable: " + e.Message; }
        return null;
    }

    // Draw in metres in the same tracking frame as the controller and eye poses.
    public void Draw(RenderTexture target, Matrix4x4 projection, Vector3 eye, Quaternion orientation, Cursor cursor)
    {
        if (!Ready) return;
        if (material == null)
        {
            var shader = Shader.Find("UI/Default");
            if (shader == null) throw new InvalidOperationException("UI/Default unavailable");
            material = new Material(shader);
        }
        var previous = RenderTexture.active;
        RenderTexture.active = target;
        GL.PushMatrix();
        try
        {
            // The world depth buffer is in game units. Testing metre-space HUD
            // vertices against it cut off both the panel and the ends of the rays.
            // No world draws follow this pass. Keep the colour, discard depth.
            GL.Clear(true, Motion.Menu, Color.black);
            projection.m22 = 0;
            projection.m23 = 0;
            GL.LoadProjectionMatrix(projection);
            GL.modelview = Matrix4x4.Scale(new Vector3(1,1,-1)) *
                Matrix4x4.TRS(eye, orientation, Vector3.one).inverse;
            Vector3 x = rotation * Vector3.right * (size.X / 2);
            Vector3 y = rotation * Vector3.up * (size.Y / 2);
            if (!Motion.Menu && Selection.Visible)
            {
                Pass(Texture2D.whiteTexture);
                Selection.Draw(eye);
            }
            if (!Motion.Menu && Overheads.ExtraCount > 0)
            {
                Pass(Texture2D.whiteTexture);
                Overheads.DrawExtra();
            }
            Pass(texture);
            if (!Motion.Menu && Overheads.HasLabels) Overheads.Draw();
            else if (Split)
            {
                // Every crop uses the same native pixels for rendering and input.
                foreach (var tile in Parts.BackdropHidden && Parts.Modular ? Parts.Tiles.Take(HudParts.Modules) : Parts.Tiles)
                    Tile(tile);
            }
            else Quad(centre, x, y, Color.white, Motion.Menu);
            Pass(Texture2D.whiteTexture);
            if (MousePoint is Vector3 mouse)
            {
                float r = Motion.DotRadius((mouse-eye).magnitude);
                var right = orientation * Vector3.right * r;
                var up = orientation * Vector3.up * r;
                Quad(mouse, right, up, Color.black);
                Quad(mouse, right*.7f, up*.7f, Color.white);
            }
            if (ShowGroups || ShowGuide || Handles || ShowReset) LoadDashboard();
            if (ShowGroups) DrawGroups(cursor);
            if (Handles) Pass(guide);
            if (Handles)
            {
                bool hot = Picked[0] == HudParts.Whole || Picked[1] == HudParts.Whole || Parts.Held == HudParts.Whole;
                var right = rotation * Vector3.right * (RailWidth / 2);
                var up = rotation * Vector3.up * (Motion.HandleHeight.Value / 2);
                for (int side = -1; side <= 1; side += 2)
                {
                    var grip = centre + rotation * new Vector3(side * RailX, RailY, 0);
                    Sprite(grip, right, up, DashSprite.Grip(true, hot), Color.white);
                }
            }
            if (Tabs)
                for (int i = 0; i < HudParts.Modules; i++)
                {
                    var tab = Tab(i);
                    bool hot = Picked[0] == i || Picked[1] == i || Parts.Held == i;
                    var p = Motion.U(tab.Centre);
                    var xTab = Motion.U(tab.Right);
                    var yTab = Motion.U(tab.Up);
                    Sprite(p, xTab, yTab, DashSprite.Grip(false, hot), Color.white);
                }
            if (Handles) Pass(Texture2D.whiteTexture);
            if (ShowGuide) DrawGuide(cursor);
            if (ShowReset) DrawReset(cursor);
            if (AlertPoint is Vector3 alert && Motion.ArrowDistance.Value > 0)
            {
                var forward = Vector3.ProjectOnPlane(orientation * Vector3.forward, Up).normalized;
                var d = Vector3.ProjectOnPlane(alert - Head, Up).normalized;
                var aim = orientation * new Vector3(Vector3.Dot(d,Vector3.Cross(Up,forward)),Vector3.Dot(d,forward),0);
                var across = Vector3.Cross(orientation * Vector3.forward,aim);
                var p = Head + orientation * new Vector3(0,-Motion.ArrowDrop.Value,Motion.ArrowDistance.Value);
                var amber = new Color(1,.35f,.04f);
                Quad(p, .004f*across, .027f*aim, amber);
                for (int sign = -1; sign <= 1; sign += 2)
                    Quad(p + .016f*aim + sign*.011f*across, .011f*(aim-sign*across), .003f*(across+sign*aim), amber);
            }
            if (!Selection.Attack && Pulse is Vector3 order && Motion.PulseSeconds.Value > 0)
            {
                bool dragging = cursor.Button == Button.Order && cursor.Hit.Surface == Surface.World;
                float t = dragging ? 1 : Mathf.Clamp01(PulseTime / Motion.PulseSeconds.Value);
                Ring(order, 3 - 2*t, new Color(1,.8f,.06f,t));
                if (dragging && Ground[cursor.Owner] && ValidHit[cursor.Owner])
                {
                    var half = (Ends[cursor.Owner] - order) / 2;
                    Quad(order + half, half, Vector3.Cross(half, order - eye).normalized * Motion.BeamRadius, Color.yellow);
                }
            }
            for (int i = 0; i < 2; i++)
            {
                if (!Visible[i]) continue;
                var color = !ValidHit[i] ? (Ground[i] ? new Color(1, .55f, .1f) : Color.gray) : cursor.Owner == i ? (cursor.Button == Button.Order ? Color.yellow : Ground[i] ? new Color(.24f,1,.4f) : Color.cyan) :
                    new Color(1, 1, 1, .45f);
                Vector3 end = Ends[i], start = Starts[i];
                // A prop's muzzle sits on the aim ray. Start the drawn beam there;
                // picking still uses the controller's ray from its origin.
                float muzzle = ControllerModels.BeamStart(i), reach = (end - start).magnitude;
                if (muzzle > 0 && reach > 0) start += (end - start) / reach * Math.Min(muzzle, reach * .9f);
                if (Placing && Ground[i] && cursor.Owner == i)
                {
                    color = new Color(1,.55f,.1f);
                    if (Preview is Vector3 site)
                    {
                        // Keep a white aim dot at the raw hit. Only move the
                        // rendered beam and ring, never the game's input pixel.
                        float dot = Motion.DotRadius((end-eye).magnitude);
                        Quad(end, orientation*Vector3.right*dot, orientation*Vector3.up*dot, Color.white);
                        end = site;
                        color = Allowed ? new Color(.24f,1,.4f) : new Color(1,.2f,.12f);
                    }
                }
                Vector3 half = (end - start) / 2;
                Vector3 across = Vector3.Cross(half, start - eye).normalized;
                if (ControllerModels.GameLaser) GameBeam(start, half, across, color);
                else Quad(start + half, half, across * Motion.BeamRadius, color);
                float radius = Motion.DotRadius((end - eye).magnitude);
                Quad(end, orientation * Vector3.right * radius, orientation * Vector3.up * radius, color);
                if (Ground[i] && cursor.Owner == i) Ring(end, 1, color);
            }
        }
        finally { GL.PopMatrix(); RenderTexture.active = previous; }
    }

    // The game's laser sight look: its soft beam profile in the state colour, a
    // scrolling noise shimmer when the texture repeats, and a thin white core.
    // Leaves the white texture bound for the dots and rings that follow.
    void GameBeam(Vector3 start, Vector3 half, Vector3 across, Color color)
    {
        float radius = ControllerModels.GameLaserRadius.Value;
        // The texture's line fills rows 215-297 of 512; crop to it so the radius is the visible width.
        var min = new N2(0, .42f);
        var max = new N2(1, .58f);
        Pass(ControllerModels.LaserTexture);
        Quad(start + half, half, across * radius, color, false, min, max);
        var noise = ControllerModels.LaserNoise;
        if (noise != null && noise.wrapMode == TextureWrapMode.Repeat)
        {
            float repeats = Math.Max(1, half.magnitude * 2 / .25f);
            float shift = Time.unscaledTime * ControllerModels.GameLaserScroll.Value;
            Pass(noise);
            Quad(start + half, half, across * radius * .8f, new Color(color.r, color.g, color.b, color.a * .5f),
                false, new N2(-shift, .3f), new N2(repeats - shift, .7f));
        }
        Pass(Texture2D.whiteTexture);
        float core = ControllerModels.GameLaserCore.Value;
        var tint = HandModel.BeamCore(new(color.r, color.g, color.b), ControllerModels.GameLaserCoreWhite.Value);
        if (core > 0) Quad(start + half, half, across * core, new Color(tint.X, tint.Y, tint.Z, color.a));
    }

    void Ring(Vector3 p, float multiple, Color color)
    {
        float radius = (p - Head).magnitude * Motion.MarkerRatio.Value * multiple;
        if (radius <= 0) return;
        var x = Vector3.Cross(Up,Vector3.forward).normalized * radius;
        var z = Vector3.Cross(x,Up);
        for (int i = 0; i < 16; i++)
        {
            float a = i * Mathf.PI / 8;
            var side = x * Mathf.Cos(a) + z * Mathf.Sin(a);
            Quad(p + side, side * .09f, Vector3.Cross(side,Up) * .2f, color);
        }
    }

    void DrawGroups(Cursor cursor)
    {
        var bar = Bar;
        var x = rotation * Vector3.right * bar.Size;
        var y = rotation * Vector3.up * bar.Size;
        Vector3 Position(int i)
        {
            var c = bar.Centre(i);
            return centre + rotation * new Vector3(c.X, c.Y, 0);
        }
        int slot = cursor.Hit.Slot;
        if (slot is >= 1 and <= GroupBar.Count)
            Quad(Position(slot), .54f*x, .54f*y, cursor.Button == Button.Hotkey ? Color.white : Gold);
        // All plates share a single pass. Portraits and status remain live.
        Pass(guide);
        for (int i = 1; i <= GroupBar.Count; i++)
        {
            bool filled = GroupBar.Filled(Groups, i);
            Sprite(Position(i), .5f*x, .5f*y, DashSprite.Slot(i, filled && Motion.Pointer.Badges[i].Count > 0),
                filled || slot == i ? Color.white : new Color(.72f,.72f,.72f));
        }
        Pass(Texture2D.whiteTexture);
        for (int i = 1; i <= GroupBar.Count; i++)
        {
            var p = Position(i);
            var badge = Motion.Pointer.Badges[i];
            if (GroupBar.Filled(Groups, i) && badge.Count > 0)
            {
                float cx = Motion.PortraitStart.Value + Motion.PortraitStep.Value * badge.Card;
                float cy = Motion.PortraitY.Value, w = Motion.PortraitWidth.Value / 2;
                float h = w * texture.width / texture.height;
                var icon = p + .14f*x + .035f*y;
                if (badge.Card >= 0 && w > 0 && cx-w > Motion.MapCut.Value && cx+w < Motion.CommandCut.Value)
                {
                    Pass(texture);
                    Quad(icon, .275f*x, .275f*y, Color.white, false, new N2(cx-w,cy-h), new N2(cx+w,cy+h));
                    Pass(Texture2D.whiteTexture);
                }
                else
                {
                    Quad(icon-.06f*y,.17f*x,.12f*y,Gold);
                    Quad(icon+.09f*y,.12f*(x+y),.12f*(y-x),Gold);
                }
                if (badge.Health >= 0)
                {
                    Quad(p-.36f*y,.4f*x,.045f*y,Color.gray);
                    float amount = .4f * badge.Health;
                    Quad(p-.36f*y+(amount-.4f)*x,amount*x,.045f*y,Color.Lerp(Color.red, Color.green,badge.Health));
                }
            }
            if (slot == i && Progress > 0)
                Quad(p + .39f*y - .42f*(1-Progress)*x, .42f*Progress*x, .038f*y, Progress >= 1 ? Color.green : Gold);
        }
    }

    void Pass(Texture tex)
    {
        material.mainTexture = tex;
        if (!material.SetPass(0)) throw new InvalidOperationException("HUD shader pass unavailable");
    }

    internal static void Tile(HudTile tile, float alpha=1) =>
        Quad(Motion.U(tile.Centre), Motion.U(tile.Right), Motion.U(tile.Up), new Color(1,1,1,alpha), false, tile.Min, tile.Max);

    internal static void LiveMarker(HudTile tile, Color team, Color tint, float amount, bool point,
        bool selected, float alpha, bool artwork, int segments)
    {
        var p = Motion.U(tile.Centre);
        var x = Motion.U(tile.Right);
        var y = Motion.U(tile.Up);
        var dark = new Color(.025f,.035f,.045f,alpha);
        team.a = tint.a = alpha;
        if (!point)
        {
            if (!artwork)
            {
                // Small squad chevron above the bar when there is no safe icon crop.
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var centre = p - .35f*y + sign*.19f*x;
                    var axis = .19f*x - sign*.13f*y;
                    Quad(centre,axis*1.2f,.14f*y,dark);
                    Quad(centre,axis,.08f*y,team);
                }
            }
            Marker(tile with { Centre = tile.Centre - 1.2f*tile.Up },team,amount,false,selected,alpha);
            return;
        }

        // Owner on the outside, capturing player's progress clockwise from twelve.
        y = y.normalized*x.magnitude;
        if (!artwork)
        {
            Quad(p,.32f*(x+y),.32f*(y-x),dark);
            Quad(p,.23f*(x+y),.23f*(y-x),team);
        }
        GL.Begin(GL.QUADS);
        try
        {
            void Arc(float inner, float outer, float fraction, Color color)
            {
                GL.Color(color);
                var previous = y;
                for (int i=1; i<=segments; i++)
                {
                    float t = Math.Min(i/(float)segments, fraction);
                    float angle = t*2*MathF.PI;
                    var next = MathF.Sin(angle)*x + MathF.Cos(angle)*y;
                    GL.Vertex(p+previous*inner); GL.Vertex(p+previous*outer);
                    GL.Vertex(p+next*outer); GL.Vertex(p+next*inner);
                    if (t >= fraction) break;
                    previous = next;
                }
            }
            Arc(.66f,1,1,dark);
            Arc(.87f,.96f,1,team);
            if (amount > 0) Arc(.69f,.84f,Mathf.Clamp01(amount),tint);
        }
        finally { GL.End(); }
    }

    internal static void Marker(HudTile tile, Color tint, float fraction, bool point, bool selected, float alpha)
    {
        var p = Motion.U(tile.Centre);
        var x = Motion.U(tile.Right);
        var y = Motion.U(tile.Up);
        var rim = selected ? new Color(1,.82f,.2f,alpha) : new Color(.03f,.04f,.07f,alpha);
        tint.a = alpha;
        if (point)
        {
            Quad(p,.26f*(x+y),.26f*(y-x),rim);
            Quad(p,.19f*(x+y),.19f*(y-x),tint);
            p -= .7f*y;
        }
        if (fraction < 0 && point) return;
        Quad(p,x,.17f*y,rim);
        Quad(p,.94f*x,.11f*y,new Color(.16f,.16f,.16f,alpha));
        if (fraction < 0) return;
        float f = Mathf.Clamp01(fraction);
        Quad(p+(f-1)*.94f*x,f*.94f*x,.11f*y,tint);
    }

    static void Quad(Vector3 centre, Vector3 x, Vector3 y, Color color, bool backbuffer = false,
        N2 min = default, N2? max = null)
    {
        var (bottom, top) = Panel.Rows(backbuffer);
        float right = 1;
        if (max.HasValue) { bottom = min.Y; top = max.Value.Y; right = max.Value.X; }
        GL.Begin(GL.QUADS);
        try
        {
            GL.Color(color);
            GL.TexCoord2(min.X, bottom); GL.Vertex(centre - x - y);
            GL.TexCoord2(min.X, top); GL.Vertex(centre - x + y);
            GL.TexCoord2(right, top); GL.Vertex(centre + x + y);
            GL.TexCoord2(right, bottom); GL.Vertex(centre + x - y);
        }
        finally { GL.End(); }
    }
}
