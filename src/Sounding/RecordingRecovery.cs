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
        internal string? FinalPath { get; private set; }
        internal string? AlternativePath { get; private set; }
        internal string? CheckpointProblem { get; private set; }
        internal long? EndTicks { get; private set; }
        internal long? RecoverableTicks => Checkpoint?.CutoffTicks ?? Final?.Manifest.End;
        internal double? MissingSeconds => EndTicks is long end && RecoverableTicks is long cutoff
            ? (double)(((decimal)end - cutoff) / (Checkpoint?.Frequency ?? Final!.Timebase.Frequency)) : (double?)null;

        private bool interruptedAtCheckpoint;

        // An explicit checkpoint selection always describes measurements at that cutoff.
        // A later final has its own phase list, and cannot supply missing checkpoint samples.
        internal string PhaseStatus(int index)
        {
            var phases = Checkpoint?.Phases ?? Final?.Phases;
            if (phases == null || index < 0 || index >= phases.Count) return "Incomplete";
            var state = phases[index].State;
            return state == PhaseState.Active && interruptedAtCheckpoint ? "Interrupted" : state.ToString();
        }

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
                string collection = folder.Name.Substring(0, folder.Name.Length - Suffix.Length);
                return Inspect(folder.Parent!.FullName, collection, checkpoints: true);
            }
            // Explicit selection pins this source even when sibling copies disagree.
            string name = IsZip(folder.Name) ? Path.GetFileNameWithoutExtension(folder.Name) : folder.Name;
            bool numbered = CheckpointDestination.TryParseFinal(name, out var reference);
            if (!numbered && !CaptureDirectory.TryParse(name, out _, out _))
                throw new InvalidDataException("Choose a checkpoint, checkpoint collection, final ZIP, or final directory.");
            var result = new RecordingRecovery();
            result.ReadFinal(folder.FullName, numbered ? reference : null, null, null);
            if (result.Final != null && numbered)
            {
                var m = result.Final.Manifest;
                result.ApplyOutcome(folder.Parent!.FullName, reference, Guid.ParseExact(m.SessionId, "N"), Guid.ParseExact(m.CaptureId, "N"));
            }
            else if (result.Final == null && IsZip(folder.Name))
            {
                try
                {
                    var rows = RecordingLibrary.List(folder.Parent!.FullName, numbered ? reference : null);
                    var entry = rows.FirstOrDefault(row => row.Paths.Contains(folder.FullName, StringComparer.Ordinal));
                    if (entry != null) result.OfferDirectory(entry);
                }
                catch (Exception error) when (EvidenceError(error)) { /* Keep the original ZIP failure. */ }
            }
            return result;
        }

        // An independently observed attempt may have left no files. Never infer a
        // crash from an empty folder, an unfinished stage, or an absent final.
        internal static RecordingRecovery Inspect(string session, string reference, Guid? sessionId = null,
            Guid? captureId = null, bool checkpoints = false, CheckpointData? selected = null)
        {
            if (!CheckpointDestination.TryParseFinal(reference, out var bare) || bare != reference)
                throw new InvalidDataException("Invalid capture reference.");
            var result = new RecordingRecovery { Checkpoint = selected };
            var rows = RecordingLibrary.List(session, reference);
            string collection = Path.Combine(session, reference + Suffix);

            if (selected == null && Directory.Exists(collection) && (checkpoints || rows.Length == 0))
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

            if (rows.Length != 0)
            {
                var matching = rows.Where(row => (!sessionId.HasValue || row.SessionId == sessionId) &&
                    (!captureId.HasValue || row.CaptureId == captureId)).ToArray();
                if (matching.Length > 1)
                    throw new InvalidDataException("Ambiguous capture reference. Choose a GUID or an explicit path.");
                var row = matching.SingleOrDefault() ?? (rows.Length == 1 && !rows[0].SessionId.HasValue ? rows[0] : null);
                if (row == null || row.Problem == "conflict")
                {
                    result.FinalProblem = "conflict";
                    result.Availability = "damaged";
                }
                else
                {
                    result.ReadFinal(row.Paths[0], reference, sessionId ?? row.SessionId, captureId ?? row.CaptureId);
                    if (result.Final == null && IsZip(row.Paths[0])) result.OfferDirectory(row);
                    if (result.Final != null)
                    {
                        sessionId = Guid.ParseExact(result.Final.Manifest.SessionId, "N");
                        captureId = Guid.ParseExact(result.Final.Manifest.CaptureId, "N");
                        result.FinalProblem = row.Problem;
                    }
                }
            }

            if (sessionId.HasValue && captureId.HasValue)
                result.ApplyOutcome(session, reference, sessionId.Value, captureId.Value);
            return result;
        }

        private static bool IsZip(string path) => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        private CaptureReader ValidateFinal(string path, string? reference, Guid? sessionId, Guid? captureId)
        {
            var read = CaptureReader.Open(path, distinguishSchema: true);
            var m = read.Manifest;
            var sid = Guid.ParseExact(m.SessionId, "N");
            var cid = Guid.ParseExact(m.CaptureId, "N");
            var cp = Checkpoint;
            if (sid == Guid.Empty || cid == Guid.Empty || sessionId.HasValue && sid != sessionId ||
                captureId.HasValue && cid != captureId || reference != null && (m.CaptureRef != reference ||
                    m.SessionRef != reference.Substring(0, reference.LastIndexOf("-C", StringComparison.Ordinal))) ||
                cp != null && (m.Start != cp.StartTicks || m.End < cp.CutoffTicks || m.Frequency != cp.Frequency ||
                    m.Origin != cp.Manifest.GetProperty("origin_ticks").GetInt64() ||
                    read.Timebase.UtcAnchor != cp.Manifest.GetProperty("utc_anchor").GetDateTimeOffset()))
                throw new InvalidDataException("Final identity or clock mismatch.");
            if (cp != null) PhaseValidation.Compare(cp, read);
            return read;
        }

        private void ReadFinal(string path, string? reference, Guid? sessionId, Guid? captureId)
        {
            FinalPath = path;
            try
            {
                Final = ValidateFinal(path, reference, sessionId, captureId);
                Availability = "final";
                Outcome = "completed";
                Publication = "published";
                EndTicks = Final.Manifest.End;
            }
            catch (Exception error) when (EvidenceError(error))
            {
                // Never silently substitute a directory or checkpoint for a damaged ZIP.
                Availability = FinalProblem = Problem(error);
            }
        }

        private void OfferDirectory(RecordingEntry entry)
        {
            foreach (string candidate in entry.Paths)
            {
                if (IsZip(candidate)) continue;
                try
                {
                    ValidateFinal(candidate, entry.CaptureRef, entry.SessionId, entry.CaptureId);
                    AlternativePath = candidate;
                    return;
                }
                catch (Exception error) when (EvidenceError(error)) { /* Only offer a verified directory. */ }
            }
        }

        private void ApplyOutcome(string session, string reference, Guid sessionId, Guid captureId)
        {
            string outcome = Path.Combine(session, reference + ".outcome.json");
            if (!File.Exists(outcome)) return;
            var cp = Checkpoint;
            try
            {
                var evidence = RecordingOutcome.Read(outcome);
                if (evidence.SessionId != sessionId || evidence.CaptureId != captureId || evidence.CaptureRef != reference ||
                    cp != null && (evidence.StartTicks != cp.StartTicks || evidence.Frequency != cp.Frequency ||
                        evidence.OriginTicks != cp.Manifest.GetProperty("origin_ticks").GetInt64() ||
                        evidence.UtcAnchor != cp.Manifest.GetProperty("utc_anchor").GetDateTimeOffset() ||
                        evidence.CutoffTicks < cp.CutoffTicks || !evidence.LastCheckpoint.HasValue || evidence.LastCheckpoint < cp.Sequence))
                    throw new InvalidDataException("Outcome identity or clock mismatch.");
                var manifest = Final?.Manifest;
                if (manifest != null && (evidence.StartTicks != manifest.Start || evidence.Frequency != manifest.Frequency ||
                    evidence.OriginTicks != manifest.Origin || evidence.UtcAnchor != Final!.Timebase.UtcAnchor ||
                    evidence.CutoffTicks != manifest.End))
                    throw new InvalidDataException("Outcome and final clocks differ.");
                if (manifest == null || evidence.Outcome == "discarded")
                {
                    Outcome = evidence.Outcome;
                    EndTicks = evidence.CutoffTicks;
                    if (manifest == null)
                    {
                        interruptedAtCheckpoint = Outcome == "interrupted" && cp != null &&
                            evidence.LastCheckpoint == cp.Sequence &&
                            !Sequences(Path.Combine(session, reference + Suffix)).Any(number => number > cp.Sequence);
                        Publication = evidence.Publication;
                        Failure = evidence.Reason;
                    }
                }
            }
            catch (Exception error) when (EvidenceError(error)) { OutcomeProblem = Problem(error); }
        }

        private static bool EvidenceError(Exception error) => error is IOException || error is InvalidDataException ||
            error is UnauthorizedAccessException || error is NotSupportedException || error is FormatException;
        private static string Problem(Exception error) => error is NotSupportedException ? "incompatible" : "damaged";
    }
}
