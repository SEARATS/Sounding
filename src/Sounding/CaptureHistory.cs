using System;

namespace Sounding
{
    internal readonly struct FrameRecord
    {
        internal FrameRecord(CaptureSegment segment, long number, long start, long end, bool hitch)
        {
            Segment = segment;
            Number = number;
            StartTicks = start;
            EndTicks = end;
            IsHitch = hitch;
        }

        internal CaptureSegment Segment { get; }
        internal long Number { get; }
        internal long StartTicks { get; }
        internal long EndTicks { get; }
        internal bool IsHitch { get; }
    }

    internal readonly struct MemorySample
    {
        internal MemorySample(CaptureSegment segment, long ticks, long? managedUsedBytes)
        {
            Segment = segment;
            Ticks = ticks;
            ManagedUsedBytes = managedUsedBytes;
        }

        internal CaptureSegment Segment { get; }
        internal long Ticks { get; }
        internal long? ManagedUsedBytes { get; }
    }

    internal struct TrendBucket
    {
        internal CaptureSegment Segment;
        internal ulong Minute;
        internal long FrameCount;
        internal ulong TotalFrameTicks;
        internal ulong WorstFrameTicks;
        internal long Hitches;
        internal long? MinManagedUsedBytes;
        internal long? MaxManagedUsedBytes;
    }

    internal sealed class CaptureHistory
    {
        internal HistoryRing<FrameRecord> Frames { get; } = new HistoryRing<FrameRecord>(4096);
        internal HistoryRing<MemorySample> Memory { get; } = new HistoryRing<MemorySample>(7200);
        internal HistoryRing<TrendBucket> Trends { get; } = new HistoryRing<TrendBucket>(120);
        internal long? TriggerTicks { get; private set; }
        internal long TailFrameDrops { get; private set; }
        internal bool ShortPrehistory { get; private set; }

        private readonly ulong frequency;
        private readonly ulong hitchTicks;
        private CaptureSegment segment;
        private long lastObservation;
        private long lastFrameEnd;
        private long continuousSince;
        private long frameNumber;
        private long? lastMemoryTick;

        internal CaptureHistory(CaptureSegment segment, long frequency)
        {
            this.frequency = (ulong)frequency;
            // One twentieth of a second, rounded up to the first qualifying tick.
            hitchTicks = this.frequency / 20 + (frequency % 20 == 0 ? 0UL : 1UL);
            this.segment = segment;
            lastObservation = lastFrameEnd = continuousSince = segment.StartTicks;
        }

        internal void StartSegment(CaptureSegment next)
        {
            CheckTime(next.StartTicks);
            segment = next;
            lastObservation = lastFrameEnd = continuousSince = next.StartTicks;
        }

        // Report hitches even when their raw records cannot fit in the protected tail.
        internal bool RecordFrame(long start, long end)
        {
            CheckTime(end);
            if (start < lastFrameEnd || end < start)
                throw new ArgumentOutOfRangeException(nameof(start), "Frame intervals must be ordered within their segment.");
            if (PastTail(end))
                return false;

            ulong duration = Distance(start, end);
            bool hitch = duration >= hitchTicks;
            if (start != lastFrameEnd)
                continuousSince = start;
            lastFrameEnd = lastObservation = end;
            frameNumber++;

            ref TrendBucket bucket = ref BucketAt(end);
            bucket.FrameCount++;
            bucket.TotalFrameTicks += duration;
            bucket.WorstFrameTicks = Math.Max(bucket.WorstFrameTicks, duration);
            if (hitch)
                bucket.Hitches++;

            bool firstHitch = hitch && !TriggerTicks.HasValue;
            if (firstHitch)
                TrimPrehistory(end);
            if (TriggerTicks.HasValue && Frames.Full)
            {
                TailFrameDrops++;
                return hitch;
            }
            Frames.Append(new FrameRecord(segment, frameNumber, start, end, hitch));
            if (firstHitch)
            {
                TriggerTicks = end;
                long oldest = Math.Max(continuousSince, Frames[0].StartTicks);
                ShortPrehistory = Distance(oldest, end) / 10 < frequency;
            }
            return hitch;
        }

        private void TrimPrehistory(long trigger)
        {
            // Ends are ordered. Find the first interval overlapping the window without scanning it on a hitch.
            int low = 0;
            int high = Frames.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (Distance(Frames[middle].EndTicks, trigger) / 10 >= frequency)
                    low = middle + 1;
                else
                    high = middle;
            }
            Frames.DiscardOldest(low);
        }

        internal bool MemorySampleDue(long ticks) =>
            ticks >= lastObservation && !PastTail(ticks) &&
            (!lastMemoryTick.HasValue || Distance(lastMemoryTick.Value, ticks) >= frequency);

        internal void RecordMemory(long ticks, long? managedUsedBytes)
        {
            CheckTime(ticks);
            if (!MemorySampleDue(ticks))
                return;
            lastMemoryTick = lastObservation = ticks;
            Memory.Append(new MemorySample(segment, ticks, managedUsedBytes));
            ref TrendBucket bucket = ref BucketAt(ticks);
            if (managedUsedBytes.HasValue)
            {
                long bytes = managedUsedBytes.Value;
                bucket.MinManagedUsedBytes = Math.Min(bucket.MinManagedUsedBytes ?? bytes, bytes);
                bucket.MaxManagedUsedBytes = Math.Max(bucket.MaxManagedUsedBytes ?? bytes, bytes);
            }
        }

        private ref TrendBucket BucketAt(long ticks)
        {
            ulong minute = Distance(segment.StartTicks, ticks) / frequency / 60;
            if (Trends.Count > 0)
            {
                ref TrendBucket latest = ref Trends.Newest;
                if (latest.Segment == segment && latest.Minute == minute)
                    return ref latest;
            }
            return ref Trends.Append(new TrendBucket { Segment = segment, Minute = minute });
        }

        private bool PastTail(long ticks) => TriggerTicks.HasValue && ticks >= TriggerTicks.Value &&
            Distance(TriggerTicks.Value, ticks) > 2 * frequency;

        private void CheckTime(long ticks)
        {
            if (ticks < lastObservation)
                throw new ArgumentOutOfRangeException(nameof(ticks), "Observations must arrive in monotonic order.");
        }

        private static ulong Distance(long start, long end) => unchecked((ulong)(end - start));
    }
}
