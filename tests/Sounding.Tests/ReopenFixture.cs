// -----------------------------------------------------------------------------
// Sounding
// Directory recording reopen fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify that a published directory reconstructs the frozen capture with the original identity and retained evidence.
//
// Responsibilities
//   Detect content drift, unsafe replacement, incomplete publication, and failed retries after storage errors.
//
// -----------------------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Sounding;
using static WriterFixture;

internal static class ReopenFixture
{
    /// <summary>Checks that lifetime totals and ordered markers survive frame rollover and that inconsistent timing is rejected.</summary>
    private static void Continuous(string root)
    {
        long now = 100;
        CaptureSampling source = null!;
        var context = new ScenarioContext(ScenarioKind.MainMenu);
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            s => source = s, detect: () => context) { Format = CaptureFormat.Uncompressed };
        session.StartCapture(RecordingMode.Continuous);
        void Pulse() => source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        Pulse();
        for (int i = 0; i < 513; i++)
        {
            now += 55;
            Pulse();
            Check(session.Mark(), "Manual mark rejected.");
        }
        context = new ScenarioContext(ScenarioKind.Scenario, "Benchmark");
        session.PollScenario();
        for (int i = 0; i < CaptureHistory.FrameCapacity; i++)
        {
            now += 10;
            Pulse();
        }
        Check(session.Stop(), "Continuous Stop failed.");
        var path = Save(session, root, "Override", selection: null);
        var copy = CaptureReader.Open(path);
        var recording = copy.Manifest.Recording!;
        Check(recording.Mode == "continuous" && recording.Frames == 4609 && recording.Hitches == 513 &&
            recording.AboveBudget == 513 && recording.WorstTicks == 55 && recording.TotalTicks == 69175 &&
            copy.Frames.Overwritten == 513 && copy.Statistics.Hitches == 0 &&
            copy.Markers.Count == 1024 && recording.EventsLost == 2 && copy.Manifest.BookmarksOverwritten == 1 &&
            copy.Manifest.ScenarioOverride == "Override" && recording.Initial.Context == "main_menu" &&
            recording.Latest.Title == "Benchmark" && recording.Transitions == 1, "Recording totals or context lost.");
        var hitch = copy.Markers[1];
        var change = copy.Markers[1023];
        Check(copy.Markers[0].Kind == MarkerKind.Manual && hitch.Kind == MarkerKind.Hitch &&
            hitch.Frame == 3 && hitch.Start == 210 && hitch.Ticks == 265 && hitch.Ticks == copy.Markers[2].Ticks &&
            hitch.Segment.Boundary == FrameBoundary.PlayerLoopStart && hitch.Current.Kind == ScenarioKind.MainMenu &&
            recording.Details[0].Coverage == "baseline" && recording.Details[0].Elapsed == 0.165 &&
            change.Kind == MarkerKind.ScenarioChanged && change.Previous.Kind == ScenarioKind.MainMenu &&
            change.Current.Title == "Benchmark", "Reopen lost independent, ordered event evidence.");
        var metadata = Path.Combine(path, "manifest.json");
        var json = JsonNode.Parse(File.ReadAllText(metadata))!;
        json["observed_ticks"] = 264;
        File.WriteAllText(metadata, json.ToJsonString());
        Throws<InvalidDataException>(() => CaptureReader.Open(path));
    }

    /// <summary>Recomputes checksums so an edited copy can exercise structural validation independently of byte damage.</summary>
    internal static void Refresh(string directory)
    {
        File.WriteAllLines(Path.Combine(directory, "checksums.sha256"),
            Directory.GetFiles(directory).Where(f => Path.GetFileName(f) != "checksums.sha256").Select(f =>
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))).ToLowerInvariant() +
                "  " + Path.GetFileName(f)));
    }

    /// <summary>Exercises directory discovery, compatibility, wraparound, and retry after competing publication or interruption.</summary>
    internal static void Run()
    {
        string root = Scratch();
        var prior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Continuous(Path.Combine(root, "continuous"));
            using var session = Recording();
            var frozen = session.Frozen!;
            var id = frozen.LastSegment.CaptureId;
            string parent = Path.Combine(root, "PerformanceAnalyzer", "Captures", session.Id.ToString("N"));
            string target = Path.Combine(parent, $"19700101T000000.000010Z_{id:N}");
            Check(!CaptureReader.Published(parent).Any(), "Missing output directory.");
            if (OperatingSystem.IsWindows()) Denied(session, root);

            var path = Save(session, root);
            Check(path == target && CaptureReader.Published(parent).Single() == path, "Published directory missing.");
            var first = CaptureReader.Open(path);
            Compare(frozen, first);
            string manifest = Path.Combine(path, "manifest.json");
            var bytes = File.ReadAllBytes(manifest);
            var historical = JsonNode.Parse(bytes)!;
            historical["sounding_version"] = "0.2.10.0";
            File.WriteAllText(manifest, historical.ToJsonString());
            Refresh(path);
            var previous = File.ReadAllBytes(manifest);
            Check(CaptureReader.Open(path).Manifest.Version == "0.2.10.0" &&
                previous.SequenceEqual(File.ReadAllBytes(manifest)), "Reading a previous version rewrote its manifest.");
            File.WriteAllBytes(manifest, bytes);
            Refresh(path);
            if (OperatingSystem.IsWindows())
            {
                using var locked = File.Open(manifest, FileMode.Open, FileAccess.Read, FileShare.None);
                var sharing = Throws<IOException>(() => CaptureReader.Open(path));
                Check((sharing.HResult & 65535) == 32, "Expected Windows sharing violation.");
            }

            var original = Directory.GetFiles(path).ToDictionary(x => x, File.ReadAllBytes);
            Throws<IOException>(() => Save(session, root, "Other", selection: 1));
            Check(original.All(entry => entry.Value.SequenceEqual(File.ReadAllBytes(entry.Key))) &&
                session.State == CaptureState.Frozen && session.Frozen == frozen, "Name conflict overwrote a file or data.");

            // A competing directory may arrive after staging. A retry gets a fresh sibling.
            var race = new CompetingPublisher();
            string other = Path.Combine(root, "race");
            Throws<IOException>(() => Save(session, other, writer: new CaptureWriter(race)));
            Check(File.ReadAllText(Path.Combine(race.Final, "owner")) == "other", "Replaced a conflicting capture.");
            string retry = Save(session, Path.Combine(root, "retry"), writer: new CaptureWriter(race));
            Check(race.Attempts == 2 && race.Stages.Count == 2 && session.Frozen == frozen, "Reused failed staging.");
            Check(Path.GetFileName(retry) == Path.GetFileName(path), "Retry timestamp moved.");
            Compare(frozen, CaptureReader.Open(retry));

            string malformed = Path.Combine(parent, $"19701301T000000.000010Z_{id:N}");
            Directory.Move(path, malformed);
            Check(!CaptureReader.Published(parent).Any(), "Discovered an invalid ISO date.");
            Throws<InvalidDataException>(() => CaptureReader.Open(malformed));
            string wrongTime = Path.Combine(parent, $"19700101T000000.000011Z_{id:N}");
            Directory.Move(malformed, wrongTime);
            Throws<InvalidDataException>(() => CaptureReader.Open(wrongTime));
            string legacy = Path.Combine(parent, id.ToString("N"));
            Directory.Move(wrongTime, legacy);
            Compare(frozen, CaptureReader.Open(CaptureReader.Published(parent).Single()));
            Throws<IOException>(() => Save(session, root));
            Directory.Move(legacy, path);

            // Use a separate test copy for format evolution and damage.
            string copy = Path.Combine(root, "variants", id.ToString("N"));
            Directory.CreateDirectory(copy);
            foreach (string file in original.Keys) File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
            string metadata = Path.Combine(copy, "manifest.json");
            var json = JsonNode.Parse(File.ReadAllText(metadata))!.AsObject();
            json["schema_version"] = "2.9";
            json["extension"] = new JsonObject { ["optional"] = 1 };
            File.WriteAllText(metadata, json.ToJsonString());
            string csv = Path.Combine(copy, "frames.csv");
            string[] lines = File.ReadAllLines(csv);
            for (int i = 0; i < lines.Length; i++) lines[i] = (i == 0 ? "extra," : "\"new,\"\"value\"\"\",") + lines[i];
            File.WriteAllLines(csv, lines);
            Refresh(copy);
            Compare(frozen, CaptureReader.Open(copy));
            File.WriteAllText(metadata, "{\"schema_major\":2}");
            var error = Throws<InvalidDataException>(() => CaptureReader.Open(copy));
            Check(error.Message.Contains("major 2"), "Incompatible version needs an explanation.");
            File.WriteAllText(metadata, json.ToJsonString());
            File.WriteAllLines(csv, lines.Take(2));
            Throws<InvalidDataException>(() => CaptureReader.Open(copy));
            File.WriteAllLines(csv, lines.Select(line => line.Replace(",NoSample,", ",,")));
            Throws<InvalidDataException>(() => CaptureReader.Open(copy));
            File.WriteAllLines(csv, lines.Select(line => line.Replace("start_us,", "end_us,")));
            Throws<InvalidDataException>(() => CaptureReader.Open(copy));

            Check(session.Finish(id), "Finish failed.");
            session.StartCapture();
            session.Stop();
            string empty = Save(session, root, selection: null);
            var next = CaptureReader.Open(empty);
            Check(next.Statistics.Count == 0 && next.Selected == null && next.Manifest.Generation == 2 &&
                next.Manifest.SessionId == first.Manifest.SessionId && next.Manifest.CaptureId != first.Manifest.CaptureId &&
                CaptureReader.Published(parent).Count() == 2, "Re-arm lost the previous export.");
            Compare(frozen, CaptureReader.Open(path));

            using var large = Recording(5000);
            var wrapped = large.Frozen!;
            var restored = CaptureReader.Open(Save(large, root, selection: wrapped.Frames[0].Number));
            Check(restored.Frames.Count == 4096 && restored.Frames.Overwritten == 906 &&
                restored.Selected?.Number == 907 && restored.Gpu.Overwritten == 906 &&
                restored.Statistics.Count == 4096 && restored.Trends[0].FrameCount == 5001,
                "Wrapped frame IDs, history counts, or independent trends changed.");

            LongHistory(root);
            UnloadWhileQueued(root);
            Interrupt(root, "before", 86);
            Interrupt(root, "after", 87);
            string os = OperatingSystem.IsWindows() ? "Windows denial and sharing violation" : "portable I/O";
            Console.WriteLine($"PASS reopen: exact recording and selected frame, additive fields, major rejection, truncation, {os}, conflicts, retry, wrap, and both rename interruptions");
        }
        finally
        {
            CultureInfo.CurrentCulture = prior;
            Directory.Delete(root, true);
        }
    }

    /// <summary>Checks reopened metadata, selection, and each retained data series against the frozen source.</summary>
    private static void Compare(FrozenCapture data, CaptureReader read)
    {
        var m = read.Manifest;
        Check(m.CaptureId == data.LastSegment.CaptureId.ToString("N") && m.SessionId == data.LastSegment.SessionId.ToString("N") &&
            m.Generation == data.LastSegment.Generation && m.Hash == data.ScriptsHash && m.Scenario == Label &&
            read.Timebase.Equals(data.Timebase) && m.Start == data.StartTicks && m.End == data.CutoffTicks &&
            m.TriggerTicks == data.TriggerTicks && m.Trigger == data.Trigger.ToString() && m.Completion == data.Completion.ToString() &&
            m.ShortPrehistory == data.ShortPrehistory && m.TailFrameDrops == data.TailFrameDrops, "Manifest mismatch.");
        Check(read.Selected?.Number == 2 && read.Selected.Value.Segment.PossibleFrameMisalignment &&
            read.Statistics.Hitches == 1 && read.Statistics.Median == 103333 && read.Statistics.Maximum == 500001 &&
            read.Frames.Count == data.Frames.Count && read.Markers.Count == data.Markers.Count &&
            read.Memory.Count == data.Memory.Count && read.Trends.Count == data.Trends.Count &&
            read.Gpu.Count == data.Gpu.Count && m.Counters.Length == 15, "Retention or selection mismatch.");
        for (int i = 0; i < read.Frames.Count; i++)
        {
            var a = data.Frames[i];
            var b = read.Frames[i];
            Check(a.Number == b.Number && a.Segment.Number == b.Segment.Number && a.Segment.Boundary == b.Segment.Boundary &&
                a.StartTicks == b.StartTicks && a.EndTicks == b.EndTicks && a.IsHitch == b.IsHitch &&
                a.Mission.Equals(b.Mission) && a.Counters.Equals(b.Counters), "Frame mismatch.");
        }
        for (int i = 0; i < read.Markers.Count; i++)
        {
            var a = data.Markers[i];
            var b = read.Markers[i];
            Check(a.Segment.Number == b.Segment.Number && a.Ticks == b.Ticks && a.Kind == b.Kind, "Marker mismatch.");
        }
        for (int i = 0; i < read.Memory.Count; i++)
        {
            var a = data.Memory[i];
            var b = read.Memory[i];
            Check(a.Ticks == b.Ticks && a.Segment.Number == b.Segment.Number && a.Counters.Equals(b.Counters), "Memory mismatch.");
        }
        for (int i = 0; i < read.Trends.Count; i++)
        {
            var a = data.Trends[i];
            var b = read.Trends[i];
            Check(a.Segment.Number == b.Segment.Number && a.Minute == b.Minute && a.FrameCount == b.FrameCount &&
                a.TotalFrameTicks == b.TotalFrameTicks && a.WorstFrameTicks == b.WorstFrameTicks && a.Hitches == b.Hitches &&
                a.MinManagedUsedBytes == b.MinManagedUsedBytes && a.MaxManagedUsedBytes == b.MaxManagedUsedBytes, "Trend mismatch.");
        }
        for (int i = 0; i < read.Gpu.Count; i++) Check(data.Gpu[i].Equals(read.Gpu[i]), "GPU mismatch.");
    }

    /// <summary>Checks retention limits and overwrite counts for memory samples, marks, and minute trends.</summary>
    private static void LongHistory(string root)
    {
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 1, DateTimeOffset.UnixEpoch));
        session.StartCapture();
        for (int i = 0; i < 7261; i++)
        {
            now = i;
            session.History!.RecordMemory(now, i);
            session.Mark();
        }
        session.Stop();
        var read = CaptureReader.Open(Save(session, root, selection: null));
        Check(read.Memory.Count == 7200 && read.Memory.Overwritten == 61 && read.Memory[0].ManagedUsedBytes == 61 &&
            read.Markers.Count == 512 && read.Markers.Overwritten == 6749 && read.Markers[0].Ticks == 6749 &&
            read.Trends.Count == 120 && read.Trends.Overwritten == 2 && read.Trends[0].Minute == 2 &&
            read.Trends[119].MaxManagedUsedBytes == 7260, "Long-run memory, trend, or marker retention changed.");
    }

    /// <summary>Confirms that queued publication keeps the frozen data alive after the capture session is disposed.</summary>
    private static void UnloadWhileQueued(string root)
    {
        using var session = Recording();
        var capture = session.Frozen!;
        WaitCallback? queued = null;
        var writer = new CaptureWriter(enqueue: work => { queued = work; return true; });
        var pending = writer.ExportAsync(session, capture.LastSegment.CaptureId, root, Label, 2);
        session.Dispose();
        Check(session.State == CaptureState.Disposed && session.Frozen == null, "Session held the pending export.");
        queued!(null);
        Compare(capture, CaptureReader.Open(pending.GetAwaiter().GetResult()));
    }

    /// <summary>Denies directory creation, then retries the same frozen capture after restoring Windows permissions.</summary>
    [SupportedOSPlatform("windows")]
    private static void Denied(CaptureSession session, string root)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "denied"));
        var restricted = folder.GetAccessControl();
        using var identity = WindowsIdentity.GetCurrent();
        var rule = new FileSystemAccessRule(identity.User!, FileSystemRights.CreateDirectories, AccessControlType.Deny);
        restricted.AddAccessRule(rule);
        folder.SetAccessControl(restricted);
        try { Throws<UnauthorizedAccessException>(() => Save(session, folder.FullName)); }
        finally
        {
            restricted.RemoveAccessRuleSpecific(rule);
            folder.SetAccessControl(restricted);
        }
        Check(session.State == CaptureState.Frozen, "Denied write released the recording.");
        Compare(session.Frozen!, CaptureReader.Open(Save(session, folder.FullName)));
    }

    private sealed class CompetingPublisher : PublicationFiles
    {
        internal string Final = "";
        internal readonly HashSet<string> Stages = new();
        internal int Attempts;
        /// <summary>Creates a competing final directory on the first rename attempt and records each staging name.</summary>
        internal override void Publish(string partial, string final)
        {
            Stages.Add(Path.GetFileName(partial));
            if (++Attempts == 1)
            {
                Final = final;
                Directory.CreateDirectory(final);
                File.WriteAllText(Path.Combine(final, "owner"), "other");
            }
            base.Publish(partial, final);
        }
    }

    /// <summary>Checks that process termination leaves staging hidden before rename and complete evidence visible after it.</summary>
    private static void Interrupt(string root, string moment, int expected)
    {
        string stage = Path.Combine(root, moment);
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        info.ArgumentList.Add("--interrupt-test-writer");
        info.ArgumentList.Add(stage);
        info.ArgumentList.Add(moment);
        using var child = Process.Start(info)!;
        if (!child.WaitForExit(30000))
        {
            child.Kill();
            child.WaitForExit();
            throw new InvalidDataException("Disposable writer timed out.");
        }
        Check(child.ExitCode == expected, "Writer did not exit at " + moment);
        var folder = Directory.GetDirectories(Path.Combine(stage, "PerformanceAnalyzer", "Captures")).Single();
        var path = Directory.GetDirectories(folder).Single();
        if (moment == "before")
        {
            Check(path.EndsWith(".partial") && !CaptureReader.Published(folder).Any() && Directory.GetFiles(path).Length == 9,
                "Staging became visible before publication.");
            Throws<InvalidDataException>(() => CaptureReader.Open(path));
        }
        else
        {
            var read = CaptureReader.Open(CaptureReader.Published(folder).Single());
            Check(read.Frames.Count == 2 && read.Selected?.Number == 2 && read.Markers.Count == 4, "Post-rename data lost.");
        }
    }

    /// <summary>Runs a disposable writer that must terminate at the requested directory rename boundary.</summary>
    internal static void InterruptChild(string stage, string moment)
    {
        using var session = Recording();
        Save(session, stage, writer: new CaptureWriter(new ExitAtRename(moment)));
        throw new InvalidDataException("Interrupt point missed.");
    }

    /// <summary>Selects the point at which the child exits around directory promotion.</summary>
    private sealed class ExitAtRename(string moment) : PublicationFiles
    {
        /// <summary>Exits before or after promoting the staged directory, according to the chosen interruption.</summary>
        internal override void Publish(string partial, string final)
        {
            if (moment == "before") Environment.Exit(86);
            base.Publish(partial, final);
            if (moment == "after") Environment.Exit(87);
        }
    }

    // No filler files. One ordinary bounded recording must exceed a fresh tiny filesystem.
    /// <summary>Requires a real disk-full error and verifies the same capture and selection on a fresh destination.</summary>
    internal static void Capacity(string scratch, string retry)
    {
        using var session = Recording(4096);
        var data = session.Frozen!;
        var error = Throws<IOException>(() => Save(session, scratch, selection: 100));
        int code = error.HResult & 65535;
        Check((OperatingSystem.IsLinux() ? code == 28 : code == 112) &&
            session.State == CaptureState.Frozen && session.Frozen == data, "Expected an actual disk-full error.");
        string parent = Path.Combine(scratch, "PerformanceAnalyzer", "Captures", session.Id.ToString("N"));
        Check(!CaptureReader.Published(parent).Any(), "Partial capture visible after disk full.");
        var restored = CaptureReader.Open(Save(session, retry, selection: 100));
        Check(restored.Selected?.Number == 100 && restored.Frames.Count == 4096 &&
            restored.Manifest.CaptureId == data.LastSegment.CaptureId.ToString("N"), "Wrong retry after disk full.");
        Console.WriteLine($"PASS capacity: OS error {code}, no published capture, original frozen ID, 4096 frames, and selected frame 100 after retry");
    }
}
