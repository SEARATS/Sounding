// -----------------------------------------------------------------------------
// Sounding
// ZIP recording writer fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify that compressed publication stages a complete archive and preserves the chosen format across retries.
//
// Responsibilities
//   Detect overwritten destinations, loose staging files, invalid extraction paths, and unbounded output writes.
//
// -----------------------------------------------------------------------------

using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using Sounding;
using static WriterFixture;

internal static class ZipWriterFixture
{
    private const int Full = unchecked((int)0x80070070);

    /// <summary>Exercises compressed publication recovery, plain-format collision handling, path budgets, and streaming.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            Streaming();
            PublishAndRetry(root);
            PlainCollision(root);
            ExtractionBudget(root);
            Console.WriteLine("PASS streaming ZIP, write accounting, frozen equivalence, atomic rename, and locked retry");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>
    /// Checks that failed publication preserves the frozen recording and that a close failure leaves the primary write error intact.
    /// A successful retry produces the same payload bytes as a directory export.
    /// </summary>
    private static void PublishAndRetry(string root)
    {
        long now = 100;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(42, null)) { InstallationRoot = root };
        var owner = Guid.NewGuid();
        session.StartControlled(owner, "Éditeur", "Mémoire", "École 東京", "Essai");
        for (int i = 0; i < 2048; i++) session.History!.RecordFrame(now, now += 17);
        Check(session.Stop(owner), "Could not freeze the ZIP fixture.");
        var data = session.Frozen!;
        string Export(Probe files) => new CaptureWriter(files).ExportAsync(session, data.LastSegment.CaptureId,
            root, "Essai", controller: owner).GetAwaiter().GetResult();

        var competitor = new Probe("create");
        Throws<IOException>(() => Export(competitor));
        var destination = data.Destination!;
        string folder = destination.SessionDirectory, plain = destination.FinalPath, zip = plain + ".zip";
        Check(data.Format == CaptureFormat.Compressed && File.ReadAllText(competitor.Stage) == "other" &&
            !File.Exists(zip), "The default writer removed a competing stage.");
        File.Delete(competitor.Stage);
        session.Format = CaptureFormat.Uncompressed;
        var stages = new HashSet<string> { competitor.Stage };

        void Retryable()
        {
            Check(session.State == CaptureState.Frozen && session.Frozen == data && data.PublishedPath == null &&
                data.Format == CaptureFormat.Compressed && data.Destination == destination &&
                !Directory.EnumerateFileSystemEntries(folder).Any(), "ZIP failure lost the lock, data, or staging cleanup.");
        }
        foreach (string fault in new[] { "write", "close", "both", "rename" })
        {
            var probe = new Probe(fault);
            var error = Throws<Exception>(() => Export(probe));
            Check(stages.Add(probe.Stage) && probe.Closed && probe.Published == (fault == "rename"),
                "Reused a stage, leaked the ZIP stream, or published before success.");
            if (fault is "write" or "both")
                Check(CaptureWriter.PrimaryFailure(error).HResult == Full && data.ExportNative == Full &&
                    data.ExportError == "disk_full", "ZIP finalization hid the original disk-full failure.");
            if (fault == "both")
                Check(error is AggregateException both && both.Flatten().InnerExceptions.Any(e => e.Message == "close"),
                    "Dropped a second failure while closing the archive.");
            if (fault == "rename")
            {
                Check(File.ReadAllText(zip) == "other", "Overwrote another publisher's ZIP.");
                File.Delete(zip);
            }
            Retryable();
        }
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "owner"), "other");
        var existing = new Probe();
        Throws<IOException>(() => Export(existing));
        Check(existing.Stage == "" && File.ReadAllText(Path.Combine(plain, "owner")) == "other",
            "Ignored a conflicting extracted directory.");
        Directory.Delete(plain, true);
        Retryable();

        var success = new Probe();
        long before = WriteBudget.FinalBytes;
        long started = Stopwatch.GetTimestamp();
        string path = Export(success);
        var elapsed = Stopwatch.GetElapsedTime(started);
        long size = new FileInfo(path).Length;
        Check(path == zip && stages.Add(success.Stage) && success.Published && success.Closed &&
            data.ExportError == null && data.PublishedPath == zip && Directory.GetFileSystemEntries(folder).Single() == zip &&
            WriteBudget.FinalBytes - before == size, "Charged other than the actual ZIP bytes or left redundant files.");
        Check(Path.GetFileName(plain) == "S0042-C0001_École_東京", "Lost the Unicode capture folder.");

        // Produce the plain representation directly so the real worker's format lock stays intact.
        string comparison = Directory.CreateDirectory(Path.Combine(root, "plain")).FullName;
        before = WriteBudget.FinalBytes;
        var metadata = CaptureManifest.Create(data, "Essai", null);
        FinalIntegrity.Write(comparison, new PublicationFiles(), save => FinalFormat.Write(data, metadata, save));
        long originalBytes = Directory.GetFiles(comparison).Sum(file => new FileInfo(file).Length);
        Check(WriteBudget.FinalBytes - before == originalBytes, "Plain write accounting changed.");
        using var archive = ZipFile.OpenRead(path);
        var names = Directory.GetFiles(comparison).Select(name => Path.GetFileName(name)).ToHashSet();
        Check(archive.Entries.Count == 9 && names.Count == 9, "Incomplete archive.");
        foreach (var entry in archive.Entries)
        {
            Check(entry.FullName == Path.GetFileName(plain) + "/" + entry.Name && names.Remove(entry.Name),
                "Expected one named folder, unique entries, and relative paths.");
            using var source = File.OpenRead(Path.Combine(comparison, entry.Name));
            using var input = entry.Open();
            Check(entry.Length == source.Length && SHA256.HashData(source).SequenceEqual(SHA256.HashData(input)),
                "Packaging changed the original bytes of " + entry.Name);
            if (entry.Name == "frames.csv")
                Check(entry.CompressedLength < entry.Length, "The frame table was stored without compression.");
        }
        Console.WriteLine($"  2048 frames, {originalBytes} original bytes, {size} ZIP bytes, {elapsed.TotalMilliseconds:F1} ms.");
    }

    /// <summary>Checks that a competing ZIP blocks plain publication without changing the format of a retry.</summary>
    private static void PlainCollision(string root)
    {
        using var session = Recording();
        var data = session.Frozen!;
        string parent = Directory.CreateDirectory(Path.Combine(root, "PerformanceAnalyzer", "Captures",
            session.Id.ToString("N"))).FullName;
        string name = CaptureDirectory.Timestamp(data.Timebase.UtcAnchor, data.Timebase.ToMicroseconds(data.StartTicks));
        string plain = Path.Combine(parent, name + "_" + data.LastSegment.CaptureId.ToString("N"));
        File.WriteAllText(plain + ".zip", "other");
        Throws<IOException>(() => Save(session, root));
        Check(File.ReadAllText(plain + ".zip") == "other" && !Directory.Exists(plain),
            "A plain export ignored another publisher's ZIP.");
        File.Delete(plain + ".zip");
        session.Format = CaptureFormat.Compressed;
        Check(Save(session, root) == plain && Directory.Exists(plain), "A retry changed the locked plain format.");
    }

    /// <summary>Checks path limits against the longest extracted payload name before staging begins.</summary>
    private static void ExtractionBudget(string root)
    {
        using var session = Recording();
        session.Format = CaptureFormat.Compressed;
        var data = session.Frozen!;
        string name = CaptureDirectory.Timestamp(data.Timebase.UtcAnchor, data.Timebase.ToMicroseconds(data.StartTicks));
        string plain = Path.Combine(root, "PerformanceAnalyzer", "Captures", session.Id.ToString("N"),
            name + "_" + data.LastSegment.CaptureId.ToString("N"));
        int padding = 240 - Path.Combine(plain, "capabilities.json").Length;
        if (padding <= 0) return;
        // The ZIP itself fits, but extracting capabilities.json would require 241 units.
        string longer = Path.Combine(root, new string('x', padding));
        Throws<CheckpointPathException>(() => Save(session, longer));
        Check(!Directory.Exists(longer), "Started ZIP publication despite an oversized extraction path.");
    }

    /// <summary>Selects a publication fault and records the archive staging file and rename boundary.</summary>
    private sealed class Probe(string fault = "") : PublicationFiles
    {
        internal string Stage = "";
        internal bool Closed, Published;

        /// <summary>Requires one ZIP staging file and can create a competing file before its exclusive open.</summary>
        internal override Stream Create(string path)
        {
            Check(Stage == "" && path.EndsWith(".zip.partial", StringComparison.Ordinal), "Created loose staging files.");
            Stage = path;
            if (fault == "create") File.WriteAllText(path, "other");
            return new Output(path, fault, () => Closed = true);
        }

        /// <summary>Verifies that the staged archive is complete and closed before attempting to rename it.</summary>
        internal override void Publish(string partial, string final)
        {
            Check(Closed && Stage == partial && Path.GetDirectoryName(partial) == Path.GetDirectoryName(final) &&
                Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(partial)!).Single() == partial,
                "A ZIP was visible too early or had an intermediate loose directory.");
            using (var archive = ZipFile.OpenRead(partial))
                Check(archive.Entries.Count == 9, "The archive was not complete before rename.");
            Published = true;
            if (fault == "rename") File.WriteAllText(final, "other");
            base.Publish(partial, final);
        }
    }

    /// <summary>Configures a staging stream to inject write or close failures.</summary>
    private sealed class Output(string path, string fault, Action closed)
        : FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)
    {
        private bool failed;
        /// <summary>Simulates disk exhaustion on the first write that would exceed the probe's capacity.</summary>
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (!failed && (fault is "write" or "both") && Position + buffer.Length > 128)
            {
                failed = true;
                throw new IOException("disk full", Full);
            }
            base.Write(buffer);
        }

        /// <summary>Closes the archive stream before announcing closure and optionally reporting a close failure.</summary>
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            closed();
            if (fault is "close" or "both") throw new IOException("close");
        }
    }

    /// <summary>Checks incremental compression, bounded output writes, compressed-byte accounting, and stream ownership.</summary>
    private static void Streaming()
    {
        using var target = new Counter();
        byte[] block = new byte[64 * 1024];
        new Random(42).NextBytes(block);
        long before = WriteBudget.FinalBytes;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        FinalIntegrity.WriteZip(target, "S0042-C0001", save =>
        {
            save("frames.csv", entry =>
            {
                for (int i = 0; i < 16; i++)
                {
                    entry.Write(block, 0, block.Length);
                    if (i == 7) Check(target.Bytes > 256 * 1024, "Buffered the entire entry before compression.");
                }
            });
            foreach (var name in new[] { "manifest.json", "capabilities.json", "markers.csv", "phases.csv",
                         "memory.csv", "trends.csv", "gpu.csv" })
                save(name, output => output.WriteByte(1));
        });
        var elapsed = Stopwatch.GetElapsedTime(start);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(target.Largest <= block.Length && target.Bytes == WriteBudget.FinalBytes - before && target.CanWrite,
            "Exceeded a bounded write, charged uncompressed data, or closed the caller's output.");
        Console.WriteLine($"  1 MiB frame payload, {target.Bytes} archive bytes, {target.Largest} largest write, " +
            $"{allocated} managed bytes allocated on the writer thread, {elapsed.TotalMilliseconds:F1} ms.");
    }

    private sealed class Counter : Stream
    {
        internal long Bytes;
        internal int Largest;
        private bool closed;
        /// <summary>Counts compressed output bytes and records the largest write.</summary>
        public override void Write(ReadOnlySpan<byte> data)
        {
            Bytes += data.Length;
            Largest = Math.Max(Largest, data.Length);
        }
        /// <summary>Routes array writes through the same byte and chunk accounting.</summary>
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        /// <summary>Marks the archive sink closed so ownership checks can detect disposal.</summary>
        protected override void Dispose(bool disposing) => closed = true;
        /// <summary>Accepts flush calls against the in-memory byte counter.</summary>
        public override void Flush() { }
        public override bool CanWrite => !closed;
        public override bool CanSeek => false;
        public override bool CanRead => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        /// <summary>Rejects reads of emitted archive bytes.</summary>
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        /// <summary>Rejects repositioning of the sequential archive sink.</summary>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        /// <summary>Rejects resizing of the sequential archive sink.</summary>
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
