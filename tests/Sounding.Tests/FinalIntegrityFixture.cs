// -----------------------------------------------------------------------------
// Sounding
// Final recording checksum fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify that publication hashes each final payload as it is written and records the resulting digests.
//
// Responsibilities
//   Detect unexpected inventory entries, accepted payload damage, rereads, and unbounded writes.
//
// -----------------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using Sounding;
using static WriterFixture;

internal static class FinalIntegrityFixture
{
    private const string Inventory = "checksums.sha256", Report = "capabilities.json";
    private static readonly string[] Names =
    [
        "frames.csv", "memory.csv", "trends.csv", "gpu.csv", "markers.csv", "phases.csv", "manifest.json", Report
    ];

    /// <summary>Verifies independently computed digests and confirms that inventory creation failure preserves the frozen recording.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            Streaming(root);
            using var session = Recording();
            string parent = Path.Combine(root, "PerformanceAnalyzer", "Captures", session.Id.ToString("N"));
            string tooLong = Path.Combine(root, new string('x', 128));
            Throws<CheckpointPathException>(() => Save(session, tooLong));
            Check(!Directory.Exists(tooLong), "Touched storage before checking the final path budget.");
            var original = session.Frozen;
            var fault = new RejectInventory();
            Throws<IOException>(() => Save(session, root, writer: new CaptureWriter(fault)));
            Check(fault.Reached && session.State == CaptureState.Frozen && session.Frozen == original &&
                !Directory.EnumerateFileSystemEntries(parent).Any(), "Checksum failure leaked staging or lost retry data.");

            string published = Save(session, root);
            Check(FinalIntegrity.Verify(published), "Unchanged final hashes did not verify.");
            var bytes = Directory.GetFiles(published).ToDictionary(path => Path.GetFileName(path), File.ReadAllBytes);
            Check(bytes.Count == Names.Length + 1 && Names.All(bytes.ContainsKey), "Unexpected final inventory.");
            var expected = Names.Select(name => Line(name, bytes[name])).Order().ToArray();
            string inventory = Encoding.UTF8.GetString(bytes[Inventory]);
            Check(inventory.EndsWith('\n') && inventory.Split('\n')[..^1].Order().SequenceEqual(expected),
                "Checksums differ from independent hashes of the original bytes.");
            CorruptCopies(root, bytes, inventory);
            Check(bytes.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(Path.Combine(published, pair.Key)))),
                "Corruption tests changed original evidence.");
            Console.WriteLine("PASS final integrity, streamed SHA-256, checksum failure and retry, and damage classifications");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Formats the independently calculated SHA-256 digest for one payload.</summary>
    private static string Line(string name, byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes)) + "  " + name;

    private sealed class RejectInventory : PublicationFiles
    {
        internal bool Reached;
        /// <summary>Injects a failure when the writer creates the checksum inventory.</summary>
        internal override Stream Create(string path)
        {
            if (Path.GetFileName(path) != Inventory) return base.Create(path);
            Reached = true;
            throw new IOException("Cannot create checksum file.");
        }
    }

    /// <summary>Checks that a missing or damaged capability report returns false and invalid inventories or required payloads throw.</summary>
    private static void CorruptCopies(string root, Dictionary<string, byte[]> originals, string inventory)
    {
        string copy = Path.Combine(root, "copy");
        string FileAt(string name) => Path.Combine(copy, name);
        void Case(Action change, bool? valid = null)
        {
            Directory.CreateDirectory(copy);
            foreach (var entry in originals) File.WriteAllBytes(FileAt(entry.Key), entry.Value);
            change();
            if (valid == null) Throws<InvalidDataException>(() => FinalIntegrity.Verify(copy));
            else Check(FinalIntegrity.Verify(copy) == valid, "Wrong capability warning classification.");
            Directory.Delete(copy, true);
        }
        foreach (string name in Names.Append(Inventory))
        {
            bool? classification = name == Report ? false : null;
            Case(() => File.Delete(FileAt(name)), classification);
            Case(() => File.AppendAllText(FileAt(name), " "), classification);
        }
        Case(() => Directory.CreateDirectory(FileAt("subdirectory")));
        Case(() => File.WriteAllText(FileAt("extra.csv"), "unlisted"));
        Case(() => File.WriteAllBytes(FileAt(Inventory), [0xff, 0xfe, 0xff]));
        Case(() => File.WriteAllBytes(FileAt(Inventory), new byte[32 * 1024 + 1]));
        string first = inventory.Split('\n')[0];
        string conflict = (first[0] == 'a' ? "b" : "a") + first[1..];
        foreach (string bad in new[]
        {
            "", inventory[1..], "g" + inventory[1..], inventory.Replace("  ", " *"), inventory + "\n",
            inventory + first, inventory + conflict, inventory + first[..66] + Inventory,
            inventory.Replace("frames.csv", "../frames.csv"), inventory.Replace("frames.csv", "FRAMES.csv"),
            inventory.Replace(Line(Report, originals[Report]) + "\n", ""),
            inventory.Replace(Line("manifest.json", originals["manifest.json"]) + "\n", "")
        })
            Case(() => File.WriteAllText(FileAt(Inventory), bad));

        byte[] extra = "method,calls\r\nÉtude,0\r\n"u8.ToArray();
        void Add(string table, bool damage)
        {
            File.WriteAllBytes(FileAt(table), extra);
            File.AppendAllText(FileAt(Inventory), Line(table, extra) + "\n");
            if (damage) File.AppendAllText(FileAt(table), "x");
        }
        Case(() => Add("methods.csv", false), true);
        Case(() => Add("methods.csv", true));
        Case(() => Add("summary.csv", false));
        Case(() => Add("annotations.json", false));
        Case(() => File.WriteAllText(FileAt(Inventory), inventory.Replace("\n", "\r\n")), true);
        bool linked = false;
        try
        {
            Case(() =>
            {
                File.Delete(FileAt(Report));
                File.CreateSymbolicLink(FileAt(Report), FileAt("manifest.json"));
                linked = true;
            });
        }
        catch (Exception error) when (!linked && OperatingSystem.IsWindows() &&
            (error is UnauthorizedAccessException || error is IOException && (error.HResult & 65535) == 1314))
        {
            Console.WriteLine("  Windows did not permit creation of a disposable symbolic link.");
        }
    }

    /// <summary>Checks incremental hashing and bounded writes with outputs that have no backing files.</summary>
    private static void Streaming(string root)
    {
        // The originals have no backing files. A reread would fail, and buffering instead
        // of incremental emission would leave the sink empty after the first write.
        string missing = Path.Combine(root, "no-directory");
        var files = new Probe();
        byte[] source = new byte[235_007];
        new Random(42).NextBytes(source);
        var lines = new List<string>();
        FinalIntegrity.Write(missing, files, save =>
        {
            foreach (string name in Names)
            {
                var data = name == "frames.csv" ? source : Encoding.UTF8.GetBytes("  Café,東京\r\n" + name);
                lines.Add(Line(name, data[1..^1]));
                save(name, stream =>
                {
                    int half = data.Length / 2;
                    var sink = files.Sink!;
                    stream.Write(data, 1, half - 1);
                    Check(sink.Count == half - 1, "Delayed the first chunk until a later write.");
                    stream.Write(data.AsSpan(half, data.Length - half - 1));
                    Check(sink.Count == data.Length - 2 && sink.Largest <= 64 * 1024,
                        "Paced writer dropped a slice or emitted an oversized chunk.");
                    Array.Clear(data);
                });
            }
        });
        Check(!Directory.Exists(missing) && Encoding.UTF8.GetString(files.InventoryBytes.ToArray()) ==
            string.Join('\n', lines) + "\n", "Checksum production reread output or lost exact byte slices.");

        void One(Stream output) => output.WriteByte(1);
        Throws<InvalidDataException>(() => FinalIntegrity.Write(missing, new Probe(), save => save("../outside.csv", One)));
        Throws<InvalidDataException>(() => FinalIntegrity.Write(missing, new Probe(), save => save(Names[0], _ => { })));
        Throws<InvalidDataException>(() => FinalIntegrity.Write(missing, new Probe(), save => save(Names[0], One)));
        Throws<InvalidDataException>(() => FinalIntegrity.Write(missing, new Probe(), save =>
        {
            save(Names[0], One);
            save(Names[0], One);
        }));
    }

    private sealed class Probe : PublicationFiles
    {
        internal readonly MemoryStream InventoryBytes = new();
        internal Counter? Sink;
        /// <summary>Captures the inventory in memory and checks that the preceding payload sink is closed.</summary>
        internal override Stream Create(string path)
        {
            Check(Sink == null || Sink.Closed, "Opened the next file before closing the prior output.");
            if (Path.GetFileName(path) == Inventory) return InventoryBytes;
            return Sink = new Counter();
        }
    }

    private sealed class Counter : Stream
    {
        internal int Count, Largest;
        internal bool Closed;
        /// <summary>Counts output bytes and records the largest payload write.</summary>
        public override void Write(ReadOnlySpan<byte> bytes)
        {
            Count += bytes.Length;
            Largest = Math.Max(bytes.Length, Largest);
        }
        /// <summary>Routes array writes through the same byte and chunk accounting.</summary>
        public override void Write(byte[] bytes, int offset, int count) => Write(bytes.AsSpan(offset, count));
        /// <summary>Marks the sink closed so the next output can be checked.</summary>
        protected override void Dispose(bool disposing) => Closed = true;
        /// <summary>Accepts flush calls against the in-memory byte counter.</summary>
        public override void Flush() { }
        public override bool CanWrite => !Closed;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        /// <summary>Rejects reads of emitted payload data.</summary>
        public override int Read(byte[] bytes, int offset, int count) => throw new NotSupportedException();
        /// <summary>Rejects repositioning of the sequential output.</summary>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        /// <summary>Rejects resizing of the sequential output.</summary>
        public override void SetLength(long length) => throw new NotSupportedException();
    }
}
