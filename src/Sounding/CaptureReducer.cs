// Sounding · Retained history reductions
//
// Purpose
//   Compute pacing and memory summaries for a selected slice of raw history.
// Responsibilities
//   Filter by segment or end tick and sort only reusable scratch space for exact ranks.

using System;

namespace Sounding
{
    // Scratch belongs to the consumer. Never sort the recording ring or retain a borrowed view.
    internal sealed class CaptureReducer
    {
        private readonly ulong[] lengths = new ulong[CaptureHistory.FrameCapacity];

        internal readonly struct Pacing
        {
            internal readonly int Count, Hitches, AboveBudget;
            internal readonly ulong TotalTicks;
            internal readonly ulong? Median, P95, P99, Maximum;
            internal readonly double? Fps;

            /// <summary>Computes FPS from total observed ticks and nearest ranks from ascending durations.</summary>
            internal Pacing(ulong[] sorted, int count, int hitches, int aboveBudget, ulong total, long frequency)
            {
                Count = count;
                Hitches = hitches;
                AboveBudget = aboveBudget;
                TotalTicks = total;
                Fps = total == 0 ? (double?)null : count * (double)frequency / total;
                Median = Rank(50);
                P95 = Rank(95);
                P99 = Rank(99);
                Maximum = Rank(100);

                // Convert the one-based ceiling rank to a zero-based index, including exact multiples.
                ulong? Rank(int percent) => count == 0 ? (ulong?)null : sorted[(percent * count - 1) / 100];
            }
        }

        // Optional window (after, through] selects complete observations by their end timestamp.
        /// <summary>Reduces positive intervals in the selected window and counts strict budget overruns.</summary>
        internal Pacing Frames(IHistoryView<FrameRecord> frames, long frequency, long? segment = null,
            long? after = null, long? through = null, int budgetFps = 60)
        {
            if (frequency <= 0) throw new ArgumentOutOfRangeException(nameof(frequency));
            if (budgetFps <= 0) throw new ArgumentOutOfRangeException(nameof(budgetFps));
            ulong budget = (ulong)(frequency / budgetFps);
            int count = 0, hitches = 0, above = 0;
            ulong total = 0;
            for (int i = 0; i < frames.Count; i++)
            {
                var frame = frames[i];
                if ((segment.HasValue && frame.Segment.Number != segment) ||
                    frame.EndTicks <= after || frame.EndTicks > through || frame.EndTicks <= frame.StartTicks)
                    continue;
                ulong duration = unchecked((ulong)(frame.EndTicks - frame.StartTicks));
                lengths[count++] = duration;
                total = checked(total + duration);
                if (frame.IsHitch) hitches++;
                if (duration > budget) above++;
            }
            Array.Sort(lengths, 0, count);
            return new Pacing(lengths, count, hitches, above, total, frequency);
        }

        internal readonly struct Checkpoints
        {
            internal readonly int Count, Available;
            internal readonly MemorySample? First, Last;
            internal readonly long? MinimumBytes, MaximumBytes;

            /// <summary>Keeps the first and last sample and limits the byte range to available managed readings.</summary>
            internal Checkpoints(IHistoryView<MemorySample> memory, long? segment)
            {
                this = default;
                for (int i = 0; i < memory.Count; i++)
                {
                    var sample = memory[i];
                    if (segment.HasValue && sample.Segment.Number != segment) continue;
                    Count++;
                    if (Count == 1) First = sample;
                    Last = sample;
                    if (sample.ManagedUsedBytes is long bytes)
                    {
                        Available++;
                        MinimumBytes = Math.Min(MinimumBytes ?? bytes, bytes);
                        MaximumBytes = Math.Max(MaximumBytes ?? bytes, bytes);
                    }
                }
            }
        }
    }
}
