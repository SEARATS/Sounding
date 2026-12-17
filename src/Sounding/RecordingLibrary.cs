// Sounding · Session directory listing
//
// Purpose
//   Find published finals for recovery in one session directory.
// Responsibilities
//   Group copies by identity, prefer matching ZIPs, and flag damage, conflicting
//   inventories, and short references shared by different recordings.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace Sounding
{
    // A preferred path is a candidate for a full read. Its payload can still be damaged.
    internal sealed class RecordingEntry
    {
        internal readonly Guid? SessionId, CaptureId;
        internal readonly string? CaptureRef, Problem;
        internal readonly string[] Paths;
        internal bool Ambiguous { get; set; }
        internal string? PreferredPath => Problem == null ? Paths[0] : null;

        /// <summary>Keeps all candidate paths, including those that prevent automatic selection.</summary>
        internal RecordingEntry(Guid? sessionId, Guid? captureId, string? reference, string[] paths, string? problem)
        {
            SessionId = sessionId;
            CaptureId = captureId;
            CaptureRef = reference;
            Paths = paths;
            Problem = problem;
        }
    }

    internal static class RecordingLibrary
    {
        private sealed class Copy
        {
            internal readonly string Path, Name;
            internal readonly bool Zip;
            internal Guid? SessionId, CaptureId;
            internal string? Reference, Problem;
            internal Dictionary<string, string>? Inventory;

            /// <summary>Retains the filename evidence even if the manifest cannot be read.</summary>
            internal Copy(string path, string name, bool zip, string? reference)
            {
                Path = path;
                Name = name;
                Zip = zip;
                Reference = reference;
            }
        }

        /// <summary>Lists recognized finals, optionally limited to a numbered reference, without reading measurement tables.</summary>
        internal static RecordingEntry[] List(string sessionDirectory, string? reference = null)
        {
            var copies = new List<Copy>();
            foreach (var entry in new DirectoryInfo(sessionDirectory).EnumerateFileSystemInfos())
            {
                bool zip = entry is FileInfo && entry.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                if (!zip && !(entry is DirectoryInfo)) continue;
                string name = zip ? Path.GetFileNameWithoutExtension(entry.Name) : entry.Name;
                bool numbered = CheckpointDestination.TryParseFinal(name, out string id);
                if (!numbered && !CaptureDirectory.TryParse(name, out _, out _)) continue;
                if (reference != null && (!numbered || id != reference)) continue;
                var copy = new Copy(entry.FullName, name, zip, numbered ? id : null);
                try { Describe(copy); }
                catch (NotSupportedException) { copy.Problem = "incompatible"; }
                catch (Exception error) when (error is IOException || error is InvalidDataException ||
                    error is UnauthorizedAccessException || error is JsonException || error is InvalidOperationException ||
                    error is ArgumentException || error is KeyNotFoundException || error is FormatException ||
                    error is OverflowException) { copy.Problem = "damaged"; }
                copies.Add(copy);
            }

            // Only the two GUIDs can establish agreement. An unreadable archive can
            // share a damage notice with its same-name extraction, never a silent fallback.
            var identified = copies.Where(c => c.SessionId.HasValue).ToLookup(c => c.Name, StringComparer.Ordinal);
            var rows = new List<RecordingEntry>();
            foreach (var group in copies.GroupBy(c =>
            {
                var known = c.SessionId.HasValue ? c : identified[c.Name].FirstOrDefault();
                return (SessionId: known?.SessionId, CaptureId: known?.CaptureId, Unknown: known == null ? c.Name : null);
            }))
            {
                var ordered = group.OrderByDescending(c => c.Zip).ThenBy(c => c.Path, StringComparer.Ordinal).ToArray();
                var first = ordered[0];
                string? problem = ordered.FirstOrDefault(c => c.Problem != null)?.Problem;
                var usable = ordered.Where(c => c.Problem == null).ToArray();
                if (usable.Skip(1).Any(other => !Agree(usable[0], other))) problem = "conflict";
                rows.Add(new RecordingEntry(group.Key.SessionId, group.Key.CaptureId, first.Reference,
                    ordered.Select(c => c.Path).ToArray(), problem));
            }
            foreach (var group in rows.Where(r => r.CaptureRef != null && r.SessionId.HasValue).GroupBy(r => r.CaptureRef))
                if (group.Count() > 1)
                    foreach (var row in group) row.Ambiguous = true;
            return rows.OrderBy(row => row.Paths[0], StringComparer.Ordinal).ToArray();
        }

        /// <summary>Compares references and declared digests. Legacy copies are compared by manifest digest alone.</summary>
        private static bool Agree(Copy a, Copy b)
        {
            var one = a.Inventory!;
            var two = b.Inventory!;
            return a.Reference == b.Reference && one.Count == two.Count && one.All(pair =>
                two.TryGetValue(pair.Key, out string? digest) && pair.Value.Equals(digest, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Checks the manifest against the name and identity, then verifies its digest when an inventory is required.</summary>
        private static void Describe(Copy copy)
        {
            using var source = RecordingSource.Open(copy.Path);
            byte[] bytes = source.ReadBytes("manifest.json", 8 * 1024 * 1024);
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            CheckpointReader.Unique(root);
            bool modern = root.TryGetProperty("schema_version", out var schema);
            Guid session, capture;
            if (modern)
            {
                string? text = schema.GetString();
                if (!Version.TryParse(text, out var version) || version.Build != -1 || version.ToString() != text ||
                    root.TryGetProperty("schema_major", out _)) throw new InvalidDataException();
                if (version.Major != 2) throw new NotSupportedException();
                session = root.GetProperty("session_guid").GetGuid();
                capture = root.GetProperty("capture_guid").GetGuid();
            }
            else
            {
                if (root.GetProperty("schema_major").GetInt32() != 1) throw new NotSupportedException();
                if (source.Compressed || root.GetProperty("schema_minor").GetInt32() < 0) throw new InvalidDataException();
                session = Guid.ParseExact(root.GetProperty("session_id").GetString()!, "N");
                capture = Guid.ParseExact(root.GetProperty("capture_id").GetString()!, "N");
            }
            if (session == Guid.Empty || capture == Guid.Empty || session == capture || root.GetProperty("kind").GetString() != "final")
                throw new InvalidDataException();
            if (copy.Reference != null)
            {
                if (!CheckpointDestination.TryParseFinal(source.Name, out var reference) || reference != copy.Reference ||
                    root.GetProperty("capture_ref").GetString() != copy.Reference ||
                    root.GetProperty("session_ref").GetString() != copy.Reference.Substring(0, copy.Reference.LastIndexOf("-C", StringComparison.Ordinal)))
                    throw new InvalidDataException();
            }
            else if (!CaptureDirectory.TryParse(source.Name, out var id, out _) || capture != id)
                throw new InvalidDataException();
            copy.SessionId = session;
            copy.CaptureId = capture;

            // The manifest is already in memory. Never open a CSV or capability report for browsing.
            using var hash = SHA256.Create();
            string digest = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
            if (!modern)
            {
                copy.Inventory = new Dictionary<string, string> { ["manifest.json"] = digest };
                return;
            }
            copy.Inventory = FinalIntegrity.ReadInventory(source);
            if (!copy.Inventory.TryGetValue("manifest.json", out string? listed) ||
                !digest.Equals(listed, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
        }
    }
}
