using System;

namespace Sounding
{
    // Immutable so a retained record keeps its identity across segment changes and re-arms.
    internal sealed class CaptureSegment
    {
        internal CaptureSegment(Guid sessionId, Guid captureId, long generation, long number, long startTicks)
        {
            SessionId = sessionId;
            CaptureId = captureId;
            Generation = generation;
            Number = number;
            StartTicks = startTicks;
        }

        internal Guid SessionId { get; }
        internal Guid CaptureId { get; }
        internal long Generation { get; }
        internal long Number { get; }
        internal long StartTicks { get; }
    }

    // The main thread owns transitions. All captures in this session share one clock.
    internal sealed class CaptureSession
    {
        private long generation;

        internal CaptureSession(SessionClock clock) => Clock = clock;

        internal Guid Id { get; } = Guid.NewGuid();
        internal SessionClock Clock { get; }
        internal CaptureSegment? CurrentSegment { get; private set; }
        internal CaptureHistory? History { get; private set; }

        internal void StartCapture()
        {
            if (CurrentSegment != null)
                throw new InvalidOperationException("A capture is already active.");

            long nextGeneration = checked(generation + 1);
            var first = new CaptureSegment(Id, Guid.NewGuid(), nextGeneration, 1, Clock.ReadTicks());
            History = new CaptureHistory(first, Clock.Frequency);
            CurrentSegment = first;
            generation = nextGeneration;
        }

        internal void StartSegment()
        {
            var current = CurrentSegment ?? throw new InvalidOperationException("A segment requires an active capture.");
            var next = new CaptureSegment(Id, current.CaptureId, current.Generation, checked(current.Number + 1), Clock.ReadTicks());
            History!.StartSegment(next);
            CurrentSegment = next;
        }

        internal void EndCapture()
        {
            CurrentSegment = null;
            History = null;
        }
    }
}
