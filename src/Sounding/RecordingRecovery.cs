using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Sounding
{
    // Read-only. A caller selecting a checkpoint gets its stored cumulative data,
    // even when a later final or an outcome establishes a different end time.
    internal sealed class RecordingRecovery
    {
        private const string Suffix = ".checkpoints";
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        internal CheckpointData? Checkpoint { get; private set; }
        internal CaptureReader? Final { get; private set; }
        internal string Outcome { get; private set; } = "unknown";
        internal string Availability { get; private set; } = "none";
        internal string Publication { get; private set; } = "unknown";
        internal string? Failure { get; private set; }
        internal string? OutcomeProblem { get; private set; }
        internal string? FinalProblem { get; private set; }
        internal string? CheckpointProblem { get; private set; }
        internal long? EndTicks { get; private set; }
        internal long? RecoverableTicks => Checkpoint?.CutoffTicks ?? Final?.Manifest.End;
        internal double? MissingSeconds => EndTicks is long end && RecoverableTicks is long cutoff
            ? (double)(((decimal)end - cutoff) / (Checkpoint?.Frequency ?? Final!.Timebase.Frequency)) : (double?)null;

        private RecordingRecovery() { }

        private static bool Number(string name, out long sequence) =>
            long.TryParse(name, NumberStyles.None, Invariant, out sequence) && sequence > 0 &&
            sequence.ToString("D4", Invariant) == name;

        internal static long[] Sequences(string path)
        {
            var folder = new DirectoryInfo(path);
            if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked checkpoint library.");
            var found = new List<long>();
            foreach (var entry in folder.EnumerateDirectories())
            {
                if (!Number(entry.Name, out long sequence)) continue;
                if (found.Count == 480) throw new InvalidDataException("Too many checkpoint sequences.");
                found.Add(sequence);
            }
            found.Sort();
            return found.ToArray();
        }

        // A numbered directory copied out of a session remains independently usable.
        internal static RecordingRecovery Open(string path)
        {
            var folder = new DirectoryInfo(path);
            if (Number(folder.Name, out _))
            {
                var checkpoint = CheckpointReader.Open(folder.FullName);
                if (folder.Parent?.Name != checkpoint.CaptureRef + Suffix)
                {
                    if (folder.Parent?.Name.EndsWith(Suffix, StringComparison.Ordinal) == true)
                        throw new InvalidDataException("Checkpoint reference mismatch.");
                    return new RecordingRecovery { Checkpoint = checkpoint, Availability = "checkpoint-only" };
                }
                return Inspect(folder.Parent.Parent!.FullName, checkpoint.CaptureRef, checkpoint.SessionId,
                    checkpoint.CaptureId, selected: checkpoint);
            }
            if (folder.Name.EndsWith(Suffix, StringComparison.Ordinal))
            {
                string name = folder.Name.Substring(0, folder.Name.Length - Suffix.Length);
                return Inspect(folder.Parent!.FullName, name, checkpoints: true);
            }
            if (!CheckpointDestination.TryParseFinal(folder.Name, out var reference))
                throw new InvalidDataException("Choose a checkpoint, checkpoint collection, or numbered final directory.");
            if (!folder.Exists) throw new DirectoryNotFoundException();
            return Inspect(folder.Parent!.FullName, reference);
        }

        // An independently observed attempt may have left no files. Never infer a
        // crash from an empty folder, an unfinished stage, or an absent final.
        internal static RecordingRecovery Inspect(string session, string reference, Guid? sessionId = null,
            Guid? captureId = null, bool checkpoints = false, CheckpointData? selected = null)
        {
            if (!CheckpointDestination.TryParseFinal(reference, out var bare) || bare != reference)
                throw new InvalidDataException("Invalid capture reference.");
            var result = new RecordingRecovery { Checkpoint = selected };
            string? final = null, collection = null, outcome = null;
            foreach (var entry in new DirectoryInfo(session).EnumerateFileSystemInfos())
            {
                if (entry.Name == reference + Suffix) collection = entry.FullName;
                else if (entry.Name == reference + ".outcome.json") outcome = entry.FullName;
                else if (CheckpointDestination.TryParseFinal(entry.Name, out var id) && id == reference)
                {
                    if (final != null) throw new InvalidDataException("Conflicting final copies.");
                    final = entry.FullName;
                }
            }

            if (selected == null && collection != null && (checkpoints || final == null))
            {
                try
                {
                    var sequences = Sequences(collection);
                    if (sequences.Length > 0)
                    {
                        string latest = sequences[sequences.Length - 1].ToString("D4", Invariant);
                        result.Checkpoint = CheckpointReader.Open(Path.Combine(collection, latest));
                    }
                }
                catch (Exception error) when (EvidenceError(error))
                {
                    result.Availability = result.CheckpointProblem = Problem(error);
                }
            }

            var cp = result.Checkpoint;
            if (cp != null)
            {
                if (cp.CaptureRef != reference || sessionId.HasValue && cp.SessionId != sessionId ||
                    captureId.HasValue && cp.CaptureId != captureId) throw new InvalidDataException("Checkpoint identity mismatch.");
                sessionId = cp.SessionId;
                captureId = cp.CaptureId;
                result.Availability = "checkpoint-only";
            }

            if (final != null)
            {
                try
                {
                    if ((File.GetAttributes(final) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("Linked final.");
                    var read = CaptureReader.Open(final, distinguishSchema: true);
                    var m = read.Manifest;
                    var sid = Guid.ParseExact(m.SessionId, "N");
                    var cid = Guid.ParseExact(m.CaptureId, "N");
                    if (sid == Guid.Empty || cid == Guid.Empty || m.CaptureRef != reference ||
                        m.SessionRef != reference.Substring(0, reference.LastIndexOf("-C", StringComparison.Ordinal)) ||
                        sessionId.HasValue && sid != sessionId || captureId.HasValue && cid != captureId ||
                        cp != null && (m.Start != cp.StartTicks || m.End < cp.CutoffTicks || m.Frequency != cp.Frequency ||
                            m.Origin != cp.Manifest.GetProperty("origin_ticks").GetInt64() ||
                            read.Timebase.UtcAnchor != cp.Manifest.GetProperty("utc_anchor").GetDateTimeOffset()))
                        throw new InvalidDataException("Final identity or clock mismatch.");
                    sessionId = sid;
                    captureId = cid;
                    result.Final = read;
                    result.Availability = "final";
                    result.Outcome = "completed";
                    result.Publication = "published";
                    result.EndTicks = m.End;
                }
                catch (Exception error) when (EvidenceError(error))
                {
                    // Never silently claim that a checkpoint is the requested final.
                    result.Availability = result.FinalProblem = Problem(error);
                }
            }

            if (outcome != null && sessionId.HasValue && captureId.HasValue)
            {
                try
                {
                    var evidence = RecordingOutcome.Read(outcome);
                    if (evidence.SessionId != sessionId || evidence.CaptureId != captureId || evidence.CaptureRef != reference ||
                        cp != null && (evidence.StartTicks != cp.StartTicks || evidence.Frequency != cp.Frequency ||
                            evidence.OriginTicks != cp.Manifest.GetProperty("origin_ticks").GetInt64() ||
                            evidence.UtcAnchor != cp.Manifest.GetProperty("utc_anchor").GetDateTimeOffset() ||
                            evidence.CutoffTicks < cp.CutoffTicks || !evidence.LastCheckpoint.HasValue || evidence.LastCheckpoint < cp.Sequence))
                        throw new InvalidDataException("Outcome identity or clock mismatch.");
                    var manifest = result.Final?.Manifest;
                    if (manifest != null && (evidence.StartTicks != manifest.Start || evidence.Frequency != manifest.Frequency ||
                        evidence.OriginTicks != manifest.Origin || evidence.UtcAnchor != result.Final!.Timebase.UtcAnchor ||
                        evidence.CutoffTicks != manifest.End))
                        throw new InvalidDataException("Outcome and final clocks differ.");
                    if (manifest == null || evidence.Outcome == "discarded")
                    {
                        result.Outcome = evidence.Outcome;
                        result.EndTicks = evidence.CutoffTicks;
                        if (manifest == null)
                        {
                            result.Publication = evidence.Publication;
                            result.Failure = evidence.Reason;
                        }
                    }
                }
                catch (Exception error) when (EvidenceError(error)) { result.OutcomeProblem = Problem(error); }
            }
            return result;
        }

        private static bool EvidenceError(Exception error) => error is IOException || error is InvalidDataException ||
            error is UnauthorizedAccessException || error is NotSupportedException || error is FormatException;
        private static string Problem(Exception error) => error is NotSupportedException ? "incompatible" : "damaged";
    }
}
