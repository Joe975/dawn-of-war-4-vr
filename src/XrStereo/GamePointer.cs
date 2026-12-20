using Il2CppInterop.Runtime;
using TitleView = Assets.Code.UI.com.kingart.dow.ui.Views.IISView;
using KingArt.UI.Views;
using KingArt.Selection;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using N2 = System.Numerics.Vector2;

namespace DawnOfWar4Vr.XrStereo;

// Queue events only inside this Unity player. Never inject desktop input.
internal sealed partial class GamePointer
{
    Mouse device;
    public bool LeftHeld => device != null && device.leftButton.isPressed;
    public bool RightHeld => device != null && device.rightButton.isPressed;
    Button held;
    readonly StuckMouseGuard stuckMouse = new();
    int sentFrame = -1, blockedFrame = -1;
    internal object Output => new { queued = sentFrame == Time.frameCount, pixel = last, button = held,
        key = synthetic.ToString(), physicalDrag = blockedFrame == Time.frameCount,
        observed = ObserveMouse() };
    object ObserveMouse()
    {
        try
        {
            var p = device.position.ReadValue();
            return new { pixel = new N2(p.x, p.y), select = device.leftButton.isPressed, order = device.rightButton.isPressed };
        }
        catch (Exception e) { return new { unavailable = e.Message }; }
    }
    N2 last;
    InGameHudView view;
    TitleView title;
    bool hoveringUi;
    float titleScan;
    public bool Title { get; private set; }

    bool AtPrompt()
    {
        if (!Motion.Menu) return false;
        if (title == null && Time.unscaledTime >= titleScan)
        {
            titleScan = Time.unscaledTime + Motion.ScanInterval;
            title = UnityEngine.Object.FindObjectOfType(Il2CppType.Of<TitleView>(), false)
                ?.TryCast<TitleView>();
        }
        var model = title != null && title.isActiveAndEnabled ? title.ViewModel : null;
        return model != null && !model.IsLoading && !model.PhotosensitivityWarningActive;
    }
    LoadingMenuView loading;
    public bool Loading => loading != null && loading.isActiveAndEnabled;
    ISelectionManager manager;
    public int Groups { get; private set; }

    public void ApplyGroup(Cursor cursor)
    {
        if (manager == null || cursor.Action is not (GroupAction.Save or GroupAction.Recall)) return;
        int slot = cursor.Hit.Slot;
        var group = manager.QuickGroupSelectUnits;
        if (cursor.Action == GroupAction.Save)
        {
            if (!manager.IsUnitOrStructureSelected()) return;
            manager.AssignSelectedEntitiesToGroup(slot, false);
        }
        else
        {
            if (!group.ContainsKey(slot) || group[slot].Count == 0) return;
            manager.SelectGroup(slot, false);
        }
        var selected = manager.CurrentlySelectedEntities;
        var saved = manager.QuickGroupSelectUnits;
        var ids = saved.ContainsKey(slot) ? saved[slot] : null;
        bool matches = ids != null && ids.Count > 0 && ids.Count == selected.Count;
        for (int i = 0; matches && i < selected.Count; i++) matches = ids.Contains(selected[i]);
        XrStereoPlugin.L.LogInfo($"Motion group request={cursor.Action} slot={slot} observed={ids?.Count ?? 0} selected={selected.Count} match={matches}");
    }

    public KingArt.Input.InputModes.UnitSelectionInputMode NativeDrag =>
        held == Button.Select && !hoveringUi && view != null
            ? view.ViewModel?.BattleManager?.TryCast<KingArt.Battle.BattleManager>()?
                .BattleInput?.TryCast<KingArt.Input.InputModes.BattleInput>()?.SelectionMode : null;
    public KingArt.Input.InputModes.UnitAttackInputMode NativeAttack =>
        held == Button.Order && !hoveringUi && view != null
            ? view.ViewModel?.BattleManager?.TryCast<KingArt.Battle.BattleManager>()?
                .BattleInput?.TryCast<KingArt.Input.InputModes.BattleInput>()?.AttackInput : null;
    int? observed;
    public int? ObservedSelection => observed;
    public int SelectedCount => manager?.CurrentlySelectedEntities?.Count ?? 0;
    long? previous;
    float nextScan;
    bool inspected;
    void InspectBindings()
    {
        if (inspected || string.IsNullOrWhiteSpace(Motion.ProbeRequest)) return;
        inspected = true;
        try
        {
            var actions = InputSystem.ListEnabledActions();
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                var controls = action.controls;
                for (int j = 0; j < controls.Count; j++)
                    if (controls[j].device == Keyboard.current)
                        XrStereoPlugin.L.LogInfo($"Motion binding {action.name} = {controls[j].name}");
            }
        }
        catch (Exception ex) { XrStereoPlugin.L.LogWarning($"Motion binding inventory unavailable: {ex.Message}"); }
    }

    public bool HasHud()
    {
        if ((view == null || !view.isActiveAndEnabled) && Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + Motion.ScanInterval;
            // The gameplay HUD becomes active while the loading screen is still
            // covering it. Track that screen through its last visible frame.
            loading = UnityEngine.Object.FindObjectOfType(Il2CppType.Of<LoadingMenuView>(), false)?.TryCast<LoadingMenuView>();
            view = UnityEngine.Object.FindObjectOfType(Il2CppType.Of<InGameHudView>(), false)?.TryCast<InGameHudView>();
        }
        return view != null && view.isActiveAndEnabled;
    }

    public bool Paused => Time.timeScale <= 0 || (view != null && view.ViewModel?._pauseDialog == true);
    public bool PauseDialog => view != null && view.ViewModel?._pauseDialog == true;
    public bool CanPause => !Motion.Menu && view != null && view.isActiveAndEnabled &&
        view.ViewModel != null && !view.ViewModel._pauseDialog;

    public (bool Battle, int? Selected, long Context) Observe(Camera anchor)
    {
        var model = !Motion.Menu && HasHud() ? view.ViewModel : null;
        var selection = model != null && !model._pauseDialog ? model.SelectionManager : null;
        // A tactical pause (timeScale 0, no pause dialog) stays a battle: dashboard, flying and scaling
        // keep working so the player can look around (Joe 2026-12-15). The Escape pause dialog does not.
        bool battle = selection != null;
        manager = battle ? selection : null;
        if (Motion.KeyboardMouse)
        {
            int? current = battle && selection.IsUnitOrStructureSelected() ? selection.MainSelection : null;
            if (observed != current || previous != (battle ? 1L : 0L))
                XrStereoPlugin.L.LogInfo($"Native observed battle={battle} mainSelection={current?.ToString() ?? "none"}");
            observed = current;
            previous = battle ? 1L : 0L;
            return (battle, observed, battle ? 1L : 0L);
        }
        CompleteBox();
        if (battle) UpdateDashboard();
        else ClearDashboard();
        if (battle) InspectBindings();
        Groups = 0;
        if (manager != null && Motion.Hotkeys)
        {
            var saved = manager.QuickGroupSelectUnits;
            for (int i = 1; i <= GroupBar.Count; i++)
                if (saved.ContainsKey(i) && saved[i]?.Count > 0) Groups |= 1 << i;
        }
        int? selected = battle && selection.IsUnitOrStructureSelected() ? selection.MainSelection : null;
        Title = AtPrompt();
        long context = Title ? long.MaxValue : Motion.Menu ? long.MinValue + (uint)Motion.ScreenId :
            battle ? selection.Pointer.ToInt64() : -Math.Abs((long)anchor.GetInstanceID());
        if (selected != observed || previous != context)
        {
            XrStereoPlugin.L.LogInfo($"Motion observed battle={battle} mainSelection={selected?.ToString() ?? "none"} title={Title}");
            observed = selected;
            previous = context;
        }
        return (battle, selected, context);
    }

    public bool Connected()
    {
        var current = Mouse.current;
        if (device != null && (current == null || current.Pointer != device.Pointer))
        {
            Release();
            device = null;
            return false;
        }
        device = current;
        return device != null && device.added && device.enabled;
    }

    Keyboard keyboard;
    Key synthetic;
    unsafe void KeyState(Key key)
    {
        if (synthetic == key && (key == Key.None || Keyboard.current == keyboard)) return;
        var current = synthetic == Key.None ? Keyboard.current : keyboard;
        if (current == null || !current.added)
        {
            synthetic = Key.None;
            return;
        }
        var memory = StateEvent.From(current, out var evt, Allocator.Temp);
        try
        {
            var state = StateEvent.From(evt);
            if (state == null || !state->stateFormat.Equals(KeyboardState.Format) ||
                state->stateSizeInBytes < sizeof(KeyboardState))
                throw new InvalidOperationException("Unsupported keyboard state");
            var keys = (KeyboardState*)state->state;
            if (synthetic != Key.None) keys->Release(synthetic);
            if (current != Keyboard.current || !current.enabled ||
                (key != Key.None && current[key].isPressed)) key = Key.None;
            if (key != Key.None) keys->Press(key);
            if (synthetic != Key.None || key != Key.None) InputSystem.QueueEvent(evt);
            synthetic = key;
            keyboard = current;
            XrStereoPlugin.L.LogInfo($"Motion keyboard={key}");
        }
        finally { memory.Dispose(); }
    }

    // Keep the native click, including double-clicks and exact enemy/building hits.
    // Only resolve a miss after the game has consumed the matching mouse-up.
    bool plainPress, tapWarned;
    (int Frame, int Hand, N2 Point)? pendingTap;
    readonly List<N2> members = new();

    void CheckTap(Cursor cursor, bool cancel)
    {
        var due = pendingTap;
        pendingTap = null;
        bool start = held == Button.Up && cursor.Button == Button.Select;
        bool end = held == Button.Select && cursor.WorldTap.HasValue;
        bool armed = plainPress;
        if (start || cursor.Button != Button.Select || cancel) plainPress = false;
        if ((!start && !end && due == null) || cancel || manager == null ||
            cursor.Hit.Surface != Surface.World || cursor.Shift || cursor.Pending || cursor.Grips != 0 ||
            Placement != null || !GameBuild.SupportsSquads(XrStereoPlugin.VerifiedBuild) || Motion.SquadTapRadius.Value <= 0) return;
        try
        {
            var battle = view.ViewModel.BattleManager?.TryCast<KingArt.Battle.BattleManager>();
            var input = battle?.BattleInput?.TryCast<KingArt.Input.InputModes.BattleInput>();
            var mode = input?.SelectionMode;
            // The default battle mode groups several handlers including selection.
            var current = input?.CurrentInputMode;
            bool normal = mode != null && current != null &&
                (current.Pointer == input._defaultInputMode?.Pointer || current.Pointer == mode.Pointer) &&
                !mode.Dragging && !mode._modifySelectionActive && !mode._shiftActive && !mode._controlActive;
            if (!string.IsNullOrEmpty(Motion.ProbeRequest))
                XrStereoPlugin.L.LogInfo($"Motion squad tap start={start} end={end} normal={normal} default={current?.Pointer == input?._defaultInputMode?.Pointer} active={current?.Active} drag={mode?.Dragging} modify={mode?._modifySelectionActive} shift={mode?._shiftActive} ctrl={mode?._controlActive} hover={manager.CurrentlyHoveredEntities.Count} enemies={manager.MainEnemySelection} selected={SelectedCount} armed={armed}");
            if (!normal) return;
            if (start)
                plainPress = true;
            else if (end && armed && cursor.WorldTap is { } p && manager.CurrentlyHoveredEntities.Count == 0)
                pendingTap = (Time.frameCount, cursor.Owner, new(p.X, p.Z));
            else if (due is { } tap && tap.Frame + 1 == Time.frameCount && tap.Hand == cursor.Owner &&
                cursor.Button == Button.Up && !device.leftButton.isPressed && !device.rightButton.isPressed &&
                SelectedCount == 0 && manager.MainEnemySelection < 0 && !manager.IsUnitOrStructureSelected() && manager.CurrentlyHoveredEntities.Count == 0)
                SelectGap(battle, tap.Point);
        }
        catch (Exception e)
        {
            if (!tapWarned) XrStereoPlugin.L.LogWarning($"Squad tap unavailable: {e.Message}");
            tapWarned = true;
        }
    }

    void SelectGap(KingArt.Battle.BattleManager battle, N2 point)
    {
        var system = KingArt.BattleLib.Battle.UnitSystem;
        var service = battle._entityService;
        if (system == null || service == null ||
            !system.TryGetUnitsForBattleSlot(battle.LocalPlayerBattleSlotId, out var ids)) return;
        var tap = new SquadTap(point, Motion.SquadTapRadius.Value);
        var structures = KingArt.BattleLib.Battle.ManableStructureSystem;
        for (int i = 0; i < ids.Count; i++)
        {
            var unit = system.GetUnit(ids[i]);
            if (unit == null || !unit.IsActive || unit.IsMarkedForDelayedDeath) continue;
            int id = unit.EntityId;
            if (!service.IsOwner(id) || !service.IsSelectable(id) || structures?.IsInManableStructure(id) == true ||
                !service.IsVisibleInFogOfWar(id, out bool fog) || fog) continue;
            var models = unit.Members;
            int count = models.Count;
            if (count < 2) continue;
            members.Clear();
            for (int j = 0; j < count; j++)
            {
                var member = models[j];
                if (member == null || member.IsDying || member.IsDead ||
                    !system.TryGetMemberPosition(id, j, out var pos)) continue;
                // Battle map Y runs opposite Unity Z.
                members.Add(new(pos.X, -pos.Y));
            }
            if (!string.IsNullOrEmpty(Motion.ProbeRequest))
                XrStereoPlugin.L.LogInfo($"Motion squad {id} tap={point} members={string.Join(" ", members)}");
            tap.Consider(id, members);
        }
        if (tap.Choice is int chosen)
        {
            manager.SelectEntity(chosen, true);
            XrStereoPlugin.L.LogInfo($"Motion squad tap entity={chosen} accepted={manager.IsSelected(chosen)}");
        }
    }

    public void Send(Cursor cursor, bool back, bool pause)
    {
        CheckTap(cursor, back || pause);
        if (back && manager != null && manager.IsUnitOrStructureSelected())
        {
            manager.ClearSelection(true);
            back = false;
        }
        var shortcut = pause ? Key.Pause : back ? Key.Escape : Key.None;
        if (synthetic == Key.LeftShift && !string.IsNullOrEmpty(Motion.ProbeRequest))
        {
            var battle = view?.ViewModel?.BattleManager?.TryCast<KingArt.Battle.BattleManager>()?
                .BattleInput?.TryCast<KingArt.Input.InputModes.BattleInput>();
            XrStereoPlugin.L.LogInfo($"Motion observed queue={battle?.QueueOrder}");
        }
        if (cursor.Owner < 0 || cursor.Hit.Surface is Surface.Hotkey or Surface.Blocked or Surface.Guide or Surface.ResetUI)
        {
            bool leave = hoveringUi && !Motion.Menu && held == Button.Up;
            Release();
            // Send one neutral move so the last command tooltip cannot stick to a miss.
            if (leave) Queue(new N2(Screen.width, Screen.height) * .5f, Button.Up);
            if (shortcut != Key.None) KeyState(shortcut);
            return;
        }
        hoveringUi = cursor.Hit.Surface == Surface.Ui;
        if (shortcut != Key.None) KeyState(shortcut);
        else if (cursor.Shift) KeyState(Key.LeftShift);
        else if (held == Button.Up || synthetic != Key.LeftShift) KeyState(Key.None);
        if (check is { } due && Time.frameCount > due.Frame)
        {
            // One frame later the game has consumed the event: where does that pixel land now?
            XrStereoPlugin.L.LogInfo($"Motion aim check next frame back={Fmt(Ground?.Invoke(due.Pixel))} err={Err(due.World, Ground?.Invoke(due.Pixel))}");
            check = null;
        }
        if (held != cursor.Button)
        {
            var landed = cursor.Hit.Surface == Surface.World ? Ground?.Invoke(cursor.Hit.Pixel) : null;
            XrStereoPlugin.L.LogInfo($"Motion request hand={cursor.Owner} surface={cursor.Hit.Surface} mouse={cursor.Button} at={cursor.Hit.Pixel}" +
                (cursor.Hit.Surface == Surface.World ? $" laser={Fmt(cursor.Hit.World)} back={Fmt(landed)} err={Err(cursor.Hit.World, landed)}" : ""));
            if (cursor.Hit.Surface == Surface.World && cursor.Button != Button.Up && cursor.Hit.World.HasValue)
                check = (Time.frameCount, cursor.Hit.Pixel, cursor.Hit.World.Value);
        }
        Queue(cursor.Hit.Pixel, cursor.Button);
    }

    // Diagnostic: ground under a screen pixel through the native camera, set by Motion each frame.
    internal static Func<N2, System.Numerics.Vector3?> Ground;
    (int Frame, N2 Pixel, System.Numerics.Vector3 World)? check;
    static string Fmt(System.Numerics.Vector3? v) => v is { } p ? $"({p.X:F1},{p.Y:F1},{p.Z:F1})" : "none";
    static string Err(System.Numerics.Vector3? a, System.Numerics.Vector3? b) =>
        a is { } p && b is { } q ? $"{System.Numerics.Vector3.Distance(p, q):F2}m" : "n/a";

    public void Release()
    {
        pendingBox = null;
        pendingTap = null;
        plainPress = false;
        hoveringUi = false;
        KeyState(Key.None);
        if (held == Button.Up) return;
        if (device != null && device.added) Queue(last, Button.Up);
        held = Button.Up;
        XrStereoPlugin.L.LogInfo("Motion released mouse");
    }

    public int OrdersSent { get; private set; }
    // Build menu modes can run alongside the selection mode. Observe the actual
    // updater rather than guessing placement from the most recent HUD click.
    static KingArt.Input.InputModes.ConstructionPlacementInputMode construction;
    static int updated = -1;
    internal static void ObservePlacement(KingArt.Input.InputModes.ConstructionPlacementInputMode __instance)
    {
        construction = __instance;
        updated = Time.frameCount;
    }
    internal static void ClearPlacement() { construction = null; updated = -1; }
    internal KingArt.Input.InputModes.ConstructionPlacementInputMode Placement =>
        manager != null && updated >= Time.frameCount - 1 ? construction : null;
    unsafe void Queue(N2 pixel, Button button)
    {
        var memory = StateEvent.From(device, out var evt, Allocator.Temp);
        try
        {
            var state = StateEvent.From(evt);
            if (state == null || !state->stateFormat.Equals(MouseState.Format) ||
                state->stateSizeInBytes < sizeof(MouseState))
                throw new InvalidOperationException("Unsupported mouse state");
            var mouse = (MouseState*)state->state;
            if (held == Button.Up && (mouse->buttons & 3) != 0)
            {
                blockedFrame = Time.frameCount;
                if (stuckMouse.ShouldClear(Motion.Menu, held, mouse->buttons))
                {
                    mouse->buttons = (ushort)(mouse->buttons & ~3);
                    InputSystem.QueueEvent(evt);
                    XrStereoPlugin.L.LogInfo("Menu auto-cleared stuck native mouse button");
                }
                return; // physical mouse owns a drag
            }
            stuckMouse.Reset();
            var target = new Vector2(pixel.X, pixel.Y);
            mouse->delta = target - mouse->position;
            mouse->position = target;
            mouse->scroll = Vector2.zero;
            mouse->buttons = (ushort)((mouse->buttons & ~3) | (int)button);
            InputSystem.QueueEvent(evt);
            sentFrame = Time.frameCount;
            if (button == Button.Order && held != Button.Order) OrdersSent++;
            held = button;
            last = pixel;
        }
        finally { memory.Dispose(); }
    }
}
