// Sounding · Historical measurement reports
//
// Purpose
//   Display the original capture or one phase at the selected cutoff without modifying published evidence.
// Responsibilities
//   Distinguish full accounting from retained samples and optional edits, and expose missing statistics as null.
// Design references
//   Sections 20, 22, 36, 136, and 148.

using System.Text;
using System.Text.Json;
using Sounding.Client;
using static Sounding.Cli.RecordingList;

namespace Sounding.Cli;

internal static class RecordingInspection
{
    /// <summary>Shows archived detection separately from a manual scenario description.</summary>
    private static ScenarioResult? Context(JsonElement source) => source.ValueKind != JsonValueKind.Object ? null : new ScenarioResult(
        Context: Field(source, "context").GetString(), Detection: Field(source, "detection").GetString(),
        Title: Field(source, "title").GetString());

    /// <summary>Preserves both sides of a transition and its original place on the recording clock.</summary>
    private static EventResult Event(MarkerKind kind, long segment, long ticks, long? frame, double elapsed,
        ScenarioContext previous, ScenarioContext current)
    {
        static ScenarioResult Describe(ScenarioContext value) => new ScenarioResult(value.Context, Detection: value.Status, value.Title);
        return new EventResult(Event: kind.ToString(), Segment: segment, Ticks: ticks, Frame: frame, ElapsedSeconds: elapsed,
            Previous: kind == MarkerKind.ScenarioChanged ? Describe(previous) : null, Current: Describe(current));
    }

    /// <summary>Reads only events available at the selected cutoff, including independent checkpoint rows.</summary>
    private static IEnumerable<EventResult> Events(CaptureReader? final, CheckpointData? checkpoint)
    {
        if (final != null)
        {
            for (int i = 0; i < final.Markers.Count; i++)
            {
                var marker = final.Markers[i];
                if (marker.Kind is MarkerKind.Manual or MarkerKind.External) continue;
                double elapsed = (double)(((decimal)marker.Ticks - final.Manifest.Start) / final.Manifest.Frequency);
                yield return Event(marker.Kind, marker.Segment.Number, marker.Ticks, marker.Frame, elapsed,
                    marker.Previous, marker.Current);
            }
            yield break;
        }
        var row = new CaptureCsv(checkpoint!.MarkerHeader, CheckpointSnapshot.MarkerHeader);
        ScenarioContext Read(string prefix) => CheckpointReader.Context(row[prefix + "context"], row[prefix + "detection"],
            CheckpointReader.Label(row[prefix + "title"]));
        foreach (var line in checkpoint.MarkerRows)
        {
            row.Read(line);
            var kind = row.Token<MarkerKind>("kind");
            if (kind is MarkerKind.Manual or MarkerKind.External) continue;
            yield return Event(kind, row.Long("segment"), row.Long("ticks"), row.Optional("frame"),
                row.Real("elapsed_seconds")!.Value, kind == MarkerKind.ScenarioChanged ? Read("previous_") : default, Read(""));
        }
    }

    /// <summary>Reads an optional property without requiring a supplementary report.</summary>
    private static JsonElement Field(JsonElement source, string name) =>
        source.ValueKind == JsonValueKind.Object && source.TryGetProperty(name, out var item) ? item : default;

    /// <summary>Projects known evidence fields so future metadata does not leak through verbose reports.</summary>
    private static Dictionary<string, JsonElement>[] Rows(JsonElement root, string name, params string[] fields)
    {
        if (Field(root, name) is not { ValueKind: JsonValueKind.Array } data) return [];
        return data.EnumerateArray().Select(row => fields.Where(key => Field(row, key).ValueKind is not
            (JsonValueKind.Undefined or JsonValueKind.Array or JsonValueKind.Object))
            .ToDictionary(key => key, key => Field(row, key))).ToArray();
    }

    /// <summary>Converts ticks into milliseconds without inventing zeroes for missing observations.</summary>
    private static double? Ms(double? ticks, long frequency) => ticks * 1000d / frequency;

    /// <summary>Projects coverage and all three budgets from the selected cumulative scope.</summary>
    private static PhaseMeasurements PhaseTiming(ScopeStatistics stats, long frequency) => new PhaseMeasurements(
        ObservedFrames: stats.Frames, stats.RetainedFrames, stats.Fps, AverageMs: Ms(stats.MeanTicks, frequency),
        P50Ms: Ms(stats.Percentiles.Median, frequency), P95Ms: Ms(stats.Percentiles.P95, frequency),
        P99Ms: Ms(stats.Percentiles.P99, frequency), MaximumMs: Ms(stats.Maximum, frequency),
        PercentileScope: stats.Percentiles.Count == 0 ? "unavailable" : stats.Percentiles.Complete ? "exact" : "retained_window",
        Samples: stats.Percentiles.Count, stats.Hitches, stats.HitchesPerMinute, stats.ObservedTicks, stats.ElapsedTicks,
        stats.GapTicks, stats.Coverage, stats.Above30, stats.Above60, stats.Above120, stats.Percent30, stats.Percent60, stats.Percent120);

    /// <summary>Uses saved cumulative totals and independently scoped percentile samples, including legacy retained-frame summaries.</summary>
    internal static CaptureMeasurements CaptureTiming(RecordingPart part, CaptureReader? reader)
    {
        var legacy = part.Legacy ? reader?.Statistics : null;
        var ranks = part.Field("percentiles");
        long frequency = part.Frequency;
        long samples = legacy?.Count ?? ranks.GetProperty("samples").GetInt64();
        double? Rank(string name) => ranks.GetProperty(name).ValueKind == JsonValueKind.Number ?
            ranks.GetProperty(name).GetDouble() : null;
        double? observed = legacy?.TotalTicks ?? part.Metric("observed_ticks");
        double? hitches = legacy?.Hitches ?? part.Metric("hitches");
        long? frames = legacy?.Count ?? part.Count("valid_frames");
        long? retained = legacy?.Count ?? part.Count("frames");
        double? mean = legacy is { Count: > 0 } old ? old.TotalTicks / (double)old.Count : part.Metric("mean_ticks");
        double? rate = observed > 0 ? hitches * 60 * frequency / observed : null;
        double? coverage = part.Seconds > 0 ? observed / frequency / part.Seconds : null;
        int? Above(int budget) => legacy.HasValue ? new CaptureReducer().Frames(reader!.Frames, frequency, budgetFps: budget).AboveBudget : null;
        return new CaptureMeasurements(
            ObservedFrames: frames, RetainedFrames: retained, Fps: legacy?.Fps ?? part.Metric("average_fps"),
            AverageMs: Ms(mean, frequency), MaximumMs: Ms(legacy?.Maximum ?? part.Metric("worst_ticks"), frequency),
            P50Ms: Ms(legacy.HasValue ? legacy.Value.Median : Rank("p50_ticks"), frequency),
            P95Ms: Ms(legacy.HasValue ? legacy.Value.P95 : Rank("p95_ticks"), frequency),
            P99Ms: Ms(legacy.HasValue ? legacy.Value.P99 : Rank("p99_ticks"), frequency),
            PercentileScope: samples == 0 ? "unavailable" : legacy.HasValue
                ? reader!.Frames.Overwritten == 0 && reader.Manifest.TailFrameDrops == 0 ? "exact" : "retained_window"
                : ranks.GetProperty("full_capture_available").GetBoolean() ? "exact" : "retained_window",
            Samples: samples, Hitches: hitches, HitchesPerMinute: rate, ObservedTicks: observed,
            GapTicks: part.Count("unobserved_ticks"), Coverage: coverage, Discontinuities: part.Count("frame_discontinuities"),
            Above30: Above(30) ?? part.Count("over_30fps_budget"), Above60: legacy?.AboveBudget ?? part.Count("over_60fps_budget"),
            Above120: Above(120) ?? part.Count("over_120fps_budget"), Percent30: part.Metric("over_30fps_budget_percent"),
            Percent60: part.Metric("over_60fps_budget_percent"), Percent120: part.Metric("over_120fps_budget_percent"));
    }

    /// <summary>Displays only the saved fields associated with this phase or bookmark identity.</summary>
    private static BookmarkResult Mark(Bookmark source, AnnotationBook? book)
    {
        var mark = book?.Display(source, source.Reference) ?? source;
        return new BookmarkResult(mark.Reference, mark.Label, mark.Category, mark.Note, mark.Origin, mark.Ticks, mark.Frame, mark.Mission);
    }

    /// <summary>Reads the checkpoint's validated marker rows independently of a final or earlier checkpoint.</summary>
    private static IEnumerable<Bookmark> CheckpointMarks(CheckpointData data)
    {
        var row = new CaptureCsv(data.MarkerHeader, CheckpointSnapshot.MarkerHeader);
        foreach (var line in data.MarkerRows)
        {
            row.Read(line);
            if (row["marker_ref"].Length != 0)
                yield return new Bookmark
                {
                    Reference = row["marker_ref"], Label = CheckpointReader.Label(row["label"]) ?? "",
                    Category = CheckpointReader.Label(row["category"]) ?? "", Note = CheckpointReader.Label(row["note"]) ?? "",
                    Ticks = row.Long("ticks"), Frame = row.Optional("frame"), Origin = row["origin"], Mission = row.Real("mission_seconds")
                };
        }
    }

    /// <summary>Reports both phase scopes and keeps the phase's note distinct from the original marker.</summary>
    private static PhaseResult Phase(PhaseSummary phase, AnnotationBook? book, long frequency)
    {
        var start = phase.Start;
        var edited = book?.Display(start.Marker, start.Id) ?? start.Marker;
        return new PhaseResult(
            start.Id, start.ParentId, start.Depth, edited.Label, edited.Category, edited.Note,
            ClosingNote: book?.Get(start.Id, "closing") ?? phase.End?.Note, State: phase.State.ToString(),
            Completion: phase.Cutoff?.ToString(), StartTicks: start.Marker.Ticks, phase.ThroughTicks,
            Inclusive: PhaseTiming(phase.Inclusive, frequency), Exclusive: PhaseTiming(phase.Exclusive, frequency));
    }

    /// <summary>Expands only recorded memory observations for the requested scope.</summary>
    private static object Memory(ScopeStatistics? scope, CaptureReader? final)
    {
        if (scope is { } selected)
            return Enum.GetValues<Metric>().Where(m => m >= Metric.GcUsed).Select(metric =>
            {
                var value = selected.Memory(metric);
                return new MetricResult(Metric: metric.ToString(), value.Valid, value.Unavailable, value.First, value.Last,
                    value.Minimum, value.Maximum, value.Coverage, value.NetChange);
            }).ToArray();
        if (final == null) return new CheckpointMemory(Scope: "checkpoint", RawSamplesAvailable: false);
        var retained = new CaptureReducer.Checkpoints(final.Memory, null);
        return new RetainedMemory(Scope: "retained_window", retained.Count, retained.Available, retained.MinimumBytes, retained.MaximumBytes,
            FirstBytes: retained.First?.ManagedUsedBytes, LastBytes: retained.Last?.ManagedUsedBytes);
    }

    /// <summary>Returns one provenance-labelled report from pinned data without recalculating checksums.</summary>
    internal static Report Describe(Invocation call, RecordingSelection selection, StoredCapture capture, RecordingPart part,
        CaptureReader? final, CheckpointData? checkpoint, AnnotationBook? book, List<Diagnostic> warnings)
    {
        var phases = final?.Phases ?? checkpoint!.Phases;
        bool exclusive = call.Arguments.Values.ContainsKey("--exclusive");
        string view = book == null ? "original" : "annotated";
        string scope = selection.Phase == null ? "capture" : exclusive ? "exclusive" : "inclusive";
        ScopeStatistics? stats = null;
        PhaseResult? selected = null;
        if (selection.Phase != null)
        {
            var phase = phases.FirstOrDefault(p => p.Start.Id == selection.Phase);
            if (phase.Start.Id == null) throw new SelectionFailure("target_not_found");
            selected = Phase(phase, book, part.Frequency);
            stats = exclusive ? phase.Exclusive : phase.Inclusive;
        }
        object timing = stats.HasValue ? PhaseTiming(stats.Value, part.Frequency) : CaptureTiming(part, final);
        var marks = (final?.Manifest.Bookmarks ?? (checkpoint == null ? [] : CheckpointMarks(checkpoint).ToArray()))
            .Concat(book?.Additions ?? []).Select(mark => Mark(mark, book)).ToArray();
        var counts = new PhaseCounts(Active: phases.Count(p => p.State == PhaseState.Active),
            Completed: phases.Count(p => p.State == PhaseState.Completed), Truncated: phases.Count(p => p.State == PhaseState.Truncated));
        var context = Summary(capture, capture.Outcome);
        var history = capture.Parts.Where(p => p.Sequence.HasValue).DistinctBy(p => p.Sequence)
            .Select(p => new CheckpointResult(p.Sequence, p.Cutoff, p.Seconds, p.Problem)).ToArray();
        var capabilities = final?.Capabilities ?? part.Field("capabilities");
        var environment = Field(capabilities, "environment");
        var details = call.Verbose ? new RecordingDetails(
            FrequencyHz: part.Frequency, Version: part.Text("sounding_version"), Game: final?.Manifest.GameVersion,
            Keel: part.Text("keel_version"), Loader: part.Text("bepinex_version"), Host: part.Text("host_os"),
            Configuration: new RecordingConfiguration(Interval: part.Count("checkpoint_interval"), Limit: part.Count("checkpoint_limit"),
                DetailEnabled: part.Field("detail_enabled").ValueKind == JsonValueKind.True,
                Measurement: Field(capabilities, "measurement").ToString(), TargetFps: Field(environment, "target_fps").ToString(),
                Unity: Field(environment, "unity_version").ToString(), Graphics: Field(environment, "graphics_api").ToString()),
            Providers: Rows(capabilities, "providers", "id", "name", "unit", "source", "cadence", "state", "reason", "valid",
                "unavailable", "first_observation_ticks", "last_observation_ticks", "initial_state", "initial_reason",
                "status_changes", "omitted_transitions", "last_failure", "failures"),
            Memory: Memory(stats, final),
            Segments: Rows(part.Metadata, "segments", "segment", "start_ticks", "start_us", "frame_boundary", "possible_misalignment"),
            Phases: phases.Select(p => Phase(p, book, part.Frequency)).ToArray(), Bookmarks: marks,
            InitialContext: Context(part.Field("initial_context")), LatestContext: Context(part.Field("latest_context")),
            ScenarioOverride: part.Text("scenario_override"), ScenarioTransitions: part.Count("scenario_transitions"),
            AutomaticEvents: Events(final, checkpoint).ToArray(),
            Checkpoints: history, Skipped: part.Count("skipped_checkpoints"), Failed: part.Count("failed_checkpoints"),
            LastCheckpointError: part.Text("last_checkpoint_error"), TerminalReason: capture.Terminal?.Reason,
            Publication: capture.Terminal?.Publication, Dropped: part.Count("tail_frame_drops"), Trimmed: part.Count("frames_trimmed"),
            Overwritten: part.Count("frames_overwritten"), LostBookmarks: part.Count("bookmarks_overwritten"),
            LostEvents: part.Count("automatic_events_overwritten"), Trigger: part.Text("trigger"), part.Schema) : null;
        var text = new StringBuilder($"{capture.Reference} • {view} • {scope}").AppendLine();
        if (part.Sequence.HasValue) text.AppendLine($"Checkpoint {part.Sequence} • cutoff {part.Cutoff} ticks • {Display(part.Seconds)} s • later observations unavailable");
        text.AppendLine(Fields(context)).AppendLine(Fields(timing))
            .AppendLine($"  bookmarks {marks.Length} • phases {counts.Completed} completed, {counts.Active} active, and {counts.Truncated} truncated");
        if (selected != null) text.AppendLine(Fields(selected));
        if (book?.Get("", "note") is string note) text.AppendLine("  Capture note  " + note);
        if (details != null) text.AppendLine(Fields(details));
        text.Append("Use validate for integrity checks.");
        return new Report(Outcome.Succeeded, null, "Recording inspected.")
        {
            Text = text.ToString(), Warnings = warnings.ToArray(),
            Result = new InspectionResult(
                Capture: context, Source: part.Zip ? "zip" : checkpoint != null ? "checkpoint" : "directory",
                Checkpoint: part.Sequence, CutoffTicks: part.Cutoff, SelectedSeconds: part.Seconds,
                View: view, Scope: scope, Phase: selected, Timing: timing, PhaseCounts: counts, BookmarkCount: marks.Length,
                CaptureNote: book?.Get("", "note"), Details: details, IntegrityChecked: false)
        };
    }
}
