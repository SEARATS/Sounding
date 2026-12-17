// Sounding · Phase lifecycle tests
//
// Purpose
//   Catch unwanted stack changes at boundaries, handoff, and cutoff.
// Responsibilities
//   Exercise early and elapsed endings, repeated phase names, ownership, and fixed limits.

using System.Diagnostics;
using System.Text.Json;
using Sounding;
using static WriterFixture;

internal static class PhaseLifecycleFixture
{
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    /// <summary>Checks both recording modes and capacity independently of marker retention.</summary>
    internal static void Run()
    {
        foreach (var mode in new[] { RecordingMode.Continuous, RecordingMode.FreezeOnHitch })
        {
            Cutoff(mode, early: false);
            Cutoff(mode, early: true);
        }
        Capacity();
        Console.WriteLine("PASS phase boundaries, Tail cutoffs, segment changes, takeover, capacity, and retention");
    }

    /// <summary>Exercises boundaries across segments and takeover through explicit Stop or tail expiry.</summary>
    private static void Cutoff(RecordingMode mode, bool early)
    {
        long now = 100;
        var owner = Guid.NewGuid();
        var context = new ScenarioContext(ScenarioKind.MainMenu);
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, Epoch),
            sampling => source = sampling, reserve: () => new SessionAllocation(1, null), detect: () => context);
        session.StartControlled(owner, null, null, null, null, mode);
        var capture = session.CaptureId!.Value;
        var history = session.History!;
        var phases = history.Phases;
        string? Mark(PhaseAction action, string? id = null, string? note = null) =>
            session.MarkPhase(owner, capture, action, id, "A", null, note, out _, out _, Epoch, Epoch);

        now = 110;
        Check(Mark(PhaseAction.Begin, note: "outbound") == null, "Begin rejected.");
        foreach (var next in new[] { new ScenarioContext(ScenarioKind.Loading),
            new ScenarioContext(ScenarioKind.Scenario, "Scenario A"), new ScenarioContext(ScenarioKind.MainMenu),
            new ScenarioContext(ScenarioKind.Loading), new ScenarioContext(ScenarioKind.Scenario, "Scenario B") })
        {
            context = next;
            now += 10;
            session.PollScenario();
        }
        now = 300;
        session.StartSegment();
        Check(history.Transitions == 5 && phases.Depth == 1 && phases[0].Start.Marker.Segment == 1 &&
            Mark(PhaseAction.Begin, note: "opening") == null, "Changed hierarchy across scenarios or gap.");
        now = 310;
        session.StartSegment();
        source.SampleFrame(now, now += 50);
        if (mode == RecordingMode.Continuous) Check(session.Freeze(owner), "Manual Freeze failed.");
        Check(session.State == CaptureState.Tail && phases.Depth == 2, "Freeze closed open phases.");
        now++;
        Check(Mark(PhaseAction.End, "P0002", "closing") == null && Mark(PhaseAction.Begin) == null,
            "Tail boundaries refused.");
        var child = phases[1];
        Check(child.State == PhaseState.Completed && child.Start.Marker.Note == "opening" &&
            child.End?.Note == "closing" && child.End?.Reference == "M0003" && child.Start.Marker.Segment == 2 &&
            child.EndSegment == 3 && child.DurationTicks == 61 && child.Cutoff == null,
            "Explicitly completed child lost one of its boundaries.");

        long end = early ? 1_000 : 2_360;
        now = end;
        if (early)
        {
            Check(session.TakeManualControl(capture) && phases.Depth == 2 && session.Stop(),
                "Manual takeover lost the live hierarchy.");
        }
        else
        {
            // No heartbeat since Freeze. The deadline wins even at the exact boundary.
            Check(Mark(PhaseAction.End, "P0003") == "invalid_recorder_state", "End at cutoff was accepted.");
        }
        var frozen = session.Frozen!;
        Check(frozen.CutoffTicks == end && phases.Depth == 0 && frozen.Bookmarks.Count == 4 &&
            child.State == PhaseState.Completed && frozen.History.Phases == phases, "Changed explicit boundaries.");
        foreach (var phase in new[] { phases[0], phases[2] })
            Check(phase.State == PhaseState.Truncated && phase.End == null && phase.EndTicks == end &&
                phase.EndSegment == 3 && phase.Cutoff == (early ? CaptureCompletion.Stopped : CaptureCompletion.TailElapsed),
                "Incorrect cutoff or invented End marker.");
        Check(session.Discard(capture, early ? null : owner) && session.Frozen == null, "Discard retained the data.");
        session.StartControlled(owner, null, null, null, null, mode);
        Check(Mark(PhaseAction.Begin) == "capture_mismatch" && session.History!.Phases.Count == 0,
            "Old capture changed the new hierarchy.");
        capture = session.CaptureId!.Value;
        Check(Mark(PhaseAction.Begin) == null && session.History!.Phases[0].Start.Id == "P0001" &&
            session.Cancel(owner, out _) && session.History == null, "Cancel or phase numbering crossed captures.");
    }

    /// <summary>Checks stack depth and record limits and retention of accepted boundaries.</summary>
    private static void Capacity()
    {
        long now = 0;
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, Epoch),
            sampling => source = sampling, reserve: () => new SessionAllocation(1, null));
        session.StartCapture(RecordingMode.Continuous);
        var capture = session.CaptureId!.Value;
        var history = session.History!;
        var phases = history.Phases;
        string? Begin() => session.MarkPhase(null, capture, PhaseAction.Begin, null, "same", "UI", "open",
            out _, out _);
        string? End() => session.MarkPhase(null, capture, PhaseAction.End, phases.Active!.Start.Id, null, null,
            "close", out _, out _);

        long allocated = AllocationCheck.Begin();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < 248; i++)
        {
            now++;
            Check(Begin() == null && End() == null, "Early capacity failure.");
        }
        for (int i = 0; i < 8; i++) Check(Begin() == null, "Depth eight was rejected.");
        var elapsed = Stopwatch.GetElapsedTime(start);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(phases.Count == 256 && phases.Depth == 8 && Begin() == "phase_capacity_reached" &&
            session.Mark() && history.Bookmarks.Newest.Reference == "M0505",
            "Wrong precedence or rejection consumed a marker.");

        var commands = new RecorderCommands(".", new CaptureWriter(), () => Epoch);
        commands.Observe(session);
        var snapshot = commands.Current;
        void Sample(int count)
        {
            for (int i = 0; i < count; i++)
            {
                source.SampleFrame(now, now += 50);
                Check(!commands.Observe(session), "A sample requested new control publication.");
            }
        }
        // Warm the complete rollover path before measuring steady-state sampling.
        Sample(10_000);
        long before = AllocationCheck.Begin();
        Sample(100_000);
        long steady = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(steady == 0, $"Sampling allocated {steady} bytes.");
        Check(history.Automatic.Overwritten > 0 && history.Frames.Overwritten > 0,
            "Expected both history rings to wrap.");
        for (int i = 0; i < 513; i++) Check(session.Mark(), "Bookmark blocked at capacity.");
        for (int i = 0; i < 8; i++)
            Check(End() == null && Begin() == "phase_capacity_reached", "End restored phase capacity.");
        Check(commands.Observe(session) && history.Bookmarks.Overwritten > 512 && phases.Depth == 0 &&
            history.Bookmarks.Newest.Reference == "M1026", "Rollover changed retention or marker numbering.");
        for (int i = 0; i < 256; i++)
        {
            var phase = phases[i];
            Check(phase.Start.Id == $"P{i + 1:D4}" && phase.Start.Marker.Reference ==
                $"M{(i < 248 ? 2 * i + 1 : 497 + i - 248):D4}" && phase.Start.Marker.Note == "open" &&
                phase.End?.Note == "close" && phase.State == PhaseState.Completed, "Phase lost after rollover.");
        }
        var bytes = snapshot.Encode(new ControlSettings(true, []), "0.9.0", "game", "unity");
        var stack = JsonSerializer.Deserialize<JsonElement>(bytes).GetProperty("active_phases");
        Check(stack.GetArrayLength() == 8 && stack[7].GetProperty("phase_id").GetString() == "P0256" &&
            ControlSnapshot.CanReplace(bytes), "A queued snapshot changed after End.");
        Console.WriteLine($"  504 boundaries, {elapsed.TotalMilliseconds:F3} ms, {allocated} B allocated including " +
            $"bookmarks. Depth eight, 100000 samples, {steady} B, no snapshot changes, {bytes.Length} B snapshot.");
    }
}
