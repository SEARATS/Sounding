// Sounding · Phase accounting cost tests
//
// Purpose
//   Catch extra per-frame updates, allocation, and boundary-order errors.
// Responsibilities
//   Separate steady sampling from snapshot work with a full phase table at several depths.

using System.Diagnostics;
using Sounding;
using static WriterFixture;

internal static class PhaseCostFixture
{
    /// <summary>Compares tied cutoffs and measures sampling and sealing separately at capacity.</summary>
    internal static void Run()
    {
        TiedCutoffs();
        foreach (int depth in new[] { 0, 1, 8 }) Measure(depth);
        Console.WriteLine("PASS tied boundaries, sealed phase statistics, and bounded updates at capacity");
    }

    /// <summary>Checks that later observations at the same tick cannot mutate a sealed snapshot.</summary>
    private static void TiedCutoffs()
    {
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 3000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(1, null));
        session.StartCapture(RecordingMode.Continuous);
        var history = session.History!;
        void Mark(PhaseAction action)
        {
            string? id = action == PhaseAction.End ? history.Phases.Active!.Start.Id : null;
            Check(session.MarkPhase(null, session.CaptureId!.Value, action, id, "test", null, null,
                out _, out _) == null, "Boundary failed.");
        }
        Mark(PhaseAction.Begin);
        Mark(PhaseAction.Begin);
        for (int i = 1; i < 100; i++) history.RecordFrame(now, now += i);
        var prior = new CheckpointSnapshot(session, 1, now, now, 30, 0, 0, 0, 0);
        long start = now;
        now += 250;
        Mark(PhaseAction.End);
        Mark(PhaseAction.End);
        Mark(PhaseAction.Begin);
        history.RecordFrame(start, now);
        history.RecordMemory(now, 0);
        var current = new CheckpointSnapshot(session, 2, now, now, 30, 0, 1, 0, 0);
        for (int i = 0; i < 4200; i++) history.RecordFrame(now, now += 50);
        session.Freeze();
        now += 6000;
        session.PollTail();
        var final = history.Statistics(now);
        Check(prior.Statistics.Phases.Count == 2 && prior.Statistics.Phases[1].State == PhaseState.Active &&
            prior.Statistics.Phases[0].Inclusive.Frames == 99 &&
            prior.Statistics.Phases[1].Inclusive.Memory(Metric.GcUsed).Valid == 0, "Sealed data changed.");
        foreach (var snapshot in new[] { current.Statistics, final })
        {
            foreach (var scope in new[] { snapshot.Phases[0].Inclusive, snapshot.Phases[1].Exclusive })
            {
                var ranks = scope.Percentiles;
                Check(ranks.Complete && ranks.Count == 100 && ranks.Median == 50 && ranks.P95 == 95 &&
                    ranks.P99 == 99 && scope.Maximum == 250 && scope.Memory(Metric.GcUsed).Last == 0 &&
                    scope.GapTicks == 0, "A same-tick sample escaped its completed phase.");
            }
            Check(snapshot.Phases[0].Exclusive.Frames == 0 &&
                snapshot.Phases[2].Inclusive.Memory(Metric.GcUsed).Valid == 0, "A boundary sample was counted twice.");
        }
        Check(final.Phases[2].State == PhaseState.Truncated && final.Phases[2].ThroughTicks == now &&
            final.Phases[2].Inclusive.Frames == 4200 && final.Phases[2].Inclusive.GapTicks == 6000,
            "Tail cutoff or observation gap changed.");
    }

    /// <summary>Counts leaf updates and warmed allocations, then verifies ancestor totals after reduction.</summary>
    private static void Measure(int depth)
    {
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 3000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(1, null));
        session.StartCapture(RecordingMode.Continuous);
        var history = session.History!;
        var phases = history.Phases;
        long before = AllocationCheck.Begin();
        for (int i = 0; i < PhaseHistory.Capacity; i++)
        {
            Check(session.MarkPhase(null, session.CaptureId!.Value, PhaseAction.Begin, null, "A",
                null, null, out var phase, out _) == null, "Begin failed.");
            if (i < PhaseHistory.Capacity - depth)
                Check(session.MarkPhase(null, session.CaptureId.Value, PhaseAction.End, phase.Id, null,
                    null, null, out _, out _) == null, "End failed.");
        }
        long setup = GC.GetAllocatedBytesForCurrentThread() - before;
        void Sample(int count)
        {
            for (int i = 0; i < count; i++)
            {
                history.RecordFrame(now, now += 50);
                if (history.MemorySampleDue(now)) history.RecordMemory(now, 42);
            }
        }
        Sample(10_000);
        var timings = new double[5];
        for (int i = 0; i < timings.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            before = GC.GetAllocatedBytesForCurrentThread();
            Sample(100_000);
            long allocation = GC.GetAllocatedBytesForCurrentThread() - before;
            timings[i] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / 100_000;
            Check(allocation == 0, $"Allocated {allocation} bytes at depth {depth}.");
        }
        long updates = 0;
        for (int i = 0; i < phases.Count; i++) updates += phases[i].Own.Frames.Valid;
        Check(history.Measurements.Valid == 510_000 && phases.Depth == depth && phases.Count == 256 &&
            updates == (depth == 0 ? 0 : 510_000) && (depth == 0 || phases.Active!.Own.Frames.Valid == updates),
            "A frame updated the wrong number of accumulators.");

        before = AllocationCheck.Begin();
        long seal = Stopwatch.GetTimestamp();
        var result = history.Statistics(now);
        var elapsed = Stopwatch.GetElapsedTime(seal);
        long snapshotBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        for (int i = 256 - depth; i < 256; i++)
            Check(result.Phases[i].Inclusive.Frames == 510_000 && result.Phases[i].Exclusive.Frames ==
                (i == 255 ? 510_000 : 0), "Incorrect reduction at full capacity.");
        Console.WriteLine($"  Depth {depth}, 256 records, setup {setup} B, 500000 updates, 0 B, " +
            $"median {timings.Order().ElementAt(2):F1} ns/update, seal {elapsed.TotalMilliseconds:F3} ms, " +
            $"{snapshotBytes} B, {updates} phase updates including warmup.");
    }
}
