// Sounding · External Control session observations
//
// Purpose
//   Provide coherent recorder state for the handshake, live queries, and command replies.
// Responsibilities
//   Resolve the effective launch settings, capture recorder observations, and
//   distinguish descriptive updates from changes to the command revision.
// Threading and performance
//   Read recorder state and history on the game thread. The file worker serializes
//   copied values alongside the request progress supplied for that publication.
// Design references
//   §§07, 09, 53, and 68 of the development specification.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Sounding
{
    internal sealed class ControlSettings
    {
        internal bool Saved { get; }
        internal bool Enabled { get; }
        internal string? Override { get; }

        internal int Interval { get; }

        /// <summary>Resolves launch flags against saved settings, disables control on conflict, and selects a 100 or 200 ms poll.</summary>
        internal ControlSettings(bool saved, string[] arguments, int interval = 100)
        {
            Saved = saved;
            Interval = interval == 200 ? 200 : 100;
            bool on = Array.IndexOf(arguments, "--sounding-external-control") >= 0;
            bool off = Array.IndexOf(arguments, "--sounding-no-external-control") >= 0;
            Override = off ? on ? "conflict" : "disable" : on ? "enable" : null;
            Enabled = !off && (on || saved);
        }
    }

    internal sealed class ControlSnapshot
    {
        private const string FileType = "sounding.external_control.session";
        private readonly Guid sessionId;
        private readonly DateTimeOffset start;
        private readonly DateTimeOffset observed = DateTimeOffset.Now;
        private readonly string? sessionRef, captureRef;
        private readonly bool temporary;
        private readonly Guid? captureId;
        private readonly CaptureState state;
        internal long Revision { get; }
        private readonly long generation, segment, frames, bookmarks, hitches;
        private readonly double elapsed;
        private readonly RecordingMode manualMode, mode;
        private readonly ScenarioContext? initial, latest;
        private readonly long transitions, totalFrames, lostEvents, lostBookmarks, lostFrames;
        private readonly bool shortPrehistory;
        private readonly long checkpointVersion;
        private readonly int phaseVersion, completedPhases, truncatedPhases;
        internal bool MeasurementWarning { get; }
        private readonly bool unsaved;
        private readonly long annotationVersion;
        private readonly string? annotationError;
        private readonly int? annotationNative;
        private readonly PhaseStart[] activePhases;
        private readonly CheckpointOptions checkpoints;
        private readonly string? checkpointDirectory;
        private readonly bool checkpointWriting, sessionLocked, captureLocked;
        private readonly long? nextCheckpoint;
        private readonly long? requestedSeconds, runStart, runEnd;
        private readonly string? runReason;
        private readonly long frequency;
        private long skippedCheckpoints, failedCheckpoints;
        private int completedCheckpoints;
        private string? checkpointError;
        private int? checkpointNative;
        private readonly long tailDrops;
        private readonly Guid? controller;
        private readonly string? controllerName, sessionName, captureName, scenario, destination, exportError, completion;
        private readonly CaptureSession.Transfer? transfer;
        private readonly string? graphics, compatibility, hash, limitation;
        private readonly CounterValue[]? samples;
        private readonly DateTimeOffset? captureStart;
        internal readonly OutcomeWarning? OutcomeWarning;
        internal CaptureFormat Format { get; }
        internal string State => state.ToString().ToLowerInvariant();

        /// <summary>Copies a single observation of ownership, capture state, and counters at the supplied revision.</summary>
        internal ControlSnapshot(CaptureSession session, long revision)
        {
            OutcomeWarning = session.Outcomes.Warning;
            sessionId = session.Id;
            sessionRef = session.SessionRef;
            temporary = session.IsTemporary;
            start = session.Clock.UtcAnchor.ToLocalTime();
            captureId = session.CaptureId;
            captureRef = session.CaptureRef;
            state = session.State;
            Revision = revision;
            controller = session.Controller;
            controllerName = session.ControllerName;
            sessionName = session.SessionName;
            captureName = session.CaptureName;
            scenario = session.Scenario;
            sessionLocked = session.NameLocked;
            captureLocked = session.CaptureNameLocked;
            if (session.Checkpoints is CheckpointSchedule schedule)
            {
                checkpoints = schedule.Options;
                if (checkpoints.Enabled && session.Destination is { } locked)
                    checkpointDirectory = "Sounding/Captures/" + Path.GetFileName(locked.SessionDirectory) +
                        "/" + Path.GetFileName(locked.DirectoryPath);
                checkpointVersion = schedule.Version;
                checkpointWriting = schedule.Busy;
                if (session.IsSampling) nextCheckpoint = schedule.NextTicks;
                ReadCounts(schedule);
            }
            transfer = session.Takeover;
            generation = session.ExportGeneration;
            var frozen = session.Frozen;
            var annotations = frozen?.Annotations;
            unsaved = annotations?.Dirty == true;
            annotationVersion = annotations?.Version ?? 0;
            annotationError = annotations?.Error;
            annotationNative = annotations?.NativeError;
            var history = session.History;
            var recording = frozen?.History ?? history;
            requestedSeconds = recording?.RequestedSeconds;
            runReason = recording?.RunCutoffReason;
            runStart = recording?.StartTicks;
            runEnd = frozen?.CutoffTicks;
            frequency = session.Clock.Frequency;
            phaseVersion = history?.Phases.Version ?? 0;
            if (frozen != null)
            {
                truncatedPhases = frozen.History.Phases.Truncated;
                completedPhases = frozen.History.Phases.Count - truncatedPhases;
            }
            activePhases = history?.Phases.Snapshot() ?? Array.Empty<PhaseStart>();
            mode = session.Mode;
            manualMode = session.ManualMode;
            initial = frozen?.InitialContext ?? history?.InitialContext;
            latest = frozen?.LatestContext ?? history?.LatestContext;
            transitions = frozen?.Transitions ?? history?.Transitions ?? 0;
            var catalog = frozen?.Catalog ?? history?.Catalog;
            graphics = catalog?.GraphicsApi;
            compatibility = catalog?.Compatibility;
            limitation = catalog?.GpuTimingIssue;
            hash = frozen?.ScriptsHash ?? history?.ScriptsHash;
            Format = frozen?.Format ?? session.Format;
            if (frozen?.PublishedPath is string path)
                destination = (frozen.Destination == null ? "PerformanceAnalyzer" : "Sounding") +
                    "/Captures/" + Path.GetFileName(Path.GetDirectoryName(path)) + "/" + Path.GetFileName(path);
            exportError = frozen?.ExportError;
            completion = frozen?.Completion.ToString();
            segment = (frozen?.LastSegment ?? session.CurrentSegment)?.Number ?? 0;
            if ((frozen?.StartTicks ?? history?.StartTicks) is long first)
            {
                shortPrehistory = frozen?.ShortPrehistory ?? history!.ShortPrehistory;
                tailDrops = frozen?.TailFrameDrops ?? history!.TailFrameDrops;
                captureStart = start.AddSeconds((first - session.Clock.OriginTicks) / (double)session.Clock.Frequency);
                elapsed = ((frozen?.CutoffTicks ?? session.Clock.ReadTicks()) - first) / (double)session.Clock.Frequency;
                var rows = frozen?.Frames ?? history!.Frames;
                var memory = frozen?.Memory ?? history!.Memory;
                var gpu = frozen?.Gpu ?? history!.Gpu;
                var marks = frozen?.Bookmarks ?? history!.Bookmarks;
                frames = rows.Count;
                totalFrames = frozen?.TotalFrames ?? history!.TotalFrames;
                lostFrames = rows.Overwritten;
                lostEvents = (frozen?.Automatic ?? history!.Automatic).Overwritten;
                lostBookmarks = marks.Overwritten;
                bookmarks = marks.Overwritten + marks.Count;
                hitches = frozen?.Hitches ?? history!.Hitches;
                var f = rows.Count > 0 ? rows[rows.Count - 1].Counters : default;
                var m = memory.Count > 0 ? memory[memory.Count - 1].Counters : default;
                samples = new[] { f.MainThread, f.RenderThread, gpu.Count > 0 ? gpu[gpu.Count - 1].Duration : default,
                    f.DrawCalls, f.Batches, f.Triangles, m.GcUsed, m.GcReserved, m.TotalUsed, m.TotalReserved,
                    m.Graphics, m.Audio, m.Collections, m.PrivateBytes, m.WorkingSet };
                if (totalFrames == 0 && session.ActiveCounters is CounterSet counters)
                {
                    MeasurementWarning = limitation != null;
                    for (int i = 0; i < samples.Length; i++)
                    {
                        samples[i] = counters.Initial((Metric)i);
                        if (samples[i].Reason != Missing.NoSample) MeasurementWarning = true;
                    }
                }
            }
        }

        /// <summary>Copies checkpoint totals and the last storage error from the game thread's schedule.</summary>
        private void ReadCounts(CheckpointSchedule schedule)
        {
            completedCheckpoints = schedule.Completed;
            failedCheckpoints = schedule.Failed;
            skippedCheckpoints = schedule.Skipped;
            checkpointError = schedule.Error;
            checkpointNative = schedule.NativeError;
        }

        /// <summary>Copies the release observation with final checkpoint totals after draining.</summary>
        internal ControlSnapshot AfterCheckpoints(CheckpointSchedule schedule)
        {
            var copy = (ControlSnapshot)MemberwiseClone();
            copy.ReadCounts(schedule);
            return copy;
        }

        /// <summary>Detects descriptive changes that can refresh the snapshot at the same command revision.</summary>
        internal bool SameDescription(CaptureSession session) =>
            OutcomeWarning == session.Outcomes.Warning &&
            checkpointVersion == (session.Checkpoints?.Version ?? 0) &&
            manualMode == session.ManualMode && sessionName == session.SessionName &&
            captureName == session.CaptureName && scenario == session.Scenario &&
            transitions == (session.Frozen?.Transitions ?? session.History?.Transitions ?? 0) &&
            latest?.Kind == (session.Frozen?.LatestContext ?? session.History?.LatestContext)?.Kind &&
            latest?.Title == (session.Frozen?.LatestContext ?? session.History?.LatestContext)?.Title;

        /// <summary>Checks whether the state used to pin a mutation still belongs to the same revision.</summary>
        internal bool Matches(CaptureSession session) =>
            state == session.State && captureId == session.CaptureId && sessionRef == session.SessionRef &&
            controller == session.Controller && generation == session.ExportGeneration &&
            annotationVersion == (session.Frozen?.Annotations.Version ?? 0) &&
            unsaved == (session.Frozen?.Annotations.Dirty == true) && annotationError == session.Frozen?.Annotations.Error &&
            phaseVersion == (session.History?.Phases.Version ?? 0) &&
            (destination != null) == (session.Frozen?.PublishedPath != null) && exportError == session.Frozen?.ExportError;

        /// <summary>Serializes the observation and protocol progress as the standalone session file.</summary>
        internal byte[] Encode(ControlSettings settings, string keel, string game, string unity,
            long next = 1, ControlRequest? pending = null, ControlReply? last = null)
        {
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer))
            {
                json.WriteStartObject();
                Write(json, settings, keel, game, unity, next, pending, last);
                json.WriteEndObject();
            }
            return buffer.ToArray();
        }

        /// <summary>Writes a phase identifier and its position in the active hierarchy.</summary>
        internal static void PhaseIdentity(Utf8JsonWriter json, PhaseStart phase)
        {
            json.WriteString("phase_id", phase.Id);
            json.WriteString("parent_phase_id", phase.ParentId);
            json.WriteNumber("depth", phase.Depth);
        }

        /// <summary>Writes observed session and capture identities, with human-readable names and references.</summary>
        internal void Target(Utf8JsonWriter json)
        {
            json.WriteString("session_guid", sessionId);
            json.WriteString("session_ref", sessionRef);
            json.WriteString("session_name", sessionName);
            json.WriteString("capture_guid", captureId?.ToString("D"));
            json.WriteString("capture_ref", captureRef);
            json.WriteString("capture_name", captureName);
        }

        /// <summary>Reports the released capture's saved output and uses the duration at cancellation when supplied.</summary>
        internal void Released(Utf8JsonWriter json, double? cancelledDuration)
        {
            Target(json);
            json.WriteNumber("elapsed_seconds", cancelledDuration ?? elapsed);
            json.WriteString("destination", destination);
            json.WriteString("export_error", exportError);
            json.WriteString("publication", destination != null ? "published" : exportError != null ? "failed" : "unpublished");
            json.WriteBoolean("ownership_released", true);
            json.WriteNumber("checkpoints_preserved", completedCheckpoints);
            json.WriteNumber("failed_checkpoints", failedCheckpoints);
            json.WriteNumber("skipped_checkpoints", skippedCheckpoints);
            json.WriteString("last_checkpoint_error", checkpointError);
            json.WriteBoolean("annotations_discarded", unsaved);
        }

        /// <summary>Writes coverage indicators for prehistory and dropped Tail frames.</summary>
        internal void Coverage(Utf8JsonWriter json)
        {
            json.WriteBoolean("short_prehistory", shortPrehistory);
            json.WriteNumber("tail_frame_drops", tailDrops);
            if (state == CaptureState.Frozen)
            {
                json.WriteNumber("completed_phases", completedPhases);
                json.WriteNumber("truncated_phases", truncatedPhases);
            }
        }

        /// <summary>Writes the capture, owner, counters, and storage state from the observation.</summary>
        internal void Recording(Utf8JsonWriter json)
        {
            Target(json);
            json.WriteBoolean("unsaved_annotations", unsaved);
            json.WriteString("annotation_error", annotationError);
            if (annotationError != null && annotationNative.HasValue) json.WriteNumber("annotation_hresult", annotationNative.Value);
            json.WriteBoolean("session_name_locked", sessionLocked);
            json.WriteBoolean("capture_name_locked", captureLocked);
            if (checkpoints.Enabled)
            {
                json.WriteNumber("checkpoint_interval", checkpoints.Interval);
                json.WriteNumber("checkpoint_limit", checkpoints.Limit);
            }
            else
            {
                json.WriteNull("checkpoint_interval");
                json.WriteNull("checkpoint_limit");
            }
            json.WriteBoolean("checkpoint_in_progress", checkpointWriting);
            json.WriteString("checkpoint_directory", checkpointDirectory);
            json.WriteBoolean("checkpoint_limit_reached", checkpoints.Enabled && completedCheckpoints == checkpoints.Limit);
            json.WriteNumber("completed_checkpoints", completedCheckpoints);
            json.WriteNumber("skipped_checkpoints", skippedCheckpoints);
            json.WriteNumber("failed_checkpoints", failedCheckpoints);
            if (nextCheckpoint.HasValue) json.WriteNumber("next_checkpoint_ticks", nextCheckpoint.Value);
            else json.WriteNull("next_checkpoint_ticks");
            json.WriteString("last_checkpoint_error", checkpointError);
            if (checkpointNative.HasValue) json.WriteNumber("last_checkpoint_hresult", checkpointNative.Value);
            json.WriteString("scenario", scenario ?? latest?.Display);
            json.WriteString("scenario_override", scenario);
            WriteContext("initial_context", initial);
            WriteContext("latest_context", latest);
            json.WriteNumber("scenario_transitions", transitions);
            json.WriteString("mode", captureId.HasValue ? mode.WireName() : null);
            void WriteContext(string key, ScenarioContext? observation)
            {
                if (!observation.HasValue) { json.WriteNull(key); return; }
                var value = observation.Value;
                json.WriteStartObject(key);
                json.WriteString("context", value.Context);
                json.WriteString("detection", value.Status);
                json.WriteString("title", value.Title);
                json.WriteEndObject();
            }
            json.WriteString("preset", captureId.HasValue ? "baseline" : null);
            json.WriteString("capture_started_at", captureStart?.ToString("O"));
            json.WriteNumber("elapsed_seconds", elapsed);
            if (requestedSeconds is long seconds)
            {
                json.WriteNumber("requested_duration_seconds", seconds);
                json.WriteNumber("start_ticks", runStart!.Value);
                json.WriteNumber("frequency_hz", frequency);
                if (runEnd is long cutoff)
                {
                    json.WriteNumber("cutoff_ticks", cutoff);
                    json.WriteString("run_cutoff_reason", runReason);
                    json.WriteNumber("overshoot_seconds", Math.Max(0, cutoff - runStart.Value - seconds * frequency) / (double)frequency);
                }
            }
            json.WriteNumber("segment", segment);
            json.WriteNumber("frames", frames);
            json.WriteNumber("total_frames", totalFrames);
            json.WriteNumber("frames_overwritten", lostFrames);
            json.WriteNumber("automatic_events_overwritten", lostEvents);
            json.WriteNumber("bookmarks_overwritten", lostBookmarks);
            json.WriteNumber("hitches", hitches);
            json.WriteNumber("bookmarks", bookmarks);
            json.WriteStartArray("active_phases");
            foreach (var phase in activePhases)
            {
                json.WriteStartObject();
                PhaseIdentity(json, phase);
                json.WriteString("label", phase.Marker.Label);
                json.WriteString("category", phase.Marker.Category);
                json.WriteString("start_marker_ref", phase.Marker.Reference);
                json.WriteNumber("start_segment", phase.Marker.Segment);
                json.WriteNumber("start_elapsed_seconds", phase.Marker.Elapsed);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteString("completion", completion);
            json.WriteString("destination", destination);
            json.WriteString("export_error", exportError);
            json.WriteString("owner", controller.HasValue ? "external" : captureId.HasValue ? "manual" : null);
            json.WriteString("controller_guid", controller?.ToString("D"));
            json.WriteString("controller_name", controllerName);
        }

        /// <summary>Writes session state, supplied request progress, and detailed provider status for live queries.</summary>
        internal void Write(Utf8JsonWriter json, ControlSettings settings, string keel, string game, string unity,
            long next, ControlRequest? pending, ControlReply? last, bool detailed = false)
        {
            json.WriteString("file_type", FileType);
            json.WriteString("schema_version", "1.0");
            json.WriteString("sounding_version", ProductVersion.Value);
            json.WriteString("session_started_at", start);
            json.WriteString("observed_at", observed);
            Recording(json);
            // A Freeze acknowledgement can precede cutoff. Its final counts belong to live Status.
            if (detailed && state == CaptureState.Frozen) Coverage(json);
            if (OutcomeWarning != null)
            {
                json.WritePropertyName("outcome_warning");
                OutcomeWarning.Write(json);
            }
            json.WriteBoolean("temporary_numbering", temporary);
            json.WriteString("recorder_state", state.ToString().ToLowerInvariant());
            json.WriteNumber("state_revision", Revision);
            if (transfer != null)
            {
                json.WriteStartObject("manual_takeover");
                json.WriteString("transferred_at", transfer.At);
                json.WriteString("previous_controller_guid", transfer.Previous);
                json.WriteString("recorder_state", transfer.State.ToString().ToLowerInvariant());
                json.WriteEndObject();
            }
            json.WriteBoolean("recording", state == CaptureState.Armed || state == CaptureState.Tail);
            json.WriteBoolean("can_arm", state == CaptureState.Idle);
            json.WriteBoolean("ready", true);
            json.WriteNull("readiness_reason");
            json.WriteNumber("poll_interval_ms", settings.Interval);
            json.WriteBoolean("external_control_enabled", settings.Enabled);
            json.WriteBoolean("saved_enabled", settings.Saved);
            json.WriteString("launch_override", settings.Override);
            json.WriteNumber("next_sequence", next);
            if (pending == null) json.WriteNull("pending_operation");
            else
            {
                json.WriteStartObject("pending_operation");
                pending.WriteIdentity(json);
                json.WriteEndObject();
            }
            if (last == null) json.WriteNull("last_completion");
            else
            {
                json.WriteStartObject("last_completion");
                last.Summary(json);
                json.WriteEndObject();
            }
            json.WriteStartObject("capabilities");
            json.WriteString("keel_version", keel);
            json.WriteString("game_version", game);
            json.WriteString("unity_version", unity);
            json.WriteString("capture_schema", "2.0");
            json.WriteString("checkpoint_schema", "2.0");
            json.WriteString("annotation_schema", "1.0");
            json.WriteBoolean("manual_control", true);
            json.WriteString("manual_mode", manualMode == RecordingMode.Continuous ? "continuous" : "freeze_on_hitch");
            json.WriteString("graphics_api", graphics);
            json.WriteString("compatibility", compatibility);
            json.WriteString("scripts_sha256", hash);
            json.WriteString("preset", "baseline");
            json.WriteString("external_mode", "continuous");
            json.WriteStartArray("recording_modes");
            json.WriteStringValue("continuous");
            json.WriteStringValue("freeze-on-hitch");
            json.WriteEndArray();
            json.WriteBoolean("controlled_verification_only", true);
            json.WriteBoolean("scheduled_cutoff", true);
            json.WriteNumber("checkpoint_min_seconds", 30);
            json.WriteNumber("checkpoint_max_count", 480);
            json.WriteStartArray("commands");
            foreach (string command in new[] { "start", "mark", "freeze", "stop", "finish", "cancel", "discard", "export",
                "status", "capabilities", "recover" })
                json.WriteStringValue(command);
            json.WriteEndArray();
            json.WriteString("measurement_state", frames > 0 ? "available" : "unverified");
            json.WriteString("measurement_reason", frames > 0 ? null : "no_frame_observed");
            json.WriteString("measurement", "frame_interval");
            // A transition stores the observed states. Only live queries need the full definitions.
            json.WriteNumber("phase_capacity", PhaseHistory.Capacity);
            json.WriteNumber("phase_depth_limit", PhaseHistory.DepthLimit);
            json.WriteNumber("frame_capacity", CaptureHistory.FrameCapacity);
            json.WriteNumber("bookmark_capacity", MarkerHistory.Capacity);
            json.WriteNumber("automatic_event_capacity", MarkerHistory.Capacity);
            Providers(json, detailed);
            json.WriteEndObject();
        }

        /// <summary>Reports initialization evidence without claiming that a frame has already been sampled.</summary>
        internal void StartCoverage(Utf8JsonWriter json)
        {
            json.WriteString("measurement_state", "unverified");
            json.WriteString("measurement_reason", "no_frame_observed");
            json.WriteString("gpu_timing_issue", limitation);
            Providers(json, false);
        }

        /// <summary>Serializes only copied counter values and catalog metadata on the file worker.</summary>
        private void Providers(Utf8JsonWriter json, bool detailed)
        {
            if (detailed || samples != null)
            {
                json.WriteStartArray("providers");
                for (Metric key = 0; key <= Metric.WorkingSet; key++)
                {
                    var sample = samples?[(int)key] ?? default;
                    bool limited = key == Metric.Gpu && sample.Value.HasValue && limitation != null;
                    json.WriteStartObject();
                    json.WriteString("id", key.ToString());
                    if (detailed)
                    {
                        var definition = CounterCatalog.Describe(key);
                        json.WriteString("source", definition.Source);
                        json.WriteString("name", definition.Name);
                        json.WriteString("unit", definition.Unit);
                        json.WriteString("cadence", definition.Cadence);
                    }
                    json.WriteString("state", limited ? "limited" : sample.Value.HasValue ? "available" :
                        sample.Reason == Missing.Unavailable || sample.Reason == Missing.NoSample ||
                        sample.Reason == Missing.UnverifiedPlatform
                            ? "unverified" : "unavailable");
                    json.WriteString("reason", limited ? limitation : sample.Value.HasValue ? null : sample.Reason.ToString());
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            }
        }

        /// <summary>Screens a prior handshake for replacement using its schema, session fields, and recorder state.</summary>
        internal static bool CanReplace(byte[] bytes)
        {
            try
            {
                using var doc = JsonDocument.Parse(bytes);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return false;
                var keys = new HashSet<string>();
                foreach (var item in root.EnumerateObject())
                    if (!keys.Add(item.Name)) return false;

                JsonElement Field(string key) => root.GetProperty(key);
                string? Text(string key) => Field(key).GetString();
                bool Id(string key) => Guid.TryParseExact(Text(key), "D", out var id) && id != Guid.Empty;
                bool NullableString(string key) => Field(key).ValueKind == JsonValueKind.Null ||
                    Field(key).ValueKind == JsonValueKind.String;

                // A newer minor can be read by clients. Replacing it here would drop unknown session data.
                if (Text("file_type") != FileType || Text("schema_version") != "1.0" ||
                    !Version.TryParse(Text("sounding_version"), out var version) || version.Revision < 0 || !Id("session_guid") ||
                    !Field("observed_at").TryGetDateTimeOffset(out _) ||
                    !Field("session_started_at").TryGetDateTimeOffset(out _) ||
                    !NullableString("session_name") || !NullableString("capture_name") ||
                    !Field("state_revision").TryGetInt64(out long revision) || revision < 1 ||
                    !Field("next_sequence").TryGetInt64(out long sequence) || sequence < 1 ||
                    !Field("external_control_enabled").GetBoolean() ||
                    !NullableString("controller_guid") || !NullableString("readiness_reason") ||
                    !NullableString("launch_override")) return false;
                foreach (string key in new[] { "pending_operation", "last_completion" })
                    if (!ValidProgress(Field(key), Field("session_guid").GetGuid(), key == "last_completion")) return false;
                var capabilities = Field("capabilities");
                if (capabilities.GetProperty("commands").ValueKind != JsonValueKind.Array ||
                    !Version.TryParse(capabilities.GetProperty("keel_version").GetString(), out _) ||
                    !Version.TryParse(capabilities.GetProperty("capture_schema").GetString(), out _)) return false;
                _ = Field("ready").GetBoolean();
                _ = Field("saved_enabled").GetBoolean();
                string? state = Text("recorder_state");
                string? session = Text("session_ref");
                if (Field("can_arm").GetBoolean() != (state == "idle") ||
                    Field("recording").GetBoolean() != (state == "armed" || state == "tail") ||
                    Field("temporary_numbering").GetBoolean() != (session?.StartsWith("TMP-", StringComparison.Ordinal) == true) ||
                    (session != null && !ValidSession(session, Field("session_guid").GetGuid()))) return false;
                if (state == "idle")
                    return Text("capture_guid") == null && Text("capture_ref") == null && Text("owner") == null && Text("controller_guid") == null;
                if (state != "armed" && state != "tail" && state != "frozen" && state != "writing" && state != "closing")
                    return false;
                string? capture = Text("capture_ref");
                return session != null && Id("capture_guid") && capture != null &&
                    capture.StartsWith(session + "-C", StringComparison.Ordinal) && Number(capture.Substring(session.Length + 2)) &&
                    (Text("owner") == "manual" && Text("controller_guid") == null ||
                     Text("owner") == "external" && Id("controller_guid"));
            }
            catch (Exception error) when (error is JsonException || error is InvalidOperationException ||
                error is KeyNotFoundException || error is FormatException) { return false; }
        }

        /// <summary>Preserves a damaged handshake when a request identity or retained completion is incomplete.</summary>
        private static bool ValidProgress(JsonElement entry, Guid session, bool completed)
        {
            if (entry.ValueKind == JsonValueKind.Null) return true;
            var keys = new HashSet<string>();
            foreach (var item in entry.EnumerateObject())
                if (!keys.Add(item.Name)) return false;
            JsonElement Field(string key) => entry.GetProperty(key);
            if (Field("session_guid").GetGuid() != session || Field("controller_guid").GetGuid() == Guid.Empty ||
                Field("request_guid").GetGuid() == Guid.Empty || Field("sequence").GetInt64() < 1 ||
                string.IsNullOrWhiteSpace(Field("command").GetString()) ||
                Field("capture_guid").ValueKind != JsonValueKind.Null && Field("capture_guid").GetGuid() == Guid.Empty)
                return false;
            if (!completed) return true;
            string? state = Field("recorder_state").GetString();
            if (state != "idle" && state != "armed" && state != "tail" && state != "writing" &&
                state != "closing" && state != "frozen") return false;
            if (Field("state_revision").GetInt64() < 1 || !Field("responded_at").TryGetDateTimeOffset(out _)) return false;
            string? reason = Field("reason_code").GetString();
            switch (Field("outcome").GetString())
            {
                case "succeeded": return reason == null;
                case "failed": case "rejected": case "busy": case "expired": case "unconfirmed": case "in_progress":
                    return !string.IsNullOrWhiteSpace(reason);
                default: return false;
            }
        }

        /// <summary>Accepts an allocated session reference or the temporary reference derived from its GUID.</summary>
        private static bool ValidSession(string reference, Guid id) =>
            reference == "TMP-" + id.ToString("N").Substring(0, 12).ToUpperInvariant() ||
            reference.StartsWith("S", StringComparison.Ordinal) && Number(reference.Substring(1));

        /// <summary>Checks that a positive reference number is in its canonical format with at least four digits.</summary>
        private static bool Number(string digits) =>
            long.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                out long n) && n > 0 && digits == n.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
    }
}
