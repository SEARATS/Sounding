// Sounding · Session timebase
//
// Purpose
//   Relate monotonic observations to one UTC anchor across all recordings in a session.
// Responsibilities
//   Keep the live tick source separate from the conversion values retained for export.

using System;
using System.Diagnostics;

namespace Sounding
{
    internal sealed class SessionClock
    {
        private readonly Func<long> readTicks;

        /// <summary>Pairs the system stopwatch with a UTC anchor at session creation.</summary>
        internal SessionClock() : this(Stopwatch.GetTimestamp, Stopwatch.Frequency, DateTimeOffset.UtcNow) { }

        /// <summary>Samples the origin once and requires a positive number of ticks per second.</summary>
        internal SessionClock(Func<long> readTicks, long frequency, DateTimeOffset utcAnchor)
        {
            if (frequency <= 0)
                throw new ArgumentOutOfRangeException(nameof(frequency));

            this.readTicks = readTicks;
            Timebase = new CaptureTimebase(readTicks(), frequency, utcAnchor.ToUniversalTime());
        }

        internal CaptureTimebase Timebase { get; }
        internal long OriginTicks => Timebase.OriginTicks;
        internal long Frequency => Timebase.Frequency;
        internal DateTimeOffset UtcAnchor => Timebase.UtcAnchor;
        /// <summary>Returns the source timestamp before subtracting the session origin.</summary>
        internal long ReadTicks() => readTicks();
        /// <summary>Converts an absolute source timestamp to whole microseconds since session creation.</summary>
        internal long ToMicroseconds(long timestamp) => Timebase.ToMicroseconds(timestamp);
    }

    // A frozen reader can convert timestamps after the live clock provider has been released.
    internal readonly struct CaptureTimebase
    {
        /// <summary>Copies the origin, tick rate, and UTC anchor without retaining the live provider.</summary>
        internal CaptureTimebase(long originTicks, long frequency, DateTimeOffset utcAnchor)
        {
            OriginTicks = originTicks;
            Frequency = frequency;
            UtcAnchor = utcAnchor;
        }

        internal long OriginTicks { get; }
        internal long Frequency { get; }
        internal DateTimeOffset UtcAnchor { get; }

        /// <summary>Rejects pre-origin timestamps and truncates elapsed time to whole microseconds.</summary>
        internal long ToMicroseconds(long timestamp)
        {
            if (timestamp < OriginTicks)
                throw new ArgumentOutOfRangeException(nameof(timestamp));

            // Convert only on export. Widen before scaling so long sessions retain whole microseconds.
            decimal elapsed = (decimal)timestamp - OriginTicks;
            return (long)(elapsed * 1_000_000m / Frequency);
        }
    }
}
