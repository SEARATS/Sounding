// -----------------------------------------------------------------------------
// Sounding
// Checkpoint reopen fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify that an isolated published checkpoint can be recovered without access to the live recorder or related files.
//
// Responsibilities
//   Detect damaged inventories, inconsistent rows or metadata, and changes to the original evidence during recovery.
//
// -----------------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Sounding;
using static WriterFixture;

internal static class CheckpointReaderFixture
{
    private static readonly string[] Payload = { "manifest.json", "markers.csv", "phases.csv" };

    /// <summary>Exercises offline checkpoint recovery in a disposable directory.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try { Recover(root); }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS isolated checkpoint recovery, rollover, compatible additions, and corruption checks");
    }

    /// <summary>Reads an isolated empty snapshot, then reopens the populated and wrapped snapshots after releasing the recorder.</summary>
    private static void Recover(string root)
    {
        long now = -2_500;
        var context = new ScenarioContext(ScenarioKind.MainMenu);
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            s => source = s, reserve: () => new SessionAllocation(37, null), detect: () => context)
        {
            InstallationRoot = Path.GetFullPath("artifacts")
        };
        var owner = Guid.NewGuid();
        now = -1_500;
        session.StartControlled(owner, "Bridge", "Watch", "Run", "Override", RecordingMode.Continuous, new CheckpointOptions(30));
        var target = session.CaptureId!.Value;
        var history = session.History!;
        now += 30_000;
        string empty = Save(new CheckpointSnapshot(session, 1, now, now, 30, 30, 0, 0, 0), 1);
        Check(CheckpointReader.Open(empty).MarkerRows.Length == 0, "An empty checkpoint acquired markers.");

        void Bookmark() => Check(session.MarkControlled(owner, target, Label, "'UI", " @note, 東京",
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(1)).HasValue, "Bookmark setup failed.");
        Bookmark();
        source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        context = new ScenarioContext(ScenarioKind.Loading);
        session.PollScenario();
        session.StartSegment();
        context = new ScenarioContext(ScenarioKind.Scenario, "航海");
        session.PollScenario();
        var counters = new CounterSet();
        counters.Bind(Metric.Gpu, () => new CounterValue(1500));
        var mission = new MissionReading(MissionStatus.Playing, 17.25, 2, 1.75);
        void Frame(int duration) => history.RecordFrame(now, now += duration, mission, counters);
        Frame(50);
        Frame(10);
        Bookmark();
        Check(session.TakeManualControl(target) && session.Mark(), "Manual takeover setup failed.");
        history.RecordMemory(now, 0);
        history.RecordMemory(now += 1000, null);
        history.RecordMemory(now += 1000, 12);
        now = history.StartTicks + 90_100;
        string isolated = Save(new CheckpointSnapshot(session, 3, now - 100, now, 30, 30, 1, 1, 0), 3);

        for (int i = 0; i < 513; i++)
        {
            session.Mark(MarkerKind.PanelShown);
            session.Mark();
        }
        context = new ScenarioContext(ScenarioKind.MainMenu);
        session.PollScenario();
        Frame(50);
        for (int i = 0; i < CaptureHistory.FrameCapacity; i++) Frame(1);
        for (int i = 0; i < 515; i++) session.StartSegment();
        now = history.StartTicks + 300_000_000;
        string wrapped = Save(new CheckpointSnapshot(session, 10_000, now, now, 30, 30, 2, 9996, 1), 10_000);
        Check(session.Cancel(), "Fixture recording was not released.");

        var before = Directory.GetFiles(isolated).ToDictionary(path => path,
            path => (Time: File.GetLastWriteTimeUtc(path), Bytes: File.ReadAllBytes(path)));
        var data = CheckpointReader.Open(isolated);
        Check(data.SessionId == session.Id && data.CaptureId == target && data.SessionRef == "S0037" &&
            data.CaptureRef == "S0037-C0001" && data.Sequence == 3 && data.StartTicks == -1500 &&
            data.CutoffTicks == 88_600 && data.Frequency == 1000 && data.MarkerRows.Length == 7 &&
            data.Scenario == "Override" && data.InitialContext.Kind == ScenarioKind.MainMenu &&
            data.LatestContext.Kind == ScenarioKind.Scenario && data.LatestContext.Title == "航海" &&
            data.Transitions == 2 && data.Manifest.GetProperty("observed_ticks").GetInt64() == 60,
            "Isolated checkpoint recovery depended on the live recorder or adjacent files.");
        Check(Directory.GetFiles(isolated).Length == 4 && before.All(pair =>
            pair.Value.Time == File.GetLastWriteTimeUtc(pair.Key) && pair.Value.Bytes.SequenceEqual(File.ReadAllBytes(pair.Key))),
            "Recovery modified the original evidence.");
        var latest = CheckpointReader.Open(wrapped);
        Check(latest.Sequence == 10_000 && latest.MarkerRows.Length == 1024 && latest.Transitions == 3 &&
            latest.LatestContext.Kind == ScenarioKind.MainMenu &&
            latest.Manifest.GetProperty("percentiles").GetProperty("scope").GetString() == "retained_frames" &&
            latest.Manifest.GetProperty("segments_omitted").GetInt64() > 0,
            "Declared rollover, sequence gaps, or a missing marker invalidated the independent snapshot.");
        Damage(isolated);

        string Save(CheckpointSnapshot snapshot, long sequence)
        {
            // Deliberately unrelated parents. No session, outcome, final, or earlier checkpoint is available.
            string folder = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"),
                sequence.ToString("D4", CultureInfo.InvariantCulture))).FullName;
            snapshot.Write((name, write) =>
            {
                using var stream = File.Create(Path.Combine(folder, name));
                write(stream);
            });
            Digests(folder);
            return folder;
        }
    }

    /// <summary>Writes an independent SHA-256 inventory so validation can exercise deliberate structural changes.</summary>
    private static void Digests(string folder)
    {
        var list = new StringBuilder();
        foreach (string name in Payload)
        {
            byte[] hash = SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, name)));
            list.Append(Convert.ToHexStringLower(hash)).Append("  ").Append(name).Append('\n');
        }
        File.WriteAllText(Path.Combine(folder, "checksums.sha256"), list.ToString());
    }

    /// <summary>Checks required-file loss, digest mismatches, structural inconsistencies, and schema compatibility.</summary>
    private static void Damage(string folder)
    {
        string sha = Path.Combine(folder, "checksums.sha256");
        string manifest = Path.Combine(folder, "manifest.json"), markers = Path.Combine(folder, "markers.csv");
        string phases = Path.Combine(folder, "phases.csv");
        string original = File.ReadAllText(manifest), rows = File.ReadAllText(markers), header = File.ReadAllText(phases);
        void Reject() => Throws<InvalidDataException>(() => CheckpointReader.Open(folder));

        foreach (string name in Payload.Append("checksums.sha256"))
        {
            string path = Path.Combine(folder, name);
            byte[] bytes = File.ReadAllBytes(path);
            File.Delete(path);
            Reject();
            File.WriteAllBytes(path, bytes);
            File.AppendAllText(path, "!");
            Reject();
            File.WriteAllBytes(path, bytes);
        }
        var digests = File.ReadAllLines(sha);
        File.WriteAllLines(sha, new[] { digests[0], digests[1], digests[1] });
        Reject();
        File.WriteAllText(sha, string.Join('\n', digests).Replace("markers.csv", "../markers.csv"));
        Reject();

        // Fresh checksums isolate structural errors from byte corruption.
        void Change(string file, string contents)
        {
            File.WriteAllText(file, contents);
            Digests(folder);
        }
        void Invalid(Action<JsonObject> mutate)
        {
            var json = JsonNode.Parse(original)!.AsObject();
            mutate(json);
            Change(manifest, json.ToJsonString());
            Reject();
        }
        Invalid(j => j["capture_guid"] = j["session_guid"]!.GetValue<string>());
        Invalid(j => j["capture_ref"] = "S0038-C0001");
        Invalid(j => j["checkpoint_sequence"] = 4);
        Invalid(j => j["skipped_checkpoints"] = 0);
        Invalid(j => j["delay_ticks"] = 0);
        Invalid(j => j["total_frames"] = 100);
        Invalid(j => j["unobserved_ticks"] = 0);
        Invalid(j => j["average_fps"] = 0);
        Invalid(j => j["percentiles"]!["scope"] = "retained_frames");
        Invalid(j => j["percentiles"]!["p50_ticks"] = 11);
        Invalid(j => j["scenario_transitions"] = 1);
        Invalid(j => j["latest_context"]!["title"] = "/home/unsafe");
        Invalid(j => j["segments"]![1]!["start_ticks"] = 4_000_000);
        Invalid(j => j["capabilities"]!["providers"]![0]!["unit"] = "seconds");
        Invalid(j => j["capabilities"]!["providers"]![6]!["net_change"] = 1);
        Invalid(j => j["capabilities"]!["providers"]![6]!["valid"] = 3);
        Change(manifest, "{\"kind\":\"checkpoint\"," + original.Substring(1));
        Reject();
        Change(manifest, new string(' ', 1024 * 1024 + 1));
        Reject();
        Change(manifest, original.Replace("\"2.0\"", "\"3.0\""));
        Throws<NotSupportedException>(() => CheckpointReader.Open(folder));
        Change(manifest, original);
        foreach (var corrupted in new[]
        {
            rows.Replace("M0002", "M0001"), rows.Replace("M0001", "M0099"),
            rows.Replace("ScenarioChanged", "PanelHidden"), rows.Replace("elapsed_seconds", "time_us"),
            rows.Replace("'  =1+2", "  =1+2"), rows.Replace(",Hitch,", ",Manual,")
        })
        {
            Check(corrupted != rows, "Marker damage fixture did not change the input.");
            Change(markers, corrupted);
            Reject();
        }
        Change(markers, rows);
        Change(phases, header + "unrecognized phase\r\n");
        Reject();
        Change(phases, header.Replace("depth", "missing"));
        Reject();
        Change(phases, "extra," + header);
        Change(markers, "extra," + rows.TrimEnd().Replace("\r\n", "\r\nextra,") + "\r\n");
        Change(manifest, "{\"extra\":true," + original.Substring(1).Replace("\"2.0\"", "\"2.10\""));
        Check(CheckpointReader.Open(folder).Manifest.GetProperty("extra").GetBoolean(),
            "A compatible minor addition or reordered CSV columns prevented recovery.");
    }
}
