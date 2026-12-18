// Sounding · Recording history
//
// Purpose
//   Preserve cumulative measurements and bounded detail on the recorder clock.
// Responsibilities
//   Track sampling boundaries, scheduled cutoff, segments, markers, and retained frames.

using System;

namespace Sounding
{
    internal enum CaptureTrigger { Manual, Hitch }

    internal readonly struct FrameRecord
    {
        /// <summary>Stores one observed interval in session ticks with its segment and innermost phase number.</summary>
        internal FrameRecord(CaptureSegment segment, long number, long start, long end, bool hitch, MissionReading mission, FrameCounters counters, int phase = 0)
        {
            Segment = segment;
            Number = number;
            StartTicks = start;
            EndTicks = end;
            IsHitch = hitch;
            Mission = mission;
            Counters = counters;
            Phase = phase;
        }

        internal int Phase { get; }
        internal CaptureSegment Segment { get; }
        internal long Number { get; }
        internal long StartTicks { get; }
        internal long EndTicks { get; }
        internal FrameCounters Counters { get; }
        internal MissionReading Mission { get; }
        internal bool IsHitch { get; }
    }

    internal readonly struct MemorySample
    {
        /// <summary>Associates the readings with their observation tick and segment.</summary>
        internal MemorySample(CaptureSegment segment, long ticks, MemoryCounters counters)
        {
            Segment = segment;
            Ticks = ticks;
            Counters = counters;
        }

        internal CaptureSegment Segment { get; }
        internal long Ticks { get; }
        internal MemoryCounters Counters { get; }
        internal long? ManagedUsedBytes => Counters.GcUsed.Value;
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
        internal string? SessionName, CaptureName, Scenario;
        internal long Hitches => Measurements.Totals.Frames.Hitches;
        internal readonly PhaseHistory Phases;

        /// <summary>Snapshots statistics at or after the latest observation without ending the capture.</summary>
        internal PhaseSnapshot Statistics(long cutoffTicks)
        {
            if (cutoffTicks < lastObservation) throw new ArgumentOutOfRangeException(nameof(cutoffTicks));
            return new PhaseSnapshot(this, frequency, cutoffTicks, segment.Number);
        }
        internal readonly HistoryRing<Bookmark> Bookmarks = new HistoryRing<Bookmark>(512);

        /// <summary>Numbers a bookmark across rollover and borrows frame context only from the current segment.</summary>
        internal Bookmark Bookmark(long now, long frequency, string? label = null, string? category = null,
            string? note = null, DateTimeOffset? requested = null, DateTimeOffset? received = null)
        {
            long number = Bookmarks.Overwritten + Bookmarks.Count + 1;
            FrameRecord? frame = frames.Count > 0 && frames.Newest.Segment.Number == segment.Number
                ? frames.Newest : (FrameRecord?)null;
            var mark = new Bookmark
            {
                Reference = "M" + number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture),
                Label = label ?? "Bookmark " + number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture),
                Category = category ?? "General", Note = note ?? "",
                Origin = requested.HasValue ? "external" : "manual",
                Created = requested?.ToString("O"), Received = received?.ToString("O"),
                Applied = DateTimeOffset.Now.ToString("O"), Ticks = now, Segment = segment.Number,
                Elapsed = (now - StartTicks) / (double)frequency, Frame = frame?.Number,
                Mission = frame?.Mission.Seconds, Compression = frame?.Mission.Requested,
                Context = frame?.Mission.Status.ToString() ?? "Unavailable"
            };
            Mark(now, requested.HasValue ? MarkerKind.External : MarkerKind.Manual);
            Bookmarks.Append(mark);
            return mark;
        }

        internal const int GpuCapacity = 4096;
        private readonly HistoryRing<GpuObservation> gpu = new HistoryRing<GpuObservation>(GpuCapacity);
        internal IHistoryView<GpuObservation> Gpu => gpu;
        internal CounterCatalog? Catalog { get; set; }

        private readonly MarkerHistory markers = new MarkerHistory();
        internal IHistoryView<CaptureMarker> User => markers.User;
        internal readonly CheckpointMeasurements Measurements = new CheckpointMeasurements();
        internal IHistoryView<CaptureMarker> Automatic => markers.Automatic;
        internal readonly RecordingMode Mode;
        internal readonly ScenarioContext InitialContext;
        internal ScenarioContext LatestContext { get; private set; }
        internal long Transitions { get; private set; }
        internal long TotalFrames => frameNumber;
        internal ulong TotalTicks => Measurements.Totals.Frames.Ticks;
        internal ulong WorstTicks => Measurements.Totals.Frames.Maximum;
        internal long AboveBudget => Measurements.Totals.Frames.Above60;
        internal long TrimmedFrames { get; private set; }

        /// <summary>Refines incomplete context in place and records transitions between confirmed scenarios.</summary>
        internal void ObserveContext(long ticks, ScenarioContext next)
        {
            if (sealedForWrites || !next.Confirmed) return;
            var previous = LatestContext;
            if (previous.Kind == next.Kind && (next.Title == null || previous.Title == next.Title)) return;
            // The first successful observation and the arrival of a missing title
            // refine the available evidence without implying a change of scene.
            if (previous.Confirmed && (previous.Kind != next.Kind || previous.Title != null))
            {
                CheckTime(ticks);
                lastObservation = ticks;
                markers.Append(new CaptureMarker(segment, ticks, MarkerKind.ScenarioChanged,
                    markers.Overwritten + markers.Count, previous, next));
                Transitions++;
            }
            LatestContext = next;
        }

        internal IHistoryView<CaptureMarker> Markers => markers;

        /// <summary>Appends an ordered event with the latest scenario context while history is writable.</summary>
        internal void Mark(long ticks, MarkerKind kind)
        {
            if (sealedForWrites) return;
            CheckTime(ticks);
            lastObservation = ticks;
            markers.Append(new CaptureMarker(segment, ticks, kind, markers.Overwritten + markers.Count,
                current: LatestContext));
        }

        internal const int FrameCapacity = 4096;
        private readonly HistoryRing<FrameRecord> frames = new HistoryRing<FrameRecord>(FrameCapacity);
        private readonly HistoryRing<MemorySample> memory = new HistoryRing<MemorySample>(7200);
        private readonly HistoryRing<TrendBucket> trends = new HistoryRing<TrendBucket>(120);
        internal IHistoryView<FrameRecord> Frames => frames;
        internal IHistoryView<MemorySample> Memory => memory;
        internal IHistoryView<TrendBucket> Trends => trends;
        internal string? ScriptsHash { get; set; }
        internal long? TriggerTicks { get; private set; }
        internal CaptureTrigger? Trigger { get; private set; }
        internal long? TailEndTicks { get; private set; }
        internal long TailFrameDrops { get; private set; }
        internal bool ShortPrehistory { get; private set; }

        internal long StartTicks { get; private set; }
        internal long? RequestedSeconds { get; private set; }
        internal long? Deadline { get; private set; }
        internal string? RunCutoffReason { get; set; }
        private readonly ulong frequency;
        private readonly ulong hitchTicks;
        private CaptureSegment segment;
        private long lastObservation;
        private long lastFrameEnd;
        private long continuousSince;
        private long frameNumber;
        private long? lastMemoryTick;
        private bool sealedForWrites;
        private bool awaitingTriggerFrame;

        /// <summary>Blocks further sampling while the session detaches its providers.</summary>
        internal void Seal()
        {
            sealedForWrites = true;
            Methods?.Seal();
        }

        internal ProbeCalibration? Calibration { get; set; }
        internal MethodHistory? Methods { get; private set; }
        internal FocusedSelection? Focused { get; set; }

#if !SOUNDING_READER
        /// <summary>Allocates a timeline only for captures with method evidence.</summary>
        internal MethodHistory BeginMethods()
        {
            if (sealedForWrites) throw new InvalidOperationException("Capture sealed.");
            return Methods ??= new MethodHistory();
        }
#endif

        /// <summary>Initializes segment timing and derives the first tick that qualifies as a 50 ms hitch.</summary>
        internal CaptureHistory(CaptureSegment segment, long frequency,
            RecordingMode mode = RecordingMode.FreezeOnHitch, ScenarioContext context = default)
        {
            Phases = new PhaseHistory(this);
            Mode = mode;
            InitialContext = LatestContext = context;
            StartTicks = segment.StartTicks;
            this.frequency = (ulong)frequency;
            // One twentieth of a second, rounded up to the first qualifying tick.
            hitchTicks = this.frequency / 20 + (frequency % 20 == 0 ? 0UL : 1UL);
            this.segment = segment;
            Measurements.Segment(segment);
            lastObservation = lastFrameEnd = continuousSince = segment.StartTicks;
        }

        /// <summary>Excludes reservation, buffer allocation, and sampler attachment from a timed recording.</summary>
        internal void Schedule(CaptureSegment first, long seconds)
        {
            StartTicks = lastObservation = lastFrameEnd = continuousSince = first.StartTicks;
            RequestedSeconds = seconds;
            Deadline = checked(StartTicks + seconds * (long)frequency);
            SetInitialBoundary(first);
        }

        /// <summary>Replaces the provisional segment before the first observed interval.</summary>
        internal void SetInitialBoundary(CaptureSegment first)
        {
            segment = first;
            Measurements.Segment(first);
        }

        /// <summary>Breaks frame continuity at the new segment while retaining earlier observations.</summary>
        internal void StartSegment(CaptureSegment next)
        {
            if (sealedForWrites)
                return;
            CheckTime(next.StartTicks);
            segment = next;
            Measurements.Segment(next);
            lastObservation = lastFrameEnd = continuousSince = next.StartTicks;
        }

        // Report hitches even when their raw records cannot fit in the protected tail.
        /// <summary>Accounts for an ordered interval through the tail endpoint and reports whether it qualifies as a hitch.</summary>
        internal bool RecordFrame(long start, long end, MissionReading mission = default, CounterSet? counters = null)
        {
            if (sealedForWrites)
                return false;
            CheckTime(end);
            if (start < lastFrameEnd || end < start)
                throw new ArgumentOutOfRangeException(nameof(start), "Frame intervals must be ordered within their segment.");
            if (PastTail(end))
                return false;

            if (counters != null)
            {
                Catalog = counters.Catalog;
                gpu.Append(new GpuObservation(end, counters.Read(Metric.Gpu)));
                Measurements.Gpu(end, gpu.Newest.Duration);
            }
            ulong duration = Distance(start, end);
            bool hitch = duration >= hitchTicks;
            if (start != lastFrameEnd)
            {
                Measurements.Discontinuities++;
                continuousSince = start;
            }
            int owner = 0;
            // Equal clock readings can still produce a raw row. Only positive intervals
            // contribute to cumulative pacing and phase attribution.
            if (duration > 0)
            {
                Measurements.Totals.Frames.Add(duration, frequency, hitch);
                if (Phases.Count != 0)
                    owner = Phases.Frame(start, end, duration, frequency, hitch);
            }
            lastFrameEnd = lastObservation = end;
            frameNumber++;

            ref TrendBucket bucket = ref BucketAt(end);
            bucket.FrameCount++;
            bucket.TotalFrameTicks += duration;
            bucket.WorstFrameTicks = Math.Max(bucket.WorstFrameTicks, duration);
            if (hitch)
            {
                bucket.Hitches++;
                markers.Append(new CaptureMarker(segment, end, MarkerKind.Hitch, markers.Overwritten + markers.Count,
                    current: LatestContext, frame: frameNumber, start: start, mission: mission));
            }

            bool firstHitch = hitch && Mode == RecordingMode.FreezeOnHitch && !TriggerTicks.HasValue;
            if (firstHitch)
                TrimPrehistory(end);
            // Update timing and hitch totals before testing capacity. Once triggered,
            // protect the retained window even when another raw frame will not fit.
            if (TriggerTicks.HasValue && frames.Full)
            {
                TailFrameDrops++;
                return hitch;
            }
            frames.Append(new FrameRecord(segment, frameNumber, start, end, hitch, mission,
                counters == null ? default : new FrameCounters(counters), owner));
            Measurements.Counters(end, frames.Newest.Counters);
            if (firstHitch)
                SetTrigger(end, CaptureTrigger.Hitch);
            else if (awaitingTriggerFrame)
            {
                awaitingTriggerFrame = false;
                ShortPrehistory = HasShortPrehistory(TriggerTicks!.Value);
            }
            return hitch;
        }

        /// <summary>Trims the retained window and starts a manual tail only once.</summary>
        internal void BeginTail(long ticks)
        {
            if (sealedForWrites || TriggerTicks.HasValue)
                return;
            CheckTime(ticks);
            lastObservation = ticks;
            TrimPrehistory(ticks);
            SetTrigger(ticks, CaptureTrigger.Manual);
        }

        /// <summary>Sets the two-second endpoint, saturating at the last representable tick.</summary>
        private void SetTrigger(long ticks, CaptureTrigger trigger)
        {
            Trigger = trigger;
            TriggerTicks = ticks;
            ulong remaining = Distance(ticks, long.MaxValue);
            ulong tail = 2 * frequency;
            TailEndTicks = tail >= remaining ? long.MaxValue : unchecked(ticks + (long)tail);
            awaitingTriggerFrame = lastFrameEnd < ticks;
            ShortPrehistory = awaitingTriggerFrame || HasShortPrehistory(ticks);
        }

        /// <summary>Checks for ten seconds of uninterrupted retained coverage before the trigger.</summary>
        private bool HasShortPrehistory(long trigger)
        {
            if (frames.Count == 0)
                return true;
            long oldest = Math.Max(continuousSince, frames[0].StartTicks);
            return oldest > trigger || Distance(oldest, trigger) / 10 < frequency;
        }

        /// <summary>Drops frames ending at or before the start of the ten-second prehistory window.</summary>
        private void TrimPrehistory(long trigger)
        {
            // Ends are ordered. Find the first interval overlapping the window without scanning it on a hitch.
            int low = 0;
            int high = frames.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (Distance(frames[middle].EndTicks, trigger) / 10 >= frequency)
                    low = middle + 1;
                else
                    high = middle;
            }
            TrimmedFrames += low;
            frames.DiscardOldest(low);
        }

        /// <summary>Allows the first eligible sample and then at most one per elapsed second across segments.</summary>
        internal bool MemorySampleDue(long ticks) =>
            !sealedForWrites && ticks >= lastObservation && !PastTail(ticks) &&
            (!lastMemoryTick.HasValue || Distance(lastMemoryTick.Value, ticks) >= frequency);

        /// <summary>Records a managed byte count with all other fields unavailable.</summary>
        internal void RecordMemory(long ticks, long? managedUsedBytes) =>
            RecordCounters(ticks, new MemoryCounters(managedUsedBytes.HasValue ? new CounterValue(managedUsedBytes.Value) : default));

        /// <summary>Updates cumulative, phase, and retained memory evidence only at eligible ticks.</summary>
        internal void RecordCounters(long ticks, MemoryCounters counters)
        {
            if (sealedForWrites)
                return;
            CheckTime(ticks);
            if (!MemorySampleDue(ticks))
                return;
            lastMemoryTick = lastObservation = ticks;
            Measurements.Memory(ticks, segment.Number, counters);
            Phases.Memory(ticks, segment.Number, counters);
            memory.Append(new MemorySample(segment, ticks, counters));
            long? managedUsedBytes = counters.GcUsed.Value;
            ref TrendBucket bucket = ref BucketAt(ticks);
            if (managedUsedBytes.HasValue)
            {
                long bytes = managedUsedBytes.Value;
                bucket.MinManagedUsedBytes = Math.Min(bucket.MinManagedUsedBytes ?? bytes, bytes);
                bucket.MaxManagedUsedBytes = Math.Max(bucket.MaxManagedUsedBytes ?? bytes, bytes);
            }
        }

        /// <summary>Reuses or opens the segment-relative minute containing the observation.</summary>
        private ref TrendBucket BucketAt(long ticks)
        {
            ulong minute = Distance(segment.StartTicks, ticks) / frequency / 60;
            if (trends.Count > 0)
            {
                ref TrendBucket latest = ref trends.Newest;
                if (latest.Segment == segment && latest.Minute == minute)
                    return ref latest;
            }
            return ref trends.Append(new TrendBucket { Segment = segment, Minute = minute });
        }

        /// <summary>Excludes observations strictly beyond the protected endpoint.</summary>
        private bool PastTail(long ticks) => ticks > TailEndTicks;

        /// <summary>Rejects observations that move backward on the shared timeline.</summary>
        private void CheckTime(long ticks)
        {
            if (ticks < lastObservation)
                throw new ArgumentOutOfRangeException(nameof(ticks), "Observations must arrive in monotonic order.");
        }

        /// <summary>Computes the full unsigned span between ordered signed tick values.</summary>
        private static ulong Distance(long start, long end) => unchecked((ulong)(end - start));
    }
}
