using System;
using System.IO;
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

        internal CaptureWriter(PublicationFiles? files = null, Func<WaitCallback, bool>? enqueue = null)
        {
            this.files = files ?? new PublicationFiles();
            this.enqueue = enqueue ?? ThreadPool.QueueUserWorkItem;
        }

        internal Task<string> ExportAsync(CaptureSession session, Guid id, string bepInExRoot, string scenario,
            long? selectedFrame = null, CancellationToken cancellation = default)
        {
            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
                throw new InvalidOperationException("A capture writer is already active.");

            CaptureExport? lease = null;
            try
            {
                lease = session.BeginExport(id) ?? throw new InvalidOperationException("Export needs the named frozen capture.");
                if (!enqueue(Write)) throw new InvalidOperationException("The capture writer could not be queued.");
                return completion.Task;
            }
            catch
            {
                Release();
                throw;
            }

            void Release()
            {
                lease?.Dispose();
                Volatile.Write(ref busy, 0);
            }

            void Write(object? state)
            {
                string? result = null;
                Exception? failure = null;
                try
                {
                    // Once writing starts, abandoning the caller's wait must not release the data.
                    if (!cancellation.IsCancellationRequested)
                        result = Publish(lease!.Data, bepInExRoot, scenario, selectedFrame);
                }
                catch (Exception error) { failure = error; }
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
            string parent = Path.Combine(root, "PerformanceAnalyzer", "Captures", last.SessionId.ToString("N"));
            string final = Path.Combine(parent, last.CaptureId.ToString("N"));
            if (Directory.Exists(final) || File.Exists(final))
                throw new IOException("This capture name is already published. The original was left intact.");

            var manifest = CaptureManifest.Create(capture, scenario, selectedFrame);
            string partial = final + "." + Guid.NewGuid().ToString("N") + ".partial";
            Directory.CreateDirectory(partial);
            try
            {
                CaptureTables.Write(capture, manifest, (name, write) => Save(Path.Combine(partial, name), write));
                Save(Path.Combine(partial, "manifest.json"), manifest.Write);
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

        private void Save(string path, Action<Stream> write)
        {
            var stream = files.Create(path);
            try
            {
                write(stream);
                stream.Flush();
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

    internal class PublicationFiles
    {
        internal virtual Stream Create(string path) => new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        internal virtual void Publish(string partial, string final) => Directory.Move(partial, final);
        internal virtual void Cleanup(string partial) => Directory.Delete(partial, true);
    }
}
