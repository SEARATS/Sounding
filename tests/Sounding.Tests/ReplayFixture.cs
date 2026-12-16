using System.Text.Json;
using Sounding;
using static WriterFixture;

internal sealed class ReplayFixture : IDisposable
{
    private static readonly DateTimeOffset Epoch = new(2026, 12, 14, 15, 30, 0, TimeSpan.FromHours(-6));
    private readonly Guid owner = Guid.NewGuid(), observer = Guid.NewGuid();
    private readonly Publication files = new();
    private readonly CaptureSession session;
    private readonly ExternalControl control;
    private readonly string root, folder, slot, snapshot;
    private WaitCallback? writer;
    private int starts, writes, releases;
    private double now;

    private sealed class Publication : PublicationFiles
    {
        internal int Attempts, Published;

        internal override void Publish(string partial, string final)
        {
            if (++Attempts == 1) throw new IOException("Disk full.", unchecked((int)0x80070070));
            base.Publish(partial, final);
            Published++;
        }
    }

    private ReplayFixture(string root)
    {
        this.root = root;
        folder = Path.Combine(root, "Sounding", "Control");
        slot = Path.Combine(folder, "request.json");
        snapshot = Path.Combine(folder, "session.json");
        var clock = new SessionClock(() => (long)(now * 1000), 1000, Epoch);
        session = new CaptureSession(clock, _ => starts++, reserve: new SessionAllocator(root).Reserve);
        control = new ExternalControl(root, new ControlSettings(true, []), "0.9.0", "game", "engine",
            _ => { }, _ => { }, new CaptureWriter(files, callback =>
            {
                Check(writer == null, "Overlapping publications.");
                writer = callback;
                writes++;
                return true;
            }), clock: () => Epoch.AddSeconds(now));
    }

    internal static void Run()
    {
        string root = Scratch();
        try
        {
            Request prior;
            using (var first = new ReplayFixture(root))
            {
                first.Tick();
                if (!OperatingSystem.IsWindows())
                {
                    var blocked = first.New("start");
                    first.Send(blocked);
                    first.Tick();
                    first.Tick();
                    Check(first.starts == 0 && first.Next == 1 && File.ReadAllBytes(first.slot).SequenceEqual(blocked.Encode()),
                        "A platform without safe slot operations processed a mutation.");
                    Console.WriteLine("PASS protected request. Replay checks require Windows file operations.");
                    return;
                }
                prior = first.Lifecycle();
            }
            using var restarted = new ReplayFixture(root);
            restarted.Tick();
            restarted.Recovery(prior);
            Console.WriteLine("PASS deterministic replay, sequencing, recovery, and lost acknowledgements");
        }
        finally { Directory.Delete(root, true); }
    }

    public void Dispose()
    {
        writer?.Invoke(null);
        control.Dispose();
        session.Dispose();
    }

    // Build requests independently of the implementation's reader and retain the original wire values.
    private sealed record Request(string Command, Guid Id, Guid Session, Guid Controller, long Sequence,
        Guid? Target, long? Revision, DateTimeOffset Expires, object Parameters, Request? Original = null)
    {
        internal object Reference => new
        {
            request_guid = Id, sequence = Sequence, command = Command, capture_guid = Target, expires_at = Expires
        };

        internal byte[] Encode()
        {
            var body = JsonSerializer.SerializeToNode(new
            {
                file_type = "sounding.external_control.request", schema_version = "1.0", command = Command,
                request_guid = Id, session_guid = Session, controller_guid = Controller, sequence = Sequence,
                capture_guid = Target, expected_state_revision = Revision, created_at = Expires.AddSeconds(-10),
                expires_at = Expires, parameters = Parameters
            })!;
            if (Original != null) body["original_request"] = JsonSerializer.SerializeToNode(Original.Reference);
            return JsonSerializer.SerializeToUtf8Bytes(body);
        }
    }

    private JsonElement Snapshot => JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(snapshot));
    private long Next => Snapshot.GetProperty("next_sequence").GetInt64();
    private long Revision => Snapshot.GetProperty("state_revision").GetInt64();
    private string Response(Request request) => Path.Combine(folder, "Responses", request.Id + ".json");

    private Request New(string command, Guid? controller = null, object? parameters = null)
    {
        bool query = command is "status" or "capabilities" or "recover";
        if (command == "start") parameters ??= new { mode = "freeze-on-hitch" };
        return new Request(command, Guid.NewGuid(), session.Id, controller ?? owner, Next,
            query || command == "start" ? null : session.CaptureId, query ? null : Revision,
            Epoch.AddSeconds(now + 10), parameters ?? new { });
    }

    private void Tick(double seconds = .25)
    {
        now += seconds;
        var before = session.State;
        control.Tick(session, now);
        control.Complete(now);
        if (before == CaptureState.Frozen && session.State == CaptureState.Idle) releases++;
    }

    private void Until(Func<bool> done, string step)
    {
        for (int i = 0; i < 32 && !done(); i++) Tick();
        Check(done(), "No progress during " + step + ". " + control.Notice);
    }

    private void Send(Request request)
    {
        string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllBytes(temp, request.Encode());
        try { File.Move(temp, slot); }
        finally { File.Delete(temp); }
    }

    private readonly record struct Reply(byte[] Bytes, JsonElement Body);

    private Reply Receive(Request request, string outcome = "succeeded", string? reason = null)
    {
        string path = Response(request);
        Until(() => File.Exists(path), request.Command + " reply");
        var bytes = File.ReadAllBytes(path);
        var body = JsonSerializer.Deserialize<JsonElement>(bytes);
        Check(body.EnumerateObject().Count() == (request.Command == "recover" ? 22 : 19) &&
            body.GetProperty("file_type").GetString() == "sounding.external_control.response" &&
            body.GetProperty("schema_version").GetString() == "1.0" &&
            body.GetProperty("command").GetString() == request.Command &&
            body.GetProperty("request_guid").GetGuid() == request.Id &&
            body.GetProperty("session_guid").GetGuid() == request.Session &&
            body.GetProperty("controller_guid").GetGuid() == request.Controller &&
            body.GetProperty("sequence").GetInt64() == request.Sequence &&
            body.GetProperty("capture_guid").Deserialize<Guid?>() == request.Target &&
            body.GetProperty("outcome").GetString() == outcome &&
            body.GetProperty("reason_code").GetString() == reason, body.ToString());
        File.Delete(path);
        return new Reply(bytes, body);
    }

    private Reply Exchange(Request request, string outcome = "succeeded", string? reason = null, bool consume = true)
    {
        long next = Next;
        Send(request);
        var reply = Receive(request, outcome, reason);
        Check(!File.Exists(slot) && Next == next + (consume ? 1 : 0), "Wrong sequence after " + request.Command);
        return reply;
    }

    private (long, CaptureState, Guid?, Guid?, int?, int, int, int) Effects =>
        (Revision, session.State, session.CaptureId, session.Controller, session.History?.Bookmarks.Count,
            starts, writes, releases);

    private Reply Reject(Request request, string reason, bool consume = true, string outcome = "rejected")
    {
        var before = Effects;
        var result = Exchange(request, outcome, reason, consume);
        Check(before == Effects, "Rejection affected the recorder. " + reason);
        if (reason == "state_revision_mismatch")
            Check(result.Body.GetProperty("result").GetProperty("expected_state_revision").GetInt64() == request.Revision &&
                result.Body.GetProperty("state_revision").GetInt64() == Revision, "Missing revision evidence.");
        return result;
    }

    private JsonElement Recover(Request original, string source, string outcome, string? reason = null)
    {
        var before = Effects;
        var query = New("recover", original.Controller) with { Original = original };
        bool unknown = outcome == "unconfirmed";
        var reply = Exchange(query, unknown ? "unconfirmed" : "succeeded", unknown ? reason : null).Body;
        var nested = reply.GetProperty("original_result");
        Check(before == Effects && !File.Exists(Response(original)) &&
            !reply.GetProperty("result").EnumerateObject().Any() &&
            reply.GetProperty("recovery_source").GetString() == source &&
            reply.GetProperty("recovery_required").GetBoolean() == (unknown || outcome == "in_progress") &&
            JsonElement.DeepEquals(reply.GetProperty("original_request"), JsonSerializer.SerializeToElement(original.Reference)) &&
            (unknown ? nested.ValueKind == JsonValueKind.Null :
                nested.GetProperty("outcome").GetString() == outcome && nested.GetProperty("reason_code").GetString() == reason),
            reply.ToString());
        return nested;
    }

    private void Replay(Request request, Reply original, string outcome = "succeeded", string? reason = null)
    {
        var before = Effects;
        var nested = Recover(request, "retained_result", outcome, reason);
        Check(JsonElement.DeepEquals(nested, original.Body), "Recovery changed the original result.");
        var retry = Exchange(request, outcome, reason, consume: false);
        Check(before == Effects && original.Bytes.SequenceEqual(retry.Bytes), "Changed replay of " + request.Command);
    }

    private Request Lifecycle()
    {
        Check(Next == 1 && Revision == 1, "Unexpected initial sequence or revision.");
        var start = New("start");
        var armed = Exchange(start);
        Guid target = armed.Body.GetProperty("result").GetProperty("capture_guid").GetGuid();
        Check(session.CaptureId == target && session.Controller == owner && session.IsSampling && starts == 1,
            "Start lost its capture or owner.");
        Tick(11);
        Reject(New("mark") with { Sequence = Next + 1 }, "sequence_mismatch", consume: false);
        Reject(New("mark") with { Target = Guid.NewGuid() }, "capture_mismatch");
        Reject(New("mark", observer), "controller_mismatch");
        Reject(New("mark") with { Revision = start.Revision }, "state_revision_mismatch");
        Reject(New("unknown"), "unknown_command");
        Reject(New("mark", parameters: new { label = new string('a', 97) }), "invalid_parameters");
        var expired = New("mark");
        Tick(11);
        Reject(expired, "request_expired", outcome: "expired");
        Recover(expired, "retained_result", "expired", "request_expired");
        Replay(start, armed);

        var mark = New("mark", parameters: new { label = "A" });
        Send(mark);
        Until(() => File.Exists(Response(mark)), "unread Mark");
        var original = File.ReadAllBytes(Response(mark));
        Send(mark);
        Until(() => !File.Exists(slot), "duplicate with unread reply");
        Tick();
        var marked = Receive(mark);
        Check(Next == mark.Sequence + 1 && original.SequenceEqual(marked.Bytes), "An unread reply changed.");
        Reject(mark with { Parameters = new { label = "B" } }, "request_conflict", consume: false);
        Reject(mark with { Sequence = Next }, "request_conflict", consume: false);
        foreach (var changed in new[]
        {
            mark with { Controller = observer }, mark with { Sequence = mark.Sequence + 1 },
            mark with { Command = "finish" }, mark with { Target = Guid.NewGuid() },
            mark with { Expires = mark.Expires.AddSeconds(1) }
        })
            Recover(changed, "none", "unconfirmed", "conflicting_evidence");

        // A retry refusal describes that attempt alone.
        Reject(start, "sequence_mismatch", consume: false);
        Recover(start, "none", "unconfirmed", "insufficient_evidence");
        Tick(11);
        Replay(mark, marked);
        Check(session.History!.Bookmarks.Count == 1 &&
            marked.Body.GetProperty("result").GetProperty("marker_ref").GetString() == "M0001",
            "A retry inserted another bookmark.");
        FailedStop();
        var frozen = Revision;
        var success = BeginStop();
        Recover(success, "active_request", "in_progress", "operation_in_progress");
        Reject(New("stop"), "export_in_progress", outcome: "busy");
        var finishDuringWrite = New("finish");
        var refusal = Reject(finishDuringWrite, "invalid_recorder_state");

        // A later occupant must survive completion of the earlier operation.
        var delayed = New("finish");
        var occupant = New("status", observer);
        Send(occupant);
        CompleteWrite();
        var published = Receive(success);
        Check(File.ReadAllBytes(slot).SequenceEqual(occupant.Encode()), "Stop consumed another request.");
        Receive(occupant);
        Check(Next == occupant.Sequence + 1 && Revision > delayed.Revision && session.State == CaptureState.Frozen &&
            session.Controller == owner && session.CaptureId == target && releases == 0, "A rejected Finish ran later.");
        Replay(finishDuringWrite, refusal, "rejected", "invalid_recorder_state");
        Reject(delayed with { Sequence = Next }, "state_revision_mismatch");
        Reject(New("finish") with { Revision = frozen }, "state_revision_mismatch");
        Replay(success, published);

        var finish = New("finish");
        var released = Exchange(finish);
        Tick(11);
        Replay(finish, released);
        string path = Path.Combine(root, published.Body.GetProperty("result").GetProperty("destination").GetString()!);
        var manifest = CaptureReader.Open(path).Manifest;
        Check(session.State == CaptureState.Idle && session.Controller == null && session.CaptureId == null &&
            starts == 1 && writes == 2 && files.Attempts == 2 && files.Published == 1 && releases == 1 &&
            released.Body.GetProperty("result").GetProperty("capture_guid").GetGuid() == target &&
            manifest.CaptureId == target.ToString("N") && manifest.Bookmarks is [{ Label: "A" }],
            "Expected one arm, bookmark, successful publication, and release.");

        Exchange(New("start"));
        Check(session.CaptureId != target && session.CaptureRef == "S0001-C0002" && starts == 2,
            "The new recording reused an identity.");
        Reject(finish, "sequence_mismatch", consume: false);
        Recover(finish, "none", "unconfirmed", "insufficient_evidence");
        Reject(New("stop") with { Target = target }, "capture_mismatch");
        var pending = New("mark");
        Send(pending);
        Until(() => !File.Exists(slot), "Mark admission before takeover");
        Check(session.TakeManualControl(session.CaptureId!.Value), "Manual takeover failed.");
        Receive(pending, "rejected", "state_revision_mismatch");
        Check(Next == pending.Sequence + 1 && Revision > pending.Revision, "Takeover lost progress.");
        Reject(New("mark"), "manual_control_active");
        Check(session.IsSampling && session.History!.Bookmarks.Count == 0, "An old command affected the new capture.");
        Console.WriteLine("  One arm, bookmark, publication, and release despite lost replies and late duplicates.");
        return start;
    }

    private Request BeginStop()
    {
        var stop = New("stop");
        var state = session.State;
        Send(stop);
        Until(() => !File.Exists(slot), "Stop admission");
        Check(Snapshot.GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == stop.Id &&
            session.State == state && writer == null && Next == stop.Sequence + 1, "Stop ran before visible admission.");
        Until(() => writer != null, "deferred publication");
        Tick(121);
        var before = Effects;
        foreach (var retry in new[] { stop, stop with { Controller = observer } })
        {
            Send(retry);
            Until(() => !File.Exists(slot), "pending duplicate");
            Tick();
            Check(!File.Exists(Response(stop)) && session.State == CaptureState.Writing && before == Effects &&
                Snapshot.GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == stop.Id &&
                Next == stop.Sequence + 1, "Pending request lost ownership of its reply.");
        }
        return stop;
    }

    private void CompleteWrite()
    {
        var run = writer!;
        writer = null;
        run(null);
    }

    private void FailedStop()
    {
        AdvanceTo42();
        var stop = BeginStop();
        var status = New("status", observer);
        var capabilities = New("capabilities");
        Send(status);
        Throws<IOException>(() => Send(capabilities));
        Check(File.ReadAllBytes(slot).SequenceEqual(status.Encode()), "A competing publisher replaced the winner.");
        Until(() => File.Exists(Response(status)), "delayed Status reader");
        var saved = File.ReadAllBytes(Response(status));
        var live = Exchange(capabilities with { Sequence = Next });
        Check(Next == 45 && !File.Exists(Response(stop)) && session.State == CaptureState.Writing,
            "Observers failed to complete ahead of Stop.");
        CompleteWrite();
        var failed = Receive(stop, "failed", "disk_full");
        var delayed = Receive(status);
        foreach (var reply in new[] { delayed, live })
        {
            var result = reply.Body.GetProperty("result");
            Check(result.GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == stop.Id &&
                result.GetProperty("recorder_state").GetString() == "writing", "Observer lost the pending Stop.");
        }
        Check(Next == 45 && saved.SequenceEqual(delayed.Bytes) && session.State == CaptureState.Frozen &&
            session.Controller == owner && files.Attempts == 1 && files.Published == 0 && writes == 1,
            "Publication failure changed progress or lost ownership.");
        Replay(stop, failed, "failed", "disk_full");
        Check(Next == 46 && writes == 1, "Failure replay started another write or consumed another sequence.");
        Reject(New("finish"), "publication_required");
        Console.WriteLine("  Status 43 and Capabilities 44 completed before Stop 42. Lookup 45 recovered disk_full.");
    }

    private void AdvanceTo42()
    {
        long revision = Revision;
        for (long i = Next; i < 42; i++) Exchange(New("status", observer));
        Check(Next == 42 && Revision == revision, "Observation changed the recorder or lost sequence continuity.");
    }

    private void Recovery(Request prior)
    {
        Check(session.Id != prior.Session && Next == prior.Sequence && Revision == prior.Revision,
            "Restart did not reset the counters under a new identity.");
        Reject(prior, "session_mismatch", consume: false);
        var old = New("recover", prior.Controller) with { Session = prior.Session, Original = prior };
        Exchange(old, "unconfirmed", "session_changed", consume: false);
        var unsent = New("start");
        Recover(unsent, "none", "unconfirmed", "insufficient_evidence");
        Reject(New("recover", parameters: unsent.Parameters) with { Original = unsent }, "invalid_parameters");
        AdvanceTo42();
        var saved = New("start");
        Tick(11);
        Recover(saved, "sequence_evidence", "expired", "request_expired");
        Check(Next == 43, "The lookup consumed the original sequence twice.");
        Exchange(New("status"));
        Exchange(New("capabilities"));
        Recover(saved with { Id = Guid.NewGuid() }, "none", "unconfirmed", "insufficient_evidence");
        Check(Next == 46 && session.SessionRef == null && starts == 0, "A lookup dispatched an unpublished Start.");

        var replaced = New("start");
        Send(replaced);
        Tick(); // Intake worker has inspected the slot but has not released it.
        File.Delete(slot);
        var replacement = New("status") with { Sequence = Next + 1 };
        Send(replacement);
        Tick();
        Check(starts == 0 && File.ReadAllBytes(slot).SequenceEqual(replacement.Encode()),
            "Releasing a proposed Start removed a replacement.");
        Receive(replacement);
        Check(starts == 0 && session.SessionRef == null &&
            Snapshot.GetProperty("pending_operation").ValueKind == JsonValueKind.Null,
            "A superseded proposal was executed or remained pending.");

        var stale = New("start");
        Send(stale);
        using (File.Open(snapshot, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Until(() => control.Notice != null, "failed pending publication");
            int attempts = control.Attempts;
            Tick(4.75);
            Check(control.Attempts == attempts && File.ReadAllBytes(slot).SequenceEqual(stale.Encode()),
                "Retried early or released the request before publication.");
            Tick();
            Check(control.Attempts == attempts + 1 && starts == 0, "Wrong retry cadence or premature Start.");
        }
        Tick(5);
        Receive(stale, "expired", "request_expired");
        Check(Next == stale.Sequence + 1 && session.SessionRef == null && starts == 0 && control.Notice == null,
            "A pending mutation survived its admission deadline.");

        var start = New("start");
        Send(start);
        Until(() => !File.Exists(slot), "Start admission");
        Directory.CreateDirectory(Response(start));
        using (File.Open(snapshot, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Tick();
            Check(session.IsSampling && starts == 1 && control.Notice != null, "Completion outage interrupted Start.");
        }
        Tick(5);
        Check(session.IsSampling && starts == 1 && Directory.Exists(Response(start)) &&
            Snapshot.GetProperty("last_completion").GetProperty("request_guid").GetGuid() == start.Id,
            "Losing the acknowledgement lost completion or overwrote an obstruction.");
        Directory.Delete(Response(start));
        Tick(11);
        var recovered = Recover(start, "retained_result", "succeeded");
        var reply = Exchange(start, consume: false);
        Check(JsonElement.DeepEquals(recovered, reply.Body) && starts == 1, "Lost acknowledgement repeated Start.");
        Replay(start, reply);

        // A genuine hitch can advance the recorder between submission and replay.
        // Compare the stored response independently of the current live revision.
        var target = reply.Body.GetProperty("result").GetProperty("capture_guid").GetGuid();
        long end = session.Clock.ReadTicks();
        Check(session.History!.RecordFrame(end - 75, end), "Expected a 75 ms hitch.");
        Tick();
        Check(session.State == CaptureState.Tail, "Missing automatic tail.");
        Replay(start, reply);
        Tick(2);
        session.PollTail();
        Tick();
        Check(session.State == CaptureState.Frozen && session.CaptureId == target &&
            starts == 1 && writes == 0, "A Start retry interrupted the hitch tail.");
        Replay(start, reply);
        Console.WriteLine("  Original Start remained byte-identical through Tail and Frozen.");
        Check(!Directory.Exists(Path.Combine(root, "Sounding", "Client")), "Lookup created client storage.");
        Console.WriteLine("  Unpublished Start expired at sequence 42, a blocked pending snapshot timed out, and a lost reply recovered.");
    }
}
