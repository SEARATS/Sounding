using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Sounding
{
    internal static class CaptureDirectory
    {
        // ISO 8601 basic UTC, at the same precision as the manifest's start_us.
        private const string Format = "yyyyMMdd'T'HHmmss.ffffff'Z'";

        internal static string Timestamp(DateTimeOffset anchor, long startUs) =>
            anchor.AddTicks(checked(startUs * 10)).ToString(Format, CultureInfo.InvariantCulture);

        internal static bool TryParse(string name, out Guid id, out string? timestamp)
        {
            timestamp = null;
            int separator = name.IndexOf('_');
            if (separator < 0) return Guid.TryParseExact(name, "N", out id); // Legacy folder.
            timestamp = name.Substring(0, separator);
            return Guid.TryParseExact(name.Substring(separator + 1), "N", out id) &&
                DateTimeOffset.TryParseExact(timestamp, Format, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out _);
        }
    }

    // The main thread lends the capture. Only the worker returns it once submission succeeds.
    internal sealed class CaptureWriter
    {
        private readonly PublicationFiles files;
        private readonly Func<WaitCallback, bool> enqueue;
        private static int busy;
        internal static bool TryReserve() => Interlocked.CompareExchange(ref busy, 1, 0) == 0;
        internal static void ReleaseSlot() => Volatile.Write(ref busy, 0);

        // A full volume can fail the original write, ZIP finalization, and cleanup.
        // Keep all errors on the task while diagnosing the first failure.
        internal static Exception PrimaryFailure(Exception error)
        {
            while (error is AggregateException aggregate && aggregate.InnerExceptions.Count != 0)
                error = aggregate.InnerExceptions[0];
            return error.GetBaseException();
        }

        internal CaptureWriter(PublicationFiles? files = null, Func<WaitCallback, bool>? enqueue = null)
        {
            this.files = files ?? new PublicationFiles();
            this.enqueue = enqueue ?? ThreadPool.QueueUserWorkItem;
        }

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
                    // Once writing starts, abandoning the caller's wait must not release the data.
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
            void RequireVacant()
            {
                if (Directory.Exists(plain) || File.Exists(plain) || Directory.Exists(archive) || File.Exists(archive) ||
                    Directory.Exists(legacy) || File.Exists(legacy))
                    throw new IOException("This capture name is already published. The original was left intact.");
            }

            RequireVacant();
            if (Directory.Exists(partial) || File.Exists(partial)) throw new IOException("Capture staging collision.");
            // Acquire the stage before entering cleanup. Never remove a competing creator's file.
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

        internal virtual Stream Create(string path) => new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        internal virtual void Publish(string partial, string final)
        {
            if (partial.EndsWith(ZipStage, StringComparison.Ordinal)) File.Move(partial, final);
            else Directory.Move(partial, final);
        }

        internal virtual void Cleanup(string partial)
        {
            if (partial.EndsWith(ZipStage, StringComparison.Ordinal)) File.Delete(partial);
            else Directory.Delete(partial, true);
        }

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
