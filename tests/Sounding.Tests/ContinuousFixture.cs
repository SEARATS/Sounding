// Sounding · Continuous recording tests
//
// Purpose
//   Catch unintended freezes and intervals that span changes in mission timing.
// Responsibilities
//   Replay long recordings, context rollover, fallback observations, and mission clock gaps.

using Sounding;
using UnityEngine.SceneManagement;
using static WriterFixture;

internal static class ContinuousFixture
{
    /// <summary>Checks continuous sampling and compares scenario transitions in both recording modes.</summary>
    internal static void Run()
    {
        Intervals();
        Fallbacks();
        Transitions(RecordingMode.FreezeOnHitch);
        Transitions(RecordingMode.Continuous);
        MissionChanges();
        Console.WriteLine("PASS continuous recording, independent retention, scenario transitions, and mission boundaries");
    }

    /// <summary>Exercises frame accounting, hitches, and bounded retention during continuous recording.</summary>
    private static void Intervals()
    {
        const long frequency = 1_000_000;
        long now = 0;
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, frequency, DateTimeOffset.UnixEpoch),
            sampling => source = sampling, reserve: () => new SessionAllocation(1, null));
        void Pulse(long microseconds)
        {
            now += microseconds;
            source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        }

        session.StartCapture();
        Pulse(0);
        Pulse(49_999);
        var manual = session.History!;
        Check(manual.Mode == RecordingMode.FreezeOnHitch && session.State == CaptureState.Armed &&
            manual.Hitches == 0, "Manual mode or the lower threshold changed.");
        Pulse(50_000);
        long trigger = now;
        Pulse(50_001);
        Check(session.State == CaptureState.Tail && manual.Hitches == 2 && manual.TriggerTicks == trigger &&
            manual.TailEndTicks == trigger + 2 * frequency && session.Cancel(), "Manual hitch changed the cutoff.");

        Throws<ArgumentOutOfRangeException>(() => session.StartCapture((RecordingMode)255));
        session.ManualMode = RecordingMode.Continuous;
        session.StartCapture();
        var history = session.History!;
        Pulse(0);
        Pulse(49_999);
        Pulse(50_000);
        Pulse(50_001);
        Check(history.Mode == RecordingMode.Continuous && history.Hitches == 2 && history.Automatic.Count == 2 &&
            !history.Frames[0].IsHitch && history.Frames[1].IsHitch && history.Frames[2].IsHitch &&
            history.Automatic[0].Ticks == history.Frames[1].EndTicks && history.Automatic[1].Ticks == now &&
            history.Automatic[1].Kind == MarkerKind.Hitch && session.Mark(), "Wrong threshold, marker, or bookmark.");
        var views = new CaptureViews(64) { OverlayVisible = true };
        views.Refresh(session);
        Check(views.LastSecond.Hitches == 2 && views.Plot.Peaks.FrameMs > 50, "The graph missed the initial hitches.");

        // Every subsequent interval is exactly 50 ms. Both rings must wrap under live sampling.
        const int total = CaptureHistory.FrameCapacity + 17;
        long before = AllocationCheck.Begin();
        for (int i = 3; i < total; i++) Pulse(50_000);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(bytes == 0, $"Continuous frame ingestion allocated {bytes} bytes.");
        Check(session.State == CaptureState.Armed && history.TriggerTicks == null && history.TailEndTicks == null &&
            history.TotalFrames == total && history.Hitches == total - 1 && history.TailFrameDrops == 0 &&
            history.TotalTicks == (ulong)total * 50_000 && history.WorstTicks == 50_001 && history.AboveBudget == total &&
            history.Frames.Count == 4096 && history.Frames.Overwritten == 17 &&
            history.Frames[0].Number == 18 && history.Frames[4095].Number == total,
            "Hitches stopped recording or raw rollover changed cumulative accounting.");
        var automatic = history.Automatic;
        Check(automatic.Count == 512 && automatic.Overwritten == total - 1 - 512 &&
            history.Bookmarks.Count == 1 && history.Bookmarks.Overwritten == 0 &&
            history.Bookmarks[0].Reference == "M0001" && history.Bookmarks[0].Frame == 3,
            "An automatic event displaced a bookmark.");
        for (int i = 0; i < automatic.Count; i++)
        {
            var frame = history.Frames[history.Frames.Count - automatic.Count + i];
            Check(automatic[i].Kind == MarkerKind.Hitch && automatic[i].Ticks == frame.EndTicks &&
                automatic[i].Frame == frame.Number && automatic[i].Start == frame.StartTicks &&
                automatic[i].Segment.Boundary == FrameBoundary.PlayerLoopStart && frame.Counters.MainThread.Value == null,
                "A retained unexplained hitch lost its timing or frame boundary.");
        }
        views.Refresh(session);
        Check(views.State == CaptureState.Armed && views.LastSecond.Hitches == 20 && views.Plot.Peaks.FrameMs == 50,
            "The live graph stopped updating through repeated hitches.");

        for (int i = 0; i < 514; i++) Check(session.Mark(), "A full bookmark ring stopped accepting marks.");
        Check(history.Bookmarks.Count == 512 && history.Bookmarks.Overwritten == 3 &&
            history.Bookmarks[0].Reference == "M0004" && history.Bookmarks[511].Reference == "M0515" &&
            automatic.Overwritten == total - 1 - 512 && history.Markers.Count == 1024 &&
            history.Markers[511].Kind == MarkerKind.Hitch && history.Markers[512].Kind == MarkerKind.Manual &&
            history.Markers[511].Ticks == history.Markers[512].Ticks,
            "Bookmark rollover disturbed automatic events or reused a reference.");
        session.PollScenario();
        Check(history.InitialContext.Kind == ScenarioKind.Disabled && history.Transitions == 0 &&
            session.Stop() && session.Frozen!.CutoffTicks == now && session.Frozen.TotalFrames == total &&
            session.Frozen.Hitches == total - 1, "Stop lost counts or changed the cutoff.");
        Console.WriteLine($"  {total} frames, {total - 1} hitches, 17 raw overwrites, {automatic.Overwritten} automatic " +
            $"overwrites, 3 bookmark overwrites, and {bytes} managed bytes during continuous rollover.");
    }

    /// <summary>Checks unavailable or unsafe scenario details against the fallback display and recorded evidence.</summary>
    private static void Fallbacks()
    {
        foreach (var (kind, expected) in new[]
        {
            (ScenarioKind.MainMenu, "Main menu"), (ScenarioKind.Loading, "Loading"),
            (ScenarioKind.Scenario, "Scenario"), (ScenarioKind.CampaignMission, "Campaign mission"),
            (ScenarioKind.MissionEditor, "Mission editor"), (ScenarioKind.Disabled, "Detection disabled"),
            (ScenarioKind.Unknown, "Unknown")
        })
        {
            var context = new ScenarioContext(kind);
            Check(context.Kind == kind && context.Title == null && context.Display == expected,
                "A fallback invented a title or lost the detected context. " + kind);
        }
        foreach (var kind in new[] { ScenarioKind.Scenario, ScenarioKind.CampaignMission })
        {
            const string title = "Mer Baltique · 海";
            var context = new ScenarioContext(kind, title);
            Check(context.Title == title && context.Display == title, "Localized title lost.");
        }
        foreach (string unsafeTitle in new[]
        {
            @"C:\Users\Example\Scenarios\run.ini", "/home/example/scenarios/run.ini",
            "", "   ", "Title\nSecond line", "Embedded\0control", new string('a', 129)
        })
        {
            var context = new ScenarioContext(ScenarioKind.Scenario, unsafeTitle);
            Check(context.Title == null && context.Display == "Scenario" && context.Context == "scenario" &&
                context.Status == "detected", "Unsafe title retained or confirmed context lost.");
        }
        string limit = new string('a', 128);
        Check(new ScenarioContext(ScenarioKind.Scenario, limit).Title == limit, "Rejected a title at the display limit.");

        using var session = new CaptureSession(new SessionClock(() => 0, 1000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(1, null), detect: () => throw new InvalidOperationException());
        session.StartCapture();
        session.PollScenario();
        Check(session.IsSampling && session.History!.InitialContext.Kind == ScenarioKind.Unknown &&
            session.History.Transitions == 0, "Unavailable detection prevented recording or invented a transition.");
    }

    /// <summary>Exercises confirmed changes and marker rollover without losing the initial or most recent context.</summary>
    private static void Transitions(RecordingMode mode)
    {
        long now = 0;
        int reads = 0;
        var detected = new ScenarioContext(ScenarioKind.MainMenu);
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            sampling => source = sampling, reserve: () => new SessionAllocation(1, null),
            detect: () => { reads++; return detected; });
        var owner = Guid.NewGuid();
        now = 8_250;
        session.StartControlled(owner, null, null, null, "Benchmark", mode);
        var history = session.History!;
        Check(history.Mode == mode && reads == 1 && history.InitialContext.Kind == ScenarioKind.MainMenu &&
            history.Transitions == 0, "Capture did not start at Main menu.");
        source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        now += 10;
        source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        Check(reads == 1, "A measured callback performed scenario detection.");

        void Observe(int seconds, ScenarioKind kind, string? title, int count, bool change)
        {
            now = history.StartTicks + seconds * 1000L;
            var previous = history.LatestContext;
            detected = new ScenarioContext(kind, title);
            session.PollScenario();
            Check(history.Transitions == count && history.Automatic.Count == count &&
                session.Scenario == "Benchmark" && history.InitialContext.Kind == ScenarioKind.MainMenu,
                "Scenario summary drifted at second " + seconds);
            if (!change) return;
            var marker = history.Automatic[count - 1];
            Check(marker.Kind == MarkerKind.ScenarioChanged && marker.Ticks == now &&
                marker.Segment.Number == session.CurrentSegment!.Number &&
                marker.Previous.Kind == previous.Kind && marker.Previous.Title == previous.Title &&
                marker.Current.Kind == kind && marker.Current.Title == title,
                "Transition lost source, target, timestamp, or segment at second " + seconds);
        }

        Observe(15, ScenarioKind.Loading, null, 1, true);
        Observe(32, ScenarioKind.Scenario, null, 2, true);
        Observe(33, ScenarioKind.Scenario, "Scenario A", 2, false);
        Observe(34, ScenarioKind.Unknown, null, 2, false);
        Check(history.LatestContext.Title == "Scenario A", "A temporary detection failure erased the improved title.");
        now = history.StartTicks + 759_000;
        session.StartSegment();
        Observe(760, ScenarioKind.MainMenu, null, 3, true);
        Observe(785, ScenarioKind.Loading, null, 4, true);
        Observe(802, ScenarioKind.Scenario, "Scenario B", 5, true);
        Check(history.LatestContext.Title == "Scenario B" && history.Automatic[4].Segment.Number == 2,
            "Wrong latest context at 13 minutes and 22 seconds.");

        for (int i = 0; i < 512; i++) session.Mark(MarkerKind.PanelShown);
        Check(history.Automatic.Overwritten == 5 && history.Automatic[0].Kind == MarkerKind.PanelShown,
            "Scenario markers did not use the automatic ring.");
        source.SampleFrame(now, now += 50);
        Check(history.Automatic[511].Kind == MarkerKind.Hitch && history.Automatic[511].Current.Title == "Scenario B",
            "A hitch lost its current scenario after transition rollover.");
        if (mode == RecordingMode.Continuous)
            Check(session.State == CaptureState.Armed && session.Stop(owner), "Scenario activity stopped continuous recording.");
        else
        {
            Check(session.State == CaptureState.Tail, "Scenario activity suppressed the hitch trigger.");
            now += 2000;
            session.PollTail();
        }
        var frozen = session.Frozen!;
        int sealedReads = reads;
        session.PollScenario();
        Check(reads == sealedReads && frozen.Mode == mode && frozen.Transitions == 5 &&
            frozen.InitialContext.Kind == ScenarioKind.MainMenu && frozen.LatestContext.Title == "Scenario B" &&
            session.Scenario == "Benchmark", "Rollover or sealing lost independent scenario evidence.");
        Check(session.Discard(session.CaptureId!.Value, owner), "Could not release the scenario capture.");
        session.StartCapture();
        Check(session.Scenario == null && session.History!.InitialContext.Title == "Scenario B" &&
            session.History.Transitions == 0, "Scenario override or transition count leaked into the next recording.");
    }

    private static class Mission
    {
        public static double missionElapsedTime { get; set; }
        public static float TimeCompression { get; set; }
        /// <summary>Models a paused mission as zero requested compression.</summary>
        public static bool IsPaused() => TimeCompression == 0;
    }

    /// <summary>Checks pausing, scene changes, rewinds, and recovery without timing across gaps.</summary>
    private static void MissionChanges()
    {
        bool previous = SceneManager.InMission;
        try
        {
            SceneManager.Switch(true);
            long now = 0;
            CaptureSampling source = null!;
            var binding = MissionBinding.Bind(MissionBinding.QualifiedHash, typeof(Mission));
            using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch), sampling =>
            {
                source = sampling;
                sampling.Mission = new MissionClock(sampling, Task.FromResult(binding));
            }, reserve: () => new SessionAllocation(1, null));
            session.StartCapture(RecordingMode.Continuous);
            var history = session.History!;
            void Pulse(double seconds, int interval = 20, bool gap = false)
            {
                Mission.missionElapsedTime = seconds;
                now += interval;
                source.Heartbeat(FrameBoundary.PlayerLoopStart, gap);
            }
            Mission.TimeCompression = 1;
            Pulse(100);
            Pulse(100.02);
            Mission.TimeCompression = 0;
            Pulse(100.02, 50);
            var hitch = history.Automatic[history.Automatic.Count - 1];
            Check(history.Frames[1].Mission.Status == MissionStatus.Paused && history.Frames[1].IsHitch &&
                hitch.Kind == MarkerKind.Hitch && hitch.Mission.Seconds == 100.02 && hitch.Mission.Requested == 0 &&
                history.Frames[1].Mission.Achieved == null && session.State == CaptureState.Armed,
                "Paused hitch lost context, invented a rate, or froze the recording.");
            SceneManager.Switch(false);
            SceneManager.Switch(true);
            Mission.TimeCompression = 1;
            Pulse(1);
            Check(session.CurrentSegment!.Number == 2 && history.Frames.Count == 2 &&
                history.Automatic[history.Automatic.Count - 1].Kind == MarkerKind.SceneChanged,
                "One scene change and clock rewind created multiple boundaries or a bridging interval.");
            Pulse(1.02);
            Pulse(.1);
            Check(session.CurrentSegment!.Number == 3 && history.Frames.Count == 3 &&
                history.Automatic[history.Automatic.Count - 1].Kind == MarkerKind.ClockReset, "Same-scene rewind lost.");
            Pulse(.12, gap: true);
            Pulse(.14);
            Check(session.CurrentSegment!.Number == 4 && history.Frames.Count == 4 &&
                history.Frames[3].Segment.Number == 4 && history.Frames[3].EndTicks - history.Frames[3].StartTicks == 20 &&
                history.Automatic[history.Automatic.Count - 1].Kind == MarkerKind.FrameSkipped,
                "Sampling did not recover after the measurement gap.");
        }
        finally { SceneManager.Switch(previous); }
    }
}
