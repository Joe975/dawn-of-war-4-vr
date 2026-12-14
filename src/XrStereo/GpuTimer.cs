using System.Runtime.InteropServices;
using UnityEngine;

namespace DawnOfWar4Vr.XrStereo;

// GPU timeline spans per labelled interval, from D3D11 timestamp queries issued on Unity's render
// thread (2026-12-10). This game is a non-development player, so HDRP's ProfilingScope is the
// empty release variant and its samplers never record; these queries are the vendor-neutral
// replacement. A span is the GPU time between the begin and end markers in the command stream:
// the GPU work in between, plus any GPU idle while the render thread was still submitting it.
//
// Main thread: FrameBoundary() once per game frame, Begin(id)/End(id) around a render. Each call
// queues a plugin event, so the markers land in order with the render work. The render thread
// reads a frame slot's queries when it reuses it (Frames frames later) and publishes the sums;
// Bench picks up the latest published frame.
internal static unsafe class GpuTimer
{
    private const int Frames = 6, MaxIds = 24, MaxRepeats = 6;
    private const int OpFrame = 1, OpBegin = 2, OpEnd = 3;
    private const uint QueryTimestamp = 2, QueryTimestampDisjoint = 3, DoNotFlush = 1; // D3D11_QUERY_TIMESTAMP, _TIMESTAMP_DISJOINT

    public static bool Ready => created;
    public static readonly string[] Labels = new string[MaxIds];
    public static int LabelCount;

    private static bool created, failed;
    private static IntPtr context;
    private static readonly IntPtr[] disjoint = new IntPtr[Frames];
    private static readonly IntPtr[] stamps = new IntPtr[Frames * MaxIds * MaxRepeats * 2];
    private static readonly int[] repeats = new int[Frames * MaxIds];   // markers used per id in a slot
    private static readonly bool[] open = new bool[Frames * MaxIds];
    private static readonly bool[] slotLive = new bool[Frames];
    private static int slot = -1;
    // Diagnostics: render-thread events seen, collect attempts, last GetData results, publishes.
    public static volatile int Events, Collects, Publishes, LastDisjointHr, LastStampHr, Disjoints;
    public static string Diag => $"events={Events} collects={Collects} publishes={Publishes} disjointHr={LastDisjointHr} stampHr={LastStampHr} disjoint={Disjoints}";

    // Published by the render thread, read by Bench on the main thread.
    private static readonly object PubLock = new();
    private static readonly float[] published = new float[MaxIds];
    private static readonly int[] publishedCount = new int[MaxIds];
    private static bool havePublished;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EventCallback(int eventId);
    private static readonly EventCallback Callback = OnEvent;
    private static IntPtr callbackPtr;

    private static IntPtr Fn(IntPtr obj, int slotIndex) => (*(IntPtr**)obj)[slotIndex];

    // Creates the queries on the game's device (ID3D11Device::CreateQuery, vtable slot 24).
    public static bool Create(IntPtr device, IntPtr immediateContext)
    {
        if (created || failed) return created;
        try
        {
            context = immediateContext;
            var create = (delegate* unmanaged<IntPtr, uint*, IntPtr*, int>)Fn(device, 24);
            var desc = stackalloc uint[2];
            for (var f = 0; f < Frames; f++)
            {
                desc[0] = QueryTimestampDisjoint; desc[1] = 0;
                IntPtr q;
                if (create(device, desc, &q) < 0) throw new InvalidOperationException("CreateQuery(disjoint) failed");
                disjoint[f] = q;
            }
            for (var i = 0; i < stamps.Length; i++)
            {
                desc[0] = QueryTimestamp; desc[1] = 0;
                IntPtr q;
                if (create(device, desc, &q) < 0) throw new InvalidOperationException("CreateQuery(timestamp) failed");
                stamps[i] = q;
            }
            callbackPtr = Marshal.GetFunctionPointerForDelegate(Callback);
            created = true;
            XrStereoPlugin.L.LogInfo($"GPU timer: {Frames} frame slots, {stamps.Length} timestamp queries.");
        }
        catch (Exception ex)
        {
            failed = true;
            XrStereoPlugin.L.LogWarning($"GPU timer unavailable: {ex.Message}");
        }
        return created;
    }

    // Label -> id, main thread only.
    public static int Id(string label)
    {
        for (var i = 0; i < LabelCount; i++) if (Labels[i] == label) return i;
        if (LabelCount >= MaxIds) return -1;
        Labels[LabelCount] = label;
        return LabelCount++;
    }

    public static void FrameBoundary() { if (created) GL.IssuePluginEvent(callbackPtr, OpFrame << 8); }
    public static void Begin(int id) { if (created && id >= 0) GL.IssuePluginEvent(callbackPtr, (OpBegin << 8) | id); }
    public static void End(int id) { if (created && id >= 0) GL.IssuePluginEvent(callbackPtr, (OpEnd << 8) | id); }

    // Render thread only (from inside another render-thread event).
    public static void BeginDirect(int id) { if (created && id >= 0) Mark(id, true); }
    public static void EndDirect(int id) { if (created && id >= 0) Mark(id, false); }

    // Latest published frame (ms per label id), or false if none since the last call.
    public static bool TakePublished(float[] ms, int[] count)
    {
        lock (PubLock)
        {
            if (!havePublished) return false;
            Array.Copy(published, ms, MaxIds);
            Array.Copy(publishedCount, count, MaxIds);
            havePublished = false;
            return true;
        }
    }

    private static void OnEvent(int ev)
    {
        try
        {
            Events++;
            var op = ev >> 8;
            var id = ev & 0xff;
            if (op == OpFrame) NextFrame();
            else Mark(id, op == OpBegin);
        }
        catch { /* never throw into Unity's render thread */ }
    }

    private static void QueryEnd(IntPtr q) => ((delegate* unmanaged<IntPtr, IntPtr, void>)Fn(context, 28))(context, q);  // ID3D11DeviceContext::End
    private static void QueryBegin(IntPtr q) => ((delegate* unmanaged<IntPtr, IntPtr, void>)Fn(context, 27))(context, q); // ::Begin
    private static int GetData(IntPtr q, void* data, uint size) =>
        ((delegate* unmanaged<IntPtr, IntPtr, void*, uint, uint, int>)Fn(context, 29))(context, q, data, size, DoNotFlush);

    private static void NextFrame()
    {
        if (slot >= 0) QueryEnd(disjoint[slot]);
        slot = (slot + 1) % Frames;
        if (slotLive[slot]) Collect(slot);
        Array.Clear(repeats, slot * MaxIds, MaxIds);
        Array.Clear(open, slot * MaxIds, MaxIds);
        QueryBegin(disjoint[slot]);
        slotLive[slot] = true;
    }

    private static void Mark(int id, bool begin)
    {
        if (slot < 0 || id >= MaxIds) return;
        var k = slot * MaxIds + id;
        if (begin)
        {
            if (open[k] || repeats[k] >= MaxRepeats) return;
            QueryEnd(stamps[(k * MaxRepeats + repeats[k]) * 2]);
            open[k] = true;
        }
        else
        {
            if (!open[k]) return;
            QueryEnd(stamps[(k * MaxRepeats + repeats[k]) * 2 + 1]);
            open[k] = false;
            repeats[k]++;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Disjoint { public ulong Frequency; public int IsDisjoint; public int Pad; }

    private static void Collect(int s)
    {
        Disjoint dj;
        Collects++;
        LastDisjointHr = GetData(disjoint[s], &dj, (uint)sizeof(Disjoint));
        if (LastDisjointHr != 0) return;
        if (dj.IsDisjoint != 0 || dj.Frequency == 0) { Disjoints++; return; }
        var ms = new float[MaxIds];
        var count = new int[MaxIds];
        for (var id = 0; id < MaxIds; id++)
        {
            var k = s * MaxIds + id;
            for (var r = 0; r < repeats[k]; r++)
            {
                ulong t0, t1;
                if ((LastStampHr = GetData(stamps[(k * MaxRepeats + r) * 2], &t0, 8)) != 0) return;
                if (GetData(stamps[(k * MaxRepeats + r) * 2 + 1], &t1, 8) != 0) return;
                ms[id] += (float)((t1 - t0) * 1000.0 / dj.Frequency);
                count[id]++;
            }
        }
        lock (PubLock)
        {
            Array.Copy(ms, published, MaxIds);
            Array.Copy(count, publishedCount, MaxIds);
            havePublished = true;
            Publishes++;
        }
    }
}
