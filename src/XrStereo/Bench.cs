using System.Diagnostics;
using System.Globalization;
using System.Text;
using BepInEx;
using UnityEngine;

namespace DawnOfWar4Vr.XrStereo;

// Per-frame stage timing for the performance loop (2026-12-09).
// Start a recording by creating BepInEx/xr-bench.txt containing "<label> [seconds] [warmup]".
// After the warm-up it records one row per game frame for the given seconds and writes
// BepInEx/xr-bench/<label>.csv; tools/bench_summary.py turns that into percentiles.
// Columns are milliseconds; stages not run in a frame are 0.
// Extra named columns (2026-12-10): "gpu:<label>" GPU timeline spans from GpuTimer (lagged a few
// frames, 0 where no result arrived), "cpu:<label>" main-thread time inside hooked methods (Hooks).
// A bench start also writes <label>.inventory.txt (cameras, XR and shader state; see Inventory).
internal static class Bench
{
    public const int Frame = 0, Wait = 1, Begin = 2, Locate = 3, Render0 = 4, Copy0 = 5,
        Render1 = 6, Copy1 = 7, End = 8, Tick = 9, Period = 10, RtEvent = 11, RtWait = 12, Count = 13;
    public static readonly string[] Names =
        { "frame", "wait", "begin", "locate", "render0", "copy0", "render1", "copy1", "end", "tick", "period", "rt_event", "rt_wait" };

    // SubmitMode=RenderEvent: duration of the last render-thread submit event (written on that thread).
    public static volatile float RenderThreadMs;
    public static volatile int LastLeftCopy;

    private const int MaxRows = 36000;
    public const int MaxExtra = 96;
    private static readonly List<string> ExtraNames = new();
    private static readonly float[] GpuMs = new float[24];
    private static readonly int[] GpuCount = new int[24];
    private static int capacity;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
    private static readonly float[] Current = new float[Count + MaxExtra];
    private static float[] rows;
    internal static bool Recording => rows != null;
    private static int rowCount;
    private static long lastTickStart, tickStart, stageStart;
    private static string label;
    private static double recordFrom, recordUntil;
    private static float nextPoll;
    private static string extra = "";

    public static double NowMs => Clock.ElapsedTicks * TicksToMs;
    public static long NowTicks => Clock.ElapsedTicks;
    public static float TicksToMsF(long ticks) => (float)(ticks * TicksToMs);

    // Called first in every Tick. Closes the previous frame's row.
    public static void BeginTick()
    {
        var now = Clock.ElapsedTicks;
        if (lastTickStart != 0)
        {
            Current[Frame] = (float)((now - lastTickStart) * TicksToMs);
            Current[RtEvent] = RenderThreadMs;
            if (Recording) AddExtra("diag:last_left_copy", LastLeftCopy);
            CrowdProfile.Frame();
            if (GpuTimer.Ready && GpuTimer.TakePublished(GpuMs, GpuCount))
                for (var i = 0; i < GpuTimer.LabelCount; i++)
                    if (GpuCount[i] > 0) AddExtra("gpu:" + GpuTimer.Labels[i], GpuMs[i]);
            Commit();
        }
        lastTickStart = tickStart = stageStart = now;
        Array.Clear(Current, 0, Current.Length);
        if (XrStereoPlugin.GpuTiming.Value) GpuTimer.FrameBoundary();
        Poll();
    }

    // Record actual draw order, including explicit left-first rows. Use
    // 1 and 2 so a missing draw (zero) cannot masquerade as eye zero.
    public static void RecordFirstEye(int eye)
    {
        if (rows != null) AddExtra("diag:first_eye_1based", eye + 1);
    }

    // A missing HUD capture is zero. An empty battlefield records one.
    public static void RecordUnitLabels(int count)
    {
        if (rows != null) AddExtra("diag:unit_labels_plus_one", count + 1);
    }

    // Adds a measurement to a named column of the current frame (main thread).
    public static void AddExtra(string name, float ms)
    {
        var i = ExtraNames.IndexOf(name);
        if (i < 0)
        {
            if (ExtraNames.Count >= MaxExtra) return;
            ExtraNames.Add(name);
            i = ExtraNames.Count - 1;
        }
        Current[Count + i] += ms;
    }

    // Nested wall times for the motion path. Do not reset the enclosing stage
    // clock. No clock read or extra-column lookup outside a recording.
    public readonly struct Sample : IDisposable
    {
        readonly string name;
        readonly long start;
        public Sample(string name)
        {
            this.name = rows == null ? null : name;
            start = this.name == null ? 0 : NowTicks;
        }
        public void Dispose()
        {
            if (name != null) AddExtra(name, TicksToMsF(NowTicks - start));
        }
    }

    public static void Mark() => stageStart = Clock.ElapsedTicks;

    // Adds the time since the last Mark/Stage to the given stage and restarts the stage clock.
    public static void Stage(int stage)
    {
        var now = Clock.ElapsedTicks;
        Current[stage] += (float)((now - stageStart) * TicksToMs);
        stageStart = now;
    }

    // xrWaitFrame's predicted display period for this frame (SteamVR raises it to 2x, 4x... when throttling).
    public static void SetPeriod(float ms) => Current[Period] = ms;

    public static void EndTick() => Current[Tick] = (float)((Clock.ElapsedTicks - tickStart) * TicksToMs);

    // Free-form context written into the CSV header (settings, display period).
    public static void SetContext(string text) => extra = text;

    private static void Commit()
    {
        if (rows is null) return;
        var t = NowMs;
        if (t < recordFrom) return;
        if (t > recordUntil || rowCount >= capacity) { Write(); return; }
        Array.Copy(Current, 0, rows, rowCount * Current.Length, Current.Length);
        rowCount++;
    }

    private static void Poll()
    {
        if (Time.unscaledTime < nextPoll) return;
        nextPoll = Time.unscaledTime + 0.5f;
        var path = Path.Combine(Paths.BepInExRootPath, "xr-bench.txt");
        if (rows != null || !File.Exists(path)) return;
        var parts = File.ReadAllText(path).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        File.Delete(path);
        label = parts.Length > 0 ? parts[0] : "bench";
        var seconds = parts.Length > 1 ? double.Parse(parts[1], CultureInfo.InvariantCulture) : 30;
        var warmup = parts.Length > 2 ? double.Parse(parts[2], CultureInfo.InvariantCulture) : 5;
        recordFrom = NowMs + warmup * 1000;
        recordUntil = recordFrom + seconds * 1000;
        capacity = (int)Math.Min(MaxRows, seconds * 400 + 200);
        rows = new float[capacity * Current.Length];
        rowCount = 0;
        XrStereoPlugin.L.LogInfo($"Bench '{label}' started: {warmup}s warm-up, {seconds}s recording.");
        try { Inventory.Write(Path.Combine(Paths.BepInExRootPath, "xr-bench", label + ".inventory.txt")); }
        catch (Exception ex) { XrStereoPlugin.L.LogWarning($"Inventory failed: {ex.Message}"); }
    }

    private static void Write()
    {
        var dir = Path.Combine(Paths.BepInExRootPath, "xr-bench");
        Directory.CreateDirectory(dir);
        var sb = new StringBuilder();
        sb.Append("# ").Append(label).Append(' ').Append(DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")).Append(' ').Append(extra).Append('\n');
        var cols = Count + ExtraNames.Count;
        sb.Append(string.Join(",", Names));
        foreach (var n in ExtraNames) sb.Append(',').Append(n.Replace(',', ';'));
        sb.Append('\n');
        var stride = Current.Length;
        for (var r = 0; r < rowCount; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                if (c > 0) sb.Append(',');
                sb.Append(rows[r * stride + c].ToString("0.###", CultureInfo.InvariantCulture));
            }
            sb.Append('\n');
        }
        File.WriteAllText(Path.Combine(dir, label + ".csv"), sb.ToString());
        XrStereoPlugin.L.LogInfo($"Bench '{label}' wrote {rowCount} frames, {ExtraNames.Count} extra columns.");
        rows = null;
    }
}
