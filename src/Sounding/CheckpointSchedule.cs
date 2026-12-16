using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace Sounding
{
    internal readonly struct CheckpointOptions
    {
        internal readonly long Interval;
        internal readonly int Limit;
        internal bool Enabled => Interval != 0;
        internal const string Guidance = "Use at least 30 whole seconds and a limit from 1 to 480, or omit both checkpoint settings.";

        internal CheckpointOptions(long intervalSeconds, int limit = 30)
        {
            if (intervalSeconds < 30 || limit < 1 || limit > 480) throw new ArgumentOutOfRangeException(nameof(intervalSeconds), Guidance);
            Interval = intervalSeconds;
            Limit = limit;
        }

        internal static bool TryParse(string? interval, string? count, out CheckpointOptions options)
        {
            options = default;
            if (interval == null) return count == null;
            int limit = 30;
            if (!long.TryParse(interval, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds) ||
                seconds < 30 || (count != null && !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out limit)) ||
                limit < 1 || limit > 480) return false;
            options = new CheckpointOptions(seconds, limit);
            return true;
        }

        internal bool Fits(long start, long frequency) =>
            Interval <= long.MaxValue / frequency && start <= long.MaxValue - Interval * frequency;
    }

    // The game thread owns the schedule. Only a sealed snapshot and immutable destination
    // cross the worker boundary. An outstanding task owns the sole publication slot.
    internal sealed class CheckpointSchedule
    {
        private readonly long start, period;
        private readonly Action<string>? warn;
        private readonly PublicationFiles files;
        private readonly Func<Func<string>, Task<string>> submit;
        private Task<string>? pending;
        private long last;
        internal long? LastCompleted { get; private set; }
        internal long SealedSequence { get; private set; }
        internal Task<string>? Pending => pending;
        internal readonly CheckpointOptions Options;
        internal bool Busy => pending != null;
        internal int Completed { get; private set; }
        internal long Skipped { get; private set; }
        internal long Failed { get; private set; }
        internal string? Error { get; private set; }
        internal int? NativeError { get; private set; }
        internal bool AtLimit => Completed == Options.Limit;
        internal long Version { get; private set; }
        internal long? NextTicks => AtLimit || (decimal)start + ((decimal)last + 1) * period > long.MaxValue
            ? (long?)null : (long)((decimal)start + ((decimal)last + 1) * period);

        internal CheckpointSchedule(long start, long frequency, CheckpointOptions options, Action<string>? warn,
            PublicationFiles? files = null, Func<Func<string>, Task<string>>? submit = null)
        {
            this.start = start;
            Options = options;
            period = checked(frequency * options.Interval);
            this.warn = warn;
            this.files = files ?? new PublicationFiles();
            this.submit = submit ?? (work => Task.Run(work));
        }

        internal void Observe()
        {
            if (pending?.IsCompleted != true) return;
            var task = pending;
            pending = null;
            Version++;
            if (task.IsCompletedSuccessfully)
            {
                Completed++;
                LastCompleted = SealedSequence;
            }
            else Fail(task.Exception?.GetBaseException() ?? new IOException());
        }

        private void Fail(Exception error)
        {
            Failed++;
            string reason = error is CheckpointPathException ? "path_budget_exceeded" :
                SessionAllocationException.StorageReason(error);
            NativeError = error.HResult;
            if (Error != reason)
                warn?.Invoke($"Checkpoint {SealedSequence} failed ({reason}). Recording continues while active. Check the capture destination.");
            Error = reason;
        }

        internal void Update(CaptureSession session, long now)
        {
            if (AtLimit || now < start) return;
            // The clock can have a negative origin. Subtract in unsigned space, and
            // never add a period to the previous *observed* time.
            long due = (long)(unchecked((ulong)(now - start)) / (ulong)period);
            if (due <= last) return;
            Skipped += due - last - 1;
            last = due;
            Version++;
            if (Busy || session.DescriptionError != null || !CaptureWriter.TryReserve())
            {
                Skipped++;
                return;
            }
            Seal(session, now, due);
        }

        // Keep the worker closure off the steady per-update path.
        private void Seal(CaptureSession session, long now, long due)
        {
            try
            {
                SealedSequence = due;
                long scheduled = unchecked(start + due * period);
                var destination = session.LockDestination()!;
                var snapshot = new CheckpointSnapshot(session, due, scheduled, now, Options.Interval,
                    Options.Limit, Completed, Skipped, Failed);
                pending = submit(() =>
                {
                    try { return destination.Publish(due, snapshot.Write, files); }
                    finally { CaptureWriter.ReleaseSlot(); }
                });
            }
            catch (Exception error)
            {
                CaptureWriter.ReleaseSlot();
                Fail(error);
            }
        }
    }
}
