// -----------------------------------------------------------------------------
// Sounding
// Checkpoint snapshot fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify that a sealed snapshot owns its evidence through recorder mutation, release, and reuse.
//
// Responsibilities
//   Detect changes to deferred serialization, lost cumulative measurements, and misordered retained markers.
//
// -----------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using Sounding;
using static WriterFixture;

internal static class CheckpointSnapshotFixture
{
    private const long Start = 1_000;

    /// <summary>Seals and writes snapshots across history rollover and a protected tail, then compares repeated serialization.</summary>
    internal static void Run()
    {
        long now = 100;
        var context = new ScenarioContext(ScenarioKind.MainMenu);
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, 1_000, DateTimeOffset.UnixEpoch),
            s => source = s, reserve: () => new SessionAllocation(37, null), detect: () => context)
        {
            InstallationRoot = Path.GetFullPath("artifacts")
        };
        now = Start;
        var owner = Guid.NewGuid();
        var options = new CheckpointOptions(30);
        session.StartControlled(owner, "Bridge", "Watch", "Run", "Override", RecordingMode.Continuous, options);
        var history = session.History!;
        var target = session.CaptureId!.Value;
        now += 30_000;
        var empty = new CheckpointSnapshot(session, 1, now, now, 30, 30, 0, 0, 0);

        source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        context = new ScenarioContext(ScenarioKind.Loading);
        session.PollScenario();
        var mission = new MissionReading(MissionStatus.Playing, 123.5, 2, 1.75);
        var counters = new CounterSet();
        counters.Catalog.GraphicsApi = "Direct3D11";
        counters.Catalog.GameVersion = @"C:\private\game";
        counters.Bind(Metric.DrawCalls, () => new CounterValue(0));
        counters.Disable(Metric.Triangles, Missing.NotAdvertised);
        history.ScriptsHash = MissionBinding.QualifiedHash;
        void Frame(int duration)
        {
            long begin = now;
            now += duration;
            history.RecordFrame(begin, now, mission, counters);
        }
        foreach (int duration in new[] { 100, 0, 1, 9, 17, 34, 50 }) Frame(duration);
        history.RecordMemory(now, 9_000);
        var requested = DateTimeOffset.UnixEpoch.AddMinutes(1);
        Bookmark Mark() => session.MarkControlled(owner, target, Label, "'UI", " @note, 東京",
            requested, requested.AddMilliseconds(5))!.Value;
        Mark();
        now = Start + 60_000;
        var earlier = new CheckpointSnapshot(session, 2, now, now, 30, 30, 1, 0, 0);

        session.StartSegment();
        for (int i = 0; i < 515; i++)
        {
            session.Mark(MarkerKind.PanelShown);
            Mark();
        }
        context = new ScenarioContext(ScenarioKind.Scenario);
        session.PollScenario();
        Frame(100);
        var bookmark = Mark();
        Check(session.TakeManualControl(target) && session.Mark(), "Takeover and manual marker failed.");
        for (int i = 0; i < CaptureHistory.FrameCapacity; i++) Frame(40 - (i % 4) * 10);

        history.RecordMemory(now += 1_000, null);
        for (int i = 0; i < 7_200; i++) history.RecordMemory(now += 1_000, i);
        for (int i = 0; i < 513; i++) session.StartSegment();
        const long due = Start + 245 * 30_000;
        long beginSeal = System.Diagnostics.Stopwatch.GetTimestamp();
        long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        var latest = new CheckpointSnapshot(session, 245, due, now, 30, 30, 2, 241, 1);

        long sealedBytes = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(beginSeal);
        Console.WriteLine($"  Rollover snapshot sealed in {elapsed.TotalMilliseconds:F3} ms, {sealedBytes} B allocated.");

        // Defer every write until after mutation, release, and replacement of the recorder.
        Frame(200);
        context = new ScenarioContext(ScenarioKind.MissionEditor);
        session.PollScenario();
        counters.Catalog.GraphicsApi = "Changed";
        history.ScriptsHash = "Changed";
        Check(session.Cancel(), "Could not release the active checkpoint fixture.");
        session.StartCapture(RecordingMode.FreezeOnHitch, options);
        Empty(Write(empty));
        Earlier(Write(earlier), owner, target);
        var files = Task.Run(() =>
        {
            long begin = System.Diagnostics.Stopwatch.GetTimestamp();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            var written = Write(latest);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            var duration = System.Diagnostics.Stopwatch.GetElapsedTime(begin);
            Console.WriteLine($"  Worker serialized {written.Values.Sum(file => file.Length)} B in {duration.TotalMilliseconds:F3} ms, {allocated} B allocated including buffers.");
            return written;
        }).GetAwaiter().GetResult();
        Rollover(files, bookmark, owner);
        var second = Write(latest);
        Check(files.All(file => file.Value.SequenceEqual(second[file.Key])), "Repeated snapshot bytes changed.");

        long armed = now;
        var protectedTail = session.History!;
        protectedTail.RecordFrame(now, now += 1);
        now = armed + 29_900 - 2 * (CaptureHistory.FrameCapacity - 1);
        for (int i = 1; i < CaptureHistory.FrameCapacity; i++) protectedTail.RecordFrame(now, now += 2);
        protectedTail.RecordFrame(now, now += 50);
        counters.Bind(Metric.Gpu, () => new CounterValue(100));
        protectedTail.RecordFrame(now, now += 20, counters: counters);
        now = armed + 30_000;
        session.ReadManualScenario = () => "Manual watch";
        var tail = new CheckpointSnapshot(session, 1, now, now, 30, 30, 0, 0, 0);
        session.ReadManualScenario = () => "Later";
        using var doc = JsonDocument.Parse(Write(tail)["manifest.json"]);
        var manifest = doc.RootElement;
        Check(manifest.GetProperty("scenario_override").GetString() == "Manual watch" &&
            manifest.GetProperty("trigger").GetString() == "Hitch" &&
            manifest.GetProperty("recorder_state").GetString() == "tail" &&
            manifest.GetProperty("frames_trimmed").GetInt32() == 1 &&
            manifest.GetProperty("tail_frame_drops").GetInt32() == 1 &&
            manifest.GetProperty("minimum_ticks").GetInt64() == 1 &&
            manifest.GetProperty("capabilities").GetProperty("providers").EnumerateArray()
                .Single(item => item.GetProperty("id").GetString() == "Gpu").GetProperty("valid").GetInt32() == 1 &&
            manifest.GetProperty("percentiles").GetProperty("first_frame").GetInt32() == 2,
            "Tail trimming or drops lost cumulative extrema, GPU observations, or percentile scope.");
        Console.WriteLine("PASS immutable checkpoint cutoffs, rollover, overrides, cumulative statistics, and protected Tail");
    }

    /// <summary>Collects the three snapshot payloads and checks for a header-only phase table and open publisher streams.</summary>
    private static Dictionary<string, byte[]> Write(CheckpointSnapshot snapshot)
    {
        var files = new Dictionary<string, byte[]>();
        snapshot.Write((name, write) =>
        {
            using var stream = new MemoryStream();
            write(stream);
            Check(stream.CanWrite, "The snapshot closed a publisher stream.");
            files.Add(name, stream.ToArray());
        });
        Check(files.Count == 3 && Lines(files, "phases.csv") is [var header] &&
            header.StartsWith("phase_id,parent_id,", StringComparison.Ordinal), "Expected only three data files and an empty phase table.");
        return files;
    }

    /// <summary>Decodes the named payload as UTF-8 and returns its nonempty CRLF-delimited lines.</summary>
    private static string[] Lines(Dictionary<string, byte[]> files, string name) =>
        new UTF8Encoding(false, true).GetString(files[name]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Checks that an unobserved snapshot emits headers and empty measurement fields.</summary>
    private static void Empty(Dictionary<string, byte[]> files)
    {
        using var doc = JsonDocument.Parse(files["manifest.json"]);
        var manifest = doc.RootElement;
        Check(Lines(files, "markers.csv") is [var header] && header.StartsWith(CaptureTables.Markers, StringComparison.Ordinal) &&
            manifest.GetProperty("average_fps").ValueKind == JsonValueKind.Null &&
            manifest.GetProperty("percentiles").GetProperty("p99_ticks").ValueKind == JsonValueKind.Null &&
            manifest.GetProperty("unobserved_ticks").GetInt64() == 30_000 &&
            manifest.GetProperty("segments")[0].GetProperty("frame_boundary").ValueKind == JsonValueKind.Null,
            "An empty snapshot claimed measurements or included a later heartbeat.");
    }

    /// <summary>Checks the earlier snapshot's identity and coverage after the original recorder has been replaced.</summary>
    private static void Earlier(Dictionary<string, byte[]> files, Guid owner, Guid target)
    {
        using var doc = JsonDocument.Parse(files["manifest.json"]);
        var manifest = doc.RootElement;
        var ranks = manifest.GetProperty("percentiles");
        Check(manifest.GetProperty("schema_version").GetString() == "2.0" &&
            manifest.GetProperty("kind").GetString() == "checkpoint" &&
            manifest.GetProperty("capture_guid").GetGuid() == target && manifest.GetProperty("controller_guid").GetGuid() == owner &&
            manifest.GetProperty("capture_ref").GetString() == "S0037-C0001" && !manifest.TryGetProperty("completion", out _) &&
            !manifest.TryGetProperty("manual_takeover", out _) && manifest.GetProperty("scenario_transitions").GetInt32() == 1 &&
            manifest.GetProperty("latest_context").GetProperty("context").GetString() == "loading" &&
            manifest.GetProperty("mode").GetString() == "continuous" && manifest.GetProperty("segments").GetArrayLength() == 1 &&
            Lines(files, "markers.csv").Length == 5, "Later observations leaked into an earlier checkpoint.");
        Check(manifest.GetProperty("valid_frames").GetInt32() == 6 && manifest.GetProperty("total_frames").GetInt32() == 7 &&
            manifest.GetProperty("observed_ticks").GetInt64() == 211 && manifest.GetProperty("hitches").GetInt32() == 2 &&
            ranks.GetProperty("scope").GetString() == "capture" && ranks.GetProperty("samples").GetInt32() == 6 &&
            ranks.GetProperty("p50_ticks").GetInt64() == 17 && ranks.GetProperty("p95_ticks").GetInt64() == 100 &&
            Math.Abs(manifest.GetProperty("average_fps").GetDouble() - 6000d / 211) < 1e-10,
            "Zero intervals, gaps, or summed frame durations corrupted exact pacing.");
        string root = Scratch();
        try
        {
            var path = Directory.CreateDirectory(Path.Combine(root, "S0037_19700101-000000", "S0037-C0001.checkpoints", "0002"));
            File.WriteAllBytes(Path.Combine(path.FullName, "manifest.json"), files["manifest.json"]);
            var scan = new AllocationHistory();
            scan.Scan(root);
            Check(scan.Highest == 37 && scan.Warning == null, "Checkpoint identity failed allocation history reconciliation.");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Checks bounded retained rows, lifetime counters, capability evidence, and ordering at an equal tick.</summary>
    private static void Rollover(Dictionary<string, byte[]> files, Bookmark bookmark, Guid owner)
    {
        using var doc = JsonDocument.Parse(files["manifest.json"]);
        var manifest = doc.RootElement;
        long Count(string name) => manifest.GetProperty(name).GetInt64();
        var segments = manifest.GetProperty("segments");
        Check(Count("checkpoint_sequence") == 245 && Count("completed_checkpoints") == 2 &&
            Count("failed_checkpoints") == 1 && Count("skipped_checkpoints") == 241 &&
            Count("scheduled_ticks") == Start + 7_350_000 && Count("cutoff_ticks") == Start + 7_363_500 &&
            Count("delay_ticks") == 13_500 && Count("frame_discontinuities") == 1 &&
            Count("segment_count") == 515 && Count("segments_omitted") == 2 && segments.GetArrayLength() == 513 &&
            segments[0].GetProperty("segment").GetInt64() == 2 && segments[512].GetProperty("segment").GetInt64() == 515,
            "The snapshot lost scheduling evidence, gaps, or a marker's older segment.");
        Check(manifest.GetProperty("scenario").GetString() == "Override" && Count("scenario_transitions") == 2 &&
            manifest.GetProperty("initial_context").GetProperty("context").GetString() == "main_menu" &&
            manifest.GetProperty("latest_context").GetProperty("context").GetString() == "scenario" &&
            manifest.GetProperty("latest_context").GetProperty("title").ValueKind == JsonValueKind.Null &&
            manifest.GetProperty("owner").GetString() == "manual" &&
            manifest.GetProperty("manual_takeover").GetProperty("previous_controller_guid").GetGuid() == owner,
            "Takeover, override, or detected context changed across the cutoff.");
        var ranks = manifest.GetProperty("percentiles");
        Check(Count("total_frames") == 4104 && Count("valid_frames") == 4103 && Count("frames_overwritten") == 8 &&
            Count("observed_ticks") == 102_711 && Count("unobserved_ticks") == 7_363_500 - 102_711 &&
            Count("minimum_ticks") == 1 && Count("worst_ticks") == 100 && Count("hitches") == 3 &&
            Count("over_30fps_budget") == 1028 && Count("over_60fps_budget") == 3077 && Count("over_120fps_budget") == 4102 &&
            ranks.GetProperty("scope").GetString() == "retained_frames" && !ranks.GetProperty("full_capture_available").GetBoolean() &&
            ranks.GetProperty("samples").GetInt32() == 4096 && ranks.GetProperty("first_frame").GetInt64() == 9 &&
            ranks.GetProperty("last_frame").GetInt64() == 4104 && ranks.GetProperty("p50_ticks").GetInt64() == 20 &&
            ranks.GetProperty("p95_ticks").GetInt64() == 40 && ranks.GetProperty("p99_ticks").GetInt64() == 40,
            "Retained frame ranks disagreed with their window or replaced cumulative measurements.");

        var capabilities = manifest.GetProperty("capabilities");
        JsonElement Provider(string id) => capabilities.GetProperty("providers").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == id);
        var memory = Provider("GcUsed");
        Check(capabilities.GetProperty("graphics_api").GetString() == "Direct3D11" &&
            capabilities.GetProperty("game_version").ValueKind == JsonValueKind.Null &&
            capabilities.GetProperty("scripts_sha256").GetString() == MissionBinding.QualifiedHash &&
            Provider("DrawCalls").GetProperty("valid").GetInt64() == 4104 &&
            Provider("Triangles").GetProperty("reason").GetString() == "NotAdvertised" &&
            Count("gpu_overwritten") == 8 && Count("memory_overwritten") == 2 && Count("trends_overwritten") > 0 &&
            memory.GetProperty("valid").GetInt64() == 7201 && memory.GetProperty("unavailable").GetInt64() == 1 &&
            memory.GetProperty("status_changes").GetInt64() == 2 && memory.GetProperty("minimum").GetInt64() == 0 &&
            memory.GetProperty("maximum").GetInt64() == 9000 && memory.GetProperty("first_ticks").GetInt64() == Start + 30_211 &&
            memory.GetProperty("last_ticks").GetInt64() == Count("cutoff_ticks") && memory.GetProperty("net_change").GetInt64() == -1801,
            "Provider metadata, missing samples, or cumulative memory coverage changed after rollover.");

        var lines = Lines(files, "markers.csv");
        Check(lines.Length == 1025 && Count("automatic_events_overwritten") == 9 && Count("bookmarks_overwritten") == 6,
            "Automatic events and bookmarks must retain separate counts and overwrite budgets.");
        var csv = new CaptureCsv(lines[0], "kind,origin,marker_ref,frame,previous_context,context");
        csv.Read(lines[^5]);
        Check(csv["kind"] == "ScenarioChanged" && csv["previous_context"] == "loading" &&
            csv["context"] == "scenario" && csv.Real("elapsed_seconds") == 60 && csv.Long("segment") == 2,
            "The retained transition lost its original scene or time.");
        csv.Read(lines[^4]);
        Check(csv["kind"] == "Hitch" && csv.Long("frame") == 8 && csv.Long("start_ticks") == Start + 60_000 &&
            csv.Real("achieved_compression") == 1.75 && csv["frame_boundary"] == "player_loop_start",
            "A hitch outlived its frame but lost measurement evidence.");
        csv.Read(lines[^3]);
        Check(csv["origin"] == "external" && csv["marker_ref"] == "M0517" && csv["label"] == "'" + Label &&
            csv["category"] == "''UI" && csv["note"] == "' @note, 東京" && csv["created_at"] == bookmark.Created &&
            csv["received_at"] == bookmark.Received && csv["applied_at"] == bookmark.Applied && csv.Long("frame") == 8 &&
            csv.Real("mission_seconds") == 123.5 && csv.Real("requested_compression") == 2,
            "A bookmark lost its original context, UTF-8 text, or spreadsheet protection.");
        csv.Read(lines[^2]);
        Check(csv["kind"] == "ManualTakeover" && csv["origin"] == "automatic", "Missing takeover at the tied tick.");
        csv.Read(lines[^1]);
        Check(csv["origin"] == "manual" && csv["marker_ref"] == "M0518", "An equal-tick manual bookmark was reordered.");
    }
}
