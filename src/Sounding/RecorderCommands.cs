// Sounding · External Control recorder commands
//
// Purpose
//   Apply commands to the shared recorder under session, revision, and capture ownership checks.
// Responsibilities
//   Admit requests in sequence, retain outcomes for replay and recovery, and
//   complete exports and checkpoint drains without deferring rejected mutations.
// Threading and performance
//   The game thread owns command state. Background I/O works from copied
//   observations or sealed capture data.
// Design references
//   §§08, 09, 13, 47, 52–55, 60, and 64 of the development specification.

using System;
using System.IO;
using System.Threading.Tasks;

namespace Sounding
{
    internal sealed class RecorderCommands
    {
        // Only a proposed new operation may reach Apply. Pending retries wait for the
        // original reply. A retained duplicate carries its earlier result.
        internal sealed class Admission
        {
            internal readonly ControlRequest Request;
            internal readonly ControlReply? Reply;
            internal readonly bool Execute;
            internal readonly bool Collision;

            /// <summary>Records whether the slot occupant can execute, gets a reply, or must yield the reply name.</summary>
            internal Admission(ControlRequest request, ControlReply? reply = null, bool execute = false,
                bool collision = false)
            {
                Request = request;
                Reply = reply;
                Execute = execute;
                Collision = collision;
            }
        }

        private readonly string root;
        private readonly Func<DateTimeOffset> clock;
        // Last describes completion for observers. Admission refusals have their
        // own replay entry so they need not displace a completed mutation.
        private ControlReply? retained, refusal;
        private readonly CaptureWriter writer;
        private Task<string>? publication;
        private bool validating;
        private FrozenCapture? publishing;
        private Task<OutcomeWarning?>? evidence;
        private ControlReply? heldReply;
        private CheckpointSchedule? draining;
        private ControlSnapshot? cancelling;
        private double cancelledDuration;
        internal ControlSnapshot Current { get; private set; } = null!;
        internal ControlRequest? Pending { get; private set; }
        internal ControlReply? Last { get; private set; }
        internal long Next { get; private set; } = 1;

        /// <summary>Starts command accounting for an enabled session using its writer and admission clock.</summary>
        internal RecorderCommands(string root, CaptureWriter writer, Func<DateTimeOffset> clock)
        {
            this.root = root;
            this.writer = writer;
            this.clock = clock;
        }

        /// <summary>Refreshes the snapshot and advances the revision when command eligibility changes.</summary>
        internal bool Observe(CaptureSession session)
        {
            // A title change alone leaves a previously selected command eligible.
            bool unchanged = Current != null && Current.Matches(session);
            if (unchanged && Current!.SameDescription(session)) return false;
            Current = new ControlSnapshot(session, unchanged ? Current!.Revision : checked((Current?.Revision ?? 0) + 1));
            return true;
        }

        /// <summary>Handles duplicates and conflicts before consuming a new sequence, then stages an eligible command for slot release.</summary>
        internal Admission Admit(ControlRequest request, CaptureSession session, bool occupied)
        {
            // A conflicting sender cannot claim the reply name of an operation still in flight.
            if (Pending?.Request == request.Request)
                return new Admission(request, collision: !Pending.SameContents(request));
            var previous = retained?.Request.Request == request.Request ? retained :
                refusal?.Request.Request == request.Request ? refusal : null;
            if (previous != null && previous.Request.SameContents(request))
                return new Admission(request, previous);
            if (occupied) return new Admission(request, collision: true);
            if (request.Session != session.Id)
                return new Admission(request, request.Original != null
                    ? ControlReply.Lookup(request, Current, "none", unknown: "session_changed")
                    : Reject(request, "session_mismatch"));
            if (previous != null || Last?.Request.Request == request.Request)
                return new Admission(request, Reject(request, "request_conflict"));
            if (request.Sequence != Next)
                return new Admission(request, Reject(request, "sequence_mismatch"));

            // Use the counter before consumption as recovery evidence. Record a
            // rejection now so a Finish received during Writing cannot run later.
            long unused = Next;
            DateTimeOffset admission = clock();
            Next = checked(Next + 1);
            var error = request.Invalid != null ? Reject(request, request.Invalid) : Check(request, session);
            if (error != null)
            {
                if (!request.Observer) refusal = error;
                return new Admission(request, error);
            }
            if (request.Original != null)
                return new Admission(request, Recover(request, unused, admission));
            if (!request.Observer) Pending = request;
            return new Admission(request, execute: true);
        }

        /// <summary>Looks up an original mutation from in-memory records or conclusive unused-sequence evidence.</summary>
        private ControlReply Recover(ControlRequest query, long unused, DateTimeOffset admission)
        {
            var original = query.Original!;
            ControlReply Unknown(string reason) => ControlReply.Lookup(query, Current, "none", unknown: reason);
            if (Pending?.Request == original.Request)
                return original.Matches(Pending, query.Controller)
                    ? ControlReply.Lookup(query, Current, "active_request", inferred: "in_progress")
                    : Unknown("conflicting_evidence");

            var result = retained?.Request.Request == original.Request ? retained :
                refusal?.Request.Request == original.Request ? refusal : null;
            if (result != null)
                return original.Matches(result.Request, query.Controller)
                    ? ControlReply.Lookup(query, Current, "retained_result", result)
                    : Unknown("conflicting_evidence");

            // The client holds the original pending-record lock (§67). A higher
            // counter alone cannot identify which request took an earlier number.
            if (unused == original.Sequence && admission >= original.Expires)
                return ControlReply.Lookup(query, Current, "sequence_evidence", inferred: "expired");
            return Unknown("insufficient_evidence");
        }

        /// <summary>Clears the matching pending proposal when its slot cannot be safely released.</summary>
        internal void Abandon(ControlRequest request)
        {
            // A changed or inaccessible slot invalidates this admission.
            if (Pending == request) Pending = null;
        }

        /// <summary>Builds a failure response with the current observation and guidance for the reason.</summary>
        private ControlReply Reject(ControlRequest request, string reason, string outcome = "rejected", int? native = null)
        {
            string guidance = reason switch
            {
                "publication_required" => "Publish with Export or Stop before Finish, or confirm Discard to release unsaved data.",
                "unsaved_annotations" => "Save the annotations before Finish, or confirm Discard to abandon unsaved edits.",
                "invalid_recorder_state" when request.Command == "cancel" && Current.State == "frozen" =>
                    "The capture is already frozen. Use Export to save it or confirm Discard.",
                "invalid_recorder_state" when request.Command == "discard" && (Current.State == "armed" || Current.State == "tail") =>
                    "Use Cancel to abandon an active recording.",
                "invalid_recorder_state" when request.Command == "export" =>
                    "Export requires a frozen recording. To stop and publish an active recording, use Stop.",
                "invalid_recorder_state" when request.Command == "finish" && (Current.State == "armed" || Current.State == "tail") =>
                    "Stop and publish the recording, or confirm Cancel.",
                "invalid_parameters" when (request.Command == "cancel" || request.Command == "discard") && !request.Confirmed =>
                    "Confirm the selected recording explicitly before submitting this command.",
                "manual_control_active" => "Use the in-game controls for this recording.",
                "session_name_locked" => "Keep the current session name.",
                "controller_mismatch" => "Use the owning controller or confirm takeover in the panel.",
                "session_allocation_unavailable" => "Check the installation state before starting another recording.",
                "invalid_parameters" when request.Command == "start" => "Check Start parameters. " + CheckpointOptions.Guidance,
                "path_budget_exceeded" => "Choose a shorter installation path or shorter names before recording.",
                "disk_full" => "Free space on the original recording volume before retrying.",
                "file_in_use" => "Close other writers or readers holding the recording files and retry.",
                "path_too_long" => "Check the original installation path and the filesystem's path limit.",
                _ when reason == "permission_denied" || reason == "io_error" || reason == "path_not_found" => "Check access to the original capture directory and retry.",
                "phase_capacity_reached" => "This recording already has 256 phases. End active phases or add a bookmark.",
                "phase_depth_limit" => "End the innermost phase before beginning another at depth eight.",
                "no_active_phase" => "Begin a phase before ending one.",
                "phase_mismatch" => "Check the innermost active phase ID and label before selecting a new target.",
                "invalid_parameters" => "Check the command parameters and target.",
                "request_conflict" => "Preserve the original request and use a unique GUID for each new request.",
                "sequence_mismatch" => "Do not renumber a submitted request. Recover it using its original identity.",
                "request_expired" => "Select the current target again before submitting a new command.",
                "session_mismatch" => "Check the live session GUID and preserve the original response.",
                "state_revision_mismatch" => "Check recorder status and select the intended capture again.",
                "publication_moved" => "A matching recording was found in the session folder. Check the original location.",
                "publication_mismatch" => "Check the original published recording. Sounding will not replace it.",
                _ => "Check the current status before trying again."
            };
            string message = reason == "state_revision_mismatch"
                ? "The recorder state changed after target selection." : reason.Replace('_', ' ') + ".";
            return new ControlReply(request, Current, message, outcome, reason, guidance, native: native);
        }

        /// <summary>Checks deadline, target revision, capture ownership, and command eligibility without applying the request.</summary>
        private ControlReply? Check(ControlRequest request, CaptureSession session)
        {
            if (request.Session != session.Id) return Reject(request, "session_mismatch");
            if (request.Expires <= clock()) return Reject(request, "request_expired", "expired");
            if (request.Observer) return null;
            if (draining != null || heldReply != null) return Reject(request, "finalization_in_progress", "busy");
            if (request.Expected != Current.Revision) return Reject(request, "state_revision_mismatch");
            if (request.Command == "start")
            {
                if (session.State != CaptureState.Idle) return Reject(request, "invalid_recorder_state");
                if (request.DurationSeconds is long seconds && !session.CanSchedule(seconds, session.Clock.ReadTicks()))
                    return Reject(request, "invalid_parameters");
                if (request.Checkpoints.Enabled && !request.Checkpoints.Fits(session.Clock.ReadTicks(), session.Clock.Frequency))
                    return Reject(request, "invalid_parameters");
                if (request.StorageError is { } unavailable)
                    return Reject(request, unavailable.Reason, "failed", unavailable.Native);
                if (session.NameLocked && request.SessionName != null && request.SessionName != session.SessionName)
                    return Reject(request, "session_name_locked");
                return null;
            }
            if (session.State == CaptureState.Idle) return Reject(request, "invalid_recorder_state");
            if ((request.Command == "cancel" || request.Command == "discard") && !request.Confirmed)
                return Reject(request, "invalid_parameters");
            if (request.Capture == null || request.Capture != session.CaptureId) return Reject(request, "capture_mismatch");
            if (!session.External) return Reject(request, "manual_control_active");
            if (request.Controller != session.Controller) return Reject(request, "controller_mismatch");
            if (session.State == CaptureState.Closing) return Reject(request, "finalization_in_progress", "busy");
            if (publication != null || session.State == CaptureState.Writing)
                return request.Command == "stop" || request.Command == "freeze" || request.Command == "export"
                    ? Reject(request, "export_in_progress", "busy") : Reject(request, "invalid_recorder_state");
            bool eligible = request.Command switch
            {
                "cancel" => session.IsSampling,
                "mark" => session.IsSampling,
                "export" => session.State == CaptureState.Frozen,
                "finish" => session.State == CaptureState.Frozen,
                "discard" => session.State == CaptureState.Frozen,
                "freeze" => session.IsSampling || session.State == CaptureState.Frozen,
                "stop" => session.IsSampling || session.State == CaptureState.Frozen,
                _ => false
            };
            if (!eligible) return Reject(request, "invalid_recorder_state");
            if (request.Phase != PhaseAction.None &&
                session.History!.Phases.Check(request.Phase, request.PhaseId, request.Label) is string issue)
                return Reject(request, issue);
            if (request.Command == "finish" && session.Frozen!.PublishedPath == null) return Reject(request, "publication_required");
            if (request.Command == "finish" && session.Frozen!.Annotations.Dirty) return Reject(request, "unsaved_annotations");
            return null;
        }

        /// <summary>Rechecks an admitted request after slot release and returns its reply, or null when completion is pending.</summary>
        internal ControlReply? Apply(ControlRequest request, CaptureSession session)
        {
            Observe(session);
            var error = Check(request, session);
            if (request.Observer) return error ?? new ControlReply(request,
                new ControlSnapshot(session, Current.Revision), "Live recorder observation.").WithWarning(session.Outcomes.Warning);
            if (Pending != request) throw new InvalidOperationException();
            if (error != null) return Refuse(error);
            try
            {
                switch (request.Command)
                {
                    case "start":
                        session.InstallationRoot ??= root;
                        session.StartControlled(request.Controller, request.ControllerName, request.SessionName,
                            request.Name, request.Scenario, request.Mode, request.Checkpoints, request.DurationSeconds);
                        Observe(session);
                        return Complete(new ControlReply(request, Current, "Recording started."));
                    case "mark":
                        if (request.Phase != PhaseAction.None)
                        {
                            string? issue = session.MarkPhase(request.Controller, request.Capture!.Value,
                                request.Phase, request.PhaseId, request.Label, request.Category, request.Note,
                                out var start, out var boundary, request.Created, request.Received);
                            Observe(session);
                            if (issue != null) return Refuse(Reject(request, issue));
                            return Complete(new ControlReply(request, Current,
                                request.Phase == PhaseAction.Begin ? "Phase started." : "Phase completed.",
                                bookmark: boundary, phase: start));
                        }
                        var mark = session.MarkControlled(request.Controller, request.Capture!.Value, request.Label,
                            request.Category, request.Note, request.Created, request.Received);
                        Observe(session);
                        return mark.HasValue ? Complete(new ControlReply(request, Current, "Bookmark inserted.", bookmark: mark))
                            : Refuse(Reject(request, "invalid_recorder_state"));
                    case "freeze":
                        if (session.State == CaptureState.Armed)
                            session.Freeze(request.Controller);
                        else if (session.State == CaptureState.Tail)
                            session.PollTail();
                        Observe(session);
                        return Complete(new ControlReply(request, new ControlSnapshot(session, Current.Revision),
                            session.State == CaptureState.Tail ? "Recording tail in progress." : "Recording already frozen."));
                    case "stop":
                    case "export":
                        // Export must never cause a cutoff, even though the writer is shared.
                        if (request.Command == "stop" && session.IsSampling) session.Stop(request.Controller, request.Interrupted);
                        // A newly accepted publication supersedes the previous replay entry.
                        // Last still describes the previous completion while the writer runs.
                        retained = null;
                        if (session.State == CaptureState.Closing)
                        {
                            session.PendingRelease = true;
                            draining = session.Checkpoints!;
                        }
                        else BeginPublication(request, session);
                        Observe(session);
                        return null;
                    case "cancel":
                    case "discard":
                    case "finish":
                        var previous = session.Outcomes.Latest;
                        var released = Current;
                        double elapsed = 0;
                        bool success = request.Command switch
                        {
                            "cancel" => session.Cancel(request.Controller, out elapsed),
                            "discard" => session.Discard(request.Capture!.Value, request.Controller),
                            _ => session.Finish(request.Capture!.Value, request.Controller)
                        };
                        Observe(session);
                        if (!success) return Refuse(Reject(request, "invalid_recorder_state"));
                        if (session.State == CaptureState.Closing)
                        {
                            retained = null;
                            draining = session.Checkpoints!;
                            session.PendingRelease = true;
                            cancelling = released;
                            cancelledDuration = elapsed;
                            return null;
                        }
                        string message = request.Command switch
                        {
                            "cancel" => "Recording cancelled without a final export.",
                            "discard" => "Recording discarded. Saved files are unchanged.",
                            _ => "Recording released."
                        };
                        return WithEvidence(new ControlReply(request, Current, message, released: released,
                            cancelledDuration: request.Command == "cancel" ? elapsed : (double?)null),
                            session.Outcomes.Latest == previous ? null : session.Outcomes.Latest);
                    default: return Complete(Reject(request, "unknown_command"));
                }
            }
            catch (CheckpointPathException)
            {
                // The new capture never started. Keep the prior release available for recovery.
                return Refuse(Reject(request, "path_budget_exceeded"));
            }
            catch (ArgumentOutOfRangeException) when (request.Command == "start")
            {
                return Refuse(Reject(request, "invalid_parameters"));
            }
            catch (SessionAllocationException allocation)
            {
                return Complete(Reject(request, allocation.Reason, allocation.ExitCode == 16 ? "failed" : "rejected",
                    allocation.InnerException?.HResult));
            }
            catch (Exception ex)
            {
                Observe(session);
                if (publishing != null && (request.Command == "stop" || request.Command == "export"))
                    return PublicationRejected(request, ex);
                return Complete(Reject(request, "plugin_error", "failed", ex.GetBaseException().HResult));
            }
        }

        /// <summary>Records a publication setup failure and defers the reply when supplementary evidence is pending.</summary>
        private ControlReply? PublicationRejected(ControlRequest request, Exception error)
        {
            var target = publishing;
            publishing = null;
            return WithEvidence(Reject(request, SessionAllocationException.StorageReason(error), "failed", error.HResult),
                target?.FailureEvidence);
        }

        /// <summary>Starts a write for the frozen capture or validates the existing final publication.</summary>
        private void BeginPublication(ControlRequest request, CaptureSession session)
        {
            var frozen = session.Frozen!;
            validating = frozen.PublishedPath != null;
            publishing = frozen;
            publication = validating ? Validate(frozen, frozen.PublishedPath!) :
                writer.ExportAsync(session, request.Capture!.Value, root, "", controller: session.Controller);
        }

        /// <summary>Reopens an existing publication off the game thread and checks its identity and tick range.</summary>
        private static Task<string> Validate(FrozenCapture frozen, string path) => Task.Run(() =>
        {
            try { File.GetAttributes(path); }
            catch (Exception error) when (error is FileNotFoundException || error is DirectoryNotFoundException)
            {
                if (Moved(frozen, path)) throw new MovedPublicationException();
                throw;
            }
            if (!Matches(frozen, CaptureReader.Open(path).Manifest)) throw new InvalidDataException();
            return path;
        });

        private sealed class MovedPublicationException : IOException { }

        /// <summary>Requires the same session, capture, and immutable recording interval after a full reopen.</summary>
        private static bool Matches(FrozenCapture frozen, CaptureManifest manifest) =>
            manifest.SessionId == frozen.LastSegment.SessionId.ToString("N") &&
            manifest.CaptureId == frozen.LastSegment.CaptureId.ToString("N") &&
            manifest.Start == frozen.StartTicks && manifest.End == frozen.CutoffTicks;

        /// <summary>Checks a bounded set of renamed siblings only after confirming the original path is absent.</summary>
        private static bool Moved(FrozenCapture frozen, string path)
        {
            // A similar name is only a hint. Never follow links or use the candidate as a new destination.
            string folder = Path.GetDirectoryName(path)!;
            string name = Path.GetFileNameWithoutExtension(path);
            int entries = 0, candidates = 0;
            try
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return false;
                foreach (string sibling in Directory.EnumerateFileSystemEntries(folder))
                {
                    if (++entries > 64) break;
                    if (sibling == path || !Path.GetFileName(sibling).StartsWith(name, StringComparison.Ordinal)) continue;
                    if (++candidates > 4) break;
                    try
                    {
                        if (Matches(frozen, CaptureReader.Open(sibling, transferred: true).Manifest)) return true;
                    }
                    catch (Exception e) when (e is InvalidDataException || e is IOException ||
                        e is UnauthorizedAccessException || e is NotSupportedException)
                    {
                        // An inaccessible or unrelated sibling cannot prove relocation.
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
            return false;
        }

        /// <summary>Keeps the mutation pending while a supplementary write can still add a warning to its reply.</summary>
        private ControlReply? WithEvidence(ControlReply reply, Task<OutcomeWarning?>? result)
        {
            if (result == null) return Complete(reply);
            if (result.IsCompleted) return Complete(reply.WithWarning(result.GetAwaiter().GetResult()));
            heldReply = reply;
            evidence = result;
            return null;
        }

        /// <summary>Advances pending checkpoint, publication, or warning work and returns a reply once it can be completed.</summary>
        internal ControlReply? PollPublication(CaptureSession session)
        {
            if (heldReply != null)
            {
                if (!evidence!.IsCompleted) return null;
                var reply = heldReply.WithWarning(evidence.GetAwaiter().GetResult());
                heldReply = null;
                evidence = null;
                return Complete(reply);
            }
            if (draining != null)
            {
                session.PollCheckpoints(completingCommand: true);
                if (session.State == CaptureState.Closing) return null;
                session.PendingRelease = false;
                var result = draining;
                draining = null;
                Observe(session);
                if (cancelling != null)
                {
                    var released = cancelling.AfterCheckpoints(result);
                    cancelling = null;
                    return WithEvidence(new ControlReply(Pending!, Current, "Recording cancelled without a final export.",
                        released: released, cancelledDuration: cancelledDuration),
                        result.LastCompleted == null ? null : session.Outcomes.Latest);
                }
                try { BeginPublication(Pending!, session); }
                catch (Exception error)
                {
                    return PublicationRejected(Pending!, error);
                }
                Observe(session);
            }
            if (publication?.IsCompleted != true) return null;
            var task = publication;
            var target = publishing;
            publishing = null;
            publication = null;
            Observe(session);
            if (task.IsCompletedSuccessfully)
            {
                if (target?.Annotations.Error != null)
                    return Complete(new ControlReply(Pending!, Current, "Final capture published. Annotation save failed.",
                        guidance: "Preserve the published recording and resolve the unsaved annotations before Finish."));
                return Complete(new ControlReply(Pending!, Current, "Final capture published.",
                    guidance: session.External ? "Use Finish to release the recording." : "Use the panel to release the recording."));
            }
            var failure = task.Exception == null ? new IOException() : CaptureWriter.PrimaryFailure(task.Exception);
            string reason = validating && failure is MovedPublicationException ? "publication_moved" :
                validating && failure is InvalidDataException ? "publication_mismatch" :
                SessionAllocationException.StorageReason(failure);
            return WithEvidence(Reject(Pending!, reason, "failed",
                reason == "publication_moved" || reason == "publication_mismatch" ? (int?)null : failure.HResult),
                validating ? null : target?.FailureEvidence);
        }

        /// <summary>Retains a mutation refusal separately and clears the proposal, preserving the last accepted result.</summary>
        private ControlReply Refuse(ControlReply reply)
        {
            // Cancel can lose eligibility at the Tail cutoff even after the revision check.
            Pending = null;
            refusal = reply;
            return reply;
        }

        /// <summary>Ends the active mutation and saves its result for replay before reply publication.</summary>
        private ControlReply Complete(ControlReply reply)
        {
            Pending = null;
            Last = retained = reply;
            return reply;
        }
    }
}
