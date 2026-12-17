using Il2CppInterop.Runtime;
using UnityEngine;
using N3 = System.Numerics.Vector3;

namespace DawnOfWar4Vr.XrStereo;

internal sealed partial class GamePointer
{
    // The game owns the press and drag. Only reconcile a completed selection
    // after Unity has consumed its mouse-up, before observing the next selection.
    (int Frame, IntPtr Manager, HeadBox Box)? pendingBox;
    readonly List<int> priorBox = new(), wantedBox = new();
    bool boxWarned;

    public int[] SelectedIds()
    {
        var selection = manager?.CurrentlySelectedEntities;
        if (selection == null || string.IsNullOrEmpty(Motion.ProbeRequest)) return null;
        var ids = new int[selection.Count];
        for (int i=0; i<ids.Length; i++) ids[i] = selection[i];
        return ids;
    }

    KingArt.Battle.BattleManager BoxBattle()
    {
        if (!GameBuild.SupportsSquads(XrStereoPlugin.VerifiedBuild) || manager == null || view == null || Placement != null)
            return null;
        var battle = view.ViewModel?.BattleManager?.TryCast<KingArt.Battle.BattleManager>();
        var input = battle?.BattleInput?.TryCast<KingArt.Input.InputModes.BattleInput>();
        var current = input?.CurrentInputMode;
        var mode = input?.SelectionMode;
        return mode != null && !mode._controlActive && current != null &&
            (current.Pointer == input._defaultInputMode?.Pointer || current.Pointer == mode.Pointer)
            ? battle : null;
    }

    public bool BeginBox(bool append)
    {
        var battle = BoxBattle();
        if (battle?._entityService?.SpatialService == null || KingArt.BattleLib.Battle.UnitSystem == null) return false;
        priorBox.Clear();
        if (append)
        {
            var selected = manager.CurrentlySelectedEntities;
            for (int i=0; i<selected.Count; i++) priorBox.Add(selected[i]);
        }
        return true;
    }

    public void EndBox(HeadBox box)
    {
        if (manager != null && held == Button.Select && !hoveringUi)
            pendingBox = (Time.frameCount, manager.Pointer, box);
    }

    void CompleteBox()
    {
        var pending = pendingBox;
        pendingBox = null;
        if (pending is not { } due || Time.frameCount != due.Frame + 1 || manager?.Pointer != due.Manager ||
            held != Button.Up || LeftHeld || RightHeld) return;
        try
        {
            var battle = BoxBattle();
            var service = battle?._entityService;
            var spatial = service?.SpatialService;
            var system = KingArt.BattleLib.Battle.UnitSystem;
            if (system == null || spatial == null ||
                !system.TryGetUnitsForBattleSlot(battle.LocalPlayerBattleSlotId, out var ids)) return;
            var structures = KingArt.BattleLib.Battle.ManableStructureSystem;
            wantedBox.Clear();
            for (int i=0; i<ids.Count; i++)
            {
                var unit = system.GetUnit(ids[i]);
                if (unit == null || !unit.IsActive || unit.IsMarkedForDelayedDeath) continue;
                int id = unit.EntityId;
                if (!service.IsOwner(id) || !service.IsSelectable(id) || structures?.IsInManableStructure(id) == true ||
                    !service.IsVisibleInFogOfWar(id,out bool fog) || fog) continue;
                if (!spatial.TryGetFloorPosition(id,out var floor) || !float.IsFinite(floor.sqrMagnitude)) return;
                bool inside = priorBox.Contains(id) || due.Box.Contains(Motion.N(floor));
                var models = unit.Members;
                for (int j=0; !inside && j<models.Count; j++)
                {
                    var member = models[j];
                    if (member == null || member.IsDying || member.IsDead ||
                        !system.TryGetMemberPosition(id,j,out var position)) continue;
                    // Simulation map Y is negative Unity Z. Use the squad's floor elevation.
                    inside = due.Box.Contains(new N3(position.X,floor.y,-position.Y));
                }
                if (inside) wantedBox.Add(id);
            }
            // Preserve native structure clicks and avoid replaying a matching selection.
            if (wantedBox.Count == 0 && manager.IsStructureSelected()) return;
            bool matches = SelectedCount == wantedBox.Count;
            foreach (int id in wantedBox) matches &= manager.IsSelected(id);
            if (!matches)
            {
                if (wantedBox.Count == 0) manager.ClearSelection(true);
                for (int i=0; i<wantedBox.Count; i++) manager.SelectEntity(wantedBox[i], i==0);
            }
            if (!string.IsNullOrEmpty(Motion.ProbeRequest))
                XrStereoPlugin.L.LogInfo($"Head box nativeMatch={matches} wanted=[{string.Join(",",wantedBox)}] accepted=[{string.Join(",",SelectedIds())}]");
        }
        catch (Exception e)
        {
            if (!boxWarned) XrStereoPlugin.L.LogWarning($"Head box selection unavailable: {e.Message}");
            boxWarned = true;
        }
    }
}
