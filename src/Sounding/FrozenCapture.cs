using System;
using System.Threading;

namespace Sounding
{
    internal enum CaptureCompletion { Stopped, TailElapsed }

    internal sealed class FrozenCapture
    {
        private readonly CaptureHistory history;

        internal FrozenCapture(CaptureSegment segment, CaptureHistory history, CaptureTimebase timebase, long cutoff, CaptureCompletion completion)
        {
            LastSegment = segment;
            this.history = history;
            Timebase = timebase;
            CutoffTicks = cutoff;
            Completion = completion;
        }

        internal volatile string? PublishedPath;
        internal volatile string? ExportError;
        internal long Hitches => history.Hitches;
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

        internal CaptureExport(FrozenCapture data) => this.data = data;
        internal bool Active => Volatile.Read(ref data) != null;
        internal FrozenCapture Data => Volatile.Read(ref data) ?? throw new ObjectDisposedException(nameof(CaptureExport));
        public void Dispose() => Interlocked.Exchange(ref data, null);
    }
}
