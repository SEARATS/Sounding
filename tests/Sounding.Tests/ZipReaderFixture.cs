// -----------------------------------------------------------------------------
// Sounding
// ZIP recording reopen fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify that a published archive can be read directly and validated without modifying archive bytes.
//
// Responsibilities
//   Detect extraction side effects, misclassified or unsafe entries, and visibility of interrupted staging.
//
// -----------------------------------------------------------------------------

using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Sounding;
using static WriterFixture;

internal static class ZipReaderFixture
{
    /// <summary>Checks the selected frame, markers, and capabilities directly in a ZIP, then compares identity and timing after extraction.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            using var session = Recording();
            session.Format = CaptureFormat.Compressed;
            string path = Save(session, root);
            var before = File.ReadAllBytes(path);
            var read = CaptureReader.Open(path);
            Check(read.Manifest.Major == 2 && read.Statistics is { Count: 2, Hitches: 1 } &&
                read.Selected?.Number == 2 && read.Markers.Count == 4 && read.Capabilities.HasValue,
                "Direct ZIP read lost data.");
            Check(Directory.GetFileSystemEntries(Path.GetDirectoryName(path)!).Single() == path,
                "Direct reading left an extracted copy.");
            var outer = Path.Combine(root, "extra", Path.GetFileNameWithoutExtension(path));
            ZipFile.ExtractToDirectory(path, outer);
            var nested = CaptureReader.Open(outer);
            Check(nested.Manifest.CaptureId == read.Manifest.CaptureId && nested.Statistics.TotalTicks == read.Statistics.TotalTicks,
                "An ordinary extraction with a repeated directory name was unreadable.");
            Damage(root, path, before);
            foreach (var moment in new[] { "during", "before", "after" }) Interrupt(root, moment);
            Check(before.SequenceEqual(File.ReadAllBytes(path)), "ZIP verification changed evidence.");
            Console.WriteLine("PASS direct ZIP reading, damage, entry types, CRC, compression interruption, and rename boundaries");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Checks classification of damaged, incompatible, and inaccessible archives while preserving the tested bytes.</summary>
    private static void Damage(string root, string path, byte[] original)
    {
        string copy = Path.Combine(root, Path.GetFileName(path));
        string folder = Path.GetFileNameWithoutExtension(path) + "/";
        var data = new Dictionary<string, byte[]>();
        using (var source = ZipFile.OpenRead(path))
            foreach (var entry in source.Entries)
            {
                using var input = entry.Open();
                using var output = new MemoryStream();
                input.CopyTo(output);
                data.Add(entry.Name, output.ToArray());
            }
        void Verify(RecordingValidity expected, string label)
        {
            var digest = SHA256.HashData(File.ReadAllBytes(copy));
            var result = CaptureReader.Validate(copy);
            Check(result == expected && SHA256.HashData(File.ReadAllBytes(copy)).SequenceEqual(digest),
                $"{label} expected {expected}, observed {result}, or changed the archive.");
        }
        void Repack(string change, RecordingValidity expected = RecordingValidity.Invalid)
        {
            using (var file = File.Create(copy))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
            {
                archive.CreateEntry(folder);
                foreach (var pair in data)
                {
                    if (change == "omit " + pair.Key) continue;
                    string name = folder + pair.Key;
                    if (change == "nested" && pair.Key == "frames.csv") name = folder + name;
                    if (change == "root" && pair.Key == "frames.csv") name = "other/" + pair.Key;
                    var entry = archive.CreateEntry(name);
                    if (change == "linked" && pair.Key == "capabilities.json")
                        entry.ExternalAttributes = unchecked((int)0xa1ff0000);
                    var bytes = pair.Value;
                    if (change == pair.Key)
                    {
                        string text = Encoding.UTF8.GetString(bytes);
                        bytes = Encoding.UTF8.GetBytes(change == "frames.csv" ? text.Replace("1234567", "1234568") :
                            change == "manifest.json" ? text.Replace("603334", "603335") : text + " ");
                        Check(!bytes.SequenceEqual(pair.Value), "Fixture edit missed " + change);
                    }
                    if (change == "future" && pair.Key == "manifest.json")
                        bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\"2.0\"", "\"3.0\""));
                    using var output = entry.Open();
                    output.Write(bytes);
                }
                if (change == "duplicate") archive.CreateEntry(folder + "manifest.json");
                if (change == "relative") archive.CreateEntry(folder + "../outside");
                if (change == "absolute") archive.CreateEntry("/outside");
            }
            Verify(expected, change);
        }
        Repack("ordinary", RecordingValidity.Valid);
        foreach (var change in new[] { "omit frames.csv", "omit checksums.sha256", "checksums.sha256", "frames.csv",
            "manifest.json", "nested", "root", "linked", "duplicate", "relative", "absolute" }) Repack(change);
        Repack("omit capabilities.json", RecordingValidity.ValidWithWarnings);
        Repack("capabilities.json", RecordingValidity.ValidWithWarnings);
        Repack("future", RecordingValidity.Incompatible);

        File.WriteAllBytes(copy, original[..^11]);
        Verify(RecordingValidity.Invalid, "truncated ZIP");
        byte[] corrupt = original.ToArray();
        int offset = corrupt.AsSpan().LastIndexOf("PK\u0001\u0002"u8);
        Check(offset > 0, "Missing central directory.");
        corrupt[offset + 16] ^= 1; // CRC of checksums.sha256, which has no SHA-256 of its own.
        File.WriteAllBytes(copy, corrupt);
        Verify(RecordingValidity.Invalid, "damaged ZIP CRC");
        if (OperatingSystem.IsWindows())
        {
            using var denied = File.Open(copy, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Check(CaptureReader.Validate(copy) == RecordingValidity.UnableToValidate, "Locked ZIP classified as corruption.");
        }
    }

    /// <summary>Verifies publication visibility after terminating the child while writing or around the archive rename.</summary>
    private static void Interrupt(string root, string moment)
    {
        string destination = Path.Combine(root, moment);
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        info.ArgumentList.Add("--interrupt-zip");
        info.ArgumentList.Add(destination);
        info.ArgumentList.Add(moment);
        using var child = Process.Start(info)!;
        if (!child.WaitForExit(30000))
        {
            child.Kill();
            child.WaitForExit();
            throw new InvalidDataException("ZIP writer timeout.");
        }
        Check(child.ExitCode == 83, "Missed interruption " + moment);
        var item = Directory.GetFiles(destination, "*", SearchOption.AllDirectories).Single();
        var visible = CaptureReader.Published(Path.GetDirectoryName(item)!).ToArray();
        if (moment == "after")
            Check(visible.Single() == item && CaptureReader.Validate(item) == RecordingValidity.Valid, "Lost published ZIP.");
        else
            Check(item.EndsWith(".zip.partial", StringComparison.Ordinal) && visible.Length == 0 &&
                CaptureReader.Validate(item) == RecordingValidity.Invalid, "Staged ZIP appeared published.");
    }

    /// <summary>Runs a disposable ZIP writer configured to exit at the selected interruption point.</summary>
    internal static void InterruptChild(string stage, string moment)
    {
        using var session = Recording(2048);
        session.Format = CaptureFormat.Compressed;
        Save(session, stage, writer: new CaptureWriter(new ExitFiles(moment)), selection: null);
    }

    /// <summary>Routes the selected interruption through the output stream or the final rename.</summary>
    private sealed class ExitFiles(string moment) : PublicationFiles
    {
        /// <summary>Uses an exit-capable stream only for the mid-write interruption.</summary>
        internal override Stream Create(string path) =>
            moment == "during" ? new ExitFile(path) : base.Create(path);

        /// <summary>Exits on the selected side of the staged archive rename.</summary>
        internal override void Publish(string partial, string final)
        {
            if (moment == "before") Environment.Exit(83);
            base.Publish(partial, final);
            if (moment == "after") Environment.Exit(83);
        }
    }

    /// <summary>Opens the child process's archive staging file for the mid-write interruption.</summary>
    private sealed class ExitFile(string path) : FileStream(path, FileMode.CreateNew, FileAccess.Write)
    {
        /// <summary>Flushes partial archive bytes before terminating the child.</summary>
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            base.Write(buffer);
            if (Position <= 1024) return;
            Flush();
            Environment.Exit(83);
        }
    }
}
