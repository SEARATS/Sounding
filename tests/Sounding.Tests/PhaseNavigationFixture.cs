// Sounding · Phase navigation tests
//
// Purpose
//   Detect navigation outside the chosen scope and stale detail rows after selection changes.
// Responsibilities
//   Exercise nesting, ties, absent frames, bookmark jumps, and history rollover.

using Sounding;
using static WriterFixture;

internal static class PhaseNavigationFixture
{
    /// <summary>Checks frame eligibility in nested, empty, and overwritten scopes.</summary>
    internal static void Run()
    {
        Nested();
        EmptyExclusiveScope();
        OverwrittenHistory();
        Console.WriteLine("PASS phase navigation, scope boundaries, earliest ties, bookmark availability, and review retention");
    }

    /// <summary>Exercises inclusive and exclusive navigation, tied durations, and bookmark selection.</summary>
    private static void Nested()
    {
        using var t = new Timeline(Guid.NewGuid());
        string parent = t.Begin("Parent");
        string first = t.BookmarkAfterFrame(10, "First frame");
        t.Frames(198);
        t.Frame(80); // 200, the first of two equally slow exclusive frames.
        t.Frames(99);
        string beforeChild = t.BookmarkAfterFrame(10, "Before child");
        string child = t.Begin("Child");
        t.Frames(49);
        t.Frame(100); // 350, the first of two equally slow inclusive frames.
        t.Frames(49);
        string insideChild = t.BookmarkAfterFrame(10, "Inside child");
        t.Frames(49);
        t.Frame(100); // 450
        t.Frames(150);
        t.End(child);
        string afterChild = t.BookmarkAfterFrame(10, "After child");
        t.Frames(198);
        t.Frame(80); // 800
        t.Frames(200);
        t.End(parent);
        t.Frame(120); // 1,001, outside both phases.
        t.OpenReview();

        t.Click(ViewCommand.SelectPhase, parent);
        Check(t.Review.Phase == 1 && !t.Review.Exclusive, "The parent did not open in Inclusive scope.");
        t.Click(ViewCommand.Latest);
        t.Selected(1000, "Inclusive Latest must stay in the parent");
        Check(!t.Review.CanNext, "Inclusive Next was available at the last frame.");
        t.Click(ViewCommand.Next);
        t.Selected(1000, "Inclusive Next at the last frame");
        t.Click(ViewCommand.Worst);
        t.Selected(350, "Inclusive Slowest must choose the earliest tie");

        t.Jump(first, 1);
        Check(!t.Review.CanPrevious && t.Review.CanNext, "Incorrect navigation availability at the first frame.");
        t.Click(ViewCommand.Previous);
        t.Selected(1, "Inclusive Previous at the first frame");
        t.Jump(beforeChild, 300);
        t.Click(ViewCommand.Next);
        t.Selected(301, "Inclusive Next must enter the child");
        t.Jump(afterChild, 601);
        t.Click(ViewCommand.Previous);
        t.Selected(600, "Inclusive Previous must enter the child");
        t.Jump(insideChild, 400);

        t.Click(ViewCommand.SelectPhase, child);
        t.Click(ViewCommand.Latest);
        t.Selected(600, "The child must have its own boundary");
        Check(t.Review.Phase == 2 && !t.Review.CanNext, "The review did not apply the child selection.");
        t.Click(ViewCommand.SelectPhase, parent);
        t.Click(ViewCommand.Scope);
        Check(t.Review.Phase == 1 && t.Review.Exclusive, "Exclusive did not apply to the selected parent.");
        t.Jump(beforeChild, 300);
        Check(t.Review.CanNext, "Exclusive Next stopped at the excluded child.");
        t.Click(ViewCommand.Next);
        t.Selected(601, "Exclusive Next across the child");
        Check(t.Review.CanPrevious, "Exclusive Previous stopped at the excluded child.");
        t.Click(ViewCommand.Previous);
        t.Selected(300, "Exclusive Previous across the child");
        t.Click(ViewCommand.SelectBookmark, insideChild);
        t.Click(ViewCommand.JumpBookmark);
        t.Selected(300, "Jump on an excluded bookmark must preserve the current frame");

        t.Click(ViewCommand.Latest);
        t.Selected(1000, "Exclusive Latest must stay in the parent");
        Check(!t.Review.CanNext, "Exclusive Next was available at the last frame.");
        t.Click(ViewCommand.Worst);
        t.Selected(200, "Exclusive Slowest must skip the child and choose the earliest tie");
        t.Click(ViewCommand.CaptureTab);
        t.Click(ViewCommand.Panel);
        Check(!t.Panel.Views.PanelVisible, "The panel did not hide.");
        t.Click(ViewCommand.Panel);
        t.Click(ViewCommand.PhasesTab);
        Check(t.Panel.Views.PanelVisible && t.Review.Phase == 1 && t.Review.Exclusive,
            "Switching tabs and reopening lost the selected phase or scope.");
        t.Selected(200, "Reopening must retain the selected frame");
        t.Click(ViewCommand.WholeCapture);
        t.Click(ViewCommand.Latest);
        Check(t.Review.Phase == 0, "Whole Capture did not clear the phase selection.");
        t.Selected(1001, "Whole Capture must include unphased frames");
        Check(t.Session.External && t.Session.Controller == t.Owner && t.Session.State == CaptureState.Frozen,
            "Read-only review changed recording ownership or state.");
    }

    /// <summary>Requires a parent with no eligible exclusive frames to disable frame actions.</summary>
    private static void EmptyExclusiveScope()
    {
        using var t = new Timeline();
        string parent = t.Begin("Parent");
        string child = t.Begin("Child");
        t.Frames(2);
        t.End(child);
        t.End(parent);
        t.OpenReview();

        t.Click(ViewCommand.SelectPhase, parent);
        t.Click(ViewCommand.Latest);
        t.Selected(2, "Inclusive review of a phase entirely covered by its child");
        t.Click(ViewCommand.Scope);
        Check(t.Review.Exclusive && t.Review.Phase == 1, "An empty exclusive interval cleared the scope.");
        t.NoFrames("Empty exclusive scope");
    }

    /// <summary>Checks selection and bookmark behavior when original frames have left the ring.</summary>
    private static void OverwrittenHistory()
    {
        using var t = new Timeline();
        string earliest = t.Begin("Overwritten phase");
        string noFrame = t.Bookmark("Before the first frame");
        string overwritten = t.BookmarkAfterFrame(10, "Overwritten frame");
        t.End(earliest);
        string later = t.Begin("Partially retained phase");
        t.Frame(120); // 2, the cumulative maximum, will roll out of history.
        t.Frame(10); // 3, also overwritten.
        string retained = t.BookmarkAfterFrame(80, "Oldest retained frame");
        t.Frames(CaptureHistory.FrameCapacity - 1);
        t.End(later);
        t.OpenReview();

        var frozen = t.Session.Frozen!;
        var snapshot = frozen.History.Statistics(frozen.CutoffTicks);
        Check(snapshot.Phases[0].Inclusive.Frames == 1 && snapshot.Phases[0].Inclusive.RetainedFrames == 0 &&
            snapshot.Phases[1].Inclusive.Maximum == 120 && frozen.Frames[0].Number == 4,
            "The rollover setup lost cumulative measurements or kept the old raw frames.");
        t.Click(ViewCommand.SelectPhase, later);
        t.Click(ViewCommand.Worst);
        t.Selected(4, "Slowest must use retained frames after the cumulative maximum rolls out");
        Check(!t.Review.CanPrevious && t.Review.CanNext, "The oldest retained frame has incorrect navigation bounds.");
        t.Click(ViewCommand.Previous);
        t.Selected(4, "Previous at the oldest retained frame");
        t.Click(ViewCommand.Latest);
        t.Jump(retained, 4);

        t.Click(ViewCommand.SelectPhase, earliest);
        Check(t.Review.Phase == 1, "The fully overwritten phase was no longer selectable for review.");
        t.NoFrames("Fully overwritten phase");
        t.Click(ViewCommand.WholeCapture);
        t.Click(ViewCommand.Latest);
        foreach (string bookmark in new[] { noFrame, overwritten })
        {
            t.Click(ViewCommand.SelectBookmark, bookmark);
            Check(t.Review.BookmarkId == bookmark && !t.Review.CanJump,
                $"Unavailable bookmark {bookmark} could not remain selected with Jump disabled.");
            t.Click(ViewCommand.JumpBookmark);
            t.Selected(CaptureHistory.FrameCapacity + 3, $"Jump from unavailable bookmark {bookmark}");
        }
    }

    private sealed class Timeline : IDisposable
    {
        private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;
        private long now;
        private readonly StartupSession startup;
        internal readonly CapturePanel Panel = new();
        internal readonly Guid? Owner;
        internal CaptureSession Session => startup.Captures;
        internal PhaseReview Review => Panel.Review;
        private Guid Id => CapturePanel.Identity(Session);

        /// <summary>Starts a deterministic manual or externally owned recording for panel navigation.</summary>
        internal Timeline(Guid? owner = null)
        {
            Owner = owner;
            startup = new StartupSession(() => { }, new SessionClock(() => now, 1000, Epoch),
                reserve: () => new SessionAllocation(1, null));
            if (owner.HasValue) Session.StartControlled(owner.Value, "Controller", null, null, null);
            else Session.StartCapture(RecordingMode.Continuous);
        }

        /// <summary>Opens a named phase and returns its generated ID.</summary>
        internal string Begin(string label) => Phase(PhaseAction.Begin, null, label);
        /// <summary>Closes the specified innermost phase.</summary>
        internal void End(string id) => Phase(PhaseAction.End, id, null);

        /// <summary>Applies an owner-matched phase action and requires an accepted result.</summary>
        private string Phase(PhaseAction action, string? id, string? label)
        {
            DateTimeOffset? requested = Owner.HasValue ? Epoch : null;
            string? error = Session.MarkPhase(Owner, Id, action, id, label, null, null, out var phase, out _,
                requested, requested);
            Check(error == null, $"{action} at tick {now} failed with {error}.");
            return phase.Id;
        }

        /// <summary>Adds one frame of the given duration in test ticks.</summary>
        internal void Frame(int ticks) => Session.History!.RecordFrame(now, now += ticks);

        /// <summary>Advances through a series of ten-tick frames.</summary>
        internal void Frames(int count)
        {
            for (int i = 0; i < count; i++) Frame(10);
        }

        /// <summary>Adds a bookmark through the current owner's input path and returns its reference.</summary>
        internal string Bookmark(string label)
        {
            if (Owner is Guid controller)
            {
                var bookmark = Session.MarkControlled(controller, Id, label, null, null, Epoch, Epoch);
                Check(bookmark.HasValue, $"Could not add controlled bookmark '{label}'.");
                return bookmark!.Value.Reference;
            }
            Check(Session.ManualBookmark(Id, label, null, ""), $"Could not add bookmark '{label}'.");
            return Session.History!.Bookmarks.Newest.Reference;
        }

        /// <summary>Associates a new bookmark with the just-completed synthetic frame.</summary>
        internal string BookmarkAfterFrame(int ticks, string label)
        {
            Frame(ticks);
            return Bookmark(label);
        }

        /// <summary>Stops recording and opens the frozen Phases tab.</summary>
        internal void OpenReview()
        {
            Check(Session.Stop(Owner) && Session.State == CaptureState.Frozen, "Could not freeze the navigation timeline.");
            Click(ViewCommand.Panel);
            Click(ViewCommand.PhasesTab);
        }

        /// <summary>Applies one panel command and advances the clock to refresh the model.</summary>
        internal void Click(ViewCommand command, string? reference = null)
        {
            Panel.Apply(command, Id, startup, StartupGate.Ready, "", reference);
            now += 250;
            Panel.Refresh(Session);
        }

        /// <summary>Requires the selected bookmark to reach the expected frame.</summary>
        internal void Jump(string bookmark, long number)
        {
            Click(ViewCommand.SelectBookmark, bookmark);
            Check(Review.BookmarkId == bookmark && Review.CanJump, $"Bookmark {bookmark} should be available for frame {number}.");
            Click(ViewCommand.JumpBookmark);
            Selected(number, $"Jump to bookmark {bookmark}");
        }

        /// <summary>Checks agreement between review navigation and the frame details view.</summary>
        internal void Selected(long? expected, string action)
        {
            long? frame = Review.SelectedFrame;
            long? details = Panel.Views.Selected(Session)?.Number;
            Check(frame == expected && details == expected,
                $"{action} expected frame {expected?.ToString() ?? "none"}, got review {frame?.ToString() ?? "none"} " +
                $"and details {details?.ToString() ?? "none"}.");
        }

        /// <summary>Verifies that unavailable frame actions leave both selections empty.</summary>
        internal void NoFrames(string action)
        {
            Check(!Review.CanPrevious && !Review.CanNext && !Review.CanJump, $"{action} enabled unavailable navigation.");
            Selected(null, action);
            foreach (var command in new[] { ViewCommand.Previous, ViewCommand.Next, ViewCommand.Worst, ViewCommand.Latest })
            {
                Click(command);
                Selected(null, $"{action} after {command}");
            }
        }

        /// <summary>Releases the timeline and its recorder.</summary>
        public void Dispose() => startup.Dispose();
    }
}
