namespace DawnOfWar4Vr.XrStereo;

// The game thread encodes both events using the setting from one frame.
// Only the render thread touches pending. Never re-read settings there.
internal sealed class RenderEvents
{
    readonly int slots;
    int pending = -1;
    bool flushed;
    public bool LeftCopied { get; private set; }

    public RenderEvents(int slots) => this.slots = slots;
    public int BeginId(int slot) => slots + slot;
    public int SubmitId(int slot, bool split) => split ? 2 * slots + slot : slot;

    // The ordinary flush and the early copy are mutually exclusive.
    public int LeftId(int slot) => 4 * slots + slot;
    public bool TakeLeft(int id, out int slot)
    {
        slot = id - 4 * slots;
        if (id < 4 * slots) return false;
        if (slot != pending || flushed || LeftCopied)
            throw new InvalidOperationException($"Unexpected early copy {slot}, pending {pending}");
        LeftCopied = true;
        return true;
    }

    public int FlushId(int slot) => 3 * slots + slot;
    public bool TakeFlush(int id)
    {
        if (id < 3 * slots) return false;
        int slot = id - 3 * slots;
        if (slot != pending || flushed || LeftCopied)
            throw new InvalidOperationException($"Unexpected flush {slot}, pending {pending}");
        flushed = true;
        return true;
    }

    public (int Slot, bool Begin, bool Submit) Receive(int id)
    {
        if (id < 0 || id >= 3 * slots)
            throw new InvalidOperationException($"Unexpected render event {id}");
        int slot = id % slots;
        if (id >= 2 * slots)
        {
            if (pending != slot)
                throw new InvalidOperationException($"Submit {slot} without matching begin, pending {pending}");
            pending = -1;
            return (slot, false, true);
        }
        if (pending != -1)
            throw new InvalidOperationException($"Begin {slot} before submitting {pending}");
        LeftCopied = false;
        if (id < slots) return (slot, true, true);
        pending = slot;
        flushed = false;
        return (slot, true, false);
    }
}

// Diagnostics only. Publish the predicted display time before either plugin
// event. The game thread owns Waits and the render thread owns the rest.
// A periodic sample can see a frame in flight. Errors are cumulative.
internal sealed class FramePairing
{
    readonly long[] predicted;
    readonly int[] sequence;
    public volatile int Waits, Begins, Early, Ends, Mismatches, Statuses;
    int activeSlot = -1;
    long activeTime;

    public FramePairing(int slots)
    {
        predicted = new long[slots];
        sequence = new int[slots];
    }

    public void Waited(int slot, long displayTime)
    {
        predicted[slot] = displayTime;
        Volatile.Write(ref sequence[slot], ++Waits);
    }

    public void Began(int slot, bool early, int result)
    {
        ++Begins;
        if (early) ++Early;
        if (result != 0) ++Statuses;
        if (Volatile.Read(ref sequence[slot]) != Begins || activeSlot != -1) ++Mismatches;
        activeSlot = slot;
        activeTime = predicted[slot];
    }

    public void Ended(int slot, long displayTime, int result)
    {
        ++Ends;
        if (result != 0) ++Statuses;
        if (activeSlot != slot || activeTime != displayTime || Begins != Ends) ++Mismatches;
        activeSlot = -1;
    }

    public override string ToString() =>
        $"waits={Waits} begins={Begins} early={Early} ends={Ends} mismatches={Mismatches} statuses={Statuses}";
}
