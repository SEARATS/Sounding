// Sounding · Read-only session numbering evidence
//
// Purpose
//   Keep Doctor and the recorder on the same reservation and history rules.
// Responsibilities
//   Recognize existing entries, preserve questionable data, and compute the next
//   credible number. Only the recorder takes the write lease and commits state.
// Design references
//   Sections 41, 108, 109, and 147.

using System;
using System.IO;
using System.Text.Json;

namespace Sounding
{
    internal sealed partial class SessionAllocator
    {
        /// <summary>Estimates the next number without creating a directory, lock, or reservation.</summary>
        /// <remarks>A concurrent reservation may make this observation stale. Only Reserve assigns an identity.</remarks>
        internal static long Preview(string root, out string? warning)
        {
            warning = null;
            if (!CheckEntry(root, "Sounding", directory: true)) return 1;
            string data = Path.Combine(root, "Sounding");
            if (CheckEntry(data, "state.lock"))
            {
                // Never create the lock or block a writer to inspect an active installation.
                var path = Path.Combine(data, "state.lock");
                if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                    throw new UnauthorizedAccessException("Read-only allocation lock.");
                using var existing = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            }
            return ReadEvidence(data, out _, out _, out warning);
        }

        /// <summary>Combines both durable counters with credible directory and manifest evidence.</summary>
        private static long ReadEvidence(string data, out StateFile primary, out StateFile backup, out string? warning)
        {
            primary = StateFile.Read(data, "state.json");
            backup = StateFile.Read(data, "state.json.bak");
            var history = new AllocationHistory();
            if (CheckEntry(data, "Captures", directory: true))
                history.Scan(Path.Combine(data, "Captures"));

            long high = Math.Max(primary.Number, backup.Number);
            if ((primary.Damaged || backup.Damaged) && !primary.Valid && !backup.Valid && history.Highest == 0)
                throw new SessionAllocationException("Damaged numbering state. Restore a backup or recording history.");
            if (high == long.MaxValue || history.Highest == long.MaxValue)
                throw new SessionAllocationException("Session numbers are exhausted.");

            warning = history.Warning;
            if (primary.Damaged || backup.Damaged || primary.Number != backup.Number || history.Highest > high)
                warning = $"Reconciled numbering (state {primary.Number}, backup {backup.Number}, history {history.Highest})." +
                    (warning == null ? "" : " " + warning);

            return checked(Math.Max(high, history.Highest) + 1);
        }

        /// <summary>Checks the exact name and type, returning false only for a confirmed absence.</summary>
        private static bool CheckEntry(string parent, string name, bool directory = false)
        {
            // Exists() can also return false for inaccessible paths.
            bool found = false;
            foreach (var entry in Directory.EnumerateFileSystemEntries(parent))
            {
                string actual = Path.GetFileName(entry);
                if (!string.Equals(name, actual, StringComparison.OrdinalIgnoreCase)) continue;
                if (name != actual) throw new SessionAllocationException($"Check the case of {name}.");
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0 ||
                    ((attributes & FileAttributes.Directory) != 0) != directory)
                    throw new SessionAllocationException($"Check the type and location of {name}.");
                found = true;
            }
            return found;
        }

        private sealed partial class StateFile
        {
            private readonly string path;
            private readonly bool exists;
            private JsonElement original;
            internal long Number { get; private set; }
            internal bool Valid => original.ValueKind == JsonValueKind.Object;
            internal bool Damaged => exists && !Valid;

            /// <summary>Records whether publication must replace an entry or create a new file.</summary>
            private StateFile(string path, bool exists)
            {
                this.path = path;
                this.exists = exists;
            }

            /// <summary>Distinguishes missing or damaged state from incompatible data that must block a write.</summary>
            internal static StateFile Read(string data, string name)
            {
                var state = new StateFile(Path.Combine(data, name), CheckEntry(data, name));
                if (!state.exists) return state;
                if ((File.GetAttributes(state.path) & FileAttributes.ReadOnly) != 0)
                    throw new UnauthorizedAccessException($"Read-only numbering state in {name}.");
                using var file = File.OpenRead(state.path);
                if (file.Length > 1024 * 1024)
                    throw new SessionAllocationException($"Inspect oversized {name} before updating it.");
                try
                {
                    using var json = JsonDocument.Parse(file);
                    var value = json.RootElement;
                    if (value.ValueKind != JsonValueKind.Object) return state;
                    bool schema = false, counter = false;
                    long last = -1;
                    foreach (var field in value.EnumerateObject())
                    {
                        if (field.Name == "schema_version")
                        {
                            if (schema || field.Value.ValueKind != JsonValueKind.String ||
                                !Version.TryParse(field.Value.GetString(), out var version) ||
                                version.Major != 1 || version.Build != -1)
                                throw new SessionAllocationException($"Unsupported schema in {name}. Check the Sounding version.");
                            schema = true;
                        }
                        if (field.Name == "last_session_number")
                        {
                            if (counter) throw new SessionAllocationException($"Conflicting counters in {name}.");
                            counter = true;
                            if (field.Value.ValueKind == JsonValueKind.Number && !field.Value.TryGetInt64(out last))
                                throw new SessionAllocationException($"Unrepresentable session counter in {name}.");
                        }
                    }
                    if (schema && counter && last >= 0)
                    {
                        state.Number = last;
                        state.original = value.Clone();
                    }
                }
                catch (JsonException) { /* Retain the damaged bytes if recovery from other evidence is safe. */ }
                return state;
            }
        }
    }
}
