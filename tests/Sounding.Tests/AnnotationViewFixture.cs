// Sounding · Annotation view fixture
//
// Purpose
//   Exercise saved and in-memory edits across nested investigation phases.
// Responsibilities
//   Distinguish original evidence from annotated labels and added bookmarks.
// Design references
//   Sections 22, 36, and 148.

using Sounding;
using static WriterFixture;

// Frame 3 belongs to a child phase. Its added bookmark must stay selected in
// the parent's Exclusive view, where jumping is forbidden, and become reachable
// again in Inclusive. Frame 1 and the frameless marker stay unavailable in both.
internal static class AnnotationViewFixture
{
    /// <summary>Checks panel navigation or exports the same known measurements for an independent CLI reader.</summary>
    internal static void Run(string? sampleRoot = null)
    {
        long now = 10_000;
        using var startup = new StartupSession(() => { }, new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(1, null));
        var session = startup.Captures;
        if (sampleRoot != null)
        {
            session.InstallationRoot = Directory.CreateDirectory(sampleRoot).FullName;
            session.Format = CaptureFormat.Uncompressed;
        }
        now += 1000;
        session.StartCapture(RecordingMode.Continuous);
        var id = session.CaptureId!.Value;
        var history = session.History!;
        void Frame() => history.RecordFrame(now, now += 10);
        string Begin(string label, string? category = null, string? note = null)
        {
            string? error = session.MarkPhase(null, id, PhaseAction.Begin, null, label, category, note, out var phase, out _);
            Check(error == null, $"Could not open annotation fixture phase '{label}': {error}.");
            return phase.Id;
        }
        void End(string phase, string? note = null) =>
            Check(session.MarkPhase(null, id, PhaseAction.End, phase, null, null, note, out _, out _) == null,
                $"Could not close annotation fixture phase {phase}.");

        long beforeFirst = now;
        Frame(); // 1 is outside the parent and will roll out of the raw history.
        long oldestTicks = now;
        Check(session.ManualBookmark(id, "Recorded mark", "Recorded mark category", "Recorded mark note"),
            "Could not add the recorded bookmark.");
        string parent = Begin("Recorded parent", "Recorded phase category", "Recorded opening");
        Frame(); // 2 belongs to the parent.
        string child = Begin("Recorded child");
        Frame(); // 3 belongs to the child and is eligible only in the parent's Inclusive scope.
        long childTicks = now;
        End(child);
        Frame(); // 4 is the latest frame in the parent.
        End(parent, "Recorded closing");
        for (int i = 0; i < CaptureHistory.FrameCapacity - 3; i++) Frame();

        Check(session.Stop() && session.State == CaptureState.Frozen, "Could not freeze the annotation fixture capture.");
        var frozen = session.Frozen!;
        var book = frozen.Annotations;
        var originalMark = frozen.Bookmarks[0];
        var originalOpen = frozen.History.Phases[0].Start.Marker;
        var originalClose = frozen.History.Phases[0].End;
        int recordedMarks = frozen.Bookmarks.Count;
        Check(!book.Dirty && parent == "P0001" && originalMark.Reference == "M0001" && frozen.Frames[0].Number == 2,
            "Annotation fixture must start clean and retain every frame except frame 1.");

        var review = new PhaseReview();
        var views = new CaptureViews(256);
        void Refresh() => review.Refresh(session, views, showStatistics: true);
        Refresh();
        Check(!review.Annotated && review.Choose(ViewCommand.SelectPhase, parent) &&
            review.Choose(ViewCommand.SelectBookmark, originalMark.Reference), "Original review failed to select recorded evidence.");
        Refresh();
        string originalName = ReviewText.Name(review);
        string originalDetails = ReviewText.Details(review);
        string originalBookmark = ReviewText.Bookmark(review);
        string originalMeasurements = ReviewText.Measurements(review, 60);

        book.Set(parent, "label", "Révision 航海");
        book.Set(parent, "category", "Edited phase category");
        book.Set(parent, "note", "Edited opening");
        book.Set(parent, "closing", "Edited closing");
        book.Set(originalMark.Reference, "label", "Repère Δ");
        book.Set(originalMark.Reference, "category", "Edited mark category");
        book.Set(originalMark.Reference, "note", "Edited mark note");
        book.Set("", "note", "Notes d’enquête");
        string retained = book.Add(3, childTicks, "Retrospective anchor", "Review", "Associated with the child frame");
        string overwritten = book.Add(1, oldestTicks, "Overwritten anchor", "Review", "Associated with the oldest frame");
        string noFrame = book.Add(null, beforeFirst, "Unassociated anchor", "Review", "No frame association");
        Check(book.Dirty && book.Get("", "note") == "Notes d’enquête" && retained == "A0001" &&
            overwritten == "A0002" && noFrame == "A0003", "Drafts must retain Unicode and assign independent bookmark IDs.");

        if (sampleRoot != null)
        {
            string directory = Save(session, sampleRoot, selection: null);
            if (book.Dirty) book.Save(directory);
            Console.WriteLine(directory);
            return;
        }

        // Edits stay in memory without changing the Original presentation or its selectable bookmarks.
        Refresh();
        Check(ReviewText.Name(review) == originalName && ReviewText.Details(review) == originalDetails &&
            ReviewText.Bookmark(review) == originalBookmark && !review.Choose(ViewCommand.SelectBookmark, retained),
            "Original review displayed annotation drafts.");

        review.Annotated = true;
        Refresh();
        string details = ReviewText.Details(review);
        string bookmark = ReviewText.Bookmark(review);
        Check(ReviewText.Name(review).Contains("Révision 航海") && details.Contains("Révision 航海") &&
            details.Contains("Edited phase category") && details.Contains("Edited opening") && details.Contains("Edited closing") &&
            bookmark.Contains("Repère Δ") && bookmark.Contains("Edited mark category") && bookmark.Contains("Edited mark note"),
            "Annotated phase and bookmark descriptions must appear after a Frozen refresh.");
        book.Set(parent, "label", null);
        Refresh();
        details = ReviewText.Details(review);
        Check(book.Get(parent, "label") == null && ReviewText.Name(review) == originalName &&
            details.Contains("Edited phase category") && details.Contains("Edited opening") && details.Contains("Edited closing") &&
            ReviewText.Bookmark(review) == bookmark && book.Dirty, "Restoring the label lost an unrelated draft edit.");

        Check(review.Choose(ViewCommand.Scope), "Could not select the parent's Exclusive scope.");
        Refresh();
        Check(review.Exclusive && review.Choose(ViewCommand.SelectBookmark, retained) &&
            review.Mark is { Frame: 3 } anchor && anchor.Ticks == childTicks &&
            anchor.Elapsed == (childTicks - frozen.StartTicks) / (double)review.Frequency &&
            ReviewText.Bookmark(review).Contains("Associated with the child frame") &&
            review.JumpIssue?.Contains("Outside this scope") == true &&
            !review.Choose(ViewCommand.JumpBookmark) && review.SelectedFrame == 4,
            "The retrospective bookmark lost its association or escaped the Exclusive scope.");
        Check(review.Choose(ViewCommand.Scope), "Could not return to the parent's Inclusive scope.");
        Refresh();
        Check(review.CanJump && review.Choose(ViewCommand.JumpBookmark, retained), "The retained retrospective bookmark is not navigable.");
        Refresh();
        Check(review.SelectedFrame == 3 && views.Selected(session)?.Number == 3,
            "The jump did not select frame 3 in both review and frame details.");

        Check(review.Choose(ViewCommand.SelectBookmark, overwritten) && review.Mark is { Frame: 1 } oldAnchor &&
            oldAnchor.Ticks == oldestTicks && review.JumpIssue?.Contains("no longer retained") == true &&
            !review.Choose(ViewCommand.JumpBookmark) && review.SelectedFrame == 3,
            "The overwritten bookmark must retain its association and leave the selected frame intact.");
        Check(review.Choose(ViewCommand.SelectBookmark, noFrame) && review.Mark is { Frame: null } looseAnchor &&
            looseAnchor.Ticks == beforeFirst && review.JumpIssue?.Contains("No frame was recorded") == true &&
            !review.Choose(ViewCommand.JumpBookmark) && review.SelectedFrame == 3,
            "The bookmark without a frame must stay visible with Jump disabled.");

        review.Annotated = false;
        Refresh();
        Check(!review.Choose(ViewCommand.SelectBookmark, noFrame) && review.Choose(ViewCommand.SelectBookmark, originalMark.Reference) &&
            ReviewText.Name(review) == originalName && ReviewText.Details(review) == originalDetails &&
            ReviewText.Bookmark(review) == originalBookmark && ReviewText.Measurements(review, 60) == originalMeasurements &&
            review.Phase == 1 && !review.Exclusive && review.SelectedFrame == 3,
            "Returning to Original changed the selection, phase details, or recorded measurements.");
        Check(frozen.Bookmarks.Count == recordedMarks && frozen.Bookmarks[0].Equals(originalMark) &&
            frozen.History.Phases[0].Start.Marker.Equals(originalOpen) && frozen.History.Phases[0].End.Equals(originalClose) &&
            frozen.History.Phases[0].State == PhaseState.Completed && session.State == CaptureState.Frozen,
            "Annotations changed recorded evidence or the recorder state.");
        Console.WriteLine("PASS Frozen annotation views, Unicode edits, individual restoration, and retrospective bookmark navigation");
    }
}
