// Sounding · Phase snapshot export tests
//
// Purpose
//   Detect mutable cutoff data and lost phase evidence after raw rollover.
// Responsibilities
//   Compare saved and live evidence at capacity, during continued recording, and with no phases.

using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using Sounding;
using static WriterFixture;

internal static class PhaseExportFixture
{
    /// <summary>Runs full and empty phase publications in isolated storage.</summary>
    internal static void Run()
    {
        var root = Scratch();
        try
        {
            Capacity(root);
            Empty(root);
            foreach (int minor in new[] { 0, 1 })
            {
                string legacy = RecordingLibraryFixture.Legacy(root, Guid.NewGuid(), minor);
                Check(CaptureReader.Open(legacy).Phases.Count == 0, $"Missing phases rejected for schema 1.{minor}.");
            }
            Console.WriteLine("PASS maximum phase snapshot, concurrent recording, raw and marker rollover, and final equivalence");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Seals a full table and checks that subsequent sampling and rollover preserve the published cutoff.</summary>
    private static void Capacity(string root)
    {
        long now = 0;
        const int hz = 3000;
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var session = new CaptureSession(new SessionClock(() => now, hz, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(42, null),
            submitCheckpoint: write => Task.Run(async () => { await gate.Task; return write(); }))
        {
            InstallationRoot = root, Format = CaptureFormat.Compressed
        };
        session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(240));
        var history = session.History!;
        void Boundary(bool begin)
        {
            var error = session.MarkPhase(null, session.CaptureId!.Value, begin ? PhaseAction.Begin : PhaseAction.End,
                begin ? null : history.Phases.Active!.Start.Id, begin ? "=Survey, \"港\"" : null, "UI",
                begin ? "'opening" : "+end", out _, out _);
            Check(error == null, "Unexpected capacity boundary rejection.");
        }
        void Frames(int n, int ticks)
        {
            for (int i = 0; i < n; i++) history.RecordFrame(now, now += ticks);
        }

        Boundary(true);
        foreach (int ticks in new[] { 25, 50, 100, 150 }) Frames(1, ticks);
        Boundary(false);
        Boundary(true);
        Frames(600, 50);
        Frames(600, 100);
        Boundary(false);
        Boundary(true);
        Frames(3000, 50);
        history.RecordMemory(now, 0);
        now += 20 * hz;
        session.StartSegment();
        history.RecordMemory(now, 5);
        Frames(3000, 50);
        Boundary(false);
        Boundary(true);
        Boundary(false);
        Frames(520, 150);
        for (int i = 4; i < 248; i++)
        {
            Boundary(true);
            Frames(1, 50);
            Boundary(false);
        }
        for (int i = 0; i < 8; i++) Boundary(true);
        for (int i = 0; i < 16; i++) session.Mark();
        Frames(25, 100);
        now = 240 * hz;

        var timer = Stopwatch.StartNew();
        long before = GC.GetAllocatedBytesForCurrentThread();
        session.PollCheckpoints();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        timer.Stop();
        Console.WriteLine($"  Maximum cutoff, including writer reservation and dispatch, {timer.Elapsed.TotalMilliseconds:F3} ms, {bytes} B.");
        try
        {
            Check(session.Checkpoints!.Busy, "Publication did not start.");
            Frames(10, 50);
            Boundary(false);
            Check(session.Mark(), "Blocked while publishing.");
        }
        finally { gate.SetResult(true); }
        string checkpoint = session.Checkpoints.Pending!.GetAwaiter().GetResult();
        session.PollCheckpoints();
        var cp = CheckpointReader.Open(checkpoint);
        Check(cp.CutoffTicks == 240 * hz && cp.Phases.Count == 256 && cp.Phases[255] is
            { State: PhaseState.Active, Start.Depth: 8, Start.ParentId: "P0255", Inclusive.Frames: 25 } &&
            cp.Manifest.GetProperty("bookmarks_overwritten").GetInt32() == 8 &&
            cp.Manifest.GetProperty("automatic_events_overwritten").GetInt32() > 0, "Changed sealed capacity evidence.");
        Check(session.Stop(), "Stop failed.");
        var data = session.Frozen!;
        timer.Restart();
        string zip = Save(session, root, "Probe", selection: null);
        timer.Stop();
        var meta = CaptureManifest.Create(data, "Probe", null);
        string plain = Directory.CreateDirectory(Path.Combine(root, Path.GetFileNameWithoutExtension(zip))).FullName;
        FinalIntegrity.Write(plain, new PublicationFiles(), save => FinalFormat.Write(data, meta, save));
        Console.WriteLine($"  Full phase CSV {new FileInfo(Path.Combine(plain, "phases.csv")).Length} B, " +
            $"ZIP {new FileInfo(zip).Length} B in {timer.Elapsed.TotalMilliseconds:F3} ms.");
        using var archive = ZipFile.OpenRead(zip);
        Check(archive.Entries.Count == 9, "Missing final entries.");
        foreach (var entry in archive.Entries)
        {
            using var stream = entry.Open();
            using var file = File.OpenRead(Path.Combine(plain, entry.Name));
            Check(SHA256.HashData(file).SequenceEqual(SHA256.HashData(stream)), $"Final mismatch in {entry.Name}.");
        }
        foreach (var phases in new[] { cp.Phases, CaptureReader.Open(zip).Phases, CaptureReader.Open(plain).Phases })
        {
            Check(phases.Count == 256 && phases[0] is
                { Start.Marker.Label: "=Survey, \"港\"", Start.Marker.Note: "'opening", End.Note: "+end",
                  Inclusive: { Frames: 4, Hitches: 1, Above30: 1, Above60: 2, Above120: 3, RetainedFrames: 0,
                      Percentiles: { Complete: true, Median: 50, P95: 150, P99: 150 } } },
                "Lost boundaries, budgets, or exact ranks after rollover.");
            Check(phases[1].Inclusive is { Frames: 1200, Fps: 40, RetainedFrames: 0 } &&
                phases[2].Inclusive is { Frames: 6000, Fps: 60, GapTicks: 60000, Segments: 2, Percentiles.Complete: false } &&
                phases[2].Inclusive.Memory(Metric.GcUsed) is { First: 0, Last: 5, NetChange: null } &&
                phases[3].Inclusive is { Frames: 0, Fps: null, Percentiles.Count: 0 }, "Cumulative accounting changed.");
            if (phases != cp.Phases) Check(phases[255] is { State: PhaseState.Completed, Inclusive.Frames: 35 } &&
                phases[254].State == PhaseState.Truncated, "Recording did not continue during publication.");
        }
    }

    /// <summary>Checks the published phase representation for a recording with no phases.</summary>
    private static void Empty(string root)
    {
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(43, null)) { InstallationRoot = root, Format = CaptureFormat.Uncompressed };
        session.StartCapture(RecordingMode.Continuous);
        now++;
        Check(session.Stop(), "Empty stop.");
        var path = Save(session, root, selection: null);
        string table = Path.Combine(path, "phases.csv");
        Check(File.ReadAllLines(table).Single() == PhaseTable.Header && CaptureReader.Open(path).Phases.Count == 0,
            "Invalid empty phase table.");
        string manifest = Path.Combine(path, "manifest.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(manifest))!.AsObject();
        json.Remove("phase_count");
        File.WriteAllText(manifest, json.ToJsonString());
        File.WriteAllText(table, "phase_id,parent_id,depth,label,category,note,start_ticks,end_ticks,state\r\n");
        ReopenFixture.Refresh(path);
        Check(CaptureReader.Open(path).Phases.Count == 0, "Pre-phase 2.0 recording failed to open.");
    }
}
