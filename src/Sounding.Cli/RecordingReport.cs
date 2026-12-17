// Sounding · Recording verification
//
// Purpose
//   Verify the selected evidence independently of its original path and the running player.
// Responsibilities
//   Preserve validation classifications, report unavailable checks, and never substitute a surviving checkpoint.
// Design references
//   Sections 33, 35–36, 39–40, and 87–88.

using System.Text;
using Sounding.Client;

namespace Sounding.Cli;

internal sealed class RecordingReport(StoredCapture capture, RecordingPart part)
{
    private readonly List<Finding> checks = [];
    private readonly List<Diagnostic> warnings = [];
    private CaptureReader? final;
    private CheckpointData? checkpoint;
    private AnnotationBook? book;
    private string stage = "publication";

    /// <summary>Inspects or validates one pinned source. Strict mode changes the exit for warnings while preserving the classification.</summary>
    internal static Report Describe(Invocation call, RecordingSelection selection, StoredCapture capture, RecordingPart part)
    {
        var report = new RecordingReport(capture, part);
        bool verify = call.Arguments.Command.Name is "validate" or "run";
        bool strict = call.Arguments.Values.ContainsKey("--strict");
        bool annotated = call.Arguments.Values.ContainsKey("--annotated");
        try
        {
            report.Open(verify);
            if (verify || annotated) report.Annotations(annotated);
            if (!verify)
                return RecordingInspection.Describe(call, selection, capture, part, report.final, report.checkpoint,
                    report.book, report.warnings);
            bool warning = report.warnings.Count != 0;
            return report.Result(call, warning ? "Valid with warnings" : "Valid",
                strict && warning ? "strict_validation_warnings" : null);
        }
        catch (NotSupportedException)
        {
            report.Fail("schema", "Unsupported recording version.", "Use a reader supporting the recorded schema.");
            return report.Result(call, "Incompatible", "recording_incompatible");
        }
        catch (Exception e) when (RecordingPart.Expected(e))
        {
            if (e is UnauthorizedAccessException || e is IOException and not (FileNotFoundException or DirectoryNotFoundException))
            {
                var cause = ClientException.FromFile(e);
                report.Fail("access", "The recording could not be read.", "Check permissions, locks, and storage accessibility.");
                return report.Result(call, "Unable to validate", cause.Code, NativeError.FromHResult(e.HResult));
            }
            string check = report.stage;
            if (e is InvalidDataException && e.Message.Contains("checksum", StringComparison.OrdinalIgnoreCase)) check = "checksums";
            else if (e is InvalidDataException && e.Message.Contains("statistic", StringComparison.OrdinalIgnoreCase)) check = "statistics";
            else if (e is FileNotFoundException or DirectoryNotFoundException) check = "required_files";
            string guidance = capture.Checkpoints > 0 && part.Sequence == null
                ? "Preserve the damaged final. Use --checkpoint latest to inspect a saved cutoff."
                : capture.Parts.Length > 1 ? "Preserve every copy. Use --path to verify one directory or ZIP independently."
                : "Keep the original and check a complete backup or another copy.";
            report.Fail(check, "Required recording evidence is missing, damaged, or inconsistent.", guidance);
            return report.Result(call, "Invalid", "recording_invalid");
        }
    }

    /// <summary>Opens only the selected sequence or final. Validation additionally verifies all matching copies.</summary>
    private void Open(bool verify)
    {
        if (part.AccessError != null) throw part.AccessError;
        if (part.Problem == "incompatible") throw new NotSupportedException();
        if (part.Problem != null) throw new InvalidDataException();
        if (capture.Conflict && part.Sequence == null)
        {
            stage = "conflicting_copies";
            throw new InvalidDataException();
        }
        stage = "package_and_measurements";
        Read(part, verify);
        checks.Add(new("identity", "PASS", "Manifest identity and selected cutoff agree.", null));
        checks.Add(new("schema", "PASS", $"Recognized recording schema {part.Schema}.", null));
        checks.Add(new("measurements", "PASS", "Required tables, sample counts, missing values, timelines, and phase relationships agree.", null));
        if (!verify) return;
        if (part.Legacy)
            checks.Add(new("checksums", "SKIP", "Historical recordings predate checksum inventories.", null));
        else checks.Add(new("checksums", "PASS", "Required SHA-256 checks passed.", null));
        if (checkpoint != null)
        {
            if (!capture.Final)
                checks.Add(new("cutoff", "INFO", "Only completed checkpoints are available. This result ends at the selected cutoff.", null));
            checks.Add(new("statistics", "PASS", "Checked checkpoint totals and phase accounting through the stored cutoff.", null));
            checks.Add(new("raw_frames", "SKIP", "An independent checkpoint has no raw frame table. The later tail is unknown.", null));
        }
        else
        {
            checks.Add(new("statistics", "PASS", "Recomputed available retained statistics and compared applicable original observations.", null));
            if (part.Count("total_frames") > part.Count("frames") || part.Count("unobserved_ticks") > 0)
                checks.Add(new("coverage", "INFO", "Coverage is limited. Retained history and gaps are accounted for separately.", null));
            if (final!.Phases.Any(p => p.State == PhaseState.Truncated))
                checks.Add(new("phases", "INFO", "A recorded phase was truncated at cutoff.", null));
        }
        stage = "matching_copies";
        foreach (var copy in capture.Parts.Where(p => p != part && p.Sequence == part.Sequence))
        {
            if (copy.AccessError != null) throw copy.AccessError;
            if (copy.Problem != null || copy.Metadata.GetRawText() != part.Metadata.GetRawText())
                throw new InvalidDataException();
            Read(copy, true);
            checks.Add(new("matching_copy", "PASS", "Verified the matching representation independently.", null));
        }
    }

    /// <summary>Rechecks identity and cutoff against discovery and compares the manifest text for modern recordings.</summary>
    private void Read(RecordingPart source, bool verify)
    {
        if (source.Sequence != null)
        {
            var data = CheckpointReader.Open(source.Path, transferred: true, verify: verify);
            if (data.SessionId != source.SessionId || data.CaptureId != source.CaptureId ||
                data.Sequence != source.Sequence || data.CutoffTicks != source.Cutoff ||
                data.Manifest.GetRawText() != source.Metadata.GetRawText()) throw new InvalidDataException();
            checkpoint ??= data;
        }
        else
        {
            var reader = CaptureReader.Open(source.Path, distinguishSchema: true, transferred: true, verify: verify);
            if (Guid.Parse(reader.Manifest.SessionId) != source.SessionId || Guid.Parse(reader.Manifest.CaptureId) != source.CaptureId ||
                reader.Manifest.End != source.Cutoff || reader.FinalManifest is { } root &&
                root.GetRawText() != source.Metadata.GetRawText()) throw new InvalidDataException();
            final ??= reader;
            if (reader.CapabilityWarning) Warn("capabilities", "Supplementary capability evidence is missing, damaged, or inconsistent.");
        }
    }

    /// <summary>Checks optional annotations separately so damaged edits cannot obscure the original evidence.</summary>
    private void Annotations(bool requested)
    {
        if (final == null || !capture.Annotated)
        {
            if (requested) Warn("annotations", "No usable annotations for this source. Showing the original.");
            else checks.Add(new("annotations", "SKIP", "No applicable annotation file for this selection.", null));
            return;
        }
        book = final.ReadAnnotations(part.Path, out string? problem);
        if (problem != null || book == null) Warn("annotations", "Cannot apply the saved annotations. Original evidence remains available.");
        else checks.Add(new("annotations", "PASS", "Saved annotation identity, targets, and overrides agree.", null));
    }

    /// <summary>Records a supplementary finding without treating it as measurement damage.</summary>
    private void Warn(string key, string message)
    {
        checks.Add(new(key, "WARN", message, "Review the supplementary file and keep the original recording."));
        warnings.Add(new(key, "client", message, null, new()));
    }

    /// <summary>Associates an unsuccessful check with a corrective action.</summary>
    private void Fail(string key, string message, string guidance) => checks.Add(new(key, "FAIL", message, guidance));

    /// <summary>Uses the same primary reason, check details, and selected identity in human and machine output.</summary>
    private Report Result(Invocation call, string classification, string? reason, NativeError? native = null)
    {
        string? guidance = checks.LastOrDefault(c => c.Status is "FAIL" or "WARN")?.Guidance;
        string label = call.Arguments.Command.Name is "validate" or "run" ? classification : "Inspection failed";
        var text = new StringBuilder($"{capture.Reference} • {label}");
        if (part.Sequence.HasValue) text.Append($" • checkpoint {part.Sequence} • cutoff {part.Cutoff} ticks");
        foreach (var check in checks.Where(c => call.Verbose || c.Status is "FAIL" or "INFO"))
            text.AppendLine().Append($"{check.Status}  {check.Check}  {check.Message}");
        var report = reason == null ? new Report(Outcome.Succeeded, null, label) :
            Report.Failure(reason, label, "client", native, guidance);
        return report with
        {
            Warnings = warnings.ToArray(), Text = text.ToString(),
            Result = new
            {
                Classification = classification, Strict = call.Arguments.Values.ContainsKey("--strict"),
                SessionRef = capture.Session, SessionGuid = capture.Identity.SessionId,
                CaptureRef = capture.Reference, CaptureGuid = capture.Identity.CaptureId,
                Checkpoint = part.Sequence, CutoffTicks = part.Cutoff, part.Schema,
                Source = part.Zip ? "zip" : part.Sequence.HasValue ? "checkpoint" : "directory",
                Checks = checks
            }
        };
    }
}
