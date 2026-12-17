// Sounding · CLI operational evidence
//
// Purpose
//   Preserve the target and the observed recorder independently of each other.
// Responsibilities
//   Select the identity fields that belong in a report, retain original timestamps,
//   and combine relevant requests and recovery evidence without copying wire payloads.
// Design references
//   §§65–66 and 93–94 of the development specification.

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sounding.Cli;

/// <summary>Identifies a session and optional capture, even after the recorder releases it.</summary>
internal record Target(Guid? SessionGuid, string? SessionRef, string? SessionName,
    Guid? CaptureGuid, string? CaptureRef, string? CaptureName);

internal enum ObservationSource { SessionSnapshot, LiveResponse, RetainedResponse }

/// <summary>All ten fields describe one observation. Only a fresh live response establishes responsiveness.</summary>
internal sealed record Observation : Target
{
    public string? RecorderState { get; }
    public long? StateRevision { get; }
    public DateTimeOffset? ObservedAt { get; }
    public ObservationSource Source { get; }

    /// <summary>Uses the identities from this observation, independently of the operation's target.</summary>
    internal Observation(Target current, string? state, long? revision, DateTimeOffset? observedAt,
        ObservationSource source) : base(current)
    {
        RecorderState = state;
        StateRevision = revision;
        ObservedAt = observedAt;
        Source = source;
    }
}

/// <summary>Only matching fields from the original request. Start has no capture at submission.</summary>
internal sealed record RequestIdentity(string Command, Guid RequestGuid, Guid SessionGuid,
    Guid ControllerGuid, long Sequence, Guid? CaptureGuid);

/// <summary>Identifies the pending mutation independently of any read-only lookup.</summary>
internal sealed record OriginalRequest(Guid RequestGuid, long Sequence, string Command,
    Guid? CaptureGuid, DateTimeOffset ExpiresAt);

/// <summary>Preserves the recovered outcome and selected command data without duplicating an envelope.</summary>
internal sealed record OriginalResult(Outcome Outcome, string? ReasonCode, string Message, string? Guidance, object Result);

/// <summary>A saved response can establish the original result without a new request.</summary>
internal sealed record Recovery(OriginalRequest OriginalRequest, OriginalResult? OriginalResult, string RecoverySource);

/// <summary>Combines command-specific fields with only the evidence available to this invocation.</summary>
internal sealed record Evidence(Target? Target = null, Observation? Recorder = null,
    IEnumerable<RequestIdentity>? Requests = null, Recovery? Recovery = null)
{
    /// <summary>Preserves submission order. Callers select explanatory requests and omit routine polling.</summary>
    internal JsonObject Compose(object? fields = null)
    {
        var result = fields == null ? new JsonObject() : JsonSerializer.SerializeToNode(fields, Report.Json.Object)!.AsObject();
        if (Target != null) result.Add("target", JsonSerializer.SerializeToNode(Target, Report.Json.Target));
        if (Recorder != null) result.Add("recorder", JsonSerializer.SerializeToNode(Recorder, Report.Json.Observation));
        if (Requests != null)
        {
            var unique = Requests.DistinctBy(request => request.RequestGuid).ToArray();
            if (unique.Length > 0) result.Add("requests", JsonSerializer.SerializeToNode(unique, Report.Json.RequestIdentityArray));
        }
        if (Recovery != null) result.Add("recovery", JsonSerializer.SerializeToNode(Recovery, Report.Json.Recovery));
        return result;
    }
}
