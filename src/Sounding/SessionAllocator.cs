// Sounding · Durable session numbering
//
// Purpose
//   Reserve an installation-wide number before the first recording can start.
// Responsibilities
//   Reconcile both state files with recording history under one exclusive lock.
//   Preserve compatible fields and damaged copies when publishing the new counter.
// Threading and performance
//   CaptureSession reuses a successful allocation. Idle polls and sampling
//   callbacks never scan the library or flush numbering state.

using System;
using System.IO;
using System.Text.Json;

namespace Sounding
{
    internal sealed class SessionAllocator
    {
        private readonly string root;

        /// <summary>Scopes numbering and history to the active BepInEx installation.</summary>
        internal SessionAllocator(string bepInExRoot) => root = bepInExRoot;

        /// <summary>Reserves the next number above every known allocation, allowing gaps after failures.</summary>
        internal SessionAllocation Reserve() => Reserve(null);

        /// <summary>Lets the interruption fixture stop after the primary commits while the lock is held.</summary>
        internal SessionAllocation Reserve(Action? primaryPublished)
        {
            try
            {
                if (!Path.IsPathFullyQualified(root))
                    throw new SessionAllocationException("Check the active BepInEx root.");
                var data = Path.Combine(root, "Sounding");
                // Allow for the longest generated filename, including a preserved damaged copy.
                if (Path.Combine(data, new string('0', 32) + ".damaged").Length > 240)
                    throw new SessionAllocationException("Choose a shorter installation path for numbering state.",
                        reason: "path_budget_exceeded");
                CheckEntry(root, "Sounding", directory: true);
                Directory.CreateDirectory(data);
                CheckEntry(data, "state.lock");
                // Keep the file in place. Removing it on close can split contenders across two locks.
                using var lease = new FileStream(Path.Combine(data, "state.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
                var primary = StateFile.Read(data, "state.json");
                var backup = StateFile.Read(data, "state.json.bak");
                var history = new AllocationHistory();
                if (CheckEntry(data, "Captures", directory: true))
                    history.Scan(Path.Combine(data, "Captures"));

                long high = Math.Max(primary.Number, backup.Number);
                if ((primary.Damaged || backup.Damaged) && !primary.Valid && !backup.Valid && history.Highest == 0)
                    throw new SessionAllocationException("Damaged numbering state. Restore a backup or recording history.");
                if (high == long.MaxValue || history.Highest == long.MaxValue)
                    throw new SessionAllocationException("Session numbers are exhausted.");

                string? warning = history.Warning;
                if (primary.Damaged || backup.Damaged || primary.Number != backup.Number || history.Highest > high)
                    warning = $"Reconciled numbering (state {primary.Number}, backup {backup.Number}, history {history.Highest})." +
                        (warning == null ? "" : " " + warning);

                long next = checked(Math.Max(high, history.Highest) + 1);
                // Either published copy is evidence, even if the other write or the arm subsequently fails.
                primary.Publish(next, backup);
                primaryPublished?.Invoke();
                backup.Publish(next, primary);
                return new SessionAllocation(next, warning);
            }
            catch (InvalidOperationException)
            {
                throw new SessionAllocationException("Inspect unreadable JSON values in Sounding numbering state.");
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                throw new SessionAllocationException("Check access to Sounding data, free space, and other game instances.", error);
            }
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

        private sealed class StateFile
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

            /// <summary>Stages and flushes one reservation before making it visible at the state path.</summary>
            internal void Publish(long next, StateFile other)
            {
                string temporary = Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".tmp");
                var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                try
                {
                    using (stream) Write(stream, next, Valid ? original : other.original);
                    if (exists)
                        Replace(temporary);
                    else File.Move(temporary, path);
                }
                catch
                {
                    // Only clean our unpublished scratch file. Leave the original error intact.
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    throw;
                }
            }

            /// <summary>Replaces existing state and retains a damaged predecessor for inspection.</summary>
            private void Replace(string temporary)
            {
                // Windows can briefly refuse removal of the old destination (ERROR_UNABLE_TO_REMOVE_REPLACED).
                // Keep the lease and the same flushed reservation. Never retry an uncertain rename or a damaged backup.
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        File.Replace(temporary, path, Damaged ? Path.ChangeExtension(temporary, ".damaged") : null);
                        return;
                    }
                    catch (IOException error) when (!Damaged && attempt < 2 &&
                        (error.HResult & 0xffff) == 1175 && File.Exists(temporary))
                    {
                        System.Threading.Thread.Sleep(attempt == 0 ? 10 : 30);
                    }
                }
            }

            /// <summary>Charges the serialized state to the write budget and flushes it to disk.</summary>
            private static void Write(FileStream stream, long next, JsonElement source)
            {
                using var content = new MemoryStream();
                using (var writer = new Utf8JsonWriter(content))
                {
                    writer.WriteStartObject();
                    if (source.ValueKind == JsonValueKind.Object)
                    {
                        // A missing or damaged copy inherits compatible additions from the surviving one.
                        foreach (var property in source.EnumerateObject())
                            if (property.Name != "last_session_number") property.WriteTo(writer);
                    }
                    else writer.WriteString("schema_version", "1.0");
                    writer.WriteNumber("last_session_number", next);
                    writer.WriteEndObject();
                }
                WriteBudget.ChargeState(checked((int)content.Length));
                content.WriteTo(stream);
                stream.Flush(true);
            }
        }
    }
}
