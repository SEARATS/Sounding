using System;

namespace Sounding
{
    internal enum CaptureState { Idle, Arming, Armed, Tail, Closing, Frozen, Writing, Disposed }

    // Immutable so a retained record keeps its identity across segment changes and re-arms.
    internal sealed class CaptureSegment
    {
        internal CaptureSegment(Guid sessionId, Guid captureId, long generation, long number, long startTicks,
            FrameBoundary? boundary = null)
        {
            SessionId = sessionId;
            CaptureId = captureId;
            Generation = generation;
            Number = number;
            StartTicks = startTicks;
            Boundary = boundary;
        }

        internal Guid SessionId { get; }
        internal Guid CaptureId { get; }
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
        private CaptureCompletion completion;
        private long generation;
        private long? lastHeartbeat;

        internal CaptureSession(SessionClock clock, Action<CaptureSampling>? attach = null)
        {
            Clock = clock;
            this.attach = attach;
        }

        internal Guid Id { get; } = Guid.NewGuid();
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

        internal void StartCapture()
        {
            if (phase != CaptureState.Idle)
                throw new InvalidOperationException("Arming requires an idle session.");

            long nextGeneration = checked(generation + 1);
            var first = new CaptureSegment(Id, Guid.NewGuid(), nextGeneration, 1, Clock.ReadTicks());
            History = new CaptureHistory(first, Clock.Frequency);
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
            phase = CaptureState.Armed;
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
            var next = new CaptureSegment(Id, current.CaptureId, current.Generation, checked(current.Number + 1), ticks, boundary);
            lastHeartbeat = null;
            History!.StartSegment(next);
            CurrentSegment = next;
        }

        internal bool Mark(MarkerKind kind = MarkerKind.Manual)
        {
            if (!IsSampling) return false;
            long now = Clock.ReadTicks();
            if (CompleteTail(now)) return false;
            History!.Mark(now, kind);
            return true;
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
                    current.Number, current.StartTicks, boundary);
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

        internal bool Freeze()
        {
            if (State != CaptureState.Armed)
                return false;
            History!.BeginTail(Clock.ReadTicks());
            return true;
        }

        internal bool Stop()
        {
            if (!IsSampling)
                return false;
            long now = Clock.ReadTicks();
            if (!CompleteTail(now))
                Retire(now);
            return true;
        }

        internal bool Cancel()
        {
            if (!IsSampling)
                return false;
            if (History!.TailEndTicks.HasValue && CompleteTail(Clock.ReadTicks()))
                return false;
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
                phase = Frozen == null ? CaptureState.Idle : CaptureState.Frozen;
                if (disposed)
                    phase = CaptureState.Disposed;
            }
            finally
            {
                releasing = false;
            }
        }

        internal CaptureExport? BeginExport(Guid captureId)
        {
            if (State != CaptureState.Frozen || Frozen!.LastSegment.CaptureId != captureId)
                return null;
            writer = new CaptureExport(Frozen);
            return writer;
        }

        internal bool Finish(Guid captureId) => ReleaseFrozen(captureId);
        internal bool Discard(Guid captureId) => ReleaseFrozen(captureId);

        private bool ReleaseFrozen(Guid captureId)
        {
            if (State != CaptureState.Frozen || Frozen!.LastSegment.CaptureId != captureId)
                return false;
            Frozen = null;
            writer = null;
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
