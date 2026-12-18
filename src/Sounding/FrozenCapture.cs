// Sounding · Frozen recordings
//
// Purpose
//   Keep recorded measurements stable during review and export.
// Responsibilities
//   Retain the capture state, completion evidence, and annotations after recording.

using System;
using System.Collections.Generic;
using System.Threading;

namespace Sounding
{
    internal sealed class FrozenCapture
    {
        private readonly CaptureHistory history;

        /// <summary>Pairs sealed measurements and the original cutoff with a separate, initially empty annotation draft.</summary>
        internal FrozenCapture(CaptureSegment segment, CaptureHistory history, CaptureTimebase timebase, long cutoff, CaptureCompletion completion)
        {
            LastSegment = segment;
            this.history = history;
            Timebase = timebase;
            CutoffTicks = cutoff;
            Completion = completion;
            Annotations = new AnnotationBook(segment.SessionId, segment.CaptureId, segment.CaptureRef ?? "");
        }

        internal AnnotationBook Annotations { get; }
        internal System.Threading.Tasks.Task? AnnotationWrite { get; set; }
        internal CaptureHistory History => history;
        internal MethodHistory? Methods => history.Methods;
        internal InvocationTrace? Invocations { get; set; }
        internal (int Revision, bool Limited, IReadOnlyList<BroadCoverageRow> Rows)? BroadCoverage { get; set; }
        internal CheckpointMeasurements Measurements => history.Measurements;
        internal Guid? Controller { get; set; }
        internal string? ControllerName { get; set; }
        internal CaptureSession.Transfer? Takeover { get; set; }
        internal CheckpointSchedule? Checkpoints { get; set; }
        internal CheckpointDestination? Destination { get; set; }
        internal CaptureFormat Format { get; set; }
        internal volatile string? PublishedPath;
        internal volatile string? ExportError;
        internal int? ExportNative;
        internal System.Threading.Tasks.Task<OutcomeWarning?>? FailureEvidence;
        internal long Hitches => history.Hitches;
        internal RecordingMode Mode => history.Mode;
        internal ScenarioContext InitialContext => history.InitialContext;
        internal ScenarioContext LatestContext => history.LatestContext;
        internal long Transitions => history.Transitions;
        internal long TotalFrames => history.TotalFrames;
        internal ulong TotalTicks => history.TotalTicks;
        internal ulong WorstTicks => history.WorstTicks;
        internal long AboveBudget => history.AboveBudget;
        internal long TrimmedFrames => history.TrimmedFrames;
        internal IHistoryView<CaptureMarker> Automatic => history.Automatic;
        internal string? SessionName => history.SessionName;
        internal string? CaptureName => history.CaptureName;
        internal string? Scenario => history.Scenario;
        internal IHistoryView<Bookmark> Bookmarks => history.Bookmarks;
        internal CaptureSegment LastSegment { get; }
        internal CaptureTimebase Timebase { get; }
        internal long StartTicks => history.StartTicks;
        internal long CutoffTicks { get; }
        internal CaptureCompletion Completion { get; }
        internal CounterCatalog? Catalog => history.Catalog;
        internal IHistoryView<GpuObservation> Gpu => history.Gpu;
        internal string? ScriptsHash => history.ScriptsHash;
        internal CaptureTrigger? Trigger => history.Trigger;
        internal long? TriggerTicks => history.TriggerTicks;
        internal bool ShortPrehistory => history.ShortPrehistory;
        internal long TailFrameDrops => history.TailFrameDrops;
        internal IHistoryView<CaptureMarker> Markers => history.Markers;
        internal IHistoryView<FrameRecord> Frames => history.Frames;
        internal IHistoryView<MemorySample> Memory => history.Memory;
        internal IHistoryView<TrendBucket> Trends => history.Trends;
    }

    // The writer returns its own reference on success or failure, including after plugin unload.
    internal sealed class CaptureExport : IDisposable
    {
        private FrozenCapture? data;

        /// <summary>Holds the frozen data independently of the recorder until the export attempt ends.</summary>
        internal CaptureExport(FrozenCapture data) => this.data = data;
        internal bool Active => Volatile.Read(ref data) != null;
        internal FrozenCapture Data => Volatile.Read(ref data) ?? throw new ObjectDisposedException(nameof(CaptureExport));
        /// <summary>Atomically drops the writer's reference, including on failure or repeated disposal.</summary>
        public void Dispose() => Interlocked.Exchange(ref data, null);
    }
}
