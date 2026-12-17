// Sounding · Manual investigation tests
//
// Purpose
//   Detect invalid shortcuts, lost prepared fields, and changes made under external ownership.
// Responsibilities
//   Exercise manual phase commands, capacity limits, chord conflicts, and confirmed takeover.

using Sounding;
using static WriterFixture;

internal static class InvestigationControlsFixture
{
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    /// <summary>Runs manual input and ownership tests against the panel model.</summary>
    internal static void Run()
    {
        ManualControls();
        PhaseLimits();
        ShortcutInput();
        Ownership();
        Console.WriteLine("PASS investigation tabs, manual phases, capacity, shortcut guards, and confirmed takeover");
    }

    /// <summary>Checks prepared text and phase or bookmark actions across view changes.</summary>
    private static void ManualControls()
    {
        long now = 0;
        using var startup = new StartupSession(() => { }, new SessionClock(() => now, 1000, Epoch),
            reserve: () => new SessionAllocation(1, null));
        var session = startup.Captures;
        var panel = new CapturePanel();
        void Click(ViewCommand command) =>
            panel.Apply(command, CapturePanel.Identity(session), startup, StartupGate.Ready, "");

        session.StartCapture(RecordingMode.Continuous);
        var history = session.History!;
        var phases = history.Phases;
        Click(ViewCommand.Panel);
        Click(ViewCommand.PhasesTab);
        Check(panel.PhasesTab, "Phases did not open.");
        panel.PhaseCategory = "Camera";
        panel.PhaseNote = "Opening the parent";
        Click(ViewCommand.BeginPhase);
        Check(phases.Count == 0 && history.Bookmarks.Count == 0 && panel.PhaseNote == "Opening the parent",
            "A blank button label started a phase or cleared the draft.");

        panel.PhaseLabel = "Observation";
        now = 100;
        panel.Apply(ViewCommand.BeginPhase, Guid.Empty, startup, StartupGate.Ready, "");
        Check(phases.Count == 0 && panel.PhaseLabel == "Observation", "A stale Begin reached the capture.");
        Click(ViewCommand.BeginPhase);
        var parent = phases[0];
        Check(parent.Start.Id == "P0001" && parent.Start.ParentId == null && parent.Start.Depth == 1 &&
            parent.Start.Marker.Label == "Observation" && parent.Start.Marker.Category == "Camera" &&
            parent.Start.Marker.Note == "Opening the parent" && parent.Start.Marker.Ticks == 100 &&
            parent.Start.Marker.Origin == "manual", "The root phase lost its prepared input or recorder timestamp.");
        Check(panel.PhaseLabel == "" && panel.PhaseNote == "" && panel.PhaseCategory == "Camera",
            "Successful Begin failed to clear label and note or retain category.");

        panel.PhaseLabel = "Observation";
        panel.PhaseNote = "Opening the child";
        now = 125;
        Click(ViewCommand.BeginPhase);
        var child = phases[1];
        Check(phases.Active == child && child.Start.Id == "P0002" && child.Start.ParentId == parent.Start.Id &&
            child.Start.Marker.Label == parent.Start.Marker.Label && child.Start.Marker.Note == "Opening the child",
            "Repeated labels lost the nested hierarchy.");
        panel.PhaseNote = "Draft for next Begin";
        panel.ClosingNote = "Closing the child";
        now = 150;
        panel.Apply(ViewCommand.EndPhase, CapturePanel.Identity(session), startup, StartupGate.Ready, "", child.Start.Id);
        Check(phases.Active == parent && child.State == PhaseState.Completed && child.End?.Ticks == 150 &&
            child.Start.Marker.Note == "Opening the child" && child.End?.Note == "Closing the child" &&
            panel.PhaseNote == "Draft for next Begin" && panel.ClosingNote == "",
            "End failed to close the innermost phase or keep the opening and closing drafts separate.");

        panel.PhaseLabel = "Next observation";
        panel.ClosingNote = "Closing from the keyboard";
        panel.Apply(ViewCommand.EndPhase, CapturePanel.Identity(session), startup, StartupGate.Ready, "", child.Start.Id);
        Check(phases.Active == parent && panel.ClosingNote == "Closing from the keyboard",
            "A delayed End for the completed child closed its parent or cleared the closing draft.");
        Click(ViewCommand.CaptureTab);
        Check(!panel.PhasesTab, "Capture did not open.");
        Click(ViewCommand.PhasesTab);
        Click(ViewCommand.ClosePanel);
        Click(ViewCommand.Panel);
        Check(panel.PhasesTab && panel.PhaseLabel == "Next observation" && panel.PhaseCategory == "Camera" &&
            panel.PhaseNote == "Draft for next Begin" && panel.ClosingNote == "Closing from the keyboard",
            "Tab selection or prepared inputs were lost when reopening the panel.");

        panel.PhaseLabel = "";
        Click(ViewCommand.ClosePanel);
        now = 200;
        Check(session.Freeze(), "Could not start the recording tail.");
        panel.Shortcut(ViewCommand.BeginPhase, session);
        var shortcutPhase = phases[2];
        Check(!panel.Views.PanelVisible && phases.Active == shortcutPhase && shortcutPhase.Start.Id == "P0003" &&
            shortcutPhase.Start.Marker.Label == "Phase 0003" && shortcutPhase.Start.Marker.Category == "Camera" &&
            shortcutPhase.Start.Marker.Note == "Draft for next Begin", "Hidden-panel Begin lost automatic naming or prepared input.");
        panel.Shortcut(ViewCommand.Mark, session);
        Check(phases.Active == shortcutPhase && history.Bookmarks.Newest.Label.StartsWith("Bookmark ", StringComparison.Ordinal),
            "Hidden-panel Mark changed the phase hierarchy or omitted the bookmark.");
        now = 250;
        panel.Shortcut(ViewCommand.EndPhase, session);
        Check(!panel.Views.PanelVisible && phases.Active == parent && shortcutPhase.End?.Ticks == 250 &&
            shortcutPhase.End?.Note == "Closing from the keyboard" && panel.ClosingNote == "",
            "Hidden-panel End lost the innermost target or closing note.");
        Click(ViewCommand.Panel);
        int bookmarks = history.Bookmarks.Count;
        Click(ViewCommand.Mark);
        Check(phases.Active == parent && history.Bookmarks.Count == bookmarks + 1,
            "The Add Bookmark button changed the hierarchy or did not add exactly one bookmark.");
        Check(session.Stop() && session.State == CaptureState.Frozen, "Could not freeze the recording for the availability check.");
        panel.PhaseLabel = "Frozen draft";
        Click(ViewCommand.BeginPhase);
        panel.Shortcut(ViewCommand.BeginPhase, session);
        Check(phases.Count == 3 && panel.PhaseLabel == "Frozen draft", "Begin mutated a frozen capture or cleared its draft.");
    }

    /// <summary>Exercises nesting and record limits without consuming extra accepted boundaries.</summary>
    private static void PhaseLimits()
    {
        using var startup = new StartupSession(() => { }, new SessionClock(() => 0, 1000, Epoch),
            reserve: () => new SessionAllocation(1, null));
        var session = startup.Captures;
        var panel = new CapturePanel();
        void Click(ViewCommand command) =>
            panel.Apply(command, CapturePanel.Identity(session), startup, StartupGate.Ready, "");
        void Begin()
        {
            panel.PhaseLabel = "Test phase";
            Click(ViewCommand.BeginPhase);
        }

        session.StartCapture(RecordingMode.Continuous);
        var history = session.History!;
        var phases = history.Phases;
        Click(ViewCommand.Panel);
        Click(ViewCommand.PhasesTab);
        for (int i = 0; i < PhaseHistory.DepthLimit; i++) Begin();
        Begin();
        Check(phases.Depth == PhaseHistory.DepthLimit && phases.Count == PhaseHistory.DepthLimit &&
            panel.PhaseLabel == "Test phase", "Begin exceeded the depth limit or dropped the rejected draft.");
        for (int i = 0; i < PhaseHistory.DepthLimit; i++) Click(ViewCommand.EndPhase);
        for (int i = PhaseHistory.DepthLimit; i < PhaseHistory.Capacity; i++)
        {
            Begin();
            if (i + 1 < PhaseHistory.Capacity) Click(ViewCommand.EndPhase);
        }
        Begin();
        Check(phases.Count == PhaseHistory.Capacity && phases.Depth == 1 &&
            phases.Active?.Start.Number == PhaseHistory.Capacity && panel.PhaseLabel == "Test phase",
            "Begin exceeded the phase budget, displaced an accepted phase, or dropped the rejected draft.");
        Click(ViewCommand.Mark);
        Check(history.Bookmarks.Newest.Label == "Test phase" && history.Bookmarks.Newest.Reference == "M0512" &&
            phases.Depth == 1, "Phase capacity blocked an ordinary bookmark with a prepared label.");
        Click(ViewCommand.EndPhase);
        Check(phases.Depth == 0 && phases[PhaseHistory.Capacity - 1].State == PhaseState.Completed,
            "Phase capacity blocked End.");
    }

    /// <summary>Checks blocked, conflicting, repeated, and reassigned shortcuts.</summary>
    private static void ShortcutInput()
    {
        foreach (char key in new[] { 'B', 'E', 'Q', 'Z' })
            Check(ShortcutGate.Binding(char.ToLowerInvariant(key).ToString()) == key, $"Could not bind {key}.");
        foreach (string binding in new[] { "", " ", "m", "S", "d", "1", "é", "Ctrl+B" })
            Check(ShortcutGate.Binding(binding) == null, $"Accepted disabled, reserved, or invalid binding '{binding}'.");

        var gate = new ShortcutGate();
        bool Press(ViewCommand command, bool conflict = false, bool focused = true, bool editing = false) =>
            gate.Press(command, conflict, focused, editing);
        Check(Press(ViewCommand.BeginPhase) && !Press(ViewCommand.BeginPhase) && !Press(ViewCommand.EndPhase) &&
            !Press(ViewCommand.None) && Press(ViewCommand.EndPhase), "A held chord repeated or changed action before release.");
        Press(ViewCommand.None);
        Check(!Press(ViewCommand.None, conflict: true) && !Press(ViewCommand.BeginPhase) &&
            !Press(ViewCommand.None) && Press(ViewCommand.BeginPhase), "A simultaneous chord fired before clean release.");
        Check(!Press(ViewCommand.None, conflict: true) && !Press(ViewCommand.EndPhase) &&
            !Press(ViewCommand.None), "An ambiguous release reset a held shortcut.");
        Check(!Press(ViewCommand.EndPhase, focused: false) && !Press(ViewCommand.EndPhase) &&
            !Press(ViewCommand.None) && Press(ViewCommand.EndPhase), "Refocusing with a held chord fired an action.");
        Press(ViewCommand.None);
        Check(!Press(ViewCommand.Mark, editing: true) && !Press(ViewCommand.Mark) &&
            !Press(ViewCommand.None) && Press(ViewCommand.Mark), "Finishing text entry with a held chord fired an action.");
    }

    /// <summary>Requires explicit takeover before manual mutations of an externally owned capture.</summary>
    private static void Ownership()
    {
        using var startup = new StartupSession(() => { }, new SessionClock(() => 0, 1000, Epoch),
            reserve: () => new SessionAllocation(1, null));
        var session = startup.Captures;
        var panel = new CapturePanel();
        var owner = Guid.NewGuid();
        session.StartControlled(owner, "Controller", null, null, null);
        var capture = session.CaptureId!.Value;
        var history = session.History!;
        var phases = history.Phases;
        foreach (string label in new[] { "Outer", "Inner" })
            Check(session.MarkPhase(owner, capture, PhaseAction.Begin, null, label, null, null, out _, out _, Epoch, Epoch) == null,
                "Could not create a controlled phase.");
        void Click(ViewCommand command) => panel.Apply(command, capture, startup, StartupGate.Ready, "");

        Click(ViewCommand.Panel);
        Click(ViewCommand.PhasesTab);
        panel.PhaseLabel = "Manual draft";
        panel.ClosingNote = "Manual close";
        var mutations = new[] { ViewCommand.BeginPhase, ViewCommand.EndPhase, ViewCommand.Mark };
        foreach (var command in mutations) Click(command);
        Click(ViewCommand.ClosePanel);
        foreach (var command in mutations) panel.Shortcut(command, session);
        Click(ViewCommand.Panel);
        Check(panel.PhasesTab && session.Controller == owner && phases.Count == 2 && phases.Depth == 2 &&
            history.Bookmarks.Count == 2 && panel.PhaseLabel == "Manual draft" && panel.ClosingNote == "Manual close",
            "External ownership blocked inspection, accepted a manual mutation, or cleared prepared input.");

        Click(ViewCommand.Takeover);
        var declined = panel.ConfirmationId;
        Check(panel.Confirmation == ViewCommand.Takeover && session.Controller == owner,
            "Requesting takeover transferred ownership without confirmation.");
        panel.Apply(ViewCommand.Dismiss, declined, startup, StartupGate.Ready, "");
        Click(ViewCommand.Takeover);
        panel.Apply(ViewCommand.Confirm, declined, startup, StartupGate.Ready, "");
        Check(session.Controller == owner && phases.Depth == 2, "A dismissed prompt could still take ownership.");
        panel.Apply(ViewCommand.Confirm, panel.ConfirmationId, startup, StartupGate.Ready, "");
        Check(!session.External && session.Takeover?.Previous == owner && session.CaptureId == capture &&
            session.State == CaptureState.Armed && session.History!.Phases == phases && phases.Active == phases[1] &&
            phases[1].Start.ParentId == phases[0].Start.Id && history.Bookmarks.Count == 2,
            "Confirmed takeover changed the capture or active hierarchy.");
        Click(ViewCommand.EndPhase);
        Check(phases.Active == phases[0] && phases[1].End?.Note == "Manual close" &&
            phases[1].End?.Origin == "manual", "Manual End remained locked after takeover or closed the wrong phase.");
    }
}
