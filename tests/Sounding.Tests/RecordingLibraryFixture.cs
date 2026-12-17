// Sounding · Final recording discovery tests
//
// Purpose
//   Check how a single session listing groups ZIPs and extracted copies.
// Responsibilities
//   Detect silent substitution, ambiguous short references, and measurement reads during browsing.

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sounding;
using static WriterFixture;

internal static class RecordingLibraryFixture
{
    private const string Reference = "S0071-C0001";

    /// <summary>Exercises mixed historical and current recordings in an isolated library.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try { Mixed(root); }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS mixed recording discovery, ambiguous identities, divergent copies, and explicit directory recovery");
    }

    /// <summary>Compares listing and full recovery as copies diverge, become unreadable, or share a reference.</summary>
    private static void Mixed(string root)
    {
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 1_000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(71, null)) { InstallationRoot = root };
        session.StartCapture(RecordingMode.Continuous);
        var first = session.CaptureId!.Value;
        session.History!.RecordFrame(now, now += 20, new MissionReading(MissionStatus.Playing, 17.25, 2));
        session.Stop();
        string zip = Save(session, root, selection: null);
        string parent = Path.GetDirectoryName(zip)!;
        Check(zip.EndsWith(".zip", StringComparison.Ordinal) && RecordingRecovery.Open(zip).Final != null,
            "The standalone compressed capture did not reopen.");
        string directory = Path.Combine(parent, Reference);
        ZipFile.ExtractToDirectory(zip, parent);
        Check(session.Finish(first), "Could not release the published recording.");
        session.Format = CaptureFormat.Uncompressed;
        session.StartCapture(RecordingMode.Continuous);
        session.Stop();
        string plain = Save(session, root, selection: null);
        string legacy = Legacy(parent, session.Id);
        Directory.CreateDirectory(Path.Combine(parent, "staging.partial"));
        File.WriteAllText(Path.Combine(parent, "staging.zip.partial"), "unfinished");
        File.WriteAllText(Path.Combine(parent, Reference + ".annotations.json"), "unrelated");

        string inventory = Path.Combine(directory, "checksums.sha256");
        var checksums = File.ReadAllLines(inventory);
        File.WriteAllLines(inventory, checksums.Reverse());
        string table = Path.Combine(directory, "frames.csv");
        using (File.Open(table, FileMode.Open, FileAccess.Read, FileShare.None))
        using (File.Open(Path.Combine(directory, "capabilities.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var listing = RecordingLibrary.List(parent);
            var pair = listing.Single(row => row.CaptureId == first);
            Check(listing.Length == 3 && pair.PreferredPath == zip && pair.Paths.SequenceEqual(new[] { zip, directory }) &&
                pair.Problem == null && !pair.Ambiguous && CaptureReader.Published(parent).ToHashSet().SetEquals(new[] { zip, plain, legacy }),
                "Browsing read a measurement, duplicated a matching copy, or missed an independent capture.");
        }
        Check(RecordingRecovery.Open(legacy).Final?.Manifest.Major == 1 &&
            RecordingRecovery.Inspect(parent, Reference).FinalPath == zip &&
            RecordingRecovery.Open(directory).FinalPath == directory,
            "An explicit path or a historical recording was redirected.");

        new RecordingOutcome(session.Id, first, "S0071", Reference, "discarded", 0, 20, 1000,
            DateTimeOffset.UnixEpoch, null, "published", null, null, 0).Publish(parent);
        Check(RecordingRecovery.Open(zip).Outcome == "discarded" && RecordingRecovery.Open(directory).Outcome == "discarded",
            "The ZIP and directory failed to share the same terminal evidence.");

        string original = File.ReadAllText(table);
        string changed = original.Replace("17.25", "18.25");
        Check(original != changed, "Missing fixture mission observation.");
        File.WriteAllText(table, changed);
        string digest = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(table)));
        File.WriteAllLines(inventory, checksums.Select(line => line.EndsWith("  frames.csv", StringComparison.Ordinal)
            ? digest + "  frames.csv" : line));
        var conflict = RecordingLibrary.List(parent).Single(row => row.CaptureId == first);
        Check(conflict is { PreferredPath: null, Problem: "conflict" } &&
            RecordingRecovery.Inspect(parent, Reference) is { Final: null, FinalProblem: "conflict" } &&
            RecordingRecovery.Open(zip).Final!.Frames[0].Mission.Seconds == 17.25 &&
            RecordingRecovery.Open(directory).Final!.Frames[0].Mission.Seconds == 18.25,
            "Divergent measurements were merged or prevented explicit source selection.");
        File.WriteAllText(table, original);
        File.WriteAllLines(inventory, checksums);

        // A stale inventory can appear to agree in a listing. Full recovery checks the bytes.
        byte[] archive = File.ReadAllBytes(zip);
        using (var update = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            using var stream = update.GetEntry(Reference + "/frames.csv")!.Open();
            stream.SetLength(0);
            stream.Write(Encoding.UTF8.GetBytes(changed));
        }
        Check(RecordingLibrary.List(parent).Single(row => row.CaptureId == first).PreferredPath == zip &&
            RecordingRecovery.Inspect(parent, Reference) is { FinalProblem: "damaged", Final: null } damaged &&
            damaged.AlternativePath == directory && RecordingRecovery.Open(directory).Final != null,
            "A readable ZIP with altered measurements hid the damage or its valid alternative.");
        File.WriteAllBytes(zip, archive[..32]);
        Check(RecordingLibrary.List(parent).Single(row => row.CaptureId == first).Problem == "damaged" &&
            RecordingRecovery.Open(zip) is { FinalProblem: "damaged", Final: null } truncated &&
            truncated.AlternativePath == directory, "A truncated ZIP silently selected its directory.");
        File.WriteAllText(table, changed);
        Check(RecordingRecovery.Open(zip).AlternativePath == null, "Offered an invalid directory as a recovery source.");
        File.WriteAllText(table, original);
        File.WriteAllBytes(zip, archive);

        string other = Directory.CreateDirectory(Path.Combine(root, "other")).FullName;
        using var second = new CaptureSession(new SessionClock(() => 0, 1_000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(71, null)) { InstallationRoot = other, Format = CaptureFormat.Uncompressed };
        second.StartCapture();
        second.Stop();
        string source = Save(second, other, selection: null);
        var imported = Directory.CreateDirectory(Path.Combine(parent, Reference + "_Imported"));
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(imported.FullName, Path.GetFileName(file)));
        var ambiguous = RecordingLibrary.List(parent).Where(item => item.CaptureRef == Reference).ToArray();
        Check(ambiguous.Length == 2 && ambiguous.All(item => item.Ambiguous), "Distinct GUIDs shared one short reference silently.");
        Throws<InvalidDataException>(() => RecordingRecovery.Inspect(parent, Reference));
        Check(RecordingRecovery.Inspect(parent, Reference, session.Id, first).FinalPath == zip &&
            RecordingRecovery.Open(imported.FullName) is { Outcome: "completed", OutcomeProblem: "damaged" },
            "A GUID selection drifted or unrelated outcome evidence applied to an imported recording.");
    }

    /// <summary>Builds an uncompressed 1.x final with empty sample tables and one summary row.</summary>
    internal static string Legacy(string parent, Guid session, int minor = 1)
    {
        string name = Guid.NewGuid().ToString("N");
        string folder = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        var files = new Dictionary<string, string>
        {
            ["frames.csv"] = CaptureTables.Frames, ["markers.csv"] = CaptureTables.Markers,
            ["memory.csv"] = CaptureTables.Memory, ["trends.csv"] = CaptureTables.Trends, ["gpu.csv"] = CaptureTables.Gpu,
            ["summary.csv"] = CaptureTables.Summary + "\nLegacy,0,0,,,,,0,0,NoSample"
        };
        foreach (var pair in files) File.WriteAllText(Path.Combine(folder, pair.Key), pair.Value + "\n");
        File.WriteAllBytes(Path.Combine(folder, "manifest.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            schema_major = 1, schema_minor = minor, session_id = session.ToString("N"), capture_id = name, generation = 3,
            kind = "final", mode = "baseline", scenario = "Legacy", completion = "Stopped",
            origin_ticks = 0, start_ticks = 0, end_ticks = 0, frequency_hz = 1000,
            utc_anchor = DateTimeOffset.UnixEpoch.ToString("O"),
            segments = new[] { new { segment = 1, start_ticks = 0, start_us = 0 } }, counters = Array.Empty<object>(),
            tables = files.Keys.Select(file => new { file, rows = file == "summary.csv" ? 1 : 0, overwritten = 0 })
        }));
        return folder;
    }
}
