// Sounding · CLI output contracts
//
// Purpose
//   Preserve the CLI's JSON projections when publishing a trimmed executable.
// Responsibilities
//   Describe only the fields intended for display. Register each concrete result
//   that can occupy a polymorphic field, including nested recovery and timing data.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Sounding.Cli;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ReportDocument))]
[JsonSerializable(typeof(DiagnosticResult))]
[JsonSerializable(typeof(HelpResult))]
[JsonSerializable(typeof(ProbeResult))]
[JsonSerializable(typeof(OfflineCapabilities))]
[JsonSerializable(typeof(SnapshotResult))]
[JsonSerializable(typeof(PendingResult))]
[JsonSerializable(typeof(WaitResult))]
[JsonSerializable(typeof(SelectionResult))]
[JsonSerializable(typeof(AccessResult))]
[JsonSerializable(typeof(PhaseMeasurements))]
[JsonSerializable(typeof(CaptureMeasurements))]
[JsonSerializable(typeof(MetricResult[]))]
[JsonSerializable(typeof(CheckpointMemory))]
[JsonSerializable(typeof(RetainedMemory))]
[JsonSerializable(typeof(RecordingDetails))]
[JsonSerializable(typeof(InspectionResult))]
[JsonSerializable(typeof(CaptureSummary))]
[JsonSerializable(typeof(SessionSummary))]
[JsonSerializable(typeof(ListResult))]
[JsonSerializable(typeof(ValidationResult))]
[JsonSerializable(typeof(ClassificationResult))]
[JsonSerializable(typeof(RecoveryReference))]
[JsonSerializable(typeof(Target))]
[JsonSerializable(typeof(Observation))]
[JsonSerializable(typeof(RequestIdentity[]))]
[JsonSerializable(typeof(Recovery))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(long[]))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(Dictionary<string, string[]>), TypeInfoPropertyName = "CommandOptions")]
internal sealed partial class ReportJson : JsonSerializerContext;

internal sealed record ObservedVersions(string? Sounding, string? Keel, string? Protocol, string? CaptureSchema,
    string? CheckpointSchema, string? AnnotationSchema, string? Game, string? Unity, bool ExternalControlEnabled,
    string? LaunchOverride);

internal sealed record InstalledVersions(string? Sounding, string? Keel, string? BepInEx, string? HarmonyX,
    int? SoundingCopies);

internal sealed record SystemDetails(string OperatingSystem, string OsVersion, string Architecture, string? Proton,
    string? ScriptsHash, string? CliRevision, string? ClientRevision, string? PluginRevision, string? KeelRevision,
    long? FreeBytes, long? NextSessionNumber);

internal sealed record DiagnosticResult(string Source, string CliVersion, string ClientVersion,
    InstalledVersions Installed, ObservedVersions? Running, ObservedVersions? LastKnown, bool? SavedEnabled,
    string SupportedProtocol, SchemaSupport? InstalledSchemas, IEnumerable<Finding> Checks, SystemDetails? Details);

internal sealed record SchemaSupport(string[] Read, string Capture, string Checkpoint, string Annotation);

internal sealed record HelpResult(string Version, string? Topic, IEnumerable<CommandHelp> Commands);

internal sealed record CommandHelp(string Name, string Group, string Summary, string Usage,
    IEnumerable<ParameterHelp> Parameters, string[] States, string Ownership, string[] Examples, string[] Warnings,
    IEnumerable<string> RelatedCommands);

internal sealed record ParameterHelp(string Name, string Description, bool Positional, bool Required, string? Value,
    string? Default, string? Unit, string? Limits, string[] Choices, string? ConflictsWith, string[] Aliases);

internal sealed record ProbeResult(bool? Responsive);

internal sealed record OfflineCapabilities(string Source, string ClientVersion, string? InstalledVersion,
    string[] CliCommands, string Protocol, string? CaptureSchema, string[]? ReadSchemas, string[]? RecordingModes,
    string[]? Presets, string MeasurementState, string MeasurementReason);

internal sealed record SnapshotResult(string Availability, string ClientVersion, string? SoundingVersion,
    string? ProtocolVersion, double ObservationAgeSeconds, bool Ready, bool ExternalControlEnabled,
    JsonObject Configuration);

internal sealed record PendingResult(IReadOnlyList<Guid> PendingRequests);

internal sealed record WaitResult(string Condition, long ElapsedMs, int SnapshotReads, int LiveQueries);

internal sealed record SelectionCandidate(string SessionRef, Guid? SessionGuid, string? SessionName,
    string CaptureRef, Guid? CaptureGuid, string? Name, DateTimeOffset? Start);

internal sealed record SelectionResult(SelectionCandidate[] Candidates);

internal sealed record AccessResult(string Classification, bool Strict, Finding[] Checks);

internal sealed record ScenarioResult(string? Context, string? Detection, string? Title);

internal sealed record EventResult(string Event, long Segment, long Ticks, long? Frame, double ElapsedSeconds,
    ScenarioResult? Previous, ScenarioResult Current);

internal sealed record PhaseMeasurements(long ObservedFrames, long RetainedFrames, double? Fps, double? AverageMs,
    double? P50Ms, double? P95Ms, double? P99Ms, double? MaximumMs, string PercentileScope, int Samples,
    long Hitches, double? HitchesPerMinute, ulong ObservedTicks, ulong ElapsedTicks, ulong GapTicks,
    double? Coverage, long Above30, long Above60, long Above120, double? Percent30, double? Percent60,
    double? Percent120);

internal sealed record CaptureMeasurements(long? ObservedFrames, long? RetainedFrames, double? Fps,
    double? AverageMs, double? MaximumMs, double? P50Ms, double? P95Ms, double? P99Ms, string PercentileScope,
    long Samples, double? Hitches, double? HitchesPerMinute, double? ObservedTicks, long? GapTicks, double? Coverage,
    long? Discontinuities, long? Above30, long? Above60, long? Above120, double? Percent30, double? Percent60,
    double? Percent120);

internal sealed record BookmarkResult(string Reference, string Label, string Category, string Note, string Origin,
    long Ticks, long? Frame, double? Mission);

internal sealed record PhaseResult(string Id, string? ParentId, int Depth, string Label, string Category,
    string Note, string? ClosingNote, string State, string? Completion, long StartTicks, long ThroughTicks,
    PhaseMeasurements Inclusive, PhaseMeasurements Exclusive);

internal sealed record MetricResult(string Metric, long Valid, long Unavailable, long? First, long? Last,
    long? Minimum, long? Maximum, double? Coverage, long? NetChange);

internal sealed record CheckpointMemory(string Scope, bool RawSamplesAvailable);

internal sealed record RetainedMemory(string Scope, int Count, int Available, long? MinimumBytes, long? MaximumBytes,
    long? FirstBytes, long? LastBytes);

internal sealed record PhaseCounts(int Active, int Completed, int Truncated);

internal sealed record CheckpointResult(long? Sequence, long? Cutoff, double? Seconds, string? Problem);

internal sealed record RecordingDetails(long FrequencyHz, string? Version, string? Game, string? Keel,
    string? Loader, string? Host, RecordingConfiguration Configuration, Dictionary<string, JsonElement>[] Providers,
    object Memory, Dictionary<string, JsonElement>[] Segments, PhaseResult[] Phases,
    BookmarkResult[] Bookmarks, ScenarioResult? InitialContext,
    ScenarioResult? LatestContext, string? ScenarioOverride, long? ScenarioTransitions,
    EventResult[] AutomaticEvents, CheckpointResult[] Checkpoints, long? Skipped, long? Failed,
    string? LastCheckpointError, string? TerminalReason, string? Publication, long? Dropped, long? Trimmed,
    long? Overwritten, long? LostBookmarks, long? LostEvents, string? Trigger, string? Schema);

internal sealed record RecordingConfiguration(long? Interval, long? Limit, bool DetailEnabled, string Measurement,
    string TargetFps, string Unity, string Graphics);

internal sealed record InspectionResult(CaptureSummary Capture, string Source, long? Checkpoint, long? CutoffTicks,
    double? SelectedSeconds, string View, string Scope, PhaseResult? Phase, object Timing, PhaseCounts PhaseCounts,
    int BookmarkCount, string? CaptureNote, RecordingDetails? Details, bool IntegrityChecked);

internal sealed record CaptureSummary(string SessionRef, Guid? SessionGuid, string? SessionName, string CaptureRef,
    Guid? CaptureGuid, string? Name, DateTimeOffset? Start, bool RecordedOffsetKnown, double? DurationSeconds,
    bool Partial, string Outcome, string Availability, bool Ambiguous, bool Conflict, string? Scenario,
    string? Completion, string? Mode, string? Preset, long? ObservedFrames, long? RetainedFrames, long? Hitches,
    long? Bookmarks, long? Phases, int Checkpoints, bool Annotated, long? ObservedTicks, long? GapTicks,
    long? LostFrames, string? Version, string? Platform, string? Schema, string Location, int Copies);

internal sealed record SessionSummary(string SessionRef, Guid? SessionGuid, string? Name, DateTimeOffset? Start,
    bool RecordedOffsetKnown, int Finals, int CheckpointOnly, DateTimeOffset? FirstCapture,
    DateTimeOffset? LatestCapture, int Checkpoints, int Annotated, double KnownSeconds, bool Ambiguous,
    string[] Versions, string[] Platforms, string[] Locations);

internal sealed record ListResult(bool Complete, int Total, int Returned, int Finals, int CheckpointOnly,
    List<object>? Sessions, List<object>? Captures);

internal sealed record ValidationResult(string Classification, bool Strict, string SessionRef, Guid? SessionGuid,
    string CaptureRef, Guid? CaptureGuid, long? Checkpoint, long? CutoffTicks, string? Schema, string Source,
    List<Finding> Checks);

internal sealed record ReportDocument(string SchemaVersion, string? Command, Outcome Outcome, int ExitCode,
    string? ReasonCode, string Message, string? Guidance, bool RecoveryRequired, Diagnostic[] Warnings,
    Diagnostic[] Errors, object Result);

internal sealed record ClassificationResult(string Classification);

internal sealed record RecoveryReference(Guid RequestGuid, string RecoverySource);
