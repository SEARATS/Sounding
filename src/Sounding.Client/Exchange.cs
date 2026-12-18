// Sounding · Request and response evidence
//
// Purpose
//   Give integrations a precise account of what was sent and what the recorder confirmed.
// Responsibilities
//   Preserve the immutable payload, publication status, local diagnostics, and wire result.

using System.Text.Json;

namespace Sounding.Client;

/// <summary>The candidate request, including the sequence chosen for this attempt.
/// For an unresolved mutation, keep the request ID and the controller's pending file for recovery.</summary>
public sealed class RequestInfo
{
    internal byte[] Bytes { get; }
    public JsonElement Payload { get; }
    public Guid RequestId => Payload.GetProperty("request_guid").GetGuid();
    public long Sequence => Payload.GetProperty("sequence").GetInt64();
    public DateTimeOffset CreatedAt => Payload.GetProperty("created_at").GetDateTimeOffset();
    public DateTimeOffset ExpiresAt => Payload.GetProperty("expires_at").GetDateTimeOffset();

    /// <summary>Owns the encoded request independently of the caller's parameter document.</summary>
    internal RequestInfo(byte[] bytes)
    {
        Bytes = bytes;
        Payload = JsonElement.Parse(bytes);
    }
}

/// <summary>Whether the client can prove the request reached the shared slot.</summary>
public enum Publication { Unpublished, Published, Uncertain }

/// <summary>One attempt. Unconfirmed work may still complete. Never infer cancellation from a timeout.</summary>
public sealed class Exchange
{
    public RequestInfo Request { get; }
    public Publication Publication { get; }
    public string Outcome { get; }
    public string? ReasonCode { get; }
    public string Message { get; }
    public string? Guidance { get; }
    /// <summary>True when the reply requests recovery or a mutation may have reached the recorder
    /// without a verified reply. Use the same persistent controller and the original request ID.</summary>
    public bool RecoveryRequired { get; }
    /// <summary>The validated response, including diagnostics and command data, or null without a match.</summary>
    public JsonElement? Response { get; }
    /// <summary>True for a matching reply, including a refusal or failure. Check <see cref="Outcome"/> separately.</summary>
    public bool Verified => Response.HasValue;
    /// <summary>True when the matching result was received after an exact retransmission.</summary>
    public bool Replayed { get; }
    /// <summary>Time spent awaiting the reply after publication, excluding contention for the request slot.</summary>
    internal TimeSpan ResponseElapsed { get; init; }
    /// <summary>One validated live observation for a successful Status or Capabilities exchange.</summary>
    public SessionSnapshot? Observation => Outcome == "succeeded" && Response is JsonElement reply &&
        Request.Payload.GetProperty("command").GetString() is "status" or "capabilities"
        ? new SessionSnapshot(reply.GetProperty("result")) : null;
    /// <summary>A local error, if any. Failure to remove a reply can accompany a verified recorder result.</summary>
    public ClientException? LocalDiagnostic { get; }

    /// <summary>Keeps local errors separate from any confirmed recorder outcome.</summary>
    internal Exchange(RequestInfo request, Publication publication, string outcome, string? reason,
        string message, ClientException? diagnostic = null, JsonElement? response = null, bool replayed = false)
    {
        Request = request;
        Publication = publication;
        Outcome = outcome;
        ReasonCode = reason;
        Message = message;
        LocalDiagnostic = diagnostic;
        Response = response;
        Replayed = replayed;
        RecoveryRequired = response?.GetProperty("recovery_required").GetBoolean() ??
            (publication != Publication.Unpublished && request.Payload.GetProperty("expected_state_revision").ValueKind != JsonValueKind.Null);
        Guidance = response.HasValue ? response.Value.GetProperty("guidance").GetString() :
            RecoveryRequired ? "Preserve the original request and verify its outcome before another attempt." : null;
    }
}
