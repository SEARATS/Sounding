// Sounding · Phase review tests
//
// Purpose
//   Detect lost selections or unintended recording mutations during read-only browsing.
// Responsibilities
//   Exercise paging, collapse, budgets, and the active-phase overlay at the supported limits.

using System.Diagnostics;
using Sounding;
using static WriterFixture;

internal static class PhaseReviewFixture
{
    /// <summary>Checks deep and full trees, bookmark capacity, display choices, and externally owned review.</summary>
    internal static void Run()
    {
        long now = 0;
        Guid owner = Guid.NewGuid();
        using var startup = new StartupSession(() => { }, new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(1, null));
        var session = startup.Captures;
        session.StartControlled(owner, "Observer", null, null, null);
        var id = session.CaptureId!.Value;
        var history = session.History!;
        var panel = new CapturePanel();
        var review = panel.Review;
        void Click(ViewCommand action, string? reference = null) =>
            panel.Apply(action, id, startup, StartupGate.Ready, "", reference);
        void Paint()
        {
            now += 250;
            Check(panel.Refresh(session).HasFlag(CaptureView.Panel), "Content refresh missing.");
        }
        void Phase(PhaseAction action)
        {
            bool begin = action == PhaseAction.Begin;
            string? error = session.MarkPhase(owner, id, action, begin ? null : history.Phases.Active!.Start.Id,
                begin ? "Repeated" : null, begin ? "Load" : null, begin ? "Opened" : "Closed", out _, out _,
                DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
            Check(error == null, $"Phase operation failed with {error}.");
        }

        Click(ViewCommand.Panel);
        Paint();
        Click(ViewCommand.PhasesTab);
        Click(ViewCommand.ReviewPage);
        Click(ViewCommand.Overlay);
        Phase(PhaseAction.Begin);
        Paint();
        Check(!panel.ShowActive && panel.OverlayPhase == null && panel.Budget == 60, "Display defaults changed.");
        Click(ViewCommand.ShowActive);
        Paint();
        Check(panel.OverlayPhase?.Id == "P0001" && panel.PhaseSeconds == 0.5, "Missing elapsed time.");
        Phase(PhaseAction.Begin);
        Paint();
        Check(panel.OverlayPhase is { Id: "P0002", Depth: 2, Marker.Label: "Repeated" }, "Missing nested overlay.");
        Phase(PhaseAction.End);
        Paint();
        Check(panel.OverlayPhase?.Id == "P0001", "Closing a child lost the parent.");
        Phase(PhaseAction.End);
        Paint();
        Check(panel.OverlayPhase == null && panel.ShowActive, "Overlay details survived the last phase.");

        for (int i = 2; i < 248; i++)
        {
            Phase(PhaseAction.Begin);
            Phase(PhaseAction.End);
        }
        for (int i = 0; i < 8; i++) Phase(PhaseAction.Begin);
        for (int i = 0; i < CaptureHistory.FrameCapacity; i++)
            history.RecordFrame(now, now += 10);
        for (int i = 0; i < 10; i++)
            session.MarkControlled(owner, id, "Extra", null, null, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        Paint();
        Check(review.VisibleCount == 256 && history.Bookmarks.Count == 512 && panel.OverlayPhase?.Depth == 8,
            "The review did not reach capacity.");
        Click(ViewCommand.SelectPhase, "P0002");
        Paint();
        Click(ViewCommand.Expand, "P0001");
        Paint();
        Check(review.VisibleCount == 255 && review.At(1)?.Start.Id == "P0003" &&
            review.Phase == 2 && ReviewText.Details(review).Contains("Closed") &&
            ReviewText.Details(review).Contains("Opened"), "Collapse changed the independent selection or its notes.");
        Click(ViewCommand.Expand, "P0001");
        while (review.Offset + PhaseReview.PageSize < review.VisibleCount) Click(ViewCommand.LaterPhases);
        Check(review.At(review.Offset)?.Start.Id == "P0256", "Last page inaccessible.");
        Click(ViewCommand.Branch1, "P0249");
        Check(review.VisibleCount == 249 && review.Offset == 245, "Closing seven levels left a blank page.");
        Click(ViewCommand.Expand, "P0249");
        Click(ViewCommand.Row1, "P0249");
        Paint();
        foreach (int budget in new[] { 120, 30, 60 })
        {
            Click(ViewCommand.Budget);
            Paint();
            Check(panel.Budget == budget && ReviewText.Measurements(review, budget).Contains($"over {budget} FPS") &&
                review.Statistics is { Frames: 4096, Above30: 0, Above60: 0, Above120: 4096 },
                $"Budget {panel.Budget} changed counts. {ReviewText.Measurements(review, budget)}");
        }
        Check(session.External && session.Controller == owner && session.State == CaptureState.Armed &&
            review.Current?.Start.Number == 249 && review.Current?.State == "Active", "Inspection changed ownership.");

        for (int i = 0; i < 2; i++)
        {
            Click(ViewCommand.Overlay);
            bool overlay = panel.Views.OverlayVisible;
            for (int j = 0; j < 100; j++) Paint();
            int refreshes = 0;
            long start = Stopwatch.GetTimestamp();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int tick = 0; tick < 100_000; tick++)
            {
                now++;
                var due = panel.Refresh(session);
                if (due == CaptureView.None) continue;
                refreshes++;
                if (((due & CaptureView.Overlay) != 0) != overlay || (due & CaptureView.Panel) == 0)
                    throw new Exception("Views refreshed independently.");
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            double mean = Stopwatch.GetElapsedTime(start).TotalMicroseconds / refreshes;
            Check(refreshes == 400 && allocated == 0, $"Shared refreshes {refreshes}, bytes {allocated}.");
            start = Stopwatch.GetTimestamp();
            bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int j = 0; j < refreshes; j++)
            {
                _ = ReviewText.Measurements(review, panel.Budget);
                _ = ReviewText.Memory(review);
                _ = ReviewText.Details(review);
                _ = ReviewText.Bookmark(review);
            }
            long formatting = (GC.GetAllocatedBytesForCurrentThread() - bytes) / refreshes;
            double labels = Stopwatch.GetElapsedTime(start).TotalMicroseconds / refreshes;
            Console.WriteLine($"  Overlay {overlay}, {refreshes} shared refreshes, {mean:0.0} us/refresh, " +
                $"{allocated} managed bytes, review labels {labels:0.0} us and {formatting} B/refresh.");
        }
        session.Stop(owner);
        Paint();
        Check(panel.OverlayPhase == null && review.Current?.State == "Truncated" && review.Phase == 249,
            "Stop did not refresh the selected phase and hide the overlay details.");
        Console.WriteLine("PASS 256 phases, eight levels, 512 bookmarks, paging, collapse, external review, budgets, and overlay");
    }
}
