// Sounding · Recording identity and reservation tests
//
// Purpose
//   Detect reused numbers and identity changes across retries, restarts, and failures.
// Responsibilities
//   Exercise recorder transitions, reconcile state with saved recordings, and
//   interrupt a separate allocator between the two state file publications.
//   Verify that only manual recording can fall back to a temporary reference.

using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using Sounding;
using static WriterFixture;

internal static class IdentityFixture
{
    /// <summary>Runs each identity scenario against an isolated installation.</summary>
    internal static void Run()
    {
        string root = Scratch();
        string Install(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        try
        {
            Lifecycle(Install("recorder"));
            Recovery(Install("recovery"));
            History(Install("history"));
            Unavailable(Install("protected"));
            Interruption(Install("competing"));
            Console.WriteLine("PASS session and capture identities, reconciliation, contention, interrupted publication, and fallback");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Locates the simulated installation’s Sounding data directory.</summary>
    private static string Data(string root) => Path.Combine(root, "Sounding");
    /// <summary>Locates the primary reservation counter.</summary>
    private static string State(string root) => Path.Combine(Data(root), "state.json");
    /// <summary>Locates the independently published backup counter.</summary>
    private static string Backup(string root) => State(root) + ".bak";

    /// <summary>Writes a known counter with an extra field to detect lossy updates.</summary>
    private static void Seed(string path, long number, string schema = "1.0") =>
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            schema_version = schema, last_session_number = number, extra = new { preserved = true }
        }));

    /// <summary>Reads the persisted counter independently of the allocator.</summary>
    private static long Read(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        return doc.RootElement.GetProperty("last_session_number").GetInt64();
    }

    /// <summary>Checks one reservation across multiple arms and stable GUIDs through export retries.</summary>
    private static void Lifecycle(string root)
    {
        int reservations = 0;
        long now = 0;
        var allocator = new SessionAllocator(root);
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, Hz, DateTimeOffset.UnixEpoch),
            s => source = s, reserve: () => { reservations++; return allocator.Reserve(); });
        for (int i = 0; i < 10_000; i++) session.PollTail();
        Check(session.Id != Guid.Empty && session.SessionRef == null && session.CaptureId == null &&
            CapturePanel.IdentityLabel(session) == "Unassigned" && reservations == 0 && !Directory.Exists(Data(root)),
            "Idle session reserved a number.");
        session.StartCapture();
        Guid first = session.CaptureId!.Value;
        Check(first != Guid.Empty && session.CaptureRef == "S0001-C0001" && session.SessionRef == "S0001" &&
            session.IdentityWarning == null && Read(State(root)) == 1 && Read(Backup(root)) == 1,
            "First recording did not persist both reservations.");
        Throws<InvalidOperationException>(session.StartAutomatedCapture);
        source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        for (int i = 0; i < 10_000; i++) source.SampleFrame(now, now += 1000);
        session.StartSegment();
        Check(session.Freeze() && session.Stop() && session.Frozen!.LastSegment.CaptureRef == "S0001-C0001" &&
            session.CaptureId == first && reservations == 1, "Sampling or freezing changed identity or allocated again.");
        string blocked = Path.Combine(root, "blocked");
        File.WriteAllText(blocked, "file");
        Throws<IOException>(() => Save(session, blocked, selection: null));
        Check(session.CaptureId == first && session.CaptureRef == "S0001-C0001", "Failed export changed identity.");
        string saved = Save(session, root, selection: null);
        var reopened = CaptureReader.Open(saved);
        Check(Guid.Parse(reopened.Manifest.SessionId) == session.Id && Guid.Parse(reopened.Manifest.CaptureId) == first &&
            session.Finish(first) && session.CaptureId == null && session.CaptureRef == null &&
            session.SessionRef == "S0001", "Retry or Finish lost the authoritative identity.");

        Seed(State(root), 150, "2.0");
        session.StartAutomatedCapture();
        Guid second = session.CaptureId!.Value;
        Check(second != first && session.CaptureRef == "S0001-C0002" && session.Cancel() &&
            session.CaptureRef == null && session.CaptureId == null, "Cancel reused or retained the capture.");
        session.StartCapture();
        Check(session.CaptureRef == "S0001-C0003" && session.Stop() && !session.Discard(second) &&
            session.Discard(session.CaptureId!.Value) && session.CaptureId == null && session.CaptureRef == null &&
            reservations == 1 && Read(State(root)) == 150, "Re-arm consulted changed state or accepted a stale target.");

        var number = typeof(CaptureSession).GetField("captureNumber", BindingFlags.Instance | BindingFlags.NonPublic)!;
        number.SetValue(session, 9999L);
        session.StartCapture();
        Check(session.CaptureRef == "S0001-C10000" && session.Cancel(), "Capture reference wrapped.");
        number.SetValue(session, long.MaxValue);
        Throws<OverflowException>(session.StartCapture);
        Check(session.State == CaptureState.Idle && reservations == 1, "Overflow reached reservation.");
        Console.WriteLine("  10,000 idle polls, 10,000 samples, four arms, and one reservation. Export retry retained both GUIDs.");
    }

    /// <summary>Checks gaps after failed setup, recovery from surviving evidence, and preservation of damaged files.</summary>
    private static void Recovery(string root)
    {
        Directory.CreateDirectory(Data(root));
        var allocator = new SessionAllocator(root);
        Seed(Backup(root), 41, "1.10");
        bool fail = true;
        using var session = new CaptureSession(new SessionClock(), _ =>
        {
            if (fail) throw new InvalidOperationException("setup");
        }, reserve: allocator.Reserve);
        Throws<InvalidOperationException>(session.StartCapture);
        Check(session.SessionRef == null && session.CaptureId == null && session.State == CaptureState.Idle &&
            Read(State(root)) == 42 && Read(Backup(root)) == 42, "Failed first arm did not preserve the gap.");
        fail = false;
        session.StartCapture();
        Check(session.CaptureRef == "S0043-C0001", "Reused the failed reservation.");
        Check(File.ReadAllText(State(root)) == File.ReadAllText(Backup(root)), "Rebuilt primary lost backup additions.");
        using var copy = JsonDocument.Parse(File.ReadAllBytes(Backup(root)));
        Check(copy.RootElement.GetProperty("schema_version").GetString() == "1.10" &&
            copy.RootElement.GetProperty("extra").GetProperty("preserved").GetBoolean(), "Lost a compatible addition.");
        File.WriteAllText(State(root), "{broken");
        Check(allocator.Reserve().Reference == "S0044", "Damaged primary ignored backup.");
        Seed(State(root), 9999);
        Check(allocator.Reserve().Reference == "S10000", "Higher primary or fifth digit lost.");
        Seed(Backup(root), 10001);
        Check(allocator.Reserve().Reference == "S10002", "Higher backup lost.");
        File.WriteAllText(State(root), "damaged primary");
        File.WriteAllText(Backup(root), "damaged backup");
        Throws<SessionAllocationException>(() => allocator.Reserve());
        Check(File.ReadAllText(State(root)) == "damaged primary" && File.ReadAllText(Backup(root)) == "damaged backup",
            "Unsafe recovery changed damaged state.");
        string folder = Folder(root, "S0123");
        var repaired = allocator.Reserve();
        Check(repaired.Reference == "S0124" && repaired.Warning != null &&
            Directory.GetFiles(Data(root), "*.damaged").Select(File.ReadAllText).ToHashSet().SetEquals(
                new[] { "damaged backup", "damaged primary", "{broken" }), "Recovery discarded damaged evidence.");
        Directory.Delete(folder);
        Check(allocator.Reserve().Reference == "S0125", "Removing a recording decreased the counter.");
    }

    /// <summary>Creates a dated session directory with a descriptive suffix.</summary>
    private static string Folder(string root, string reference) =>
        Directory.CreateDirectory(Path.Combine(Data(root), "Captures", reference + "_20261214-143000_Renamed")).FullName;

    /// <summary>Creates fresh GUIDs so reused references can model conflicting recordings.</summary>
    private static string Manifest(string reference, string kind = "final") =>
        JsonSerializer.Serialize(new
        {
            schema_version = "2.0", kind, session_ref = reference, session_guid = Guid.NewGuid(),
            capture_ref = reference + "-C0001", capture_guid = Guid.NewGuid()
        });

    /// <summary>Places a manifest in an unpacked recording or checkpoint directory.</summary>
    private static string Loose(string folder, string name, string json)
    {
        string path = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, name)).FullName, "manifest.json");
        File.WriteAllText(path, json);
        return path;
    }

    /// <summary>Checks which names and manifests advance numbering without reading or rewriting frame data.</summary>
    private static void History(string root)
    {
        var allocator = new SessionAllocator(root);
        string[] ignored = ["S0000", "S00099", "S99999999999999999999", "TMP-7F3A91C24B80", "Anything_S9999", Guid.NewGuid().ToString("N")];
        foreach (string name in ignored) Loose(Folder(root, name), "S9999-C0001", Manifest("S9999"));
        Loose(Folder(Path.Combine(root, "external"), "S0150"), "S0150-C0001", Manifest("S0150"));
        Seed(State(root), 42);
        Check(allocator.Reserve().Reference == "S0043", "An external or unrecognized history advanced numbering.");
        Seed(State(root), 142);
        Seed(Backup(root), 147);
        string folder = Folder(root, "S0150");
        string path = Loose(folder, "S0150-C0001_New_Name", Manifest("S0120"));
        string table = Path.Combine(Path.GetDirectoryName(path)!, "frames.csv");
        using var held = File.Create(table);
        string text = File.ReadAllText(path);
        var result = allocator.Reserve();
        Check(result.Reference == "S0151" && result.Warning!.Contains("Conflicting") && File.ReadAllText(path) == text,
            "Contradictory evidence was lost or rewritten.");
        File.Delete(State(root));
        File.Delete(Backup(root));
        string reverse = Loose(Folder(root, "S0120"), "S0120-C0001", Manifest("S0160"));
        Check(allocator.Reserve().Reference == "S0161", "Lost higher manifest with both state files missing.");
        using (File.Open(reverse, FileMode.Open, FileAccess.Read, FileShare.None))
            Throws<SessionAllocationException>(() => allocator.Reserve());
        Check(Read(State(root)) == 161, "Inaccessible evidence allowed allocation.");
        string checkpoint = Path.Combine(folder, "S0150-C0002.checkpoints");
        Loose(checkpoint, "0001", Manifest("S0170", "checkpoint"));
        Check(allocator.Reserve().Reference == "S0171", "Checkpoint-only history ignored.");
        string zip = Path.Combine(folder, "S0150-C0003.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("S0150-C0003/manifest.json").Open()))
            writer.Write(Manifest("S0180"));
        byte[] before = File.ReadAllBytes(zip);
        Check(allocator.Reserve().Reference == "S0181" && File.ReadAllBytes(zip).SequenceEqual(before),
            "ZIP evidence ignored or modified.");
        Loose(folder, "S0150-C0004", Manifest("S99999x"));
        Loose(Folder(root, "S0190"), "S0190-C0001", "{broken");
        var damaged = allocator.Reserve();
        Check(damaged.Reference == "S0191" && damaged.Warning!.Contains("damaged"), "Failed to warn on damaged history.");

        root = Path.Combine(root, "independent");
        allocator = new SessionAllocator(root);
        string copies = Folder(root, "S0200");
        string original = Manifest("S0200");
        Loose(copies, "S0200-C0001_One", original);
        Loose(copies, "S0200-C0001_Two", original);
        Seed(State(root), 200);
        Seed(Backup(root), 200);
        Check(allocator.Reserve().Warning == null, "Matching copies were treated as conflicting.");
        Loose(copies, "S0200-C0001_Three", Manifest("S0200"));
        Check(allocator.Reserve().Warning!.Contains("Conflicting"), "Distinct GUIDs with the same reference were merged.");
        Console.WriteLine("  State 142/147, folder 150, and manifest 120 yielded S0151. Higher loose, checkpoint, and ZIP references counted.");
    }

    /// <summary>Checks automated refusal and the lifetime of a manual fallback after storage recovers.</summary>
    private static void Unavailable(string root)
    {
        Directory.CreateDirectory(Data(root));
        var allocator = new SessionAllocator(root);
        var tooLong = new SessionAllocator(Path.Combine(root, new string('x', 200)));
        Check(Throws<SessionAllocationException>(() => tooLong.Reserve()).Reason == "path_budget_exceeded",
            "Generated path budget was mistaken for a native path failure.");
        Seed(State(root), 10);
        Seed(Backup(root), 42, "2.0");
        string protectedState = File.ReadAllText(Backup(root));
        var warnings = new List<string>();
        var id = Guid.Parse("7f3a91c2-4b80-4a01-b101-222222222222");
        using var session = new CaptureSession(new SessionClock(), sessionId: id, reserve: allocator.Reserve, warn: warnings.Add);
        var failure = Throws<SessionAllocationException>(session.StartAutomatedCapture);
        Check(failure.Reason == "session_allocation_unavailable" && failure.ExitCode == 3 &&
            session.State == CaptureState.Idle && session.SessionRef == null && session.CaptureId == null,
            "Automation armed without a safe number.");
        session.StartCapture();
        Check(session.IsTemporary && session.CaptureRef == "TMP-7F3A91C24B80-C0001" && warnings.Count == 1 &&
            CapturePanel.IdentityLabel(session).Contains("Temporary") && CapturePanel.IndicatorLabel(session).Contains("temporary") &&
            File.ReadAllText(Backup(root)) == protectedState && Read(State(root)) == 10 && session.Cancel(),
            "Manual fallback failed or overwrote newer state.");
        Seed(Backup(root), 42);
        Throws<SessionAllocationException>(session.StartAutomatedCapture);
        session.StartCapture();
        Check(session.CaptureRef == "TMP-7F3A91C24B80-C0002" && warnings.Count == 1 &&
            allocator.Reserve().Reference == "S0043", "A recovered allocator renumbered a temporary session.");
        using var next = new CaptureSession(new SessionClock(), reserve: allocator.Reserve);
        using (File.Open(State(root), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var io = Throws<SessionAllocationException>(next.StartAutomatedCapture);
            Check(io.ExitCode == 16 && io.InnerException is IOException && (!OperatingSystem.IsWindows() || io.Reason == "file_in_use"),
                "Underlying filesystem error lost.");
        }
        File.SetAttributes(Backup(root), FileAttributes.ReadOnly);
        try
        {
            Check(Throws<SessionAllocationException>(next.StartAutomatedCapture).Reason == "permission_denied" &&
                Read(State(root)) == 43 && Read(Backup(root)) == 43, "Read-only state was replaced.");
        }
        finally { File.SetAttributes(Backup(root), FileAttributes.Normal); }
        Seed(State(root), long.MaxValue);
        Throws<SessionAllocationException>(next.StartAutomatedCapture);
        Check(Read(State(root)) == long.MaxValue && Read(Backup(root)) == 43, "Exhaustion wrapped or overwrote state.");
        Check(new SessionAllocationException("denied", new UnauthorizedAccessException()).Reason == "permission_denied" &&
            new SessionAllocationException("full", new IOException("full", 112)).Reason == "disk_full", "Filesystem mapping lost.");
    }

    /// <summary>Verifies mutual exclusion and skips numbers committed only to the primary file.</summary>
    private static void Interruption(string root)
    {
        var allocator = new SessionAllocator(root);
        Directory.CreateDirectory(Data(root));
        Seed(State(root), 40);
        Seed(Backup(root), 40);
        Check(allocator.Reserve(() => RunChild("compete", 0)).Reference == "S0041", "Competing allocator took the lock.");
        RunChild("interrupt", 73);
        Check(Read(State(root)) == 42 && Read(Backup(root)) == 41 && allocator.Reserve().Reference == "S0043",
            "A process exit between publications reissued a reservation.");
        if (OperatingSystem.IsWindows())
        {
            // Permit reading the backup, but deny replacement only after the primary is committed.
            using var session = new CaptureSession(new SessionClock(), reserve: allocator.Reserve);
            using (File.Open(Backup(root), FileMode.Open, FileAccess.Read, FileShare.Read))
                Check(Throws<SessionAllocationException>(session.StartAutomatedCapture).ExitCode == 16, "Write failure lost.");
            Check(Read(State(root)) == 44 && Read(Backup(root)) == 43 && session.SessionRef == null &&
                !Directory.EnumerateFiles(Data(root), "*.tmp").Any(), "Partial failure lost evidence or leaked staging.");
            session.StartAutomatedCapture();
            Check(session.CaptureRef == "S0045-C0001", "Retried a partially published reservation.");
        }
        Console.WriteLine("  Competing process refused. Exit after primary 42 left backup 41. Restart reserved S0043.");

        void RunChild(string mode, int expected)
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            info.ArgumentList.Add("--reserve-test-session");
            info.ArgumentList.Add(root);
            info.ArgumentList.Add(mode);
            using var child = Process.Start(info)!;
            if (!child.WaitForExit(30000))
            {
                child.Kill();
                child.WaitForExit();
                throw new InvalidDataException("Disposable allocator timed out.");
            }
            Check(child.ExitCode == expected, $"Unexpected allocator exit {child.ExitCode} in {mode}.");
        }
    }

    /// <summary>Exits between publications or reports whether a competing reservation was refused.</summary>
    internal static int Child(string root, string mode)
    {
        var allocator = new SessionAllocator(root);
        if (mode == "interrupt") allocator.Reserve(() => Environment.Exit(73));
        else
        {
            var error = Throws<SessionAllocationException>(() => allocator.Reserve());
            if (error.ExitCode == 16 && error.InnerException is IOException) return 0;
        }
        return 1;
    }
}
