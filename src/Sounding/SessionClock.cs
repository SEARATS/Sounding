using System;
using System.Diagnostics;

namespace Sounding
{
    internal sealed class SessionClock
    {
        private readonly Func<long> readTicks;

        internal SessionClock() : this(Stopwatch.GetTimestamp, Stopwatch.Frequency, DateTimeOffset.UtcNow) { }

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
        internal long ReadTicks() => readTicks();
        internal long ToMicroseconds(long timestamp) => Timebase.ToMicroseconds(timestamp);
    }

    // A frozen reader can convert timestamps after the live clock provider has been released.
    internal readonly struct CaptureTimebase
    {
        internal CaptureTimebase(long originTicks, long frequency, DateTimeOffset utcAnchor)
        {
            OriginTicks = originTicks;
            Frequency = frequency;
            UtcAnchor = utcAnchor;
        }

        internal long OriginTicks { get; }
        internal long Frequency { get; }
        internal DateTimeOffset UtcAnchor { get; }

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
