using System;
using System.IO;
using System.Threading.Tasks;

namespace Sounding
{
    // Only the game thread calls these methods. The writer and reader borrow sealed data only.
    internal sealed class RecorderCommands
    {
        // Only a proposed new operation may reach Apply. Pending retries wait for the
        // original reply, and a completed retry carries the original immutable result.
        internal sealed class Admission
        {
            internal readonly ControlRequest Request;
            internal readonly ControlReply? Reply;
            internal readonly bool Execute;
            internal readonly bool Collision;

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
        private ControlReply? retained, refusal;
        private readonly CaptureWriter writer;
        private Task<string>? publication;
        private bool validating;
        internal ControlSnapshot Current { get; private set; } = null!;
        internal ControlRequest? Pending { get; private set; }
        internal ControlReply? Last { get; private set; }
        internal long Next { get; private set; } = 1;

        internal RecorderCommands(string root, CaptureWriter writer, Func<DateTimeOffset> clock)
        {
            this.root = root;
            this.writer = writer;
            this.clock = clock;
        }

        internal bool Observe(CaptureSession session)
        {
            if (Current != null && Current.Matches(session)) return false;
            Current = new ControlSnapshot(session, checked((Current?.Revision ?? 0) + 1));
            return true;
        }

        // Reserve a sequence and pin any refusal before releasing the slot. A busy Finish
        // never becomes an eligible command because the writer returned in the meantime.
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

            // Capture the evidence before this lookup consumes its own sequence.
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

        internal void Abandon(ControlRequest request)
        {
            // The inspected slot was replaced before release. Never execute either
            // the proposed command or its replacement under this admission.
            if (Pending == request) Pending = null;
        }

        private ControlReply Reject(ControlRequest request, string reason, string outcome = "rejected", int? native = null)
        {
            string guidance = reason switch
            {
                "publication_required" => "Publish with Stop before Finish, or take manual control to discard.",
                "recorder_not_ready" => "Select freeze-on-hitch explicitly. Continuous recording is unavailable.",
                "manual_control_active" => "Use the in-game controls for this recording.",
                "session_name_locked" => "Keep the current session name.",
                "controller_mismatch" => "Use the owning controller or confirm takeover in the panel.",
                "session_allocation_unavailable" => "Check the installation state before starting another recording.",
                "invalid_parameters" => "Check the command parameters and target.",
                "request_conflict" => "Preserve the original request and use a unique GUID for each new request.",
                "sequence_mismatch" => "Do not renumber a submitted request. Recover it using its original identity.",
                "request_expired" => "Select the current target again before submitting a new command.",
                "session_mismatch" => "Check the live session GUID and preserve the original response.",
                "state_revision_mismatch" => "Check recorder status and select the intended capture again.",
                "publication_mismatch" => "Check the original published recording. Sounding will not replace it.",
                _ => "Check the current status before trying again."
            };
            string message = reason == "state_revision_mismatch"
                ? "The recorder state changed after target selection." : reason.Replace('_', ' ') + ".";
            return new ControlReply(request, Current, message, outcome, reason, guidance, native: native);
        }

        private ControlReply? Check(ControlRequest request, CaptureSession session)
        {
            if (request.Expires <= clock()) return Reject(request, "request_expired", "expired");
            if (request.Observer) return null;
            if (request.Expected != Current.Revision) return Reject(request, "state_revision_mismatch");
            if (request.Command == "start")
            {
                if (session.State != CaptureState.Idle) return Reject(request, "invalid_recorder_state");
                if (session.NameLocked && request.SessionName != null && request.SessionName != session.SessionName)
                    return Reject(request, "session_name_locked");
                return null;
            }
            if (session.State == CaptureState.Idle) return Reject(request, "invalid_recorder_state");
            if (request.Capture == null || request.Capture != session.CaptureId) return Reject(request, "capture_mismatch");
            if (!session.External) return Reject(request, "manual_control_active");
            if (request.Controller != session.Controller) return Reject(request, "controller_mismatch");
            if (session.State == CaptureState.Closing) return Reject(request, "finalization_in_progress", "busy");
            if (publication != null || session.State == CaptureState.Writing)
                return request.Command == "stop" ? Reject(request, "export_in_progress", "busy") : Reject(request, "invalid_recorder_state");
            if (request.Command == "mark" && !session.IsSampling ||
                request.Command == "finish" && session.State != CaptureState.Frozen) return Reject(request, "invalid_recorder_state");
            if (request.Command == "finish" && session.Frozen!.PublishedPath == null) return Reject(request, "publication_required");
            return null;
        }

        internal ControlReply? Apply(ControlRequest request, CaptureSession session)
        {
            Observe(session);
            var error = Check(request, session);
            if (request.Observer) return error ?? new ControlReply(request,
                new ControlSnapshot(session, Current.Revision), "Live recorder observation.");
            if (Pending != request) throw new InvalidOperationException();
            if (error != null)
            {
                Pending = null;
                refusal = error;
                return error;
            }
            retained = null;
            try
            {
                switch (request.Command)
                {
                    case "start":
                        session.StartControlled(request.Controller, request.ControllerName, request.SessionName,
                            request.Name, request.Scenario);
                        Observe(session);
                        return Complete(new ControlReply(request, Current, "Recording started."));
                    case "mark":
                        var mark = session.MarkControlled(request.Controller, request.Capture!.Value, request.Label,
                            request.Category, request.Note, request.Created, request.Received);
                        Observe(session);
                        return Complete(mark.HasValue ? new ControlReply(request, Current, "Bookmark inserted.", bookmark: mark)
                            : Reject(request, "invalid_recorder_state"));
                    case "stop":
                        if (session.IsSampling) session.Stop(request.Controller);
                        var frozen = session.Frozen!;
                        validating = frozen.PublishedPath != null;
                        publication = validating ? Validate(frozen, frozen.PublishedPath!) :
                            writer.ExportAsync(session, request.Capture!.Value, root, "Unspecified", controller: request.Controller);
                        Observe(session);
                        return null;
                    case "finish":
                        var released = Current;
                        if (!session.Finish(request.Capture!.Value, request.Controller))
                            return Complete(Reject(request, "invalid_recorder_state"));
                        Observe(session);
                        return Complete(new ControlReply(request, Current, "Recording released.", released: released));
                    default: return Complete(Reject(request, "unknown_command"));
                }
            }
            catch (SessionAllocationException allocation)
            {
                return Complete(Reject(request, allocation.Reason, allocation.ExitCode == 16 ? "failed" : "rejected",
                    allocation.InnerException?.HResult));
            }
            catch (Exception ex)
            {
                Observe(session);
                return Complete(Reject(request, "plugin_error", "failed", ex.GetBaseException().HResult));
            }
        }

        private static Task<string> Validate(FrozenCapture frozen, string path) => Task.Run(() =>
        {
            var manifest = CaptureReader.Open(path).Manifest;
            if (manifest.SessionId != frozen.LastSegment.SessionId.ToString("N") ||
                manifest.CaptureId != frozen.LastSegment.CaptureId.ToString("N") ||
                manifest.Start != frozen.StartTicks || manifest.End != frozen.CutoffTicks)
                throw new InvalidDataException();
            return path;
        });

        internal ControlReply? PollPublication(CaptureSession session)
        {
            if (publication?.IsCompleted != true) return null;
            var task = publication;
            publication = null;
            Observe(session);
            if (task.IsCompletedSuccessfully)
                return Complete(new ControlReply(Pending!, Current, "Final capture published.",
                    guidance: session.External ? "Use Finish to release the recording." : "Use the panel to release the recording."));
            var failure = task.Exception?.GetBaseException() ?? new IOException();
            string reason = validating && failure is InvalidDataException ? "publication_mismatch" :
                SessionAllocationException.StorageReason(failure);
            return Complete(Reject(Pending!, reason, "failed", failure.HResult));
        }

        private ControlReply Complete(ControlReply reply)
        {
            Pending = null;
            Last = retained = reply;
            return reply;
        }
    }
}
