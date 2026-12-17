// Sounding · Capture session
//
// Purpose
//   Coordinate each recording from its first boundary to its final destination.
// Responsibilities
//   Manage identity, lifecycle transitions, and ownership of retained data.

using System;
using System.Threading.Tasks;

namespace Sounding
{
    // The main thread owns transitions. All captures in this session share one clock.
    internal sealed partial class CaptureSession : IDisposable
    {
        private readonly Action<CaptureSampling>? attach;
        private CaptureSampling? sampling;
        internal CounterSet? ActiveCounters => sampling?.Counters;
        private CaptureExport? writer;
        private CaptureState phase;
        private bool disposed;
        private bool releasing;
        private long? pendingCutoff;
        private string? terminal;
        private long terminalStart, terminalEnd;
        internal OutcomePublisher Outcomes { get; } = new OutcomePublisher();
        // A failed cancellation may need another detach attempt after dropping its buffers.
        private CaptureSegment? closingTarget;
        private CaptureCompletion completion;
        private readonly Func<SessionAllocation>? reserve;
        private readonly Action<string>? warn;
        private readonly Func<ScenarioContext>? detect;
        private readonly Func<Func<string>, Task<string>>? submitCheckpoint;
        private SessionAllocation? allocation;
        private long captureNumber;
        private long generation;
        private long? lastHeartbeat;

        internal CaptureSession(SessionClock clock, Action<CaptureSampling>? attach = null,
            Guid? sessionId = null, Func<SessionAllocation>? reserve = null, Action<string>? warn = null,
            Func<ScenarioContext>? detect = null, Func<Func<string>, Task<string>>? submitCheckpoint = null)
        {
            Clock = clock;
            this.attach = attach;
            Id = sessionId ?? Guid.NewGuid();
            this.reserve = reserve;
            this.warn = warn;
            this.detect = detect;
            this.submitCheckpoint = submitCheckpoint;
        }

        internal string? InstallationRoot { get; set; }
        internal CaptureFormat Format { get; set; } = CaptureFormat.Compressed;
        internal Func<CaptureFormat>? ReadFormat { get; set; }
        private CaptureFormat? lockedFormat;
        internal Func<string?>? ReadManualScenario { get; set; }
        internal string? ManualError { get; set; }
        internal CheckpointOptions ManualCheckpoints { get; set; }
        internal CheckpointSchedule? Checkpoints { get; private set; }
        internal CheckpointDestination? Destination { get; private set; }
        private string? sessionDirectory;
        private CheckpointDestination? planned;
        internal bool CaptureNameLocked => Destination != null || writer != null;

        // Planning uses only strings. The actual folders are created by the writer
        // after the first seal or export has committed the names.
        internal CheckpointDestination? LockDestination()
        {
            if (InstallationRoot != null && planned == null) throw new CheckpointPathException();
            if (planned != null)
            {
                Destination = planned;
                sessionDirectory = planned.SessionDirectory;
            }
            // The first sealed checkpoint or final attempt commits both choices for this capture.
            lockedFormat ??= ReadFormat?.Invoke() ?? Format;
            NameLocked = true;
            return Destination;
        }

        internal bool PendingRelease { get; set; }

        internal void PollCheckpoints(bool completingCommand = false)
        {
            Outcomes.Observe(warn);
            // A pending Stop must acquire the final writer before Frozen becomes
            // interactive. Keep the old target until the command observes completion.
            if (PendingRelease && !completingCommand) return;
            var schedule = Checkpoints;
            if (schedule == null) return;
            bool waiting = schedule.Busy;
            schedule.Observe();
            if (phase == CaptureState.Closing && waiting && !schedule.Busy)
            {
                RetryCleanup();
                return;
            }
            if (!IsSampling || schedule.AtLimit) return;
            long now = Clock.ReadTicks();
            if (!CompleteTail(now)) schedule.Update(this, now);
        }

        internal Guid Id { get; }
        internal Guid? Controller { get; private set; }
        internal string? ControllerName { get; private set; }
        internal bool External => Controller.HasValue;
        internal string? SessionName { get; private set; }
        internal bool NameLocked { get; private set; }
        internal string? CaptureName { get; private set; }
        internal string? Scenario { get; private set; }
        internal Transfer? Takeover { get; private set; }
        internal long ExportGeneration { get; private set; }

        internal sealed class Transfer
        {
            internal readonly Guid Previous;
            internal readonly CaptureState State;
            internal readonly DateTimeOffset At = DateTimeOffset.Now;
            internal Transfer(Guid previous, CaptureState state) { Previous = previous; State = state; }
        }

        /// <summary>Assigns ownership and descriptions only after the sampler has started successfully.</summary>
        internal void StartControlled(Guid controller, string? controllerName, string? sessionName,
            string? captureName, string? scenario, RecordingMode mode = RecordingMode.Continuous,
            CheckpointOptions checkpoints = default, long? durationSeconds = null)
        {
            if (controller == Guid.Empty || (NameLocked && sessionName != null && sessionName != SessionName))
                throw new InvalidOperationException();
            StartCapture(true, mode, checkpoints, sessionName, captureName, durationSeconds);
            Controller = controller;
            ControllerName = controllerName;
            DescriptionError = null;
            History!.SessionName = SessionName = sessionName ?? SessionName;
            History.CaptureName = CaptureName = captureName;
            History.Scenario = Scenario = scenario;
        }

        internal bool TakeManualControl(Guid target)
        {
            if (!External || target != CaptureId) return false;
            long now = Clock.ReadTicks();
            if (IsSampling) CompleteTail(now);
            var transfer = new Transfer(Controller!.Value, State);
            if (IsSampling) History!.Mark(now, MarkerKind.ManualTakeover);
            Takeover = transfer;
            if (Frozen != null)
            {
                Frozen.Controller = null;
                Frozen.ControllerName = null;
                Frozen.Takeover = transfer;
            }
            Controller = null;
            ControllerName = null;
            warn?.Invoke($"Manual takeover {SessionRef} {CaptureRef} at {transfer.At:O} from {transfer.Previous:D} in {transfer.State}.");
            return true;
        }

        private void ClearOwnership()
        {
            Controller = null;
            ControllerName = CaptureName = Scenario = null;
            DescriptionError = null;
            Destination = planned = null;
            Checkpoints = null;
            Takeover = null;
        }
        internal string? SessionRef => allocation?.Reference;
        internal string? IdentityWarning => allocation?.Warning;
        internal bool IsTemporary => allocation?.Failure != null;
        private CaptureSegment? Active => phase == CaptureState.Arming ? null : Frozen?.LastSegment ?? CurrentSegment ?? closingTarget;
        internal Guid? CaptureId => Active?.CaptureId;
        internal string? CaptureRef => Active?.CaptureRef;
        internal SessionClock Clock { get; }
        internal CaptureSegment? CurrentSegment { get; private set; }
        internal CaptureHistory? History { get; private set; }
        internal FrozenCapture? Frozen { get; private set; }
        internal bool IsSampling => phase == CaptureState.Armed;
        internal CaptureState State
        {
            get
            {
                if (IsSampling && History!.TriggerTicks.HasValue)
                    return CaptureState.Tail;
                if (phase == CaptureState.Frozen && (writer?.Active == true || Frozen?.AnnotationWrite?.IsCompleted == false))
                    return CaptureState.Writing;
                return phase;
            }
        }

        internal RecordingMode ManualMode { get; set; }
        internal RecordingMode Mode { get; private set; }
        internal void StartCapture() => StartCapture(ManualMode);
        internal void StartCapture(RecordingMode mode) => StartCapture(false, mode, ManualCheckpoints);
        internal void StartCapture(RecordingMode mode, CheckpointOptions checkpoints) => StartCapture(false, mode, checkpoints);
        internal void StartAutomatedCapture() => StartCapture(true, RecordingMode.Continuous);

        private ScenarioContext Detect()
        {
            if (!DetectionEnabled || detect == null) return new ScenarioContext(ScenarioKind.Disabled);
            try { return detect(); }
            catch (Exception) { return default; }
        }

        internal void PollScenario()
        {
            if (!IsSampling || !DetectionEnabled || detect == null) return;
            var context = Detect();
            if (!context.Confirmed) return;
            long now = Clock.ReadTicks();
            if (!CompleteTail(now)) History!.ObserveContext(now, context);
        }

        private SessionAllocation Allocate(bool automated)
        {
            if (allocation != null)
            {
                if (automated && allocation.Failure != null) throw allocation.Failure;
                return allocation;
            }
            try
            {
                if (reserve == null) throw new SessionAllocationException("No installation state is configured.");
                return reserve();
            }
            catch (SessionAllocationException error) when (!automated)
            {
                return new SessionAllocation(Id, error);
            }
        }

        /// <summary>Checks both tick conversion and addition before reserving or committing a timed recording.</summary>
        internal bool CanSchedule(long seconds, long start) =>
            seconds > 0 && seconds <= long.MaxValue / Clock.Frequency && start <= long.MaxValue - seconds * Clock.Frequency;

        /// <summary>Prepares the capture and starts both schedules on the same recording clock.</summary>
        private void StartCapture(bool automated, RecordingMode mode, CheckpointOptions checkpoints = default,
            string? sessionName = null, string? captureName = null, long? durationSeconds = null)
        {
            if (phase != CaptureState.Idle)
                throw new InvalidOperationException("Arming requires an idle session.");

            if (mode != RecordingMode.Continuous && mode != RecordingMode.FreezeOnHitch)
                throw new ArgumentOutOfRangeException(nameof(mode));
            if (durationSeconds.HasValue && (mode != RecordingMode.Continuous ||
                !CanSchedule(durationSeconds.Value, Clock.ReadTicks())))
                throw new ArgumentOutOfRangeException(nameof(durationSeconds));
            long nextGeneration = checked(generation + 1);
            long nextCapture = checked(captureNumber + 1);
            // Finish reservation before reading the recording start tick or attaching any sampling callbacks.
            if (checkpoints.Enabled && (InstallationRoot == null || !checkpoints.Fits(Clock.ReadTicks(), Clock.Frequency)))
                throw new ArgumentOutOfRangeException(nameof(checkpoints), CheckpointOptions.Guidance);
            if (!automated) captureName = CaptureName;
            var reservation = Allocate(automated);
            var reference = reservation.CaptureReference(nextCapture);
            planned = null;
            lockedFormat = null;
            if (InstallationRoot != null)
            {
                try
                {
                    planned = CheckpointDestination.Create(InstallationRoot, reservation.Reference, Clock.UtcAnchor.ToLocalTime(),
                        sessionName ?? SessionName, reference, captureName, sessionDirectory);
                }
                catch (CheckpointPathException) when (!automated)
                {
                    warn?.Invoke("Recording path exceeds the portability budget. Saving may be impossible.");
                }
            }
            var first = new CaptureSegment(Id, Guid.NewGuid(), nextGeneration, 1, Clock.ReadTicks(),
                captureRef: reference);
            if (checkpoints.Enabled && !checkpoints.Fits(first.StartTicks, Clock.Frequency))
                throw new ArgumentOutOfRangeException(nameof(checkpoints), CheckpointOptions.Guidance);
            Mode = mode;
            History = new CaptureHistory(first, Clock.Frequency, mode, Detect())
            {
                SessionName = SessionName, CaptureName = captureName, Scenario = automated ? null : Scenario
            };
            CurrentSegment = first;
            generation = nextGeneration;
            lastHeartbeat = null;
            if (attach != null || durationSeconds.HasValue)
            {
                phase = CaptureState.Arming;
                try
                {
                    if (attach != null) attach(sampling = new CaptureSampling(this));
                    if (History != null && sampling?.Counters != null)
                        History.Catalog = sampling.Counters.Catalog;
                    if (!disposed && durationSeconds is long seconds)
                    {
                        long start = Clock.ReadTicks();
                        if (!CanSchedule(seconds, start) || checkpoints.Enabled && !checkpoints.Fits(start, Clock.Frequency))
                            throw new ArgumentOutOfRangeException(nameof(durationSeconds));
                        first = new CaptureSegment(Id, first.CaptureId, nextGeneration, 1, start, captureRef: reference);
                        History!.Schedule(first, seconds);
                        CurrentSegment = first;
                    }
                }
                catch (Exception setupError)
                {
                    if (phase == CaptureState.Arming)
                    {
                        try
                        {
                            Retire(null);
                        }
                        catch (Exception cleanupError)
                        {
                            throw new AggregateException(setupError, cleanupError);
                        }
                    }
                    throw;
                }
                if (disposed)
                    throw new ObjectDisposedException(nameof(CaptureSession));
            }
            // Commit only after setup succeeds. A failed first arm leaves its persisted number consumed.
            allocation = reservation;
            captureNumber = nextCapture;
            Checkpoints = checkpoints.Enabled ? new CheckpointSchedule(first.StartTicks, Clock.Frequency, checkpoints, warn, submit: submitCheckpoint) : null;
            phase = CaptureState.Armed;
            if (nextCapture == 1 && reservation.Warning != null)
                warn?.Invoke("Sounding " + reservation.Reference + ". " + reservation.Warning);
        }

        internal void StartSegment()
        {
            if (!IsSampling)
                throw new InvalidOperationException("A segment requires a recording capture.");
            long ticks = Clock.ReadTicks();
            if (!CompleteTail(ticks))
                ChangeSegment(ticks, CurrentSegment!.Boundary);
        }

        private void ChangeSegment(long ticks, FrameBoundary? boundary)
        {
            var current = CurrentSegment!;
            var next = new CaptureSegment(Id, current.CaptureId, current.Generation, checked(current.Number + 1), ticks, boundary, current.CaptureRef);
            lastHeartbeat = null;
            History!.StartSegment(next);
            CurrentSegment = next;
        }

        internal bool Mark(MarkerKind kind = MarkerKind.Manual)
        {
            if (!IsSampling || kind == MarkerKind.Manual && External) return false;
            long now = Clock.ReadTicks();
            if (CompleteTail(now)) return false;
            if (kind == MarkerKind.Manual) History!.Bookmark(now, Clock.Frequency);
            else History!.Mark(now, kind);
            return true;
        }

        internal bool ManualBookmark(Guid target, string? label, string? category, string note)
        {
            if (!IsSampling || External || target != CaptureId) return false;
            long now = Clock.ReadTicks();
            if (CompleteTail(now)) return false;
            History!.Bookmark(now, Clock.Frequency, label, category, note);
            return true;
        }

        internal Bookmark? MarkControlled(Guid controller, Guid target, string? label, string? category, string? note,
            DateTimeOffset requested, DateTimeOffset received)
        {
            if (!IsSampling || Controller != controller || CaptureId != target) return null;
            long now = Clock.ReadTicks();
            return CompleteTail(now) ? (Bookmark?)null :
                History!.Bookmark(now, Clock.Frequency, label, category, note, requested, received);
        }

        // Both input paths must pin the capture and the phase selected for End.
        // Reject before assigning a marker number, including at the exact Tail cutoff.
        internal string? MarkPhase(Guid? controller, Guid target, PhaseAction action, string? id,
            string? label, string? category, string? note, out PhaseStart start, out Bookmark marker,
            DateTimeOffset? requested = null, DateTimeOffset? received = null)
        {
            start = default;
            marker = default;
            if (!IsSampling) return "invalid_recorder_state";
            if (CaptureId != target) return "capture_mismatch";
            if (Controller != controller) return "controller_mismatch";
            long now = Clock.ReadTicks();
            if (CompleteTail(now)) return "invalid_recorder_state";
            var history = History!;
            var phases = history.Phases;
            string? error = phases.Check(action, id, label);
            if (error != null) return error;
            if (action == PhaseAction.End)
            {
                var opening = phases.Active!.Start.Marker;
                label = opening.Label;
                category = opening.Category;
            }
            marker = history.Bookmark(now, Clock.Frequency, label, category, note, requested, received);
            start = action == PhaseAction.Begin ? phases.Begin(marker) : phases.End(marker);
            return null;
        }

        /// <summary>Closes the last observed interval before freezing at a scheduled update.</summary>
        internal void Heartbeat(CaptureSampling source, FrameBoundary boundary, bool skipped)
        {
            if (!IsSampling || source != sampling) return;
            long now = Clock.ReadTicks();
            if (now > History!.TailEndTicks)
            {
                CompleteTail(now);
                return;
            }
            var current = CurrentSegment!;
            MarkerKind? change = null;
            var mission = source.Mission?.Observe(now, Clock.Frequency,
                !lastHeartbeat.HasValue || current.Boundary != boundary || skipped, out change) ?? default;
            History.ScriptsHash ??= source.Mission?.Hash;
            if (current.Boundary == null)
            {
                // The first observed edge selects the source. Arm-to-edge is not a frame.
                CurrentSegment = new CaptureSegment(Id, current.CaptureId, current.Generation,
                    current.Number, current.StartTicks, boundary, current.CaptureRef);
                History.SetInitialBoundary(CurrentSegment);
            }
            else if (current.Boundary != boundary || skipped)
            {
                ChangeSegment(now, boundary);
                History.Mark(now, current.Boundary != boundary ? MarkerKind.BoundaryChanged : MarkerKind.FrameSkipped);
            }
            if (change.HasValue)
            {
                if (lastHeartbeat.HasValue && (change == MarkerKind.SceneChanged || change == MarkerKind.ClockReset))
                    ChangeSegment(now, boundary);
                History.Mark(now, change.Value);
            }
            long? previous = lastHeartbeat;
            lastHeartbeat = now;
            if (previous.HasValue)
                SampleFrame(source, previous.Value, now, null, mission);
            else if (now == History.TailEndTicks || now >= History.Deadline)
                CompleteTail(now);
        }

        /// <summary>Initiates the manual tail unless the recording already reached cutoff.</summary>
        internal bool Freeze(Guid? controller = null)
        {
            if (Controller != controller || State != CaptureState.Armed)
                return false;
            long now = Clock.ReadTicks();
            if (!CompleteTail(now)) History!.BeginTail(now);
            return true;
        }

        /// <summary>Stops at the observed time, preserving an interrupted Run's cause through publication retry.</summary>
        internal bool Stop(Guid? controller = null, bool interrupted = false)
        {
            if (Controller != controller || !IsSampling)
                return false;
            long now = Clock.ReadTicks();
            if (!CompleteTail(now))
            {
                if (interrupted && History!.Deadline.HasValue) History.RunCutoffReason = "user_interrupted";
                Retire(now, exporting: controller.HasValue);
            }
            return true;
        }

        internal bool Cancel() => Cancel(null, out _);

        internal bool Cancel(Guid? controller, out double elapsed)
        {
            elapsed = 0;
            if (Controller != controller || !IsSampling) return false;
            // Use one monotonic observation for eligibility and the released duration.
            long now = Clock.ReadTicks();
            if (CompleteTail(now)) return false;
            elapsed = (now - History!.StartTicks) / (double)Clock.Frequency;
            Retire(null, release: now);
            return true;
        }

        /// <summary>Checks both deadlines each LateUpdate, independently of control polling and checkpoints.</summary>
        internal void PollTail()
        {
            if (IsSampling && (History!.TailEndTicks.HasValue || History.Deadline.HasValue))
                CompleteTail(Clock.ReadTicks());
        }

        /// <summary>A protected tail has a fixed endpoint. A Run records the actual update, including overshoot.</summary>
        private bool CompleteTail(long ticks)
        {
            long? end = History!.TailEndTicks;
            if (History.Deadline is long deadline && ticks >= deadline && !(end <= ticks))
            {
                History.RunCutoffReason = "scheduled";
                Retire(ticks);
                return true;
            }
            if (!end.HasValue || ticks < end.Value)
                return false;
            Retire(end.Value, CaptureCompletion.TailElapsed);
            return true;
        }

        /// <summary>Counts measured frame time independently of the elapsed recording clock.</summary>
        internal void SampleFrame(CaptureSampling source, long start, long end, Func<long?>? readMemory, MissionReading mission = default)
        {
            if (!IsSampling || source != sampling)
                return;
            var history = History!;
            if (end > history.TailEndTicks)
            {
                CompleteTail(end);
                return;
            }
            history.RecordFrame(start, end, mission, source.Counters);
            try
            {
                if (source.Counters != null && history.MemorySampleDue(end))
                    history.RecordCounters(end, new MemoryCounters(source.Counters));
                else if (readMemory != null && history.MemorySampleDue(end))
                    history.RecordMemory(end, readMemory());
            }
            finally
            {
                if (IsSampling && source == sampling && (end == history.TailEndTicks || end >= history.Deadline))
                    CompleteTail(end);
            }
        }

        /// <summary>Seals the original cutoff before sampler detachment or checkpoint drain can delay review.</summary>
        private void Retire(long? cutoff, CaptureCompletion reason = CaptureCompletion.Stopped,
            long? release = null, bool exporting = false)
        {
            if (IsSampling)
            {
                closingTarget = CurrentSegment;
                terminalStart = History!.StartTicks;
                terminalEnd = cutoff ?? release ?? (Destination != null ? Clock.ReadTicks() : terminalStart);
                terminal = disposed ? "interrupted" : release.HasValue ? "cancelled" : exporting ? null : "completed";
            }
            if (cutoff.HasValue)
            {
                if (History!.Deadline.HasValue) History.RunCutoffReason ??= "early_stop";
                History!.Phases.Truncate(cutoff.Value, CurrentSegment!.Number, reason);
            }
            pendingCutoff = cutoff;
            completion = reason;
            phase = CaptureState.Closing;
            History!.Seal();
            RetryCleanup();
        }

        // Keep failed detachments available for retry. Only successful cleanup publishes Frozen or Idle.
        internal void RetryCleanup()
        {
            if (phase != CaptureState.Closing)
                return;
            // Cancel, failed setup, and unload abandon publication even if an external provider
            // keeps its callback. A pending Stop or elapsed tail needs its history for retry.
            if (!pendingCutoff.HasValue || disposed)
            {
                History = null;
                CurrentSegment = null;
            }
            if (releasing)
                return;
            releasing = true;
            try
            {
                sampling?.Release();
                sampling = null;
                // Closing detaches sampling immediately. The checkpoint worker keeps
                // its own sealed data and the original identity until completion.
                if (!disposed && Checkpoints?.Busy == true) return;
                if (pendingCutoff.HasValue && !disposed)
                    Frozen = new FrozenCapture(CurrentSegment!, History!, Clock.Timebase, pendingCutoff.Value, completion)
                    {
                        Controller = Controller,
                        ControllerName = ControllerName,
                        Takeover = Takeover,
                        Checkpoints = Checkpoints,
                        Destination = Destination
                    };
                if (terminal != null && Destination != null && closingTarget != null)
                    Outcomes.Record(Destination, closingTarget, Clock.Timebase, terminalStart, terminalEnd, terminal, Checkpoints);
                terminal = null;
                CurrentSegment = null;
                History = null;
                pendingCutoff = null;
                closingTarget = null;
                phase = Frozen == null ? CaptureState.Idle : CaptureState.Frozen;
                if (Frozen == null) ClearOwnership();
                if (disposed)
                    phase = CaptureState.Disposed;
            }
            finally
            {
                releasing = false;
            }
        }

        internal CaptureExport? BeginExport(Guid captureId, Guid? controller = null)
        {
            if (State != CaptureState.Frozen || Frozen!.LastSegment.CaptureId != captureId)
                return null;
            if (Controller != controller) return null;
            Frozen.Destination = LockDestination();
            Frozen.Format = lockedFormat!.Value;
            ExportGeneration++;
            writer = new CaptureExport(Frozen);
            return writer;
        }

        internal bool Finish(Guid captureId, Guid? controller = null) =>
            Controller == controller && Frozen?.PublishedPath != null && !Frozen.Annotations.Dirty && ReleaseFrozen(captureId);
        // Only the explicit third choice in the manual Finish prompt may skip saving.
        internal bool FinishWithoutChanges(Guid captureId) =>
            !External && Frozen?.PublishedPath != null && ReleaseFrozen(captureId);
        internal bool Discard(Guid captureId, Guid? controller = null) =>
            Controller == controller && ReleaseFrozen(captureId, discard: true);

        private bool ReleaseFrozen(Guid captureId, bool discard = false)
        {
            if (State != CaptureState.Frozen || Frozen!.LastSegment.CaptureId != captureId)
                return false;
            if (discard) Outcomes.Record(Frozen, "discarded");
            Frozen = null;
            writer = null;
            ClearOwnership();
            phase = CaptureState.Idle;
            return true;
        }

        public void Dispose()
        {
            disposed = true;
            if (phase == CaptureState.Closing)
            {
                RetryCleanup();
                Outcomes.Close(warn);
                return;
            }
            if (History != null)
                Retire(null);
            Outcomes.Close(warn);
            Frozen = null;
            writer = null;
            phase = CaptureState.Disposed;
        }
    }
}
