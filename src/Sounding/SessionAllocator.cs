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
    internal sealed partial class SessionAllocator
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
                long next = ReadEvidence(data, out var primary, out var backup, out var warning);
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

        private sealed partial class StateFile
        {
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
