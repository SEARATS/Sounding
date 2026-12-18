// Sounding · Long-phase percentile experiment
//
// Purpose
//   Quantify the cost and error of two fixed-width histograms outside the plugin.
// Responsibilities
//   Keep every reference observation, detect suffix substitution and overflow,
//   and compare equal recording work with and without the extra counters.

using System;
using System.Diagnostics;
using Sounding;

internal static class PercentileStudy
{
    private const int CeilingUs = 256000;
    private const int Repeats = 8;

    /// <summary>Runs both distributions and checks all estimates against complete nearest ranks.</summary>
    internal static void Run(Action<string> log)
    {
        foreach (bool hitches in new[] { false, true })
        {
            var data = new ulong[8 * CaptureHistory.FrameCapacity];
            int tail = data.Length - CaptureHistory.FrameCapacity;
            for (int i = 0; i < data.Length; i++)
            {
                // A quiet suffix follows seven windows of jitter or clustered stalls.
                int us = i >= tail ? 12000 + i % 101 : 15900 + i * 37 % 1501;
                if (hitches && i < tail && i % 100 < 12)
                    us = i % 100 < 2 ? 160000 + i * 31 % 80001 : 50000 + i * 47 % 50001;
                data[i] = (ulong)us;
            }

            var exact = Ranks(data, data.Length);
            var retained = Ranks(data, CaptureHistory.FrameCapacity);
            var sorted = (ulong[])data.Clone();
            Array.Sort(sorted);
            string name = hitches ? "hitches" : "steady";
            foreach (int width in new[] { 1000, 250 })
            {
                int bins = CeilingUs / width + 1;
                var counts = new long[bins];
                foreach (ulong us in data) counts[Bin(us, width)]++;
                var percent = new[] { 50, 95, 99 };
                for (int i = 0; i < percent.Length; i++)
                {
                    int rank = (data.Length * percent[i] + 99) / 100;
                    long estimate = Estimate(counts, width, rank);
                    long error = estimate - (long)exact[i];
                    if (exact[i] != sorted[rank - 1] || retained[i] == exact[i] || Math.Abs(error) > width / 2)
                        throw new InvalidOperationException("Rank, scope, or bin error.");
                    log($"{name} width={width} us p{percent[i]} exact={exact[i]} retained={retained[i]} estimate={estimate} error={error}");
                }
                counts[Bin(CeilingUs, width)]++;
                if (Estimate(counts, width, data.Length + 1) != -1 || Bin(CeilingUs - 1, width) != bins - 2)
                    throw new InvalidOperationException("Unbounded tail reported as a midpoint.");
                Measure(data, width, bins, log);
            }
        }
        log("PASS long phases, retained windows, histogram bounds, overflow, and recording counts");
    }

    /// <summary>Uses the phase reducer with either a fixture-sized history or the actual raw capacity.</summary>
    private static ulong[] Ranks(ulong[] data, int capacity)
    {
        var frames = new HistoryRing<FrameRecord>(capacity);
        var segment = new CaptureSegment(Guid.NewGuid(), Guid.NewGuid(), 1, 1, 0);
        long now = 0;
        for (int i = 0; i < data.Length; i++)
        {
            long start = now;
            now += (long)data[i];
            frames.Append(new FrameRecord(segment, i + 1, start, now, data[i] >= 50000, default, default, 1));
        }
        var ranks = CompletedRanks.Read(frames, new ulong[capacity], 1, 1, 0).Result(data.Length);
        if (ranks.Count != capacity || ranks.Complete != (capacity == data.Length))
            throw new InvalidOperationException("Unexpected reference coverage.");
        return new[] { ranks.Median!.Value, ranks.P95!.Value, ranks.P99!.Value };
    }

    /// <summary>Maps microseconds into half-open intervals with a final overflow counter.</summary>
    private static int Bin(ulong us, int width) => us >= CeilingUs ? CeilingUs / width : (int)us / width;

    /// <summary>Returns the midpoint at a one-based rank, or -1 for the unbounded bin.</summary>
    private static long Estimate(long[] counts, int width, long rank)
    {
        for (int i = 0; i < counts.Length; i++)
            if ((rank -= counts[i]) <= 0)
                return i == counts.Length - 1 ? -1 : i * width + width / 2;
        throw new InvalidOperationException("Rank exceeds histogram population.");
    }

    /// <summary>Allocates 256 exclusive rows plus one capture row and alternates the order of nine pairs.</summary>
    private static void Measure(ulong[] data, int width, int bins, Action<string> log)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var table = new long[(PhaseHistory.Capacity + 1) * bins];
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        double[] baseline = new double[9], candidate = new double[9], delta = new double[9];
        // Keep first-use allocations visible and separate from the nine measured pairs.
        Sample(data, width, bins, table, false, log);
        Sample(data, width, bins, table, true, log);
        for (int i = 0; i < delta.Length; i++)
        {
            for (int j = 0; j < 2; j++)
            {
                bool add = (i + j) % 2 != 0;
                (add ? candidate : baseline)[i] = Sample(data, width, bins, table, add);
            }
            delta[i] = candidate[i] - baseline[i];
        }
        Array.Sort(baseline);
        Array.Sort(candidate);
        Array.Sort(delta);
        log(FormattableString.Invariant($"width={width} phaseBytes={PhaseHistory.Capacity * bins * 8} allocated={bytes} ns/frame base={baseline[4]:F2} candidate={candidate[4]:F2} paired={delta[4]:F2} range=[{delta[0]:F2},{delta[8]:F2}]"));
    }

    /// <summary>Times capture and leaf totals, optionally incrementing both histograms from one bin lookup.</summary>
    private static double Sample(ulong[] data, int width, int bins, long[] table, bool add,
        Action<string>? warmup = null)
    {
        Array.Clear(table, 0, table.Length);
        FrameTotals capture = default, leaf = default;
        int offset = PhaseHistory.Capacity * bins;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int pass = 0; pass < Repeats; pass++)
        {
            foreach (ulong us in data)
            {
                capture.Add(us, 1000000, us >= 50000);
                leaf.Add(us, 1000000, us >= 50000);
                if (add)
                {
                    int index = Bin(us, width);
                    table[index]++;
                    table[offset + index]++;
                }
            }
        }
        long elapsed = Stopwatch.GetTimestamp() - start;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (warmup != null)
            warmup($"Warm-up histogram={add} allocated={allocated}");
        else if (allocated != 0)
            throw new InvalidOperationException($"Recording allocated {allocated} bytes.");
        long total = 0;
        for (int i = 0; i < bins; i++)
        {
            if (table[i] != table[offset + i]) throw new InvalidOperationException("Scope mismatch.");
            total += table[i];
        }
        if (capture.Valid != Repeats * data.Length || !capture.Equals(leaf) || total != (add ? capture.Valid : 0))
            throw new InvalidOperationException("Recording count mismatch.");
        return elapsed * 1e9 / Stopwatch.Frequency / capture.Valid;
    }
}
