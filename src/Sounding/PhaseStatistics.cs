// Sounding · Phase statistics
//
// Purpose
//   Measure pacing and memory independently for the capture and each phase scope.
// Responsibilities
//   Accumulate positive intervals, count unavailable samples, and preserve comparable endpoints.

using System;

namespace Sounding
{
    // The same comparisons serve the capture and its one eligible leaf. Integer
    // division gives a strict comparison even when the frequency is not divisible.
    internal struct FrameTotals
    {
        internal long Valid, Hitches, Above30, Above60, Above120;
        internal ulong Ticks, Minimum, Maximum;

        /// <summary>Adds a positive frame duration in ticks and counts strict overruns at each budget.</summary>
        internal void Add(ulong duration, ulong frequency, bool hitch)
        {
            if (Valid++ == 0 || duration < Minimum) Minimum = duration;
            if (duration > Maximum) Maximum = duration;
            Ticks += duration;
            if (hitch) Hitches++;
            if (duration > frequency / 30) Above30++;
            if (duration > frequency / 60) Above60++;
            if (duration > frequency / 120) Above120++;
        }

        /// <summary>Combines frame counts, ticks, and extrema without treating an empty scope as a zero-duration frame.</summary>
        internal void Include(in FrameTotals other)
        {
            if (other.Valid == 0) return;
            if (Valid == 0 || other.Minimum < Minimum) Minimum = other.Minimum;
            Maximum = Math.Max(Maximum, other.Maximum);
            Valid += other.Valid;
            Ticks += other.Ticks;
            Hitches += other.Hitches;
            Above30 += other.Above30;
            Above60 += other.Above60;
            Above120 += other.Above120;
        }
    }

    internal struct MemoryStatistics
    {
        internal long Valid, Unavailable;
        private long first, last, minimum, maximum, firstAt, lastAt, minimumAt, maximumAt;
        private long firstSegment, lastSegment;
        private int firstRun, lastRun;

        internal long? First => Valid == 0 ? (long?)null : first;
        internal long? Last => Valid == 0 ? (long?)null : last;
        internal long? Minimum => Valid == 0 ? (long?)null : minimum;
        internal long? Maximum => Valid == 0 ? (long?)null : maximum;
        internal long? FirstAt => Valid == 0 ? (long?)null : firstAt;
        internal long? LastAt => Valid == 0 ? (long?)null : lastAt;
        internal long? MinimumAt => Valid == 0 ? (long?)null : minimumAt;
        internal long? MaximumAt => Valid == 0 ? (long?)null : maximumAt;
        internal double? Coverage => Valid + Unavailable == 0 ? (double?)null : (double)Valid / (Valid + Unavailable);
        // A positive child interval interrupts an exclusive run even within a single segment.
        // Only comparable endpoints yield a net change.
        internal long? NetChange => Valid >= 2 && firstSegment == lastSegment && firstRun == lastRun
            ? last - first : (long?)null;

        /// <summary>Restores recorded endpoints and preserves whether the stored samples permit a delta.</summary>
        internal static MemoryStatistics FromStored(long valid, long unavailable,
            long first, long firstAt, long last, long lastAt, long min, long minAt, long max, long maxAt,
            bool continuous) => new MemoryStatistics
        {
            Valid = valid, Unavailable = unavailable,
            first = first, firstAt = firstAt, last = last, lastAt = lastAt,
            minimum = min, minimumAt = minAt, maximum = max, maximumAt = maxAt,
            lastRun = continuous ? 0 : 1
        };

        /// <summary>Counts absent observations separately and retains the first tick of tied extrema.</summary>
        internal void Observe(long ticks, long segment, int run, CounterValue sample)
        {
            if (!(sample.Value is long value))
            {
                Unavailable++;
                return;
            }
            if (Valid == 0) { first = value; firstAt = ticks; firstSegment = segment; firstRun = run; }
            if (Valid == 0 || value < minimum) { minimum = value; minimumAt = ticks; }
            if (Valid == 0 || value > maximum) { maximum = value; maximumAt = ticks; }
            last = value;
            lastAt = ticks;
            lastSegment = segment;
            lastRun = run;
            Valid++;
        }

        // Restore continuity when including the child intervals. Preserve the
        // first occurrence of tied extrema regardless of the reduction order.
        /// <summary>Compares timestamps to recover inclusive endpoints and extrema regardless of merge order.</summary>
        internal void Include(in MemoryStatistics other)
        {
            firstRun = lastRun = 0;
            Unavailable += other.Unavailable;
            if (other.Valid == 0) return;
            if (Valid == 0 || other.firstAt < firstAt)
            {
                first = other.first;
                firstAt = other.firstAt;
                firstSegment = other.firstSegment;
            }
            if (Valid == 0 || other.lastAt > lastAt)
            {
                last = other.last;
                lastAt = other.lastAt;
                lastSegment = other.lastSegment;
            }
            if (Valid == 0 || other.minimum < minimum || other.minimum == minimum && other.minimumAt < minimumAt)
            {
                minimum = other.minimum;
                minimumAt = other.minimumAt;
            }
            if (Valid == 0 || other.maximum > maximum || other.maximum == maximum && other.maximumAt < maximumAt)
            {
                maximum = other.maximum;
                maximumAt = other.maximumAt;
            }
            Valid += other.Valid;
        }
    }

    internal sealed class PhaseTotals
    {
        internal FrameTotals Frames;
        internal readonly MemoryStatistics[] Memory = new MemoryStatistics[Metric.WorkingSet - Metric.GcUsed + 1];

        /// <summary>Applies one timestamp, segment, and run to each memory and collection metric.</summary>
        internal void Observe(long ticks, long segment, int run, in MemoryCounters values)
        {
            Memory[Metric.GcUsed - Metric.GcUsed].Observe(ticks, segment, run, values.GcUsed);
            Memory[Metric.GcReserved - Metric.GcUsed].Observe(ticks, segment, run, values.GcReserved);
            Memory[Metric.TotalUsed - Metric.GcUsed].Observe(ticks, segment, run, values.TotalUsed);
            Memory[Metric.TotalReserved - Metric.GcUsed].Observe(ticks, segment, run, values.TotalReserved);
            Memory[Metric.Graphics - Metric.GcUsed].Observe(ticks, segment, run, values.Graphics);
            Memory[Metric.Audio - Metric.GcUsed].Observe(ticks, segment, run, values.Audio);
            Memory[Metric.Collections - Metric.GcUsed].Observe(ticks, segment, run, values.Collections);
            Memory[Metric.PrivateBytes - Metric.GcUsed].Observe(ticks, segment, run, values.PrivateBytes);
            Memory[Metric.WorkingSet - Metric.GcUsed].Observe(ticks, segment, run, values.WorkingSet);
        }

        /// <summary>Folds the child's frame and memory evidence into the receiving scope.</summary>
        internal void Include(PhaseTotals child)
        {
            Frames.Include(child.Frames);
            for (int i = 0; i < Memory.Length; i++) Memory[i].Include(child.Memory[i]);
        }

        /// <summary>Copies the metric array so snapshot reductions cannot change live counters.</summary>
        internal PhaseTotals Copy()
        {
            var copy = new PhaseTotals { Frames = Frames };
            Memory.CopyTo(copy.Memory, 0);
            return copy;
        }
    }

    internal readonly struct FramePercentiles
    {
        internal readonly int Count;
        internal readonly bool Complete;
        internal readonly ulong? Median, P95, P99;

        /// <summary>Retains the rank values in ticks with their actual sample size and coverage flag.</summary>
        internal FramePercentiles(int count, bool complete, ulong median, ulong p95, ulong p99)
        {
            Count = count;
            Complete = complete;
            Median = median;
            P95 = p95;
            P99 = p99;
        }
    }

    internal readonly struct ScopeStatistics
    {
        private readonly PhaseTotals totals;
        /// <summary>Returns independent accumulators for validation or further reduction.</summary>
        internal PhaseTotals CopyTotals() => totals.Copy();
        internal readonly long RetainedFrames;
        private readonly ulong frequency;
        internal readonly ulong ElapsedTicks, GapTicks;
        internal readonly long Segments;
        internal readonly FramePercentiles Percentiles;
        internal long Frames => totals.Frames.Valid;
        internal long Hitches => totals.Frames.Hitches;
        internal long Above30 => totals.Frames.Above30;
        internal long Above60 => totals.Frames.Above60;
        internal long Above120 => totals.Frames.Above120;
        internal ulong ObservedTicks => totals.Frames.Ticks;
        internal ulong? Minimum => Frames == 0 ? (ulong?)null : totals.Frames.Minimum;
        internal ulong? Maximum => Frames == 0 ? (ulong?)null : totals.Frames.Maximum;
        // Rates use the sum of assigned frame durations. Coverage instead measures
        // the part of wall time spanned by observations, including partial overlaps.
        internal double? Fps => Frames == 0 ? (double?)null : Frames * (double)frequency / ObservedTicks;
        internal double? MeanTicks => Frames == 0 ? (double?)null : ObservedTicks / (double)Frames;
        internal double? HitchesPerMinute => Frames == 0 ? (double?)null : Hitches * 60d * frequency / ObservedTicks;
        internal double? Percent30 => Frames == 0 ? (double?)null : Above30 * 100d / Frames;
        internal double? Percent60 => Frames == 0 ? (double?)null : Above60 * 100d / Frames;
        internal double? Percent120 => Frames == 0 ? (double?)null : Above120 * 100d / Frames;
        internal double? Coverage => ElapsedTicks == 0 ? (double?)null : (ElapsedTicks - GapTicks) / (double)ElapsedTicks;
        /// <summary>Looks up a memory or collection metric by its offset from the first memory counter.</summary>
        internal MemoryStatistics Memory(Metric metric) => totals.Memory[metric - Metric.GcUsed];

        /// <summary>Associates totals with elapsed time, gaps, segment count, percentile evidence, and raw retention.</summary>
        internal ScopeStatistics(PhaseTotals totals, ulong frequency, ulong elapsed, ulong gaps,
            long segments, FramePercentiles percentiles, long retainedFrames)
        {
            this.totals = totals;
            this.frequency = frequency;
            ElapsedTicks = elapsed;
            GapTicks = gaps;
            Segments = segments;
            Percentiles = percentiles;
            RetainedFrames = retainedFrames;
        }
    }
}
