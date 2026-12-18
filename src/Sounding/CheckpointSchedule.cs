// -----------------------------------------------------------------------------
// Sounding
// Checkpoint schedule
// -----------------------------------------------------------------------------
//
// Purpose
//   Attempt periodic saves while sampling continues on the game thread.
//
// Responsibilities
//   - Validate settings, anchor deadlines to capture start, and limit successful saves.
//   - Account for skipped intervals, write failures, and completed saves.
//
// Threading and performance
//   The worker publishes sealed data and releases the shared writer slot on exit.
//   The game thread keeps the schedule busy until it observes the finished task.
//
// -----------------------------------------------------------------------------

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

        /// <summary>Requires at least 30 whole seconds between deadlines and a limit of 1 to 480 successful saves.</summary>
        internal CheckpointOptions(long intervalSeconds, int limit = 30)
        {
            if (intervalSeconds < 30 || limit < 1 || limit > 480) throw new ArgumentOutOfRangeException(nameof(intervalSeconds), Guidance);
            Interval = intervalSeconds;
            Limit = limit;
        }

        /// <summary>Parses the optional interval and limit, leaving checkpoints disabled when both are absent.</summary>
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

        /// <summary>Checks that the interval and first deadline can be represented in capture ticks.</summary>
        internal bool Fits(long start, long frequency) =>
            Interval <= long.MaxValue / frequency && start <= long.MaxValue - Interval * frequency;
    }

    internal sealed class CheckpointSchedule
    {
        private readonly long start, period;
        private readonly Action<string>? warn;
        private readonly PublicationFiles files;
        private readonly Func<Func<string>, Task<string>> submit;
        private Task<string>? pending;
        internal readonly WriteBudget.CheckpointPacing Pacing = new WriteBudget.CheckpointPacing();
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

        /// <summary>Anchors the schedule to the capture start and sets up deferred publication.</summary>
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

        /// <summary>Accounts for a finished write and frees the schedule to attempt another save.</summary>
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

        /// <summary>Counts the failed attempt and warns when the reported storage reason changes.</summary>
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

        /// <summary>Counts missed deadlines as skips. Attempts the latest only if the description is valid and the writer is free.</summary>
        internal void Update(CaptureSession session, long now)
        {
            if (AtLimit || now < start) return;
            // Unsigned subtraction spans negative and positive ticks. Use the original
            // start so a late update leaves later deadlines on the same schedule.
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

        /// <summary>Snapshots the current cutoff and hands publication the reserved writer slot.</summary>
        private void Seal(CaptureSession session, long now, long due)
        {
            try
            {
                SealedSequence = due;
                long scheduled = unchecked(start + due * period);
                var destination = session.LockDestination()!;
                var snapshot = new CheckpointSnapshot(session, due, scheduled, now, Options.Interval,
                    Options.Limit, Completed, Skipped, Failed);
                // Allocate the worker closure only after a due interval gets a slot.
                pending = submit(() =>
                {
                    try { return destination.Publish(due, snapshot.Write, files, Pacing); }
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
