// Sounding · External Control exchanges
//
// Purpose
//   Let callers distinguish saved observations from a responsive, targeted game session.
// Responsibilities
//   Pin requests, coordinate the shared slot, enforce separate deadlines, and return
//   verified acknowledgements or the evidence needed to resolve uncertain work.
// Threading and performance
//   Each call owns its request. Poll only for an active exchange, never on a heartbeat.
// Design references
//   §§09, 12, 13, 52–54, 61, and 143 of the development specification.

using System.Text.Json;

namespace Sounding.Client;

/// <summary>On-demand access to a single Sounding installation. Snapshot reads never contact the recorder.</summary>
public sealed class ControlClient
{
    public static string Version => ProductVersion.Value;
    internal static readonly TimeSpan Admission = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SlotWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(40);
    private readonly ControlFiles files;
    private readonly Guid controller;
    private readonly TimeProvider clock;
    private readonly Func<TimeSpan, CancellationToken, Task> delay;

    /// <summary>Creates a client for an installation without reading, publishing, or allocating controller state.</summary>
    /// <param name="installation">Installation whose control directory is shared with the game.</param>
    /// <param name="controller">Nonempty identifier supplied by the caller for this logical controller.</param>
    /// <exception cref="ArgumentNullException">The installation is null.</exception>
    /// <exception cref="ArgumentException">The controller GUID is empty.</exception>
    public ControlClient(Installation installation, Guid controller) :
        this(installation, controller, TimeProvider.System, Task.Delay) { }

    /// <summary>Lets offline tests advance the clock and a simulated peer together.</summary>
    internal ControlClient(Installation installation, Guid controller, TimeProvider clock, Func<TimeSpan, CancellationToken, Task> delay)
    {
        ArgumentNullException.ThrowIfNull(installation);
        if (controller == Guid.Empty) throw new ArgumentException("A controller identity is required.", nameof(controller));
        files = new ControlFiles(installation);
        this.controller = controller;
        this.clock = clock;
        this.delay = delay;
    }

    /// <summary>Reads the last complete session snapshot without publishing a request or consuming a sequence.</summary>
    /// <param name="cancellationToken">Cancels waiting for a temporarily inaccessible snapshot.</param>
    /// <returns>Last-known state, which may be stale even if the file is recent.</returns>
    /// <exception cref="ClientException">The snapshot is unavailable, inaccessible, incompatible, or malformed.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the read.</exception>
    public Task<SessionSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(clock.GetTimestamp(), SlotWait, cancellationToken);

    /// <summary>Requests a current observation from the selected session without changing recorder ownership.</summary>
    /// <param name="target">The snapshot selecting the session. A restart never redirects this request.</param>
    /// <param name="includeCapabilities">True for a Capabilities query, or false for Status.</param>
    /// <param name="responseTimeout">Positive time to wait after publication, or null for 30 seconds.
    /// This does not extend the five-second slot wait or the ten-second admission window.</param>
    /// <param name="cancellationToken">Stops local waiting only. A submitted request can still complete.</param>
    /// <returns>An exchange with a fresh response only when all six identity fields and the session match.
    /// On timeout or cancellation, inspect publication and outcome before acting.</returns>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The response timeout is not positive.</exception>
    public Task<Exchange> ObserveAsync(SessionSnapshot target, bool includeCapabilities = false,
        TimeSpan? responseTimeout = null, CancellationToken cancellationToken = default) =>
        SendAsync(target, includeCapabilities ? "capabilities" : "status", responseTimeout: responseTimeout,
            cancellationToken: cancellationToken);

    /// <summary>Reads one observation with bounded sharing retries inside the current stage's deadline.</summary>
    private async Task<SessionSnapshot> ReadAsync(long start, TimeSpan limit, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var bytes = files.Read(files.SessionPath);
                if (bytes == null) throw new FileNotFoundException("Session snapshot unavailable.");
                return Wire.Session(Wire.Parse(bytes));
            }
            catch (Exception e) when (Malformed(e))
            {
                throw new ClientException("invalid_session_data", "Invalid session snapshot.", e);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                var failure = ClientException.FromFile(e);
                var backoff = TimeSpan.FromMilliseconds(500 * (attempt + 1));
                // Directory enumeration can briefly miss session.json during a Windows replacement.
                if (attempt >= 2 || failure.Code is not ("file_in_use" or "path_not_found" or "io_error" or "permission_denied") ||
                    clock.GetElapsedTime(start) + backoff >= limit)
                {
                    if (e is FileNotFoundException)
                        throw new ClientException("session_unavailable", "No session snapshot is available.", e);
                    throw failure;
                }
                await delay(backoff, token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Uses the longer response window only for commands that can publish a recording.</summary>
    internal static TimeSpan DefaultWait(string command) =>
        TimeSpan.FromSeconds(command is "stop" or "export" ? 120 : 30);

    /// <summary>Restricts mutations to verification until controller persistence and recovery land in #105.</summary>
    internal async Task<Exchange> SendAsync(SessionSnapshot target, string command, JsonElement? parameters = null,
        TimeSpan? responseTimeout = null, CancellationToken cancellationToken = default, RequestInfo? original = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        var wait = responseTimeout ?? DefaultWait(command);
        if (wait <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(responseTimeout));
        long start = clock.GetTimestamp();
        var envelope = new RequestEnvelope(controller, target, command, clock.GetUtcNow(), parameters, original);
        var request = envelope.Encode(target.NextSequence);
        var publication = Publication.Unpublished;

        try
        {
            files.CheckOutput(request.RequestId);
            while (clock.GetElapsedTime(start) < SlotWait)
            {
                var current = await ReadAsync(start, SlotWait, cancellationToken).ConfigureAwait(false);
                if (current.SessionId != target.SessionId)
                    throw new ClientException("session_changed", "The selected session has changed.");
                if (!current.Enabled)
                    throw new ClientException("external_control_disabled", "The session reports disabled External Control.");
                if (!current.Ready)
                    throw new ClientException("startup_in_progress", "The session is still initializing.");
                if (current.NextSequence != request.Sequence) request = envelope.Encode(current.NextSequence);
                cancellationToken.ThrowIfCancellationRequested();
                if (files.TryPublish(request, () => clock.GetElapsedTime(start) >= SlotWait ||
                    clock.GetUtcNow() >= request.ExpiresAt, ref publication))
                    return await WaitAsync(request, wait, cancellationToken).ConfigureAwait(false);
                if (clock.GetUtcNow() >= request.ExpiresAt)
                    return new Exchange(request, publication, "expired", "request_expired", "The unpublished request expired.");
                await PauseAsync(start, SlotWait, cancellationToken).ConfigureAwait(false);
            }
            return new Exchange(request, publication, "busy", "request_slot_busy", "The shared request slot remained occupied.");
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException or ClientException)
        {
            var error = e as ClientException ?? (e is OperationCanceledException
                ? new ClientException("user_interrupted", "The caller stopped waiting.") : ClientException.FromFile(e));
            bool submitted = publication != Publication.Unpublished;
            return new Exchange(request, publication, submitted ? "unconfirmed" : "failed", error.Code, error.Message, error);
        }
    }

    /// <summary>Waits for this reply alone. A valid reply must still belong to the selected session.</summary>
    private async Task<Exchange> WaitAsync(RequestInfo request, TimeSpan wait, CancellationToken token)
    {
        long start = clock.GetTimestamp();
        string path = files.Response(request.RequestId);
        Guid session = request.Payload.GetProperty("session_guid").GetGuid();
        ClientException? diagnostic = null;
        int readFailures = 0;
        while (clock.GetElapsedTime(start) < wait)
        {
            token.ThrowIfCancellationRequested();
            byte[]? bytes = null;
            JsonElement? matched = null;
            try
            {
                bytes = files.Read(path);
                if (bytes != null)
                {
                    var response = Wire.Parse(bytes);
                    if (Wire.Reply(response, request.Payload)) matched = response;
                }
            }
            catch (Exception e) when (Malformed(e))
            {
                diagnostic = new ClientException("invalid_session_data", "Malformed response. The original file was retained.", e);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                diagnostic = ClientException.FromFile(e);
                var backoff = TimeSpan.FromMilliseconds(500 * ++readFailures);
                if (readFailures > 2 || clock.GetElapsedTime(start) + backoff >= wait)
                    return new Exchange(request, Publication.Published, "unconfirmed", diagnostic.Code,
                        "The reply could not be read. The operation may still complete.", diagnostic);
                await delay(backoff, token).ConfigureAwait(false);
                continue;
            }

            // Even a malformed or foreign file in our reply location must not hide a restart.
            var snapshot = await ReadAsync(start, wait, token).ConfigureAwait(false);
            if (snapshot.SessionId != session)
                throw new ClientException("session_changed", "The session changed during the exchange.");
            if (clock.GetElapsedTime(start) >= wait) break;
            if (matched is JsonElement reply)
            {
                try { files.Consume(path, bytes!); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ClientException or FormatException)
                {
                    diagnostic = e as ClientException ?? ClientException.FromFile(e);
                }
                return new Exchange(request, Publication.Published, reply.GetProperty("outcome").GetString()!,
                    reply.GetProperty("reason_code").GetString(), reply.GetProperty("message").GetString()!,
                    diagnostic, reply);
            }
            await PauseAsync(start, wait, token).ConfigureAwait(false);
        }
        return new Exchange(request, Publication.Published, "unconfirmed", "response_timeout",
            "No matching response was confirmed before the deadline.", diagnostic);
    }

    /// <summary>Caps the final poll at the remaining monotonic budget.</summary>
    private Task PauseAsync(long start, TimeSpan limit, CancellationToken token)
    {
        var remaining = limit - clock.GetElapsedTime(start);
        return remaining <= TimeSpan.Zero ? Task.CompletedTask : delay(remaining < Poll ? remaining : Poll, token);
    }

    /// <summary>Groups JSON structure and representation errors without swallowing filesystem failures.</summary>
    private static bool Malformed(Exception e) =>
        e is KeyNotFoundException or FormatException or InvalidOperationException or JsonException;
}
