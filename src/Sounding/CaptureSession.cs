using System;

namespace Sounding
{
    internal enum CaptureState { Idle, Arming, Armed, Tail, Closing, Frozen, Writing, Disposed }

    // Immutable so a retained record keeps its identity across segment changes and re-arms.
    internal sealed class CaptureSegment
    {
        internal CaptureSegment(Guid sessionId, Guid captureId, long generation, long number, long startTicks,
            FrameBoundary? boundary = null, string? captureRef = null)
        {
            SessionId = sessionId;
            CaptureId = captureId;
            CaptureRef = captureRef;
            Generation = generation;
            Number = number;
            StartTicks = startTicks;
            Boundary = boundary;
        }

        internal Guid SessionId { get; }
        internal Guid CaptureId { get; }
        internal string? CaptureRef { get; }
        internal long Generation { get; }
        internal long Number { get; }
        internal long StartTicks { get; }
        internal FrameBoundary? Boundary { get; }
        internal string? BoundaryLabel => Boundary == FrameBoundary.PlayerLoopStart ? "player_loop_start" :
            Boundary == FrameBoundary.UpdateFallback ? "update_fallback" : null;
        internal bool PossibleFrameMisalignment => Boundary == FrameBoundary.UpdateFallback;
    }

    // The main thread owns transitions. All captures in this session share one clock.
    internal sealed class CaptureSession : IDisposable
    {
        private readonly Action<CaptureSampling>? attach;
        private CaptureSampling? sampling;
        private CaptureExport? writer;
        private CaptureState phase;
        private bool disposed;
        private bool releasing;
        private long? pendingCutoff;
        // A failed cancellation may need another detach attempt after dropping its buffers.
        private CaptureSegment? closingTarget;
        private CaptureCompletion completion;
        private readonly Func<SessionAllocation>? reserve;
        private readonly Action<string>? warn;
        private readonly Func<ScenarioContext>? detect;
        private SessionAllocation? allocation;
        private long captureNumber;
        private long generation;
        private long? lastHeartbeat;

        internal CaptureSession(SessionClock clock, Action<CaptureSampling>? attach = null,
            Guid? sessionId = null, Func<SessionAllocation>? reserve = null, Action<string>? warn = null,
            Func<ScenarioContext>? detect = null)
        {
            Clock = clock;
            this.attach = attach;
            Id = sessionId ?? Guid.NewGuid();
            this.reserve = reserve;
            this.warn = warn;
            this.detect = detect;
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

        internal void StartControlled(Guid controller, string? controllerName, string? sessionName,
            string? captureName, string? scenario, RecordingMode mode = RecordingMode.Continuous)
        {
            if (controller == Guid.Empty || (NameLocked && sessionName != null && sessionName != SessionName))
                throw new InvalidOperationException();
            StartCapture(true, mode);
            Controller = controller;
            ControllerName = controllerName;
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
            Controller = null;
            ControllerName = null;
            warn?.Invoke($"Manual takeover {SessionRef} {CaptureRef} at {transfer.At:O} from {transfer.Previous:D} in {transfer.State}.");
            return true;
        }

        private void ClearOwnership()
        {
            Controller = null;
            ControllerName = CaptureName = Scenario = null;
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
                if (phase == CaptureState.Frozen && writer?.Active == true)
                    return CaptureState.Writing;
                return phase;
            }
        }

        internal RecordingMode ManualMode { get; set; }
        internal RecordingMode Mode { get; private set; }
        internal void StartCapture() => StartCapture(ManualMode);
        internal void StartCapture(RecordingMode mode) => StartCapture(false, mode);
        internal void StartAutomatedCapture() => StartCapture(true, RecordingMode.Continuous);

        private ScenarioContext Detect()
        {
            if (detect == null) return new ScenarioContext(ScenarioKind.Disabled);
            try { return detect(); }
            catch (Exception) { return default; }
        }

        internal void PollScenario()
        {
            if (!IsSampling || detect == null) return;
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

        private void StartCapture(bool automated, RecordingMode mode)
        {
            if (phase != CaptureState.Idle)
                throw new InvalidOperationException("Arming requires an idle session.");

            if (mode != RecordingMode.Continuous && mode != RecordingMode.FreezeOnHitch)
                throw new ArgumentOutOfRangeException(nameof(mode));
            long nextGeneration = checked(generation + 1);
            long nextCapture = checked(captureNumber + 1);
            // Finish reservation before reading the recording start tick or attaching any sampling callbacks.
            var reservation = Allocate(automated);
            var first = new CaptureSegment(Id, Guid.NewGuid(), nextGeneration, 1, Clock.ReadTicks(),
                captureRef: reservation.CaptureReference(nextCapture));
            Mode = mode;
            History = new CaptureHistory(first, Clock.Frequency, mode, Detect()) { SessionName = SessionName };
            CurrentSegment = first;
            generation = nextGeneration;
            lastHeartbeat = null;
            if (attach != null)
            {
                phase = CaptureState.Arming;
                sampling = new CaptureSampling(this);
                try
                {
                    attach(sampling);
                    if (History != null && sampling?.Counters != null)
                        History.Catalog = sampling.Counters.Catalog;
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

        internal Bookmark? MarkControlled(Guid controller, Guid target, string? label, string? category, string? note,
            DateTimeOffset requested, DateTimeOffset received)
        {
            if (!IsSampling || Controller != controller || CaptureId != target) return null;
            long now = Clock.ReadTicks();
            return CompleteTail(now) ? (Bookmark?)null :
                History!.Bookmark(now, Clock.Frequency, label, category, note, requested, received);
        }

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
            else if (now == History.TailEndTicks)
                CompleteTail(now);
        }

        internal bool Freeze(Guid? controller = null)
        {
            if (Controller != controller || State != CaptureState.Armed)
                return false;
            History!.BeginTail(Clock.ReadTicks());
            return true;
        }

        internal bool Stop(Guid? controller = null)
        {
            if (Controller != controller || !IsSampling)
                return false;
            long now = Clock.ReadTicks();
            if (!CompleteTail(now))
                Retire(now);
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
            Retire(null);
            return true;
        }

        internal void PollTail()
        {
            if (IsSampling && History!.TailEndTicks.HasValue)
                CompleteTail(Clock.ReadTicks());
        }

        private bool CompleteTail(long ticks)
        {
            long? end = History!.TailEndTicks;
            if (!end.HasValue || ticks < end.Value)
                return false;
            Retire(end.Value, CaptureCompletion.TailElapsed);
            return true;
        }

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
                if (IsSampling && source == sampling && end == history.TailEndTicks)
                    CompleteTail(end);
            }
        }

        private void Retire(long? cutoff, CaptureCompletion reason = CaptureCompletion.Stopped)
        {
            if (IsSampling) closingTarget = CurrentSegment;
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
                if (pendingCutoff.HasValue && !disposed)
                    Frozen = new FrozenCapture(CurrentSegment!, History!, Clock.Timebase, pendingCutoff.Value, completion);
                sampling = null;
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
            NameLocked = true;
            ExportGeneration++;
            writer = new CaptureExport(Frozen);
            return writer;
        }

        internal bool Finish(Guid captureId, Guid? controller = null) =>
            Controller == controller && Frozen?.PublishedPath != null && ReleaseFrozen(captureId);
        internal bool Discard(Guid captureId, Guid? controller = null) =>
            Controller == controller && ReleaseFrozen(captureId);

        private bool ReleaseFrozen(Guid captureId)
        {
            if (State != CaptureState.Frozen || Frozen!.LastSegment.CaptureId != captureId)
                return false;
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
                return;
            }
            if (History != null)
                Retire(null);
            Frozen = null;
            writer = null;
            phase = CaptureState.Disposed;
        }
    }
}
