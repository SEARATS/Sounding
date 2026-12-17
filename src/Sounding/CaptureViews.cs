// Sounding · Recording views
//
// Purpose
//   Navigate retained measurements without changing the recording.
// Responsibilities
//   Track selected frames, display ranges, and review state.

using System;

namespace Sounding
{
    [Flags]
    internal enum CaptureView { None = 0, Indicator = 1, Overlay = 2, Panel = 4 }

    // One main-thread model per session. Rebuilt hosts can share it without owning capture buffers.
    internal sealed class CaptureViews
    {
        private readonly CaptureReducer reducer = new CaptureReducer();
        private long? lastRefresh;
        private Guid selectionOwner;
        private long? selectedNumber;

        internal Guid HiddenIndicator { get; set; }
        /// <summary>Shows the recording indicator unless it was hidden for this capture.</summary>
        internal bool ShowIndicator(CaptureSession session) =>
            session.IsSampling && (HiddenIndicator == Guid.Empty || HiddenIndicator != session.CurrentSegment?.CaptureId);

        internal bool OverlayVisible { get; set; }
        internal bool PanelVisible { get; set; }
        internal CaptureState State { get; private set; }
        internal CaptureReducer.Pacing LastSecond { get; private set; }
        internal FramePlot Plot { get; }

        /// <summary>Allocates reusable plot storage for the requested number of horizontal columns.</summary>
        internal CaptureViews(int columns) => Plot = new FramePlot(columns);

        // Returns exactly the views that may publish new content on this tick.
        // Input and painting can continue independently between refreshes.
        /// <summary>Shares a four-per-second refresh limit across views and skips reduction for the indicator alone.</summary>
        internal CaptureView Refresh(CaptureSession session)
        {
            CaptureView visible = ShowIndicator(session) ? CaptureView.Indicator : CaptureView.None;
            if (OverlayVisible) visible |= CaptureView.Overlay;
            if (PanelVisible) visible |= CaptureView.Panel;
            if (visible == CaptureView.None) return CaptureView.None;

            long now = session.Clock.ReadTicks();
            long hz = session.Clock.Frequency;
            long spacing = hz / 4 + (hz % 4 == 0 ? 0 : 1);
            if (lastRefresh.HasValue && unchecked((ulong)(now - lastRefresh.Value)) < (ulong)spacing)
                return CaptureView.None;

            lastRefresh = now;
            State = session.State;
            if (visible == CaptureView.Indicator) return visible;

            var frozen = session.Frozen;
            var history = session.IsSampling ? session.History : null;
            var segment = frozen?.LastSegment ?? (history != null ? session.CurrentSegment : null);
            if (segment == null)
            {
                LastSecond = default;
                Plot.Clear();
                return visible;
            }

            var frames = frozen?.Frames ?? history!.Frames;
            long end = frozen?.CutoffTicks ?? now;
            long? after = end >= long.MinValue + hz ? end - hz : (long?)null;
            LastSecond = reducer.Frames(frames, hz, segment.Number, after, end);
            if (!OverlayVisible) return visible;
            var gpu = frozen?.Gpu ?? history!.Gpu;
            var catalog = frozen?.Catalog ?? history?.Catalog;
            Plot.Update(frames, gpu, segment, end, hz, catalog?.GpuTimingIssue != null);
            return visible;
        }

        // Use the retained frame ID, never a ring slot. A delayed event must name the same capture.
        /// <summary>Selects an existing frame only in the matching frozen capture.</summary>
        internal bool Select(CaptureSession session, Guid captureId, long number)
        {
            var frozen = session.Frozen;
            if (frozen == null || frozen.LastSegment.CaptureId != captureId || Find(frozen, number) == null)
                return false;
            selectionOwner = captureId;
            selectedNumber = number;
            return true;
        }

        /// <summary>Resolves the current selection again or returns null after release or replacement.</summary>
        internal FrameRecord? Selected(CaptureSession session)
        {
            var frozen = session.Frozen;
            if (frozen == null || frozen.LastSegment.CaptureId != selectionOwner || !selectedNumber.HasValue)
                return null;
            return Find(frozen, selectedNumber.Value);
        }

        /// <summary>Drops the frame number without releasing review data.</summary>
        internal void ClearSelection() => selectedNumber = null;

        /// <summary>Looks up the original frame number in the sealed recording.</summary>
        private static FrameRecord? Find(FrozenCapture frozen, long number) => Find(frozen.Frames, number);

        /// <summary>Finds a retained frame by its original number.</summary>
        internal static FrameRecord? Find(IHistoryView<FrameRecord> rows, long number) => FrameLookup.Find(rows, number);
    }

    // Rebuild from the retained intervals at refresh time. Columns hold peaks, so a slow frame
    // cannot be hidden by a later fast frame that lands on the same pixel.
    internal sealed class FramePlot
    {
        internal const int Seconds = 5;
        private readonly Column[] columns;

        internal struct Column
        {
            internal double? FrameMs, MainMs, RenderMs;
            // Receipt time is independent of frame attribution.
            internal double? GpuReceivedMs;
        }

        /// <summary>Allocates one peak column per horizontal pixel and rejects an empty plot.</summary>
        internal FramePlot(int width)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            columns = new Column[width];
        }

        internal int Width => columns.Length;
        internal Column this[int x] => columns[x];
        internal Column Peaks { get; private set; }
        internal Column Medians { get; private set; }
        internal bool GpuClockUnreliable { get; private set; }

        // Each lane has its own scale. The floor keeps the 30/60/120 FPS lines in range.
        /// <summary>Maps milliseconds into the lane's vertical range with room for the budget lines.</summary>
        internal static float Y(double ms, double? lanePeak, int height) =>
            (float)((height - 1) * (1 - ms / Math.Max(1000d / 30, lanePeak ?? 0)));

        /// <summary>Clears previous plot data and the GPU clock warning.</summary>
        internal void Clear()
        {
            Array.Clear(columns, 0, columns.Length);
            Peaks = default;
            Medians = default;
            GpuClockUnreliable = false;
        }

        /// <summary>Rebuilds five seconds of the current segment and omits the GPU lane when its clock is suspect.</summary>
        internal void Update(IHistoryView<FrameRecord> frames, IHistoryView<GpuObservation> gpu,
            CaptureSegment segment, long end, long hz, bool gpuClockUnreliable)
        {
            Clear();
            GpuClockUnreliable = gpuClockUnreliable;
            var framesMs = new Lane(frameScratch);
            var mainMs = new Lane(mainScratch);
            var renderMs = new Lane(renderScratch);
            var gpuMs = new Lane(gpuScratch);
            double scale = columns.Length / ((double)hz * Seconds);
            for (int i = frames.Count - 1; i >= 0; i--)
            {
                var row = frames[i];
                if (row.Segment.Number != segment.Number) break;
                if (row.EndTicks > end || row.EndTicks <= row.StartTicks) continue;
                int x = Pixel(row.EndTicks);
                if (x < 0) break;
                ref var column = ref columns[x];
                double length = unchecked((ulong)(row.EndTicks - row.StartTicks)) * 1000d / hz;
                framesMs.Add(ref column.FrameMs, length);
                mainMs.Add(ref column.MainMs, row.Counters.MainThread.Value / 1_000_000d);
                renderMs.Add(ref column.RenderMs, row.Counters.RenderThread.Value / 1_000_000d);
            }
            for (int i = gpuClockUnreliable ? -1 : gpu.Count - 1; i >= 0; i--)
            {
                var sample = gpu[i];
                if (sample.ReceivedTicks <= segment.StartTicks) break;
                if (sample.ReceivedTicks > end) continue;
                int x = Pixel(sample.ReceivedTicks);
                if (x < 0) break;
                gpuMs.Add(ref columns[x].GpuReceivedMs, sample.Duration.Value / 1_000_000d);
            }
            Column peaks, medians;
            framesMs.Summarize(out peaks.FrameMs, out medians.FrameMs);
            mainMs.Summarize(out peaks.MainMs, out medians.MainMs);
            renderMs.Summarize(out peaks.RenderMs, out medians.RenderMs);
            gpuMs.Summarize(out peaks.GpuReceivedMs, out medians.GpuReceivedMs);
            Peaks = peaks;
            Medians = medians;

            int Pixel(long tick)
            {
                ulong age = unchecked((ulong)(end - tick));
                return age / (ulong)hz >= Seconds ? -1 : columns.Length - 1 - (int)(age * scale);
            }
        }

        // Sort the original samples, never the per-pixel maxima. Scratch is reused across refreshes.
        private readonly double[] frameScratch = new double[CaptureHistory.FrameCapacity];
        private readonly double[] mainScratch = new double[CaptureHistory.FrameCapacity];
        private readonly double[] renderScratch = new double[CaptureHistory.FrameCapacity];
        private readonly double[] gpuScratch = new double[CaptureHistory.GpuCapacity];

        private struct Lane
        {
            private readonly double[] samples;
            private int count;

            /// <summary>Borrows the lane's reusable sample array for one refresh.</summary>
            internal Lane(double[] scratch)
            {
                samples = scratch;
                count = 0;
            }

            /// <summary>Retains each available duration for ranking and the largest for its pixel.</summary>
            internal void Add(ref double? column, double? ms)
            {
                if (!ms.HasValue) return;
                samples[count++] = ms.Value;
                column = Math.Max(column ?? 0, ms.Value);
            }

            /// <summary>Returns the peak and nearest-rank median in milliseconds, or two missing values for an empty lane.</summary>
            internal void Summarize(out double? peak, out double? median)
            {
                if (count == 0)
                {
                    peak = median = null;
                    return;
                }
                Array.Sort(samples, 0, count);
                peak = samples[count - 1];
                median = samples[(count - 1) / 2]; // Same nearest rank as CaptureReducer.Pacing.
            }
        }
    }
}
