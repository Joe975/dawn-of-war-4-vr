namespace DawnOfWar4Vr.XrStereo;

internal enum OutlineMode
{
    Default = 0,
    NoTerrain = 1,
    Off = 2
}

internal interface IOutlinePassTarget
{
    object Key { get; }
    bool Alive { get; }
    int LayerMask { get; set; }
}

internal interface IOutlineVolumeTarget
{
    object Key { get; }
    bool Alive { get; }
    string Name { get; }
    bool Enabled { get; set; }
    IEnumerable<IOutlinePassTarget> Passes { get; }
}

// Controls only the game's Outline CustomPassVolumes (never Fog of War).
// Supports stripping Terrain layers from outline pass culling masks or disabling
// outline volumes entirely for A/B measurement, restoring exact original state.
internal sealed class OutlineBudget
{
    private readonly Dictionary<object, (IOutlineVolumeTarget Vol, bool OrigEnabled)> savedVolumes = new();
    private readonly Dictionary<object, (IOutlinePassTarget Pass, int OrigMask)> savedPasses = new();
    private OutlineMode current = OutlineMode.Default;
    private int currentTerrainBits;

    public int VolumesChanged => savedVolumes.Count;
    public int PassesChanged => savedPasses.Count;

    public static OutlineMode Parse(string raw) => (raw ?? "").Trim().ToLowerInvariant() switch
    {
        "noterrain" or "no-terrain" or "stripterrain" => OutlineMode.NoTerrain,
        "off" or "disable" or "disabled" => OutlineMode.Off,
        _ => OutlineMode.Default
    };

    public static bool IsOutlineVolume(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name.Contains("fog", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("fow", StringComparison.OrdinalIgnoreCase)) return false;
        return name.Contains("outline", StringComparison.OrdinalIgnoreCase);
    }

    public static int StripLayers(int mask, int bitsToStrip) => mask & ~bitsToStrip;

    public bool Update(OutlineMode want, int terrainLayerBits, Func<IEnumerable<IOutlineVolumeTarget>> enumerate)
    {
        bool active = want != OutlineMode.Default;
        if (want == current && terrainLayerBits == currentTerrainBits &&
            (!active || savedVolumes.Count > 0 || savedPasses.Count > 0))
            return false;

        RestoreAll();
        current = want;
        currentTerrainBits = terrainLayerBits;
        if (!active) return true;

        foreach (var vol in enumerate())
        {
            if (vol == null || !vol.Alive || vol.Key == null || !IsOutlineVolume(vol.Name)) continue;
            if (want == OutlineMode.Off)
            {
                if (!vol.Enabled || savedVolumes.ContainsKey(vol.Key)) continue;
                savedVolumes.Add(vol.Key, (vol, vol.Enabled));
                vol.Enabled = false;
            }
            else if (want == OutlineMode.NoTerrain && terrainLayerBits != 0)
            {
                foreach (var pass in vol.Passes)
                {
                    if (pass == null || !pass.Alive || pass.Key == null || savedPasses.ContainsKey(pass.Key)) continue;
                    int orig = pass.LayerMask;
                    int stripped = StripLayers(orig, terrainLayerBits);
                    if (stripped == orig) continue;
                    savedPasses.Add(pass.Key, (pass, orig));
                    pass.LayerMask = stripped;
                }
            }
        }
        return true;
    }

    public void RestoreAll()
    {
        foreach (var (pass, orig) in savedPasses.Values)
            if (pass.Alive) pass.LayerMask = orig;
        savedPasses.Clear();
        foreach (var (vol, orig) in savedVolumes.Values)
            if (vol.Alive) vol.Enabled = orig;
        savedVolumes.Clear();
    }
}
