// Sounding · Recording commands
//
// Purpose
//   Start, mark, publish, and release one recording across independent invocations.
// Responsibilities
//   Check local arguments and selectors, submit one pinned operation, and report
//   its evidence independently of the recorder's current capture.
// Design references
//   Sections 15–18, 24–25, 33, 57, 93–94, and 149.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sounding.Client;
using static Sounding.Cli.WireReport;

namespace Sounding.Cli;

internal sealed partial class LiveCommands
{
    /// <summary>Shares options with help and keeps the longer publication wait specific to Stop.</summary>
    private Command[] RecordingActions()
    {
        Parameter controller = new("--controller", "Persistent workflow name.", "name", Default: "default");
        Parameter session = new("--session", "Require the current session to match this ID.", "session");
        Parameter capture = new("--capture", "Check the current capture. Local numbers require --session.", "capture");
        const string owned = "Use the controller that started the current recording.";
        return [
            new("start", "Recording", "Initialize a recording and wait until it is Armed.",
                [controller, session, Timeout,
                 new("--session-name", "Set the session name before its destination locks.", "text", Limits: "64 text elements."),
                 new("--name", "Name this capture.", "text", Limits: "64 text elements."),
                 new("--scenario", "Override automatic scenario detection.", "text", Limits: "128 UTF-16 code units."),
                 new("--mode", "Choose hitch handling.", "mode", Default: "continuous", Choices: ["continuous", "freeze-on-hitch"]),
                 new("--preset", "Select measurements. M2 provides baseline.", "preset", Default: "baseline",
                     Choices: ["baseline", "discovery", "focused"]),
                 new("--checkpoint-interval", "Enable periodic checkpoints.", "seconds", Unit: "seconds",
                     Limits: "At least 30 whole seconds.", Accept: s => long.TryParse(s, NumberStyles.None,
                         CultureInfo.InvariantCulture, out long n) && n >= 30),
                 new("--checkpoint-limit", "Requires --checkpoint-interval. Defaults to 30 when enabled.", "count",
                     Limits: "1 to 480.", Accept: s => int.TryParse(s, NumberStyles.None,
                         CultureInfo.InvariantCulture, out int n) && n is >= 1 and <= 480)],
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
            new("stop", "Recording", "Stop immediately and publish, retry a failure, or verify existing output.",
                [controller, session, capture, Timeout with { Default = "120" }], ["armed", "tail", "frozen"], owned,
                ["sounding-cli stop --timeout 180"], ["Stop retains ownership. Recover an uncertain result before retrying."],
                ["finish", "recover", "validate"], MutateAsync),
            new("finish", "Recording", "Release a published recording and wait for Idle.",
                [controller, session, capture, Timeout], ["frozen"], owned, ["sounding-cli finish --capture S42-C3"],
                ["Resolve all annotation edits before release."], ["stop", "recover", "start"], MutateAsync)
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
            if (command == "start")
            {
                start = new(Get("--session-name"), Get("--name"), Get("--scenario"), values["--mode"], values["--preset"],
                    Get("--checkpoint-interval") is string seconds ? long.Parse(seconds, CultureInfo.InvariantCulture) : null,
                    Get("--checkpoint-limit") is string count ? int.Parse(count, CultureInfo.InvariantCulture) : null);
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
            var client = ControlClient.Open(installation, values["--controller"]);
            var timeout = Limit(call);
            var exchange = await (command switch
            {
                "start" => client.StartAsync(snapshot, start, timeout, token),
                "mark" => client.MarkAsync(snapshot, mark, timeout, token),
                "stop" => client.StopAsync(snapshot, timeout, token),
                "finish" => client.FinishAsync(snapshot, timeout, token),
                _ => throw new InvalidOperationException()
            });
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
        catch (ClientException e) when (snapshot != null && e.Code is "session_mismatch" or "capture_mismatch" or
            "invalid_recorder_state" or "manual_control_active" or "controller_mismatch" or "recorder_not_ready" or
            "phase_mismatch" or "no_active_phase")
        {
            return Inspection.LastKnown(snapshot, new Report(Outcome.Rejected, e.Code, e.Message,
                "Check sounding-cli status --live before selecting a new target."));
        }
    }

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
