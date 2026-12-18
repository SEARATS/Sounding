// Sounding · Final publication
//
// Purpose
//   Publish one frozen recording as a directory or archive.
// Responsibilities
//   Plan paths, serialize the original files and their digests, and move the
//   completed stage into place. Share the publication slot with checkpoints.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Sounding
{
    // The main thread lends the capture. Only the worker returns it once submission succeeds.
    internal sealed class CaptureWriter
    {
        private readonly PublicationFiles files;
        private readonly Func<WaitCallback, bool> enqueue;
        private static int busy;
        /// <summary>Returns true only when this caller acquires the shared checkpoint and export slot.</summary>
        internal static bool TryReserve() => Interlocked.CompareExchange(ref busy, 1, 0) == 0;
        /// <summary>Releases the shared slot after a final or checkpoint attempt.</summary>
        internal static void ReleaseSlot() => Volatile.Write(ref busy, 0);

        // A full volume can fail the original write, ZIP finalization, and cleanup.
        // Keep all errors on the task while diagnosing the first failure.
        /// <summary>Finds the first cause for storage diagnostics when several publication steps fail.</summary>
        internal static Exception PrimaryFailure(Exception error)
        {
            while (error is AggregateException aggregate && aggregate.InnerExceptions.Count != 0)
                error = aggregate.InnerExceptions[0];
            return error.GetBaseException();
        }

        /// <summary>Uses the filesystem and thread pool unless the caller supplies fixture implementations.</summary>
        internal CaptureWriter(PublicationFiles? files = null, Func<WaitCallback, bool>? enqueue = null)
        {
            this.files = files ?? new PublicationFiles();
            this.enqueue = enqueue ?? ThreadPool.QueueUserWorkItem;
        }

        /// <summary>Lends the named frozen capture to a worker and completes with the published path.</summary>
        /// <param name="session">Session that still owns the frozen measurements.</param>
        /// <param name="id">Capture GUID expected by the caller.</param>
        /// <param name="bepInExRoot">Absolute BepInEx directory for the fallback layout.</param>
        /// <param name="scenario">Fallback scenario label when the recording has none.</param>
        /// <param name="selectedFrame">Retained frame number to reopen, or null for no selection.</param>
        /// <param name="cancellation">Checked once by the worker before it starts the export.</param>
        /// <param name="controller">Owning controller GUID, or null for manual ownership.</param>
        /// <returns>A task that yields the published directory or ZIP path after the writer returns its lease.</returns>
        /// <exception cref="InvalidOperationException">The slot is busy, the capture is unavailable, or the controller differs from the owner.</exception>
        /// <remarks>
        /// Stopping the wait leaves the worker in control of the lease. Once publication starts, cancellation
        /// cannot roll it back. Check the task result before retrying. An annotation save can fail separately
        /// after the recording becomes visible.
        /// </remarks>
        internal Task<string> ExportAsync(CaptureSession session, Guid id, string bepInExRoot, string scenario,
            long? selectedFrame = null, CancellationToken cancellation = default, Guid? controller = null)
        {
            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!TryReserve())
                throw new InvalidOperationException("A capture writer is already active.");

            CaptureExport? lease = null;
            try
            {
                lease = session.BeginExport(id, controller) ?? throw new InvalidOperationException("Export needs the named frozen capture.");
                if (!enqueue(Write)) throw new InvalidOperationException("The capture writer could not be queued.");
                return completion.Task;
            }
            catch (Exception error)
            {
                if (lease != null) Failed(lease.Data, error);
                Release();
                throw;
            }

            void Failed(FrozenCapture capture, Exception error)
            {
                if (capture.PublishedPath != null) return;
                var cause = PrimaryFailure(error);
                capture.ExportError = SessionAllocationException.StorageReason(cause);
                capture.ExportNative = cause.HResult;
                if (capture.Checkpoints?.LastCompleted != null)
                {
                    session.Outcomes.Record(capture, "completed");
                    capture.FailureEvidence = session.Outcomes.Latest;
                }
            }

            void Release()
            {
                lease?.Dispose();
                ReleaseSlot();
            }

            void Write(object? state)
            {
                string? result = null;
                Exception? failure = null;
                try
                {
                    // The queued worker checks cancellation once before it takes the publication path.
                    if (!cancellation.IsCancellationRequested)
                    {
                        var data = lease!.Data;
                        result = Publish(data, bepInExRoot, data.Scenario ?? scenario, selectedFrame);
                        data.PublishedPath = result;
                        data.ExportError = null;
                        data.ExportNative = null;
                        data.Annotations.TrySave(result);
                    }
                }
                catch (Exception error)
                {
                    failure = error;
                    Failed(lease!.Data, error);
                }
                finally { Release(); }

                if (failure != null) completion.SetException(failure);
                else if (result == null) completion.SetCanceled();
                else completion.SetResult(result);
            }
        }

        /// <summary>Stages the recording beside its destination and checks for conflicts again before renaming it.</summary>
        private string Publish(FrozenCapture capture, string root, string scenario, long? selectedFrame)
        {
            if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("Use an absolute BepInEx root.", nameof(root));
            var last = capture.LastSegment;
            string parent = capture.Destination?.SessionDirectory ??
                Path.Combine(root, "PerformanceAnalyzer", "Captures", last.SessionId.ToString("N"));
            var manifest = CaptureManifest.Create(capture, scenario, selectedFrame);
            string stamp = CaptureDirectory.Timestamp(capture.Timebase.UtcAnchor, manifest.StartUs);
            bool compressed = capture.Format == CaptureFormat.Compressed;
            string plain = capture.Destination?.FinalPath ?? Path.Combine(parent, stamp + "_" + manifest.CaptureId);
            string archive = plain + ".zip";
            string final = compressed ? archive : plain;
            string legacy = Path.Combine(parent, manifest.CaptureId);
            string partial = Path.Combine(parent, Guid.NewGuid().ToString("N").Substring(0, 16) +
                (compressed ? PublicationFiles.ZipStage : ".partial"));
            // The equivalent extracted path must fit even when writing a ZIP.
            if (Path.Combine(plain, "capabilities.json").Length > 240 ||
                (compressed ? partial : Path.Combine(partial, "capabilities.json")).Length > 240)
                throw new CheckpointPathException();
            if (capture.Destination != null) capture.Destination.EnsureSessionDirectory();
            else
            {
                // Offline recordings can lack a numbered destination. Keep their existing layout.
                foreach (string part in root.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                    if (Encoding.UTF8.GetByteCount(part) > 255) throw new CheckpointPathException();
                string folder = root;
                foreach (string name in new[] { "PerformanceAnalyzer", "Captures", last.SessionId.ToString("N") })
                {
                    folder = Path.Combine(folder, name);
                    if ((Directory.CreateDirectory(folder).Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Check linked recording directories.");
                }
            }
            // Reject an existing copy in any supported layout before staging and before the move.
            void RequireVacant()
            {
                if (Directory.Exists(plain) || File.Exists(plain) || Directory.Exists(archive) || File.Exists(archive) ||
                    Directory.Exists(legacy) || File.Exists(legacy))
                    throw new IOException("This capture name is already published. The original was left intact.");
            }

            RequireVacant();
            if (Directory.Exists(partial) || File.Exists(partial)) throw new IOException("Capture staging collision.");
            // A collision belongs to another writer. Only clean up after opening the new
            // ZIP exclusively or checking that the staging directory is empty.
            Stream? zip = null;
            if (compressed) zip = files.Create(partial);
            else
            {
                var stage = Directory.CreateDirectory(partial);
                if ((stage.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Check linked staging directories.");
                using var entries = stage.EnumerateFileSystemInfos().GetEnumerator();
                if (entries.MoveNext()) throw new IOException("Capture staging directory is occupied.");
            }
            try
            {
                void Serialize(Action<string, Action<Stream>> save) => FinalFormat.Write(capture, manifest, save);
                if (zip != null)
                    PublicationFiles.WriteAndClose(zip, () => FinalIntegrity.WriteZip(zip, Path.GetFileName(plain), Serialize));
                else FinalIntegrity.Write(partial, files, Serialize);
                RequireVacant();
                files.Publish(partial, final);
                return final;
            }
            catch (Exception writeError)
            {
                try { files.Cleanup(partial); }
                catch (Exception cleanupError)
                {
                    throw new AggregateException("Capture publication and staging cleanup failed.", writeError, cleanupError);
                }
                throw;
            }
        }
    }

    internal class PublicationFiles
    {
        internal const string ZipStage = ".zip.partial";

        /// <summary>Opens a new output for exclusive writing and fails if the path already exists.</summary>
        internal virtual Stream Create(string path) => new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        /// <summary>Moves a closed stage into place using its directory or ZIP representation.</summary>
        internal virtual void Publish(string partial, string final)
        {
            if (partial.EndsWith(ZipStage, StringComparison.Ordinal)) File.Move(partial, final);
            else Directory.Move(partial, final);
        }

        /// <summary>Removes a failed ZIP stage or a directory stage and its partial contents.</summary>
        internal virtual void Cleanup(string partial)
        {
            if (partial.EndsWith(ZipStage, StringComparison.Ordinal)) File.Delete(partial);
            else Directory.Delete(partial, true);
        }

        /// <summary>Closes the output on either path and retains both failures if writing and closing fail.</summary>
        internal static void WriteAndClose(IDisposable resource, Action write)
        {
            try { write(); }
            catch (Exception writeError)
            {
                try { resource.Dispose(); }
                catch (Exception closeError) { throw new AggregateException(writeError, closeError); }
                throw;
            }
            resource.Dispose();
        }
    }
}
