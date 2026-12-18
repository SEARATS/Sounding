// Sounding · Capture panel commands
//
// Purpose
//   Keep user decisions tied to the capture and prompt actually displayed.
// Responsibilities
//   Refresh shared review state, recheck pending commands, and track asynchronous export results.

using System;
using System.Threading.Tasks;

namespace Sounding
{
    internal enum ViewCommand
    {
        None, Panel, Overlay, Indicator, Place, Reset, Budget, Arm, Mark, Freeze, Stop, Cancel,
        Previous, Next, Worst, Latest, Export, Finish, Takeover, Dismiss, Confirm, Retry, Mode,
        CaptureTab, PhasesTab, BeginPhase, EndPhase, Detection,
        ReviewPage, ShowActive, Scope, WholeCapture, EarlierPhases, LaterPhases,
        Branch1, Branch2, Branch3, Branch4, Branch5, Row1, Row2, Row3, Row4, Row5,
        EarlierBookmark, LaterBookmark, JumpBookmark,
        NotesTab, AnnotationView, NotePhase, NoteBookmark, AddRetrospective,
        RestoreLabel, RestoreCategory, RestoreNote, RestoreClosing, RestoreInvestigation, SaveNotes, DropChanges, Discard,
        ClosePanel, CloseOverlay, CloseIndicator, SelectPhase, Expand, SelectBookmark
    }

    // A visible control names the recording it was painted for. Apply its command in LateUpdate,
    // after checking focus and Keel's current input gate, never from inside a Noesis event.
    internal sealed partial class CapturePanel
    {
        internal readonly CaptureViews Views = new CaptureViews(256);
        internal readonly PhaseReview Review = new PhaseReview();
        internal bool Reviewing { get; private set; }
        internal bool ShowActive { get; private set; }
        internal PhaseStart? OverlayPhase { get; private set; }
        internal double PhaseSeconds { get; private set; }
        private bool wasFrozen;
        private readonly CaptureWriter writer;
        private Task<string>? export;
        private Guid exportId;

        /// <summary>Uses the supplied writer for controlled publication tests or the normal recording writer.</summary>
        internal CapturePanel(CaptureWriter? writer = null) => this.writer = writer ?? new CaptureWriter();
        internal bool Placing { get; private set; }
        internal int Budget { get; private set; } = 60;
        internal string Message { get; private set; } = "";
        internal string? ControlNotice { get; set; }
        internal string Scenario { get; set; } = "";
        internal Guid Target { get; private set; }
        internal ViewCommand Confirmation { get; private set; }
        internal Guid ConfirmationId { get; private set; }
        private (Guid Session, Guid Capture, CaptureState State, Guid? Controller, long Export, long Edits) confirming;

        /// <summary>Captures the ownership, lifecycle, export, and draft revisions that invalidate a pending decision.</summary>
        private static (Guid, Guid, CaptureState, Guid?, long, long) Context(CaptureSession session) =>
            (session.Id, Identity(session), session.State, session.Controller, session.ExportGeneration,
                session.Frozen?.Annotations.Version ?? 0);

        /// <summary>Rechecks whether the current owner and recording state allow the proposed confirmation.</summary>
        private static bool Eligible(ViewCommand action, CaptureSession session) => action switch
        {
            ViewCommand.Cancel => !session.External && session.IsSampling,
            ViewCommand.Discard => !session.External && session.State == CaptureState.Frozen,
            ViewCommand.Finish => !session.External && session.State == CaptureState.Frozen &&
                session.Frozen?.PublishedPath != null && session.Frozen.Annotations.Dirty,
            ViewCommand.Takeover => session.External,
            _ => false
        };

        /// <summary>Requests explicit confirmation before abandoning a frozen manual capture.</summary>
        internal void RequestDiscard(CaptureSession session) => Prompt(ViewCommand.Discard, session);

        /// <summary>Opens one eligible prompt and assigns a new identity even for a repeated action.</summary>
        private void Prompt(ViewCommand command, CaptureSession session)
        {
            if (Confirmation != ViewCommand.None || !Eligible(command, session)) return;
            Views.PanelVisible = true;
            Confirmation = command;
            confirming = Context(session);
            // A delayed click belongs to this prompt only, even if the same capture is still visible.
            ConfirmationId = Guid.NewGuid();
        }

        /// <summary>Invalidates the pending prompt so late clicks cannot confirm it.</summary>
        private void Dismiss()
        {
            Confirmation = ViewCommand.None;
            ConfirmationId = Guid.Empty;
        }

        /// <summary>Describes the affected recording and the consequence of the current decision.</summary>
        internal string Warning(CaptureSession session)
        {
            if (Confirmation == ViewCommand.Finish)
                return $"The recording is saved. Save the edits for {session.CaptureRef} before releasing it? " +
                    "Discard Changes keeps the last saved annotations.";
            if (Confirmation == ViewCommand.Takeover)
                return $"Interrupt automation for {session.CaptureRef}? Manual control lasts until release.";
            var frozen = session.Frozen;
            long ticks = frozen == null ? session.Clock.ReadTicks() - session.History!.StartTicks :
                frozen.CutoffTicks - frozen.StartTicks;
            string publication = frozen == null ? "Canceling creates no export." :
                frozen.PublishedPath != null ? "The saved export will remain on disk. Use Finish to release a saved capture." :
                frozen.ExportError != null ? "Export failed. There is no saved copy." : "This capture has no saved export.";
            return $"{session.CaptureRef}  ·  {ticks / (double)session.Clock.Frequency:0.0} s\n" +
                publication + " " + (session.Checkpoints is CheckpointSchedule checkpoints ?
                    $"Checkpoints preserved: {checkpoints.Completed}." +
                    (checkpoints.Busy ? " A sealed checkpoint will finish." : "") : "Checkpoints disabled.") + "\n" +
                (frozen?.Annotations.Dirty == true ? "You will also lose unsaved annotations. Saved annotations stay on disk." :
                    "You will lose all unsaved measurements and bookmarks.");
        }

        internal bool Visible => Views.PanelVisible || Views.OverlayVisible;

        /// <summary>Expires stale prompts and updates due views, selection state, and matching export messages.</summary>
        internal CaptureView Refresh(CaptureSession session)
        {
            PollNotes(session);
            if (Confirmation != ViewCommand.None && confirming != Context(session)) Dismiss();
            CaptureView due = Views.Refresh(session);
            if ((due & CaptureView.Overlay) != 0)
            {
                OverlayPhase = ShowActive && session.IsSampling ? session.History?.Phases.Active?.Start : null;
                if (OverlayPhase is PhaseStart phase)
                    PhaseSeconds = (session.Clock.ReadTicks() - phase.Marker.Ticks) / (double)session.Clock.Frequency;
            }
            if ((due & CaptureView.Panel) == 0) return due;
            var frozen = session.Frozen;
            Guid id = Identity(session);
            if (id != Target)
            {
                SyncDescriptions(session);
                Target = id;
                Reviewing = wasFrozen = false;
                NotesTab = editingBookmark = false;
                Message = "";
            }
            if (frozen != null && !wasFrozen) Reviewing = true;
            wasFrozen = frozen != null;
            Review.Refresh(session, Views, PhasesTab && Reviewing);
            if (export != null && export.IsCompleted)
            {
                if (exportId == Target)
                {
                    if (export.IsFaulted)
                        Message = "Export failed. " + export.Exception!.GetBaseException().Message;
                    else
                        Message = export.IsCanceled ? "Export canceled." : frozen?.Annotations.Error != null ?
                            SaveProblem(frozen.Annotations) : "Saved to " + export.Result;
                }
                export = null;
            }
            return due;
        }

        /// <summary>Records visible views closing and leaves recording ownership unchanged.</summary>
        internal void LeaveMission(CaptureSession session)
        {
            if (Views.PanelVisible) session.Mark(MarkerKind.PanelHidden);
            if (Views.OverlayVisible) session.Mark(MarkerKind.OverlayHidden);
            Views.PanelVisible = Views.OverlayVisible = Placing = false;
            Dismiss();
        }

        /// <summary>Returns the current capture GUID or the empty target when no capture is assigned.</summary>
        internal static Guid Identity(CaptureSession session) =>
            session.CaptureId ?? Guid.Empty;

        /// <summary>Shows the capture reference and independent allocation and saving warnings.</summary>
        internal static string IdentityLabel(CaptureSession session) =>
            (session.CaptureRef ?? session.SessionRef ?? "Unassigned") +
            (session.IdentityWarning == null ? "" : "  ·  " + session.IdentityWarning) +
            (session.StorageWarning == null ? "" : "\n" + session.StorageWarning);

        /// <summary>Combines checkpoint progress with any outstanding outcome publication warning.</summary>
        internal static string CheckpointLabel(CaptureSession session)
        {
            var status = CheckpointStatus(session);
            if (!(session.Outcomes.Warning is OutcomeWarning warning)) return status;
            return status + $"\n{warning.Reference} · outcome_write_failed ({warning.Reason}, 0x{warning.Native:X8})\n" +
                OutcomeWarning.Message;
        }

        /// <summary>Describes invalid manual settings or the current schedule's progress and failures.</summary>
        private static string CheckpointStatus(CaptureSession session)
        {
            if (session.State == CaptureState.Idle && session.ManualError != null) return "\n" + session.ManualError;
            if (session.State == CaptureState.Idle && session.FocusedMatchCount is int matching)
                return $"\nFocused preset · {matching} matching methods. See the BepInEx log for selection details.";
            if (!(session.Checkpoints is CheckpointSchedule s)) return "";
            return $"\nCheckpoints {s.Completed}/{s.Options.Limit} · {s.Skipped} skipped · {s.Failed} failed" +
                (s.AtLimit ? " · Limit reached" : s.Busy ? " · Writing" : "") +
                (s.Error == null ? "" : " · " + s.Error);
        }

        /// <summary>Distinguishes the protected tail and calls out temporary or questionable numbering.</summary>
        internal static string IndicatorLabel(CaptureSession session)
        {
            bool tail = session.State == CaptureState.Tail;
            if (session.StorageWarning != null) return tail ? "Tail · check storage" : "Recording · check storage";
            if (session.IsTemporary) return tail ? "Tail · temporary" : "Recording · temporary";
            if (session.IdentityWarning != null) return tail ? "Tail · check IDs" : "Recording · check IDs";
            return tail ? "Recording tail" : "Recording";
        }

        /// <summary>Applies one queued view action after the caller has checked focus.</summary>
        /// <param name="command">The selected control, close event, or prompt response.</param>
        /// <param name="target">The displayed capture GUID, empty idle target, or prompt GUID for a response.</param>
        /// <param name="startup">Enabled session whose recorder and views receive the action.</param>
        /// <param name="gate">Current Keel input state. Only Ready permits dispatch.</param>
        /// <param name="exportRoot">Installation root passed to the writer for manual export.</param>
        /// <param name="pinnedEnd">Displayed phase or bookmark ID, or null when the action supplies no such target.</param>
        /// <remarks>Dispatch on the game thread. Export starts asynchronously and refresh reports its outcome.</remarks>
        internal void Apply(ViewCommand command, Guid target, StartupSession startup, StartupGate gate,
            string exportRoot, string? pinnedEnd = null)
        {
            if (gate != StartupGate.Ready) return;
            var session = startup.Captures;
            // Title clicks arrive through the same input gate as panel controls. A late
            // close must never toggle a closed window open or affect a new recording.
            if (command == ViewCommand.ClosePanel || command == ViewCommand.CloseOverlay ||
                command == ViewCommand.CloseIndicator)
            {
                if (target != Identity(session)) return;
                if (command == ViewCommand.CloseIndicator)
                {
                    if (session.IsSampling) Views.HiddenIndicator = target;
                    return;
                }
                if (command == ViewCommand.CloseOverlay)
                {
                    if (Views.OverlayVisible) session.Mark(MarkerKind.OverlayHidden);
                    Views.OverlayVisible = false;
                    return;
                }
                if (!Views.PanelVisible) return;
                command = ViewCommand.Panel;
            }
            if (command == ViewCommand.Panel)
            {
                Views.PanelVisible = !Views.PanelVisible;
                if (!Views.PanelVisible)
                {
                    Placing = false;
                    Dismiss();
                }
                session.Mark(Views.PanelVisible ? MarkerKind.PanelShown : MarkerKind.PanelHidden);
                return;
            }
            if (!Views.PanelVisible) return;
            if (Confirmation != ViewCommand.None)
            {
                if (target != ConfirmationId || command != ViewCommand.Confirm && command != ViewCommand.Dismiss &&
                    !(command == ViewCommand.DropChanges && Confirmation == ViewCommand.Finish)) return;
                var action = Confirmation;
                Dismiss();
                if (command == ViewCommand.Dismiss || confirming != Context(session) || !Eligible(action, session)) return;
                switch (action)
                {
                    case ViewCommand.Cancel: session.Cancel(); break;
                    case ViewCommand.Discard: session.Discard(confirming.Capture); break;
                    case ViewCommand.Finish:
                        if (command == ViewCommand.DropChanges) session.FinishWithoutChanges(confirming.Capture);
                        else SaveNotes(session, true);
                        break;
                    case ViewCommand.Takeover: session.TakeManualControl(confirming.Capture); break;
                }
                return;
            }
            if (target != Identity(session)) return;
            if (command >= ViewCommand.NotesTab && command <= ViewCommand.SaveNotes)
            {
                if (target == Target && session.Frozen != null) Annotate(command, session);
                return;
            }

            if (command >= ViewCommand.Row1 && command <= ViewCommand.Row5) command = ViewCommand.SelectPhase;
            if (command >= ViewCommand.Branch1 && command <= ViewCommand.Branch5) command = ViewCommand.Expand;
            if (command == ViewCommand.EarlierBookmark || command == ViewCommand.LaterBookmark)
                command = ViewCommand.SelectBookmark;
            switch (command)
            {
                case ViewCommand.ReviewPage: Reviewing = !Reviewing; return;
                case ViewCommand.ShowActive: ShowActive = !ShowActive; return;
                case ViewCommand.Scope:
                case ViewCommand.WholeCapture:
                case ViewCommand.SelectPhase:
                case ViewCommand.Expand:
                case ViewCommand.EarlierPhases:
                case ViewCommand.LaterPhases:
                case ViewCommand.SelectBookmark:
                case ViewCommand.JumpBookmark:
                case ViewCommand.Previous:
                case ViewCommand.Next:
                case ViewCommand.Latest:
                case ViewCommand.Worst:
                    if (target == Target && Review.Choose(command, pinnedEnd))
                    {
                        // A second input (including Export) may arrive before the next paint.
                        if (session.Frozen != null) Review.Refresh(session, Views, false);
                        if (command == ViewCommand.JumpBookmark) PhasesTab = false;
                    }
                    return;
                case ViewCommand.Overlay:
                    Views.OverlayVisible = !Views.OverlayVisible;
                    session.Mark(Views.OverlayVisible ? MarkerKind.OverlayShown : MarkerKind.OverlayHidden);
                    return;
                case ViewCommand.Indicator:
                    if (session.IsSampling)
                        Views.HiddenIndicator = Views.HiddenIndicator == target ? Guid.Empty : target;
                    return;
                case ViewCommand.Place: Placing = !Placing; return;
                case ViewCommand.Reset: Placing = false; return;
                case ViewCommand.Budget: Budget = Budget == 60 ? 120 : Budget == 120 ? 30 : 60; return;
                case ViewCommand.Takeover:
                case ViewCommand.Cancel:
                case ViewCommand.Discard:
                    Prompt(command, session);
                    return;
                case ViewCommand.Mode:
                    if (session.State == CaptureState.Idle)
                        session.ManualMode = session.ManualMode == RecordingMode.FreezeOnHitch
                            ? RecordingMode.Continuous : RecordingMode.FreezeOnHitch;
                    return;
                case ViewCommand.Arm:
                    if (session.State == CaptureState.Idle) startup.Advance(gate, true);
                    return;
                case ViewCommand.Retry:
                    if (session.State == CaptureState.Closing) session.RetryCleanup();
                    return;
                case ViewCommand.CaptureTab: NotesTab = PhasesTab = false; return;
                case ViewCommand.PhasesTab: NotesTab = false; PhasesTab = true; return;
                case ViewCommand.Detection:
                    if (!session.External && session.State == CaptureState.Idle) session.ToggleDetection();
                    return;
                case ViewCommand.BeginPhase:
                case ViewCommand.EndPhase:
                case ViewCommand.Mark:
                    Investigate(command, session, false, pinnedEnd);
                    return;
                case ViewCommand.Freeze: session.Freeze(); return;
                case ViewCommand.Stop: session.Stop(); return;
            }

            var frozen = session.Frozen;
            if (frozen == null) return;
            switch (command)
            {
                case ViewCommand.Finish:
                    if (frozen.Annotations.Dirty) Prompt(command, session);
                    else session.Finish(target);
                    return;
                case ViewCommand.Export:
                    if (session.External || session.State != CaptureState.Frozen || export != null || frozen.PublishedPath != null) return;
                    if (session.DescriptionError != null || !string.IsNullOrWhiteSpace(Scenario) && !ScenarioContext.SafeTitle(Scenario))
                    {
                        Message = "Choose a short scenario description without paths or identifying information.";
                        return;
                    }
                    exportId = target;
                    export = writer.ExportAsync(session, target, exportRoot, Scenario, Views.Selected(session)?.Number);
                    Message = "Writing capture...";
                    return;
            }
        }
    }
}
