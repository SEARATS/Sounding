// -----------------------------------------------------------------------------
// Sounding
// Final recording format fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify that final exports preserve identity and cumulative measurements across checkpoint publication.
//
// Responsibilities
//   Detect classification errors, lost Unicode or coverage evidence, and file changes during verification.
//
// -----------------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Sounding;
using static WriterFixture;

internal static class FinalFormatFixture
{
    /// <summary>Exercises checkpoint-to-final consistency and validation against damaged directory copies.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            Shared(root);
            using var session = Recording();
            string original = Save(session, root);
            Damage(root, original);
            Console.WriteLine("PASS final schema, gap, Unicode, cumulative coverage, historical providers, and validation outcomes");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Checks shared metadata, final coverage, and the missing span calculated from the checkpoint cutoff and final end.</summary>
    private static void Shared(string root)
    {
        long now = 0;
        var epoch = DateTimeOffset.UnixEpoch;
        var owner = Guid.NewGuid();
        var scene = new ScenarioContext(ScenarioKind.MainMenu);
        using var session = new CaptureSession(new SessionClock(() => now, 1000, epoch),
            reserve: () => new SessionAllocation(11, null), detect: () => scene) { InstallationRoot = root };
        session.StartControlled(owner, "Pilot", "Météo", "深海", "Café ⚓", checkpoints: new CheckpointOptions(30, 2));
        var history = session.History!;
        var id = session.CaptureId!.Value;
        history.RecordFrame(10, now = 20);
        history.RecordMemory(now, null);
        void Observe(long tick, ScenarioKind kind, string? title = null)
        {
            scene = new ScenarioContext(kind, title);
            now = tick;
            session.PollScenario();
        }
        void Publish(long tick)
        {
            now = tick;
            session.PollCheckpoints();
            Check(SpinWait.SpinUntil(() =>
            {
                session.PollCheckpoints();
                return !session.Checkpoints!.Busy;
            }, 10000), "Sealed publication did not settle.");
        }
        Observe(15000, ScenarioKind.Loading);
        Publish(30000);
        Observe(32000, ScenarioKind.Scenario, "Scenario A");
        history.RecordFrame(33000, now = 33055);
        Check(session.MarkControlled(owner, id, "=1+2", "Δ", "'海", epoch, epoch).HasValue, "Lost bookmark.");
        Publish(90000);
        Observe(760000, ScenarioKind.MainMenu);
        Observe(785000, ScenarioKind.Loading);
        Observe(802000, ScenarioKind.Scenario, "Scenario B");
        Check(session.Stop(owner) && session.TakeManualControl(id), "Frozen takeover failed.");
        string final = Save(session, root, selection: null);
        var one = CheckpointReader.Open(Path.Combine(session.Destination!.DirectoryPath, "0001"));
        var three = CheckpointReader.Open(Path.Combine(session.Destination.DirectoryPath, "0003"));
        var reader = CaptureReader.Open(final);
        var data = reader.FinalManifest!.Value;
        var manifest = reader.Manifest;
        Check(!reader.CapabilityWarning && manifest.Major == 2 && manifest.Minor == 0 &&
            data.GetProperty("checkpoint_sequence").ValueKind == System.Text.Json.JsonValueKind.Null &&
            data.GetProperty("outcome").GetString() == "completed" && manifest.SkippedCheckpoints == 1 &&
            manifest.CheckpointLimitReached && manifest.CompletedCheckpoints == 2 &&
            three.Manifest.GetProperty("skipped_checkpoints").GetInt64() == 1 &&
            one.Transitions == 1 && three.Transitions == 2 && manifest.Recording!.Transitions == 5 &&
            manifest.Recording.Latest.Title == "Scenario B" && manifest.Scenario == "Café ⚓" &&
            manifest.SessionName == "Météo" && manifest.CaptureName == "深海" &&
            manifest.Bookmarks!.Single() is { Label: "=1+2", Category: "Δ", Note: "'海" } &&
            data.GetProperty("frame_discontinuities").GetInt64() == 2 &&
            data.GetProperty("unobserved_ticks").GetInt64() == now - 65 &&
            reader.Memory[0].ManagedUsedBytes == null && reader.Statistics.TotalTicks == 65,
            "Final metadata, totals, or capability evidence changed.");
        foreach (var key in new[] { "session_ref", "capture_ref", "session_guid", "capture_guid", "mode",
            "schema_version", "generation", "preset", "frequency_hz", "origin_ticks", "utc_anchor", "scenario", "start_ticks" })
            Check(one.Manifest.GetProperty(key).GetRawText() == data.GetProperty(key).GetRawText() &&
                three.Manifest.GetProperty(key).GetRawText() == data.GetProperty(key).GetRawText(), key);
        var saved = RecordingRecovery.Open(session.Destination.DirectoryPath);
        Check(saved.Publication == "published" && saved.Checkpoint!.Sequence == 3 && saved.MissingSeconds == 712 &&
            saved.Outcome == "completed", "Final did not establish the known end.");
    }

    /// <summary>Verifies validity classifications and confirms that validation preserves each copy and the source.</summary>
    private static void Damage(string root, string path)
    {
        var originals = Directory.GetFiles(path).ToDictionary(p => Path.GetFileName(p)!, File.ReadAllBytes);
        var copy = Directory.CreateDirectory(Path.Combine(root, "copy", Path.GetFileName(path))).FullName;
        string FileAt(string name) => Path.Combine(copy, name);
        void Trial(RecordingValidity expected, Action change, bool refresh = false)
        {
            foreach (var pair in originals) File.WriteAllBytes(FileAt(pair.Key), pair.Value);
            change();
            if (refresh) ReopenFixture.Refresh(copy);
            var before = Directory.GetFiles(copy).ToDictionary(p => p, p => SHA256.HashData(File.ReadAllBytes(p)));
            Check(CaptureReader.Validate(copy) == expected, "Expected " + expected);
            Check(Directory.GetFiles(copy).Length == before.Count &&
                before.All(p => p.Value.SequenceEqual(SHA256.HashData(File.ReadAllBytes(p.Key)))), "Validation changed evidence.");
        }
        void Manifest(Action<JsonNode> change)
        {
            string file = FileAt("manifest.json");
            var json = JsonNode.Parse(File.ReadAllBytes(file))!;
            change(json);
            File.WriteAllText(file, json.ToJsonString());
        }
        Trial(RecordingValidity.Valid, () => { });
        Trial(RecordingValidity.Valid, () => Manifest(n => n["schema_version"] = "2.4"), true);
        Trial(RecordingValidity.Incompatible, () => Manifest(n => n["schema_version"] = "3.0"), true);
        Trial(RecordingValidity.Invalid, () => File.Delete(FileAt("checksums.sha256")));
        Trial(RecordingValidity.Invalid, () => Manifest(n => n["observed_ticks"] = 603335));
        Trial(RecordingValidity.Invalid, () => Manifest(n => n["summary"]!["total_ticks"] = 603335), true);
        Trial(RecordingValidity.Invalid, () => Manifest(n => n["cutoff_ticks"] = 10), true);
        Trial(RecordingValidity.Invalid, () => Manifest(n => n["checkpoint_sequence"] = 1), true);
        Trial(RecordingValidity.Invalid, () => Manifest(n => n["capture_guid"] = Guid.NewGuid()), true);
        Trial(RecordingValidity.Invalid, () =>
        {
            string file = FileAt("frames.csv");
            File.WriteAllText(file, File.ReadAllText(file).Replace("1234567", "1234568"));
        });
        Trial(RecordingValidity.Invalid, () =>
        {
            string file = FileAt("frames.csv");
            File.WriteAllText(file, File.ReadAllText(file).Replace(",NoSample,0,", ",ReadFailed,0,"));
        }, true);
        Trial(RecordingValidity.Invalid, () =>
        {
            string file = FileAt("trends.csv");
            File.WriteAllText(file, File.ReadAllText(file).Replace(",103333,103333,", ",103334,103333,"));
        }, true);
        Trial(RecordingValidity.ValidWithWarnings, () => File.Delete(FileAt("capabilities.json")));
        Trial(RecordingValidity.ValidWithWarnings, () => File.WriteAllText(FileAt("capabilities.json"), "{}"), true);
        Trial(RecordingValidity.ValidWithWarnings, () => File.AppendAllText(FileAt("capabilities.json"), " "));
        Check(CaptureReader.Open(copy).Statistics.Count == 2, "Lost measurements to a supplementary warning.");
        if (OperatingSystem.IsWindows())
        {
            using var handle = File.Open(FileAt("frames.csv"), FileMode.Open, FileAccess.Read, FileShare.None);
            Check(CaptureReader.Validate(copy) == RecordingValidity.UnableToValidate, "Sharing denial classified as corruption.");
        }
        Check(originals.All(p => p.Value.SequenceEqual(File.ReadAllBytes(Path.Combine(path, p.Key)))), "Original was changed.");
    }
}
