// Sounding · CLI protocol evidence
//
// Purpose
//   Present the original operation independently of a successful read-only lookup.
// Responsibilities
//   Preserve native diagnostics, request identities, and historical observations.
//   Only include selected result fields. Never serialize an entire wire envelope.
// Design references
//   Sections 50, 64–66, 79, and 90–94.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Sounding.Client;

namespace Sounding.Cli;

internal static class WireReport
{
    /// <summary>Reads an optional string without exposing paths from configuration or peer diagnostics.</summary>
    internal static string? Text(JsonElement data, string key)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(key, out var field) ||
            field.ValueKind != JsonValueKind.String) return null;
        string value = field.GetString()!;
        if (value.Any(char.IsControl) ||
            Regex.IsMatch(value, @"[A-Za-z]:[\\/]|\\\\|(?:^|[\s""'`=:({\[])/|\b\w+Exception:"))
            return "[redacted]";
        return value;
    }

    /// <summary>Copies selected scalars, omitting future nested payloads and private extension fields.</summary>
    internal static JsonObject Fields(JsonElement data, params string[] keys)
    {
        var result = new JsonObject();
        foreach (var key in keys)
        {
            if (!data.TryGetProperty(key, out var field)) continue;
            if (field.ValueKind == JsonValueKind.String) result[key] = Text(data, key);
            else if (field.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                result[key] = JsonValue.Create(field);
            else if (field.ValueKind == JsonValueKind.Null) result[key] = null;
        }
        return result;
    }

    /// <summary>Reads the identities from one observation, including null fields before allocation.</summary>
    internal static Target TargetOf(JsonElement data) => new(Id(data, "session_guid"), Text(data, "session_ref"),
        Text(data, "session_name"), Id(data, "capture_guid"), Text(data, "capture_ref"), Text(data, "capture_name"));

    /// <summary>Returns a GUID only where the peer actually supplied one.</summary>
    private static Guid? Id(JsonElement data, string key) => Guid.TryParse(Text(data, key), out var id) ? id : null;

    /// <summary>Only a published or uncertain exchange can identify an attempted protocol request.</summary>
    internal static RequestIdentity[] Requests(Exchange? exchange)
    {
        if (exchange == null || exchange.Publication == Publication.Unpublished) return [];
        var data = exchange.Request.Payload;
        return [new(Text(data, "command")!, exchange.Request.RequestId, data.GetProperty("session_guid").GetGuid(),
            data.GetProperty("controller_guid").GetGuid(), exchange.Request.Sequence, Id(data, "capture_guid"))];
    }

    /// <summary>Maps protocol identifiers explicitly because in_progress differs from the enum spelling.</summary>
    private static Outcome Parse(string outcome) => outcome switch
    {
        "succeeded" => Outcome.Succeeded, "rejected" => Outcome.Rejected, "busy" => Outcome.Busy,
        "expired" => Outcome.Expired, "in_progress" => Outcome.InProgress, "unconfirmed" => Outcome.Unconfirmed,
        _ => Outcome.Failed
    };

    /// <summary>Preserves both the recorder's older HRESULT field and the five-field native format.</summary>
    private static NativeError? Native(JsonElement details)
    {
        if (!details.TryGetProperty("native", out var native) ||
            native.ValueKind != JsonValueKind.Object) return null;
        if (native.TryGetProperty("hresult", out var hr) && hr.ValueKind == JsonValueKind.Number && hr.TryGetInt64(out long h))
            return new("windows", "hresult", h, null, "sea_power");
        return new(Text(native, "platform"), Text(native, "domain"),
            native.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number &&
                code.TryGetInt64(out long n) ? n : null, Text(native, "name"), Text(native, "process"));
    }

    /// <summary>Preserves only recognized storage details. A previous capture can still have a pending warning.</summary>
    internal static Diagnostic ReadDiagnostic(JsonElement item)
    {
        string code = Text(item, "code")!;
        Details selected = new();
        if (item.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Object)
        {
            string? reference = null, reason = null;
            if (code == "outcome_write_failed")
            {
                if (Text(details, "capture_ref") is { } value &&
                    CheckpointDestination.TryParseFinal(value, out string canonical) && canonical == value)
                    reference = value;
                string? failure = Text(details, "reason_code");
                if (failure is "disk_full" or "permission_denied" or "path_not_found" or "path_too_long" or
                    "file_in_use" or "io_error" or "path_budget_exceeded") reason = failure;
            }
            selected = new(Native(details), reference, reason);
        }
        return new Diagnostic(code, Text(item, "source"), Text(item, "message")!, Text(item, "guidance"), selected);
    }

    /// <summary>Reads the recorder's latest outcome warning, which can arrive after Freeze was acknowledged.</summary>
    internal static Diagnostic? OutcomeWarning(JsonElement data) =>
        data.TryGetProperty("outcome_warning", out var item) && Text(item, "code") == "outcome_write_failed" &&
        Text(item, "message") != null ? ReadDiagnostic(item) : null;

    /// <summary>Keeps peer diagnostics and a local cleanup problem separate from the primary result.</summary>
    private static Report Describe(string outcome, string? reason, string message, string? guidance,
        JsonElement? reply, ClientException? problem)
    {
        Diagnostic[] Read(string key) => reply is { } body && body.TryGetProperty(key, out var entries)
            ? entries.EnumerateArray().Select(ReadDiagnostic).ToArray() : [];
        Outcome state = Parse(outcome);
        bool ok = state == Outcome.Succeeded;
        var errors = Read("errors");
        var warnings = Read("warnings");
        if (ok && reply is { } response && response.TryGetProperty("result", out var result))
        {
            if (Text(response, "command") is "export" or "stop" && Text(result, "annotation_error") is { } annotation)
                warnings = [.. warnings, SavedDataWarning(result, annotation, "annotation_hresult",
                    "The recording was published, but saving annotations failed.", "Resolve unsaved edits before Finish.")];
            if (Text(response, "command") == "cancel" && Text(result, "last_checkpoint_error") is { } checkpoint)
                warnings = [.. warnings, SavedDataWarning(result, checkpoint, "last_checkpoint_hresult",
                    "A checkpoint failed. Earlier completed checkpoints remain available.", "Check the saved checkpoint count.")];
        }
        if (problem != null)
        {
            var item = new Diagnostic(problem.Code, "client", problem.Message, null,
                new(problem.NativeHResult is int hr ? NativeError.FromHResult(hr) : null));
            if (ok) warnings = [.. warnings, item];
            else errors = [.. errors, item];
        }
        if (!ok && reason != null && !errors.Any(e => e.Code == reason))
            errors = [new(reason, reply == null ? "client" : "recorder", message, guidance, new()), .. errors];
        return new Report(state, reason, message, guidance) { Warnings = warnings, Errors = errors };
    }

    /// <summary>Keeps supplementary storage errors separate from publication or release success.</summary>
    private static Diagnostic SavedDataWarning(JsonElement data, string code, string field, string message, string guidance) =>
        new(code, "recorder", message, guidance, new(data.TryGetProperty(field, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var hr)
                ? new NativeError("windows", "hresult", hr, null, "sea_power") : null));

    /// <summary>Retains the actual observation request and any diagnostic from consuming its reply.</summary>
    internal static Report FromExchange(Exchange exchange)
    {
        var reply = exchange.Response;
        return Describe(exchange.Outcome, reply is { } r ? Text(r, "reason_code") : exchange.ReasonCode,
            reply is { } data ? Text(data, "message")! : exchange.Message,
            reply is { } body ? Text(body, "guidance") : exchange.Guidance, reply, exchange.LocalDiagnostic);
    }

    /// <summary>Reconstructs the original outcome without confusing its target with the currently held recording.</summary>
    internal static Report Recovered(RecoveryResult recovery)
    {
        var request = recovery.OriginalRequest;
        var response = recovery.OriginalResult;
        string? reason = response is { } raw ? Text(raw, "reason_code") : recovery.ReasonCode;
        string? guidance = response is { } answer ? Text(answer, "guidance") ?? recovery.Guidance : recovery.Guidance;
        string message = response is { } reply ? Text(reply, "message")! :
            reason == "session_changed" ? "The original session changed. The outcome is unknown." :
            "The original outcome could not be confirmed.";
        var report = Describe(recovery.Outcome, reason, message, guidance, response,
            recovery.LocalDiagnostic ?? recovery.Lookup?.LocalDiagnostic) with
        {
            RecoveryRequired = recovery.Outcome is "unconfirmed" or "in_progress"
        };
        if (request == null)
            return report with { Result = new RecoveryReference(recovery.RequestId, recovery.Source) };

        var identity = request.Payload;
        var original = new OriginalRequest(request.RequestId, request.Sequence, Text(identity, "command")!,
            Id(identity, "capture_guid"), request.ExpiresAt);
        var result = response?.GetProperty("result");
        Guid session = identity.GetProperty("session_guid").GetGuid();
        var target = result.HasValue ? TargetOf(result.Value) : new Target(session, null, null, null, null, null);
        target = target with { SessionGuid = session, CaptureGuid = original.CaptureGuid ?? target.CaptureGuid };
        Observation? observation = null;
        if (response is { } saved && saved.TryGetProperty("recorder_state", out var state))
        {
            var current = state.GetString() == "idle" ? new Target(session, target.SessionRef, target.SessionName, null, null, null)
                : result!.Value.TryGetProperty("session_guid", out _) ? TargetOf(result.Value)
                : new Target(session, null, null, null, null, null);
            observation = new(current, state.GetString(), saved.GetProperty("state_revision").GetInt64(),
                saved.GetProperty("responded_at").GetDateTimeOffset(), ObservationSource.RetainedResponse);
        }
        var details = result.HasValue ? Inspection.Recording(result.Value) : null;
        var recovered = new Recovery(original, details == null ? null :
            new OriginalResult(report.Outcome, reason, message, guidance, details), recovery.Source);
        var evidence = new Evidence(target, observation, Requests(recovery.Lookup), recovered);
        string summary = $"{original.Command} {original.RequestGuid:D} • {recovery.Source} • {target.CaptureRef ?? target.CaptureGuid?.ToString() ?? "No capture"}";
        return report with
        {
            Result = evidence.Compose(),
            Text = report.Outcome == Outcome.Succeeded ? $"{summary}{Environment.NewLine}{message}" : summary,
            VerboseText = $"Session {session:D} • sequence {original.Sequence} • expires {original.ExpiresAt:O}" +
                (recovery.Lookup is { } query ? $" • lookup {query.Request.RequestId:D} ({query.Outcome})" : "")
        };
    }
}
