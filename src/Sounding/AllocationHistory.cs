// Sounding · Session numbering from recording history
//
// Purpose
//   Recover occupied session numbers when the installation counters lag or disappear.
// Responsibilities
//   Inspect session folders, final manifests, and checkpoints in the local library.
//   Report damaged metadata and conflicting identities without changing recordings.
// Design considerations
//   A folder can outlive its manifest. Either can raise the next reservation.
//   Read metadata only, without extracting archives or opening frame tables.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sounding
{
    internal sealed class AllocationHistory
    {
        private static readonly Regex SessionFolder = new Regex(@"\AS([0-9]{4,19})_([0-9]{8}-[0-9]{6})(?:_.+)?\z");
        private static readonly Regex Capture = new Regex(@"\AS[0-9]{4,19}-C[0-9]{4,19}(?:_.+)?\z");
        private static readonly Regex Checkpoints = new Regex(@"\AS[0-9]{4,19}-C[0-9]{4,19}\.checkpoints\z");
        private readonly Dictionary<string, Guid> owners = new Dictionary<string, Guid>();
        private bool conflict, damaged;
        internal long Highest { get; private set; }
        internal string? Warning => conflict && damaged ? "Conflicting references and damaged recordings." :
            conflict ? "Conflicting recording references." : damaged ? "Damaged recording metadata." : null;

        /// <summary>Includes recognizable session folders even when they contain no completed recordings.</summary>
        internal void Scan(string library)
        {
            foreach (string folder in Directory.EnumerateDirectories(library))
            {
                var match = SessionFolder.Match(Path.GetFileName(folder));
                if (!match.Success || !Number(match.Groups[1].Value, out long session) ||
                    !DateTime.TryParseExact(match.Groups[2].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out _)) continue;
                RequireLocal(folder);
                Highest = Math.Max(Highest, session);
                foreach (string path in Directory.EnumerateFileSystemEntries(folder))
                {
                    string name = Path.GetFileName(path);
                    if (Checkpoints.IsMatch(name))
                    {
                        RequireLocal(path);
                        foreach (string part in Directory.EnumerateDirectories(path))
                            if (Number(Path.GetFileName(part), out _)) ReadDirectory(part, session, "checkpoint");
                    }
                    else if (name.EndsWith(".zip", StringComparison.Ordinal) &&
                        Capture.IsMatch(Path.GetFileNameWithoutExtension(name))) ReadZip(path, session);
                    else if (Capture.IsMatch(name) && (File.GetAttributes(path) & FileAttributes.Directory) != 0)
                        ReadDirectory(path, session, "final");
                }
            }
        }

        /// <summary>Rejects reparse points so a scan cannot follow them into another library.</summary>
        private static void RequireLocal(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new SessionAllocationException("Check linked paths in the capture library.");
        }

        /// <summary>Accepts positive counters in their canonical spelling, with at least four digits.</summary>
        private static bool Number(string digits, out long number) =>
            long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out number) &&
            number > 0 && digits == number.ToString("D4", CultureInfo.InvariantCulture);

        /// <summary>Checks a loose manifest and flags a missing file as damaged evidence.</summary>
        private void ReadDirectory(string directory, long session, string kind)
        {
            RequireLocal(directory);
            string path = Path.Combine(directory, "manifest.json");
            try
            {
                RequireLocal(path);
                using var stream = File.OpenRead(path);
                ReadManifest(stream, stream.Length, session, kind);
            }
            catch (FileNotFoundException) { damaged = true; }
        }

        /// <summary>Examines matching final manifests in place and flags archives without exactly one.</summary>
        private void ReadZip(string path, long session)
        {
            RequireLocal(path);
            try
            {
                using var stream = File.OpenRead(path);
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                int manifests = 0;
                foreach (var entry in zip.Entries)
                {
                    if (entry.Name != "manifest.json") continue;
                    var parts = entry.FullName.Split('/');
                    if (parts.Length != 2 || !Capture.IsMatch(parts[0])) continue;
                    using var content = entry.Open();
                    ReadManifest(content, entry.Length, session, "final");
                    manifests++;
                }
                if (manifests != 1) damaged = true;
            }
            catch (InvalidDataException) { damaged = true; }
        }

        /// <summary>Counts a recognized session reference even if the capture identity is damaged.</summary>
        private void ReadManifest(Stream stream, long size, long directory, string kind)
        {
            if (size > 8 * 1024 * 1024)
                throw new SessionAllocationException("Inspect an oversized recording manifest before allocating.");
            try
            {
                // A ZIP entry's declared length alone cannot bound decompression.
                byte[] bytes = new byte[(int)size];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int count = stream.Read(bytes, offset, bytes.Length - offset);
                    if (count == 0) { damaged = true; return; }
                    offset += count;
                }
                if (stream.ReadByte() != -1) { damaged = true; return; }
                int bom = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
                using var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(bytes, bom, bytes.Length - bom));
                var root = doc.RootElement;
                string? Text(string key) => root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String
                    ? field.GetString() : null;

                string? reference = Text("session_ref");
                // Builds 2.2b and 2.2c used numbered final directories with schema 1.1.
                bool baseline = kind == "final" && root.ValueKind == JsonValueKind.Object && Text("schema_version") == null &&
                    root.TryGetProperty("schema_major", out var major) && major.ValueKind == JsonValueKind.Number &&
                    major.TryGetInt32(out int version) && version == 1;
                bool current = Version.TryParse(Text("schema_version"), out var schema) &&
                    schema.Major == 2 && schema.Build == -1;
                if ((!current && !baseline) || Text("kind") != kind || reference == null ||
                    !reference.StartsWith("S", StringComparison.Ordinal) || !Number(reference.Substring(1), out long number))
                {
                    damaged = true;
                    return;
                }

                Highest = Math.Max(Highest, number);
                if (number != directory) conflict = true;
                Track(reference, Text(baseline ? "session_id" : "session_guid"));
                string? capture = Text("capture_ref");
                if (capture == null || !capture.StartsWith(reference + "-C", StringComparison.Ordinal) ||
                    !Number(capture.Substring(reference.Length + 2), out _))
                    damaged = true;
                else Track(capture, Text(baseline ? "capture_id" : "capture_guid"));
            }
            catch (JsonException) { damaged = true; }
            catch (InvalidOperationException) { damaged = true; } // Invalid encoded identity string.
        }

        /// <summary>Distinguishes copies of one recording from different GUIDs sharing a reference.</summary>
        private void Track(string reference, string? id)
        {
            if (!Guid.TryParse(id, out var guid) || guid == Guid.Empty) damaged = true;
            else if (owners.TryGetValue(reference, out var seen) && seen != guid) conflict = true;
            else owners[reference] = guid;
        }
    }
}
