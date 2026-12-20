using BepInEx.Configuration;
using KingArt.Cameras.RTS;
using Il2CppInterop.Runtime;
using UnityEngine;
using N2 = System.Numerics.Vector2;
using N3 = System.Numerics.Vector3;

namespace DawnOfWar4Vr.XrStereo;

internal static partial class Motion
{
    // Latch at startup. A live reload must never change which device owns the mouse.
    public static bool KeyboardMouse { get; private set; }
    static ConfigEntry<bool> enabled, left, follow, hotkeys, menus;
    static ConfigEntry<bool> upright, followPointer, fixedPivot;
    static ConfigEntry<float> deadZone, travelSpeed, liftSpeed, travelMaxDt;
    static readonly StickDrive drive = new();
    static ConfigEntry<float> snapDegrees, snapThreshold, boostCap, groundPlane, smoothSpeed;
    static ConfigEntry<bool> smoothTurn;
    static N3 foot;
    static bool twoHanded;
    static ConfigEntry<bool> movableHud, worldHud;
    static ConfigEntry<bool> modularHud;
    static ConfigEntry<float> panelScale, panelGap, snapRange, mapTop, cardTop, resizeMin, resizeMax;
    static ConfigEntry<float> resourceRight, cardLeft, stripTop, rosterDrop;
    internal static ConfigEntry<float> TabWidth, TabHeight, TipGap;
    internal static ConfigEntry<bool> FollowTips, SaveHud, HidePauseDim;
    internal static Dashboard? Layout => modularHud.Value ? new Dashboard(panelScale.Value, panelGap.Value,
        snapRange.Value, mapTop.Value, cardTop.Value, resizeMin.Value, resizeMax.Value, minSpan.Value,
        resourceRight.Value, cardLeft.Value, stripTop.Value, rosterDrop.Value) : null;
    internal static ConfigEntry<float> MapCut, CommandCut, RosterCut, ControlCut, HeaderCut, TooltipCut;
    static ConfigEntry<float> hudPitch;
    internal static ConfigEntry<float> HandleWidth, HandleHeight;
    internal static ConfigEntry<float> MenuScale;
    internal static ConfigEntry<float> GuideWidth, GuideGap, ResetUISeconds, ResetHomeSeconds, ResetUIWidth;
    static Vector3 eyeWorld;
    static Camera nativeCamera;
    static ConfigEntry<bool> preventEdge, followPlacement;
    static ConfigEntry<float> viewRadius, viewInterval, jumpDelay;
    static ConfigEntry<bool> guardOrderRelease, guardSelectionRelease;
    static readonly ViewFollow followView = new();
    static RTSCamera edgeCamera;
    static bool edgeWasOn, placementHook;
    static Vector3 gaze;
    static ConfigEntry<float> previewTolerance, settleSeconds;
    static Vector3? markerWorld;
    static float? previousHeight;
    static float heightUntil;

    static object InspectView()
    {
        if (Menu || nativeCamera == null) return null;
        try
        {
            var camera = nativeCamera;
            var rts = camera.GetComponentInParent(Il2CppType.Of<RTSCamera>())?.TryCast<RTSCamera>();
            var listener = UnityEngine.Object.FindObjectOfType(Il2CppType.Of<AudioListener>(), false)?.TryCast<AudioListener>();
            var mode = mouse.Placement;
            static float[] V(Vector3 v) => new[] { v.x, v.y, v.z };
            return new {
                anchor = V(camera.transform.position),
                centre = SurfaceRay(camera.ViewportPointToRay(new(.5f,.5f,0)), camera, out var ctr) ? V(ctr.point) : null,
                look = SurfaceRay(new Ray(eyeWorld,gaze), camera, out var hit) ? V(hit.point) : null,
                listener = listener == null ? null : V(listener.transform.position),
                listenerName = listener?.name, listenerEnabled = listener?.enabled,
                edge = rts?._isUsingScreenEdgeScrolling, edgeSpeed = rts?.EdgeScrollSpeedModifier,
                scrolling = rts == null ? null : V(rts.EdgeScrollingMoveInput),
                screenMouse = rts?._mousePosition.ToString(),
                laser = cursor.Owner < 0 || !hud.Ground[cursor.Owner] ? null : V(groundPoints[cursor.Owner]),
                placing = mode != null, rotating = mode?._rotating,
                picked = mode == null ? null : V(mode._pickedWorldPosition),
                pickedMouse = mode == null ? null : V(mode._pickedMousePosition),
                marker = markerWorld is Vector3 marker ? V(marker) : null,
                legal = mode?._structurePlacement?.AllowPlacing,
                snapped = mode?._structurePlacement?.IsSnappedToShape,
                preview = mode?._previewStructure?.Instance is GameObject ghost && ghost != null ? V(ghost.transform.position) : null
            };
        }
        catch (Exception e) { return new { error = e.Message }; }
    }
    static readonly Vector3[] groundPoints = new Vector3[2];
    static Vector3? probePoint;
    static ConfigEntry<bool> dragOverUi;
    static ConfigEntry<float> occlusionLimit;
    internal static ConfigEntry<float> SquadTapRadius;
    static ConfigEntry<float> resetSeconds, uiSlop, worldSlop, clickTolerance, clickSeconds, orderDrag, maxHeight, reach, minDot;
    static readonly HoldButton leftReset = new(), rightReset = new();
    static readonly HoldButton pauseButton = new();
    static bool recenterPending;
    public static bool ConsumeRecenter()
    {
        bool pending = recenterPending;
        recenterPending = false;
        return pending;
    }
    static ConfigEntry<float> slotSize, slotGap, slotOffset;
    internal static ConfigEntry<float> StatusInterval, AlertSeconds, SaveSeconds, ShortcutWidth, MarkerRatio, PulseSeconds,
        PortraitStart, PortraitStep, PortraitY, PortraitWidth, ArrowDistance, ArrowDrop;
    internal static GamePointer Pointer => mouse;
    static Vector3 pulsePoint;
    static float pulseUntil;
    public static bool Menu { get; private set; }
    // Tactical pause (Pause key, no dialog): the game dims the whole HUD, so the see-through
    // areas between dashboard panels turn into dark slabs. Hide them while it lasts.
    internal static bool TacticalPause { get; private set; }
    public static int ScreenId => hud.ScreenId;
    public static bool MenuEnabled => Active && menus.Value && XrStereoPlugin.UseRenderEvent;
    public static bool ChooseMenu(Camera anchor)
    {
        bool next = Panel.UseMenu(MenuEnabled && (KeyboardMouse || hands != null), anchor != null,
            MenuEnabled && anchor != null && mouse.HasHud(), mouse.Loading);
        if (next != Menu)
        {
            Menu = next;
            Reset();
            XrStereoPlugin.L.LogInfo($"Motion front end={Menu}");
        }
        return Menu;
    }
    public static bool Hotkeys => !KeyboardMouse && hotkeys.Value;
    public static GroupBar Bar(float halfHeight, float zoom = 1) => new(slotSize.Value * zoom, slotGap.Value * zoom,
        halfHeight + (slotOffset.Value + slotSize.Value / 2) * zoom);
    static Vector3? pendingPan;
    static ConfigEntry<float> press, release, motion, minSpan, minScale, maxScale;
    static ConfigEntry<float> humanHeight, standOff;
    static ConfigEntry<bool> groundZoom, clearFocus;
    public static bool ClearFocus => Battlefield.ClearFocus(Active && hands != null, Menu, clearFocus.Value,
        fixedPivot.Value, table.Level);
    static ConfigEntry<float> distance, width, drop, beam, dot, scan;
    static ConfigEntry<string> probeRequest;
    static ConfigEntry<bool> traceInput, clipHighRays;
    static InputGate previousGate;
    static readonly MenuInputWatchdog menuWatchdog = new();
    static bool inactiveGripLogged;
    static int traceWidth, traceHeight;
    static (bool, bool, bool, bool, Button, int?) lastPress;
    static ConfigEntry<int> probeFrames;
    static readonly HandProbe probe = new();
    static XrHands hands;
    static readonly PointerRouter router = new();
    static readonly GamePointer mouse = new();
    static readonly HudOverlay hud = new();
    static Table table = new();
    static Cursor cursor;
    static bool failed;
    static int last = -1;
    static long? previousContext;
    static bool wasLoading;
    public static bool Active => (KeyboardMouse || enabled.Value) && !failed && XrStereoPlugin.Stereo.Value &&
        XrStereoPlugin.EyeCameraMode.Value == "Separate" && XrStereoPlugin.StereoPath.Value == "TwoCameras";
    public static string ProbeRequest => probeRequest.Value;
    public static RenderTexture Overlay => Active ? hud.Snapshot : null;
    public static object Diagnostics => new
    {
        keyboardMouse = KeyboardMouse, mousePoint = hud.MousePoint?.ToString(), smooth = smoothTurn.Value,
        active = Active, menu = Menu, loadingScreen = mouse.Loading, captured = hud.Ready, input = last == Time.frameCount,
        inputGate = previousGate.ToString(),
        hand = cursor.Owner, button = cursor.Button.ToString(), surface = cursor.Hit.Surface.ToString(),
        x = cursor.Hit.Pixel.X, y = cursor.Hit.Pixel.Y, grips = cursor.Grips,
        panel = hud.Parts.Held, split = hud.Split, page = new[] {hud.Parts.Page.Centre.X, hud.Parts.Page.Centre.Y, hud.Parts.Page.Centre.Z},
        dashboard = hud.Parts.Modular, resetProgress = hud.ResetProgress, popup = hud.Overheads.HasPopup, guide = hud.ShowGuide && hud.GuideOpen,
        paused = mouse.Paused, timeScale = Time.timeScale,
        eye = new[] { eyeWorld.x, eyeWorld.y, eyeWorld.z },
        view = InspectView(),
        attackBox = hud.Selection.Attack, attackTargets = hud.Selection.TargetCount,
        attackDragging = mouse.NativeAttack?.Dragging, canBoxAttack = mouse.NativeAttack?._canBoxAttack,
        attackCandidates = mouse.NativeAttack?._entitiesToAttack?.Count,
        labelExtra = hud.Overheads.ExtraCount, labelFaded = hud.Overheads.Faded,
        outsideCrop = hud.Overheads.Outside, fogOrHidden = hud.Overheads.Denied,
        barSamples = hud.Overheads.Samples.ToArray(), liveLabels = hud.Overheads.Readings.ToArray(),
        mapUp = hud.Parts.Modular ? hud.Parts.Tiles[HudParts.Map].Up.ToString() : null,
        structures = hud.Overheads.Structures, points = hud.Overheads.Points, progress = hud.Overheads.Progress,
        headBox = hud.Selection.HeadFacing, selectedIds = mouse.SelectedIds(),
        box = hud.Selection.Visible, rightHeld = mouse.RightHeld, labels = hud.Overheads.Count, yaw = Turn.eulerAngles.y, level = table.Level, unitsPerMetre = XrStereoPlugin.WorldScale.Value * table.Scale,
        slot = cursor.Hit.Slot, groups = mouse.Groups, scale = table.Scale, selection = mouse.ObservedSelection,
        selectedCount = mouse.SelectedCount, roster = N(hud.GuidePoint).ToString(),
        orders = mouse.OrdersSent, alert = mouse.AlertKind, groupBadges = mouse.Badges, save = router.SaveProgress,
        rosterScale = hud.Parts.Modular ? hud.Parts.Magnification(HudParts.Roster) : 0
    };
    public static float BeamRadius => beam.Value;
    public static float DotRadius(float range) => Math.Max(dot.Value, minDot.Value * range);
    public static float ScanInterval => scan.Value;

    public static void Bind(ConfigFile cfg)
    {
        KeyboardMouse = cfg.Bind("Motion", "KeyboardMouse", false,
            "Keep native keyboard, mouse and RTS camera. Overrides hand controls. Restart to change.").Value;
        preventEdge = cfg.Bind("Motion", "BlockEdgeScroll", true, "Suspend screen-edge scrolling while VR controls own the battle camera.");
        followPlacement = cfg.Bind("Motion", "FollowPlacement", true, "Expose a blocked construction preview to the game camera before the trigger press.");
        previewRadius = cfg.Bind("Motion", "PreviewRadius", 1f, "Minimum movement before retrying an unreachable construction point.");
        previewTolerance = cfg.Bind("Motion", "PreviewTolerance", 1f, "Max separation of game cursor and laser before hiding a stale placement marker. Zero disables.");
        settleSeconds = cfg.Bind("Motion", "ViewSettle", .8f, "Compensate native height smoothing after automatic focus for this many seconds.");
        guardSelectionRelease = cfg.Bind("Motion", "GuardSelectionRelease", true, "Wait for the game to process trigger release before following the headset.");
        guardOrderRelease = cfg.Bind("Motion", "GuardOrderRelease", true, "Keep the native camera still until the input system has processed order release.");
        viewRadius = cfg.Bind("Motion", "ViewRadius", 10f, "Distance in game units before the native HUD and listener follow the viewed ground. Zero disables.");
        viewInterval = cfg.Bind("Motion", "ViewInterval", .25f, "Seconds between automatic game camera adjustments.");
        jumpDelay = cfg.Bind("Motion", "ViewJumpDelay", 1f, "Seconds to leave deliberate map jumps alone.");
        recordHands = cfg.Bind("Diagnostics", "RecordHands", false, "Record both controllers, UI routing and observed orders to BepInEx/xr-input. Local playtests only.");
        traceInput = cfg.Bind("Diagnostics", "TraceInput", false, "Log input readiness and press transitions for load and selection tests.");
        probeRequest = cfg.Bind("Diagnostics", "HandProbe", "", "Solo test with HeadPath=Hold only. One shot: panel|world hover|click|drag|grab|reset|confirm|dock x0 y0 x1 y1 or world spread x y startHalfSpan endHalfSpan (normalized bottom left). For travel use world sticks leftX leftY rightY rightX. Clear to re-arm.");
        probeFrames = cfg.Bind("Diagnostics", "ProbeFrames", 40, "Frames per probe stage, minimum two.");
        enabled = cfg.Bind("Motion", "MotionControls", false, "Experimental hand lasers and HUD. Enable before launching in TwoCameras / Separate. Keeps the monitor view live.");
        menus = cfg.Bind("Motion", "MenuScreen", true, "Show the game's setup screen on a seated panel before battle. Requires motion controls and RenderEvent.");
        movableHud = cfg.Bind("Motion", "MovableHud", true, "Grip a battle HUD control to detach its region. Hold Reset UI to restore.");
        worldHud = cfg.Bind("Motion", "WorldHud", false, "Anchor detached HUD parts in game coordinates instead of tracking metres.");
        modularHud = cfg.Bind("Hud", "Dashboard", true, "Arrange map, resources, roster and commands around the player in battle.");
        panelScale = cfg.Bind("Hud", "DashboardScale", 1.5f, "Initial battle control size relative to the native page.");
        rosterDrop = cfg.Bind("Hud", "RosterDrop", .44f, "Lower the roster and hotkeys along the dashboard in metres to clear world selection.");
        panelGap = cfg.Bind("Hud", "PanelGap", .045f, "Spacing between stacked panels in metres.");
        snapRange = cfg.Bind("Hud", "SnapRange", .055f, "Snap nearby panel edges on release, in metres. Zero disables.");
        mapTop = cfg.Bind("Hud", "MapTop", .405f, "Top of the minimap in dashboard mode.");
        cardTop = cfg.Bind("Hud", "CardTop", .56f, "Top of the command panel in dashboard mode.");
        cardLeft = cfg.Bind("Hud", "CardLeft", .784f, "Left edge of the dashboard command panel.");
        stripTop = cfg.Bind("Hud", "StripTop", .1875f, "Top of the dashboard roster.");
        resourceRight = cfg.Bind("Hud", "ResourceRight", .245f, "Right edge of the resource and population panel.");
        resizeMin = cfg.Bind("Hud", "ResizeMin", .5f, "Smallest two-grip size relative to initial panel size.");
        resizeMax = cfg.Bind("Hud", "ResizeMax", 2.5f, "Largest two-grip size relative to initial panel size.");
        TabWidth = cfg.Bind("Hud", "TabWidth", .14f, "Width of each individual grip tab in metres.");
        TabHeight = cfg.Bind("Hud", "TabHeight", .032f, "Height of each individual grip tab in metres.");
        HidePauseDim = cfg.Bind("Hud", "HidePauseDim", true, "Hide the game's black pause overlay so paused panels stay see-through.");
        SaveHud = cfg.Bind("Hud", "RememberLayout", true, "Remember released panel positions and sizes across battles. Hold Reset UI to clear them.");
        FollowTips = cfg.Bind("Hud", "FollowTips", true, "Show detected native tooltips next to the hovered control.");
        TipGap = cfg.Bind("Hud", "TipGap", .06f, "Horizontal clearance from the laser to the tooltip in metres.");
        hud.Overheads.Bind(cfg);
        hud.Selection.Bind(cfg);
        hudPitch = cfg.Bind("Hud", "BattlePitch", 38f, "Degrees below the seated horizon for the initial battle page.");
        HandleWidth = cfg.Bind("Hud", "HandleWidth", .25f, "Width of each page grip in metres.");
        HandleHeight = cfg.Bind("Hud", "HandleHeight", .065f, "Height of each page grip in metres.");
        MapCut = cfg.Bind("Hud", "MapRight", .225f, "Right edge of the map area.");
        CommandCut = cfg.Bind("Hud", "CommandLeft", .796f, "Left edge of the commands.");
        RosterCut = cfg.Bind("Hud", "RosterTop", .166f, "Top of the squad strip.");
        ControlCut = cfg.Bind("Hud", "ControlsTop", .48f, "Top of the side controls.");
        HeaderCut = cfg.Bind("Hud", "HeaderBottom", .70f, "Bottom of the top strip.");
        TooltipCut = cfg.Bind("Hud", "TooltipLeft", .555f, "Left edge of the command tooltip area.");
        fixedPivot = cfg.Bind("Motion", "FixedPivot", true, "Scale and twist around the ground below the player. Turn off to restore laser approach.");
        deadZone = cfg.Bind("Motion", "StickDeadZone", .18f, "Radial stick dead zone, 0 to below 1.");
        travelSpeed = cfg.Bind("Motion", "TravelSpeed", 1f, "Left stick horizontal travel in tracking metres per second.");
        liftSpeed = cfg.Bind("Motion", "LiftSpeed", .8f, "Right stick raises the viewer in tracking metres per second.");
        snapDegrees = cfg.Bind("Motion", "SnapDegrees", 30f, "Degrees per right-stick flick. Zero disables.");
        smoothTurn = cfg.Bind("Motion", "SmoothTurn", false, "Turn continuously with right stick X instead of snapping.");
        smoothSpeed = cfg.Bind("Motion", "SmoothTurnSpeed", 90f, "Degrees per second at full right-stick deflection.");
        snapThreshold = cfg.Bind("Motion", "SnapThreshold", .7f, "Right stick deflection for snap turn.");
        boostCap = cfg.Bind("Motion", "TravelBoost", 5f, "Maximum speed multiplier near soldier scale. One disables.");
        groundPlane = cfg.Bind("Motion", "GroundPlane", 0f, "Fallback ground elevation if no surface under the viewer.");
        travelMaxDt = cfg.Bind("Motion", "TravelMaxStep", .05f, "Maximum stick travel time in a single frame, seconds.");
        followPointer = cfg.Bind("Motion", "FollowPointer", true, "On a blocked terrain press, pan the desktop camera and retry once while held.");
        upright = cfg.Bind("Motion", "WorldUpright", true, "Use the RTS heading only. Look down to see the tabletop.");
        resetSeconds = cfg.Bind("Motion", "RecenterHold", 1f, "Hold B or Y to reset origin, heading and table. Zero disables.");
        uiSlop = cfg.Bind("Motion", "UiDragThreshold", .06f, "Trigger drift allowed before dragging, fraction of display height.");
        SquadTapRadius = cfg.Bind("Motion", "SquadTapRadius", 3f, "On missed trigger taps, look this many game metres for squadmates bracketing the pointer. Zero disables.");
        worldSlop = cfg.Bind("Motion", "WorldDragThreshold", .012f, "Drift before box selection, fraction of display height.");
        clickTolerance = cfg.Bind("Motion", "WorldClickTolerance", .04f, "Initial controller jitter allowance, fraction of display height.");
        clickSeconds = cfg.Bind("Motion", "WorldClickSeconds", .25f, "Seconds before normal fine drag threshold applies. Zero disables.");
        dragOverUi = cfg.Bind("Motion", "DragOverScreenUi", true, "A held trigger or A/X drag keeps following the hand where the game's own screen UI or the screen edge would stop it.");
        occlusionLimit = cfg.Bind("Motion", "OcclusionLimit", 2f, "Metres between the laser point and what the desktop camera sees at that pixel before a press pans the camera to the laser point and retries once. Zero turns it off.");
        orderDrag = cfg.Bind("Motion", "OrderDragThreshold", .15f, "A/X pointer travel before an order becomes a right drag, fraction of display height. Smaller travel releases at the press point.");
        clipHighRays = cfg.Bind("Motion", "ClipHighRays", Battlefield.ClipHighRaysByDefault, "Start descending controller rays at SurfaceHeight to skip overhead boundaries.");
        maxHeight = cfg.Bind("Motion", "SurfaceHeight", 50f, "Reject map boundary surfaces beyond this absolute elevation in game units.");
        reach = cfg.Bind("Motion", "SurfaceRange", 300f, "Maximum battlefield pick distance in game units.");
        minDot = cfg.Bind("Motion", "MinDotRatio", .004f, "Minimum pointer radius as fraction of eye distance.");
        hotkeys = cfg.Bind("Motion", "GroupButtons", true, "Laser buttons for native control groups 1 to 5 in battle.");
        slotSize = cfg.Bind("Motion", "GroupSize", .09f, "Side of each square in metres.");
        StatusInterval = cfg.Bind("Motion", "BadgeInterval", .2f, "Seconds between roster and notification updates.");
        AlertSeconds = cfg.Bind("Motion", "AlertSeconds", 8f, "Keep the last attack target available for this many seconds.");
        SaveSeconds = cfg.Bind("Motion", "GroupHold", .75f, "Hold trigger then release on the same group to assign.");
        ShortcutWidth = cfg.Bind("Motion", "ShortcutWidth", .14f, "Width per shortcut in metres. Zero hides all three.");
        MarkerRatio = cfg.Bind("Motion", "GroundRing", .013f, "Radius divided by distance. Zero hides ground rings.");
        PulseSeconds = cfg.Bind("Motion", "OrderPulse", .65f, "Duration of the outgoing order pulse.");
        PortraitStart = cfg.Bind("Motion", "PortraitStart", .267f, "First roster portrait centre, screen fraction.");
        PortraitStep = cfg.Bind("Motion", "PortraitStep", .0325f, "Horizontal roster stride, screen fraction.");
        PortraitY = cfg.Bind("Motion", "PortraitY", .07f, "Roster portrait centre from bottom.");
        PortraitWidth = cfg.Bind("Motion", "PortraitWidth", .025f, "Portrait crop as fraction of screen width.");
        ArrowDistance = cfg.Bind("Motion", "ArrowDistance", 1.2f, "Alert arrow distance in metres.");
        ArrowDrop = cfg.Bind("Motion", "ArrowDrop", .36f, "Alert arrow below gaze in metres.");
        slotGap = cfg.Bind("Motion", "GroupGap", .014f, "Spacing between buttons in metres.");
        slotOffset = cfg.Bind("Motion", "GroupOffset", .02f, "Gap above the HUD in metres.");
        GuideWidth = cfg.Bind("Hud", "GuideWidth", 1.24f, "Width of the open controls card in metres. Zero hides it.");
        ResetUISeconds = cfg.Bind("Hud", "ResetUISeconds", 2f, "Trigger hold to reset just the dashboard layout. Zero disables.");
        ResetHomeSeconds = cfg.Bind("Hud", "ResetHomeSeconds", 12f, "Show Reset UI at home after a battle recenter for this many seconds.");
        ResetUIWidth = cfg.Bind("Hud", "ResetUIWidth", .24f, "Reset button width in metres at home and before roster scaling.");
        GuideGap = cfg.Bind("Hud", "GuideGap", .022f, "Gap between the controls card and roster in metres.");
        follow = cfg.Bind("Motion", "FollowGrab", true, "Ask the RTS camera to centre on the table after releasing grip, so native picking follows the move.");
        left = cfg.Bind("Motion", "PreferLeft", false, "Prefer left for simultaneous presses and initial hover.");
        press = cfg.Bind("Motion", "Press", .65f, "Trigger and grip activation.");
        release = cfg.Bind("Motion", "Release", .35f, "Trigger and grip release.");
        motion = cfg.Bind("Motion", "HoverMotion", .012f, "Aim vector change per frame to take hover from the other hand.");
        minSpan = cfg.Bind("Motion", "MinSpan", .09f, "Minimum horizontal grip separation in metres for twist and scale.");
        minScale = cfg.Bind("Motion", "MinRatio", .024f, "Minimum ratio of game units per metre to WorldScale.");
        groundZoom = cfg.Bind("Motion", "GroundZoom", true, "Spread towards the pointed surface and level the camera at minimum ratio.");
        clearFocus = cfg.Bind("Motion", "GroundClearFocus", true, "Suspend depth of field in fixed-pivot battle or during auto approach, including the monitor.");
        humanHeight = cfg.Bind("Motion", "GroundEyeHeight", 1.65f, "Eye height in metres above the pointed ground at minimum ratio.");
        standOff = cfg.Bind("Motion", "GroundDistance", 4f, "Horizontal viewing distance in metres at minimum ratio.");
        maxScale = cfg.Bind("Motion", "MaxRatio", 4f, "Maximum ratio of game units per metre to WorldScale.");
        distance = cfg.Bind("Motion", "PanelDistance", 1.2f, "HUD distance in metres.");
        width = cfg.Bind("Motion", "PanelWidth", 1.5f, "HUD width in metres.");
        MenuScale = cfg.Bind("Motion", "MenuScale", Panel.DefaultMenuScale,
            "Scale pregame screens relative to PanelWidth. Use 1 for the original size. Battle HUD size is unchanged.");
        drop = cfg.Bind("Motion", "PanelDrop", .05f, "HUD centre below gaze in metres.");
        beam = cfg.Bind("Motion", "LaserRadius", .001f, "Laser half width in metres.");
        dot = cfg.Bind("Motion", "DotRadius", .006f, "Pointer half width in metres.");
        scan = cfg.Bind("Motion", "HudScanInterval", .5f, "Seconds between HUD discovery attempts.");
    }

    public static void Init(OpenXr xr, ulong instance, ulong session)
    {
        if (!Active) return;
        try
        {
            hud.Subscribe();
            if (KeyboardMouse)
            {
                XrStereoPlugin.L.LogInfo("Native keyboard and mouse, no XR hand actions");
                return;
            }
            if (!placementHook && XrStereoPlugin.VerifiedBuild != 0)
            {
                try
                {
                    var update = HarmonyLib.AccessTools.Method(typeof(KingArt.Input.InputModes.ConstructionPlacementInputMode), "Update");
                    new HarmonyLib.Harmony("local.dow4vr.preview").Patch(update,
                        postfix: new HarmonyLib.HarmonyMethod(typeof(GamePointer), nameof(GamePointer.ObservePlacement)));
                    placementHook = true;
                }
                catch (Exception e) { XrStereoPlugin.L.LogWarning($"Construction follow unavailable: {e.Message}"); }
            }
            hands = new XrHands(xr, instance, session, msg => XrStereoPlugin.L.LogInfo(msg));
        }
        catch (Exception ex) { Fail(ex); }
    }

    public static void Fail(Exception ex)
    {
        failed = true;
        XrStereoPlugin.L.LogError($"Motion disabled: {ex}");
        Reset();
    }

    public static void ShowHomeReset()
    {
        if (Active && !Menu && hud.Parts.Modular)
            hud.HomeResetUntil = Time.unscaledTime + ResetHomeSeconds.Value;
    }

    public static void Reset(bool preserveLayout = false)
    {
        Cancel();
        if (!preserveLayout) hud.ForgetSession();
        hud.Parts.Reset();
        table = new();
        previousContext = null;
        pendingPan = null;
    }

    static void Cancel()
    {
        EdgeControl(null);
        GamePointer.ClearPlacement();
        followView.Reset();
        previewFollow.Reset();
        previousHeight = null;
        markerWorld = hud.Preview = null;
        leftReset.Update(false, false, 0, 0);
        rightReset.Update(false, false, 0, 0);
        pauseButton.Update(false, false, 0, 0);
        drive.Cancel();
        twoHanded = false;
        hud.Parts.Cancel();
        hud.ShowGuide = false;
        hud.BattleControls = false;
        hud.UpdateReset(0, false);
        pulseUntil = 0;
        hud.Pulse = hud.AlertPoint = null;
        hud.Selection.Clear();
        router.Cancel();
        menuWatchdog.Reset();
        probe.Stop();
        table.Release();
        cursor = new(-1, default, Button.Up, 0);
        if (KeyboardMouse) { hud.MousePoint = null; return; }
        try { mouse.Release(); }
        catch (Exception e) { XrStereoPlugin.L.LogError($"Motion release failed: {e}"); }
    }

    public static void EndTick()
    {
        if (hands != null && last != Time.frameCount) Cancel();
    }

    internal static N3 N(Vector3 v) => new(v.x, v.y, v.z);
    internal static Vector3 U(N3 v) => new(v.X, v.Y, v.Z);
    static Vector3 P(XrPosef p) => new(p.Px, p.Py, -p.Pz);
    static Quaternion Q(XrPosef p) => new(-p.Qx, -p.Qy, p.Qz, p.Qw);
    static Quaternion Turn => new(table.Rotation.X, table.Rotation.Y, table.Rotation.Z, table.Rotation.W);

    public static void Frame(Camera camera, ref Vector3 pos, ref Quaternion rot, ref float scale, Vector3 origin,
        Quaternion recenter, XrView[] views, ulong space, long time, InputGate viewGate)
    {
        if (!Active || (!KeyboardMouse && hands == null)) return;
        try
        {
            if (KeyboardMouse)
            {
                // Preserve the game's pitched anchor, zoom and pan. Head pose and IPD
                // are added by the stereo renderer exactly as in camera-only mode.
                var centre = recenter * ((P(views[0].Pose) + P(views[1].Pose)) / 2 - origin);
                NativeFrame(camera, pos, rot, scale, centre, recenter * Q(views[0].Pose));
                return;
            }
            if (!Menu && upright.Value)
            {
                var level = Battlefield.Upright(N(rot * Vector3.forward));
                rot = new Quaternion(level.X, level.Y, level.Z, level.W);
            }
            if (pendingPan.HasValue)
            {
                var delta = Quaternion.Inverse(rot) * (pos - pendingPan.Value) / scale;
                table.Rebase(N(delta));
                pendingPan = null;
                previousHeight = pos.y;
                heightUntil = Time.unscaledTime + settleSeconds.Value;
                XrStereoPlugin.L.LogInfo($"Motion observed RTS camera delta in metres {delta}");
            }
            else if (previousHeight.HasValue && Time.unscaledTime < heightUntil && !Menu)
            {
                // The RTS camera pans immediately, then eases to local terrain.
                // Compensate only vertical motion. Intentional map jumps still work.
                if (pos.y != previousHeight.Value)
                    table.Rebase(N(Quaternion.Inverse(rot) * Vector3.up * ((pos.y - previousHeight.Value) / scale)));
                previousHeight = pos.y;
            }
            var head = recenter * ((P(views[0].Pose) + P(views[1].Pose)) / 2 - origin);
            TacticalPause = !Menu && mouse.Paused && !mouse.PauseDialog;
            PauseDim.Step(TacticalPause, HidePauseDim.Value);
            // Fallback when the dim graphic wasn't found: drop the see-through backdrop tiles.
            hud.Parts.BackdropHidden = TacticalPause && !PauseDim.Hiding;
            hud.Split = !Menu && !mouse.PauseDialog && movableHud.Value && 0 < MapCut.Value && MapCut.Value < TooltipCut.Value &&
                TooltipCut.Value < CommandCut.Value && CommandCut.Value < 1 && 0 < RosterCut.Value &&
                RosterCut.Value < ControlCut.Value && ControlCut.Value < HeaderCut.Value && HeaderCut.Value < 1;
            hud.Handles = movableHud.Value && (Menu || hud.Split) && HandleWidth.Value > 0 && HandleHeight.Value > 0;
            if (!movableHud.Value || (!Menu && !hud.Split)) hud.Parts.Reset();
            hud.Parts.Anchor(table, hud.Split && worldHud.Value, N(pos), new(rot.x, rot.y, rot.z, rot.w), scale);
            (hud.Parts.WholeMin, hud.Parts.WholeMax, hud.Parts.MinSpan) = (resizeMin.Value, resizeMax.Value, minSpan.Value);
            hud.Place(Menu ? Quaternion.identity : Quaternion.Euler(hudPitch.Value, 0, 0),
                distance.Value, width.Value, drop.Value);
            bool simulate = XrStereoPlugin.HeadPath.Value == "Hold" && !string.IsNullOrWhiteSpace(probeRequest.Value);
            if (!simulate) probe.Suspend(probeRequest.Value);
            bool focused = viewGate == InputGate.Unknown;
            bool desktop = focused && Application.isFocused;
            bool ready = desktop && hud.Ready;
            bool connected = ready && mouse.Connected();
            bool synced = connected && !simulate && hands.Sync();
            var gate = focused ? InputReadiness.Check(focused, desktop, ready, connected, simulate, synced) : viewGate;
            if (traceInput.Value && (previousGate != gate || traceWidth != Screen.width || traceHeight != Screen.height))
            {
                traceWidth = Screen.width;
                traceHeight = Screen.height;
                XrStereoPlugin.L.LogInfo($"Input frame={Time.frameCount} gate={gate} screen={traceWidth}x{traceHeight} menu={Menu} camera={camera?.GetInstanceID()} page={hud.Parts.Page.Centre} prior={cursor.Button}");
            }
            bool gateChanged = previousGate != gate;
            if (gateChanged)
                XrStereoPlugin.L.LogInfo($"Input gate {previousGate} -> {gate} menu={Menu} appFocus={Application.isFocused} hudReady={hud.Ready} screen={Screen.width}x{Screen.height}");
            previousGate = gate;
            if (gateChanged && gate is not (InputGate.Hands or InputGate.Probe)) TraceGate();
            if (gate is InputGate.Hands or InputGate.Probe)
            {
                var state = mouse.Observe(camera);
                bool loading = mouse.Loading;
                bool inputReset = previousContext != state.Context || wasLoading != loading;
                if (inputReset)
                {
                    // Drop outgoing input, keeping the player's pinned panels and table.
                    Cancel();
                    hud.GuideOpen = false;
                    previousContext = state.Context;
                    wasLoading = loading;
                }
                EdgeControl(state.Battle && preventEdge.Value ? camera : null);
                if (!(release.Value > 0 && release.Value < press.Value && press.Value <= 1 &&
                    minSpan.Value > 0 && minScale.Value > 0 && maxScale.Value >= minScale.Value &&
                    distance.Value > 0 && width.Value > 0 && scale > 0 && deadZone.Value >= 0 && deadZone.Value < 1 &&
                    travelSpeed.Value >= 0 && liftSpeed.Value >= 0 && travelMaxDt.Value > 0 && boostCap.Value >= 1 &&
                    snapThreshold.Value > deadZone.Value && snapThreshold.Value <= 1 && snapDegrees.Value is >= 0 and <= 180))
                    throw new InvalidOperationException("Invalid motion settings");
                hud.Groups = mouse.Groups;
                hud.ShowGroups = Hotkeys && state.Battle && slotSize.Value > 0 && slotGap.Value >= 0;
                hud.BattleControls = state.Battle;
                hud.ShowGuide = state.Battle && GuideWidth.Value > 0;
                XrHands.Sample ls = default, rs = default;
                if (simulate)
                {
                    if (probe.Start(probeRequest.Value))
                    {
                        probePoint = null;
                        XrStereoPlugin.L.LogInfo($"Motion probe {probeRequest.Value}");
                    }
                    if (!state.Battle && !(mouse.CanPause && probeRequest.Value.StartsWith("panel pause ")) &&
                        !(Menu && probeRequest.Value.StartsWith("panel ", StringComparison.Ordinal) &&
                        !probeRequest.Value.Contains(" grab "))) probe.Stop();
                    if (probe.Running)
                    {
                        var pair = probe.Next(probeFrames.Value);
                        if (probeRequest.Value.StartsWith("panel prompt ", StringComparison.Ordinal))
                            rs = new(false, default, default, 0, 0, Confirm:pair.Right.Confirm ? 1 : 0, PromptActive:true);
                        else if (pair.Right != default) rs = Simulate(pair.Right, 1, camera, pos, rot, scale, origin, recenter);
                        if (probe.TwoHands)
                            ls = Simulate(pair.Left, -1, camera, pos, rot, scale, origin, recenter);
                    }
                }
                else
                {
                    ls = hands.Get(0, space, time, mouse.Title);
                    rs = hands.Get(1, space, time, mouse.Title);
                }
                bool Hold(HoldButton button, XrHands.Sample sample) =>
                    button.Update(sample.Valid, sample.Reset >= press.Value, Time.unscaledTime, resetSeconds.Value);
                if (Hold(leftReset, ls) | Hold(rightReset, rs))
                {
                    XrStereoPlugin.L.LogInfo("Motion controller recenter");
                    Cancel();
                    recenterPending = true;
                    return;
                }
                GamePointer.Ground = px => SurfaceRay(camera.ScreenPointToRay(new Vector3(px.X, px.Y, 0)), camera, out var g) ? N(g.point) : null;
                var l = Sample(0, ls, camera, pos, rot, scale, origin, recenter, state.Battle, out var lh);
                var r = Sample(1, rs, camera, pos, rot, scale, origin, recenter, state.Battle, out var rh);
                var pickSpace = new PickSpace(pos + rot * U(table.Offset) * scale, rot * Turn, scale * table.Scale);
                int priorGrips = cursor.Grips;
                cursor = router.Step(new(l, r, lh, rh, state.Selected, state.Battle, state.Context, mouse.Groups, mouse.SelectionStamp,
                        ground => Project(camera, ground)),
                    press.Value, release.Value, motion.Value, left.Value ? 0 : 1,
                    uiSlop.Value * Screen.height, worldSlop.Value * Screen.height,
                    mouse.Title ? new N2(Screen.width, Screen.height) * .5f : null,
                    InputReadiness.MenuPageGrips(Menu, hud.Handles, hud.Parts.Held, hud.Picked[0], hud.Picked[1]),
                    Time.unscaledTime, SaveSeconds.Value, clickTolerance.Value * Screen.height, clickSeconds.Value,
                    orderDrag.Value * Screen.height, ResetUISeconds.Value);
                hud.UpdateReset(router.ResetProgress, cursor.Button == Button.Guide && cursor.Hit.Surface == Surface.ResetUI);
                if (cursor.ResetUI)
                {
                    hud.ClearLayout(simulate);
                    XrStereoPlugin.L.LogInfo($"Dashboard reset by trigger hold, simulated={simulate}");
                }
                if (cursor.ToggleGuide) hud.GuideOpen = !hud.GuideOpen;
                bool back = state.Battle && (leftReset.Tapped || rightReset.Tapped) &&
                    cursor.Grips == 0 && cursor.Button == Button.Up;
                if (back && hud.GuideOpen) { hud.GuideOpen = false; back = false; }
                pauseButton.Update(rs.Valid && mouse.CanPause, rs.Pause >= press.Value, Time.unscaledTime, 0);
                bool pause = pauseButton.Tapped && !back && cursor.Grips == 0 && cursor.Button == Button.Up;
                bool panelGrip = (hud.Split || hud.Handles) && hud.Parts.Step(cursor.Grips, hud.Picked[0], hud.Picked[1],
                    l, r, N(hud.Starts[0]), N(hud.Starts[1]));
                if (hud.Parts.Changed) hud.Released(simulate);
                if (panelGrip) hud.RefreshBar();
                if (panelGrip || !state.Battle) cursor = cursor with { Grips = 0 };
                UiThrottle.ObserveMotion(
                    panelGrip || cursor.Grips != 0 || cursor.Button != Button.Up ||
                    cursor.Hit.Surface is Surface.Ui or Surface.Hotkey or Surface.Guide or Surface.ResetUI,
                    mouse.SelectionStamp, mouse.OrdersSent, Time.unscaledTime);
                if (!inactiveGripLogged && (ls.InactiveGrip || rs.InactiveGrip))
                {
                    inactiveGripLogged = true;
                    XrStereoPlugin.L.LogInfo($"XrHands squeeze inactive while trigger active (L={ls.InactiveGrip} R={rs.InactiveGrip}); pointing/clicking kept active.");
                }
                if (menuWatchdog.ShouldReport(Menu, ls.Trigger >= press.Value || rs.Trigger >= press.Value, cursor.Button, panelGrip, Time.unscaledTime))
                {
                    XrStereoPlugin.L.LogWarning($"Menu input blocked: gate={gate} hands={ls.Valid}/{rs.Valid} triggers={ls.Trigger:F2}/{rs.Trigger:F2} grips={ls.Grip:F2}/{rs.Grip:F2} armed={router.ArmedTriggers}/{router.ArmedGrips} hit={lh.Surface}/{rh.Surface} picked={hud.Picked[0]}/{hud.Picked[1]} held={hud.Parts.Held} appFocus={Application.isFocused}");
                }
                if (cursor.Focus) Pan(camera, pos, groundPoints[cursor.Owner], cursor.Hit.Occluded ? "occluded" : "blocked");
                var placement = mouse.Placement;
                bool placing = placement != null;
                markerWorld = null;
                hud.Placing = placing && previewTolerance.Value > 0;
                if (hud.Placing && cursor.Owner >= 0 && cursor.Hit.Surface == Surface.World &&
                    placement._previewStructure?.Instance is GameObject ghost && ghost != null && ghost.activeInHierarchy)
                {
                    var point = ghost.transform.position;
                    if (ViewFollow.CurrentPreview(N(groundPoints[cursor.Owner]), N(placement._pickedMousePosition),
                            N(point), previewTolerance.Value))
                    {
                        markerWorld = point;
                        hud.Allowed = placement._structurePlacement?.AllowPlacing == true;
                    }
                }
                if (state.Battle && followPlacement.Value && ViewFollow.FollowPreview(cursor, placing))
                {
                    var target = groundPoints[cursor.Owner];
                    if (previewFollow.Request(N(target),null,Time.unscaledTime,
                            previewRadius.Value, viewInterval.Value))
                        Pan(camera, pos, target, "placement");
                }
                else previewFollow.Reset();
                Approach? aim = null;
                if (cursor.Grips == 3) twoHanded = true;
                if (!fixedPivot.Value && groundZoom.Value && cursor.Grips == 3 && priorGrips != 3 &&
                    humanHeight.Value > 0 && standOff.Value > 0)
                {
                    // Use the preferred controller's beam, independent of HUD hit testing.
                    int side = left.Value ? 0 : 1;
                    var start = hud.Starts[side];
                    var direction = (hud.Ends[side] - start).normalized;
                    var ray = new Ray(pos + rot * U(table.Map(N(start))) * scale, rot * Turn * direction);
                    if (SurfaceRay(ray, camera, out var hit))
                    {
                        // A laser may hit the top of a unit. Sample the ground where
                        // the viewer will stand, so that hit cannot lift the eyes.
                        var target = hit.point;
                        var forward = Vector3.ProjectOnPlane(rot * Turn * Vector3.forward, Vector3.up).normalized;
                        float units = scale * minScale.Value;
                        var above = target + (Vector3.up * humanHeight.Value - forward * standOff.Value) * units;
                        if (SurfaceRay(new Ray(above, Vector3.down), camera, out var floor))
                            target.y = floor.point.y;
                        var point = Quaternion.Inverse(rot) * (target - pos) / scale;
                        aim = new Approach(N(point), humanHeight.Value, standOff.Value);
                        XrStereoPlugin.L.LogInfo($"Zoom aim {hit.point}, floor {target.y}, camera {pos}, pitch {rot.eulerAngles.x}, FOV {camera.fieldOfView}, near {camera.nearClipPlane}");
                    }
                }
                if (fixedPivot.Value && state.Battle)
                    table.TrackAnchor(cursor.Grips, N(pos), new(rot.x, rot.y, rot.z, rot.w), scale);
                var up = N(Quaternion.Inverse(rot) * Vector3.up);
                if (fixedPivot.Value && cursor.Grips == 3 && priorGrips != 3)
                {
                    var eye = pos + rot * U(table.Map(N(head))) * scale;
                    float floor = SurfaceRay(new Ray(eye, Vector3.down), camera, out var under)
                        ? under.point.y : groundPlane.Value;
                    foot = table.Foot(N(head), up, (eye.y - floor) / (scale * table.Scale));
                    XrStereoPlugin.L.LogInfo($"Scale floor {floor} under {eye}");
                }
                table.Move(cursor.Grips, l.Position, r.Position, up,
                    minSpan.Value, minScale.Value, maxScale.Value, aim, fixedPivot.Value ? foot : null);
                if (!state.Battle || panelGrip || cursor.Grips != 0 || cursor.Button != Button.Up)
                    drive.Cancel();
                else
                {
                    var forward = recenter * Q(views[0].Pose) * Vector3.forward;
                    var boost = StickDrive.Boost(table.Scale, boostCap.Value);
                    table.Translate(drive.Step(ls.Valid, ls.Stick, rs.Valid, rs.Stick, N(forward),
                        deadZone.Value, travelSpeed.Value, liftSpeed.Value, Math.Min(Time.unscaledDeltaTime, travelMaxDt.Value),
                        snapThreshold.Value, smoothTurn.Value ? smoothSpeed.Value : 0) * boost);
                    float degrees = drive.Angle(smoothTurn.Value ? 0 : snapDegrees.Value);
                    if (degrees != 0 && float.IsFinite(degrees))
                        table.Snap(N(head), up, degrees * Mathf.Deg2Rad);
                }
                hud.Progress = router.SaveProgress;
                hud.Selection.Update(camera, mouse, cursor, state.Battle, pos + rot * U(table.Offset) * scale,
                    rot * Turn, scale * table.Scale, head, recenter * Q(views[0].Pose) * Vector3.up, back || pause);
                int before = mouse.OrdersSent;
                if (traceInput.Value)
                {
                    var pressState = (ls.Valid, rs.Valid, ls.Trigger >= press.Value, rs.Trigger >= press.Value,
                        cursor.Button, mouse.ObservedSelection);
                    if (pressState != lastPress)
                    {
                        lastPress = pressState;
                        XrStereoPlugin.L.LogInfo($"Input frame={Time.frameCount} gate={gate} context={state.Context} hands={ls.Valid}/{rs.Valid} triggers={ls.Trigger:F2}/{rs.Trigger:F2} hit={lh.Surface}/{rh.Surface} raw={lh.Pixel}/{rh.Pixel} owner={cursor.Owner} routed={cursor.Button}@{cursor.Hit.Pixel} native={mouse.ObservedSelection} count={mouse.SelectedCount}");
                    }
                }
                mouse.Send(cursor, back, pause);
                if (Recording())
                    RecordFrame(pickSpace, time, head, origin, recenter, ls, rs, lh, rh,
                        state.Context, inputReset, panelGrip, state.Battle);
                if (mouse.OrdersSent != before && cursor.Hit.Surface == Surface.World && cursor.Owner >= 0)
                {
                    // A/X can commit a drag after the ray has left the press point.
                    var pixel = cursor.Hit.Pixel;
                    pulsePoint = SurfaceRay(camera.ScreenPointToRay(new Vector3(pixel.X,pixel.Y,0)),camera,out var down)
                        ? down.point : groundPoints[cursor.Owner];
                    pulseUntil = Time.unscaledTime + PulseSeconds.Value;
                }
                mouse.ApplyGroup(cursor);
                if (cursor.Action is GroupAction.Army or GroupAction.Base or GroupAction.Alert &&
                    mouse.Shortcut(cursor.Action) is Vector3 destination)
                    Pan(camera, pos, destination, "shortcut", true);
                if (priorGrips == 3 && cursor.Grips != 3 && table.Level > 0)
                    XrStereoPlugin.L.LogInfo($"Zoom released at {pos + rot * U(table.Offset) * scale}, units/metre {scale * table.Scale}, level {table.Level}");
                if (follow.Value && !(fixedPivot.Value && twoHanded) && priorGrips != 0 && cursor.Grips == 0 &&
                    ((priorGrips & 1) == 0 || l.Valid) && ((priorGrips & 2) == 0 || r.Valid))
                    FollowGrab(camera, pos, rot, scale);
                if (cursor.Grips == 0) twoHanded = false;
                if (state.Battle && viewRadius.Value > 0 && pendingPan == null)
                {
                    if (cursor.Action is GroupAction.Base or GroupAction.Alert ||
                        cursor.Hit.Surface == Surface.Ui && cursor.Button == Button.Select)
                        followView.Defer(Time.unscaledTime, jumpDelay.Value);
                    // Send queues Up. Until Unity consumes it, a head pan can move
                    // the target under the release pixel for either mouse button.
                    else if (ViewFollow.CanFollow(cursor, placing, panelGrip,
                        orderHeld: guardOrderRelease.Value && mouse.RightHeld,
                        selectHeld: guardSelectionRelease.Value && mouse.LeftHeld) && !hud.GuideOpen)
                    {
                        var at = pos + rot * U(table.Map(N(head))) * scale;
                        var forward = rot * Turn * recenter * Q(views[0].Pose) * Vector3.forward;
                        if (forward.y < 0 && SurfaceRay(new Ray(at, forward), camera, out var targetHit) &&
                            SurfaceRay(camera.ViewportPointToRay(new(.5f,.5f,0)), camera, out var nativeHit) &&
                            followView.Request(N(targetHit.point), N(nativeHit.point), Time.unscaledTime, viewRadius.Value, viewInterval.Value))
                            Pan(camera, pos, targetHit.point, "head");
                    }
                }
                last = Time.frameCount;
            }
            eyeWorld = pos + rot * U(table.Map(N(head))) * scale;
            nativeCamera = camera;
            gaze = rot * Turn * recenter * Q(views[0].Pose) * Vector3.forward;
            pos += rot * U(table.Offset) * scale;
            rot *= Turn;
            scale *= table.Scale;
            hud.AlertPoint = hud.ShowGuide && mouse.Alert is Vector3 alert ?
                Quaternion.Inverse(rot) * (alert - pos) / scale : null;
            hud.Pulse = !Menu && (Time.unscaledTime < pulseUntil ||
                (cursor.Button == Button.Order && cursor.Hit.Surface == Surface.World)) ?
                Quaternion.Inverse(rot) * (pulsePoint - pos) / scale : null;
            hud.PulseTime = pulseUntil - Time.unscaledTime;
            hud.Head = head;
            hud.Up = Quaternion.Inverse(rot) * Vector3.up;
            hud.Preview = !Menu && markerWorld is Vector3 marker ?
                Quaternion.Inverse(rot) * (marker - pos) / scale : null;
            if (!Menu) hud.Overheads.Place(hud.Parts, hud.Split, pos, rot, scale, head, recenter * Q(views[0].Pose), cursor);
        }
        catch (Exception e) { Fail(e); }
    }

    static void NativeFrame(Camera camera, Vector3 pos, Quaternion rot, float scale, Vector3 head, Quaternion facing)
    {
        nativeCamera = camera;
        eyeWorld = pos + rot * head * scale;
        gaze = rot * facing * Vector3.forward;
        hud.Split = hud.Handles = hud.ShowGuide = false;
        hud.Place(Quaternion.identity, distance.Value, width.Value, drop.Value);
        hud.Head = head;
        hud.Up = Quaternion.Inverse(rot) * Vector3.up;
        hud.MousePoint = null;
        cursor = new(-1, default, Button.Up, 0);
        mouse.Observe(camera);
        if (!Menu) hud.Overheads.Place(hud.Parts, false, pos, rot, scale, head, facing, cursor);
        if (!Application.isFocused || !hud.Ready) return;
        var device = UnityEngine.InputSystem.Mouse.current;
        if (device == null) return;
        var point = device.position.ReadValue();
        N2 pixel = new(point.x, point.y);
        if (!NativePointer.TryUv(pixel, new(Screen.width, Screen.height), out var uv)) return;
        // Read only. The native event system remains the sole owner of clicks.
        hud.MousePoint = hud.PointAt(uv);
        bool world = !Menu && !mouse.PauseDialog && UnityEngine.EventSystems.EventSystem.current != null && !hud.IsUi(pixel);
        if (world && SurfaceRay(camera.ScreenPointToRay(new(point.x, point.y, 0)), camera, out var hit))
            hud.MousePoint = Quaternion.Inverse(rot) * (hit.point - pos) / scale;
        cursor = new(-1, new(world ? Surface.World : Surface.Ui, pixel), Button.Up, 0);
        last = Time.frameCount;
    }

    internal static bool SurfaceRay(Ray ray, Camera camera, out RaycastHit hit, bool hand = false)
    {
        float range = Math.Min(reach.Value, camera.farClipPlane);
        // A boundary can be the nearest collider even though it is above
        // SurfaceHeight. Start the hand query where the ray enters play.
        float skip = Battlefield.RayStart(ray.origin.y, ray.direction.y, maxHeight.Value,
            hand && clipHighRays.Value);
        hit = default;
        if (skip >= range) return false;
        if (skip > 0) ray.origin = ray.GetPoint(skip);
        if (!Physics.Raycast(ray, out hit, range - skip, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;
        if (skip > 0) hit.distance += skip;
        return Battlefield.Playable(hit.point.y, hit.distance, maxHeight.Value, reach.Value);
    }

    static readonly ViewFollow previewFollow = new();
    static ConfigEntry<float> previewRadius;
    static void EdgeControl(Camera camera)
    {
        if (edgeCamera != null && (camera == null || edgeCamera.MainCamera != camera))
        {
            if (edgeWasOn) edgeCamera._isUsingScreenEdgeScrolling = true;
            edgeCamera = null;
        }
        if (camera == null) return;
        if (edgeCamera == null)
        {
            edgeCamera = camera.GetComponentInParent(Il2CppType.Of<RTSCamera>())?.TryCast<RTSCamera>();
            if (edgeCamera == null || edgeCamera.MainCamera != camera) { edgeCamera = null; return; }
            edgeWasOn = edgeCamera._isUsingScreenEdgeScrolling;
        }
        if (edgeCamera._isUsingScreenEdgeScrolling) edgeCamera._isUsingScreenEdgeScrolling = false;
    }

    static void Pan(Camera camera, Vector3 pos, Vector3 target, string reason, bool jump = false)
    {
        var rts = camera.GetComponentInParent(Il2CppType.Of<RTSCamera>())?.TryCast<RTSCamera>();
        if (rts == null || rts.MainCamera != camera || rts.FollowingTarget)
        {
            TracePan(target, reason, false);
            XrStereoPlugin.L.LogWarning("Motion skipped pan, no free RTS camera on this anchor");
            return;
        }
        XrStereoPlugin.L.LogInfo($"Motion request RTS focus at {target}");
        pendingPan = jump ? null : pos;
        rts.FocusOnPosition(target, true);
        TracePan(target, reason, true);
        if (jump) { previousHeight = null; table.Jump(); }
    }

    static void FollowGrab(Camera camera, Vector3 pos, Quaternion rot, float scale)
    {
        // The native camera still looks down even when tracking space is level.
        var centre = new Ray(pos + rot * U(table.Offset) * scale,
            rot * Turn * Quaternion.Inverse(rot) * camera.transform.forward);
        Vector3 target;
        if (table.Level > 0 && table.Focus is N3 focus) target = pos + rot * U(focus) * scale;
        else if (SurfaceRay(centre, camera, out var hit)) target = hit.point;
        else return;
        Pan(camera, pos, target, "grab");
    }

    static XrHands.Sample Simulate(HandProbe.Pose pose, int side, Camera camera, Vector3 pos,
        Quaternion rot, float scale, Vector3 origin, Quaternion recenter)
    {
        var start = new Vector3(side * .16f, -.13f, .08f) + U(pose.Offset);
        var target = pose.ResetUI ? U(hud.ResetTile.Centre) : pose.Guide ? hud.GuidePoint : probe.Shortcut != 0 ? hud.ShortcutPoint(probe.Shortcut) : hud.PointAt(pose.Target);
        if (pose.Dock)
        {
            probePoint ??= target;
            target = probePoint.Value + U(pose.Offset);
        }
        if (!pose.Panel)
        {
            // A stationary test hand must keep aiming at the same terrain after a pan.
            if (!probePoint.HasValue || !probe.FixedAim)
            {
                var ray = camera.ViewportPointToRay(new Vector3(pose.Target.X, pose.Target.Y, 0));
                if (!SurfaceRay(ray, camera, out var point)) return default;
                probePoint = point.point;
            }
            target = Quaternion.Inverse(Turn) *
                (Quaternion.Inverse(rot) * (probePoint.Value - pos) / scale - U(table.Offset)) / table.Scale;
        }
        var p = origin + Quaternion.Inverse(recenter) * start;
        var q = Quaternion.Inverse(recenter) * Quaternion.LookRotation(target - start, Vector3.up);
        if (pose.Roll != 0) q *= Quaternion.AngleAxis(pose.Roll, Vector3.forward);
        var xr = new XrPosef { Px = p.x, Py = p.y, Pz = -p.z, Qx = -q.x, Qy = -q.y, Qz = q.z, Qw = q.w };
        return new(true, xr, xr, pose.Trigger, pose.Grip, pose.Reset ? 1 : 0, pose.Confirm ? 1 : 0, pose.Stick, pose.Pause ? 1 : 0);
    }

    // Where the native camera sees a ground point now, or null when it can't be clicked.
    static N2? Project(Camera camera, N3 ground, bool holding = false)
    {
        var screen = camera.WorldToScreenPoint(U(ground));
        return GroundPixel.Of(N(screen), new N2(Screen.width, Screen.height),
            hud.IsUi(new N2(screen.x, screen.y)), holding);
    }

    static Hand Sample(int index, XrHands.Sample sample, Camera camera, Vector3 pos, Quaternion rot,
        float scale, Vector3 origin, Quaternion recenter, bool battle, out Hit hit)
    {
        hit = default;
        if (!sample.Valid) return sample.PromptActive
            ? new(false, default, default, sample.Trigger, 0, sample.Confirm, PromptActive:true) : default;
        var ray = new Ray(recenter * (P(sample.Aim) - origin), recenter * Q(sample.Aim) * Vector3.forward);
        var wrist = recenter * Q(sample.GripPose);
        var hand = new Hand(true, N(recenter * (P(sample.GripPose) - origin)), N(ray.direction), sample.Trigger, sample.Grip,
            sample.Confirm, new(wrist.x, wrist.y, wrist.z, wrist.w));
        float length = distance.Value;
        if (!battle || !router.CapturesWorld(index)) hit = hud.Pick(index, ray, out length);
        hud.Ground[index] = false;
        if (hit.Surface == Surface.None && battle && hud.Picked[index] < 0)
        {
            var world = new Ray(pos + rot * U(table.Map(N(ray.origin))) * scale, rot * Turn * ray.direction);
            if (SurfaceRay(world, camera, out var point, hand: true))
            {
                hud.Ground[index] = true;
                groundPoints[index] = point.point;
                length = point.distance / (scale * table.Scale);
                var ground = N(point.point);
                bool holding = battle && router.CapturesWorld(index);
                if (Project(camera, ground, holding && dragOverUi.Value) is N2 pixel)
                {
                    bool occluded = !holding && followPointer.Value && occlusionLimit.Value > 0 &&
                        GroundPixel.Occluded(ground, SurfaceRay(camera.ScreenPointToRay(new Vector3(pixel.X, pixel.Y, 0)),
                            camera, out var seen) ? N(seen.point) : null, occlusionLimit.Value);
                    hit = new(Surface.World, pixel, World: ground, Occluded: occluded);
                }
                else if (followPointer.Value)
                {
                    var screen = camera.WorldToScreenPoint(point.point);
                    hit = new(Surface.Blocked, new N2(screen.x, screen.y), World: ground);
                }
            }
        }
        hud.Visible[index] = true;
        hud.ValidHit[index] = hud.Picked[index] >= 0 || hit.Surface is not (Surface.None or Surface.Blocked);
        if (!hud.ValidHit[index] && !hud.Ground[index]) length = distance.Value;
        hud.Starts[index] = ray.origin;
        hud.Ends[index] = ray.GetPoint(length);
        if (battle)
        {
            var aim = recenter * Q(sample.Aim);
            ControllerModels.Place(index, HandModel.AimInWorld(N(pos), new(rot.x, rot.y, rot.z, rot.w), scale, table,
                N(ray.origin), new(aim.x, aim.y, aim.z, aim.w)));
        }
        return hand;
    }

    public static void Draw(RenderTexture target, Matrix4x4 projection, Vector3 eye, Quaternion orientation)
    {
        if (!Active || (!KeyboardMouse && hands == null)) return;
        try { hud.Draw(target, projection, eye, orientation, cursor); }
        catch (Exception e) { Fail(e); }
    }
}
