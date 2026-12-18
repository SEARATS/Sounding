// -----------------------------------------------------------------------------
// Sounding
// Checkpoint scheduling fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify that an opted-in checkpoint schedule follows fixed capture deadlines and drains sealed work on release.
//
// Responsibilities
//   Detect unexpected allocation, lost or duplicated checkpoints, and premature release when publishing or failing.
//
// -----------------------------------------------------------------------------

using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Sounding;
using static WriterFixture;

internal static class CheckpointFixture
{
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    /// <summary>Exercises checkpoint configuration, cadence, storage failures, sampling, and manual or controlled release.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            Options();
            Schedule(root, false);
            Schedule(root, true);
            DelayedFailure(root);
            Failures(root);
            if (OperatingSystem.IsWindows()) Denied(root);
            Sampling(root);
            Cutoffs(root);
            TimedCutoff(root, "exact");
            TimedCutoff(root, "stall");
            TimedCutoff(root, "detached");
            TimedCutoff(root, "drain");
            foreach (string action in new[] { "stop", "cancel" }) InFlight(root, action);
            Console.WriteLine("PASS opt-in checkpoints, fixed deadlines, unavailable storage, lock lifetime, and pending releases");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Parses a synthetic control request tied to the current capture, controller, and state revision.</summary>
    private static ControlRequest Request(string command, CaptureSession session, Guid controller,
        long sequence, long revision, object parameters) =>
        ControlRequest.Parse(JsonSerializer.SerializeToUtf8Bytes(new
        {
            file_type = "sounding.external_control.request", schema_version = "1.0", command,
            request_guid = Guid.NewGuid(), session_guid = session.Id, controller_guid = controller,
            sequence, capture_guid = session.CaptureId, expected_state_revision = revision,
            created_at = Epoch, expires_at = Epoch.AddSeconds(10), parameters
        }), Epoch)!;

    /// <summary>Checks opt-in defaults, bounds for checkpoints and timed runs, and checkpoint deadline overflow.</summary>
    private static void Options()
    {
        using var session = new CaptureSession(new SessionClock(() => 0, 1000, Epoch));
        CheckpointOptions Parse(object parameters, bool valid)
        {
            var request = Request("start", session, Guid.NewGuid(), 1, 1, parameters);
            Check(valid ? request.Invalid == null : request.Invalid == "invalid_parameters", "Checkpoint option validation.");
            return request.Checkpoints;
        }
        Check(!Parse(new { }, true).Enabled, "Enabled by default.");
        foreach (object interval in new object[] { -1, 0, 29, 30.5, "30s", "30", true, ulong.MaxValue })
            Parse(new { checkpoint_interval = interval }, false);
        foreach (object limit in new object[] { -1, 0, 1.5, "30", 481, ulong.MaxValue })
            Parse(new { checkpoint_interval = 30, checkpoint_limit = limit }, false);
        Parse(new { checkpoint_limit = 30 }, false);
        Parse(new { checkpoint_limit = 120 }, false);
        foreach (object seconds in new object[] { -1, 0, 1.5, "30", true, ulong.MaxValue })
            Parse(new { duration_seconds = seconds }, false);
        Parse(new { duration_seconds = 1, mode = "freeze-on-hitch" }, false);
        Parse(new { duration_seconds = 1 }, true);
        Check(Parse(new { checkpoint_interval = 30 }, true).Limit == 30 &&
            Parse(new { checkpoint_interval = 31, checkpoint_limit = 1 }, true).Limit == 1 &&
            Parse(new { checkpoint_interval = 60, checkpoint_limit = 480 }, true).Limit == 480,
            "Interval or limit boundary.");
        long max = long.MaxValue / 1000;
        Check(new CheckpointOptions(max).Fits(0, 1000) && !new CheckpointOptions(max + 1).Fits(0, 1000) &&
            !new CheckpointOptions(max).Fits(1000, 1000), "Overflowing deadline accepted.");
        session.StartCapture();
        session.PollCheckpoints();
        Check(session.Checkpoints == null && session.History!.Measurements.Valid == 0 && session.Cancel(), "Disabled work.");
    }

    /// <summary>
    /// Checks a timed run at the exact deadline, after a stall, through the recorder's tail poll alone, and while a checkpoint drains.
    /// </summary>
    private static void TimedCutoff(string root, string scenario)
    {
        long now = 1000;
        CaptureSampling sampler = null!;
        Task<string>? held = null;
        var owner = Guid.NewGuid();
        using var session = new CaptureSession(new SessionClock(() => now, 1000, Epoch),
            s => { sampler = s; now += 500; }, reserve: () => new SessionAllocation(23, null),
            submitCheckpoint: work => held = new Task<string>(work))
            { InstallationRoot = Directory.CreateDirectory(Path.Combine(root, scenario)).FullName };
        now += 8000;
        session.StartControlled(owner, null, null, null, null, checkpoints: new(30), durationSeconds: 60);
        var history = session.History!;
        long first = now;
        var schedule = session.Checkpoints!;
        Check(first == 9500 && history.StartTicks == first && history.Deadline == first + 60000 &&
            schedule.NextTicks == first + 30000, "Setup or admission counted toward Run.");
        for (int n = 1; n <= 119; n++)
        {
            now += 500;
            var mission = n < 20 ? new MissionReading(MissionStatus.Paused, 150, 0) :
                new MissionReading(MissionStatus.Playing, n < 80 ? 150 + n * 5 : n - 80, n < 80 ? 10 : 1);
            if (n == 80) session.StartSegment();
            else session.SampleFrame(sampler, now - 500, now, null, mission);
            session.PollCheckpoints();
            Check(session.State == CaptureState.Armed && schedule.Busy == (n == 60 || scenario == "drain" && n > 60),
                "Hitch, pause, rewind, or acceleration changed scheduling.");
            if (n == 60 && scenario != "drain")
            {
                held!.RunSynchronously();
                session.PollCheckpoints();
                Check(schedule.Completed == 1 && schedule.NextTicks == first + 60000, "First deadline lost.");
            }
        }
        now = first + (scenario is "stall" or "drain" ? 62000 : 60000);
        long cutoff = now;
        if (scenario == "exact") sampler.SampleFrame(now - 500, now);
        else if (scenario == "stall") session.PollCheckpoints();
        else session.PollTail();
        if (scenario == "drain")
        {
            Check(session.State == CaptureState.Closing && !session.IsSampling, "Sampling extended during drain.");
            now += 9000;
            held!.RunSynchronously();
        }
        session.PollCheckpoints();
        var checkpoint = CheckpointReader.Open(held!.GetAwaiter().GetResult());
        long gap = cutoff - first - (long)history.TotalTicks;
        Check(checkpoint.CutoffTicks == first + 30000 && session.State == CaptureState.Frozen &&
            session.Controller == owner && session.Frozen!.PublishedPath == null && session.Frozen.CutoffTicks == cutoff &&
            history.RunCutoffReason == "scheduled" && schedule is { Completed: 1, Skipped: 0, Busy: false } &&
            gap == (scenario == "exact" ? 500 : cutoff - first - 59000), "Run cutoff, coverage, or ownership changed.");
        now += 5000;
        for (int i = 0; i < 10000; i++) session.PollTail();
        Check(session.Frozen!.CutoffTicks == cutoff && session.External, "Repeated timed cutoff.");
        Console.WriteLine($"  Run {scenario} requested 60 s, actual {(cutoff - first) / 1000} s, " +
            $"overshoot {(cutoff - first - 60000) / 1000} s, gap {gap} ms, one checkpoint at 30 s, and owned Frozen.");
    }

    /// <summary>Checks fixed deadlines and sequence gaps when a worker is free or held across due times.</summary>
    private static void Schedule(string root, bool busy)
    {
        long now = 120;
        Task<string>? held = null;
        string location = Directory.CreateDirectory(Path.Combine(root, busy ? "busy" : "idle")).FullName;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, Epoch),
            reserve: () => new SessionAllocation(42, null),
            submitCheckpoint: work => held = new Task<string>(work)) { InstallationRoot = location };
        session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(60));
        var schedule = session.Checkpoints!;
        void At(long seconds)
        {
            now = 120 + seconds * 1000;
            session.PollCheckpoints();
        }
        string Complete()
        {
            Check(held != null && schedule.Busy && !held.IsCompleted, "Missing sealed work.");
            held!.RunSynchronously();
            string path = held.GetAwaiter().GetResult();
            held = null;
            session.PollCheckpoints();
            return path;
        }

        At(59);
        Check(!session.NameLocked && !schedule.Busy, "Early attempt.");
        At(60);
        Check(session.NameLocked && session.CaptureNameLocked && !Directory.Exists(session.Destination!.DirectoryPath),
            "The lock must precede storage work.");
        string first = Complete();
        At(120);
        At(180);
        Check(schedule.Skipped == 1 && session.Mark(), "Writer pressure displaced sampling.");
        Complete();
        At(240);
        if (!busy) Complete();
        At(290);
        At(375);
        string path = Complete();
        if (!busy)
        {
            var data = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(path, "manifest.json")));
            Check(Path.GetFileName(path) == "0006" && data.GetProperty("scheduled_ticks").GetInt64() == 360120 &&
                data.GetProperty("cutoff_ticks").GetInt64() == 375120 &&
                data.GetProperty("delay_ticks").GetInt64() == 15000 && data.GetProperty("skipped_checkpoints").GetInt64() == 2,
                "The delayed cutoff moved the schedule.");
        }
        Check(schedule.NextTicks == 420120 && schedule.Skipped == (busy ? 3 : 2), "Incorrect count or catch-up.");
        At(420);
        Complete();
        string sequence = string.Join(",", Directory.GetDirectories(session.Destination!.DirectoryPath)
            .Select(Path.GetFileName).Order());
        Check(sequence == (busy ? "0001,0002,0004,0007" : "0001,0002,0004,0006,0007"), "Sequence gaps lost.");
        Check(session.Stop() && session.Discard(session.CaptureId!.Value) && Directory.Exists(first) &&
            session.NameLocked && !session.CaptureNameLocked, "Release lost the session or a checkpoint.");
        Console.WriteLine($"  Stall through 375 seconds, busy={busy}, {sequence}, {schedule.Skipped} skipped.");
    }

    /// <summary>Checks that a held publication failure preserves the prior checkpoint and resumes on a future deadline.</summary>
    private static void DelayedFailure(string root)
    {
        long now = 0;
        Task<string>? held = null;
        CaptureSampling source = null!;
        var folder = Directory.CreateDirectory(Path.Combine(root, "delayed"));
        using var session = new CaptureSession(new SessionClock(() => now, 1000, Epoch), s => source = s,
            reserve: () => new SessionAllocation(43, null),
            submitCheckpoint: work => held = new Task<string>(work)) { InstallationRoot = folder.FullName };
        session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(30));
        var schedule = session.Checkpoints!;
        source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        void Advance(int seconds)
        {
            for (int i = 0; i < seconds * 50; i++)
            {
                now += 20;
                source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
                session.PollCheckpoints();
            }
        }
        Advance(30);
        held!.RunSynchronously();
        string first = Path.Combine(held.GetAwaiter().GetResult(), "manifest.json");
        byte[] original = File.ReadAllBytes(first);
        Advance(30);
        var second = held;
        Advance(90);
        Check(held == second && schedule is { Completed: 1, Skipped: 3, Busy: true } &&
            session.History!.TotalFrames == 7500, "A slow writer queued work or blocked frame sampling.");
        var collision = Path.Combine(session.Destination!.DirectoryPath, "0002");
        File.WriteAllText(collision, "occupied");
        second.RunSynchronously();
        session.PollCheckpoints();
        Check(schedule is { Failed: 1, Completed: 1, Busy: false } && File.ReadAllText(collision) == "occupied" &&
            File.ReadAllBytes(first).SequenceEqual(original), "Delayed failure damaged completed output.");
        Advance(30);
        held!.RunSynchronously();
        session.PollCheckpoints();
        Check(Path.GetFileName(held.GetAwaiter().GetResult()) == "0006" && schedule is { Completed: 2, Skipped: 3, Failed: 1 }
            && session.History!.TotalFrames == 9000, "Failed write shifted deadlines or interrupted sampling.");
        Console.WriteLine("  Delayed failure, 9000 frames, three skips, unchanged 0001, and recovery at 0006.");
    }

    /// <summary>Checks recovery from worker contention and filesystem failure, counting only successful writes toward the limit.</summary>
    private static void Failures(string root)
    {
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, Epoch),
            reserve: () => new SessionAllocation(88, null)) { InstallationRoot = root, Format = CaptureFormat.Uncompressed };
        session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(30, 1));
        var schedule = session.Checkpoints!;
        Check(CaptureWriter.TryReserve(), "Writer not released.");
        try
        {
            now = 30000;
            session.PollCheckpoints();
            Check(!session.NameLocked && schedule.Skipped == 1, "Skipped first deadline locked the session.");
        }
        finally { CaptureWriter.ReleaseSlot(); }
        string blocker = Path.Combine(root, "Sounding");
        File.WriteAllText(blocker, "unavailable");
        void Attempt()
        {
            now += 30000;
            session.PollCheckpoints();
            Check(SpinWait.SpinUntil(() => { session.PollCheckpoints(); return !schedule.Busy; }, 10000), "Checkpoint worker timeout.");
        }
        Attempt();
        var destination = session.Destination!;
        Check(schedule.Failed == 1 && schedule.Completed == 0 && schedule.NativeError.HasValue &&
            session.IsSampling && session.NameLocked && session.CaptureNameLocked, "Storage error lost.");
        File.Delete(blocker);
        Attempt();
        Check(schedule.Completed == 1 && schedule.AtLimit && schedule.NextTicks == null && session.Destination == destination &&
            session.Mark() && CapturePanel.CheckpointLabel(session).Contains("Limit reached"), "Limit or lock changed.");
        Attempt();
        Check(schedule is { Completed: 1, Failed: 1, Skipped: 1 } && session.Stop(), "Scheduled past completed limit.");
        var final = Save(session, root, selection: null);
        var reopened = CaptureReader.Open(final);
        Check(final == destination.FinalPath && reopened.Manifest is { CompletedCheckpoints: 1, FailedCheckpoints: 1,
            SkippedCheckpoints: 1, CheckpointLimitReached: true } && session.Finish(session.CaptureId!.Value),
            "Failed count, limit, or destination lost in final.");
        Check(Directory.Exists(Path.Combine(destination.DirectoryPath, "0003")), "Finish removed prior checkpoint.");
        session.StartCapture();
        Check(!session.CaptureNameLocked && session.NameLocked && session.Stop(), "Lock lifetime.");
        string second = Save(session, root, selection: null);
        Check(Path.GetDirectoryName(second) == destination.SessionDirectory, "Second capture moved session.");
        var history = new AllocationHistory();
        history.Scan(Path.Combine(root, "Sounding", "Captures"));
        Check(history.Highest == 88 && history.Warning == null, "Mixed directory and checkpoint history.");
    }

    /// <summary>Denies checkpoint storage on Windows and checks that sampling and later publication can continue.</summary>
    [SupportedOSPlatform("windows")]
    private static void Denied(string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "denied"));
        var restricted = folder.GetAccessControl();
        using var identity = WindowsIdentity.GetCurrent();
        var rule = new FileSystemAccessRule(identity.User!, FileSystemRights.CreateDirectories, AccessControlType.Deny);
        restricted.AddAccessRule(rule);
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, Epoch),
            reserve: () => new SessionAllocation(91, null)) { InstallationRoot = folder.FullName };
        session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(30, 1));
        var schedule = session.Checkpoints!;
        void Attempt()
        {
            now += 30000;
            session.PollCheckpoints();
            Check(SpinWait.SpinUntil(() => { session.PollCheckpoints(); return !schedule.Busy; }, 10000), "Worker timeout.");
        }
        folder.SetAccessControl(restricted);
        try
        {
            Attempt();
            Check(schedule is { Failed: 1, Completed: 0, Error: "permission_denied" } && session.Mark(),
                "Access denial stopped recording or lost its cause.");
        }
        finally
        {
            restricted.RemoveAccessRuleSpecific(rule);
            folder.SetAccessControl(restricted);
        }
        var destination = session.Destination!;
        Attempt();
        Check(schedule is { Failed: 1, Completed: 1 } && session.Destination == destination &&
            Directory.Exists(Path.Combine(destination.DirectoryPath, "0002")), "Access restoration lost the original schedule.");
        Console.WriteLine("  Windows creation denied, then restored at 0002.");
    }

    /// <summary>Measures steady-state allocations before any checkpoint becomes due, with scheduling enabled and disabled.</summary>
    private static void Sampling(string root)
    {
        foreach (bool enabled in new[] { false, true })
        {
            long now = 0;
            CaptureSampling source = null!;
            using var session = new CaptureSession(new SessionClock(() => now, 1000, Epoch),
                s => source = s, reserve: () => new SessionAllocation(90, null)) { InstallationRoot = root };
            long before = GC.GetAllocatedBytesForCurrentThread();
            session.StartCapture(RecordingMode.Continuous, enabled ? new CheckpointOptions(7200) : default);
            long arm = GC.GetAllocatedBytesForCurrentThread() - before;
            void Frames(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    now += 10;
                    source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
                    session.PollCheckpoints();
                }
            }
            Frames(10000);
            var durations = new double[5];
            for (int i = 0; i < durations.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                before = GC.GetAllocatedBytesForCurrentThread();
                Frames(100000);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                durations[i] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / 100000;
                Check(bytes == 0, $"Steady sampling allocated {bytes} bytes.");
            }
            Check(!session.NameLocked && session.Checkpoints?.Busy != true, "Premature work.");
            Console.WriteLine($"  Checkpoints={enabled}, Arm {arm} B, 500000 updates, 0 B, median {durations.Order().ElementAt(2):F1} ns/update.");
        }
    }

    /// <summary>Checks that closing at a deadline suppresses new work while an already sealed checkpoint can finish after the tail.</summary>
    private static void Cutoffs(string root)
    {
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, Epoch),
            reserve: () => new SessionAllocation(18, null)) { InstallationRoot = root };
        foreach (var action in new[] { "tail", "stop", "cancel" })
        {
            long begin = now;
            session.StartCapture(RecordingMode.FreezeOnHitch, new CheckpointOptions(30));
            if (action == "tail")
            {
                now = begin + 28000;
                Check(session.Freeze(), "No manual tail.");
            }
            now = begin + 30000;
            if (action == "cancel") session.Cancel();
            else if (action == "stop") session.Stop();
            session.PollCheckpoints();
            Check(!session.NameLocked && session.Checkpoints?.Busy != true && !session.IsSampling,
                "A coincident termination sealed a checkpoint.");
            if (session.Frozen != null) Check(session.Discard(session.CaptureId!.Value), "Failed release.");
        }
        session.StartCapture(RecordingMode.FreezeOnHitch, new CheckpointOptions(30));
        now += 29000;
        session.Freeze();
        now += 1000;
        session.PollCheckpoints();
        Check(session.State == CaptureState.Tail && session.Checkpoints!.Busy, "Tail missed due checkpoint.");
        now += 1000;
        session.PollTail();
        Check(SpinWait.SpinUntil(() => { session.PollCheckpoints(); return session.State == CaptureState.Frozen; }, 10000) &&
            session.Frozen!.CutoffTicks == now && session.Checkpoints!.Completed == 1 &&
            session.Discard(session.CaptureId!.Value), "Freeze lost in-flight work or shifted the deadline.");
    }

    /// <summary>
    /// Checks that controlled Stop and Cancel defer replies until sealed work drains and preserve replay and cutoff evidence.
    /// Stop also publishes in the format locked by the first checkpoint.
    /// </summary>
    private static void InFlight(string root, string action)
    {
        string installation = Directory.CreateDirectory(Path.Combine(root, action)).FullName;
        long now = 0;
        Task<string>? held = null;
        var controller = Guid.NewGuid();
        using var session = new CaptureSession(new SessionClock(() => now, 1000, Epoch),
            reserve: () => new SessionAllocation(23, null), submitCheckpoint: work => held = new Task<string>(work));
        var commands = new RecorderCommands(installation, new CaptureWriter(), () => Epoch);
        ControlRequest New(string command, object parameters)
        {
            commands.Observe(session);
            return Request(command, session, controller, commands.Next, commands.Current.Revision, parameters);
        }
        ControlReply? Apply(ControlRequest request)
        {
            var admission = commands.Admit(request, session, false);
            return admission.Execute ? commands.Apply(request, session) : admission.Reply;
        }
        Check(Apply(New("start", new { checkpoint_interval = long.MaxValue })) != null &&
            session.State == CaptureState.Idle && session.SessionRef == null, "Overflow armed the recorder.");
        Apply(New("start", new { checkpoint_interval = 30, name = "Trip", session_name = "Lab" }));
        Apply(New("mark", new { begin = true, label = "Checkpoint" }));
        Check(session.History!.Phases.Depth == 1, "Phase missing at checkpoint.");
        now = 30000;
        session.PollCheckpoints();
        var reference = session.CaptureRef;
        session.Format = CaptureFormat.Uncompressed; // The first seal already committed the default ZIP.
        var schedule = session.Checkpoints!;
        var request = New(action, action == "cancel" ? new { confirmed = true } : new { });
        Check(!schedule.Pacing.Draining, "An active recording bypassed the sampling budget.");
        Check(Apply(request) == null && session.State == CaptureState.Closing && session.CaptureRef == reference &&
            commands.PollPublication(session) == null && !session.IsSampling && schedule.Busy && schedule.Pacing.Draining,
            "Closing must stop sampling and drain the sealed checkpoint before release.");
        now += 35000;
        session.PollCheckpoints();
        Check(schedule.Skipped == 0 && session.State == CaptureState.Closing, "Scheduled after cutoff.");
        held!.RunSynchronously();
        string checkpoint = held.GetAwaiter().GetResult();
        var hash = SHA256.HashData(File.ReadAllBytes(Path.Combine(checkpoint, "manifest.json")));
        session.PollCheckpoints();
        ControlReply? reply = null;
        Check(SpinWait.SpinUntil(() => (reply = commands.PollPublication(session)) != null, 10000),
            "The release did not drain.");
        var response = JsonSerializer.Deserialize<JsonElement>(reply!.Encode(new ControlSettings(true, []), "0.9.0",
            "game", "unity", commands.Next, null, null));
        Check(response.GetProperty("outcome").GetString() == "succeeded" &&
            response.GetProperty("result").GetProperty(action == "stop" ? "completed_checkpoints" : "checkpoints_preserved")
                .GetInt32() == 1 && commands.Admit(request, session, false).Reply == reply, "Release evidence or replay lost.");
        if (action == "stop")
        {
            Check(session.State == CaptureState.Frozen && session.Frozen!.CutoffTicks == 30000 &&
                session.Frozen.History.Phases[0].EndTicks == 30000 &&
                session.Frozen.PublishedPath!.EndsWith(".zip", StringComparison.Ordinal) &&
                CaptureReader.Open(session.Frozen.PublishedPath).Manifest.CompletedCheckpoints == 1,
                "Stop did not preserve the format locked by the first checkpoint.");
            Apply(New("discard", new { confirmed = true }));
        }
        Check(session.State == CaptureState.Idle && session.CaptureName == null && session.NameLocked &&
            session.SessionName == "Lab" && SHA256.HashData(File.ReadAllBytes(Path.Combine(checkpoint, "manifest.json")))
                .SequenceEqual(hash), "Release modified the checkpoint or unlocked the session.");
    }
}
