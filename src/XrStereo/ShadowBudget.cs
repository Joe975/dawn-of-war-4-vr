using UnityEngine.Rendering.HighDefinition;

namespace DawnOfWar4Vr.XrStereo;

// Scale existing in-memory HDRP overrides only. Multiple volumes can share
// one profile. Reapply from its original value on a live setting change.
internal sealed class ShadowBudget
{
    readonly Dictionary<HDShadowSettings, (float original, float written)> saved = new();
    float current = 1;

    public bool Update(float factor, Func<IEnumerable<HDShadowSettings>> profiles)
    {
        if (!(factor > 0 && factor < 1)) factor = 1;
        if (factor == current) return false;
        foreach (var (settings, range) in saved)
            if (settings != null && settings.maxShadowDistance.value == range.written)
                settings.maxShadowDistance.value = range.original;
        saved.Clear();
        current = factor;
        if (factor < 1)
            foreach (var settings in profiles())
            {
                if (settings == null || saved.ContainsKey(settings)) continue;
                var distance = settings.maxShadowDistance;
                if (!distance.overrideState || !(distance.value > 0)) continue;
                var original = distance.value;
                distance.value = original * factor;
                saved.Add(settings, (original, distance.value));
            }
        return true;
    }

    public int Count => saved.Count;
}

// Keep the native distance, lights and split locations. Only cap active HDRP
// overrides, never replace a lower count or write through a shared profile twice.
internal sealed class CascadeBudget
{
    readonly Dictionary<HDShadowSettings, (int original, int written)> saved = new();
    int current;
    public int Count => saved.Count;

    public bool Update(int limit, Func<IEnumerable<HDShadowSettings>> profiles)
    {
        if (limit is < 1 or > 3) limit = 0;
        if (limit == current) return false;
        foreach (var (settings, state) in saved)
            if (settings != null && settings.cascadeShadowSplitCount.value == state.written)
                settings.cascadeShadowSplitCount.value = state.original;
        saved.Clear();
        current = limit;
        if (limit == 0) return true;
        foreach (var settings in profiles())
        {
            if (settings == null || saved.ContainsKey(settings)) continue;
            var splits = settings.cascadeShadowSplitCount;
            if (splits == null || !splits.overrideState || splits.value <= limit) continue;
            int original = splits.value;
            splits.value = limit;
            if (splits.value != original) saved.Add(settings, (original, splits.value));
        }
        return true;
    }
}
