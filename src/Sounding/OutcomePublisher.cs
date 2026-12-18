// -----------------------------------------------------------------------------
// Sounding
// Recording outcome publication
// -----------------------------------------------------------------------------
//
// Purpose
//   Keep the latest qualifying terminal and final publication evidence for a capture.
//
// Responsibilities
//   - Write or replace supplementary outcome files in transition order.
//   - Surface storage failures as warnings while preserving the recorder result.
//
// Threading and performance
//   Allow four outstanding writes, including the active write. The worker receives
//   identities, clocks, and publication state without borrowing live measurements
//   or Unity objects.
//
// -----------------------------------------------------------------------------

using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace Sounding
{
    internal sealed class OutcomeWarning
    {
        internal const string Message = "Recording history may be incomplete or outdated.";
        internal readonly string Reason;
        internal readonly int Native;
        internal readonly string Reference;

        /// <summary>Captures the stable storage reason and native error associated with a capture reference.</summary>
        internal OutcomeWarning(string reference, Exception error)
        {
            Reference = reference;
            Reason = SessionAllocationException.StorageReason(error);
            Native = error.HResult;
        }

        /// <summary>Writes the command warning independently of the command's own result.</summary>
        internal void Write(Utf8JsonWriter json)
        {
            json.WriteStartObject();
            json.WriteString("code", "outcome_write_failed");
            json.WriteString("source", "recorder");
            json.WriteString("message", Message);
            json.WriteString("guidance", "Check write access to the session folder. Preserve the original recording.");
            json.WriteStartObject("details");
            json.WriteString("capture_ref", Reference);
            json.WriteString("reason_code", Reason);
            ControlReply.WriteNative(json, Native);
            json.WriteEndObject();
            json.WriteEndObject();
        }
    }

    internal sealed class OutcomePublisher
    {
        private readonly object gate = new object();
        private int queued;
        private Task<OutcomeWarning?>? tail;
        private Task<OutcomeWarning?>? observed;
        private Guid lastId;
        private string? lastOutcome, lastPublication, lastReason;
        private int? lastNative;
        private volatile Task<OutcomeWarning?>? latest;
        internal Task<OutcomeWarning?>? Latest => latest;
        internal OutcomeWarning? Warning { get; private set; }

        /// <summary>Queues an outcome using the frozen recording's current export state when it has a destination.</summary>
        internal void Record(FrozenCapture capture, string outcome)
        {
            var destination = capture.Destination;
            if (destination == null) return;
            string publication = capture.PublishedPath != null ? "published" :
                capture.ExportError != null ? "failed" : "unpublished";
            Record(destination, capture.LastSegment, capture.Timebase, capture.StartTicks, capture.CutoffTicks,
                outcome, capture.Checkpoints, publication, capture.ExportError, capture.ExportNative);
        }

        /// <summary>Queues history for a completed or pending checkpoint or a published final.
        /// The worker records a pending sequence only after its write succeeds.</summary>
        internal void Record(CheckpointDestination destination, CaptureSegment segment, CaptureTimebase clock,
            long start, long cutoff, string outcome, CheckpointSchedule? schedule,
            string publication = "unpublished", string? reason = null, int? native = null)
        {
            long? last = schedule?.LastCompleted;
            // Shutdown can overlap a sealed checkpoint write. Its sequence becomes
            // outcome evidence only after publication succeeds.
            var pending = schedule?.Pending;
            long? sealedSequence = schedule?.SealedSequence;
            if (last == null && pending == null && publication != "published") return;
            string reference = segment.CaptureRef!;
            lock (gate)
            {
                // Consecutive repeats carry the same history state, including export failures.
                if (segment.CaptureId == lastId && outcome == lastOutcome && publication == lastPublication &&
                    reason == lastReason && native == lastNative) return;
                lastId = segment.CaptureId;
                lastOutcome = outcome;
                lastPublication = publication;
                lastReason = reason;
                lastNative = native;
                if (queued >= 4)
                {
                    latest = Task.FromResult<OutcomeWarning?>(new OutcomeWarning(reference,
                        new IOException("Outcome publisher is busy.")));
                    return;
                }

                var previous = tail;
                queued++;
                try
                {
                    latest = tail = Task.Run(async () =>
                    {
                        try
                        {
                            if (previous != null) await previous.ConfigureAwait(false);
                            if (pending != null)
                            {
                                try { await pending.ConfigureAwait(false); last = sealedSequence; }
                                catch (Exception) { if (last == null) return null; }
                            }
                            var record = new RecordingOutcome(segment.SessionId, segment.CaptureId,
                                reference.Substring(0, reference.LastIndexOf("-C", StringComparison.Ordinal)),
                                reference, outcome, start, cutoff, clock.Frequency, clock.UtcAnchor,
                                last, publication, reason, native, clock.OriginTicks);
                            record.Publish(destination.SessionDirectory);
                            return (OutcomeWarning?)null;
                        }
                        catch (Exception error) { return new OutcomeWarning(reference, error.GetBaseException()); }
                        finally { lock (gate) queued--; }
                    });
                }
                catch (Exception error)
                {
                    queued--;
                    latest = Task.FromResult<OutcomeWarning?>(new OutcomeWarning(reference, error));
                }
            }
        }

        /// <summary>Observes the newest result if it has finished and logs changes in warning reason.</summary>
        internal void Observe(Action<string>? warn)
        {
            var current = latest;
            if (current == observed || current?.IsCompleted != true) return;
            observed = current;
            var previous = Warning;
            Warning = current.GetAwaiter().GetResult();
            if (Warning != null && Warning.Reason != previous?.Reason)
                warn?.Invoke($"outcome_write_failed for {Warning.Reference} ({Warning.Reason}, 0x{Warning.Native:X8}). " +
                    OutcomeWarning.Message);
        }

        /// <summary>At teardown, waits up to one second for the queued writes and reports pending work.</summary>
        internal void Close(Action<string>? warn)
        {
            Task? final;
            lock (gate) final = tail;
            if (final != null && !final.Wait(1000))
                warn?.Invoke("Outcome publication still pending at shutdown. " + OutcomeWarning.Message);
            Observe(warn);
        }
    }
}
