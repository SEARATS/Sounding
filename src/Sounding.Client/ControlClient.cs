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
public sealed partial class ControlClient
{
    public static string Version => ProductVersion.Value;
    internal static readonly TimeSpan Admission = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SlotWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(40);
    private readonly ControlFiles files;
    private readonly Guid controller;
    private readonly TimeProvider clock;
    private readonly Func<TimeSpan, CancellationToken, Task> delay;

    private readonly ControllerStore? store;
    public Guid ControllerId => controller;

    /// <summary>Opens or creates the installation's persistent controller for this workflow.</summary>
    /// <param name="installation">Installation shared with the player.</param>
    /// <param name="controllerName">One nonblank, portable directory name with the stored casing.
    /// Omit for the shared default identity. The name must fit in 255 UTF-8 bytes and the generated
    /// paths must fit in 240 UTF-16 code units on each known platform.</param>
    /// <returns>A client that reuses the stored GUID while the controller files stay with the installation.</returns>
    /// <remarks>First use creates the controller directory and identity file under
    /// <see cref="Installation.ClientDirectory"/>. Keep that directory with the installation.
    /// Callers using the same name share pending requests.</remarks>
    /// <exception cref="ArgumentNullException">The installation is null.</exception>
    /// <exception cref="ClientException">The identity could not be established safely. The GUID constructor
    /// remains available for independent observation.</exception>
    public static ControlClient Open(Installation installation, string controllerName = "default") =>
        Open(installation, controllerName, TimeProvider.System, Task.Delay);

    /// <summary>Looks for an existing workflow without creating or replacing its identity.</summary>
    /// <param name="installation">Installation shared with the player.</param>
    /// <param name="controllerName">The exact portable name used by <see cref="Open(Installation,string)"/>.</param>
    /// <returns>The stored controller, or null when its directory is absent.</returns>
    /// <exception cref="ArgumentNullException">The installation is null.</exception>
    /// <exception cref="ClientException">The name is invalid, or the existing controller has a missing,
    /// unsafe, or unreadable identity.</exception>
    public static ControlClient? OpenExisting(Installation installation, string controllerName = "default")
    {
        ArgumentNullException.ThrowIfNull(installation);
        try
        {
            return new ControlClient(new ControllerStore(installation, controllerName, create: false),
                TimeProvider.System, Task.Delay);
        }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception e) when (Malformed(e) || e is IOException or UnauthorizedAccessException)
        {
            throw ControllerStore.Failure(e);
        }
    }

    /// <summary>Runs the persistent path against a controlled clock and peer in offline fixtures.</summary>
    internal static ControlClient Open(Installation installation, string controllerName, TimeProvider clock,
        Func<TimeSpan, CancellationToken, Task> delay)
    {
        ArgumentNullException.ThrowIfNull(installation);
        try { return new ControlClient(new ControllerStore(installation, controllerName), clock, delay); }
        catch (Exception e) when (Malformed(e) || e is IOException or UnauthorizedAccessException)
        {
            throw ControllerStore.Failure(e);
        }
    }

    /// <summary>Binds the transport to the winning installation-wide identity.</summary>
    private ControlClient(ControllerStore storage, TimeProvider clock, Func<TimeSpan, CancellationToken, Task> delay)
        : this(storage.Installation, storage.Id, clock, delay) => store = storage;

    /// <summary>Lists this controller's pending mutation IDs without acquiring locks or contacting the game.</summary>
    /// <returns>Candidate IDs from the pending filenames. A file can disappear during enumeration.
    /// Only recovery checks its contents under lock. A listed ID alone cannot prove delivery.</returns>
    /// <exception cref="ClientException">The controller is transient, its identity changed, or storage failed.</exception>
    public IReadOnlyList<Guid> PendingRequests()
    {
        try { return Persistent.List(); }
        catch (Exception e) when (Malformed(e) || e is IOException or UnauthorizedAccessException)
        {
            throw ControllerStore.Failure(e);
        }
    }

    private ControllerStore Persistent => store ??
        throw new ClientException("invalid_parameters", "Open a persistent controller for this operation.");

    /// <summary>Creates an observation-only client for an installation without reading, publishing, or allocating controller state.</summary>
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
    /// <param name="cancellationToken">Cancels the read or a delay between attempts.</param>
    /// <remarks>For transient file errors, retries after 500 ms and then 1 s within a five-second budget.
    /// Use <see cref="ReadSnapshotOnce"/> when the caller controls polling.</remarks>
    /// <returns>Last-known state, which may be stale even if the file is recent.</returns>
    /// <exception cref="ClientException">The snapshot is unavailable, inaccessible, incompatible, or malformed.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the read.</exception>
    public Task<SessionSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(clock.GetTimestamp(), SlotWait, cancellationToken);

    /// <summary>Reads a single snapshot generation without waiting for startup or publishing a request.</summary>
    /// <returns>The validated, possibly stale observation, or null if no snapshot exists.</returns>
    /// <remarks>For callers that already own a polling deadline. No sharing retries or controller writes.</remarks>
    /// <exception cref="ClientException">The file is inaccessible, malformed, or incompatible.</exception>
    public SessionSnapshot? ReadSnapshotOnce()
    {
        try
        {
            var bytes = files.Read(files.SessionPath);
            return bytes == null ? null : Wire.Session(Wire.Parse(bytes));
        }
        catch (Exception e) when (Malformed(e))
        {
            throw new ClientException("invalid_session_data", "Invalid session snapshot.", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw ClientException.FromFile(e);
        }
    }

    /// <summary>Requests a current observation from the selected session without changing recorder ownership.</summary>
    /// <param name="target">The snapshot selecting the session. A restart never redirects this request.</param>
    /// <param name="includeCapabilities">True for a Capabilities query, or false for Status.</param>
    /// <param name="responseTimeout">Positive time to wait after publication, or null for 30 seconds.
    /// This does not extend the five-second slot wait or the ten-second admission window.</param>
    /// <param name="cancellationToken">Stops local waiting only. A submitted request can still complete.</param>
    /// <returns>An exchange with a fresh response only when all six identity fields and the session match.
    /// Check <see cref="Exchange.Outcome"/> even for a verified reply. Cancellation is reported as
    /// <c>user_interrupted</c>. Inspect <see cref="Exchange.Publication"/> before retrying.</returns>
    /// <remarks>An accepted query advances the shared sequence. The client attempts to remove
    /// its matching reply. A cleanup error can accompany a verified response.</remarks>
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

    /// <summary>Holds the original lock across submission and result processing. Public commands validate intent first.</summary>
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
        var slotLimit = original != null && wait < SlotWait ? wait : SlotWait;
        PendingRecord? pending = null;
        try
        {
            files.CheckOutput(request.RequestId);
            cancellationToken.ThrowIfCancellationRequested();
            if (request.Payload.GetProperty("expected_state_revision").ValueKind != JsonValueKind.Null)
                pending = PendingRecord.Create(Persistent, request);
            bool staged = false;
            int failures = 0;
            while (clock.GetElapsedTime(start) < slotLimit)
            {
                var current = await ReadAsync(start, slotLimit, cancellationToken).ConfigureAwait(false);
                if (current.SessionId != target.SessionId)
                    throw new ClientException("session_changed", "The selected session has changed.");
                if (!current.Enabled)
                    throw new ClientException("external_control_disabled", "The session reports disabled External Control.");
                if (!current.Ready)
                    throw new ClientException("startup_in_progress", "The session is still initializing.");
                if (current.NextSequence != request.Sequence)
                {
                    request = envelope.Encode(current.NextSequence);
                    pending?.Save(request, "prepared");
                    staged = false;
                }
                cancellationToken.ThrowIfCancellationRequested();
                bool Stale()
                {
                    // Flushing the pending record can span a complete exchange by a competing client.
                    // Discard a stale stage before renaming it, while a sequence refresh is still safe.
                    if (clock.GetUtcNow() >= request.ExpiresAt || cancellationToken.IsCancellationRequested) return true;
                    var bytes = files.Read(files.SessionPath);
                    if (bytes == null) return true;
                    var latest = Wire.Session(Wire.Parse(bytes));
                    if (latest.SessionId != target.SessionId)
                        throw new ClientException("session_changed", "The selected session has changed.");
                    return latest.NextSequence != request.Sequence || !latest.Enabled || !latest.Ready ||
                        clock.GetElapsedTime(start) >= slotLimit || clock.GetUtcNow() >= request.ExpiresAt;
                }
                void BeforeRename()
                {
                    if (!staged) pending?.Save(request, "uncertain");
                    else pending?.Verify();
                    staged = true;
                }
                bool published;
                try { published = files.TryPublish(request, Stale, ref publication, BeforeRename); }
                catch (IOException e) when (publication == Publication.Unpublished && failures < 2 &&
                    ClientException.FromFile(e).Code is "file_in_use" or "io_error")
                {
                    var backoff = TimeSpan.FromMilliseconds(500 * ++failures);
                    if (clock.GetElapsedTime(start) + backoff >= slotLimit) throw;
                    await delay(backoff, cancellationToken).ConfigureAwait(false);
                    continue;
                }
                if (published)
                {
                    pending?.Save(request, "published");
                    var remaining = original == null ? wait : wait - clock.GetElapsedTime(start);
                    return await WaitAsync(request, remaining, cancellationToken, pending).ConfigureAwait(false);
                }
                if (clock.GetUtcNow() >= request.ExpiresAt)
                    return new Exchange(request, publication, "expired", "request_expired", "The unpublished request expired.");
                await PauseAsync(start, slotLimit, cancellationToken).ConfigureAwait(false);
            }
            return new Exchange(request, publication, "busy", "request_slot_busy", "The shared request slot remained occupied.");
        }
        catch (Exception e) when (Malformed(e) || e is OperationCanceledException or IOException or UnauthorizedAccessException or ClientException)
        {
            var error = e is OperationCanceledException
                ? new ClientException("user_interrupted", "The caller stopped waiting.") : ControllerStore.Failure(e);
            return new Exchange(request, publication, publication == Publication.Unpublished ? "failed" : "unconfirmed",
                error.Code, error.Message, error);
        }
        finally
        {
            if (pending != null)
            {
                try
                {
                    if (publication == Publication.Unpublished) pending.Retire();
                }
                catch (Exception e) when (Malformed(e) || e is IOException or UnauthorizedAccessException or ClientException)
                {
                    // Cleanup is best effort. Preserve a changed or inaccessible record for read-only recovery.
                }
                finally { pending.Dispose(); }
            }
        }
    }

    /// <summary>Waits for this reply alone. A valid reply must still belong to the selected session.</summary>
    private async Task<Exchange> WaitAsync(RequestInfo request, TimeSpan wait, CancellationToken token, PendingRecord? pending)
    {
        long start = clock.GetTimestamp();
        string path = files.Response(request.RequestId);
        Guid session = request.Payload.GetProperty("session_guid").GetGuid();
        ClientException? diagnostic = null;
        int retries = 0;
        TimeSpan retryAt = TimeSpan.Zero;
        bool replayed = false;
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
                var backoff = TimeSpan.FromMilliseconds(500 * ++retries);
                if (retries > 2 || clock.GetElapsedTime(start) + backoff >= wait)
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
                string outcome = reply.GetProperty("outcome").GetString()!;
                if (pending != null)
                {
                    if (pending.Contradicts(reply))
                        throw new ClientException("conflicting_evidence", "The reply conflicts with observed progress.");
                    if (Resolved(reply))
                        pending.Retire();
                    else if (outcome == "in_progress") pending.Save(request, "published", accepted: true);
                }
                try { files.Consume(path, bytes!); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ClientException or FormatException)
                {
                    diagnostic = ControllerStore.Failure(e);
                }
                return new Exchange(request, Publication.Published, outcome,
                    reply.GetProperty("reason_code").GetString(), reply.GetProperty("message").GetString()!,
                    diagnostic, reply, replayed) { ResponseElapsed = clock.GetElapsedTime(start) };
            }
            if (pending != null && bytes == null)
            {
                var active = snapshot.Data.GetProperty("pending_operation");
                var last = snapshot.Data.GetProperty("last_completion");
                if (active.ValueKind == JsonValueKind.Object && Wire.Matches(active, request.Payload))
                {
                    if (!pending.Accepted) pending.Save(request, "published", accepted: true);
                }
                else if (last.ValueKind == JsonValueKind.Object && Wire.Matches(last, request.Payload) &&
                         last.GetProperty("outcome").GetString() is "succeeded" or "failed" && retries < 2)
                {
                    // Only a matching completion proves the command ran and its acknowledgement
                    // may have been lost. Never replay an active, rejected, or merely missing request.
                    if (!pending.Completion.HasValue)
                    {
                        pending.Save(request, "published", accepted: true, completion: last);
                        retryAt = clock.GetElapsedTime(start) + TimeSpan.FromMilliseconds(500 * (retries + 1));
                    }
                    var elapsed = clock.GetElapsedTime(start);
                    if (elapsed >= retryAt && elapsed < wait)
                    {
                        token.ThrowIfCancellationRequested();
                        pending.Verify();
                        var replay = Publication.Unpublished;
                        if (files.TryPublish(request, () => clock.GetElapsedTime(start) >= wait || token.IsCancellationRequested, ref replay))
                        {
                            replayed = true;
                            retries++;
                            retryAt = clock.GetElapsedTime(start) + TimeSpan.FromSeconds(1);
                        }
                    }
                    else if (retryAt < wait)
                    {
                        await delay(retryAt - elapsed, token).ConfigureAwait(false);
                        continue;
                    }
                }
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
