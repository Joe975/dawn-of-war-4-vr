using Il2CppInterop.Runtime;
using KingArt.BattleLib.Messages.Public;
using KingArt.UI.DataBindingItems.InGameHud;
using KingArt.Health;
using UnityEngine;

namespace DawnOfWar4Vr.XrStereo;

internal sealed partial class GamePointer
{
    internal readonly record struct Badge(int Count, int Card, float Health);
    public readonly Badge[] Badges = new Badge[GroupBar.Count + 1];
    public int SelectionStamp { get; private set; }
    public Vector3? Alert { get; private set; }
    public string AlertKind { get; private set; }
    int alertPriority;
    float until, refresh;
    long lastNotice;
    bool warned;
    readonly Dictionary<int,int> roster = new();

    public void ClearDashboard()
    {
        Alert = null;
        AlertKind = null;
        alertPriority = 0;
        lastNotice = 0;
        refresh = 0;
        Array.Clear(Badges);
    }

    void UpdateDashboard()
    {
        var selection = manager.CurrentlySelectedEntities;
        SelectionStamp = selection.Count;
        for (int i = 0; i < selection.Count; i++)
            SelectionStamp = unchecked(SelectionStamp * 31 + selection[i]);
        float now = Time.unscaledTime;
        if (now < refresh) return;
        refresh = now + Motion.StatusInterval.Value;
        if (now >= until) { Alert = null; AlertKind = null; alertPriority = 0; }
        try
        {
            var notices = view.ViewModel.IngameNotificationsModule?.Notifications;
            for (int i = (notices?.Count ?? 0) - 1; i >= 0; i--)
            {
                var item = notices[i];
                if (item == null || item.FadeOutComplete) continue;
                int priority = item.NotificationType switch
                {
                    IngameNotificationType.StructureUnderAttack => 3,
                    IngameNotificationType.RequisitionPointUnderAttack or IngameNotificationType.PowerNodeUnderAttack => 2,
                    IngameNotificationType.UnitUnderAttack => 1,
                    _ => 0
                };
                if (priority == 0 || priority < alertPriority) continue;
                var data = item.Payload;
                var target = data?.CameraTarget;
                if (target == null) continue;
                var location = target.GetPosition();
                if (!float.IsFinite(location.sqrMagnitude)) continue;
                if (lastNotice != data.Pointer.ToInt64())
                {
                    lastNotice = data.Pointer.ToInt64();
                    XrStereoPlugin.L.LogInfo($"Motion alert {item.NotificationType} target={location}");
                }
                Alert = location;
                AlertKind = item.NotificationType.ToString();
                alertPriority = priority;
                until = now + Motion.AlertSeconds.Value;
                if (priority == 3) break;
            }
        }
        catch (Exception ex) { Warn(ex); }

        Array.Clear(Badges);
        if (!Motion.Hotkeys) return;
        try
        {
            var module = view.ViewModel.UnitCardModule;
            if (module == null) return;
            var cards = module.UnitGroups;
            roster.Clear();
            int index = 0;
            // The native roster sorts by group. Rebuild positions on each
            // refresh so newly trained units and group transfers don't stick.
            void Include(UnitCardQuickSelectionViewModel group)
            {
                var units = group?.Units;
                for (int u = 0; u < (units?.Count ?? 0); u++)
                {
                    var card = units[u]?.TryCast<UnitCardViewModel>();
                    if (card != null) roster[card.EntityId] = index;
                    index++;
                }
            }
            for (int j = 0; j < cards.Count; j++) Include(cards[j]);
            if (module.UnitUnGroups != null) Include(module.UnitUnGroups);
            var bars = module.HealthBarManager?.TryCast<HealthBarManager>()?._healthBarViewModelsByEntityId;
            var groups = manager.QuickGroupSelectUnits;
            for (int i = 1; i <= GroupBar.Count; i++)
            {
                if (!groups.ContainsKey(i)) continue;
                var ids = groups[i];
                if (ids == null || ids.Count == 0) continue;
                int first = -1, samples = 0;
                float total = 0;
                for (int k = 0; k < ids.Count; k++)
                {
                    int id = ids[k];
                    if (roster.TryGetValue(id, out int card) && (first < 0 || card < first)) first = card;
                    if (bars == null || !bars.ContainsKey(id)) continue;
                    var list = bars[id];
                    for (int b = 0; b < list.Count; b++)
                    {
                        var bar = list[b];
                        if (bar == null || bar.EntityId != id) continue;
                        float value = bar.HealthProgressScale.x;
                        if (!float.IsFinite(value)) continue;
                        total += Mathf.Clamp01(value);
                        samples++;
                        break;
                    }
                }
                Badges[i] = new(ids.Count, first, samples == 0 ? -1 : total / samples);
            }
        }
        catch (Exception ex) { Warn(ex); }
    }

    void Warn(Exception ex)
    {
        if (warned) return;
        warned = true;
        XrStereoPlugin.L.LogWarning($"Motion dashboard data unavailable: {ex}");
    }

    public Vector3? Shortcut(GroupAction action)
    {
        if (manager == null) return null;
        try
        {
            if (action == GroupAction.Army)
            {
                manager.SelectAll(false);
                XrStereoPlugin.L.LogInfo($"Motion army selected={SelectedCount} roster={roster.Count}");
            }
            if (action == GroupAction.Alert) return Alert;
            if (action == GroupAction.Base)
            {
                var battle = view.ViewModel.BattleManager?.TryCast<KingArt.Battle.BattleManager>();
                var structures = battle?._structureSystem;
                if (structures == null) return null;
                var hqs = new Il2CppSystem.Collections.Generic.List<int>();
                structures.GetHqEntitiesOfBattleSlot(battle.LocalPlayerBattleSlotId, hqs);
                for (int i = 0; i < hqs.Count; i++)
                {
                    if (structures.TryGetStructurePuppet(hqs[i], out var puppet) && puppet != null)
                        return puppet.Position;
                }
            }
        }
        catch (Exception ex) { Warn(ex); }
        return null;
    }
}
