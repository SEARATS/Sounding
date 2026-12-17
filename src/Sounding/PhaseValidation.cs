// Sounding · Phase evidence validation
//
// Purpose
//   Reject inconsistent phase summaries even when raw observations have rolled over.
// Responsibilities
//   Cross-check additive totals, retained rows, and the relationship between checkpoints and finals.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Sounding
{
    internal static class PhaseValidation
    {
        /// <summary>Identifies the inconsistent part of the recorded phase evidence.</summary>
        private static void Require(bool valid, string subject)
        {
            if (!valid) throw new InvalidDataException("Inconsistent phase " + subject + ".");
        }

        /// <summary>Checks frame bounds, threshold counts, and the constraints supported by the recorded ranks.</summary>
        internal static void FrameCounts(in ScopeStatistics scope, long frequency)
        {
            long n = scope.Frames;
            Require(scope.RetainedFrames <= n && scope.Percentiles.Count <= CaptureHistory.FrameCapacity &&
                scope.Hitches <= scope.Above30 && scope.Above30 <= scope.Above60 &&
                scope.Above60 <= scope.Above120 && scope.Above120 <= n, "counts");
            if (n == 0)
            {
                Require(scope.ObservedTicks == 0 && scope.Percentiles.Count == 0, "empty scope");
                return;
            }
            ulong min = scope.Minimum!.Value, max = scope.Maximum!.Value;
            Require(min > 0 && min <= max && (decimal)min * (n - 1) + max <= scope.ObservedTicks &&
                (decimal)max * (n - 1) + min >= scope.ObservedTicks && scope.ElapsedTicks > 0, "frame time");
            var ranks = scope.Percentiles;
            Threshold(scope.Hitches, (ulong)(frequency - 1) / 20);
            Threshold(scope.Above30, (ulong)frequency / 30);
            Threshold(scope.Above60, (ulong)frequency / 60);
            Threshold(scope.Above120, (ulong)frequency / 120);

            void Threshold(long count, ulong limit)
            {
                Require((count > 0) == (max > limit) && (count == n) == (min > limit), "threshold counts");
                if (!ranks.Complete) return;
                decimal below = 100m * (n - count);
                Require((ranks.Median > limit) == (50m * n > below) && (ranks.P95 > limit) == (95m * n > below) &&
                    (ranks.P99 > limit) == (99m * n > below), "rank thresholds");
            }
        }

        // Only direct children are additive. Never add a grandchild twice, or
        // combine rates, nearest ranks, or deltas as though they were counters.
        /// <summary>Enumerates direct children in Begin order up to the next sibling or ancestor.</summary>
        private static IEnumerable<PhaseSummary> Children(IReadOnlyList<PhaseSummary> rows, PhaseSummary phase)
        {
            for (int i = phase.Start.Number; i < rows.Count && rows[i].Start.Depth > phase.Start.Depth; i++)
                if (rows[i].Start.Depth == phase.Start.Depth + 1) yield return rows[i];
        }

        /// <summary>Reconciles exclusive scopes and children with inclusive totals and bounds root phases by the capture.</summary>
        internal static void Account(CheckpointData data, PhaseSummary[] rows)
        {
            if (rows.Length == 0) return;
            var root = data.Manifest;
            long Count(string name) => root.GetProperty(name).GetInt64();
            long valid = Count("valid_frames");
            long retained = root.GetProperty("percentiles").GetProperty("samples").GetInt64();
            var combined = new PhaseTotals();
            long kept = 0;
            decimal gaps = 0, covered = 0;
            foreach (var phase in rows)
            {
                var start = phase.Start.Marker;
                var own = phase.Exclusive;
                var all = phase.Inclusive;
                var sum = own.CopyTotals();
                decimal elapsed = own.ElapsedTicks, missing = own.GapTicks;
                long count = own.RetainedFrames;
                long cursor = start.Ticks, segment = start.Segment, previous = 0, segments = 0;
                bool leaf = true;
                foreach (var child in Children(rows, phase))
                {
                    leaf = false;
                    CountThrough(child.Start.Marker.Ticks, child.Start.Marker.Segment);
                    cursor = child.ThroughTicks;
                    segment = child.ThroughSegment;
                    var part = child.Inclusive;
                    elapsed += part.ElapsedTicks;
                    missing += part.GapTicks;
                    count = checked(count + part.RetainedFrames);
                    Add(sum, part);
                }
                CountThrough(phase.ThroughTicks, phase.ThroughSegment);
                Require((decimal)phase.ThroughTicks - start.Ticks == all.ElapsedTicks && all.ElapsedTicks == elapsed &&
                    all.GapTicks == missing && all.Segments == phase.ThroughSegment - start.Segment + 1 &&
                    own.Segments == segments && all.RetainedFrames == count, "scope coverage");
                Require(leaf ? own.Percentiles.Equals(all.Percentiles) : true, "leaf ranks");
                Require(Same(sum.Frames, all) && all.Frames <= valid && all.RetainedFrames <= retained &&
                    all.Frames - all.RetainedFrames <= valid - retained, "inclusive frame totals");
                for (var metric = Metric.GcUsed; metric <= Metric.WorkingSet; metric++)
                {
                    var memory = all.Memory(metric);
                    Require(Same(sum.Memory[metric - Metric.GcUsed], memory), "inclusive memory totals");
                    CheckDelta(memory, false);
                    CheckDelta(own.Memory(metric), true);
                }
                if (phase.Start.Depth == 1)
                {
                    Add(combined, all);
                    gaps += all.GapTicks;
                    covered += all.ElapsedTicks - all.GapTicks;
                    kept = checked(kept + count);
                }

                void CountThrough(long tick, long id)
                {
                    if (tick <= cursor) return;
                    segments += id - segment + (segment == previous ? 0 : 1);
                    previous = id;
                }

                void CheckDelta(MemoryStatistics memory, bool exclusive)
                {
                    if (memory.Valid < 2) return;
                    bool excluded = false;
                    if (exclusive)
                        foreach (var child in Children(rows, phase))
                        {
                            long begin = child.Start.Marker.Ticks;
                            if (child.ThroughTicks > begin && memory.FirstAt <= begin && memory.LastAt > child.ThroughTicks)
                                excluded = true;
                        }
                    if (excluded) Require(!memory.NetChange.HasValue, "delta across excluded interval");
                    else if (all.Segments == 1) Require(memory.NetChange.HasValue, "missing comparable delta");
                }
            }

            var f = combined.Frames;
            ulong total = root.GetProperty("observed_ticks").GetUInt64();
            Require(kept <= retained && f.Valid - kept <= valid - retained && f.Ticks <= total &&
                gaps <= root.GetProperty("unobserved_ticks").GetUInt64() && covered <= total &&
                (f.Valid == 0 || f.Minimum >= root.GetProperty("minimum_ticks").GetUInt64() &&
                    f.Maximum <= root.GetProperty("worst_ticks").GetUInt64()) &&
                (f.Valid < valid || f.Ticks == total), "recording totals");
            Subset(f.Hitches, Count("hitches"));
            Subset(f.Above30, Count("over_30fps_budget"));
            Subset(f.Above60, Count("over_60fps_budget"));
            Subset(f.Above120, Count("over_120fps_budget"));
            foreach (var p in root.GetProperty("capabilities").GetProperty("providers").EnumerateArray())
            {
                var id = Enum.Parse<Metric>(p.GetProperty("id").GetString()!);
                if (id < Metric.GcUsed) continue;
                var memory = combined.Memory[id - Metric.GcUsed];
                long N(string name) => p.GetProperty(name).GetInt64();
                Require(memory.Valid <= N("valid") && memory.Unavailable <= N("unavailable") &&
                    (memory.Valid == 0 || memory.Minimum >= N("minimum") && memory.Maximum <= N("maximum") &&
                        memory.FirstAt >= N("first_ticks") && memory.LastAt <= N("last_ticks")), "recording memory bounds");
                if (memory.Valid != 0 && memory.Valid == N("valid"))
                    Require(memory.First == N("first") && memory.Last == N("last") && memory.Minimum == N("minimum") &&
                        memory.Maximum == N("maximum") && memory.FirstAt == N("first_ticks") && memory.LastAt == N("last_ticks") &&
                        memory.MinimumAt == N("minimum_ticks") && memory.MaximumAt == N("maximum_ticks"), "recording memory extrema");
            }

            void Subset(long part, long whole) =>
                Require(part <= whole && whole - part <= valid - f.Valid, "recording thresholds");

            void Add(PhaseTotals totals, ScopeStatistics scope)
            {
                checked
                {
                    _ = totals.Frames.Valid + scope.Frames;
                    _ = totals.Frames.Ticks + scope.ObservedTicks;
                    var m = scope.Memory(Metric.GcUsed);
                    _ = totals.Memory[0].Valid + totals.Memory[0].Unavailable + m.Valid + m.Unavailable;
                }
                totals.Include(scope.CopyTotals());
            }
        }

        /// <summary>Compares additive frame evidence and extrema with the recorded scope.</summary>
        private static bool Same(FrameTotals f, ScopeStatistics s) =>
            f.Valid == s.Frames && f.Ticks == s.ObservedTicks && f.Hitches == s.Hitches &&
            f.Above30 == s.Above30 && f.Above60 == s.Above60 && f.Above120 == s.Above120 &&
            f.Minimum == (s.Minimum ?? 0) && f.Maximum == (s.Maximum ?? 0);

        /// <summary>Compares memory counts, values, and observation ticks across reductions.</summary>
        private static bool Same(MemoryStatistics a, MemoryStatistics b) =>
            a.Valid == b.Valid && a.Unavailable == b.Unavailable && a.First == b.First && a.Last == b.Last &&
            a.Minimum == b.Minimum && a.Maximum == b.Maximum && a.FirstAt == b.FirstAt && a.LastAt == b.LastAt &&
            a.MinimumAt == b.MinimumAt && a.MaximumAt == b.MaximumAt;

        /// <summary>Checks whether the final phase sequence can extend the earlier checkpoint.</summary>
        internal static void Compare(CheckpointData cp, CaptureReader final)
        {
            Require(cp.Phases.Count <= final.Phases.Count, "history length");
            for (int i = 0; i < cp.Phases.Count; i++)
            {
                var old = cp.Phases[i];
                var later = final.Phases[i];
                Require(old.Start.Equals(later.Start) && later.ThroughTicks >= old.ThroughTicks &&
                    (!old.End.HasValue || old.End.Equals(later.End)) &&
                    later.Inclusive.Frames >= old.Inclusive.Frames && later.Exclusive.Frames >= old.Exclusive.Frames,
                    "checkpoint and final evidence");
            }
            for (int i = cp.Phases.Count; i < final.Phases.Count; i++)
                Require(final.Phases[i].Start.Marker.Ticks >= cp.CutoffTicks, "late Begin");
        }

        // Walk retained observations by time. Frame ownership depends on End,
        // but coverage uses the overlap of the actual interval with the phase.
        /// <summary>Replays retained observations for both scopes and checks only what surviving rows can prove.</summary>
        internal static void Recalculate(CaptureReader capture)
        {
            if (capture.Phases.Count == 0) return;
            var frames = capture.Frames;
            var memory = capture.Memory;
            var durations = new ulong[frames.Count];
            foreach (var phase in capture.Phases)
            {
                long start = phase.Start.Marker.Ticks, end = phase.ThroughTicks;
                var children = new List<PhaseSummary>(Children(capture.Phases, phase));
                Verify(phase.Inclusive, false);
                Verify(phase.Exclusive, true);

                void Verify(ScopeStatistics stored, bool exclusive)
                {
                    var totals = new PhaseTotals();
                    int child = 0, run = 0;
                    ulong covered = 0;
                    bool Includes(long tick)
                    {
                        if (!exclusive) return true;
                        while (child < children.Count && tick > children[child].ThroughTicks)
                        {
                            var excluded = children[child++];
                            if (excluded.ThroughTicks > excluded.Start.Marker.Ticks) run++;
                        }
                        return child == children.Count || tick <= children[child].Start.Marker.Ticks;
                    }

                    for (int i = 0; i < frames.Count; i++)
                    {
                        var frame = frames[i];
                        if (frame.EndTicks <= start || frame.StartTicks == frame.EndTicks) continue;
                        if (frame.StartTicks >= end) break;
                        covered += unchecked((ulong)(Math.Min(frame.EndTicks, end) - Math.Max(frame.StartTicks, start)));
                        if (frame.EndTicks > end || !Includes(frame.EndTicks)) continue;
                        ulong duration = unchecked((ulong)(frame.EndTicks - frame.StartTicks));
                        durations[totals.Frames.Valid] = duration;
                        totals.Frames.Add(duration, (ulong)capture.Timebase.Frequency, frame.IsHitch);
                    }
                    var f = totals.Frames;
                    int count = (int)f.Valid;
                    bool complete = count == stored.Frames;
                    Require(count == stored.RetainedFrames && (complete ? Same(f, stored) :
                        f.Ticks <= stored.ObservedTicks && f.Hitches <= stored.Hitches && f.Above30 <= stored.Above30 &&
                        f.Above60 <= stored.Above60 && f.Above120 <= stored.Above120 &&
                        (count == 0 || f.Minimum >= stored.Minimum && f.Maximum <= stored.Maximum)), "retained frames");
                    if (!exclusive)
                    {
                        ulong saved = stored.ElapsedTicks - stored.GapTicks;
                        Require(covered <= saved && (frames.Count != capture.Manifest.Recording!.Frames || covered == saved),
                            "observed intervals");
                    }
                    var ranks = stored.Percentiles;
                    if (count > 0 && (complete || !ranks.Complete))
                    {
                        Array.Sort(durations, 0, count);
                        Require(ranks.Median == durations[(count - 1) / 2] && ranks.P95 == durations[(count * 95 - 1) / 100] &&
                            ranks.P99 == durations[(count * 99 - 1) / 100], "retained ranks");
                    }

                    child = run = 0;
                    for (int i = 0; i < memory.Count; i++)
                    {
                        var sample = memory[i];
                        if (sample.Ticks > end) break;
                        if (sample.Ticks > start && Includes(sample.Ticks))
                            totals.Observe(sample.Ticks, sample.Segment.Number, run, sample.Counters);
                    }
                    for (var metric = Metric.GcUsed; metric <= Metric.WorkingSet; metric++)
                    {
                        var actual = totals.Memory[metric - Metric.GcUsed];
                        var expected = stored.Memory(metric);
                        bool all = memory.Overwritten == 0 || memory.Count > 0 && memory[0].Ticks <= start ||
                            actual.Valid + actual.Unavailable == expected.Valid + expected.Unavailable;
                        Require(all ? Same(actual, expected) && actual.NetChange == expected.NetChange :
                            actual.Valid <= expected.Valid && actual.Unavailable <= expected.Unavailable &&
                            (actual.Valid == 0 || actual.LastAt == expected.LastAt && actual.Last == expected.Last &&
                                actual.Minimum >= expected.Minimum && actual.Maximum <= expected.Maximum), "retained memory");
                    }
                }
            }
        }
    }
}
