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
    public static bool IsPaused() => speed == 0;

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

        int before = reads;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) Pulse(0.04 + i * 0.02, 1);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Require(reads == before + 10000 && bytes == 0, $"Mission path allocated {bytes} bytes or read more than once.");
        session.Stop();
        Require(!SceneManager.Subscribed && session.Frozen!.ScriptsHash == MissionBinding.QualifiedHash,
            "Missing build identity or scene listener still active.");
        session.Discard(session.Frozen!.LastSegment.CaptureId);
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
        Console.WriteLine("PASS mission clock: hash and signature gates, pause, 1x, 5x requested vs 4x achieved, resets, failed read, re-entry, and 10000 allocation-free reads");
    }
}
