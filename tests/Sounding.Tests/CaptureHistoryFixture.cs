// Sounding · History retention tests
//
// Purpose
//   Detect loss of protected frames and misleading counts after wraparound.
// Responsibilities
//   Exercise prehistory, tail capacity, segment boundaries, long-run sampling, and allocation.

using Sounding;

internal static class CaptureHistoryFixture
{
    /// <summary>Runs bounded history checks on controlled tick sequences.</summary>
    internal static void Run()
    {
        CheckWindow();
        CheckFullTail();
        CheckSegmentsAndCadence();
        CheckLongRun();
    }

    /// <summary>Seeds a recording at a chosen tick rate and origin.</summary>
    private static CaptureHistory Arm(long frequency, long origin = 0)
    {
        var session = new CaptureSession(new SessionClock(() => origin, frequency, DateTimeOffset.UnixEpoch));
        session.StartCapture();
        return session.History!;
    }

    /// <summary>Checks the ten-second window and trigger coverage against retained intervals.</summary>
    private static void CheckWindow()
    {
        const long origin = 67_890;
        CaptureHistory history = Arm(1000, origin);
        for (int elapsed = 0; elapsed < 12_000; elapsed += 25)
            history.RecordFrame(origin + elapsed, origin + elapsed + 25);
        long tick = origin + 12_000;
        Check(!history.RecordFrame(tick, tick + 49), "A 49 ms interval triggered.");
        tick += 49;
        Check(history.RecordFrame(tick, tick + 50), "A 50 ms interval did not trigger.");
        long trigger = tick + 50;
        Check(history.TriggerTicks == trigger && !history.ShortPrehistory && history.Frames.Overwritten == 0 &&
            history.Frames[0].StartTicks == origin + 2075 && history.Frames[0].EndTicks > trigger - 10_000,
            "Ten-second trim must preserve the interval overlapping the window and exclude expired intervals.");
        Check(history.RecordFrame(trigger, trigger + 50), "An additional tail hitch lost its marker.");
        for (tick = trigger + 50; tick < trigger + 2000; tick += 25)
            history.RecordFrame(tick, tick + 25);
        history.RecordMemory(tick, 100);
        int count = history.Frames.Count;
        Check(!history.RecordFrame(tick, tick + 100) && !history.MemorySampleDue(tick + 1000),
            "A post-tail observation remained eligible.");
        history.RecordMemory(tick + 1000, 1000);
        Check(history.TriggerTicks == trigger && history.Frames.Count == count && history.Memory.Count == 1 &&
            history.Frames[count - 1].EndTicks == trigger + 2000 && history.TailFrameDrops == 0 &&
            history.Trends[0].Hitches == 2 && history.Trends[0].MaxManagedUsedBytes == 100,
            "Tail extended after another hitch or lost the exact deadline sample.");
    }

    /// <summary>Fills the protected tail and distinguishes dropped frames from overwritten history.</summary>
    private static void CheckFullTail()
    {
        CaptureHistory history = Arm(1000);
        for (int i = 0; i < 4100; i++)
            history.RecordFrame(i, i + 1);
        history.RecordFrame(4100, 4150);
        for (int i = 4150; i < 6150; i += 50)
            Check(history.RecordFrame(i, i + 50), "A dropped tail frame hid its hitch.");
        Check(history.Frames.Count == 4096 && history.Frames[0].Number == 6 && history.Frames[4095].IsHitch &&
            history.Frames[4095].Number == 4101 && history.ShortPrehistory && history.Frames.Overwritten == 5 &&
            history.TailFrameDrops == 40 && history.Trends[0].Hitches == 41 && history.Trends[0].FrameCount == 4141,
            "Protected tail capacity, rolling overwrites, short prehistory, or trend coverage was miscounted.");

        history = Arm(1000);
        for (int i = 0; i < 6000; i++)
            history.RecordFrame(i * 3, i * 3 + 3);
        history.RecordFrame(18_000, 18_050);
        Check(!history.ShortPrehistory && history.Frames.Overwritten == 1904 && history.Frames[0].StartTicks == 8049 &&
            history.TailFrameDrops == 0, "Earlier rolling overwrites incorrectly marked a complete trigger window short.");
    }

    /// <summary>Checks segment-local timing and minute buckets against the shared memory cadence.</summary>
    private static void CheckSegmentsAndCadence()
    {
        const long frequency = 1001;
        long tick = -8000;
        using var startup = new StartupSession(() => { }, new SessionClock(() => tick, frequency, DateTimeOffset.UnixEpoch));
        Check(startup.Captures.History == null, "Idle allocated capture history.");
        startup.Advance(StartupGate.Ready, true);
        CaptureHistory history = startup.Captures.History!;
        history.RecordMemory(tick, null);
        Check(!history.RecordFrame(tick, tick + 50), "Rounded down the hitch threshold at an odd frequency.");
        Check(!history.MemorySampleDue(tick + 1000) && history.MemorySampleDue(tick + 1001), "Incorrect 1 Hz cadence.");
        history.RecordMemory(tick + 1000, 123);
        tick += 1001;
        startup.Captures.StartSegment();
        history.RecordMemory(tick, 0);
        history.RecordMemory(tick + 3003, 700);
        Check(history.Trends.Count == 2 && history.Trends[0].Segment.Number == 1 &&
            history.Trends[0].MinManagedUsedBytes == null && history.Trends[1].Segment.Number == 2 &&
            history.Trends[1].MinManagedUsedBytes == 0 && history.Trends[1].MaxManagedUsedBytes == 700 &&
            history.Memory.Count == 3 && history.Memory[1].ManagedUsedBytes == 0,
            "Segment change, missing memory, measured zero, or skipped seconds were mishandled.");
        try
        {
            history.RecordFrame(tick - 1, tick + 3003);
            throw new InvalidDataException("Accepted a frame crossing a segment boundary.");
        }
        catch (ArgumentOutOfRangeException) { }
        tick += 3003;
        Check(history.RecordFrame(tick, tick + 51) && history.ShortPrehistory && history.Frames.Overwritten == 0 &&
            history.TailFrameDrops == 0 && history.Trends[1].FrameCount == 1 && history.Trends[1].TotalFrameTicks == 51,
            "A young segment must report short prehistory independently of capacity losses.");
        long trigger = tick + 51;
        history.RecordFrame(trigger, trigger + 2000);
        Check(!history.RecordFrame(trigger + 2000, trigger + 2003) && history.Frames[history.Frames.Count - 1].EndTicks == trigger + 2000,
            "A frame straddling the cutoff was retained as a complete interval.");
        Check(startup.Advance(StartupGate.Ready, true) == ArmResult.CaptureRetained &&
            startup.Captures.History == history && startup.Captures.State == CaptureState.Tail,
            "Repeated Arm disturbed the active tail.");
        Check(startup.Captures.Cancel() && startup.Captures.History == null, "Cancel retained ownership of the old history.");
        tick = trigger + 3000;
        startup.Advance(StartupGate.Ready, true);
        Check(startup.Captures.History!.Frames.Count == 0 && startup.Captures.History.Memory.Count == 0 &&
            startup.Captures.History.Trends.Count == 0 && startup.Captures.History.TriggerTicks == null &&
            history.Memory.Count == 3, "Re-arm reused or cleared the previous capture's data.");
    }

    /// <summary>Wraps the histories and checks loss accounting and allocation during ingestion.</summary>
    private static void CheckLongRun()
    {
        const int seconds = 7263;
        const int frameCount = seconds * 40;
        CaptureHistory history = Arm(1000);
        history.RecordMemory(0, 0);
        long before = AllocationCheck.Begin();
        for (int i = 1; i <= frameCount; i++)
        {
            long end = i * 25L;
            history.RecordFrame(end - 25, end);
            if (history.MemorySampleDue(end))
                history.RecordMemory(end, end / 1000);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(allocated == 0, $"History writes allocated {allocated} managed bytes.");
        Check(history.TriggerTicks == null && history.Frames.Count == 4096 && history.Frames.Overwritten == frameCount - 4096 &&
            history.Frames[0].Number == frameCount - 4095 && history.Frames[4095].Number == frameCount,
            "Frame ring lost chronological order or wrap counts.");
        Check(history.Memory.Count == 7200 && history.Memory.Overwritten == 64 && history.Memory[0].Ticks == 64_000 &&
            history.Memory[7199].ManagedUsedBytes == seconds, "Memory ring lost chronological order or cadence.");
        TrendBucket oldest = history.Trends[0];
        TrendBucket newest = history.Trends[119];
        Check(history.Trends.Count == 120 && history.Trends.Overwritten == 2 && oldest.Minute == 2 && newest.Minute == 121 &&
            oldest.FrameCount == 2400 && oldest.TotalFrameTicks == 60_000 && oldest.WorstFrameTicks == 25 &&
            oldest.Hitches == 0 && oldest.MinManagedUsedBytes == 120 && oldest.MaxManagedUsedBytes == 179 &&
            newest.FrameCount == 121 && newest.MinManagedUsedBytes == 7260 && newest.MaxManagedUsedBytes == 7263,
            "One-minute summaries lost their boundaries, aggregates, or overwrite count.");
        Console.WriteLine($"PASS retention: {frameCount} frames, {seconds + 1} memory samples, 122 trend buckets, " +
            $"10 s prehistory, 2 s tail, distinct loss counts, and {allocated} managed bytes during ingestion");
    }

    /// <summary>Reports the violated retention condition.</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException(message);
    }
}
