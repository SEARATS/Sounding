// -----------------------------------------------------------------------------
// Sounding
// Checkpoint destination and publication fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify path planning, staged publication, and write pacing for checkpoint files.
//
// Responsibilities
//   Detect filesystem side effects during planning, visible partial checkpoints, and traffic above the write budgets.
//
// -----------------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Sounding;
using static WriterFixture;
using static Sounding.WriteBudget;

internal static class CheckpointFilesFixture
{
    private const string Session = "S0042", Capture = Session + "-C0003", Prefix = Session + "_20261214-143000";
    private static readonly DateTimeOffset Started = new(2026, 12, 14, 14, 30, 0, TimeSpan.FromHours(-6));

    /// <summary>Exercises path planning, atomic publication with injected faults, and aggregate pacing.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            Paths(root);
            Publication(root);
            Budget();
            DrainBudget();
            Console.WriteLine("PASS checkpoint paths, independent digests, atomic publication, failures, and aggregate write pacing");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Builds a checkpoint destination with stable session and capture references for path comparisons.</summary>
    private static CheckpointDestination Plan(string root, string? session = null, string? capture = null,
        string? locked = null, string id = Capture) =>
        CheckpointDestination.Create(root, Session, Started, session, id, capture, locked);

    /// <summary>
    /// Checks total path limits in UTF-16 units, component limits in UTF-8 bytes, and shortening at whole text elements.
    /// Verifies that planning leaves the destination uncreated and that only canonical references match.
    /// </summary>
    private static void Paths(string root)
    {
        string drive = Path.GetPathRoot(root)!;
        int Longest(CheckpointDestination plan) => Path.Combine(plan.DirectoryPath, "9223372036854775807", "checksums.sha256").Length;
        string RootFor(int length) => drive + "r" + new string('r', length - Longest(Plan(drive + "r")));
        foreach (int limit in new[] { 239, 240 })
            Check(Longest(Plan(RootFor(limit))) == limit, "Incorrect UTF-16 count.");
        Throws<CheckpointPathException>(() => Plan(RootFor(241)));
        Throws<ArgumentException>(() => Plan("relative"));
        Throws<ArgumentException>(() => Plan(root, id: "S0043-C0003"));
        Throws<ArgumentException>(() => Plan(root, "bad\nname"));
        Throws<ArgumentException>(() => Plan(root, new string('a', 65)));
        Throws<ArgumentException>(() => Plan(root, locked: Path.Combine(root, Prefix)));

        var shortened = Plan(RootFor(236), "AGI_Testing", "Baseline");
        Check(Path.GetFileName(shortened.SessionDirectory) == Prefix + "_AGI" &&
            Path.GetFileName(shortened.FinalPath) == Capture + "_Baseline" && Longest(shortened) == 240,
            "Expected the session suffix to absorb the eight-unit reduction.");
        var next = Plan(RootFor(236), "AGI_Testing", new string('x', 32), shortened.SessionDirectory, "S0042-C0004");
        Check(next.SessionDirectory == shortened.SessionDirectory &&
            Path.GetFileName(next.FinalPath) == "S0042-C0004_" + new string('x', 30) &&
            Path.Combine(next.FinalPath, "capabilities.json").Length == 240, "Moved a lock or cut a required component.");
        Throws<CheckpointPathException>(() => Plan(RootFor(236), null, null, shortened.SessionDirectory, "S0042-C10000"));
        Check(Plan(RootFor(240), "short", null).SessionDirectory.EndsWith(Prefix, StringComparison.Ordinal),
            "Left a trailing separator when removing the entire optional suffix.");

        string text = string.Concat(Enumerable.Repeat("é漢e\u0301𐐀", 16));
        var unicode = Plan(drive, " AGI + Pop-Out ", text);
        Check(Path.GetFileName(unicode.SessionDirectory) == Prefix + "_AGI_Pop-Out" &&
            Path.GetFileName(unicode.FinalPath) == Capture + "_" + text[..(text.Length / 2)],
            "Changed punctuation, split a text element, or exceeded 32 suffix characters.");
        string cluster = "漢\u0301\u0301\u0301";
        var native = Plan(drive, "Keep", string.Concat(Enumerable.Repeat(cluster, 32)));
        string filename = Path.GetFileName(native.FinalPath);
        Check(Path.GetFileName(native.SessionDirectory) == Prefix + "_Keep" &&
            filename.EndsWith(cluster, StringComparison.Ordinal) && Encoding.UTF8.GetByteCount(filename + ".zip") <= 255 &&
            Encoding.UTF8.GetByteCount(filename + cluster + ".zip") > 255, "Did not shorten the oversized UTF-8 component directly.");
        foreach (string name in new[] { Capture, "S12345-C10000_日本", "TMP-C00000000001-C0012_École" })
            Check(CheckpointDestination.TryParseFinal(name, out var parsed) && parsed == name.Split('_')[0],
                "Rejected a published folder name.");
        foreach (string name in new[] { Capture + ".checkpoints", Capture + "_", Capture + "_a.partial", "S42-C1", "S0042-C0000" })
            Check(!CheckpointDestination.TryParseFinal(name, out _), "Accepted a staging or malformed name.");
        Check(!Directory.EnumerateFileSystemEntries(root).Any(), "Path planning touched storage.");
        Console.WriteLine("  Path lengths 239, 240, and 241, locked names, whole text elements, and UTF-8 component limits.");
    }

    /// <summary>Emits the fixture payload used to compare published checksums independently.</summary>
    private static void Write(Action<string, Action<Stream>> save)
    {
        save("manifest.json", stream => stream.Write("{\"kind\":\"checkpoint\"}"u8));
        save("markers.csv", stream =>
        {
            var row = Encoding.UTF8.GetBytes("xxlabel\r\nÉcole,東京\r\n");
            stream.Write(row, 2, row.Length - 2);
        });
        save("phases.csv", stream => stream.Write("phase_ref\r\n"u8));
    }

    /// <summary>Checks immutable numbered directories, correct digests, and staging cleanup when publication fails.</summary>
    private static void Publication(string root)
    {
        var plan = Plan(root, "Test", "Baseline");
        Check(plan.DirectoryPath == Path.Combine(root, "Sounding", "Captures", Prefix + "_Test", Capture + ".checkpoints") &&
            !Directory.Exists(plan.DirectoryPath), "Wrong or premature checkpoint location.");
        Throws<ArgumentOutOfRangeException>(() => plan.Publish(0, Write, new PublicationFiles()));
        string obstacle = Path.Combine(root, "Sounding");
        File.WriteAllText(obstacle, "occupied");
        Throws<IOException>(() => plan.Publish(1, Write, new PublicationFiles()));
        Check(File.ReadAllText(obstacle) == "occupied" && Directory.GetDirectories(root).Length == 0,
            "A failed attempt rewrote an occupied location or redirected the checkpoint.");
        File.Delete(obstacle);
        string? first = null;
        foreach (long sequence in new long[] { 1, 3, 9999, 10000 })
        {
            var files = new Files();
            string published = plan.Publish(sequence, Write, files);
            first ??= published;
            Check(Path.GetFileName(published) == sequence.ToString("D4", CultureInfo.InvariantCulture) &&
                files.Opened == 4 && files.Closed == 4 && files.Published == 1 && Directory.GetFiles(published).Length == 4,
                "Unexpected checkpoint number, file count, or publication count.");
            var lines = File.ReadAllLines(Path.Combine(published, "checksums.sha256"));
            Check(lines.Length == 3, "Expected one checksum per original file.");
            foreach (string name in new[] { "manifest.json", "markers.csv", "phases.csv" })
            {
                var bytes = File.ReadAllBytes(Path.Combine(published, name));
                var digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                Check(lines.Contains(digest + "  " + name), "Independent SHA-256 mismatch for " + name);
            }
        }
        string original = Path.Combine(first!, "manifest.json");
        var before = File.ReadAllBytes(original);
        Throws<IOException>(() => plan.Publish(1, _ => throw new InvalidOperationException(), new PublicationFiles()));
        Check(!Directory.Exists(Path.Combine(plan.DirectoryPath, "0002")), "A skipped sequence appeared.");
        Throws<InvalidDataException>(() => plan.Publish(4, _ => { }, new PublicationFiles()));
        Throws<InvalidDataException>(() => plan.Publish(4, save => save("../other", _ => { }), new PublicationFiles()));
        Throws<InvalidDataException>(() => plan.Publish(4, save => save("markers.csv", _ => { }), new PublicationFiles()));
        Throws<InvalidDataException>(() => plan.Publish(4, save => { Write(save); Write(save); }, new PublicationFiles()));
        foreach (string point in new[] { "create", "write", "flush", "close", "rename", "cleanup", "collision" })
        {
            var files = new Files(point);
            var error = Throws<Exception>(() => plan.Publish(4, Write, files));
            if (point == "cleanup")
                Check(error is AggregateException both && both.InnerExceptions[0].Message == "write" &&
                    both.InnerExceptions[1].Message == "cleanup", "Cleanup hid the primary failure.");
            else if (point != "collision") Check(error is IOException && error.Message == point, "Wrong failure point.");
            else Check(error is IOException && File.ReadAllText(Path.Combine(plan.DirectoryPath, "0004", "winner")) == "existing",
                "Overwrote the concurrent publisher.");
            Check(files.Opened == files.Closed && files.Published == 0 && files.Cleanups == 1 &&
                File.ReadAllBytes(original).SequenceEqual(before), "A failed attempt leaked a stream or modified previous output.");
        }
        Check(Directory.GetDirectories(plan.DirectoryPath, ".c-*").Length == 1 &&
            Directory.Exists(plan.Publish(5, Write, new Files())), "A later publication adopted or lost an interrupted stage.");
        Console.WriteLine("  Four streams closed before each rename, independent checksums, gaps, expanded IDs, and seven failure cases.");
    }

    /// <summary>Selects a publication fault and counts file and staging operations.</summary>
    private sealed class Files(string failure = "") : PublicationFiles
    {
        internal int Opened, Closed, Published, Cleanups;

        /// <summary>Checks the staging path budget and opens an exclusive file unless creation is set to fail.</summary>
        internal override Stream Create(string path)
        {
            if (failure == "create") throw new IOException(failure);
            Check(path.Length <= 240, "Overlong staging path.");
            Opened++;
            return new Probe(path, failure, () => Closed++);
        }

        /// <summary>Checks that all four files are closed before rename and optionally injects a fault or a competing destination.</summary>
        internal override void Publish(string partial, string final)
        {
            Check(Opened == 4 && Closed == 4 && !Directory.Exists(final) &&
                Path.GetDirectoryName(partial) == Path.GetDirectoryName(final), "Wrong publication boundary.");
            if (failure == "rename") throw new IOException(failure);
            if (failure == "collision")
            {
                Directory.CreateDirectory(final);
                File.WriteAllText(Path.Combine(final, "winner"), "existing");
            }
            base.Publish(partial, final);
            Published++;
        }

        /// <summary>Counts cleanup attempts and can leave staging behind to simulate a cleanup failure.</summary>
        internal override void Cleanup(string partial)
        {
            Cleanups++;
            if (failure == "cleanup") throw new IOException(failure);
            base.Cleanup(partial);
        }
    }

    /// <summary>Configures checkpoint output to fail during a write, flush, or close.</summary>
    private sealed class Probe(string path, string failure, Action closed)
        : FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)
    {
        /// <summary>Leaves one byte in staging before reporting an injected write failure.</summary>
        public override void Write(ReadOnlySpan<byte> bytes)
        {
            if (failure is "write" or "cleanup")
            {
                base.Write(bytes[..1]);
                throw new IOException("write");
            }
            base.Write(bytes);
        }

        /// <summary>Injects a flush failure before forwarding to the file stream.</summary>
        public override void Flush()
        {
            if (failure == "flush") throw new IOException(failure);
            base.Flush();
        }

        /// <summary>Reports closure after disposing the file and can then inject a close failure.</summary>
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            closed();
            if (failure == "close") throw new IOException(failure);
        }
    }

    /// <summary>Uses simulated time to verify aggregate traffic limits, byte preservation, and continued ownership by the caller.</summary>
    private static void Budget()
    {
        long now = 0;
        var ledger = new Pacer(() => now, 1000, ms => now += ms);
        var events = new List<(long Time, int Bytes, Traffic Traffic)>();
        void Charge(int size, Traffic traffic)
        {
            ledger.Charge(size, traffic);
            events.Add((now, size, traffic));
        }
        Charge(2_136_000, Traffic.Final);
        Charge(64_000, Traffic.State);
        Throws<IOException>(() => ledger.Charge(1, Traffic.State));
        Check(now == 0, "State allocation slept on the game thread.");
        for (int i = 0; i < 720; i++)
        {
            Charge(65_536, i % 17 == 0 ? Traffic.Control : Traffic.Final);
            if (i % 10 == 0) Charge(65_536, Traffic.Checkpoint);
        }
        long second = Peak(events, 1000), ten = Peak(events, 10_000), recording = Peak(events, 30_000, true);
        Check(now > 30_000 && second <= 5_000_000 && ten <= 30_000_000 && recording < 3_000_000,
            "Aggregate or normal recording write limits exceeded.");
        using var output = new MemoryStream();
        var data = new byte[3_200_000];
        new Random(42).NextBytes(data);
        long start = now;
        using (var stream = new Output(ledger, output, Traffic.Final, null)) stream.Write(data);
        Check(now > start && output.CanWrite && output.ToArray().SequenceEqual(data), "Truncated or closed a paced stream.");
        using (var stream = WriteBudget.Wrap(output)) stream.WriteByte(1);
        Check(output.CanWrite && output.Length == data.Length + 1, "Wrapper took ownership of its output.");
        using var hash = SHA256.Create();
        start = now;
        using (var stream = new Output(ledger, Stream.Null, Traffic.Checkpoint, hash)) stream.Write(data);
        hash.TransformFinalBlock([], 0, 0);
        Check(now - start > 30_000 && hash.Hash!.SequenceEqual(SHA256.HashData(data)),
            "An oversized checkpoint exceeded its interval budget or lost streamed bytes.");
        Console.WriteLine($"  Simulated aggregate peaks {second} B/s and {ten} B/10 s. Recording traffic {recording} B/30 s.");
    }

    /// <summary>Stops during a paced write and bounds the limiter wait for a full checkpoint and final publication.</summary>
    private static void DrainBudget()
    {
        const int mib = 1024 * 1024;
        // A checkpoint admits a 1 MiB manifest, two 8 MiB tables, and 1 KiB of digests.
        // Allow the larger ZIP reader limit for the final, plus annotations and outcome.
        const int checkpoint = 17 * mib + 1024, final = 256 * mib + 8 * mib + 16 * 1024;
        var pacing = new CheckpointPacing();
        long now = 0;
        var ledger = new Pacer(() => now, 1000, ms =>
        {
            pacing.Draining = true;
            now += ms;
        });
        // Leave the next chunk waiting on the recording allowance at cutoff.
        ledger.Charge(1_000_000, Traffic.Checkpoint, pacing);
        ledger.Charge(1_136_000, Traffic.Final);
        ledger.Charge(64_000, Traffic.State);
        Check(!pacing.Draining && now == 0, "Unexpected wait before cutoff.");
        var events = new List<(long Time, int Bytes, Traffic Traffic)>
        {
            (0, 1_000_000, Traffic.Checkpoint), (0, 1_136_000, Traffic.Final), (0, 64_000, Traffic.State)
        };
        var chunk = new byte[65_536];
        void Submit(int total, Traffic traffic)
        {
            using var output = new Output(ledger, Stream.Null, traffic, null, traffic == Traffic.Checkpoint ? pacing : null);
            while (total > 0)
            {
                int bytes = Math.Min(chunk.Length, total);
                if (events.Count % 2 == 0) output.Write(chunk, 0, bytes);
                else output.Write(chunk.AsSpan(0, bytes));
                events.Add((now, bytes, traffic));
                total -= bytes;
            }
        }
        Submit(checkpoint, Traffic.Checkpoint);
        Submit(final, Traffic.Final);
        Check(pacing.Draining && now < 120_000 && ledger.Bytes[(int)Traffic.Checkpoint] == 1_000_000 + checkpoint &&
            ledger.Bytes[(int)Traffic.Final] == 1_136_000 + final, "Drain missed the deadline or reclassified traffic.");
        long second = Peak(events, 1000), ten = Peak(events, 10_000);
        Check(second <= 5_000_000 && ten <= 30_000_000, "Drain bypassed the shared write budget.");
        var next = new CheckpointPacing();
        long start = now;
        ledger.Charge(1_000_000, Traffic.Checkpoint, next);
        ledger.Charge(65_536, Traffic.Checkpoint, next);
        Check(now - start >= 1000 && !next.Draining, "The next recording inherited drain pacing.");
        Console.WriteLine($"  Simulated drain and final wait {start} ms. Peaks {second} B/s and {ten} B/10 s.");
    }

    /// <summary>Finds the largest rolling byte total for the selected traffic over a window in milliseconds.</summary>
    private static long Peak(IEnumerable<(long Time, int Bytes, Traffic Traffic)> events, int window, bool normal = false)
    {
        long total = 0, peak = 0;
        var queue = new Queue<(long Time, int Bytes)>();
        foreach (var entry in events)
        {
            if (normal && entry.Traffic is Traffic.Final or Traffic.State) continue;
            while (queue.Count > 0 && entry.Time - queue.Peek().Time >= window) total -= queue.Dequeue().Bytes;
            queue.Enqueue((entry.Time, entry.Bytes));
            total += entry.Bytes;
            peak = Math.Max(peak, total);
        }
        return peak;
    }
}
