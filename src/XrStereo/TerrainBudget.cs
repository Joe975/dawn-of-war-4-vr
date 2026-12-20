namespace DawnOfWar4Vr.XrStereo;

internal readonly record struct TerrainConfig(float PixelError, int MaxLod, bool? DrawInstanced, bool DisableShadows)
{
    public bool Active => PixelError > 0 || MaxLod >= 0 || DrawInstanced.HasValue || DisableShadows;
    public static readonly TerrainConfig Default = new(0f, -1, null, false);

    public static TerrainConfig Parse(float pixelError, int maxLod, string instanced, string shadows)
    {
        float pe = pixelError > 0f && float.IsFinite(pixelError) ? Math.Clamp(pixelError, 1f, 200f) : 0f;
        int lod = maxLod >= 0 ? Math.Clamp(maxLod, 0, 6) : -1;
        bool? inst = (instanced ?? "").Trim().ToLowerInvariant() switch
        {
            "true" or "on" or "1" => true,
            "false" or "off" or "0" => false,
            _ => null
        };
        bool noShadows = (shadows ?? "").Trim().Equals("off", StringComparison.OrdinalIgnoreCase);
        return new(pe, lod, inst, noShadows);
    }
}

internal interface ITerrainTarget
{
    object Key { get; }
    bool Alive { get; }
    float HeightmapPixelError { get; set; }
    int HeightmapMaximumLOD { get; set; }
    bool DrawInstanced { get; set; }
    int ShadowCastingMode { get; set; }
}

// Live Terrain LOD/culling overrides with exact restoration of every touched terrain.
// Keeps original values per terrain instance so A/B switches and shutdown restore cleanly.
internal sealed class TerrainBudget
{
    private sealed class Saved
    {
        public ITerrainTarget Target;
        public float OrigPixelError;
        public int OrigMaxLod;
        public bool OrigInstanced;
        public int OrigShadowMode;
    }

    private readonly Dictionary<object, Saved> saved = new();
    private TerrainConfig current = TerrainConfig.Default;
    public int Count => saved.Count;

    public bool Update(TerrainConfig want, Func<IEnumerable<ITerrainTarget>> enumerate)
    {
        if (want == current && (!want.Active || saved.Count > 0)) return false;
        RestoreAll();
        current = want;
        if (!want.Active) return true;

        foreach (var t in enumerate())
        {
            if (t == null || !t.Alive || t.Key == null || saved.ContainsKey(t.Key)) continue;
            var s = new Saved
            {
                Target = t,
                OrigPixelError = t.HeightmapPixelError,
                OrigMaxLod = t.HeightmapMaximumLOD,
                OrigInstanced = t.DrawInstanced,
                OrigShadowMode = t.ShadowCastingMode
            };
            if (want.PixelError > 0f) t.HeightmapPixelError = want.PixelError;
            if (want.MaxLod >= 0) t.HeightmapMaximumLOD = want.MaxLod;
            if (want.DrawInstanced.HasValue) t.DrawInstanced = want.DrawInstanced.Value;
            if (want.DisableShadows) t.ShadowCastingMode = 0;
            saved.Add(t.Key, s);
        }
        return true;
    }

    public void RestoreAll()
    {
        foreach (var s in saved.Values)
        {
            if (!s.Target.Alive) continue;
            s.Target.HeightmapPixelError = s.OrigPixelError;
            s.Target.HeightmapMaximumLOD = s.OrigMaxLod;
            s.Target.DrawInstanced = s.OrigInstanced;
            s.Target.ShadowCastingMode = s.OrigShadowMode;
        }
        saved.Clear();
    }
}
