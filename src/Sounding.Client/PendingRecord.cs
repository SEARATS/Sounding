// Sounding · Pending mutation lifetime
//
// Purpose
//   Preserve the exact submission across client interruption and process restart.
// Responsibilities
//   Lock a stable sibling across record replacements, persist publication progress,
//   and retire only a verified generation while the original request is locked.
// Design considerations
//   The operating system releases the handle on exit. An abandoned lock filename
//   carries no ownership or execution evidence (§§59, 64, and 67).

using System.Text;
using System.Text.Json;

namespace Sounding.Client;

internal sealed class PendingRecord : IDisposable
{
    private readonly ControllerStore store;
    private readonly Guid id;
    private readonly string path, lockPath;
    private readonly FileStream handle;
    private byte[]? generation;
    private bool removeLock;
    internal bool Accepted { get; private set; }
    internal JsonElement? Completion { get; private set; }

    /// <summary>Opens the lock without waiting, independently of the replaceable JSON file.</summary>
    private PendingRecord(ControllerStore store, Guid id, bool create)
    {
        this.store = store;
        this.id = id;
        path = Path.Combine(store.Pending, $"{id:D}.json");
        lockPath = Path.Combine(store.Pending, $"{id:N}.lock");
        Paths.Generated(store.Installation, path);
        Paths.Generated(store.Installation, lockPath);
        Paths.Check(lockPath);
        try { handle = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException error) when (ClientException.FromFile(error).Code == "file_in_use")
        {
            throw new ClientException("request_in_use", "Another client is handling this request.", error);
        }
        removeLock = create;
    }

    /// <summary>Locks before first persistence. A pre-existing record must never be replaced on submission.</summary>
    internal static PendingRecord Create(ControllerStore store, RequestInfo request)
    {
        store.Check(createPending: true);
        var pending = new PendingRecord(store, request.RequestId, create: true);
        try
        {
            pending.Save(request, "prepared");
            return pending;
        }
        catch
        {
            pending.Dispose();
            throw;
        }
    }

    /// <summary>Checks for a pending file, then locks the original request before reading its contents.</summary>
    internal static PendingRecord? Acquire(ControllerStore store, Guid id)
    {
        if (!store.Check() || !Paths.Check(Path.Combine(store.Pending, $"{id:D}.json"))) return null;
        return new PendingRecord(store, id, create: false);
    }

    /// <summary>Reads only under the held lock and validates the original target, deadline, and progress.</summary>
    internal RequestInfo? Load()
    {
        if (!store.Check()) throw Conflict();
        generation = ControlFiles.ReadDocument(store.Installation, path, Wire.MaxBytes * 2);
        if (generation == null)
        {
            removeLock = true;
            return null;
        }
        var saved = Wire.Parse(generation);
        Wire.Header(saved, "pending", "client");
        var data = saved.GetProperty("request");
        Wire.Header(data, "request");
        var request = new RequestInfo(Encoding.UTF8.GetBytes(data.GetRawText()));
        Wire.Timestamp(data, "created_at");
        Wire.Timestamp(data, "expires_at");
        string? command = data.GetProperty("command").GetString();
        string? publication = saved.GetProperty("publication").GetString();
        string? acknowledgement = saved.GetProperty("acknowledgement").GetString();
        Accepted = acknowledgement == "accepted";
        if (command is not ("start" or "mark" or "stop" or "freeze" or "finish" or "cancel" or "discard" or "export") ||
            request.Bytes.Length > Wire.MaxBytes || request.RequestId != id || request.Sequence <= 0 ||
            data.GetProperty("controller_guid").GetGuid() != store.Id || Wire.OptionalId(data, "session_guid") == null ||
            (Wire.OptionalId(data, "capture_guid") == null) != (command == "start") ||
            data.GetProperty("expected_state_revision").GetInt64() <= 0 ||
            data.GetProperty("parameters").ValueKind != JsonValueKind.Object ||
            request.ExpiresAt - request.CreatedAt != ControlClient.Admission ||
            publication is not ("prepared" or "uncertain" or "published") ||
            acknowledgement is not ("waiting" or "accepted") || Accepted && publication != "published")
            throw Conflict();
        var completion = saved.GetProperty("completion");
        if (completion.ValueKind != JsonValueKind.Null)
        {
            Wire.Completion(completion);
            if (!Accepted || !Wire.Matches(completion, data)) throw Conflict();
            Completion = completion;
        }
        return request;
    }

    /// <summary>Writes the exact encoded request inside the versioned record, including after a sequence refresh.</summary>
    internal void Save(RequestInfo request, string publication, bool accepted = false, JsonElement? completion = null)
    {
        if (request.RequestId != id) throw Conflict();
        Verify();
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("file_type", "sounding.client.pending");
            writer.WriteString("schema_version", "1.0");
            writer.WriteString("publication", publication);
            writer.WriteString("acknowledgement", accepted ? "accepted" : "waiting");
            writer.WritePropertyName("completion");
            if (completion.HasValue) completion.Value.WriteTo(writer);
            else writer.WriteNullValue();
            writer.WritePropertyName("request");
            writer.WriteRawValue(request.Bytes);
            writer.WriteEndObject();
        }
        byte[] bytes = buffer.ToArray();
        if (!ControlFiles.Save(store.Installation, path, bytes, replace: generation != null)) throw Conflict();
        generation = bytes;
        removeLock = false;
        Accepted = accepted;
        Completion = completion;
    }

    /// <summary>Rejects an unexpected replacement before consuming evidence or changing the saved record.</summary>
    internal void Verify()
    {
        if (!store.Check()) throw Conflict();
        byte[]? current = ControlFiles.ReadDocument(store.Installation, path, Wire.MaxBytes * 2);
        if (generation == null ? current != null : current == null || !generation.AsSpan().SequenceEqual(current))
            throw Conflict();
    }

    /// <summary>Detects a later retry refusal or a reply inconsistent with observed completion.</summary>
    internal bool Contradicts(JsonElement result)
    {
        string? reason = result.GetProperty("reason_code").GetString();
        if (Accepted && reason is "sequence_mismatch" or "session_mismatch" or "request_conflict" or "request_expired")
            return true;
        return Completion is JsonElement previous &&
            (previous.GetProperty("outcome").GetString() != result.GetProperty("outcome").GetString() ||
             previous.GetProperty("reason_code").GetString() != reason);
    }

    /// <summary>Removes the record after resolution or proof that submission never occurred.</summary>
    internal void Retire()
    {
        Verify();
        File.Delete(path);
        removeLock = true;
    }

    /// <summary>Reports a record mismatch without exposing the local storage path.</summary>
    private static ClientException Conflict() =>
        new("conflicting_evidence", "The pending record is inconsistent with this request.");

    /// <summary>Leaves unresolved lock files reusable. File existence alone never blocks recovery.</summary>
    public void Dispose()
    {
        handle.Dispose();
        if (!removeLock) return;
        try { File.Delete(lockPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A racing caller may already own the handle. The request has been retired.
        }
    }
}
