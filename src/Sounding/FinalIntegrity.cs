using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Sounding
{
    internal static class FinalIntegrity
    {
        private const string Inventory = "checksums.sha256", Report = "capabilities.json";
        private const int MaximumFiles = 128, MaximumInventoryBytes = 32 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly string[] Originals =
        {
            "manifest.json", Report, "frames.csv", "memory.csv", "trends.csv", "gpu.csv", "markers.csv", "phases.csv"
        };

        // Hash at the serialization boundary. No output is reopened or buffered for checksum generation.
        internal static void Write(string directory, PublicationFiles files, Action<Action<string, Action<Stream>>> serialize)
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
                var stream = files.Create(Path.Combine(directory, name));
                try
                {
                    using var paced = WriteBudget.Final(stream, hash);
                    write(paced);
                    if (paced.Written == 0) throw new InvalidDataException("Empty final recording file.");
                    paced.Flush();
                }
                catch (Exception writeError)
                {
                    try { stream.Dispose(); }
                    catch (Exception closeError) { throw new AggregateException(writeError, closeError); }
                    throw;
                }
                stream.Dispose();
            }
        }

        private static string Hex(byte[] digest) => BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();

        // A report must have a checksum entry even if the supplementary file itself was lost.
        // Only open verified, flat directory entries, never a path read from the checksum file.
        internal static bool Verify(string directory)
        {
            var folder = new DirectoryInfo(directory);
            if ((File.GetAttributes(folder.FullName) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) !=
                FileAttributes.Directory) throw new InvalidDataException("Expected a local recording directory.");
            var entries = new Dictionary<string, FileInfo>(StringComparer.Ordinal);
            foreach (var item in folder.EnumerateFileSystemInfos())
            {
                if (!(item is FileInfo file) || (item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
                    entries.Count >= MaximumFiles + 1 || !entries.TryAdd(item.Name, file))
                    throw new InvalidDataException("Invalid recording directory entry.");
            }
            if (!entries.TryGetValue(Inventory, out var list)) throw new InvalidDataException("Missing checksum file.");
            entries.Remove(Inventory);
            Dictionary<string, string> digests;
            try { digests = ReadInventory(list); }
            catch (FileNotFoundException error) { throw new InvalidDataException("Missing checksum file.", error); }
            foreach (string name in Originals)
                if (!digests.ContainsKey(name)) throw new InvalidDataException("Missing checksum for " + name);

            bool report = false;
            foreach (var entry in entries)
            {
                if (!digests.TryGetValue(entry.Key, out var expected))
                    throw new InvalidDataException("Unlisted recording file.");
                digests.Remove(entry.Key);
                bool matches;
                try
                {
                    using var input = entry.Value.OpenRead();
                    using var hash = SHA256.Create();
                    matches = input.Length != 0 && Hex(hash.ComputeHash(input)).Equals(expected, StringComparison.OrdinalIgnoreCase);
                }
                catch (FileNotFoundException) { matches = false; }
                if (entry.Key == Report) report = matches;
                else if (!matches) throw new InvalidDataException("Recording checksum mismatch in " + entry.Key);
            }
            digests.Remove(Report);
            if (digests.Count != 0) throw new InvalidDataException("Missing recording file.");
            return report;
        }

        private static Dictionary<string, string> ReadInventory(FileInfo file)
        {
            using var input = file.OpenRead();
            long length = input.Length;
            if (length == 0 || length > MaximumInventoryBytes) throw new InvalidDataException("Invalid checksum file length.");
            var bytes = new byte[(int)length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = input.Read(bytes, offset, bytes.Length - offset);
                if (read == 0) throw new InvalidDataException("Truncated checksum file.");
                offset += read;
            }
            if (input.ReadByte() != -1) throw new InvalidDataException("Checksum file changed while reading.");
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
            return result;
        }

        // Compatible versions can add instrumentation tables, each with its own verified digest.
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
