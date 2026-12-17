// Sounding · Timed recording coordinator
//
// Purpose
//   Follow one continuous capture from successful Start through verified release.
// Responsibilities
//   Leave scheduling to the game. Pin every action, check the exact publication,
//   and keep interruption, recovery, saved evidence, and recorder state distinct.
// Design references
//   Sections 44–47, 50–51, 82, 88, and 151.

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sounding.Client;
using static Sounding.Cli.WireReport;

namespace Sounding.Cli;

internal sealed class TimedRun(Invocation call, Installation game, ControlClient client, StartOptions options,
    TimeSpan? timeout)
{
    private readonly List<RequestIdentity> requests = [];
    private readonly List<Diagnostic> warnings = [];
    private readonly long duration = options.DurationSeconds!.Value;
    private readonly JsonObject fields = new()
    {
        ["mode"] = options.Mode, ["preset"] = options.Preset,
        ["requested_duration_seconds"] = options.DurationSeconds,
        ["actual_duration_seconds"] = null, ["overshoot_seconds"] = null,
        ["publication"] = "not_attempted", ["validation"] = null,
        ["checksums_verified"] = false, ["released"] = false, ["idle_confirmed"] = false
    };
    private Target target = null!;
    private Observation? last;
    private long start, frequency;
    private bool interrupted;

    /// <summary>Once submitted, keep awaiting Start so Ctrl+C can target even a delayed acknowledgement.</summary>
    internal async Task<Report> ExecuteAsync(SessionSnapshot initial, CancellationToken interrupt, Func<Installation, Process?> observe)
    {
        target = TargetOf(initial.Data) with { CaptureGuid = null, CaptureRef = null, CaptureName = null };
        last = Inspection.ObservationOf(initial, false);
        interrupt.ThrowIfCancellationRequested();
        using var player = observe(game);
        Report result;
        try
        {
            result = await RecordAsync(initial, player, interrupt);
        }
        catch (ClientException error)
        {
            result = error.Code is "invalid_recorder_state" or "recorder_not_ready" or "manual_control_active" or
                "controller_mismatch" or "capture_mismatch" or "state_revision_mismatch"
                ? new Report(Outcome.Rejected, error.Code, error.Message)
                : Report.Failure(error.Code, error.Message, "client",
                    error.NativeHResult is int hr ? NativeError.FromHResult(hr) : null);
        }
        if (interrupted) result = result.AfterInterruption(call.Interruption?.Invoke());
        if (fields["last_checkpoint_error"] is { } problem)
            warnings.Add(new(problem.ToString(), "recorder", "A checkpoint failed. Earlier publications remain available.",
                "Check the saved checkpoint count.", new()));
        if (fields["publication"]?.ToString() == "published")
            fields["recording_availability"] = fields["checksums_verified"]!.GetValue<bool>() ? "validated" : "published_unverified";
        else if (last?.CaptureGuid == target.CaptureGuid && last?.RecorderState == "frozen")
            fields["recording_availability"] = "frozen";
        fields["interrupted"] = interrupted;
        if (result.Outcome != Outcome.Succeeded && target.CaptureGuid != null && !fields["released"]!.GetValue<bool>())
            Checkpoints();
        string summary = $"{target.CaptureRef ?? "Run"} • continuous • {options.Preset} • requested {duration} s" +
            $" • actual {fields["actual_duration_seconds"]?.ToString() ?? "unknown"} s" +
            $" • overshoot {fields["overshoot_seconds"]?.ToString() ?? "unknown"} s • {fields["run_cutoff_reason"]}" +
            $" • {fields["completed_checkpoints"]?.ToString() ?? "unknown"} completed checkpoints" +
            $"\nPublication {fields["publication"]} • {fields["format"]} {fields["destination"]}" +
            $" • validation {fields["validation"]?["classification"]?.ToString() ?? "not attempted"}" +
            $" • SHA-256 verified {fields["checksums_verified"]} • released {fields["released"]}" +
            $" • recorder {last?.RecorderState} ({last?.Source}) • Idle confirmed {fields["idle_confirmed"]}";
        if (fields["available_checkpoints"] is JsonArray checkpoints && checkpoints.Count != 0)
            summary += $"\nAvailable checkpoints {string.Join(", ", checkpoints)}";
        if (fields["measurements"] is JsonObject m)
            summary += $"\n{m["observed_frames"]} frames • {m["fps"]} FPS • p95 {m["p95_ms"]} ms ({m["percentile_scope"]})" +
                $" • {m["hitches"]} hitches • observed {m["observed_ticks"]} ticks • gap {m["gap_ticks"]} ticks • coverage {m["coverage"]}";
        if (result.RecoveryRequired) summary += $"\nRecover request {requests.LastOrDefault()?.RequestGuid:D} before retrying.";
        var evidence = new Evidence(target, last, requests).Compose(fields);
        return result with
        {
            Result = evidence, Text = summary, VerboseText = call.Verbose ? Inspection.Verbose(evidence) : null,
            Warnings = [.. warnings, .. result.Warnings]
        };
    }

    /// <summary>Collects only checkpoints belonging to this exact capture when the game or publication failed.</summary>
    private void Checkpoints()
    {
        try
        {
            var index = RecordingIndex.Read(game, null, null, default);
            var saved = index.Captures.FirstOrDefault(c => c.Identity.SessionId == target.SessionGuid &&
                c.Identity.CaptureId == target.CaptureGuid);
            var numbers = saved?.Parts.Where(p => p.Problem == null && p.Sequence != null)
                .Select(p => p.Sequence!.Value).Distinct().Order().ToArray() ?? [];
            fields["available_checkpoints"] = JsonSerializer.SerializeToNode(numbers, Report.Json.Int64Array);
            if (index.Complete) fields["completed_checkpoints"] = numbers.Length;
        }
        catch (Exception e) when (e is ClientException || RecordingPart.Expected(e))
        {
            warnings.Add(RecordingCommands.Warning("Could not establish the available checkpoints. Inspect this capture separately."));
        }
    }

    /// <summary>Preserves ordered requests, including the exact pending identity on a lost acknowledgement.</summary>
    private Report? Accept(Exchange exchange)
    {
        requests.AddRange(Requests(exchange));
        var report = FromExchange(exchange) with { RecoveryRequired = exchange.RecoveryRequired };
        if (exchange.Observation is { } live) last = Inspection.ObservationOf(live, true);
        else if (exchange.Response is { } reply)
        {
            var data = reply.GetProperty("result");
            string? state = Text(reply, "recorder_state");
            var current = data.TryGetProperty("session_guid", out _) ? TargetOf(data) :
                new Target(target.SessionGuid, null, null, null, null, null);
            if (state == "idle") current = current with { CaptureGuid = null, CaptureRef = null, CaptureName = null };
            last = new(current, state, reply.GetProperty("state_revision").GetInt64(),
                reply.GetProperty("responded_at").GetDateTimeOffset(),
                exchange.Replayed ? ObservationSource.RetainedResponse : ObservationSource.LiveResponse);
        }
        if (report.Outcome != Outcome.Succeeded) return report;
        warnings.AddRange(report.Warnings);
        return null;
    }

    /// <summary>Detects replacement and takeover independently of any display names or short references.</summary>
    private Report? Check(SessionSnapshot state)
    {
        if (state.SessionId != target.SessionGuid) return Unknown();
        if (state.CaptureId != target.CaptureGuid)
            return new(Outcome.Rejected, "capture_mismatch", "The selected recording ended or changed.");
        if (state.ControllerId != client.ControllerId)
            return new(Outcome.Rejected, state.Owner == "manual" ? "manual_control_active" : "controller_mismatch",
                "Ownership changed. Automation stopped.");
        if (state.Data.TryGetProperty("completed_checkpoints", out var count))
            fields["completed_checkpoints"] = JsonValue.Create(count);
        return null;
    }

    /// <summary>Reports loss of contact without inferring a crash or releasing uncertain data.</summary>
    private static Report Unknown() => new(Outcome.Unconfirmed, "response_timeout",
        "The selected recording could not be confirmed.", "Check live status and saved checkpoints before retrying.");

    /// <summary>Reports a verified exit only while waiting for an owned recording, before the next mutation.</summary>
    private async Task<Report> RecordAsync(SessionSnapshot initial, Process? player, CancellationToken interrupt)
    {
        var begin = await client.StartAsync(initial, options, timeout);
        if (Accept(begin) is { } rejected) return rejected;
        var armed = begin.Response!.Value.GetProperty("result");
        target = TargetOf(armed);
        if (Number(armed, "requested_duration_seconds") != duration || Number(armed, "start_ticks") is not long first ||
            Number(armed, "frequency_hz") is not > 0 || Text(armed, "mode") != "continuous") return Unknown();
        start = first;
        frequency = Number(armed, "frequency_hz")!.Value;
        fields["start_ticks"] = start;
        fields["frequency_hz"] = frequency;
        fields["controller_guid"] = client.ControllerId;
        fields["scenario"] = Text(armed, "scenario");
        fields["controller_name"] = Text(armed, "controller_name");
        fields["checkpoint_interval"] = Number(armed, "checkpoint_interval");
        fields["checkpoint_limit"] = Number(armed, "checkpoint_limit");
        if (Text(armed, "gpu_timing_issue") is { } limitation)
            warnings.Add(RecordingCommands.Warning(limitation));
        call.Progress($"{target.CaptureRef} Armed • continuous for {duration} s. Ctrl+C saves a shorter recording.");
        var waiting = Stopwatch.StartNew();
        var grace = timeout ?? TimeSpan.FromSeconds(30);
        // Snapshots are transition-based. Avoid live queries during ordinary sampling.
        SessionSnapshot state;
        while (true)
        {
            interrupted = interrupt.IsCancellationRequested;
            if (PlayerExit.Observed(player) is { } exit) return exit;
            SessionSnapshot? seen;
            try { seen = client.ReadSnapshotOnce(); }
            catch (ClientException error) when (error.NativeHResult is int hr &&
                error.Code is "path_not_found" or "permission_denied")
            {
                // Removal after the path check can leave the snapshot missing or temporarily
                // inaccessible. Neither read failure establishes the recording's outcome.
                var loss = PlayerExit.Observed(player) ?? Unknown();
                var diagnostic = new Diagnostic(error.Code, "client", error.Message, null, new(NativeError.FromHResult(hr)));
                return loss with { Errors = [.. loss.Errors, diagnostic] };
            }
            if (seen == null || seen.SessionId != target.SessionGuid)
                return PlayerExit.Observed(player) ?? Unknown();
            last = Inspection.ObservationOf(seen, false);
            if (Check(seen) is { } changed) return changed;
            if (seen.State == "frozen" || interrupted && seen.State is "armed" or "tail" ||
                waiting.Elapsed.TotalSeconds >= duration)
            {
                var query = await client.ObserveAsync(seen, responseTimeout: timeout);
                if (Accept(query) is { } problem)
                    return PlayerExit.Observed(player) ?? (problem.Outcome == Outcome.Unconfirmed ? problem : Unknown());
                state = query.Observation!;
                if (Check(state) is { } mismatch) return mismatch;
                interrupted |= interrupt.IsCancellationRequested;
                if (state.State == "frozen" || interrupted && state.State is "armed" or "tail") break;
                if (waiting.Elapsed.TotalSeconds >= duration + grace.TotalSeconds)
                    return Unknown();
            }
            try { await Task.Delay(250, interrupted ? CancellationToken.None : interrupt); }
            catch (OperationCanceledException) when (interrupt.IsCancellationRequested) { interrupted = true; }
        }
        bool early = state.State != "frozen";
        if (!early)
        {
            CopyCutoff(state.Data);
            if (Text(state.Data, "run_cutoff_reason") != "scheduled")
                return new(Outcome.Rejected, "invalid_recorder_state", "Another action stopped the recording early. Inspect it before release.");
        }
        call.Progress(early ? "Stopping early and publishing the partial recording." : "Frozen. Publishing the recording.");
        var save = early ? await client.InterruptAsync(state, timeout) : await client.ExportAsync(state, timeout);
        var failure = Accept(save);
        if (save.Response is { } reply && TargetOf(reply.GetProperty("result")).CaptureGuid == target.CaptureGuid)
            CopyCutoff(reply.GetProperty("result"));
        if (failure != null)
        {
            fields["publication"] = failure.RecoveryRequired ? "unconfirmed" : "failed";
            return failure;
        }
        fields["publication"] = "published";
        var saved = save.Response!.Value.GetProperty("result");
        if (call.Verbose) call.Progress("Checking identity, timing, measurement tables, and SHA-256 checksums.");
        var validation = Verify(saved);
        fields["validation"] = JsonSerializer.SerializeToNode(validation.Result, Report.Json.Object);
        if (validation.Outcome != Outcome.Succeeded) return validation;
        warnings.AddRange(validation.Warnings);
        fields["checksums_verified"] = true;
        var confirm = await client.ObserveAsync(state, responseTimeout: timeout);
        if (Accept(confirm) is { } lost) return lost;
        var frozen = confirm.Observation!;
        if (Check(frozen) is { } conflict) return conflict;
        if (ControlClient.HasEdits(frozen))
            return new(Outcome.Rejected, "unsaved_annotations", "Save the pending annotation edits before Finish.");
        if (frozen.State != "frozen" || Text(frozen.Data, "destination") != Text(saved, "destination") ||
            frozen.Revision != save.Response.Value.GetProperty("state_revision").GetInt64())
            return new(Outcome.Rejected, "state_revision_mismatch", "The publication or review changed during validation.");
        call.Progress("Validated. Releasing the recording.");
        var finish = await client.FinishAsync(frozen, timeout);
        if (Accept(finish) is { } pending) return pending;
        fields["released"] = true;
        var idle = await client.ObserveAsync(frozen, responseTimeout: timeout);
        if (Accept(idle) is { } unavailable) return unavailable;
        if (idle.Observation is not { State: "idle", CaptureId: null, ControllerId: null }) return Unknown();
        fields["idle_confirmed"] = true;
        return new(Outcome.Succeeded, null, "Recording published, validated, and released. Recorder Idle.");
    }

    /// <summary>Reads only integral wire clock values.</summary>
    private static long? Number(JsonElement source, string name) =>
        source.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt64(out long n) ? n : null;

    /// <summary>Retains known cutoff details even when a later write or validation fails.</summary>
    private void CopyCutoff(JsonElement data)
    {
        foreach (var pair in Fields(data, "elapsed_seconds", "overshoot_seconds", "cutoff_ticks", "run_cutoff_reason",
            "completed_checkpoints", "failed_checkpoints", "skipped_checkpoints", "last_checkpoint_error",
            "destination", "format", "checksums_generated", "annotation_error", "unsaved_annotations", "total_frames", "hitches"))
            fields[pair.Key == "elapsed_seconds" ? "actual_duration_seconds" : pair.Key] = pair.Value?.DeepClone();
    }

    /// <summary>Opens just the returned path and requires both GUIDs, ownership, format, and cutoff before Finish.</summary>
    private Report Verify(JsonElement saved)
    {
        try
        {
            string[] pieces = (Text(saved, "destination") ?? "").Split('/');
            string? format = Text(saved, "format");
            if (pieces is not ["Sounding", "Captures", _, _] || format is not ("zip" or "directory") ||
                pieces.Any(p => p is "" or "." or ".." || p.IndexOfAny(['\\', ':', '\0']) >= 0)) return Invalid();
            string folder = Paths.DirectoryIn(game.GameDirectory, "BepInEx");
            foreach (string name in pieces[..^1]) folder = Paths.DirectoryIn(folder, name);
            string path = Path.Combine(folder, pieces[^1]);
            Paths.Check(path, directory: format == "directory", required: true);
            var part = new RecordingPart(path, "path");
            part.Read();
            var capture = new StoredCapture([part], []);
            if (part.Problem == null && (part.Legacy || !capture.Final || part.Zip != (format == "zip") ||
                part.SessionId != target.SessionGuid || part.CaptureId != target.CaptureGuid ||
                part.CaptureRef != target.CaptureRef || part.SessionRef != target.SessionRef ||
                part.Text("controller_guid") != client.ControllerId.ToString("D") || part.Text("owner") != "external" ||
                part.Count("start_ticks") != start || part.Frequency != frequency ||
                part.Count("requested_duration_seconds") != duration || part.Cutoff != Number(saved, "cutoff_ticks") ||
                part.Text("run_cutoff_reason") != Text(saved, "run_cutoff_reason") ||
                part.Text("run_cutoff_reason") != "scheduled" && !(interrupted && part.Text("run_cutoff_reason") == "user_interrupted") ||
                part.Text("mode") != "continuous" || part.Text("preset") != options.Preset)) return Invalid();
            var report = RecordingReport.Describe(call, new(), capture, part);
            if (report.Outcome == Outcome.Succeeded)
                fields["measurements"] = JsonSerializer.SerializeToNode(RecordingInspection.CaptureTiming(part, null), Report.Json.CaptureMeasurements);
            return report;
        }
        catch (Exception e) when (e is ClientException or IOException or UnauthorizedAccessException)
        {
            var cause = e as ClientException ?? ClientException.FromFile(e);
            return Report.Failure(cause.Code, "Unable to validate", "client", guidance: "Check the publication path and access.") with
                { Result = new ClassificationResult(Classification: "Unable to validate") };
        }
        catch (Exception e) when (RecordingPart.Expected(e)) { return Invalid(); }

        static Report Invalid() => Report.Failure("recording_invalid", "The publication does not match the timed recording.", "client") with
            { Result = new ClassificationResult(Classification: "Invalid") };
    }
}
