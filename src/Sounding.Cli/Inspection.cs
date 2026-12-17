// Sounding · Status and Capabilities reports
//
// Purpose
//   Keep the source, observation time, build, and recorder identities together.
// Responsibilities
//   Render only selected wire fields, distinguish offline discovery from live
//   verification, and describe existing measurements without starting a capture.
// Design references
//   Sections 29–31, 68, 93–94, and 146.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sounding.Client;
using static Sounding.Cli.WireReport;

namespace Sounding.Cli;

internal static class Inspection
{
    private static readonly string[] ProgressFields =
        ["command", "session_guid", "request_guid", "sequence", "controller_guid", "capture_guid",
         "responded_at", "outcome", "reason_code", "recorder_state", "state_revision"];

    /// <summary>Builds all ten fields from the same validated generation.</summary>
    internal static Observation ObservationOf(SessionSnapshot snapshot, bool live) =>
        new(TargetOf(snapshot.Data), snapshot.State, snapshot.Revision, snapshot.ObservedAt,
            live ? ObservationSource.LiveResponse : ObservationSource.SessionSnapshot);

    /// <summary>Attaches stale evidence separately from the failure of a requested live check.</summary>
    internal static Report LastKnown(SessionSnapshot snapshot, Report failure, Exchange? query = null) =>
        failure with
        {
            Result = new Evidence(Recorder: ObservationOf(snapshot, false), Requests: Requests(query))
                .Compose(new ProbeResult(Responsive: (bool?)null)),
            Text = $"Last known • {snapshot.State} at {snapshot.ObservedAt:O} • live state unverified",
            Guidance = failure.Guidance ?? "Check for a running session and retry the live query."
        };

    /// <summary>Shows only support identifiable from installed metadata, without treating it as runtime evidence.</summary>
    internal static Report Offline(Invocation call, Installation? game)
    {
        var installed = game?.LocalPackageVersion()?.ToString();
        bool known = installed == ControlClient.Version;
        string summary = installed == null ? "Client only • no plugin identified" :
            $"Local plugin {installed} • runtime unverified";
        var commands = call.Commands.Select(c => c.Name).ToArray();
        var fields = new OfflineCapabilities(
            Source: installed == null ? "client_only" : "installed_package",
            ClientVersion: ControlClient.Version, InstalledVersion: installed, CliCommands: commands,
            Protocol: "1.0", CaptureSchema: known ? "2.0" : null,
            ReadSchemas: known ? new[] { "1.0", "1.1", "2.0" } : null,
            RecordingModes: known ? new[] { "continuous", "freeze-on-hitch" } : null,
            Presets: known ? new[] { "baseline" } : null,
            MeasurementState: "unverified", MeasurementReason: "no_observation");
        return new Report(Outcome.Succeeded, null, summary)
        {
            Result = fields,
            Text = $"{summary}{Environment.NewLine}CLI {ControlClient.Version} • {string.Join(", ", commands)}" +
                (known ? $"{Environment.NewLine}Capture 2.0 • baseline • continuous, freeze-on-hitch" : ""),
            VerboseText = "External Control protocol 1.0 • no runtime measurements verified"
        };
    }

    /// <summary>Selects recording fields shared by Status and recovered commands, including released targets.</summary>
    internal static JsonObject Recording(JsonElement data)
    {
        var fields = Fields(data, "session_started_at", "capture_started_at", "session_name_locked", "capture_name_locked",
            "scenario", "scenario_override", "scenario_transitions", "mode", "preset", "owner", "controller_guid",
            "controller_name", "elapsed_seconds", "segment", "frames", "total_frames", "frames_overwritten",
            "requested_duration_seconds", "overshoot_seconds", "run_cutoff_reason", "start_ticks", "cutoff_ticks", "frequency_hz",
            "automatic_events_overwritten", "bookmarks_overwritten", "hitches", "bookmarks", "short_prehistory",
            "tail_frame_drops", "checkpoint_interval", "checkpoint_limit", "checkpoint_limit_reached",
            "checkpoint_in_progress", "checkpoint_directory", "completed_checkpoints", "skipped_checkpoints", "failed_checkpoints",
            "last_checkpoint_error", "last_checkpoint_hresult", "next_checkpoint_ticks", "completion", "destination",
            "export_error", "unsaved_annotations", "annotation_error", "annotation_hresult", "publication",
            "checkpoints_preserved", "ownership_released", "annotations_discarded", "phase_id", "phase_action",
            "parent_phase_id", "depth", "marker_ref", "label", "category", "note", "created_at", "received_at",
            "applied_at", "origin", "frame", "mission_status", "mission_seconds", "requested_compression",
            "completed_phases", "truncated_phases", "measurement_state", "measurement_reason", "gpu_timing_issue",
            "format", "checksums_generated", "expected_state_revision");
        if (data.TryGetProperty("providers", out _)) fields["providers"] = Providers(data);
        if (data.TryGetProperty("active_phases", out var active) && active.ValueKind == JsonValueKind.Array)
        {
            var phases = new JsonArray();
            foreach (var phase in active.EnumerateArray())
                if (phase.ValueKind == JsonValueKind.Object)
                    phases.Add((JsonNode)Fields(phase, "phase_id", "parent_phase_id", "depth", "label", "category",
                        "start_marker_ref", "start_segment", "start_elapsed_seconds"));
            fields["active_phases"] = phases;
        }
        foreach (var name in new[] { "initial_context", "latest_context", "manual_takeover" })
            if (data.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Object)
                fields[name] = Fields(item, "context", "detection", "title", "transferred_at",
                    "previous_controller_guid", "recorder_state");
        return fields;
    }

    /// <summary>Limits actions to the recorder's advertised commands and the current owner's eligibility.</summary>
    private static string[] Actions(SessionSnapshot snapshot, string[] supported)
    {
        if (!snapshot.Ready || !snapshot.Enabled ||
            snapshot.Data.GetProperty("pending_operation").ValueKind != JsonValueKind.Null) return [];
        string[] possible = snapshot.State switch
        {
            "idle" when snapshot.Data.GetProperty("can_arm").GetBoolean() => ["start"],
            "armed" or "tail" when snapshot.Owner == "external" => ["mark", "freeze", "stop", "cancel"],
            "frozen" when snapshot.Owner == "external" => Text(snapshot.Data, "destination") != null &&
                snapshot.Data.TryGetProperty("unsaved_annotations", out var dirty) && dirty.ValueKind == JsonValueKind.False
                    ? ["export", "finish", "discard", "stop", "freeze"] : ["export", "discard", "stop", "freeze"],
            _ => []
        };
        return possible.Intersect(supported).ToArray();
    }

    /// <summary>Preserves the provider's classification, including valid zero samples and unusable counters.</summary>
    internal static JsonArray Providers(JsonElement caps)
    {
        var values = new JsonArray();
        if (caps.TryGetProperty("providers", out var providers) && providers.ValueKind == JsonValueKind.Array)
        {
            foreach (var provider in providers.EnumerateArray())
            {
                if (provider.ValueKind != JsonValueKind.Object || Text(provider, "id") == null) continue;
                var row = Fields(provider, "id", "source", "name", "unit", "cadence", "state", "reason");
                if (Text(provider, "state") is not ("available" or "limited" or "unavailable" or
                    "unsupported" or "disabled" or "unverified"))
                {
                    row["state"] = "unverified";
                    row["reason"] = "unknown_provider_state";
                }
                values.Add((JsonNode)row);
            }
        }
        return values;
    }

    /// <summary>Formats either a transition snapshot or a fresh matching answer without a second exchange.</summary>
    internal static Report Describe(Invocation call, SessionSnapshot snapshot, Exchange? query = null)
    {
        bool live = query != null;
        bool capabilities = call.Arguments.Command.Name == "capabilities";
        var data = snapshot.Data;
        var caps = data.GetProperty("capabilities");
        var commands = caps.GetProperty("commands").EnumerateArray()
            .Select(c => c.GetString()!).Where(s => s.All(ch => char.IsAsciiLetterLower(ch) || ch == '_')).ToArray();
        var current = ObservationOf(snapshot, live);
        string source = live ? "Live response" : "Last-known snapshot";
        var age = (DateTimeOffset.UtcNow - snapshot.ObservedAt).TotalSeconds;
        string availability = !snapshot.Enabled ? "disabled" : !snapshot.Ready ? "initializing" :
            live ? "responsive" : "unverified";
        var result = new Evidence(Recorder: current, Requests: Requests(query)).Compose(new SnapshotResult(
            Availability: availability, ClientVersion: ControlClient.Version,
            SoundingVersion: Text(data, "sounding_version"), ProtocolVersion: Text(data, "schema_version"),
            ObservationAgeSeconds: Math.Round(age, 3), snapshot.Ready, ExternalControlEnabled: snapshot.Enabled,
            Configuration: Fields(data, "saved_enabled", "launch_override", "poll_interval_ms", "readiness_reason",
                "temporary_numbering", "can_arm", "recording", "mode", "preset")));
        var description = Fields(caps, "keel_version", "game_version", "unity_version", "capture_schema",
            "checkpoint_schema", "annotation_schema", "manual_control", "manual_mode", "graphics_api",
            "compatibility", "scripts_sha256", "preset", "external_mode", "controlled_verification_only",
            "measurement_state", "measurement_reason", "measurement", "phase_capacity", "phase_depth_limit",
            "frame_capacity", "bookmark_capacity", "automatic_event_capacity", "checkpoint_min_seconds",
            "checkpoint_max_count", "scheduled_cutoff");
        description["commands"] = JsonSerializer.SerializeToNode(commands, Report.Json.StringArray);
        description["providers"] = Providers(caps);
        if (caps.TryGetProperty("recording_modes", out var modes) && modes.ValueKind == JsonValueKind.Array)
            description["recording_modes"] = JsonSerializer.SerializeToNode(modes.EnumerateArray()
                .Where(m => m.ValueKind == JsonValueKind.String && m.GetString() is "continuous" or "freeze-on-hitch")
                .Select(m => m.GetString()!).ToArray(), Report.Json.StringArray);
        result["capabilities"] = description;
        var text = new StringBuilder().Append($"{source} • {snapshot.ObservedAt:O} • {age:F1} s old")
            .AppendLine().Append($"External Control {availability} • recorder {snapshot.State}");
        if (capabilities)
        {
            result["cli_commands"] = JsonSerializer.SerializeToNode(call.Commands.Select(c => c.Name).ToArray(), Report.Json.StringArray);
            result["client_platform"] = OperatingSystem.IsWindows() ? "windows" :
                OperatingSystem.IsLinux() ? "linux" : "other";
            result["cli_parameters"] = JsonSerializer.SerializeToNode(call.Commands.ToDictionary(
                c => c.Name, c => c.Options().Select(o => o.Name).ToArray()), Report.Json.CommandOptions);
            if (Text(data, "sounding_version") == ControlClient.Version)
                description["read_schemas"] = new JsonArray("1.0", "1.1", "2.0");
            text.AppendLine().Append($"Sounding {result["sounding_version"]} • Keel {description["keel_version"]} • " +
                $"protocol {result["protocol_version"]} • capture {description["capture_schema"]}")
                .AppendLine().Append($"Game {description["game_version"]} • Unity {description["unity_version"]} • {description["graphics_api"]}")
                .AppendLine().Append($"Commands  {string.Join(", ", commands)}")
                .AppendLine().Append($"Preset  {description["preset"]} • modes {Join(description["recording_modes"])}")
                .AppendLine().Append($"Frames  {description["measurement_state"]} {description["measurement_reason"]}")
                .AppendLine().Append($"Capacity  {description["frame_capacity"]} frames • {description["phase_capacity"]} phases");
            foreach (var provider in description["providers"]!.AsArray())
                text.AppendLine().Append($"  {provider!["id"]}  {provider["state"]} {provider["reason"]}".TrimEnd());
            if (description["controlled_verification_only"]?.ToString() == "true")
                text.AppendLine().Append("External Control is for controlled verification only.");
        }
        else
        {
            var actions = Actions(snapshot, commands);
            result["owner_actions"] = JsonSerializer.SerializeToNode(actions, Report.Json.StringArray);
            result["recording"] = Recording(data);
            result["next_sequence"] = snapshot.NextSequence;
            foreach (string field in new[] { "pending_operation", "last_completion" })
            {
                var entry = data.GetProperty(field);
                result[field] = entry.ValueKind == JsonValueKind.Null ? null : Fields(entry, ProgressFields);
            }
            if (data.TryGetProperty("outcome_warning", out var warning) && warning.ValueKind == JsonValueKind.Object)
            {
                result["outcome_warning"] = Fields(warning, "code", "source", "message", "guidance");
                text.AppendLine().Append(Text(warning, "message")).Append(' ').Append(Text(warning, "guidance"));
            }
            text.AppendLine().Append($"Session {current.SessionRef ?? "Unassigned"} • {current.SessionName ?? "Unnamed"}" +
                $" • owner {snapshot.Owner ?? "none"} • ready {snapshot.Ready}");
            if (snapshot.CaptureId != null)
            {
                var rec = result["recording"]!;
                text.AppendLine().Append($"Capture {current.CaptureRef} • {current.CaptureName ?? "Unnamed"} • {rec["scenario"]}")
                    .AppendLine().Append($"{rec["mode"]} • {rec["preset"]} • {rec["elapsed_seconds"]} s");
                if (rec["active_phases"] is JsonArray phases)
                    foreach (var phase in phases) text.AppendLine().Append($"  {phase!["depth"]}  {phase["phase_id"]}  {phase["label"]}");
                text.AppendLine().Append($"Checkpoints  {rec["completed_checkpoints"] ?? 0} complete • " +
                    (rec["checkpoint_interval"] == null ? "off" : $"every {rec["checkpoint_interval"]} s") +
                    (rec["checkpoint_in_progress"]?.ToString() == "true" ? " • writing" : "") +
                    (rec["last_checkpoint_error"] == null ? "" : $" • {rec["last_checkpoint_error"]}"))
                    .AppendLine().Append($"Export  {rec["destination"] ?? rec["export_error"] ?? "unpublished"}");
            }
            if (result["pending_operation"] is { } pending) text.AppendLine().Append($"Pending  {pending["command"]}");
            if (result["last_completion"] is { } last)
                text.AppendLine().Append($"Last  {last["command"]} {last["outcome"]} {last["reason_code"]}".TrimEnd());
            text.AppendLine().Append($"Owner actions  {(actions.Length == 0 ? "none" : string.Join(", ", actions))}");
            if (snapshot.Owner == "manual") text.AppendLine().Append("Use the in-game controls for this recording.");
            if (Text(data, "export_error") != null)
                text.AppendLine().Append("Keep the frozen recording and check the destination before retrying Export.");
        }
        var report = query == null ? new Report(Outcome.Succeeded, null, source) : FromExchange(query);
        return report with
        {
            Result = result, Text = text.ToString(), Message = source,
            VerboseText = call.Verbose ? Verbose(result) : null
        };
    }

    /// <summary>Joins capability names without JSON quoting or a terminal formatting dependency.</summary>
    private static string Join(JsonNode? values) => values is JsonArray list ? string.Join(", ", list) : "unreported";

    /// <summary>Renders all selected fields with their group names for troubleshooting in a plain terminal.</summary>
    internal static string Verbose(JsonObject result)
    {
        var text = new StringBuilder();
        void Append(string name, JsonNode? value)
        {
            if (value is JsonObject group)
                foreach (var item in group) Append($"{name}.{item.Key}", item.Value);
            else if (value is JsonArray array)
                for (int i = 0; i < array.Count; i++) Append($"{name}[{i}]", array[i]);
            else text.AppendLine($"{name}  {value?.ToString() ?? "—"}");
        }
        foreach (var item in result) Append(item.Key, item.Value);
        return text.ToString().TrimEnd();
    }
}
