// Sounding · Checksum inventory
//
// Purpose
//   Detect accidental changes to published files.
// Responsibilities
//   Generate and verify SHA-256 digests of original files in directory and ZIP
//   captures. Report the capability digest separately from required evidence.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Sounding
{
    internal static class FinalIntegrity
    {
        private const string Inventory = "checksums.sha256", Report = "capabilities.json";
        internal const int MaximumFiles = 128;
        private const int MaximumInventoryBytes = 32 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly string[] Originals =
        {
            "manifest.json", Report, "frames.csv", "memory.csv", "trends.csv", "gpu.csv", "markers.csv", "phases.csv"
        };

#if !SOUNDING_READER
        /// <summary>Streams original bytes to a directory stage and writes their checksum inventory last.</summary>
        internal static void Write(string directory, PublicationFiles files, Action<Action<string, Action<Stream>>> serialize) =>
            Write(name => files.Create(Path.Combine(directory, name)), serialize, false);

        // A nonseekable destination lets ZipArchive append descriptors without rewriting
        // headers. The caller owns the underlying staging file until the archive is closed.
        /// <summary>Writes the originals and inventory under one ZIP root and leaves the staging stream open.</summary>
        internal static void WriteZip(Stream output, string folder, Action<Action<string, Action<Stream>>> serialize)
        {
            if (string.IsNullOrEmpty(folder) || folder == "." || folder == ".." ||
                folder.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
                throw new InvalidDataException("Invalid archive folder.");
            using var paced = WriteBudget.Wrap(output);
            var archive = new ZipArchive(paced, ZipArchiveMode.Create, true, Encoding.UTF8);
            PublicationFiles.WriteAndClose(archive, () =>
                Write(name => archive.CreateEntry(folder + "/" + name, CompressionLevel.Fastest).Open(), serialize, true));
            paced.Flush();
        }

        // Hash the original bytes once at serialization, before any compression.
        /// <summary>Requires exactly one nonempty serialization of each original before saving the inventory.</summary>
        private static void Write(Func<string, Stream> create, Action<Action<string, Action<Stream>>> serialize, bool compressed)
        {
            var remaining = new HashSet<string>(Originals, StringComparer.Ordinal);
            var inventory = new StringBuilder();
            serialize((name, write) =>
            {
                if (!remaining.Remove(name)) throw new InvalidDataException("Unexpected or repeated final recording file.");
                using var hash = SHA256.Create();
                Save(name, write, hash);
                hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                inventory.Append(Hex(hash.Hash!)).Append("  ").Append(name).Append('\n');
            });
            if (remaining.Count != 0) throw new InvalidDataException("Missing final recording file.");
            byte[] bytes = Utf8.GetBytes(inventory.ToString());
            Save(Inventory, stream => stream.Write(bytes, 0, bytes.Length), null);

            void Save(string name, Action<Stream> write, SHA256? hash)
            {
                var stream = create(name);
                PublicationFiles.WriteAndClose(stream, () =>
                {
                    using var content = compressed ? WriteBudget.ZipEntry(stream, hash) : WriteBudget.Final(stream, hash);
                    write(content);
                    if (content.Written == 0) throw new InvalidDataException("Empty final recording file.");
                    content.Flush();
                });
            }
        }

#endif
        /// <summary>Formats the digest as the lowercase hexadecimal representation used by the writer.</summary>
        private static string Hex(byte[] digest) => BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();

        /// <summary>Checks the original files in a directory or ZIP and returns whether the capability report matched its digest.</summary>
        internal static bool Verify(string directory)
        {
            using var source = RecordingSource.Open(directory);
            return Verify(source);
        }

        /// <summary>Requires original-file digests to match and returns the capability report’s checksum status.</summary>
        /// <remarks>Only the report may be missing or damaged. Its inventory entry is still required.</remarks>
        internal static bool Verify(RecordingSource source)
        {
            var digests = ReadInventory(source);
            bool report = false;
            // Open only names enumerated from the recording source. The inventory supplies digests.
            foreach (string name in source.Files())
            {
                if (name == Inventory) continue;
                if (!digests.TryGetValue(name, out var expected))
                    throw new InvalidDataException("Unlisted recording file.");
                digests.Remove(name);
                bool matches;
                try
                {
                    using var input = source.OpenFile(name);
                    using var hash = SHA256.Create();
                    matches = input.Length != 0 && input.Length <= 32 * 1024 * 1024 &&
                        Hex(hash.ComputeHash(input)).Equals(expected, StringComparison.OrdinalIgnoreCase);
                }
                catch (FileNotFoundException) { matches = false; }
                catch (InvalidDataException) when (name == Report) { matches = false; }
                if (name == Report) report = matches;
                else if (!matches) throw new InvalidDataException("Recording checksum mismatch in " + name);
            }
            digests.Remove(Report);
            if (digests.Count != 0) throw new InvalidDataException("Missing recording file.");
            return report;
        }

        /// <summary>Reads bounded, unique file digests and requires entries for every baseline original.</summary>
        internal static Dictionary<string, string> ReadInventory(RecordingSource source)
        {
            byte[] bytes;
            try { bytes = source.ReadBytes(Inventory, MaximumInventoryBytes); }
            catch (FileNotFoundException error) { throw new InvalidDataException("Missing checksum file.", error); }
            string text;
            try { text = Utf8.GetString(bytes); }
            catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid checksum encoding.", error); }
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            using var lines = new StringReader(text);
            while (lines.ReadLine() is string line)
            {
                if (line.Length <= 66 || line[64] != ' ' || line[65] != ' ' || result.Count >= MaximumFiles)
                    throw new InvalidDataException("Invalid recording checksum list.");
                for (int i = 0; i < 64; i++)
                    if (!Uri.IsHexDigit(line[i])) throw new InvalidDataException("Invalid recording digest.");
                string name = line.Substring(66);
                if (!OriginalName(name) || !result.TryAdd(name, line.Substring(0, 64)))
                    throw new InvalidDataException("Invalid or repeated recording checksum entry.");
            }
            foreach (string name in Originals)
                if (!result.ContainsKey(name)) throw new InvalidDataException("Missing checksum for " + name);
            return result;
        }

        // Compatible versions can add instrumentation tables, each with its own verified digest.
        /// <summary>Accepts flat original JSON and CSV names reserved for inventoried evidence.</summary>
        private static bool OriginalName(string name)
        {
            if (name == "summary.csv" || name == "outcome.json" || name == "annotations.json") return false;
            if (!name.EndsWith(".csv", StringComparison.Ordinal) && !name.EndsWith(".json", StringComparison.Ordinal))
                return false;
            int end = name.IndexOf('.');
            if (end == 0 || end != name.LastIndexOf('.') || name[0] < 'a' || name[0] > 'z') return false;
            for (int i = 1; i < end; i++)
            {
                char c = name[i];
                if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '_' && c != '-') return false;
            }
            return true;
        }
    }
}
