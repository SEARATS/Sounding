// Sounding · Phase recovery tests
//
// Purpose
//   Detect invented endpoints, combined checkpoint totals, and accepted corruption.
// Responsibilities
//   Recover interrupted recordings, compare later evidence, and damage disposable copies.

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Sounding;
using static WriterFixture;

internal static class PhaseRecoveryFixture
{
    private const long Cutoff = 1_080_000, Stop = 1_200_000;

    /// <summary>Runs recovery and consistency checks against an isolated recording library.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try { Record(root); }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS independent phase recovery, interruption, missing tail, final cutoff, and corruption checks");
    }

    /// <summary>Creates successive snapshots and final evidence for comparison and corruption tests.</summary>
    private static void Record(string root)
    {
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(42, null), submitCheckpoint: write => Task.FromResult(write()))
        {
            InstallationRoot = root,
            Format = CaptureFormat.Uncompressed
        };
        session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(540));
        var history = session.History!;
        void Frame(int duration) => history.RecordFrame(now, now += duration);
        void Phase(PhaseAction action, string? id, string? label, string note)
        {
            string? error = session.MarkPhase(null, session.CaptureId!.Value, action, id, label, null, note,
                out _, out _);
            Check(error == null, $"Phase {action} failed at {now} with {error}.");
        }
        void Checkpoint(int sequence)
        {
            now = sequence * 540_000;
            session.PollCheckpoints();
            session.PollCheckpoints();
            Check(session.Checkpoints!.LastCompleted == sequence, $"Checkpoint {sequence} did not publish.");
        }

        Phase(PhaseAction.Begin, null, "Outer", "Start");
        foreach (int duration in new[] { 10, 20, 25 }) Frame(duration);
        history.RecordMemory(now = 1000, 10);
        now = 2000;
        Phase(PhaseAction.Begin, null, "Child", "First");
        Frame(15);
        history.RecordMemory(now = 3000, 40);
        Check(session.Mark(), "Missing ordinary bookmark.");
        Checkpoint(1);
        Frame(35);
        history.RecordMemory(now, 60);
        Phase(PhaseAction.End, "P0002", null, "Done");
        foreach (int duration in new[] { 30, 40, 50 }) Frame(duration);
        history.RecordMemory(now = 542_000, 20);
        now = 543_000;
        Phase(PhaseAction.Begin, null, "Child", "Second");
        Frame(17);
        history.RecordMemory(now = 544_000, 70);
        Checkpoint(2);

        string collection = session.Destination!.DirectoryPath;
        string latest = Path.Combine(collection, "0002");
        var original = Evidence(collection);
        var live = RecordingRecovery.Open(collection);
        Check(live is { Outcome: "unknown", EndTicks: null, MissingSeconds: null }, "Inferred a live recording end.");
        CheckLatest(live, "Active");
        Interrupted(root, collection);

        // The final attempt fails at 20 minutes. Measurements stop at the 18-minute checkpoint.
        Frame(19);
        now = Stop;
        Check(session.Stop(), "Stop failed.");
        Throws<InvalidOperationException>(() => Save(session, root, writer: new CaptureWriter(enqueue: _ => false),
            selection: null));
        Check(session.Outcomes.Latest!.GetAwaiter().GetResult() == null, "Failed to publish the recording outcome.");
        var failed = RecordingRecovery.Open(collection);
        Check(failed is { Outcome: "completed", Publication: "failed", Final: null, EndTicks: Stop, MissingSeconds: 120 },
            "The known recording end or missing tail was lost.");
        CheckLatest(failed, "Active");

        string final = Save(session, root, selection: null);
        var published = Evidence(final);
        var saved = RecordingRecovery.Open(final);
        Check(saved is { Publication: "published", EndTicks: Stop, MissingSeconds: 0 } &&
            saved.PhaseStatus(0) == "Truncated" && saved.PhaseStatus(1) == "Completed" &&
            saved.PhaseStatus(2) == "Truncated" && saved.Final!.Phases[0] is
                { End: null, Cutoff: CaptureCompletion.Stopped, ThroughTicks: Stop, Inclusive.Frames: 10 },
            "The final failed to establish the truncation or preserve its completed child.");
        var display = OfflineReview.Open(saved);
        Check(display.Inspect(ViewCommand.SelectPhase, "P0001") && display.Current?.State == "Truncated" &&
            display.Statistics?.Frames == 10 && display.Inspect(ViewCommand.Worst), "Truncated review lost its evidence.");
        CheckLatest(RecordingRecovery.Open(latest), "Active");

        string isolated = Copy(latest, Path.Combine(root, "isolated"));
        var before = Evidence(isolated);
        var alone = RecordingRecovery.Open(isolated);
        Check(alone is { Outcome: "unknown", Final: null, EndTicks: null, MissingSeconds: null },
            "An isolated checkpoint acquired a recording outcome.");
        CheckLatest(alone, "Active");
        Damage(root, isolated, final: false);
        Damage(root, final, final: true);
        Check(before.SequenceEqual(Evidence(isolated)) && original.SequenceEqual(Evidence(collection)) &&
            published.SequenceEqual(Evidence(final)), "Recovery or corruption checks modified original evidence.");
    }

    /// <summary>Requires the second checkpoint's original open scopes, completed child, and measured cutoff.</summary>
    private static void CheckLatest(RecordingRecovery result, string open)
    {
        Check(result.Checkpoint is { Sequence: 2, Phases.Count: 3 } && result.RecoverableTicks == Cutoff &&
            result.PhaseStatus(0) == open && result.PhaseStatus(1) == "Completed" && result.PhaseStatus(2) == open,
            $"Expected two {open} phases and a completed child at the second checkpoint.");
        var rows = result.Checkpoint!.Phases;
        Check(rows[0] is { State: PhaseState.Active, End: null, Cutoff: null, ThroughTicks: Cutoff,
                Inclusive.Frames: 9, Inclusive.ObservedTicks: 242, Exclusive.Frames: 6 } &&
            rows[1] is { State: PhaseState.Completed, Start.ParentId: "P0001", ThroughTicks: 540_035,
                Inclusive.Frames: 2, End: { Note: "Done" } } &&
            rows[2] is { State: PhaseState.Active, End: null, Cutoff: null, ThroughTicks: Cutoff, Inclusive.Frames: 1 },
            "Recovery changed stored phase states, combined checkpoints, or extended measurements past the cutoff.");
    }

    /// <summary>Checks recovery without a final and confirms the saved evidence remains untouched.</summary>
    private static void Interrupted(string root, string collection)
    {
        string session = Path.Combine(root, "interrupted");
        string copy = Path.Combine(session, Path.GetFileName(collection));
        string first = Copy(Path.Combine(collection, "0001"), copy);
        string latest = Copy(Path.Combine(collection, "0002"), copy);
        var cp = CheckpointReader.Open(latest);
        new RecordingOutcome(cp.SessionId, cp.CaptureId, cp.SessionRef, cp.CaptureRef, "interrupted",
            cp.StartTicks, null, cp.Frequency, DateTimeOffset.UnixEpoch, cp.Sequence, "unpublished", null, null, 0)
            .Publish(session);
        var before = Evidence(session);
        var recovery = RecordingRecovery.Open(copy);
        Check(recovery is { Outcome: "interrupted", EndTicks: null, MissingSeconds: null },
            "Reliable interruption evidence with an unknown end acquired an invented tail.");
        CheckLatest(recovery, "Interrupted");
        var review = OfflineReview.Open(recovery);
        Check(review.Inspect(ViewCommand.SelectPhase, "P0001") && review.CheckpointOnly &&
            review.Current?.State == "Interrupted" && review.Statistics.HasValue &&
            ReviewText.Measurements(review, 60).Contains("No raw frames in checkpoint") &&
            review.BookmarkId != null && !review.CanJump && !review.CanPrevious && !review.CanNext &&
            !review.Inspect(ViewCommand.Worst) && !review.Inspect(ViewCommand.Latest) &&
            !review.Inspect(ViewCommand.JumpBookmark), "Interrupted review borrowed unavailable frames.");
        Check(review.Inspect(ViewCommand.SelectPhase, "P0002") && review.Current?.State == "Completed",
            "Interrupted checkpoint changed the completed child.");
        CheckLatest(RecordingRecovery.Open(latest), "Interrupted");
        var earlier = RecordingRecovery.Open(first);
        Check(earlier.Checkpoint is { Sequence: 1, Phases.Count: 2 } && earlier.PhaseStatus(0) == "Active" &&
            earlier.PhaseStatus(1) == "Active", "Later evidence overwrote the selected earlier checkpoint.");
        Check(before.SequenceEqual(Evidence(session)), "Interruption recovery rewrote the saved evidence.");

        // A matching filename alone cannot establish that this recording was interrupted.
        string outcome = Path.Combine(session, cp.CaptureRef + ".outcome.json");
        var unrelated = JsonNode.Parse(File.ReadAllBytes(outcome))!;
        unrelated["last_checkpoint"] = 1;
        File.WriteAllText(outcome, unrelated.ToJsonString());
        Check(RecordingRecovery.Open(first).PhaseStatus(0) == "Active", "Newer evidence ignored on explicit selection.");
        unrelated["last_checkpoint"] = cp.Sequence;
        unrelated["capture_guid"] = Guid.NewGuid();
        File.WriteAllText(outcome, unrelated.ToJsonString());
        var unknown = RecordingRecovery.Open(copy);
        Check(unknown is { OutcomeProblem: "damaged", Outcome: "unknown", EndTicks: null, MissingSeconds: null },
            "An unrelated outcome established the recording end.");
        CheckLatest(unknown, "Active");
    }

    /// <summary>Captures paths, modification times, and hashes to detect writes during recovery.</summary>
    private static (string, DateTime, string)[] Evidence(string path) =>
        Directory.GetFiles(path, "*", SearchOption.AllDirectories).Order().Select(file =>
            (file, File.GetLastWriteTimeUtc(file), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))))).ToArray();

    /// <summary>Copies one recording directory's files into an isolated parent for fault injection.</summary>
    private static string Copy(string source, string parent)
    {
        string copy = Directory.CreateDirectory(Path.Combine(parent, Path.GetFileName(source))).FullName;
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        return copy;
    }

    /// <summary>Alters phase evidence in a checkpoint or final and checks rejection.</summary>
    private static void Damage(string root, string source, bool final)
    {
        string parent = Path.Combine(root, "damage");
        if (!final) parent = Path.Combine(parent, CheckpointReader.Open(source).CaptureRef + ".checkpoints");
        string copy = Copy(source, parent);
        string file = Path.Combine(copy, "phases.csv");
        var rows = File.ReadAllLines(file);
        var columns = rows[0].Split(',');
        void Read()
        {
            if (final) CaptureReader.Open(copy);
            else CheckpointReader.Open(copy);
        }
        void Reject(string reason)
        {
            try { Read(); }
            catch (InvalidDataException) { return; }
            throw new InvalidDataException($"Accepted damaged phase data in {Path.GetFileName(copy)} for {reason}.");
        }

        // The optional column is semantically harmless. Only the stale digest should reject it.
        File.WriteAllLines(file, rows.Select((line, i) => line + (i == 0 ? ",extra" : ",value")));
        Reject("checksum");
        ReopenFixture.Refresh(copy);
        Read();

        // Fixture labels and notes contain no commas. Start each trial from the original rows.
        void Change(int phase, params (string Column, string Value)[] changes)
        {
            var lines = (string[])rows.Clone();
            var fields = lines[phase].Split(',');
            foreach (var (column, value) in changes)
            {
                int index = Array.IndexOf(columns, column);
                Check(index >= 0 && fields.Length == columns.Length && fields[index] != value,
                    $"Invalid phase corruption fixture for {column}.");
                fields[index] = value;
            }
            lines[phase] = string.Join(',', fields);
            File.WriteAllLines(file, lines);
            ReopenFixture.Refresh(copy);
            Reject($"P{phase:D4} {changes[0].Column}");
        }

        if (final)
        {
            Change(1, ("cutoff_reason", "TailElapsed"));
            Change(3, ("end_marker_ref", "M0003"));
            // Plausible summaries that preserve the capture totals and parent extrema.
            // Only the retained observations establish the exclusive median and the child's last reading.
            Change(1, ("exclusive_p50_ticks", "24"));
            Change(2, ("inclusive_gc_used_last", "61"), ("inclusive_gc_used_maximum", "61"),
                ("inclusive_gc_used_net_change", "21"), ("exclusive_gc_used_last", "61"),
                ("exclusive_gc_used_maximum", "61"), ("exclusive_gc_used_net_change", "21"));
            return;
        }

        Change(2, ("phase_id", "P0001"));
        Change(2, ("parent_id", "P0099"));
        Change(3, ("parent_id", "P0002"), ("depth", "3")); // Its supposed parent already ended.
        var broken = RecordingRecovery.Open(parent);
        Check(broken is { CheckpointProblem: "damaged", Checkpoint: null } && broken.PhaseStatus(2) == "Incomplete",
            "Recovery assigned a lifecycle to an unreconstructable hierarchy.");
        try
        {
            OfflineReview.Open(broken);
            throw new Exception("Incomplete phase evidence allowed navigation.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("Incomplete")) { }
        Change(2, ("depth", "1"));
        Change(1, ("state", "Interrupted"));
        Change(1, ("end_ticks", "1080000"));
        Change(3, ("through_ticks", "1080001"));
        Change(2, ("start_segment", "2"));
        Change(2, ("end_ticks", "1999"));
        Change(2, ("end_elapsed_seconds", "540"));
        Change(2, ("start_marker_ref", "M0001"));
        Change(2, ("end_marker_ref", "M0003")); // An ordinary bookmark.
        Change(2, ("end_note", "Other"));
        Change(2, ("end_frame", "4"));
        Change(1, ("inclusive_frames", "10"));
        Change(1, ("exclusive_gap_ticks", "0"));
        Change(1, ("inclusive_percent_60", "0"));
        // Count and percentage agree, but adding the children no longer gives the parent total.
        Change(1, ("exclusive_above_60", "4"), ("exclusive_percent_60", "66.66666666666667"));
        Change(2, ("inclusive_percentile_count", "1"));
        Change(2, ("inclusive_retained_frames", "3"));
        Change(2, ("inclusive_gc_used_first_ticks", "1000"));
        Change(2, ("exclusive_gc_used_coverage", "0"));
        Change(1, ("exclusive_gc_used_net_change", "10")); // Spans the excluded child.

        File.Copy(Path.Combine(source, "phases.csv"), file, true);
        string manifest = Path.Combine(copy, "manifest.json");
        var json = JsonNode.Parse(File.ReadAllBytes(manifest))!;
        json["phase_count"] = 2;
        File.WriteAllText(manifest, json.ToJsonString());
        ReopenFixture.Refresh(copy);
        Reject("manifest count");
    }
}
