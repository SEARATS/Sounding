// -----------------------------------------------------------------------------
// Sounding
// Recording recovery
// -----------------------------------------------------------------------------
//
// Purpose
//   Reopen saved recording evidence without changing it.
//
// Responsibilities
//   - Preserve a selected checkpoint cutoff alongside matching final and outcome evidence.
//   - Surface damaged or conflicting evidence so the caller can choose a source.
//   - Compute missing duration from stored recorder ticks when both endpoints are known.
//
// -----------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Sounding
{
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
        // A cutoff proves how far the saved measurements reach. A final or matching
        // outcome can establish a later end tick.
        internal long? EndTicks { get; private set; }
        // Even when a later final establishes the end, keep the selected checkpoint's
        // cumulative measurements and phase states at their own cutoff.
        internal long? RecoverableTicks => Checkpoint?.CutoffTicks ?? Final?.Manifest.End;
        internal double? MissingSeconds => EndTicks is long end && RecoverableTicks is long cutoff
            ? (double)(((decimal)end - cutoff) / (Checkpoint?.Frequency ?? Final!.Timebase.Frequency)) : (double?)null;

        private bool interruptedAtCheckpoint;

        /// <summary>Reports the phase at the selected cutoff. Only a confirmed interruption at that checkpoint changes Active to Interrupted.</summary>
        internal string PhaseStatus(int index)
        {
            var phases = Checkpoint?.Phases ?? Final?.Phases;
            if (phases == null || index < 0 || index >= phases.Count) return "Incomplete";
            var state = phases[index].State;
            return state == PhaseState.Active && interruptedAtCheckpoint ? "Interrupted" : state.ToString();
        }

        /// <summary>Starts with unknown outcome and publication until the available evidence is read.</summary>
        private RecordingRecovery() { }

        /// <summary>Recognizes canonical positive sequence names, including those longer than four digits.</summary>
        private static bool Number(string name, out long sequence) =>
            long.TryParse(name, NumberStyles.None, Invariant, out sequence) && sequence > 0 &&
            sequence.ToString("D4", Invariant) == name;

        /// <summary>Returns sorted sequence numbers, omitting staging names and rejecting collections with more than 480 numbered directories.</summary>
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

        /// <summary>Reopens saved evidence without writing to the recording or advancing the selected cutoff.</summary>
        /// <param name="path">One numbered checkpoint directory, its collection, or a final ZIP or directory.
        /// A collection selects the highest published sequence, even if reading it fails.</param>
        /// <returns>The available measurements and any separate outcome, final, or checkpoint problems.
        /// Check those problems before relying on the corresponding evidence. An isolated checkpoint
        /// can establish its cutoff without establishing when the recording ended.</returns>
        /// <exception cref="InvalidDataException">The selected input, reference, or identity is invalid or ambiguous.</exception>
        /// <exception cref="NotSupportedException">An explicitly opened checkpoint uses an unsupported schema.</exception>
        /// <exception cref="IOException">The selected source could not be read.</exception>
        /// <exception cref="UnauthorizedAccessException">Access to the selected source was denied.</exception>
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
            // An explicit final path pins the primary source even when sibling copies disagree.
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

        /// <summary>
        /// Resolves final and outcome evidence by reference and any known GUIDs. Without an explicit
        /// selection, attempts the newest checkpoint when requested or when no final candidate exists.
        /// </summary>
        internal static RecordingRecovery Inspect(string session, string reference, Guid? sessionId = null,
            Guid? captureId = null, bool checkpoints = false, CheckpointData? selected = null)
        {
            if (!CheckpointDestination.TryParseFinal(reference, out var bare) || bare != reference)
                throw new InvalidDataException("Invalid capture reference.");
            var result = new RecordingRecovery { Checkpoint = selected };
            var rows = RecordingLibrary.List(session, reference);
            string collection = Path.Combine(session, reference + Suffix);

            // Even a damaged final candidate requires an explicit checkpoint choice.
            // Missing output alone cannot establish a crash.
            if (selected == null && Directory.Exists(collection) && (checkpoints || rows.Length == 0))
            {
                try
                {
                    var sequences = Sequences(collection);
                    if (sequences.Length > 0)
                    {
                        // Surface damage to the newest sequence so the caller can choose
                        // an earlier checkpoint explicitly.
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

        /// <summary>Identifies a final ZIP by its extension regardless of case.</summary>
        private static bool IsZip(string path) => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

        /// <summary>Opens a final and checks its identity, stored clock, and phases against any selected checkpoint.</summary>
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

        /// <summary>Records a verified final's completion and publication, or exposes the failure for the selected path.</summary>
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
                Availability = FinalProblem = Problem(error);
            }
        }

        /// <summary>Offers a verified directory as an explicit alternative while retaining the selected ZIP's failure.</summary>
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

        /// <summary>Adds sidecar history after checking identity and clocks, preserving final measurements after a discard.</summary>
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
                        // An interruption updates an active phase only at the named
                        // checkpoint and only while that is the newest sequence on disk.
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

        /// <summary>Recognizes evidence failures that recovery can report to the caller.</summary>
        private static bool EvidenceError(Exception error) => error is IOException || error is InvalidDataException ||
            error is UnauthorizedAccessException || error is NotSupportedException || error is FormatException;
        /// <summary>Distinguishes an unsupported format from damaged or unreadable evidence.</summary>
        private static string Problem(Exception error) => error is NotSupportedException ? "incompatible" : "damaged";
    }
}
