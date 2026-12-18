// Sounding · Terminal record publication tests
//
// Purpose
//   Check terminal evidence independently of the measurements that survive.
// Responsibilities
//   Exercise offset changes, competing publishers, and failed replacements without losing prior evidence.

using System.Text.Json.Nodes;
using Sounding;
using static WriterFixture;

internal static class RecordingOutcomeFixture
{
    private const string Session = "S0042", Capture = Session + "-C0003";
    private const long Origin = 10, Start = Origin + Hz * 60 + 3, End = Start + Hz * 1200;
    private const int Full = unchecked((int)0x80070070);
    private static readonly Guid SessionId = Guid.Parse("38b88000-62da-4dff-a91d-a8307aed3e82");
    private static readonly Guid CaptureId = Guid.Parse("83a8426a-985e-40ef-85bc-aaaf2d35f7ac");
    private static readonly DateTimeOffset Anchor = new(2026, 3, 8, 7, 59, 15, TimeSpan.Zero);

    /// <summary>Builds an outcome whose session and capture starts use different UTC offsets.</summary>
    private static RecordingOutcome Record(string outcome = "completed", string publication = "unpublished",
        long? last = 8, long? cutoff = End, Guid? session = null, Guid? capture = null) =>
        new(session ?? SessionId, capture ?? CaptureId, Session, Capture, outcome, Start, cutoff, Hz, Anchor, last,
            publication, publication == "failed" ? "disk_full" : null, publication == "failed" ? Full : null, Origin,
            Anchor.ToOffset(TimeSpan.FromHours(-6)), Anchor.AddTicks(Start - Origin).ToOffset(TimeSpan.FromHours(-5)));

    /// <summary>Checks terminal state, export failures, and preservation of adjacent recording files.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            string folder = Path.Combine(root, Session + "_20260308-015915_Session");
            string path = Path.Combine(folder, Capture + ".outcome.json");
            string stage = Path.Combine(folder, Capture + ".outcome.partial");
            var frozen = Record();
            Throws<IOException>(() => frozen.Publish(folder));
            Check(!Directory.Exists(folder), "An outcome created its own recording directory.");
            Throws<CheckpointPathException>(() => frozen.Publish(Path.Combine(root, new string('s', 240))));
            Throws<InvalidDataException>(() => Record(last: null));
            Throws<InvalidDataException>(() => Record(cutoff: null));

            string checkpoint = Directory.CreateDirectory(Path.Combine(folder, Capture + ".checkpoints", "0008")).FullName;
            string final = Directory.CreateDirectory(Path.Combine(folder, Capture + "_Example")).FullName;
            var recordings = new[] { Path.Combine(checkpoint, "manifest.json"), Path.Combine(checkpoint, "checksums.sha256"),
                Path.Combine(folder, Capture + ".annotations.json"), Path.Combine(final, "manifest.json"),
                Path.Combine(folder, Capture + "_Example.zip") }.ToDictionary(name => name, _ => Guid.NewGuid().ToByteArray());
            foreach (var item in recordings) File.WriteAllBytes(item.Key, item.Value);
            File.WriteAllText(stage, "another publisher");
            Throws<IOException>(() => frozen.Publish(folder));
            Check(!File.Exists(path) && File.ReadAllText(stage) == "another publisher", "Stole an existing stage.");
            File.Delete(stage);
            frozen.Publish(folder);
            var reopened = RecordingOutcome.Read(path);
            Check(reopened.SessionId == SessionId && reopened.CaptureId == CaptureId && reopened.SessionRef == Session &&
                reopened.CaptureRef == Capture && reopened.Outcome == "completed" && reopened.LastCheckpoint == 8 &&
                reopened.Frequency == Hz && reopened.StartTicks == Start && reopened.CutoffTicks == End &&
                reopened.OriginTicks == Origin && reopened.UtcAnchor.EqualsExact(Anchor) &&
                reopened.SessionStartLocal.EqualsExact(frozen.SessionStartLocal) &&
                reopened.CaptureStartLocal.EqualsExact(frozen.CaptureStartLocal) &&
                reopened.Publication == "unpublished" && reopened.Reason == null && reopened.Native == null,
                "Lost identity, a recorded offset, a timebase value, or publication evidence.");

            var failed = Record(publication: "failed");
            ReplacementFailure(folder, path, stage, frozen, failed);
            Validate(folder, path, stage, failed);
            failed.Publish(folder);
            reopened = RecordingOutcome.Read(path);
            Check(reopened.Outcome == "completed" && reopened.Publication == "failed" &&
                reopened.Reason == "disk_full" && reopened.Native == Full, "Publication failure changed recording completion.");
            Record("discarded", "failed").Publish(folder);
            reopened = RecordingOutcome.Read(path);
            Check(reopened.Outcome == "discarded" && reopened.Reason == "disk_full", "Lost the failed export at Discard.");
            Check(Directory.GetFiles(folder, "*.outcome.json").Single() == path && !File.Exists(stage) &&
                recordings.All(item => File.ReadAllBytes(item.Key).SequenceEqual(item.Value)),
                "Changed the recording, checksums, annotations, or supplementary file placement.");

            foreach (var record in new[] { Record("cancelled"), Record("interrupted"), Record("interrupted", cutoff: null),
                         Record("discarded"), Record("discarded", "published"), Record("discarded", "published", null) })
            {
                File.Delete(path);
                record.Publish(folder);
                var result = RecordingOutcome.Read(path);
                Check(result.Outcome == record.Outcome && result.CutoffTicks == record.CutoffTicks &&
                    result.LastCheckpoint == record.LastCheckpoint && result.Publication == record.Publication,
                    "Lost terminal evidence for " + record.Outcome);
            }
            TemporarySession(root);
            Console.WriteLine("PASS recording outcomes, local offsets, atomic updates, conflicts, and preserved evidence");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Checks the temporary GUID prefix, a five-digit checkpoint number, and derived local timestamps.</summary>
    private static void TemporarySession(string root)
    {
        string session = "TMP-" + SessionId.ToString("N")[..12].ToUpperInvariant();
        string capture = session + "-C10001";
        RecordingOutcome Create(Guid id) => new(id, CaptureId, session, capture, "cancelled", Start, End, Hz, Anchor,
            10000, "unpublished", null, null, Origin);
        Throws<InvalidDataException>(() => Create(CaptureId));
        Directory.CreateDirectory(Path.Combine(root, capture + ".checkpoints", "10000"));
        var record = Create(SessionId);
        record.Publish(root);
        var result = RecordingOutcome.Read(Path.Combine(root, capture + ".outcome.json"));
        Check(result.CaptureRef == capture && result.SessionStartLocal.EqualsExact(Anchor.ToLocalTime()) &&
            result.CaptureStartLocal.EqualsExact(Anchor.AddTicks(Start - Origin).ToLocalTime()),
            "Lost a temporary reference or computed local time.");
    }

    /// <summary>Checks that an identical retry skips the write and a failed replacement preserves the original bytes.</summary>
    private static void ReplacementFailure(string folder, string path, string stage, RecordingOutcome frozen,
        RecordingOutcome failed)
    {
        byte[] original = File.ReadAllBytes(path);
        File.WriteAllText(stage, "another publisher");
        File.SetLastWriteTimeUtc(path, Anchor.UtcDateTime);
        DateTime stamp = File.GetLastWriteTimeUtc(path);
        frozen.Publish(folder);
        Throws<IOException>(() => failed.Publish(folder));
        Check(File.ReadAllText(stage) == "another publisher" && File.GetLastWriteTimeUtc(path) == stamp,
            "Unchanged evidence was rewritten or a competing publisher was disturbed.");
        File.Delete(stage);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try { Throws<UnauthorizedAccessException>(() => failed.Publish(folder)); }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
        if (OperatingSystem.IsWindows())
        {
            // Permit both reads but block the final replacement after the new evidence has flushed.
            using var reader = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try { Throws<IOException>(() => failed.Publish(folder)); }
            catch (UnauthorizedAccessException) { }
        }
        Throws<InvalidDataException>(() => Record(session: Guid.NewGuid()).Publish(folder));
        Throws<InvalidDataException>(() => Record(capture: Guid.NewGuid()).Publish(folder));
        Check(File.ReadAllBytes(path).SequenceEqual(original) && !File.Exists(stage), "Damaged prior evidence on failure.");
    }

    /// <summary>Checks that additive minor versions remain readable and that damaged records and newer schemas resist replacement.</summary>
    private static void Validate(string folder, string path, string stage, RecordingOutcome next)
    {
        string original = File.ReadAllText(path);
        void Damaged(string text)
        {
            File.WriteAllText(path, text);
            Throws<InvalidDataException>(() => RecordingOutcome.Read(path));
            Throws<InvalidDataException>(() => next.Publish(folder));
            Check(File.ReadAllText(path) == text && !File.Exists(stage), "Replaced damaged evidence.");
        }
        Damaged(original[..^1]);
        Damaged("{\"outcome\":\"cancelled\"," + original[1..]);
        Damaged(original + new string(' ', 16 * 1024));
        var changes = new Dictionary<string, JsonNode?>
        {
            ["kind"] = "checkpoint", ["schema_version"] = "one", ["session_guid"] = Guid.Empty.ToString(),
            ["capture_guid"] = "unknown", ["capture_ref"] = Capture + "_Description", ["session_ref"] = "S1234",
            ["outcome"] = "unknown", ["last_checkpoint"] = 0, ["cutoff_ticks"] = Start - 1, ["frequency_hz"] = 0,
            ["origin_ticks"] = Start + 1, ["start_ticks"] = null, ["utc_anchor"] = "2026-03-08T07:59:15",
            ["capture_start_local"] = Anchor, ["session_start_local"] = Anchor.AddTicks(1),
            ["final_publication"] = "failed", ["native_error"] = long.MaxValue, ["reason_code"] = "io_error",
            ["unknown"] = true
        };
        foreach (var change in changes)
        {
            var json = JsonNode.Parse(original)!;
            json[change.Key] = change.Value;
            Damaged(json.ToJsonString());
        }
        foreach (string schema in new[] { "1.10", "2.0" })
        {
            var json = JsonNode.Parse(original)!;
            json["schema_version"] = schema;
            json["addition"] = "preserve";
            string future = json.ToJsonString();
            File.WriteAllText(path, future);
            if (schema == "1.10") Check(RecordingOutcome.Read(path).CaptureId == CaptureId, "Rejected additive evidence.");
            else Throws<NotSupportedException>(() => RecordingOutcome.Read(path));
            Throws<NotSupportedException>(() => next.Publish(folder));
            Check(File.ReadAllText(path) == future && !File.Exists(stage), "Overwrote a newer format.");
        }
        File.WriteAllText(path, original);
    }
}
