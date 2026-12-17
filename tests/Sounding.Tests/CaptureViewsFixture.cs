// Sounding · View model tests
//
// Purpose
//   Detect repeated sampling work, misrepresented plot values, and retained histories after release.
// Responsibilities
//   Drive timed refreshes and compare graph reductions, selection, and export across re-arming.

using System.Runtime.CompilerServices;
using Sounding;
using static WriterFixture;

internal static class CaptureViewsFixture
{
    /// <summary>Checks shared refresh timing, segment changes, frozen selection, and independent plot values.</summary>
    internal static void Run()
    {
        long now = 0;
        int clocks = 0;
        var clock = new SessionClock(() => { clocks++; return now; }, 1000, DateTimeOffset.UnixEpoch);
        CaptureSampling source = null!;
        var counters = new CounterSet();
        counters.Bind(Metric.MainThread, () => new CounterValue(now == 70 ? 8_000_000 : 0));
        counters.Bind(Metric.Gpu, () => new CounterValue(now == 80 ? 3_000_000 : 0));
        using var session = new CaptureSession(clock, s => { source = s; s.Counters = counters; });
        var views = new CaptureViews(10);
        for (int i = 0; i < 10_000; i++) Check(views.Refresh(session) == CaptureView.None, "Hidden refresh.");
        Check(clocks == 1, "Hidden idle views polled the clock.");

        session.StartCapture();
        views.PanelVisible = views.OverlayVisible = true;
        const CaptureView all = CaptureView.Indicator | CaptureView.Overlay | CaptureView.Panel;
        int refreshes = 0;
        for (now = 0; now < 1000; now++)
        {
            if (now == 0 || now == 10 || now >= 70 && now % 10 == 0)
                source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
            var refreshed = views.Refresh(session);
            Check(refreshed == (now % 250 == 0 ? all : CaptureView.None), "Independent refresh budgets.");
            if (refreshed != CaptureView.None) refreshes++;
            if (now != 250) continue;
            var peak = views.Plot[9];
            Check(views.LastSecond.Count == 20 && views.LastSecond.Fps == 80 &&
                peak.FrameMs == 60 && peak.MainMs == 8 && peak.GpuReceivedMs == 3 && peak.RenderMs == null &&
                views.Plot.Medians.FrameMs == 10 && views.Plot.Medians.MainMs == 0 &&
                views.Plot.Medians.GpuReceivedMs == 3 && views.Plot.Medians.RenderMs == null,
                "Lost a hitch between refreshes or fabricated a missing value.");
        }
        Check(refreshes == 4 && session.State == CaptureState.Tail, "Incorrect refresh count or capture state.");
        views.OverlayVisible = views.PanelVisible = false;
        int count = session.History!.Frames.Count;
        source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        Check(views.Refresh(session) == CaptureView.Indicator && session.History.Frames.Count == count + 1,
            "Hiding the views interrupted sampling or hid the recording indicator.");
        views.OverlayVisible = true;
        Check(views.Refresh(session) == CaptureView.None, "Reopening bypassed throttling.");
        now = 1250;
        source.Heartbeat(FrameBoundary.UpdateFallback, false);
        Check(views.Refresh(session) == (CaptureView.Overlay | CaptureView.Indicator) &&
            views.LastSecond.Fps == null && views.Plot[9].FrameMs == null && views.Plot[9].GpuReceivedMs == null &&
            views.Plot.Medians.FrameMs == null && views.Plot.Medians.GpuReceivedMs == null,
            "A segment switch reused old observations.");
        now = 1270;
        source.Heartbeat(FrameBoundary.UpdateFallback, false);
        now = 1500;
        views.Refresh(session);
        Check(views.LastSecond.Count == 1 && views.LastSecond.Fps == 50 && views.Plot[9].FrameMs == 20 &&
            views.Plot[9].MainMs == 0 && views.Plot[9].GpuReceivedMs == null, "Segment, zero, or sentinel mismatch.");

        session.Stop();
        now += 20_000;
        views.Refresh(session);
        Check(views.State == CaptureState.Frozen && views.LastSecond.Fps == 50, "Frozen window drifted.");
        CheckMedianWindow();
        CheckRefreshCost();
        CheckLifetime();
        Console.WriteLine("PASS capture views: 4 shared refreshes, zero warmed bytes, five-second medians, 60 ms peak, 80 FPS, fallback gap, 50 FPS, frozen selection, and released histories");
    }

    /// <summary>Compares the five-second median with raw observations even when several share a column.</summary>
    private static void CheckMedianWindow()
    {
        long now = 0;
        var counters = new CounterSet();
        counters.Bind(Metric.RenderThread, () => new CounterValue(now * 1000));
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            s => { source = s; s.Counters = counters; });
        var views = new CaptureViews(1) { OverlayVisible = true };
        session.StartCapture();
        // At t=5100 the 40 ms interval is exactly on the excluded edge. Four samples share one pixel.
        source.SampleFrame(60, now = 100);
        source.SampleFrame(100, now = 110);
        source.SampleFrame(110, now = 115);
        source.SampleFrame(115, now = 130);
        source.SampleFrame(5080, now = 5100);
        views.Refresh(session);
        Check(views.LastSecond.Count == 1 && views.LastSecond.Fps == 50 &&
            views.Plot.Peaks.FrameMs == 20 && views.Plot.Medians.FrameMs == 10 &&
            views.Plot.Medians.RenderMs == 0.115 && views.Plot.Peaks.RenderMs == 5.1,
            "Expected nearest rank over five seconds of samples, independent of FPS and pixel peaks.");
        session.Stop();
        now += 6000;
        views.Refresh(session);
        Check(views.Plot.Medians.FrameMs == 10, "The frozen median drifted.");
    }

    /// <summary>Counts warmed content updates and checks for managed allocations between them.</summary>
    private static void CheckRefreshCost()
    {
        long now = 0;
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, 1001, DateTimeOffset.UnixEpoch), s => source = s);
        var views = new CaptureViews(240) { OverlayVisible = true, PanelVisible = true };
        session.StartCapture();
        for (int i = 0; i < 4096; i++) source.SampleFrame(now, now += 10);
        views.Refresh(session);
        now += 250;
        Check(views.Refresh(session) == CaptureView.None, "Rounded the refresh spacing down.");
        now++;
        Check(views.Refresh(session) != CaptureView.None && views.LastSecond.Count == 75 &&
            views.Plot[239].FrameMs == null, "Past-second edge or empty graph column.");
        session.Stop();
        // The same retained rows are reduced on every refresh, even as the live clock advances.
        for (int i = 0; i < 16; i++) { now += 251; views.Refresh(session); }
        int updates = 0;
        long before = AllocationCheck.Begin();
        for (int i = 0; i < 10_000; i++)
        {
            now++;
            if (views.Refresh(session) != CaptureView.None) updates++;
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(updates == 39 && bytes == 0, $"Expected 39 content updates with zero bytes, got {updates} and {bytes}.");
    }

    /// <summary>Verifies that a surviving view model cannot keep released histories alive.</summary>
    private static void CheckLifetime()
    {
        var views = new CaptureViews(120) { PanelVisible = true };
        using var session = Recording();
        var weak = ExportAndRearm(session, views);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Check(!weak.Any(reference => reference.IsAlive) && session.IsSampling && views.Selected(session) == null,
            "An old selection or history survived Finish and re-arm.");
        GC.KeepAlive(views);
        GC.KeepAlive(session);
    }

    /// <summary>Exports the selected frame and re-arms outside the caller's garbage collection scope.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] ExportAndRearm(CaptureSession session, CaptureViews views)
    {
        var data = session.Frozen!;
        Guid id = data.LastSegment.CaptureId;
        var histories = new[] { new WeakReference(data.Frames), new WeakReference(data.Memory),
            new WeakReference(data.Trends), new WeakReference(data.Markers), new WeakReference(data.Gpu) };
        views.Refresh(session);
        Check(views.Select(session, id, 2) && !views.Select(session, id, 99), "Selection bounds.");
        var root = Scratch();
        try
        {
            WaitCallback? run = null;
            var writer = new CaptureWriter(enqueue: work => { run = work; return true; });
            var pending = writer.ExportAsync(session, id, root, Label, views.Selected(session)?.Number);
            views.PanelVisible = false;
            Check(views.Refresh(session) == CaptureView.None && !session.Finish(id), "Closed view released a writer.");
            views.PanelVisible = true;
            Check(views.Selected(session)?.Number == 2 && session.State == CaptureState.Writing,
                "Reopened review lost its selection.");
            run!(null);
            var reopened = CaptureReader.Open(pending.GetAwaiter().GetResult());
            Check(reopened.Selected?.Number == 2 && session.Finish(id), "Exported selection or Finish failed.");
            session.StartCapture();
            Check(!views.Select(session, id, 2), "Stale selection reached the new capture.");
            return histories;
        }
        finally { Directory.Delete(root, true); }
    }
}
