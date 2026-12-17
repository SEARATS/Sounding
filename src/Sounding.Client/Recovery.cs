// Sounding · Read-only recovery
//
// Purpose
//   Establish the original operation's outcome without creating or repeating it.
// Responsibilities
//   Prefer a matching response file, query only the original session, and keep
//   unresolved evidence available to another invocation.
// Design references
//   §§37, 60, 64–67, and 79 of the development specification.

using System.Text.Json;

namespace Sounding.Client;

/// <summary>The original mutation's outcome, separate from the outcome of a read-only lookup.</summary>
public sealed class RecoveryResult
{
    public Guid RequestId { get; }
    public RequestInfo? OriginalRequest { get; }
    public string Outcome { get; }
    public string? ReasonCode { get; }
    public string? Guidance { get; }
    public string Source { get; }
    /// <summary>The original result or inferred progress, including any diagnostic and command data.</summary>
    public JsonElement? OriginalResult { get; }
    /// <summary>The last live query, or null if a local check settled the attempt.</summary>
    public Exchange? Lookup { get; }
    public ClientException? LocalDiagnostic { get; }
    public bool NothingPending => Outcome == "succeeded" && OriginalRequest == null;

    /// <summary>Preserves both the selected request and any independent recovery exchange.</summary>
    internal RecoveryResult(Guid id, RequestInfo? request, string outcome, string? reason = null,
        string? guidance = null, string source = "none", JsonElement? result = null, Exchange? lookup = null,
        ClientException? diagnostic = null)
    {
        RequestId = id;
        OriginalRequest = request;
        Outcome = outcome;
        ReasonCode = reason;
        Guidance = guidance;
        Source = source;
        OriginalResult = result;
        Lookup = lookup;
        LocalDiagnostic = diagnostic;
    }
}

public sealed partial class ControlClient
{
    /// <summary>Checks a pending mutation without ever submitting the saved command.</summary>
    /// <param name="requestId">Nonempty request GUID from this persistent controller.</param>
    /// <param name="responseTimeout">Positive recovery wait, or null for 30 seconds. It does not renew admission.</param>
    /// <param name="cancellationToken">Stops local waiting. The original operation may still complete.</param>
    /// <returns>The original outcome and evidence source. A missing record gives <see cref="RecoveryResult.NothingPending"/>.
    /// Lock contention or cancellation can return <c>unconfirmed</c> with the record still pending.
    /// A confirmed terminal result retires the record. Response cleanup failures appear in
    /// <see cref="RecoveryResult.LocalDiagnostic"/>.</returns>
    /// <remarks>A saved reply can settle the request after a restart. Otherwise, a lookup in the
    /// original session can consume a new sequence. Its success does not imply the mutation succeeded.
    /// Retry recovery with the same ID if the outcome is still uncertain.</remarks>
    /// <exception cref="ArgumentException">The request GUID is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The supplied wait is not positive.</exception>
    /// <exception cref="ClientException">The client was created without persistent storage.</exception>
    public async Task<RecoveryResult> RecoverAsync(Guid requestId, TimeSpan? responseTimeout = null,
        CancellationToken cancellationToken = default)
    {
        if (requestId == Guid.Empty) throw new ArgumentException("A request ID is required.", nameof(requestId));
        var limit = responseTimeout ?? DefaultWait("recover");
        if (limit <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(responseTimeout));
        var storage = Persistent;
        long start = clock.GetTimestamp();
        RequestInfo? original = null;
        Exchange? lookup = null;
        RecoveryResult Unknown(string code, ClientException? error = null) =>
            new(requestId, original, "unconfirmed", code, code == "request_in_use"
                ? "Another client is handling this request. Retry recovery after it finishes."
                : "Keep the pending record and check the original session and reply.",
                lookup: lookup, diagnostic: error);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var pending = PendingRecord.Acquire(storage, requestId);
            original = pending?.Load();
            if (pending == null || original == null) return new RecoveryResult(requestId, null, "succeeded");
            string path = files.Response(requestId);
            Guid session = original.Payload.GetProperty("session_guid").GetGuid();
            JsonElement? active = null;
            int failures = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                pending.Verify();
                byte[]? bytes;
                try { bytes = files.Read(path); }
                catch (IOException error) when (failures < 2 && ClientException.FromFile(error).Code is "file_in_use" or "io_error")
                {
                    var backoff = TimeSpan.FromMilliseconds(500 * ++failures);
                    if (clock.GetElapsedTime(start) + backoff >= limit) throw;
                    await delay(backoff, cancellationToken).ConfigureAwait(false);
                    continue;
                }
                if (bytes != null)
                {
                    var reply = Wire.Parse(bytes);
                    if (!Wire.Reply(reply, original.Payload) || pending.Contradicts(reply))
                        return Unknown("conflicting_evidence");
                    if (Resolved(reply))
                        return Resolve(pending, original, reply, "response_file", lookup, bytes);
                    if (reply.GetProperty("outcome").GetString() == "in_progress") active = reply;
                }

                if (clock.GetElapsedTime(start) >= limit) break;
                var snapshot = await ReadAsync(start, limit, cancellationToken).ConfigureAwait(false);
                if (snapshot.SessionId != session) return Unknown("session_changed");

                // One active lookup is enough while the same worker is still running.
                // Prefer its eventual reply over repeated sequence-consuming queries.
                var progress = snapshot.Data.GetProperty("pending_operation");
                if (active.HasValue && progress.ValueKind == JsonValueKind.Object && Wire.Matches(progress, original.Payload))
                {
                    await PauseAsync(start, limit, cancellationToken).ConfigureAwait(false);
                    continue;
                }
                var remaining = limit - clock.GetElapsedTime(start);
                if (remaining <= TimeSpan.Zero) break;
                pending.Verify();
                lookup = await SendAsync(snapshot, "recover", responseTimeout: remaining,
                    cancellationToken: cancellationToken, original: original).ConfigureAwait(false);
                // The recorder can publish the original reply while it processes this lookup.
                // Reconcile both generations under the same lock before retiring either result.
                var late = files.Read(path);
                if (late != null)
                {
                    var reply = Wire.Parse(late);
                    if (!Wire.Reply(reply, original.Payload) || pending.Contradicts(reply) ||
                        lookup.ReasonCode == "conflicting_evidence") return Unknown("conflicting_evidence");
                    if (Resolved(reply))
                    {
                        if (lookup.Response is JsonElement evidence && lookup.Outcome == "succeeded" &&
                            evidence.GetProperty("recovery_source").GetString() is "retained_result" or "sequence_evidence")
                        {
                            var nested = evidence.GetProperty("original_result");
                            if (nested.GetProperty("outcome").GetString() != reply.GetProperty("outcome").GetString() ||
                                nested.GetProperty("reason_code").GetString() != reply.GetProperty("reason_code").GetString() ||
                                !JsonElement.DeepEquals(nested.GetProperty("result"), reply.GetProperty("result")))
                                return Unknown("conflicting_evidence");
                        }
                        return Resolve(pending, original, reply, "response_file", lookup, late);
                    }
                }
                if (lookup.Response is not JsonElement response)
                    return Unknown(lookup.ReasonCode ?? "insufficient_evidence", lookup.LocalDiagnostic);
                string source = response.GetProperty("recovery_source").GetString()!;
                if (lookup.Outcome != "succeeded" || source == "none")
                    return Unknown(lookup.ReasonCode is "conflicting_evidence" or "session_changed"
                        ? lookup.ReasonCode : "insufficient_evidence");

                var result = response.GetProperty("original_result");
                if (source == "active_request")
                {
                    if (pending.Completion.HasValue) return Unknown("conflicting_evidence");
                    if (!pending.Accepted) pending.Save(original, "published", accepted: true);
                    active = result;
                    await PauseAsync(start, limit, cancellationToken).ConfigureAwait(false);
                    continue;
                }
                if (source == "sequence_evidence" && (pending.Accepted || active.HasValue ||
                    lookup.Request.Sequence != original.Sequence || clock.GetUtcNow() < original.ExpiresAt))
                    return Unknown("conflicting_evidence");
                if (pending.Contradicts(result) || !Resolved(result)) return Unknown("conflicting_evidence");
                return Resolve(pending, original, result, source, lookup);
            }
            return active.HasValue
                ? new RecoveryResult(requestId, original, "in_progress", "operation_in_progress",
                    "Check again after completion.", "active_request", active, lookup)
                : Unknown("response_timeout");
        }
        catch (OperationCanceledException) { return Unknown("user_interrupted"); }
        catch (Exception error) when (Malformed(error) || error is ClientException or IOException or UnauthorizedAccessException)
        {
            var failure = ControllerStore.Failure(error);
            return Unknown(failure.Code == "session_unavailable" ? "session_changed" : failure.Code, failure);
        }
    }

    /// <summary>Only a terminal original outcome can retire the pending record.</summary>
    private static bool Resolved(JsonElement result) =>
        result.GetProperty("outcome").GetString() is "succeeded" or "failed" or "expired" or "rejected" or "busy" &&
        (!result.TryGetProperty("recovery_required", out var recover) || !recover.GetBoolean());

    /// <summary>Retires the pending record under lock before attempting to remove any matching reply.</summary>
    private RecoveryResult Resolve(PendingRecord pending, RequestInfo original, JsonElement result, string source,
        Exchange? lookup, byte[]? bytes = null)
    {
        string outcome = result.GetProperty("outcome").GetString()!;
        string? reason = result.GetProperty("reason_code").GetString();
        string? guidance = result.GetProperty("guidance").GetString();
        pending.Retire();
        ClientException? diagnostic = null;
        if (bytes != null)
        {
            try { files.Consume(files.Response(original.RequestId), bytes); }
            catch (Exception error) when (Malformed(error) || error is ClientException or IOException or UnauthorizedAccessException)
            {
                diagnostic = ControllerStore.Failure(error);
            }
        }
        return new RecoveryResult(original.RequestId, original, outcome, reason, guidance, source, result, lookup, diagnostic);
    }
}
