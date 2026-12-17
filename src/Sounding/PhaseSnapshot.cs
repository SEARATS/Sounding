// Sounding · Phase coverage and snapshots
//
// Purpose
//   Separate elapsed coverage from whole-frame attribution at a recording cutoff.
// Responsibilities
//   Resolve boundary ties, retain exact ranks when possible, and reduce nested scopes from private copies.

using System;
using System.Collections.Generic;

namespace Sounding
{
    // Several boundaries can fall inside the same frame. One write on arrival
    // resolves the coverage at all such edges, without splitting the observation.
    internal sealed class NextInterval
    {
        internal int Owner;
        internal long Start;
        internal long? End;
    }

    internal readonly struct CoverageEdge
    {
        private readonly long ticks;
        private readonly ulong observed;
        private readonly NextInterval next;

        /// <summary>Pairs cumulative observed ticks at a boundary with the next interval that may straddle it.</summary>
        internal CoverageEdge(long ticks, ulong observed, NextInterval next)
        {
            this.ticks = ticks;
            this.observed = observed;
            this.next = next;
        }

        internal ulong Covered => observed + (next.End.HasValue && next.Start < ticks
            ? unchecked((ulong)(ticks - next.Start)) : 0);
        /// <summary>Returns the duration of a later submission ending exactly here if its owner belongs to the scope.</summary>
        internal ulong? TiedFrame(int first, int last) => next.End == ticks && next.Owner >= first && next.Owner <= last
            ? unchecked((ulong)(ticks - next.Start)) : (ulong?)null;
    }

    // A frame submitted after End can still have End's timestamp. There can be
    // at most one positive interval ending there. Preserve the two neighbours
    // around each new rank so this insertion never needs the original frames.
    internal readonly struct CompletedRanks
    {
        private readonly struct Rank
        {
            private readonly ulong value, below, above;

            /// <summary>Saves the current nearest rank and the neighbours needed for one possible insertion.</summary>
            internal Rank(ulong[] sorted, int count, int percent)
            {
                value = sorted[(count * percent - 1) / 100];
                int index = ((count + 1) * percent - 1) / 100;
                below = index == 0 ? 0 : sorted[index - 1];
                above = index == count ? ulong.MaxValue : sorted[index];
            }

            /// <summary>Returns the rank after accounting for an optional tied interval.</summary>
            internal ulong With(ulong? extra) => extra.HasValue ?
                Math.Max(below, Math.Min(above, extra.Value)) : value;
        }

        private readonly Rank median, p95, p99;
        private readonly int count;

        /// <summary>Caches the three exact ranks and insertion neighbours without retaining the sorted array.</summary>
        private CompletedRanks(ulong[] sorted, int count)
        {
            this.count = count;
            median = new Rank(sorted, count, 50);
            p95 = new Rank(sorted, count, 95);
            p99 = new Rank(sorted, count, 99);
        }

        /// <summary>Sorts positive retained durations for the specified owner range ending after the opening tick.</summary>
        internal static CompletedRanks Read(IHistoryView<FrameRecord> frames, ulong[] work,
            int first, int last, long after)
        {
            int count = 0;
            for (int i = frames.Count - 1; i >= 0; i--)
            {
                var frame = frames[i];
                if (frame.EndTicks <= after) break;
                if (frame.Phase >= first && frame.Phase <= last && frame.EndTicks > frame.StartTicks)
                    work[count++] = unchecked((ulong)(frame.EndTicks - frame.StartTicks));
            }
            if (count == 0) return default;
            Array.Sort(work, 0, count);
            return new CompletedRanks(work, count);
        }

        /// <summary>Includes a missing tied frame when supplied and labels completeness against the cumulative count.</summary>
        internal FramePercentiles Result(long expected, ulong? extra = null)
        {
            if (expected == count) extra = null;
            int size = count + (extra.HasValue ? 1 : 0);
            if (size == 0) return default;
            if (count == 0) return new FramePercentiles(1, expected == 1, extra!.Value, extra.Value, extra.Value);
            return new FramePercentiles(size, size == expected, median.With(extra), p95.With(extra), p99.With(extra));
        }
    }

    internal readonly struct PhaseSummary
    {
        internal readonly PhaseStart Start;
        internal readonly Bookmark? End;
        internal readonly long ThroughTicks, ThroughSegment;
        internal readonly PhaseState State;
        internal readonly CaptureCompletion? Cutoff;
        internal readonly ScopeStatistics Inclusive, Exclusive;

        /// <summary>Projects a live phase through the selected cutoff with both reduced scopes.</summary>
        internal PhaseSummary(InvestigationPhase phase, long through, long segment,
            ScopeStatistics inclusive, ScopeStatistics exclusive)
            : this(phase.Start, phase.End, phase.State, phase.Cutoff, through, segment, inclusive, exclusive) { }

        /// <summary>Pairs recorded boundaries and completion status with their independently measured scopes.</summary>
        internal PhaseSummary(PhaseStart start, Bookmark? end, PhaseState state, CaptureCompletion? cutoff,
            long through, long segment, ScopeStatistics inclusive, ScopeStatistics exclusive)
        {
            Start = start;
            End = end;
            State = state;
            Cutoff = cutoff;
            ThroughTicks = through;
            ThroughSegment = segment;
            Inclusive = inclusive;
            Exclusive = exclusive;
        }
    }

    // A point-in-time copy. Reduce direct children into fresh parent totals in
    // reverse Begin order, never into live counters or a previous snapshot.
    internal sealed class PhaseSnapshot
    {
        internal readonly ScopeStatistics Capture;
        internal readonly IReadOnlyList<PhaseSummary> Phases;
        internal readonly long CutoffTicks;

        private struct Window
        {
            internal PhaseTotals Totals;
            internal long End, Segment;
            internal ulong Elapsed, Gaps, ChildElapsed, ChildGaps;
            private long cursorTicks, cursorSegment, countedThrough;
            internal long OwnSegments, Retained, OwnRetained;

            /// <summary>Measures elapsed ticks and uncovered time from the opening edge through closure or cutoff.</summary>
            internal Window(InvestigationPhase phase, long through, long segment, ulong observed, PhaseTotals totals)
            {
                this = default;
                Totals = totals;
                cursorTicks = phase.Start.Marker.Ticks;
                cursorSegment = phase.Start.Marker.Segment;
                End = phase.EndTicks ?? through;
                Segment = phase.EndSegment ?? segment;
                Elapsed = unchecked((ulong)(End - cursorTicks));
                ulong covered = phase.EndTicks.HasValue ? phase.Closing.Covered : observed;
                Gaps = Elapsed - (covered - phase.Opening.Covered);
            }

            /// <summary>Excludes a direct child's time and gaps while advancing the exclusive segment cursor.</summary>
            internal void Skip(PhaseStart child, in Window window)
            {
                CountThrough(child.Marker.Ticks, child.Marker.Segment);
                cursorTicks = window.End;
                cursorSegment = window.Segment;
                ChildElapsed += window.Elapsed;
                ChildGaps += window.Gaps;
            }

            /// <summary>Counts distinct segments touched by a positive span of the parent's own time.</summary>
            internal void CountThrough(long ticks, long segment)
            {
                if (ticks <= cursorTicks) return;
                // Two exclusive intervals on either side of a child can share a segment.
                OwnSegments += segment - cursorSegment + (cursorSegment == countedThrough ? 0 : 1);
                countedThrough = segment;
            }
        }

        // Review reduces just the displayed scope. Work buffers belong to the panel,
        // never to a sealed export or a checkpoint being written on another thread.
        /// <summary>Reduces just the selected scope into caller-owned scratch, with zero selecting the whole capture.</summary>
        internal static ScopeStatistics Review(CaptureHistory history, ulong frequency, long cutoff, long segment,
            int number, bool exclusive, PhaseTotals totals, ulong[] work, long retained)
        {
            var phases = history.Phases;
            var observed = history.TotalTicks;
            var phase = number == 0 ? null : phases[number - 1];
            var source = phase?.Own ?? history.Measurements.Totals;
            totals.Frames = source.Frames;
            source.Memory.CopyTo(totals.Memory, 0);
            long after = history.StartTicks;
            ulong elapsed = unchecked((ulong)(cutoff - after)), gaps = elapsed - observed;
            int last = phases.Count;
            FramePercentiles ranks = default;
            if (phase != null)
            {
                after = phase.Start.Marker.Ticks;
                var window = new Window(phase, cutoff, segment, observed, totals);
                if (phase.EndTicks.HasValue) last = phase.LastDescendant;
                for (int i = number; i < last; i++)
                {
                    var child = phases[i];
                    if (!exclusive) totals.Include(child.Own);
                    else if (child.Parent == number)
                        window.Skip(child.Start, new Window(child, cutoff, segment, observed, child.Own));
                }
                elapsed = window.Elapsed - window.ChildElapsed;
                gaps = window.Gaps - window.ChildGaps;
                window.CountThrough(window.End, window.Segment);
                segment = exclusive ? window.OwnSegments : window.Segment - phase.Start.Marker.Segment + 1;
                if (exclusive) last = number;
                if (phase.EndTicks.HasValue)
                {
                    var saved = exclusive ? phase.ExclusiveRanks : phase.InclusiveRanks;
                    ranks = saved.Result(totals.Frames.Valid, phase.Closing.TiedFrame(number, last));
                }
            }
            // A complete cached result can survive rollover. Otherwise recompute from
            // the rows still available for this selection.
            if (!ranks.Complete)
                ranks = retained == 0 ? default : CompletedRanks.Read(history.Frames, work, number, last, after)
                    .Result(totals.Frames.Valid);
            return new ScopeStatistics(totals, frequency, elapsed, gaps, segment, ranks, retained);
        }

        /// <summary>Copies capture totals and reduces phase subtrees at one cutoff without changing live accumulators.</summary>
        internal PhaseSnapshot(CaptureHistory history, ulong frequency, long cutoff, long segment)
        {
            CutoffTicks = cutoff;
            var phases = history.Phases;
            var frames = history.Frames;
            var work = new ulong[frames.Count];
            var total = history.Measurements.Totals.Copy();
            ulong elapsed = unchecked((ulong)(cutoff - history.StartTicks));
            var ranks = CompletedRanks.Read(frames, work, 0, phases.Count, history.StartTicks);
            Capture = new ScopeStatistics(total, frequency, elapsed, elapsed - total.Frames.Ticks, segment,
                ranks.Result(total.Frames.Valid), ranks.Result(total.Frames.Valid).Count);

            var rows = new PhaseSummary[phases.Count];
            Phases = Array.AsReadOnly(rows);
            var windows = new Window[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                var phase = phases[i];
                windows[i] = new Window(phase, cutoff, segment, total.Frames.Ticks, phase.Own.Copy());
                if (phase.Parent != 0) windows[phase.Parent - 1].Skip(phase.Start, windows[i]);
            }
            // Completed ranks can outlive the raw ring. Count retained observations
            // independently, once per snapshot, and roll them up with the totals.
            for (int i = 0; i < frames.Count && windows.Length != 0; i++)
            {
                var frame = frames[i];
                if (frame.Phase != 0 && frame.EndTicks > frame.StartTicks)
                    windows[frame.Phase - 1].OwnRetained++;
            }
            for (int i = rows.Length - 1; i >= 0; i--)
            {
                var phase = phases[i];
                ref var window = ref windows[i];
                window.CountThrough(window.End, window.Segment);
                var own = phase.Own.Copy();
                // A depth-first sequence gives every subtree a contiguous ID range.
                int first = phase.Start.Number;
                int last = phase.EndTicks.HasValue ? phase.LastDescendant : phases.Count;
                var allRanks = Ranks(phase, phase.InclusiveRanks, last, window.Totals.Frames.Valid);
                var ownRanks = first == last ? allRanks : Ranks(phase, phase.ExclusiveRanks, first, own.Frames.Valid);
                window.Retained += window.OwnRetained;
                var inclusive = new ScopeStatistics(window.Totals, frequency, window.Elapsed, window.Gaps,
                    window.Segment - phase.Start.Marker.Segment + 1, allRanks, window.Retained);
                var exclusive = new ScopeStatistics(own, frequency, window.Elapsed - window.ChildElapsed,
                    window.Gaps - window.ChildGaps, window.OwnSegments, ownRanks, window.OwnRetained);
                rows[i] = new PhaseSummary(phase, window.End, window.Segment, inclusive, exclusive);
                if (phase.Parent != 0)
                {
                    windows[phase.Parent - 1].Totals.Include(window.Totals);
                    windows[phase.Parent - 1].Retained += window.Retained;
                }
            }

            FramePercentiles Ranks(InvestigationPhase phase, CompletedRanks cached, int last, long expected)
            {
                if (expected == 0) return default;
                if (phase.EndTicks.HasValue)
                {
                    var saved = cached.Result(expected, phase.Closing.TiedFrame(phase.Start.Number, last));
                    if (saved.Complete) return saved;
                }
                return CompletedRanks.Read(frames, work, phase.Start.Number, last,
                    phase.Start.Marker.Ticks).Result(expected);
            }
        }
    }
}
