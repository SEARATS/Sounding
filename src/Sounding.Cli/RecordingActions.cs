// Sounding · Recording commands
//
// Purpose
//   Control one recording across independent invocations, including confirmed release.
// Responsibilities
//   Check local arguments and selectors, submit one pinned operation, and report
//   its evidence independently of the recorder's current capture.
// Design references
//   Sections 15–18, 23–27, 33, 47, 57, 83, 93–94, 149, and 150.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sounding.Client;
using static Sounding.Cli.WireReport;

namespace Sounding.Cli;

internal sealed partial class LiveCommands
{
    /// <summary>Shares options with help and reserves the longer wait for publication.</summary>
    private Command[] RecordingActions()
    {
        Parameter controller = new("--controller", "Persistent workflow name.", "name", Default: "default");
        Parameter session = new("--session", "Require the current session to match this ID.", "session");
        Parameter capture = new("--capture", "Check the current capture. Local numbers require --session.", "capture");
        const string owned = "Use the controller that started the current recording.";
        Parameter[] settings = [
                 new("--session-name", "Set the session name before its destination locks.", "text", Limits: "64 text elements."),
                 new("--name", "Name this capture.", "text", Limits: "64 text elements."),
                 new("--scenario", "Override automatic scenario detection.", "text", Limits: "128 UTF-16 code units."),
                 new("--preset", "Select measurements. M2 provides baseline.", "preset", Default: "baseline",
                     Choices: ["baseline", "discovery", "focused"]),
                 new("--checkpoint-interval", "Enable periodic checkpoints.", "seconds", Unit: "seconds",
                     Limits: "At least 30 whole seconds.", Accept: s => long.TryParse(s, NumberStyles.None,
                         CultureInfo.InvariantCulture, out long n) && n >= 30),
                 new("--checkpoint-limit", "Requires --checkpoint-interval. Defaults to 30 when enabled.", "count",
                     Limits: "1 to 480.", Accept: s => int.TryParse(s, NumberStyles.None,
                         CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= 480)];
        return [
            new("run", "Convenience", "Record continuously, publish, verify SHA-256 and measurements, and finish in Idle.",
                [controller, session, Timeout with { Default = null, Description = "Wait per response. Defaults to 30 seconds, or 120 for publication." },
                 new("--duration", "Record for this many whole seconds on the game recorder clock.", "seconds",
                     Required: true, Unit: "seconds", Limits: "At least one second within the recorder clock range.",
                     Accept: s => long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out long n) && n > 0),
                 .. settings], ["idle"], "The selected controller owns the recording through validation.",
                ["sounding-cli run --duration 300", "sounding-cli run --duration 60 --checkpoint-interval 30 --verbose --json"],
                ["Ctrl+C during recording saves a shorter run when possible and returns 9 on successful release.",
                 "Recover uncertain requests before retrying. A forced exit leaves the in-game cutoff active."],
                ["start", "recover", "export", "validate", "finish"], MutateAsync),
            new("start", "Recording", "Initialize a recording and wait until it is Armed.",
                [controller, session, Timeout,
                 new("--mode", "Choose hitch handling.", "mode", Default: "continuous", Choices: ["continuous", "freeze-on-hitch"]),
                 .. settings],
                ["idle"], "The selected controller takes ownership on success.",
                ["sounding-cli start", "sounding-cli start --name Transit --checkpoint-interval 60 --checkpoint-limit 5"],
                ["Wait for success before beginning the workload."], ["mark", "stop", "recover"], MutateAsync),
            new("mark", "Recording", "Insert a bookmark or begin or end a nested investigation phase.",
                [controller, session, capture, Timeout,
                 new("--label", "Name a bookmark or phase, or match the innermost label on End.", "text",
                     Limits: "96 text elements.", ConflictsWith: "--phase"),
                 new("--category", "Group a bookmark or phase. Defaults to General.", "text",
                     Limits: "32 text elements.", ConflictsWith: "--end"),
                 new("--note", "Record a bookmark, opening, or closing note.", "text", Limits: "256 text elements."),
                 new("--begin", "Open a phase. Requires --label.", ConflictsWith: "--end"),
                 new("--end", "Close only the pinned innermost phase."),
                 new("--phase", "Require this phase ID on End.", "P0001")],
                ["armed", "tail"], owned, ["sounding-cli mark", "sounding-cli mark --begin --label Transit",
                 "sounding-cli mark --end --phase P0001"], ["Use IDs for repeated labels."], ["status", "stop"], MutateAsync),
            new("freeze", "Recording", "Start or retain the two-second tail and wait for this capture to reach Frozen.",
                [controller, session, capture, Timeout], ["armed", "tail", "frozen"], owned,
                ["sounding-cli freeze", "sounding-cli freeze --capture S42-C3 --json"],
                ["Freeze keeps ownership and does not export. A timeout leaves the tail running."],
                ["export", "stop", "cancel", "wait"], MutateAsync),
            new("stop", "Recording", "Stop immediately and publish, retry a failure, or verify existing output.",
                [controller, session, capture, Timeout with { Default = "120" }], ["armed", "tail", "frozen"], owned,
                ["sounding-cli stop --timeout 180"], ["Stop retains ownership. Recover an uncertain result before retrying."],
                ["finish", "recover", "validate"], MutateAsync),
            new("finish", "Recording", "Release a published recording and wait for Idle.",
                [controller, session, capture, Timeout], ["frozen"], owned, ["sounding-cli finish --capture S42-C3"],
                ["Resolve all annotation edits before release."], ["stop", "recover", "start"], MutateAsync),
            new("cancel", "Recording", "Abandon an active recording before cutoff and wait for cleanup.",
                [controller, session, capture, Timeout], ["armed", "tail"], owned,
                ["sounding-cli cancel", "sounding-cli cancel --capture S42-C3 --yes --json"],
                ["Unsaved data is lost. Completed checkpoints remain. JSON and redirected input require --yes."],
                ["freeze", "discard", "recover"], MutateAsync, RequiresConfirmation: true),
            new("discard", "Recording", "Release a Frozen recording and abandon unsaved annotation edits.",
                [controller, session, capture, Timeout], ["frozen"], owned,
                ["sounding-cli discard", "sounding-cli discard --capture S42-C3 --yes --json"],
                ["Saved files remain. JSON and redirected input require --yes. Prefer Finish after saving."],
                ["export", "finish", "cancel"], MutateAsync, RequiresConfirmation: true),
            new("export", "Convenience", "Publish the owned Frozen capture or verify its existing publication.",
                [controller, session, capture, Timeout with { Default = "120" }], ["frozen"], owned,
                ["sounding-cli export", "sounding-cli export --capture S42-C3 --verbose --json"],
                ["Recover an uncertain result before retrying. Validate and Finish separately."],
                ["freeze", "validate", "finish", "recover"], MutateAsync)
        ];
    }

    /// <summary>Validates command arguments before discovery. Never retargets a previously selected capture.</summary>
    private async Task<Report> MutateAsync(Invocation call, CancellationToken token)
    {
        string command = call.Arguments.Command.Name;
        var values = call.Arguments.Values;
        string? Get(string key) => values.GetValueOrDefault(key);
        var (session, capture) = RecorderWait.Select(call);
        StartOptions? start = null;
        MarkOptions? mark = null;
        SessionSnapshot? snapshot = null;
        Installation? installation = null;
        try
        {
            ControllerStore.ValidateName(values["--controller"]);
            if (command is "start" or "run")
            {
                start = new(Get("--session-name"), Get("--name"), Get("--scenario"), Get("--mode") ?? "continuous", values["--preset"],
                    Get("--checkpoint-interval") is string seconds ? long.Parse(seconds, CultureInfo.InvariantCulture) : null,
                    Get("--checkpoint-limit") is string count ? int.Parse(count, CultureInfo.InvariantCulture) : null,
                    Get("--duration") is string duration ? long.Parse(duration, CultureInfo.InvariantCulture) : null);
                start.Validate();
            }
            if (command == "mark")
            {
                mark = new(Get("--label"), Get("--category"), Get("--note"), values.ContainsKey("--begin"),
                    values.ContainsKey("--end"), Get("--phase"));
                mark.Validate();
            }
            installation = discover();
            snapshot = await new ControlClient(installation, Guid.NewGuid()).ReadSnapshotAsync(token);
            if (!snapshot.Enabled || !snapshot.Ready)
                return Unavailable(!snapshot.Enabled ? "external_control_disabled" : "startup_in_progress");
            var target = TargetOf(snapshot.Data);
            if (session is not (null or "current") && session != target.SessionRef && session != snapshot.SessionId.ToString("D"))
                throw new ClientException("session_mismatch", "The running session does not match the selection.");
            if (capture is not (null or "current") && capture != target.CaptureRef &&
                capture != target.CaptureRef?.Split('-').Last() && capture != snapshot.CaptureId?.ToString("D"))
                throw new ClientException("capture_mismatch", "The current capture does not match the selection.");
            bool release = call.Arguments.Command.RequiresConfirmation;
            if (release && snapshot.State == "idle")
                throw new ClientException("invalid_recorder_state", "No current capture.");
            var client = release
                ? ControlClient.OpenExisting(installation, values["--controller"]) ??
                    throw new ClientException(snapshot.Owner == "manual" ? "manual_control_active" : "controller_mismatch",
                        "Select the current owner before confirming release.")
                : ControlClient.Open(installation, values["--controller"]);
            if (command == "run")
                return await new TimedRun(call, installation, client, start!,
                    Get("--timeout") == null ? null : Limit(call)).ExecuteAsync(snapshot, token, observePlayer);
            var timeout = Limit(call);
            if (release)
            {
                client.CheckAction(snapshot, command);
                string warning = values.ContainsKey("--yes") ? "" : ReleaseWarning(command, snapshot);
                return await call.ConfirmAsync(warning, async consent =>
                {
                    var result = command == "cancel"
                        ? await client.CancelAsync(snapshot, true, timeout, consent)
                        : await client.DiscardAsync(snapshot, true, timeout, consent);
                    return ActionReport(command, snapshot, result, call.Verbose);
                }, token);
            }
            var exchange = await (command switch
            {
                "start" => client.StartAsync(snapshot, start, timeout, token),
                "mark" => client.MarkAsync(snapshot, mark, timeout, token),
                "freeze" => client.FreezeAsync(snapshot, timeout, token),
                "export" => client.ExportAsync(snapshot, timeout, token),
                "stop" => client.StopAsync(snapshot, timeout, token),
                "finish" => client.FinishAsync(snapshot, timeout, token),
                _ => throw new InvalidOperationException()
            });
            if (command == "freeze" && exchange.Outcome == "succeeded" &&
                exchange.Response is { } reply && (Text(reply, "recorder_state") != "frozen" || exchange.Replayed))
                return await new RecorderWait(call, () => installation, snapshot, exchange)
                    .RunAsync(timeout - exchange.ResponseElapsed, token);
            return ActionReport(command, snapshot, exchange, call.Verbose);
        }
        catch (ClientException e) when (e.Code == "invalid_parameters")
        {
            throw new UsageError(e.Code, e.Message, $"Run sounding-cli help {command} for usage.");
        }
        catch (ClientException e) when (e.Code is "invalid_session_data" or "session_unavailable" or
            "protocol_incompatible" || installation == null && e.Code == "path_not_found")
        {
            return Unavailable(e.Code);
        }
        catch (ClientException e) when (snapshot != null && e.Code is "finalization_in_progress" or "export_in_progress")
        {
            return Inspection.LastKnown(snapshot, new Report(Outcome.Busy, e.Code, e.Message));
        }
        catch (ClientException e) when (snapshot != null && e.Code is "session_mismatch" or "capture_mismatch" or
            "invalid_recorder_state" or "manual_control_active" or "controller_mismatch" or "recorder_not_ready" or
            "phase_mismatch" or "no_active_phase" or "state_revision_mismatch")
        {
            return Inspection.LastKnown(snapshot, new Report(Outcome.Rejected, e.Code, e.Message,
                "Check sounding-cli status --live before selecting a new target."));
        }
    }

    /// <summary>Describes the pinned observation without prompting on missing loss information.</summary>
    private static string ReleaseWarning(string command, SessionSnapshot snapshot)
    {
        var data = snapshot.Data;
        if (!data.TryGetProperty("elapsed_seconds", out var time) || time.ValueKind != JsonValueKind.Number ||
            !time.TryGetDouble(out double seconds) || !double.IsFinite(seconds) || seconds < 0 ||
            !data.TryGetProperty("completed_checkpoints", out var count) || count.ValueKind != JsonValueKind.Number ||
            !count.TryGetInt32(out int saved) || saved < 0)
            throw new ClientException("invalid_session_data", "Missing recording duration or checkpoint count.");
        string description = $"{TargetOf(data).CaptureRef} • {seconds:0.###} s • {saved} completed checkpoints preserved.";
        if (command == "cancel")
        {
            if (!data.TryGetProperty("active_phases", out var phases) || phases.ValueKind != JsonValueKind.Array)
                throw new ClientException("invalid_session_data", "Missing active phases.");
            var active = phases.EnumerateArray().Select(p => Text(p, "phase_id") + " " + Text(p, "label"));
            string list = phases.GetArrayLength() == 0 ? "none" : string.Join(", ", active);
            return $"Cancel {description} Active phases • {list}. " +
                "All unsaved recording data will be lost without a final export.";
        }
        bool dirty = ControlClient.HasEdits(snapshot);
        string publication = Text(data, "destination") != null
            ? "The published recording stays on disk." + (dirty ? "" : " Prefer Finish.")
            : (Text(data, "export_error") != null ? "Export failed." : "Unpublished.") + " The unsaved recording will be lost.";
        string edits = dirty ? "Unsaved annotations will be lost." : "No unsaved annotations.";
        return $"Discard {description} {publication} {edits} Saved annotations remain.";
    }

    /// <summary>Summarizes the verified cutoff independently of when the tail was initiated.</summary>
    internal static string FrozenSummary(JsonObject fields) =>
        $"{fields["elapsed_seconds"]} s • short prehistory {fields["short_prehistory"]} • " +
        $"{fields["tail_frame_drops"]} tail frames dropped • {fields["truncated_phases"]} phases truncated";

    /// <summary>Keeps released targets, historical observations, and uncertain submissions distinct.</summary>
    private static Report ActionReport(string command, SessionSnapshot snapshot, Exchange exchange, bool verbose)
    {
        var report = FromExchange(exchange);
        var selected = TargetOf(snapshot.Data);
        Target target = command == "start" ? selected with { CaptureGuid = null, CaptureRef = null, CaptureName = null } : selected;
        Observation observation = new(selected, snapshot.State, snapshot.Revision, snapshot.ObservedAt,
            ObservationSource.SessionSnapshot);
        var fields = new JsonObject();
        if (exchange.Response is { } reply)
        {
            var result = reply.GetProperty("result");
            fields = Inspection.Recording(result);
            bool identified = result.TryGetProperty("session_guid", out _);
            if (identified) target = TargetOf(result);
            string state = reply.GetProperty("recorder_state").GetString()!;
            var current = !identified ? new Target(snapshot.SessionId, null, null, null, null, null) :
                state == "idle" ? target with { CaptureGuid = null, CaptureRef = null, CaptureName = null } : target;
            observation = new(current, state, reply.GetProperty("state_revision").GetInt64(),
                reply.GetProperty("responded_at").GetDateTimeOffset(),
                exchange.Replayed ? ObservationSource.RetainedResponse : ObservationSource.LiveResponse);
        }
        var requests = Requests(exchange);
        var evidence = new Evidence(target, observation, requests).Compose(fields);
        string summary = $"{target.CaptureRef ?? target.SessionRef ?? "Session"} • {observation.RecorderState} • {report.Message}";
        if (report.Outcome == Outcome.Succeeded)
        {
            summary += command switch
            {
                "start" => $" • {fields["mode"]} • {fields["preset"]} • controller {fields["controller_name"] ?? fields["controller_guid"]}" +
                    (fields["checkpoint_interval"] is { } interval ? $" • checkpoints every {interval} s, limit {fields["checkpoint_limit"]}" : " • checkpoints off"),
                "mark" => $" • {fields["marker_ref"]} {fields["label"]} • {fields["elapsed_seconds"]} s" +
                    (fields["phase_id"] is { } phase ? $" • {fields["phase_action"]} {phase} at depth {fields["depth"]}" : ""),
                "freeze" => " • " + FrozenSummary(fields),
                "cancel" or "discard" => $" • {fields["elapsed_seconds"]} s • {fields["publication"]} • ownership released" +
                    $" • {fields["checkpoints_preserved"]} checkpoints preserved • {fields["failed_checkpoints"]} failed" +
                    (command == "discard" ? $" • unsaved annotations discarded {fields["annotations_discarded"]}" : ""),
                "export" => $" • {fields["elapsed_seconds"]} s • {fields["format"]} • {fields["destination"]}" +
                    $" • checksums generated {fields["checksums_generated"]} • owner {fields["owner"]}",
                "stop" => $" • {fields["destination"]} • {fields["completion"]} • {fields["total_frames"]} frames, " +
                    $"{fields["hitches"]} hitches, {fields["bookmarks"]} bookmarks, {fields["completed_phases"]} completed phases, " +
                    $"{fields["truncated_phases"]} truncated phases, and {fields["completed_checkpoints"]} checkpoints",
                _ => ""
            };
        }
        else summary = $"{target.CaptureRef ?? target.SessionRef ?? "Session"} • {observation.RecorderState} ({observation.Source})";
        if (exchange.RecoveryRequired) summary += $" • recover request {exchange.Request.RequestId:D}";
        return report with
        {
            Result = evidence, Text = summary, VerboseText = verbose ? Inspection.Verbose(evidence) : null,
            RecoveryRequired = exchange.RecoveryRequired,
            Guidance = exchange.RecoveryRequired ? "Run sounding-cli recover with the same controller before retrying." : report.Guidance
        };
    }
}
