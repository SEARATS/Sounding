// Sounding · GPU clock replay tests
//
// Purpose
//   Prevent suspect GPU readings from distorting other graphs or disappearing from exports.
// Responsibilities
//   Replay coarse timings and compare warnings, display scales, frozen data, and a Wine control.

using Sounding;
using static WriterFixture;

internal static class GpuClockFixture
{
    private const long Step = 1L << 37;
    private const string Adapter = "D3D12 (fixture adapter)";
    private const string Issue = "unverified_wine_d3d12_clock";

    /// <summary>Checks that the affected clock is flagged while raw evidence and independent timing scales survive.</summary>
    internal static void Run()
    {
        // D3D11 query pair from the Windows control. Rounding the timestamps individually
        // reproduces the Ubuntu timer step without a long frame or a graphics dependency.
        long first = 1_797_139_042_496_185_344;
        long last = 1_797_139_042_512_850_944;
        Check(last - first == 16_665_600 && (long)(float)last - (long)(float)first == Step, "Precision replay.");
        var catalog = new CounterCatalog { GraphicsApi = "Direct3D11" };
        catalog.CheckGpuClock(Adapter);
        Check(catalog.GpuTimingIssue == null, "Matched adapter without Wine.");
        catalog.Compatibility = CounterCatalog.Wine;
        catalog.GraphicsApi = "Vulkan";
        catalog.CheckGpuClock(Adapter);
        Check(catalog.GpuTimingIssue == null, "Matched a different graphics API.");

        var views = new CaptureViews(256) { OverlayVisible = true };
        long now = 0;
        long gpu = 0, main = 8_000_000;
        CounterSet CreateCounters(string adapter)
        {
            var set = new CounterSet();
            set.Catalog.GraphicsApi = "Direct3D11";
            set.Catalog.Compatibility = CounterCatalog.Wine;
            set.Catalog.CheckGpuClock(adapter);
            set.Bind(Metric.Gpu, () => new CounterValue(gpu));
            set.Bind(Metric.MainThread, () => new CounterValue(main));
            set.Bind(Metric.RenderThread, () => new CounterValue(12_000_000));
            return set;
        }
        var counters = CreateCounters(Adapter);
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, Hz, DateTimeOffset.UnixEpoch),
            s => { source = s; s.Counters = counters; });
        void Pulse(long ticks, long duration)
        {
            now += ticks;
            gpu = duration;
            source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        }

        session.StartCapture();
        Pulse(0, 0);
        Pulse(200_000, 0);
        Pulse(325_989, Step);
        Pulse(200_000, 0);
        views.Refresh(session);
        var plot = views.Plot;
        var peaks = plot.Peaks;
        Check(plot.GpuClockUnreliable && peaks.GpuReceivedMs == null && plot.Medians.GpuReceivedMs == null &&
            Enumerable.Range(0, plot.Width).All(x => plot[x].GpuReceivedMs == null), "Unreliable timing reached the graph.");
        Check(peaks.FrameMs == 32.5989 && peaks.MainMs == 8 && peaks.RenderMs == 12 &&
            views.LastSecond.Fps == 3d * Hz / 725_989 && views.LastSecond.Hitches == 0, "Valid timing changed.");
        Check(FramePlot.Y(32.5989, peaks.FrameMs, 58) < 2 &&
            FramePlot.Y(1000d / 60, peaks.FrameMs, 58) == 28.5f, "Frame peak or budget flattened.");
        session.Stop();
        now += Hz;
        views.Refresh(session);
        Check(plot.GpuClockUnreliable && plot.Peaks.GpuReceivedMs == null, "Frozen review lost the clock warning.");
        var root = Scratch();
        try
        {
            var path = Save(session, root);
            var reopened = CaptureReader.Open(path);
            Check(reopened.Manifest.Major == 2 && reopened.Manifest.Minor == 0 && reopened.Manifest.GpuTimingIssue == Issue &&
                !reopened.FinalManifest!.Value.GetRawText().Contains(Adapter), "Missing warning or adapter leaked.");
            Check(reopened.Gpu.Count == 3 && reopened.Gpu[0].Duration.Reason == Missing.Sentinel &&
                reopened.Gpu[1].Duration.Value == Step && reopened.Gpu[1].ReceivedTicks == 525_989 &&
                reopened.Gpu[2].Duration.Reason == Missing.Sentinel && reopened.Selected?.Number == 2,
                "Raw GPU evidence or selection changed.");
        }
        finally { Directory.Delete(root, true); }

        session.Discard(session.Frozen!.LastSegment.CaptureId);
        counters = CreateCounters("Other adapter");
        now += Hz;
        session.StartCapture();
        Pulse(0, 0);
        Pulse(200_000, last - first);
        views.Refresh(session);
        Check(!plot.GpuClockUnreliable && plot.Peaks.GpuReceivedMs == 16.6656, "Another Wine path lost GPU timing.");

        // Even an unexpected outlier on an unflagged device can only scale its own lane.
        main = Step;
        Pulse(200_000, Step);
        now += Hz / 4;
        views.Refresh(session);
        peaks = plot.Peaks;
        Check(peaks.GpuReceivedMs == Step / 1e6 && peaks.MainMs == Step / 1e6 &&
            FramePlot.Y(20, peaks.FrameMs, 58) == 22.8f && FramePlot.Y(12, peaks.RenderMs, 21) == 12.8f,
            "A bad optional reading flattened another graph.");
        Pulse(0, 0); // The 250 ms since the last heartbeat is a genuine long interval.
        now += Hz / 4;
        views.Refresh(session);
        Check(plot.Peaks.FrameMs == 250 && views.LastSecond.Hitches == 1 && FramePlot.Y(250, plot.Peaks.FrameMs, 58) == 0,
            "A genuine long frame was hidden.");
        Console.WriteLine("PASS GPU clock replay, raw export, frozen warning, isolated scales, and Wine control");
    }
}
