// Sounding · Session timeline tests
//
// Purpose
//   Detect clock reads while idle and drift between recordings or segments.
// Responsibilities
//   Replay a known clock across two captures and check exported offsets and invalid inputs.

using Sounding;

internal static class CaptureTimelineFixture
{
    /// <summary>Checks shared identity boundaries, elapsed microseconds, and idle clock access.</summary>
    internal static void Run()
    {
        const long origin = 42_000_000;
        const long frequency = 3_000_000;
        long ticks = origin;
        int reads = 0;
        long ReadTicks()
        {
            reads++;
            return ticks;
        }

        var anchor = new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.FromHours(2));
        var clock = new SessionClock(ReadTicks, frequency, anchor);
        using var startup = new StartupSession(() => { }, clock);
        CaptureSession captures = startup.Captures;
        Check(captures.Id != Guid.Empty && captures.Clock == clock && clock.Frequency == frequency &&
            clock.OriginTicks == origin && clock.UtcAnchor == anchor && clock.UtcAnchor.Offset == TimeSpan.Zero,
            "Session ID, frequency, monotonic origin, or UTC anchor changed.");

        startup.Advance(StartupGate.ReportOwnsInput, true);
        for (int i = 0; i < 10_000; i++)
            startup.Advance(StartupGate.Ready, false);
        Check(reads == 1 && captures.CurrentSegment == null, "Idle or rejected input read the capture clock or armed.");
        ExpectFailure<InvalidOperationException>(captures.StartSegment);

        ticks = origin + 3_750_001;
        startup.Advance(StartupGate.Ready, true);
        CaptureSegment first = Active(captures);
        Check(first.SessionId == captures.Id && first.CaptureId != Guid.Empty && first.Generation == 1 &&
            first.Number == 1 && first.StartTicks == ticks && reads == 2, "First arm did not establish its identity and start tick.");
        ExpectFailure<InvalidOperationException>(captures.StartCapture);

        ticks += 159_000;
        long sample = clock.ReadTicks();
        captures.StartSegment(); // A source change can coincide with the last observation.
        CaptureSegment second = Active(captures);
        Check(second.SessionId == first.SessionId && second.CaptureId == first.CaptureId &&
            second.Generation == first.Generation && second.Number == 2 && second.StartTicks == sample,
            "Segment switch lost the capture identity or moved its boundary.");

        Check(startup.Advance(StartupGate.Ready, true) == ArmResult.CaptureRetained &&
            captures.CurrentSegment == second && reads == 4, "Repeated Arm changed the capture or sampled the clock.");
        Check(captures.Cancel() && captures.CurrentSegment == null && reads == 5, "Cancel did not use one cutoff observation.");
        ticks = origin + 12_000_002;
        startup.Advance(StartupGate.Ready, true);
        CaptureSegment rearmed = Active(captures);
        Check(rearmed.SessionId == first.SessionId && rearmed.CaptureId != first.CaptureId &&
            rearmed.Generation == 2 && rearmed.Number == 1 && first.Number == 1 && reads == 6,
            "Re-arm reused a capture identity or changed the retained segment.");
        startup.Dispose();
        Check(captures.CurrentSegment == null, "Teardown retained the active segment.");

        long[] timestamps = { origin, first.StartTicks, sample, second.StartTicks, rearmed.StartTicks };
        long[] exported = timestamps.Select(clock.ToMicroseconds).ToArray();
        Check(exported.SequenceEqual(new long[] { 0, 1_250_000, 1_303_000, 1_303_000, 4_000_000 }) && reads == 6,
            "Export must retain the session origin, round down, preserve equal timestamps, and use recorded ticks.");

        const long ninetyDaysInSeconds = 90L * 24 * 60 * 60;
        Check(clock.ToMicroseconds(origin + ninetyDaysInSeconds * frequency + 2) == ninetyDaysInSeconds * 1_000_000,
            "Long-session conversion overflowed or rounded up.");
        var otherFrequency = new SessionClock(() => origin, 32_768, anchor);
        Check(otherFrequency.ToMicroseconds(origin + 32_767) == 999_969,
            "A frequency below one MHz lost fractional microseconds before scaling.");
        var microsecondClock = new SessionClock(() => 0, 1_000_000, anchor);
        Check(microsecondClock.ToMicroseconds(long.MaxValue) == long.MaxValue,
            "A representable timestamp lost precision at the export limit.");
        ExpectFailure<ArgumentOutOfRangeException>(() => clock.ToMicroseconds(origin - 1));
        ExpectFailure<ArgumentOutOfRangeException>(() => new SessionClock(ReadTicks, 0, anchor));
        using var next = new StartupSession(() => { }, new SessionClock(ReadTicks, frequency, anchor.AddDays(1)));
        Check(next.Captures.Id != captures.Id && next.Captures.Clock.ToMicroseconds(ticks) == 0,
            "A new session reused an identity or a time origin.");

        Console.WriteLine($"PASS capture timeline: session-relative us [{string.Join(", ", exported)}], two captures, and zero idle clock reads");
    }

    /// <summary>Requires a current segment before checking its identity and start tick.</summary>
    private static CaptureSegment Active(CaptureSession session) =>
        session.CurrentSegment ?? throw new InvalidDataException("Expected an active capture segment.");

    /// <summary>Requires the expected exception for an invalid timeline operation.</summary>
    private static void ExpectFailure<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidDataException($"Expected {typeof(T).Name}.");
    }

    /// <summary>Identifies the failed clock or identity expectation.</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException(message);
    }
}
