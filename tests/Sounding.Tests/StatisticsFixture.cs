// Sounding · Pacing reduction tests
//
// Purpose
//   Catch incorrect ranks, thresholds, and view mutations in retained history.
// Responsibilities
//   Compare live and frozen results against known intervals, memory checkpoints, and wrapped input.

using Sounding;

internal static class StatisticsFixture
{
    private sealed class CountedFrames(IHistoryView<FrameRecord> rows) : IHistoryView<FrameRecord>
    {
        internal int Reads;
        public int Count => rows.Count;
        public long Overwritten => rows.Overwritten;
        public FrameRecord this[int index] { get { Reads++; return rows[index]; } }
    }

    /// <summary>Checks exact ranks, FPS, over-budget counts, and memory summaries across capture states.</summary>
    internal static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        const long hz = 3000;
        long now = -100;
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, hz, DateTimeOffset.UnixEpoch), s => source = s);
        session.StartCapture();
        var live = session.History!;
        var reducer = new CaptureReducer();
        var empty = reducer.Frames(live.Frames, hz);
        Check(empty.Count == 0 && empty.Median == null && empty.Maximum == null && empty.Fps == null, "Empty window.");
        live.RecordMemory(now, 0);
        for (int i = 100; i >= 1; i--)
        {
            long start = now;
            now += i;
            source.SampleFrame(start, now);
        }
        live.RecordMemory(now, null);
        long previous = now;
        now += 5 * hz;
        session.StartSegment();
        live.RecordMemory(now, 200);
        source.SampleFrame(now, now += 150);
        source.SampleFrame(now, now += 151);

        void Verify(IHistoryView<FrameRecord> frames, IHistoryView<MemorySample> memory)
        {
            var all = reducer.Frames(frames, hz);
            Check(all.Count == 102 && all.TotalTicks == 5351 && all.Hitches == 2 && all.AboveBudget == 52 &&
                all.Median == 51 && all.P95 == 97 && all.P99 == 150 && all.Maximum == 151, "Whole-capture ranks or gap.");
            var first = reducer.Frames(frames, hz, 1);
            Check(first.Count == 100 && first.Median == 50 && first.P95 == 95 && first.P99 == 99 &&
                first.Maximum == 100 && first.AboveBudget == 50 && first.Hitches == 0, "Exact ranks or budget tie.");
            var second = reducer.Frames(frames, hz, 2, now - hz, now);
            Check(second.Count == 2 && second.Hitches == 2 && second.Fps == 6000d / 301 &&
                second.Median == 150 && second.P95 == 151, "Segment or 50 ms edge.");
            Check(reducer.Frames(frames, hz, after: previous, through: now - 151).Count == 1 &&
                reducer.Frames(frames, hz, 3).Fps == null && frames[0].Number == 1 &&
                frames[0].EndTicks - frames[0].StartTicks == 100, "End timestamps or source order.");
            var samples = new CaptureReducer.Checkpoints(memory, null);
            var before = new CaptureReducer.Checkpoints(memory, 1);
            Check(samples.Count == 3 && samples.Available == 2 && samples.MinimumBytes == 0 && samples.MaximumBytes == 200 &&
                before.First?.ManagedUsedBytes == 0 && before.Last?.Ticks == previous && before.Last?.ManagedUsedBytes == null &&
                before.MaximumBytes == 0, "Missing checkpoint was replaced, or a valid zero was dropped.");
        }
        Verify(live.Frames, live.Memory);
        session.Stop();
        Verify(session.Frozen!.Frames, session.Frozen.Memory);

        // The minute totals include overwritten rows. They must never inflate raw-frame ranks.
        session.Discard(session.Frozen.LastSegment.CaptureId);
        session.StartCapture();
        var wrapped = session.History!;
        for (int i = 0; i < 4097; i++) source.SampleFrame(now, now += i == 0 ? 100 : 1);
        source.SampleFrame(now, now);
        var counted = new CountedFrames(wrapped.Frames);
        var retained = reducer.Frames(counted, hz);
        Check(counted.Reads == 4096, "Reduction must read each retained row exactly once.");
        Check(wrapped.Frames.Overwritten == 2 && retained.Count == 4095 && retained.Maximum == 1 &&
            retained.AboveBudget == 0 && wrapped.Trends[0].FrameCount == 4098, "Invalid or overwritten rows counted.");
        session.Cancel();
        Console.WriteLine("PASS statistics: live and frozen 102 intervals, ranks 51/97/150, max 151 ticks, 52 over budget, 2 hitches, 3 checkpoints, and wrapped history");
    }
}
