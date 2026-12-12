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
            Frequency = frequency;
            UtcAnchor = utcAnchor.ToUniversalTime();
            OriginTicks = readTicks();
        }

        internal long OriginTicks { get; }
        internal long Frequency { get; }
        internal DateTimeOffset UtcAnchor { get; }

        internal long ReadTicks() => readTicks();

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
