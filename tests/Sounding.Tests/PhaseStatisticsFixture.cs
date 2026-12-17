// Sounding · Phase measurement tests
//
// Purpose
//   Detect incorrect scope totals, attribution, or rank coverage across nested intervals.
// Responsibilities
//   Replay known timelines, gaps, memory changes, and rollover, then check the saved statistics.

using Sounding;
using static WriterFixture;

internal static class PhaseStatisticsFixture
{
    private const int Second = 3_000;

    private sealed class Timeline : IDisposable
    {
        internal long Now;
        internal readonly CaptureSession Session;
        internal CaptureHistory History => Session.History!;

        /// <summary>Starts a session on a manually advanced clock.</summary>
        internal Timeline()
        {
            Session = new CaptureSession(new SessionClock(() => Now, Second, DateTimeOffset.UnixEpoch),
                reserve: () => new SessionAllocation(1, null));
            Session.StartCapture(RecordingMode.Continuous);
        }

        /// <summary>Opens a named child at the current tick.</summary>
        internal void Begin(string label) => Mark(PhaseAction.Begin, null, label);
        /// <summary>Targets the current leaf by its original ID.</summary>
        internal void End() => Mark(PhaseAction.End, History.Phases.Active!.Start.Id, null);

        /// <summary>Requires the recorder to accept the requested boundary on this capture.</summary>
        private void Mark(PhaseAction action, string? id, string? label)
        {
            var error = Session.MarkPhase(null, Session.CaptureId!.Value, action, id, label, null, null, out _, out _);
            Check(error == null, $"{action} at tick {Now} failed with {error}.");
        }

        /// <summary>Advances by one synthetic interval and submits it to history.</summary>
        internal void Frame(int ticks) => History.RecordFrame(Now, Now += ticks);
        /// <summary>Repeats a fixed tick duration to construct a known distribution.</summary>
        internal void Frames(int count, int ticks)
        {
            for (int i = 0; i < count; i++) Frame(ticks);
        }

        /// <summary>Reduces the timeline at its current tick without advancing it.</summary>
        internal PhaseSnapshot Snapshot() => History.Statistics(Now);
        // Reopen the same timelines used for the in-memory assertions. Compare
        // the public values, including statistics whose raw inputs have rolled out.
        /// <summary>Compares exported and reopened scope evidence with the synthetic timeline.</summary>
        internal void VerifyExport()
        {
            var expected = Snapshot().Phases;
            string root = Scratch();
            try
            {
                Check(Session.Stop(), "Failed to stop accounting fixture.");
                var recovered = RecordingRecovery.Open(Save(Session, root, selection: null));
                var actual = recovered.Final!.Phases;
                var disk = OfflineReview.Open(recovered);
                var panel = new CapturePanel();
                var live = panel.Review;
                live.Refresh(Session, panel.Views, true);
                Check(actual.Count == expected.Count, "Changed phase count.");
                for (int i = 0; i < actual.Count; i++)
                {
                    var a = actual[i];
                    var b = expected[i];
                    Check(a.Start.Equals(b.Start) && a.End.Equals(b.End) && a.State == b.State &&
                        a.ThroughTicks == b.ThroughTicks && a.ThroughSegment == b.ThroughSegment, "Changed boundary.");
                    Compare(a.Inclusive, b.Inclusive);
                    Compare(a.Exclusive, b.Exclusive);
                    foreach (var model in new[] { live, disk })
                    {
                        Select(ViewCommand.SelectPhase, a.Start.Id);
                        if (model.Exclusive) Select(ViewCommand.Scope);
                        Compare(model.Statistics!.Value, b.Inclusive);
                        Select(ViewCommand.Scope);
                        Compare(model.Statistics!.Value, b.Exclusive);

                        void Select(ViewCommand command, string? id = null)
                        {
                            if (model == disk) Check(model.Inspect(command, id), "Offline review command failed.");
                            else
                            {
                                Check(model.Choose(command, id), "Frozen review command failed.");
                                model.Refresh(Session, panel.Views, true);
                            }
                        }
                    }
                    foreach (int budget in new[] { 30, 60, 120 })
                        Check(ReviewText.Measurements(live, budget) == ReviewText.Measurements(disk, budget) &&
                            ReviewText.Memory(live) == ReviewText.Memory(disk) && live.Slowest == disk.Slowest &&
                            live.SelectedFrame == disk.SelectedFrame, "Frozen and reopened presentation differ.");
                }
            }
            finally { Directory.Delete(root, true); }

            static void Compare(ScopeStatistics a, ScopeStatistics b)
            {
                Check(a.ElapsedTicks == b.ElapsedTicks && a.GapTicks == b.GapTicks && a.Segments == b.Segments &&
                    a.RetainedFrames == b.RetainedFrames && a.Percentiles.Equals(b.Percentiles) &&
                    a.CopyTotals().Frames.Equals(b.CopyTotals().Frames),
                    $"Frame accounting changed. Actual vs expected ticks {a.ElapsedTicks}/{b.ElapsedTicks}, " +
                    $"gaps {a.GapTicks}/{b.GapTicks}, segments {a.Segments}/{b.Segments}, " +
                    $"frames {a.Frames}/{b.Frames}, retained {a.RetainedFrames}/{b.RetainedFrames}, " +
                    $"and ranks {a.Percentiles.Count}/{b.Percentiles.Count}.");
                for (var metric = Metric.GcUsed; metric <= Metric.WorkingSet; metric++)
                {
                    var x = a.Memory(metric);
                    var y = b.Memory(metric);
                    Check(x.Valid == y.Valid && x.Unavailable == y.Unavailable && x.NetChange == y.NetChange &&
                        x.First == y.First && x.FirstAt == y.FirstAt && x.Last == y.Last && x.LastAt == y.LastAt &&
                        x.Minimum == y.Minimum && x.MinimumAt == y.MinimumAt && x.Maximum == y.Maximum &&
                        x.MaximumAt == y.MaximumAt, $"Changed {metric} accounting on reopen.");
                }
            }
        }

        /// <summary>Releases the timeline's capture and session.</summary>
        public void Dispose() => Session.Dispose();
    }

    /// <summary>Runs timing, boundary, coverage, memory, and rollover scenarios.</summary>
    internal static void Run()
    {
        Nested();
        Boundaries();
        Gaps();
        Memory();
        Rollover();
        Console.WriteLine("PASS nested phase statistics, cutoffs, frame budgets, gaps, memory, and retained ranks");
    }

    /// <summary>Checks frame count, elapsed ticks, uncovered time, and segment count.</summary>
    private static void Timing(ScopeStatistics scope, long frames, ulong elapsed, ulong gap = 0, long segments = 1)
    {
        Check(scope.Frames == frames && scope.ElapsedTicks == elapsed && scope.ObservedTicks == elapsed - gap &&
            scope.GapTicks == gap && scope.Segments == segments, $"Expected {frames} frames over {elapsed} ticks " +
            $"with {gap} missing in {segments} segments. Got {scope.Frames}, {scope.ElapsedTicks} elapsed, " +
            $"{scope.ObservedTicks} observed, {scope.GapTicks} missing, and {scope.Segments} segments.");
    }

    /// <summary>Checks the rank values together with the population size and completeness label.</summary>
    private static void Ranks(ScopeStatistics scope, int count, bool complete,
        ulong? median = null, ulong? p95 = null, ulong? p99 = null)
    {
        var ranks = scope.Percentiles;
        Check(ranks.Count == count && ranks.Complete == complete && ranks.Median == median && ranks.P95 == p95 &&
            ranks.P99 == p99, $"Expected ranks ({median}, {p95}, {p99}) over {count} frames. Got " +
            $"({ranks.Median}, {ranks.P95}, {ranks.P99}) over {ranks.Count}, complete = {ranks.Complete}.");
    }

    /// <summary>Distinguishes parent, descendant, and unphased contributions to measured time.</summary>
    private static void Nested()
    {
        using var t = new Timeline();
        t.Frame(600);
        t.Begin("Parent");
        t.Frames(100, 300); // 10 s
        t.Begin("First");
        t.Frames(600, 50);  // 10 s at 60 FPS
        t.Frames(600, 100); // 20 s at 30 FPS
        t.End();
        t.Frames(200, 300); // 20 s
        t.Begin("Second");
        t.Frames(450, 100); // 15 s
        t.Begin("Grandchild");
        t.Frames(50, 300);
        var at80 = t.Snapshot();
        t.Frames(50, 300);
        var at85 = t.Snapshot();
        t.End();
        t.Frames(450, 100); // 15 s
        t.End();
        t.Frames(200, 300); // 20 s
        t.End();
        t.Frame(900);
        var final = t.Snapshot();

        // Read earlier cutoffs only after every active scope has changed or closed.
        Timing(at80.Capture, 2_001, 240_600);
        Timing(at80.Phases[0].Inclusive, 2_000, 80 * Second);
        Timing(at80.Phases[0].Exclusive, 300, 30 * Second);
        Timing(at80.Phases[1].Inclusive, 1_200, 30 * Second);
        Timing(at80.Phases[2].Inclusive, 500, 20 * Second);
        Timing(at80.Phases[2].Exclusive, 450, 15 * Second);
        Timing(at80.Phases[3].Inclusive, 50, 5 * Second);
        Ranks(at80.Phases[0].Inclusive, 2_000, true, 100, 300, 300);
        Timing(at85.Phases[0].Inclusive, 2_050, 85 * Second);
        Timing(at85.Phases[2].Inclusive, 550, 25 * Second);
        Timing(at85.Phases[3].Inclusive, 100, 10 * Second);

        Timing(final.Capture, 2_702, 361_500);
        Check(final.Capture.Maximum == 900 && final.Capture.Hitches == 602, "Lost unphased frames.");
        var parent = final.Phases[0];
        Timing(parent.Inclusive, 2_700, 120 * Second);
        Timing(parent.Exclusive, 500, 50 * Second);
        Timing(final.Phases[2].Inclusive, 1_000, 40 * Second);
        Timing(final.Phases[2].Exclusive, 900, 30 * Second);
        Check(parent.Inclusive.Fps == 22.5 && parent.Inclusive.Hitches == 600 &&
            parent.Inclusive.HitchesPerMinute == 300 && parent.Exclusive.HitchesPerMinute == 600,
            "Nested rates or hitches counted descendants twice.");
        var first = final.Phases[1].Inclusive;
        Check(first.Fps == 40 && first.MeanTicks == 75 && first.Minimum == 50 && first.Maximum == 100,
            "Weighted pacing or extrema changed.");
        Ranks(first, 1_200, true, 50, 100, 100);
        Ranks(parent.Inclusive, 2_700, true, 100, 300, 300);
        Ranks(parent.Exclusive, 500, true, 300, 300, 300);
        t.VerifyExport();
    }

    /// <summary>Exercises equal-tick changes and whole-frame assignment by end tick.</summary>
    private static void Boundaries()
    {
        using var t = new Timeline();
        t.Begin("Parent");
        t.Now = 17;
        t.Begin("Budget ties");
        t.History.RecordFrame(0, 17); // Submitted after Begin, still belongs to Parent alone.
        foreach (int ticks in new[] { 25, 50, 100, 150 }) t.Frame(ticks);
        t.End(); // The 150-tick frame ends exactly here.
        t.Frame(149);
        t.End();
        var snapshot = t.Snapshot();
        var child = snapshot.Phases[1].Inclusive;
        Timing(child, 4, 325);
        Check(child.Above30 == 1 && child.Above60 == 2 && child.Above120 == 3 &&
            child.Percent30 == 25 && child.Percent60 == 50 && child.Percent120 == 75 &&
            child.Hitches == 1, "Budget ties, hitch threshold, or phase endpoints changed.");
        var outer = snapshot.Phases[0].Exclusive;
        Timing(outer, 2, 166);
        Check(outer.Hitches == 0 && outer.Percent30 == 50 && outer.Percent60 == 50 && outer.Percent120 == 50,
            "Exclusive denominators included the child.");
        foreach (var all in new[] { snapshot.Capture, snapshot.Phases[0].Inclusive })
            Check(all.Frames == 6 && all.Above30 == 2 && all.Above60 == 3 && all.Above120 == 4 &&
                all.Hitches == 1 && all.Percent60 == 50, "Lost or duplicated a boundary frame.");

        t.Now += 20;
        t.Begin("Crossing");
        t.History.RecordFrame(t.Now - 20, t.Now += 10);
        t.End();
        t.Begin("Empty");
        t.End();
        t.Begin("No valid frame");
        t.Now += 10;
        t.Frame(0);
        t.End();
        var phases = t.Snapshot().Phases;
        var crossing = phases[2].Inclusive;
        Check(crossing.ElapsedTicks == 10 && crossing.ObservedTicks == 30 && crossing.GapTicks == 0 &&
            crossing.Coverage == 1 && crossing.Fps == 100, "A crossing frame was split or enlarged the phase.");
        Check(phases[3].Inclusive.Coverage == null && phases[4].Inclusive.Coverage == 0,
            "Zero elapsed time and wholly unobserved time were confused.");
        foreach (var empty in new[] { phases[3].Inclusive, phases[4].Inclusive })
        {
            Check(empty.Frames == 0 && empty.ObservedTicks == 0 && empty.GapTicks == empty.ElapsedTicks &&
                empty.Minimum == null && empty.Maximum == null && empty.MeanTicks == null && empty.Fps == null &&
                empty.HitchesPerMinute == null && empty.Percent30 == null && empty.Percent60 == null &&
                empty.Percent120 == null && empty.Memory(Metric.GcUsed).Coverage == null,
                "An empty scope or zero-duration interval produced measurements.");
            Ranks(empty, 0, false);
        }
        t.VerifyExport();
    }

    /// <summary>Checks elapsed and observed time separately across gaps and segment changes.</summary>
    private static void Gaps()
    {
        using var t = new Timeline();
        t.Begin("Parent");
        t.Now += 2 * Second;
        t.Frames(1_000, 50);
        t.Now += 3 * Second;
        t.Begin("Across segments");
        t.Frames(1_995, 50);
        t.Frames(4, 25);
        t.Frame(150); // These five frames still total 250 ticks, with one hitch.
        t.History.RecordMemory(t.Now, 40);
        t.Now += 5 * Second;
        t.Session.StartSegment(); // Segment 2 has no frames and belongs entirely to the child.
        t.Now += 5 * Second;
        t.Session.StartSegment();
        t.Frames(1_000, 50);
        t.History.RecordMemory(t.Now, 60);
        t.End();
        t.Frames(2_000, 50);
        t.Now += 5 * Second;
        t.End();
        var snapshot = t.Snapshot();
        foreach (var scope in new[] { snapshot.Capture, snapshot.Phases[0].Inclusive })
        {
            Timing(scope, 6_000, 120 * Second, 20 * Second, 3);
            Check(scope.Fps == 60 && scope.MeanTicks == 50 && scope.HitchesPerMinute == 0.6 &&
                scope.Coverage == 5d / 6, "Unobserved time diluted pacing or changed coverage.");
        }
        Timing(snapshot.Phases[0].Exclusive, 3_000, 60 * Second, 10 * Second, 2);
        var child = snapshot.Phases[1].Inclusive;
        Timing(child, 3_000, 60 * Second, 10 * Second, 3);
        var samples = child.Memory(Metric.GcUsed);
        Check(child.HitchesPerMinute == 1.2 && samples.Valid == 2 && samples.NetChange == null,
            "Child hitch rate or memory comparison crossed a gap.");
        t.VerifyExport();
    }

    /// <summary>Exercises missing samples, tied extrema, and deltas across excluded spans.</summary>
    private static void Memory()
    {
        using var t = new Timeline();
        void Sample(long? value) => t.History.RecordMemory(t.Now += Second, value);
        t.Begin("Parent");
        Sample(null);
        Sample(40);
        Sample(0);
        t.Begin("Child");
        Sample(100);
        t.History.RecordCounters(t.Now += Second, new MemoryCounters(new(150), new(2), new(3), new(4),
            new(5), new(6), new(7), new(8), new(9)));
        var earlier = t.Snapshot();
        Sample(90);
        t.End();
        Sample(1);
        Sample(null);
        t.End();
        for (int i = 0; i < 7_200; i++) Sample(500);
        var snapshot = t.Snapshot();
        var parent = snapshot.Phases[0];
        var all = parent.Inclusive.Memory(Metric.GcUsed);
        Check(all.Valid == 6 && all.Unavailable == 2 && all.Coverage == 0.75 && all.First == 40 &&
            all.FirstAt == 2 * Second && all.Last == 1 && all.LastAt == 7 * Second && all.Minimum == 0 &&
            all.MinimumAt == 3 * Second && all.Maximum == 150 && all.MaximumAt == 5 * Second &&
            all.NetChange == -39, "Inclusive readings or timestamps changed after memory rollover.");
        var own = parent.Exclusive.Memory(Metric.GcUsed);
        Check(own.Valid == 3 && own.Unavailable == 2 && own.Coverage == 0.6 && own.Minimum == 0 &&
            own.Maximum == 40 && own.NetChange == null, "Attributed a change across the excluded child.");
        var child = snapshot.Phases[1].Inclusive;
        Check(child.Memory(Metric.GcUsed).NetChange == -10 &&
            earlier.Phases[0].Inclusive.Memory(Metric.GcUsed).Last == 150 &&
            earlier.Phases[1].Inclusive.Memory(Metric.GcUsed).NetChange == 50 &&
            snapshot.Capture.Memory(Metric.GcUsed).Valid == 7_206, "Memory leaked across cutoffs.");
        var metrics = new[] { Metric.GcReserved, Metric.TotalUsed, Metric.TotalReserved, Metric.Graphics,
            Metric.Audio, Metric.Collections, Metric.PrivateBytes, Metric.WorkingSet };
        for (int i = 0; i < metrics.Length; i++)
        {
            var single = child.Memory(metrics[i]);
            var absent = parent.Exclusive.Memory(metrics[i]);
            Check(single.Valid == 1 && single.Unavailable == 2 && single.First == i + 2 &&
                single.NetChange == null && absent.Valid == 0 && absent.Unavailable == 5 &&
                absent.Coverage == 0 && absent.Minimum == null && absent.FirstAt == null,
                $"Missing or single {metrics[i]} readings were confused with zero.");
        }
        t.VerifyExport();
    }

    /// <summary>Checks which exact and retained ranks survive loss of raw frames.</summary>
    private static void Rollover()
    {
        using var t = new Timeline();
        t.Begin("Parent");
        t.Frame(150);
        t.Begin("Exact");
        for (int ticks = 100; ticks > 50; ticks--) t.Frame(ticks);
        t.Begin("Lower half");
        for (int ticks = 50; ticks > 0; ticks--) t.Frame(ticks);
        t.End();
        t.End();
        t.Begin("Long");
        t.Frame(151);
        t.Frames(4_096, 25);
        t.End();
        t.Frame(50);
        t.End();
        var partial = t.Snapshot();
        t.Frames(4_096, 10);
        var gone = t.Snapshot();
        foreach (var snapshot in new[] { partial, gone })
        {
            var all = snapshot.Phases[0].Inclusive;
            Timing(all, 4_199, 107_801);
            Check(all.Minimum == 1 && all.Maximum == 151 && all.Hitches == 2 && all.Above30 == 2 &&
                all.Above60 == 52 && all.Above120 == 78, "Cumulative measurements depended on raw retention.");
            Ranks(snapshot.Phases[1].Inclusive, 100, true, 50, 95, 99);
            Ranks(snapshot.Phases[1].Exclusive, 50, true, 75, 98, 100);
            Ranks(snapshot.Phases[2].Inclusive, 50, true, 25, 48, 50);
        }
        Ranks(partial.Capture, 4_096, false, 25, 25, 25);
        Ranks(partial.Phases[0].Inclusive, 4_096, false, 25, 25, 25);
        Ranks(partial.Phases[0].Exclusive, 1, false, 50, 50, 50);
        Ranks(partial.Phases[3].Inclusive, 4_095, false, 25, 25, 25);
        Ranks(gone.Capture, 4_096, false, 10, 10, 10);
        Ranks(gone.Phases[0].Inclusive, 0, false);
        Ranks(gone.Phases[0].Exclusive, 0, false);
        Ranks(gone.Phases[3].Inclusive, 0, false);
        t.VerifyExport();
    }
}
