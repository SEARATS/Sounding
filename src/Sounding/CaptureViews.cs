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

        internal bool OverlayVisible { get; set; }
        internal bool PanelVisible { get; set; }
        internal CaptureState State { get; private set; }
        internal CaptureReducer.Pacing LastSecond { get; private set; }
        internal FramePlot Plot { get; }

        internal CaptureViews(int columns) => Plot = new FramePlot(columns);

        // Returns exactly the views that may publish new content on this tick.
        // Input and painting can continue independently between refreshes.
        internal CaptureView Refresh(CaptureSession session)
        {
            CaptureView visible = session.IsSampling ? CaptureView.Indicator : CaptureView.None;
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
            var gpu = frozen?.Gpu ?? history!.Gpu;
            long end = frozen?.CutoffTicks ?? now;
            long? after = end >= long.MinValue + hz ? end - hz : (long?)null;
            LastSecond = reducer.Frames(frames, hz, segment.Number, after, end);
            Plot.Update(frames, gpu, segment, end, hz);
            return visible;
        }

        // Use the retained frame ID, never a ring slot. A delayed event must name the same capture.
        internal bool Select(CaptureSession session, Guid captureId, long number)
        {
            var frozen = session.Frozen;
            if (frozen == null || frozen.LastSegment.CaptureId != captureId || Find(frozen, number) == null)
                return false;
            selectionOwner = captureId;
            selectedNumber = number;
            return true;
        }

        internal FrameRecord? Selected(CaptureSession session)
        {
            var frozen = session.Frozen;
            if (frozen == null || frozen.LastSegment.CaptureId != selectionOwner || !selectedNumber.HasValue)
                return null;
            return Find(frozen, selectedNumber.Value);
        }

        private static FrameRecord? Find(FrozenCapture frozen, long number)
        {
            var rows = frozen.Frames;
            int left = 0, right = rows.Count - 1;
            while (left <= right)
            {
                int middle = left + (right - left) / 2;
                var frame = rows[middle];
                if (frame.Number == number) return frame;
                if (frame.Number < number) left = middle + 1;
                else right = middle - 1;
            }
            return null;
        }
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

        internal FramePlot(int width)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            columns = new Column[width];
        }

        internal int Width => columns.Length;
        internal Column this[int x] => columns[x];
        internal void Clear() => Array.Clear(columns, 0, columns.Length);

        internal void Update(IHistoryView<FrameRecord> frames, IHistoryView<GpuObservation> gpu,
            CaptureSegment segment, long end, long hz)
        {
            Clear();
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
                column.FrameMs = Math.Max(column.FrameMs ?? 0, length);
                Peak(ref column.MainMs, row.Counters.MainThread);
                Peak(ref column.RenderMs, row.Counters.RenderThread);
            }
            for (int i = gpu.Count - 1; i >= 0; i--)
            {
                var sample = gpu[i];
                if (sample.ReceivedTicks <= segment.StartTicks) break;
                if (sample.ReceivedTicks > end) continue;
                int x = Pixel(sample.ReceivedTicks);
                if (x < 0) break;
                Peak(ref columns[x].GpuReceivedMs, sample.Duration);
            }

            int Pixel(long tick)
            {
                ulong age = unchecked((ulong)(end - tick));
                return age / (ulong)hz >= Seconds ? -1 : columns.Length - 1 - (int)(age * scale);
            }
        }

        private static void Peak(ref double? peak, CounterValue value)
        {
            if (value.Value is long ns) peak = Math.Max(peak ?? 0, ns / 1_000_000d);
        }
    }
}
