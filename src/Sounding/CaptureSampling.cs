using System;
using System.Collections.Generic;

namespace Sounding
{
    // Each arm gets its own callback target. A delayed callback cannot address a later capture.
    internal sealed class CaptureSampling
    {
        private CaptureSession? session;
        private List<IDisposable>? registrations;

        internal CaptureSampling(CaptureSession session) => this.session = session;

        // Register each acquisition immediately so a later setup failure can unwind it.
        internal void Own(IDisposable registration)
        {
            if (session == null)
            {
                registration.Dispose();
                throw new ObjectDisposedException(nameof(CaptureSampling));
            }
            (registrations ??= new List<IDisposable>()).Add(registration);
        }

        internal CounterSet? Counters { get; set; }
        internal MissionClock? Mission { get; set; }

        internal void Heartbeat(FrameBoundary boundary, bool skipped) =>
            session?.Heartbeat(this, boundary, skipped);

        internal void SampleFrame(long start, long end, Func<long?>? readMemory = null) =>
            session?.SampleFrame(this, start, end, readMemory);

        internal void Release()
        {
            // An externally retained callback must not keep the session or a later capture alive.
            session = null;
            Counters = null;
            Mission = null;
            if (registrations == null)
                return;
            List<Exception>? failures = null;
            for (int i = registrations.Count - 1; i >= 0; i--)
            {
                try
                {
                    registrations[i].Dispose();
                    registrations.RemoveAt(i);
                }
                catch (Exception error)
                {
                    (failures ??= new List<Exception>()).Add(error);
                }
            }
            if (failures != null)
                throw new AggregateException("Capture sampling cleanup failed.", failures);
            registrations = null;
        }
    }
}
