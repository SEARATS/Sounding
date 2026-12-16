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

        internal OutcomeWarning(string reference, Exception error)
        {
            Reference = reference;
            Reason = SessionAllocationException.StorageReason(error);
            Native = error.HResult;
        }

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
            json.WriteStartObject("native");
            json.WriteNumber("hresult", Native);
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
        }
    }

    // Serialize the small supplementary records in transition order. No history,
    // Unity objects, or measurement buffers are lent to this worker.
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

        internal void Record(FrozenCapture capture, string outcome)
        {
            var destination = capture.Destination;
            if (destination == null) return;
            string publication = capture.PublishedPath != null ? "published" :
                capture.ExportError != null ? "failed" : "unpublished";
            Record(destination, capture.LastSegment, capture.Timebase, capture.StartTicks, capture.CutoffTicks,
                outcome, capture.Checkpoints, publication, capture.ExportError, capture.ExportNative);
        }

        internal void Record(CheckpointDestination destination, CaptureSegment segment, CaptureTimebase clock,
            long start, long cutoff, string outcome, CheckpointSchedule? schedule,
            string publication = "unpublished", string? reason = null, int? native = null)
        {
            long? last = schedule?.LastCompleted;
            // During shutdown a previously sealed checkpoint may still be publishing.
            var pending = schedule?.Pending;
            long? sealedSequence = schedule?.SealedSequence;
            if (last == null && pending == null && publication != "published") return;
            string reference = segment.CaptureRef!;
            lock (gate)
            {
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

        // Only at teardown. A stalled filesystem cannot hold the game open indefinitely.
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
