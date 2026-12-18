// Sounding · Published recording input
//
// Purpose
//   Read bounded original files directly from a directory or ZIP.
// Responsibilities
//   Check directory entries or the ZIP root and declared sizes. Verify expanded
//   entry length and CRC when reading through EOF.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Sounding
{
    // One open archive per read. No archive name is ever used to construct a disk path.
    internal sealed class RecordingSource : IDisposable
    {
        private const int MaximumFile = 32 * 1024 * 1024;
        private const int MaximumArchive = 256 * 1024 * 1024;
        private readonly DirectoryInfo? directory;
        private readonly ZipArchive? archive;
        private readonly Dictionary<string, ZipArchiveEntry> entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        internal string Name { get; }
        internal bool Compressed => archive != null;

        /// <summary>Opens a directory or ZIP. Transfer mode permits a ZIP root with a different name from the archive.</summary>
        internal static RecordingSource Open(string path, bool transferred = false)
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                throw new InvalidDataException("Linked recording.");
            if ((attributes & FileAttributes.Directory) != 0)
                return new RecordingSource(new DirectoryInfo(path));
            if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a published capture ZIP or directory.");

            var file = File.OpenRead(path);
            try
            {
                if (file.Length > MaximumArchive) throw new InvalidDataException("Oversized recording archive.");
                var zip = new ZipArchive(file, ZipArchiveMode.Read, false, new UTF8Encoding(false, true));
                try { return new RecordingSource(zip, Path.GetFileNameWithoutExtension(path), transferred); }
                catch { zip.Dispose(); throw; }
            }
            catch { file.Dispose(); throw; }
        }

        /// <summary>Recognizes a single same-name wrapper left by extraction without following directory links.</summary>
        private RecordingSource(DirectoryInfo folder)
        {
            Name = folder.Name;
            // Ordinary extraction to a new folder may repeat the recording name once.
            using var children = folder.EnumerateFileSystemInfos().GetEnumerator();
            if (children.MoveNext() && children.Current is DirectoryInfo nested && nested.Name == Name &&
                (nested.Attributes & FileAttributes.ReparsePoint) == 0 && !children.MoveNext())
                folder = nested;
            directory = folder;
        }

        /// <summary>Checks one flat archive root, unique leaves, entry types, and declared expanded lengths before reading.</summary>
        private RecordingSource(ZipArchive zip, string name, bool transferred)
        {
            archive = zip;
            Name = name;
            string? root = null;
            bool explicitFolder = false;
            long total = 0;
            if (zip.Entries.Count > FinalIntegrity.MaximumFiles + 2)
                throw new InvalidDataException("Too many ZIP entries.");
            foreach (var entry in zip.Entries)
            {
                string path = entry.FullName;
                int split = path.IndexOf('/');
                if (split <= 0 || path.LastIndexOf('/') != split || path.IndexOfAny(new[] { '\\', ':', '\0' }) >= 0)
                    throw new InvalidDataException("Expected one flat ZIP directory.");
                string folder = path.Substring(0, split);
                string leaf = path.Substring(split + 1);
                root ??= folder;
                // Allow the description on a numbered ZIP to change after publication.
                if (folder != root || folder == "." || folder == ".." || !transferred && folder != Name &&
                    (!CheckpointDestination.TryParseFinal(folder, out var inner) ||
                     !CheckpointDestination.TryParseFinal(Name, out var outer) || inner != outer))
                    throw new InvalidDataException("ZIP folder does not match the recording.");

                int type = (entry.ExternalAttributes >> 16) & 0xf000;
                if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                    type != 0 && type != (leaf.Length == 0 ? 0x4000 : 0x8000))
                    throw new InvalidDataException("Unsupported ZIP entry type.");
                if (leaf.Length == 0)
                {
                    if (explicitFolder || entry.Length != 0) throw new InvalidDataException("Invalid ZIP directory.");
                    explicitFolder = true;
                    continue;
                }
                if (entry.Length < 0 || entry.Length > MaximumFile || (total += entry.Length) > MaximumArchive ||
                    entry.CompressedLength > MaximumArchive || (entry.ExternalAttributes & (int)FileAttributes.Directory) != 0 ||
                    leaf == "." || leaf == ".." || !entries.TryAdd(leaf, entry))
                    throw new InvalidDataException("Invalid, duplicate, or oversized ZIP entry.");
            }
        }

        /// <summary>Returns archive leaves or checks that the directory contains only a bounded set of regular files.</summary>
        internal IEnumerable<string> Files()
        {
            if (archive != null) return entries.Keys;
            var files = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in directory!.EnumerateFileSystemInfos())
                if (!(item is FileInfo) || (item.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
                    files.Count >= FinalIntegrity.MaximumFiles + 1 || !files.Add(item.Name))
                    throw new InvalidDataException("Invalid recording directory entry.");
            return files;
        }

        /// <summary>Opens one archive leaf or regular file for the caller to read and dispose.</summary>
        internal Stream OpenFile(string name)
        {
            if (archive != null)
            {
                if (!entries.TryGetValue(name, out var entry)) throw new FileNotFoundException("Missing " + name);
                return new CheckedEntry(entry);
            }
            if (name.Length == 0 || name == "." || name == ".." || Path.GetFileName(name) != name)
                throw new InvalidDataException("Expected a recording filename.");
            string path = Path.Combine(directory!.FullName, name);
            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                throw new InvalidDataException("Expected a regular recording file.");
            return File.OpenRead(path);
        }

        /// <summary>Requires a nonempty file within the byte limit and reads through EOF to check its actual length.</summary>
        internal byte[] ReadBytes(string name, int limit)
        {
            using var input = OpenFile(name);
            if (input.Length <= 0 || input.Length > limit) throw new InvalidDataException("Invalid length of " + name);
            byte[] bytes = new byte[(int)input.Length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = input.Read(bytes, offset, bytes.Length - offset);
                if (read == 0) throw new InvalidDataException("Truncated " + name);
                offset += read;
            }
            if (input.ReadByte() != -1) throw new InvalidDataException("Unexpected data in " + name);
            return bytes;
        }

        /// <summary>Closes the archive and its backing file when reading a ZIP.</summary>
        public void Dispose() => archive?.Dispose();

        // ZipArchive's read stream is not seekable. Check the actual expanded length
        // and ZIP CRC as we consume it, including for the checksum list itself.
        private sealed class CheckedEntry : Stream
        {
            private static readonly uint[] Table = MakeTable();
            private readonly Stream input;
            private readonly uint expected;
            private uint crc = uint.MaxValue;
            private long position;
            /// <summary>Captures the declared size and CRC before streaming the expanded entry.</summary>
            internal CheckedEntry(ZipArchiveEntry entry)
            {
                Length = entry.Length;
                expected = entry.Crc32;
                input = entry.Open();
            }

            /// <summary>Builds the lookup table for the reflected ZIP CRC-32 polynomial.</summary>
            private static uint[] MakeTable()
            {
                var table = new uint[256];
                for (uint i = 0; i < table.Length; i++)
                {
                    uint value = i;
                    for (int j = 0; j < 8; j++)
                        value = (value >> 1) ^ ((value & 1) == 0 ? 0 : 0xedb88320U);
                    table[i] = value;
                }
                return table;
            }

            /// <summary>Rejects expansion past the declared size and checks the final length and CRC on a nonempty request at EOF.</summary>
            public override int Read(byte[] buffer, int offset, int count)
            {
                int read = input.Read(buffer, offset, count);
                position += read;
                for (int i = offset; i < offset + read; i++) crc = Table[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
                if (position > Length || read == 0 && count != 0 && (position != Length || ~crc != expected))
                    throw new InvalidDataException("ZIP length or CRC mismatch.");
                return read;
            }
            /// <summary>Closes the entry stream without draining unread data or closing the archive.</summary>
            protected override void Dispose(bool disposing)
            {
                if (disposing) input.Dispose();
                base.Dispose(disposing);
            }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length { get; }
            public override long Position { get => position; set => throw new NotSupportedException(); }
            /// <summary>Leaves the read-only stream unchanged.</summary>
            public override void Flush() { }
            /// <summary>Rejects repositioning because CRC verification requires a sequential read.</summary>
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            /// <summary>Rejects resizing a published entry.</summary>
            public override void SetLength(long value) => throw new NotSupportedException();
            /// <summary>Rejects writes to the entry.</summary>
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
