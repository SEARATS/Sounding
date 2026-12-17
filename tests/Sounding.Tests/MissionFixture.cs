// Sounding · Mission timing tests
//
// Purpose
//   Detect incorrect build binding and rates that bridge a pause, rewind, or failed read.
// Responsibilities
//   Supply controlled game time and compare live, exported, and reopened readings.

using Sounding;
using UnityEngine.SceneManagement;

internal static class MissionFixture
{
    private static double elapsed;
    private static float speed;
    private static bool failed;
    private static int reads;

    public static double missionElapsedTime
    {
        get
        {
            reads++;
            return failed ? throw new InvalidOperationException() : elapsed;
        }
    }
    public static float TimeCompression => speed;
    /// <summary>Reports a pause when the synthetic time scale is zero.</summary>
    public static bool IsPaused() => speed == 0;

    /// <summary>Checks qualification, requested and achieved rates, recovery, scene re-entry, and allocation.</summary>
    internal static void Run()
    {
        static void Require(bool value, string problem)
        {
            if (!value) throw new InvalidDataException(problem);
        }

        long now = 0;
        CaptureSampling? active = null;
        var binding = MissionBinding.Bind(MissionBinding.QualifiedHash, typeof(MissionFixture));
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch), s =>
        {
            active = s;
            s.Mission = new MissionClock(s, Task.FromResult(binding));
        });
        void Pulse(double seconds, float requested)
        {
            now += 20;
            elapsed = seconds;
            speed = requested;
            active!.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        }

        session.StartCapture();
        var history = session.History!;
        var frames = history.Frames;
        MissionReading Last() => frames[frames.Count - 1].Mission;
        Pulse(0, 0);
        SceneManager.Switch(true);
        Pulse(100, 0);
        Pulse(100, 0);
        Require(Last().Status == MissionStatus.Paused && Last().Achieved == null && Last().Requested == 0,
            "Pause generated a play interval.");
        Pulse(100, 1);
        Pulse(100.02, 1);
        Require(Math.Abs(Last().Achieved!.Value - 1) < 1e-9, "Wrong real-time speed.");
        Pulse(100.02, 5);
        Require(Last().Achieved == null, "Mixed different speed settings.");
        Pulse(100.10, 5);
        Require(Last().Requested == 5 && Math.Abs(Last().Achieved!.Value - 4) < 1e-9, "Conflated requested and achieved.");
        var old = session.CurrentSegment;
        Pulse(1, 5);
        Require(session.CurrentSegment != old && history.Markers[history.Markers.Count - 1].Kind == MarkerKind.ClockReset,
            "Reset retained the previous segment.");
        failed = true;
        Pulse(1.02, 5);
        Require(Last().Status == MissionStatus.ReadFailed && Last().Achieved == null && session.Mark(),
            "A clock fault stopped frames, invented a rate, or lost manual control.");
        failed = false;
        SceneManager.Switch(false);
        Pulse(0, 0);
        Pulse(0, 0);
        Require(Last().Status == MissionStatus.OutsideMission, "Read the mission clock on the menu.");
        SceneManager.Switch(true);
        Pulse(0, 1);
        Pulse(0.02, 1);
        Require(Last().Achieved == 1, "Next mission reused earlier readings.");

        // Both scene events can arrive between heartbeats, with no intervening menu reading.
        SceneManager.Switch(false);
        SceneManager.Switch(true);
        failed = true;
        Pulse(0, 1);
        var reloaded = session.CurrentSegment;
        failed = false;
        Pulse(0, 1);
        Require(session.CurrentSegment == reloaded && Last().Seconds == 0 && Last().Achieved == null,
            "A failed first read carried the previous mission's clock into the new scene.");
        Pulse(0.02, 1);
        Require(Last().Achieved == 1, "Play did not resume from the new scene's first valid reading.");

        int before = reads;
        long start = AllocationCheck.Begin();
        for (int i = 0; i < 10000; i++) Pulse(0.04 + i * 0.02, 1);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Require(reads == before + 10000 && bytes == 0, $"Mission path allocated {bytes} bytes or read more than once.");
        Pulse(201, 0);
        SceneManager.Switch(false);
        Pulse(0, 0);
        SceneManager.Switch(true);
        Pulse(201, 0);
        Pulse(201, 0);
        Require(Last().AwaitingClock && Last().Seconds == 201 && Last().Status == MissionStatus.Paused,
            "A repeated briefing value was lost or presented as a fresh mission clock.");
        Pulse(0, 0);
        Pulse(0, 0);
        Require(!Last().AwaitingClock && Last().Seconds == 0, "A fresh briefing clock stayed hidden.");
        session.Stop();
        Require(!SceneManager.Subscribed && session.Frozen!.ScriptsHash == MissionBinding.QualifiedHash,
            "Missing build identity or scene listener still active.");
        session.Discard(session.Frozen!.LastSegment.CaptureId);

        void CheckRecovery(bool rewind)
        {
            session.StartCapture();
            Pulse(99.98, 1);
            Pulse(100, 1);
            failed = true;
            Pulse(100.02, 1);
            failed = false;
            double recovered = rewind ? 1 : 100.04;
            int expectedSegment = rewind ? 2 : 1;
            Pulse(recovered, 1);
            long recoveryTick = now;
            Pulse(recovered + 0.02, 1);
            session.Stop();

            void Verify(IHistoryView<FrameRecord> rows, IHistoryView<CaptureMarker> markers)
            {
                Require(markers.Count == 2 && markers[0].Kind == MarkerKind.MissionChanged &&
                    markers[1].Kind == (rewind ? MarkerKind.ClockReset : MarkerKind.MissionChanged) &&
                    markers[1].Ticks == recoveryTick && markers[1].Segment.Number == expectedSegment,
                    rewind ? "Missed rewind after a failed read." : "Normal recovery caused a clock reset.");
                Require(rows.Count == (rewind ? 3 : 4) && rows[1].Segment.Number == 1 &&
                    rows[1].EndTicks == recoveryTick - 20 && rows[1].Mission.Status == MissionStatus.ReadFailed &&
                    rows[1].Mission.Seconds == null && rows[1].Mission.Achieved == null,
                    "Lost the failed interval or bridged the reset.");
                if (!rewind)
                    Require(rows[2].StartTicks == rows[1].EndTicks && rows[2].EndTicks == recoveryTick &&
                        rows[2].Mission.Seconds == recovered && rows[2].Mission.Achieved == null,
                        "Calculated a rate across a failed read.");
                var last = rows[rows.Count - 1];
                Require(last.StartTicks == recoveryTick && last.Segment.Number == expectedSegment &&
                    last.Mission.Achieved is double rate && Math.Abs(rate - 1) < 1e-9,
                    "Recovery did not establish a fresh 1x baseline.");
            }

            var frozen = session.Frozen!;
            Verify(frozen.Frames, frozen.Markers);
            var id = frozen.LastSegment.CaptureId;
            long selected = frozen.Frames[frozen.Frames.Count - 1].Number;
            string root = WriterFixture.Scratch();
            try
            {
                string path = WriterFixture.Save(session, root, "Clock recovery", selection: selected);
                Require(session.Finish(id), "Writer retained the recovered capture.");
                var opened = CaptureReader.Open(path);
                Verify(opened.Frames, opened.Markers);
                Require(opened.Manifest.CaptureId == id.ToString("N") && opened.Selected?.Number == selected &&
                    opened.Manifest.Segments.Length == expectedSegment, "Reopen changed the recovery selection or segments.");
            }
            finally { Directory.Delete(root, true); }
        }

        CheckRecovery(rewind: false);
        CheckRecovery(rewind: true);
        binding = MissionBinding.Bind(MissionBinding.QualifiedHash.Substring(0, 12), typeof(MissionFixture));
        session.StartCapture();
        before = reads;
        Pulse(0, 1);
        Pulse(1, 1);
        Require(session.Mark() && session.Stop() && reads == before && session.Frozen!.Frames.Count == 1 &&
            session.Frozen.Frames[0].Mission.Status == MissionStatus.UnknownBuild && session.Frozen.Markers.Count == 1,
            "Unknown hash enabled the adapter or disabled generic capture.");
        Require(MissionBinding.Bind(MissionBinding.QualifiedHash, typeof(object)).Read(true).Status == MissionStatus.BindingFailed,
            "Missing signature did not disable the adapter.");
        SceneManager.Switch(false);
        Console.WriteLine("PASS mission clock: hash and signature gates, pause, 1x, 5x requested vs 4x achieved, resets, failed reads with and without rewind, export and reopen, re-entry, and 10000 allocation-free reads");
    }
}
