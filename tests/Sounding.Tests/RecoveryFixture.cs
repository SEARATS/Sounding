// Sounding · Recording recovery tests
//
// Purpose
//   Determine which measurements and terminal facts survive a failed or interrupted publication.
// Responsibilities
//   Check cutoff precedence, unchanged inputs, explicit retries, and discovery after a child process exits.

using System.Diagnostics;
using System.Reflection;
using System.Security.AccessControl;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text.Json;
using Sounding;
using static WriterFixture;

internal static class RecoveryFixture
{
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;
    private const string Reference = "S0021-C0001";

    /// <summary>Isolates each terminal state, publication refusal, and interruption in its own directory.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            Endings(Folder("freeze"));
            if (OperatingSystem.IsWindows()) Denial(Folder("deny"));
            foreach (string action in new[] { "stop", "cancel", "discard" }) Commands(Folder(action), action);
            foreach (string moment in new[] { "first", "stage", "before", "after", "several" })
                InterruptAndReopen(Folder(moment), moment);
            Console.WriteLine("PASS independent recovery, missing tails, outcome precedence, supplementary warnings, and explicit retry");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Creates a numbered session on a controllable millisecond clock with uncompressed output.</summary>
    private static CaptureSession Session(string root, Func<long> time, Action<string>? warn = null) =>
        new(new SessionClock(time, 1000, Epoch), reserve: () => new SessionAllocation(21, null),
            warn: warn, detect: () => new ScenarioContext(ScenarioKind.MainMenu)) { InstallationRoot = root, Format = CaptureFormat.Uncompressed };

    /// <summary>Polls until pending checkpoint and outcome work settles or the ten-second deadline expires.</summary>
    private static void Drain(CaptureSession session)
    {
        Check(SpinWait.SpinUntil(() =>
        {
            session.PollCheckpoints();
            return session.Checkpoints?.Busy != true && session.Outcomes.Latest?.IsCompleted != false;
        }, 10000), "Timed out draining evidence.");
        session.PollCheckpoints();
    }

    /// <summary>Fingerprints every file so a recovery read that changes the evidence fails the test.</summary>
    private static Dictionary<string, string> Hashes(string root) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(file => file,
            file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));

    /// <summary>Checks when an end time becomes known and how a final, Discard, and confirmed interruption affect recovery.</summary>
    private static void Endings(string root)
    {
        long now = 0;
        using var session = Session(root, () => now);
        session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(1080));
        var id = session.CaptureId!.Value;
        session.History!.RecordFrame(now, now += 20);
        session.Mark();
        now = 1080000;
        Drain(session);
        var destination = session.Destination!;
        string collection = destination.DirectoryPath;
        string folder = destination.SessionDirectory;
        string file = Path.Combine(folder, Reference + ".outcome.json");
        var alone = RecordingRecovery.Open(collection);
        Check(alone is { Outcome: "unknown", EndTicks: null, MissingSeconds: null, Availability: "checkpoint-only" }
            && alone.RecoverableTicks == now && !File.Exists(file), "Inferred a crash.");
        Throws<InvalidDataException>(() => RecordingRecovery.Inspect(folder, Reference, Guid.NewGuid(), id));
        Throws<InvalidDataException>(() => RecordingRecovery.Inspect(folder, Reference, session.Id, Guid.NewGuid()));
        now = 1198000;
        Check(session.Freeze(), "Expected Tail.");
        now += 2000;
        session.PollTail();
        Drain(session);
        var ended = RecordingRecovery.Open(collection);
        Check(ended is { Outcome: "completed", Publication: "unpublished", MissingSeconds: 120, EndTicks: 1200000 }
            && ended.RecoverableTicks == 1080000, "Lost known tail.");
        var bytes = File.ReadAllBytes(file);
        Save(session, root, selection: null);
        var final = RecordingRecovery.Open(destination.FinalPath);
        Check(final is { Outcome: "completed", Publication: "published", Availability: "final", MissingSeconds: 0 } &&
            File.ReadAllBytes(file).SequenceEqual(bytes), "Final did not supersede the earlier outcome.");
        Check(session.Discard(id), "Discard after publication.");
        Drain(session);
        var discarded = RecordingRecovery.Open(collection);
        Check(discarded is { Outcome: "discarded", Availability: "final", MissingSeconds: 120 } &&
            discarded.Final != null, "Published Discard lost its final.");
        var known = Hashes(folder);
        RecordingRecovery.Open(collection);
        Check(known.SequenceEqual(Hashes(folder)), "Offline recovery wrote evidence.");
        string text = File.ReadAllText(file);
        foreach (var guid in new[] { session.Id, id })
        {
            File.WriteAllText(file, text.Replace(guid.ToString(), Guid.NewGuid().ToString()));
            Check(RecordingRecovery.Open(collection) is { Outcome: "completed", OutcomeProblem: "damaged" },
                "Wrong identity altered the final outcome.");
        }
        File.WriteAllText(file, text);
        File.Delete(Path.Combine(destination.FinalPath, "frames.csv"));
        Check(RecordingRecovery.Open(destination.FinalPath) is { FinalProblem: "damaged", Checkpoint: null } &&
            RecordingRecovery.Open(collection) is { FinalProblem: "damaged", Checkpoint: not null },
            "Failed to distinguish damaged final from explicit checkpoint recovery.");

        session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(30));
        now += 30000;
        Drain(session);
        string interrupted = session.Destination!.DirectoryPath;
        now += 5100;
        session.Dispose();
        Check(RecordingRecovery.Open(interrupted) is { Outcome: "interrupted", MissingSeconds: 5.1 },
            "Confirmed sampling interruption lost.");
        Console.WriteLine("  Freeze at 1200 s, checkpoint at 1080 s, 120 s missing, then final, Discard, and confirmed interruption.");
    }

    /// <summary>Denies directory creation on Windows and verifies that a retry can publish the same frozen capture.</summary>
    [SupportedOSPlatform("windows")]
    private static void Denial(string root)
    {
        long now = 0;
        using var session = Session(root, () => now);
        session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(30));
        session.History!.RecordFrame(0, now += 17);
        now = 30000;
        Drain(session);
        var id = session.CaptureId;
        var dest = session.Destination!;
        string stage = Path.Combine(dest.SessionDirectory, Reference + ".outcome.partial");
        File.WriteAllText(stage, "owned by another writer");
        session.Freeze();
        now += 2000;
        session.PollTail();
        Drain(session);
        Check(session.State == CaptureState.Frozen && session.Outcomes.Warning != null, "Freeze warning reversed completion.");
        File.Delete(stage);
        var folder = new DirectoryInfo(dest.SessionDirectory);
        var permissions = folder.GetAccessControl();
        using var identity = WindowsIdentity.GetCurrent();
        var rule = new FileSystemAccessRule(identity.User!, FileSystemRights.CreateDirectories, AccessControlType.Deny);
        permissions.AddAccessRule(rule);
        folder.SetAccessControl(permissions);
        try
        {
            Throws<UnauthorizedAccessException>(() => Save(session, root, selection: null));
            Drain(session);
            Check(session.State == CaptureState.Frozen && session.CaptureId == id && session.Destination == dest &&
                session.Outcomes.Warning == null && RecordingRecovery.Open(dest.DirectoryPath) is
                { Publication: "failed", Failure: "permission_denied", Outcome: "completed" }, "Storage denial lost history.");
        }
        finally
        {
            permissions.RemoveAccessRuleSpecific(rule);
            folder.SetAccessControl(permissions);
        }
        Check(Save(session, root, selection: null) == dest.FinalPath &&
            RecordingRecovery.Open(dest.FinalPath) is { Outcome: "completed", Publication: "published" },
            "Restored access lost the final.");
        Console.WriteLine("  Windows denied final directory creation, preserved Frozen, and restored the original destination.");
    }

    private sealed class FailingFiles : PublicationFiles
    {
        internal int Attempts;

        /// <summary>Injects disk exhaustion on the first attempt and permits a later retry.</summary>
        internal override Stream Create(string path)
        {
            if (++Attempts == 1) throw new IOException("Injected disk full", unchecked((int)0x80070070));
            return base.Create(path);
        }
    }

    /// <summary>Checks the five native fields and the original signed code for the Windows player.</summary>
    private static void CheckNative(JsonElement diagnostic, int code)
    {
        var native = diagnostic.GetProperty("details").GetProperty("native");
        Check(native.EnumerateObject().Count() == 5 && native.GetProperty("platform").GetString() == "windows" &&
            native.GetProperty("domain").GetString() == "hresult" && native.GetProperty("code").GetInt32() == code &&
            native.GetProperty("name").ValueKind == JsonValueKind.Null &&
            native.GetProperty("process").GetString() == "sea_power", "Lost the player's native diagnostic.");
    }

    /// <summary>
    /// Checks that an outcome write failure leaves the primary result and replay intact and preserves checkpoint status on rearm.
    /// A failed Stop remains recoverable through an explicit Export.
    /// </summary>
    private static void Commands(string root, string action)
    {
        long now = 0;
        var warnings = new List<string>();
        using var session = Session(root, () => now, warnings.Add);
        var files = new FailingFiles();
        var commands = new RecorderCommands(root, new CaptureWriter(files), () => Epoch);
        var owner = Guid.NewGuid();
        ControlRequest Request(string command, object parameters)
        {
            commands.Observe(session);
            return ControlRequest.Parse(JsonSerializer.SerializeToUtf8Bytes(new
            {
                file_type = "sounding.external_control.request", schema_version = "1.0", command,
                request_guid = Guid.NewGuid(), session_guid = session.Id, controller_guid = owner,
                sequence = commands.Next, capture_guid = session.CaptureId, expected_state_revision = commands.Current.Revision,
                created_at = Epoch, expires_at = Epoch.AddSeconds(10), parameters
            }), Epoch)!;
        }

        byte[] Submit(ControlRequest request)
        {
            var admission = commands.Admit(request, session, false);
            var reply = admission.Execute ? commands.Apply(request, session) : admission.Reply;
            Check(SpinWait.SpinUntil(() =>
            {
                session.PollCheckpoints();
                reply ??= commands.PollPublication(session);
                return reply != null;
            }, 10000), "Timed out waiting for " + request.Command);
            return reply!.Encode(new ControlSettings(true, []), "0.9.0", "game", "unity", commands.Next, null, null);
        }
        Submit(Request("start", new { checkpoint_interval = 30, scenario = "Bridge" }));
        session.History!.RecordFrame(now, now += 20);
        now = 30000;
        Drain(session);
        var dest = session.Destination!;
        var target = session.CaptureId;
        string file = Path.Combine(dest.SessionDirectory, Reference + ".outcome.json");
        string blocker = Path.Combine(dest.SessionDirectory, Reference + ".outcome.partial");
        if (action == "discard")
        {
            Submit(Request("freeze", new { }));
            now += 2000;
            session.PollTail();
            Drain(session);
        }
        byte[]? original = File.Exists(file) ? File.ReadAllBytes(file) : null;
        Check((original != null) == (action == "discard"), "Unexpected initial outcome.");
        File.WriteAllText(blocker, "preserve");
        var request = Request(action, action == "stop" ? new { } : new { confirmed = true });
        var result = Submit(request);
        Drain(session);
        var reply = JsonSerializer.Deserialize<JsonElement>(result);
        var warning = reply.GetProperty("warnings").EnumerateArray().Single();
        CheckNative(warning, session.Outcomes.Warning!.Native);
        if (action == "stop") CheckNative(reply.GetProperty("errors")[0], unchecked((int)0x80070070));
        Check(warning.GetProperty("code").GetString() == "outcome_write_failed" &&
            warning.GetProperty("details").GetProperty("capture_ref").GetString() == Reference &&
            warning.GetProperty("details").GetProperty("reason_code").GetString() == session.Outcomes.Warning.Reason &&
            reply.GetProperty("outcome").GetString() == (action == "stop" ? "failed" : "succeeded") &&
            warnings.Count == 1 && CapturePanel.CheckpointLabel(session).Contains("outcome_write_failed"),
            "Supplementary warning changed or displaced the primary result.");
        Check(File.ReadAllText(blocker) == "preserve", "Competing stage overwritten.");
        File.Delete(blocker);
        for (int i = 0; i < 100; i++) session.PollCheckpoints();
        Check(Submit(request).SequenceEqual(result) && warnings.Count == 1 &&
            (original == null ? !File.Exists(file) : File.ReadAllBytes(file).SequenceEqual(original)),
            "Automatic retry, altered replay, or lost prior record.");
        if (action != "stop")
        {
            Check(session.State == CaptureState.Idle && files.Attempts == 0, "Release failed.");
            Submit(Request("start", new { checkpoint_interval = 30, checkpoint_limit = 1 }));
            session.History!.RecordFrame(now, now += 20);
            now += 30000;
            Drain(session);
            string label = CapturePanel.CheckpointLabel(session);
            Check(label.Contains("Checkpoints 1/1") && label.Contains("Limit reached") &&
                label.Contains(Reference + " · outcome_write_failed") && label.Contains(OutcomeWarning.Message),
                "An earlier outcome warning obscured the current checkpoint status or lost its reference.");
            Check(original == null ? !File.Exists(file) : File.ReadAllBytes(file).SequenceEqual(original),
                "Rearming retried the earlier write.");
            return;
        }
        Check(reply.GetProperty("reason_code").GetString() == "disk_full" && files.Attempts == 1 &&
            session.State == CaptureState.Frozen && session.Controller == owner && session.CaptureId == target &&
            dest == session.Destination, "Lost primary export failure or retry target.");
        Directory.CreateDirectory(dest.FinalPath);
        var collision = Submit(Request("export", new { }));
        Check(RecordingOutcome.Read(file) is { Outcome: "completed", Publication: "failed", Reason: "io_error" } &&
            Directory.GetFileSystemEntries(dest.FinalPath).Length == 0, "Destination collision not preserved.");
        Directory.Delete(dest.FinalPath);
        var retry = Request("export", new { });
        var success = Submit(retry);
        int attempts = files.Attempts;
        Check(Submit(retry).SequenceEqual(success) && attempts == files.Attempts &&
            RecordingRecovery.Open(dest.DirectoryPath) is { Publication: "published", Outcome: "completed", Failure: null },
            "Explicit retry or supersession failed.");
        var bytes = File.ReadAllBytes(file);
        Submit(Request("finish", new { }));
        Check(session.State == CaptureState.Idle && bytes.SequenceEqual(File.ReadAllBytes(file)), "Finish rewrote the outcome.");
        Console.WriteLine("  Injected disk_full, supplementary failure, exact replay, collision, explicit retry, and Finish.");
    }

    private sealed class ExitFiles(string moment) : PublicationFiles
    {
        /// <summary>Simulates an abrupt exit during staging before the marker table opens.</summary>
        internal override Stream Create(string path)
        {
            if (moment == "stage" && Path.GetFileName(path) == "markers.csv") Environment.Exit(86);
            return base.Create(path);
        }
        /// <summary>Exits immediately before or after the checkpoint directory becomes visible.</summary>
        internal override void Publish(string partial, string final)
        {
            if (moment == "before") Environment.Exit(86);
            base.Publish(partial, final);
            Environment.Exit(86);
        }
    }

    /// <summary>Exits the child at a chosen boundary, deliberately leaving sequence 2 absent from published checkpoints.</summary>
    internal static void Interrupt(string root, string moment)
    {
        long now = 0;
        using var session = Session(root, () => now);
        session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(30));
        session.History!.RecordFrame(0, now += 20);
        var dest = session.LockDestination()!;
        void Write(long n, PublicationFiles files)
        {
            now = 30000 * n;
            session.Mark();
            var snapshot = new CheckpointSnapshot(session, n, now, now, 30, 30, n == 1 ? 0 : n == 3 ? 1 : 2,
                n == 1 ? 0 : 1, 0);
            dest.Publish(n, snapshot.Write, files);
        }
        if (moment == "first") Environment.Exit(86);
        Write(1, new PublicationFiles());
        Write(3, new PublicationFiles());
        if (moment == "several") Environment.Exit(86);
        Write(4, new ExitFiles(moment));
        throw new InvalidDataException("Interrupt point missed.");
    }

    /// <summary>
    /// Checks recovery after exit 86, including an empty start, selection of the newest published snapshot, and an unknown tail.
    /// Damage to the newest snapshot still permits explicit access to an earlier one.
    /// </summary>
    private static void InterruptAndReopen(string root, string moment)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        info.ArgumentList.Add("--interrupt-checkpoint");
        info.ArgumentList.Add(root);
        info.ArgumentList.Add(moment);
        using var child = Process.Start(info)!;
        if (!child.WaitForExit(30000))
        {
            child.Kill();
            child.WaitForExit();
            throw new InvalidDataException("Disposable checkpoint writer timed out.");
        }
        Check(child.ExitCode == 86, "Checkpoint child missed " + moment);
        if (moment == "first")
        {
            Check(RecordingRecovery.Inspect(root, Reference) is { Availability: "none", Checkpoint: null, EndTicks: null }
                && Directory.GetFileSystemEntries(root).Length == 0, "Invented checkpoint data.");
            return;
        }
        var collection = Directory.GetDirectories(root, "*.checkpoints", SearchOption.AllDirectories).Single();
        var sequence = moment == "after" ? 4 : 3;
        var before = Hashes(root);
        var result = RecordingRecovery.Open(collection);
        Check(result.Checkpoint?.Sequence == sequence && result.MissingSeconds == null && result.Outcome == "unknown" &&
            result.Checkpoint.MarkerRows.Length == (sequence == 4 ? 3 : 2) &&
            result.Checkpoint.Manifest.GetProperty("total_frames").GetInt64() == 1 &&
            before.SequenceEqual(Hashes(root)), $"Lost or summed a snapshot at {moment}, {result.CheckpointProblem}.");
        if (moment == "several")
        {
            string latest = Path.Combine(collection, "0003");
            var isolated = Directory.CreateDirectory(Path.Combine(root, "isolated", "0003")).FullName;
            foreach (string file in Directory.GetFiles(latest)) File.Copy(file, Path.Combine(isolated, Path.GetFileName(file)));
            Check(RecordingRecovery.Open(isolated).Checkpoint?.Sequence == 3, "Unable to recover isolated checkpoint.");
            File.AppendAllText(Path.Combine(latest, "markers.csv"), "damaged");
            Check(RecordingRecovery.Open(collection) is { CheckpointProblem: "damaged", Checkpoint: null } &&
                RecordingRecovery.Open(Path.Combine(collection, "0001")).Checkpoint?.Sequence == 1,
                "Silent substitution or lost explicit access.");
            foreach (string folder in new[] { "9999", "10000", ".c-54", "001", "0000", "00001" })
                Directory.CreateDirectory(Path.Combine(collection, folder));
            Check(RecordingRecovery.Sequences(collection).SequenceEqual(new long[] { 1, 3, 9999, 10000 }),
                "Numeric order, gaps, or staging selection.");
        }
        Console.WriteLine($"  Child exit at {moment}, recovered {sequence:D4}, unknown tail.");
    }
}
