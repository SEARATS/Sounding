// Sounding · External Control replay and recovery fixture
//
// Purpose
//   Verify that a request can be observed or recovered after an interruption without repeating its effects.
// Responsibilities
//   Use independent wire payloads and a controlled clock to check sequencing,
//   byte-for-byte replay, pending duplicates, and lost acknowledgements. Count
//   starts, writes, and releases so repeated side effects fail the fixture.
// Design references
//   §§09, 13, 52–56, and 64–66 of the development specification.

using System.Globalization;
using System.Reflection;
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

        /// <summary>Fails the first publication with a disk-full error and counts subsequent successful writes.</summary>
        internal override void Publish(string partial, string final)
        {
            if (++Attempts == 1) throw new IOException("Disk full.", unchecked((int)0x80070070));
            base.Publish(partial, final);
            Published++;
        }
    }

    /// <summary>Starts an isolated protocol session with controlled time and a held publication callback.</summary>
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

    /// <summary>Runs the Windows replay scenarios or verifies slot protection on platforms without safe slot operations.</summary>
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
            using (var restarted = new ReplayFixture(root))
            {
                restarted.Tick();
                restarted.Recovery(prior);
            }
            using (var actions = new ReplayFixture(Directory.CreateDirectory(Path.Combine(root, "actions")).FullName))
                actions.TailActions();
            using (var exports = new ReplayFixture(Directory.CreateDirectory(Path.Combine(root, "export")).FullName))
                exports.ExplicitExport();
            using (var continuous = new ReplayFixture(Directory.CreateDirectory(Path.Combine(root, "live")).FullName))
                continuous.ContinuousCommands();
            using (var observer = new ReplayFixture(Directory.CreateDirectory(Path.Combine(root, "observe")).FullName))
                observer.DelayedStatus();
            CancelAtPathBudget(root);
            Console.WriteLine("PASS deterministic replay, sequencing, recovery, and lost acknowledgements");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Holds a snapshot across Status admission and verifies the same query survives one full retry interval.</summary>
    private void DelayedStatus()
    {
        Tick();
        var status = New("status", observer);
        Send(status);
        Tick();
        using (File.Open(snapshot, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Tick();
            int attempts = control.Attempts;
            Check(control.Notice != null && File.Exists(slot) && !File.Exists(Response(status)),
                "Snapshot contention did not hold Status admission.");
            Tick(4.875);
            Check(control.Attempts == attempts && File.ReadAllBytes(slot).SequenceEqual(status.Encode()),
                "The pending Status changed or retried early.");
        }
        Tick();
        Receive(status);
        Check(control.Notice == null && !File.Exists(slot) && Next == status.Sequence + 1 && starts == 0,
            "Status recovery lost the request or advanced twice.");
        Console.WriteLine("  Status survived snapshot contention and completed once after five seconds.");
    }

    /// <summary>Creates an isolated installation whose longest C9999 path fits in exactly 240 UTF-16 units.</summary>
    private static void CancelAtPathBudget(string scratch)
    {
        const int pathBudget = 240;
        const string captureRef = "S0001-C9999";
        string sessionFolder = "S0001_" + Epoch.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string checkpoint = Path.Combine("Sounding", "Captures", sessionFolder, captureRef + ".checkpoints",
            "9223372036854775807", "checksums.sha256");
        string name = "sounding-" + Guid.NewGuid().ToString("N")[..16];
        int padding = pathBudget - Path.Combine(scratch, name, checkpoint).Length;
        if (padding < 0)
        {
            scratch = Path.GetFullPath(Path.GetTempPath());
            padding = pathBudget - Path.Combine(scratch, name, checkpoint).Length;
        }
        Check(padding >= 0, "The replay fixture needs a shorter checkout or temporary path.");
        string sandbox = Directory.CreateDirectory(Path.Combine(scratch, name + new string('x', padding))).FullName;
        try
        {
            Check(Path.Combine(sandbox, checkpoint).Length == pathBudget, "The replay fixture missed the 240-unit boundary.");
            using var fixture = new ReplayFixture(sandbox);
            fixture.CancelAfterRejectedStart(captureRef);
        }
        finally { Directory.Delete(sandbox, true); }
    }

    /// <summary>Recovers and exactly replays a successful Cancel after a Start rejected at the next capture number.</summary>
    private void CancelAfterRejectedStart(string captureRef)
    {
        // Seed the ordinal so the wire drives the first arm without 9,998 setup captures.
        var number = typeof(CaptureSession).GetField("captureNumber", BindingFlags.Instance | BindingFlags.NonPublic)!;
        number.SetValue(session, 9998L);
        Tick();
        Exchange(New("start"));
        Check(session.State == CaptureState.Armed && session.CaptureRef == captureRef && session.Controller == owner,
            "Expected a controlled start at C9999.");

        var cancel = Confirmed("cancel");
        var released = Exchange(cancel);
        Check(released.Body.GetProperty("result").GetProperty("ownership_released").GetBoolean() && releases == 1,
            "Cancel did not release C9999.");
        Reject(New("start"), "path_budget_exceeded");
        Replay(cancel, released);
        Check(session.State == CaptureState.Idle && session.Controller == null && starts == 1 && releases == 1 && writes == 0,
            "Expected one capture start, one release, and no writes.");
        Console.WriteLine("  Cancel C9999 recovered and replayed after the C10000 path rejection.");
    }

    /// <summary>Runs any held writer callback before shutting down the control session and recorder.</summary>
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

        /// <summary>Encodes the preserved wire values, including the original operation reference for a recovery query.</summary>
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
    /// <summary>Locates the per-request reply independently of the current shared slot occupant.</summary>
    private string Response(Request request) => Path.Combine(folder, "Responses", request.Id + ".json");

    /// <summary>Pins a fresh request to the published next sequence and, for mutations, the target revision.</summary>
    private Request New(string command, Guid? controller = null, object? parameters = null)
    {
        bool query = command is "status" or "capabilities" or "recover";
        if (command == "start") parameters ??= new { mode = "freeze-on-hitch" };
        return new Request(command, Guid.NewGuid(), session.Id, controller ?? owner, Next,
            query || command == "start" ? null : session.CaptureId, query ? null : Revision,
            Epoch.AddSeconds(now + 10), parameters ?? new { });
    }

    /// <summary>Advances both test clocks, services recorder and control work, and counts transitions to Idle.</summary>
    private void Tick(double seconds = .125)
    {
        now += seconds;
        var before = session.State;
        var previous = session.Outcomes.Latest;
        session.PollTail();
        control.Tick(session, now);
        control.Complete(now);
        if (before != CaptureState.Idle && session.State == CaptureState.Idle)
        {
            releases++;
            // Discard can hold its reply for a real outcome write. Keep the simulated
            // clock still until that new worker completes, then poll the reply normally.
            var outcome = session.Outcomes.Latest;
            if (outcome != null && outcome != previous)
                Check(outcome.Wait(TimeSpan.FromSeconds(4)), "Release outcome worker did not complete.");
        }
    }

    /// <summary>Pumps a bounded number of ticks and reports any reply delayed beyond the initial four seconds.</summary>
    private void Until(Func<bool> done, string step, bool allowRetry = false)
    {
        for (int i = 0; i < 32 && !done(); i++) Tick();
        // Allow one five-second publication retry inside the ten-second request lifetime.
        // Keep shorter bounds for checking intermediate states such as pending admission.
        if (allowRetry && !done() && control.Notice != null)
        {
            Console.WriteLine($"  Delayed {step}. {control.Notice}");
            for (int i = 0; i < 44 && !done(); i++) Tick();
        }
        Check(done(), "No progress during " + step + ". " + control.Notice);
    }

    /// <summary>Publishes encoded bytes from a disposable staging file with a move that preserves an occupied slot.</summary>
    private void Send(Request request)
    {
        string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllBytes(temp, request.Encode());
        try { File.Move(temp, slot); }
        finally { File.Delete(temp); }
    }

    private readonly record struct Reply(byte[] Bytes, JsonElement Body);

    /// <summary>Verifies the reply identity and outcome before consuming the file and preserving its bytes.</summary>
    private Reply Receive(Request request, string outcome = "succeeded", string? reason = null)
    {
        string path = Response(request);
        Until(() => File.Exists(path), $"{request.Command} reply at sequence {request.Sequence}", allowRetry: true);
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

    /// <summary>Completes an exchange and checks slot release and whether the sequence advanced.</summary>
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

    /// <summary>Verifies the rejection leaves recorder effects unchanged and reports both revisions for a stale target.</summary>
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

    /// <summary>Checks that a separate read-only lookup returns the expected evidence without dispatching the mutation.</summary>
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

    /// <summary>Compares recovery with the original result and verifies exact replay leaves the sequence and recorder effects unchanged.</summary>
    private void Replay(Request request, Reply original, string outcome = "succeeded", string? reason = null)
    {
        var before = Effects;
        var nested = Recover(request, "retained_result", outcome, reason);
        Check(JsonElement.DeepEquals(nested, original.Body), "Recovery changed the original result.");
        var retry = Exchange(request, outcome, reason, consume: false);
        Check(before == Effects && original.Bytes.SequenceEqual(retry.Bytes), "Changed replay of " + request.Command);
    }

    /// <summary>Exercises targeting and replay from Start to Finish, then checks stale requests and takeover on a new capture.</summary>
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
        FailedPublication("stop");
        var frozen = Revision;
        var success = BeginPublication("stop");
        Recover(success, "active_request", "in_progress", "operation_in_progress");
        Reject(New("stop"), "export_in_progress", outcome: "busy");
        var finishDuringWrite = New("finish");
        var refusal = Reject(finishDuringWrite, "invalid_recorder_state");

        // A later occupant must survive completion of the earlier operation.
        var delayed = New("finish");
        var occupant = New("status", observer);
        Send(occupant);
        // Make the response name unavailable before Stop publishes the final.
        // A successful write must survive failure to create the acknowledgement.
        Directory.CreateDirectory(Response(success));
        CompleteWrite();
        Until(() => control.Notice?.Contains("could not save a response") == true, "blocked Stop response");
        Check(Directory.Exists(Response(success)) && files.Published == 1 && session.Frozen?.PublishedPath != null &&
            session.Controller == owner && session.CaptureId == target && releases == 0, "Lost the published Stop.");
        Directory.Delete(Response(success));
        Check(File.ReadAllBytes(slot).SequenceEqual(occupant.Encode()), "Stop consumed another request.");
        Receive(occupant);
        Check(Next == occupant.Sequence + 1 && Revision > delayed.Revision && session.State == CaptureState.Frozen &&
            session.Controller == owner && session.CaptureId == target && releases == 0, "A rejected Finish ran later.");
        var recovered = Recover(success, "retained_result", "succeeded");
        var published = Exchange(success, consume: false);
        Check(JsonElement.DeepEquals(recovered, published.Body) && files.Published == 1 && writes == 2,
            "Stop replay after response failure changed the result or repeated the write.");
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

    /// <summary>Holds an admitted publication to verify that exact duplicates and GUID conflicts leave the original reply name reserved.</summary>
    private Request BeginPublication(string command)
    {
        var request = New(command);
        var state = session.State;
        Send(request);
        Until(() => !File.Exists(slot), command + " admission");
        Check(Snapshot.GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == request.Id &&
            session.State == state && writer == null && Next == request.Sequence + 1, "Write ran before visible admission.");
        Until(() => writer != null, "deferred publication");
        Tick(121);
        var before = Effects;
        foreach (var retry in new[] { request, request with { Controller = observer } })
        {
            Send(retry);
            Until(() => !File.Exists(slot), "pending duplicate");
            Tick();
            Check(!File.Exists(Response(request)) && session.State == CaptureState.Writing && before == Effects &&
                Snapshot.GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == request.Id &&
                Next == request.Sequence + 1, "Pending request lost ownership of its reply.");
        }
        return request;
    }

    /// <summary>Runs the single publication callback held by the fixture.</summary>
    private void CompleteWrite()
    {
        var run = writer!;
        writer = null;
        run(null);
    }

    /// <summary>Fails a publication while later observations complete and checks that replay returns the failure without writing again.</summary>
    private void FailedPublication(string command)
    {
        AdvanceTo42();
        var request = BeginPublication(command);
        var status = New("status", observer);
        var capabilities = New("capabilities");
        Send(status);
        Throws<IOException>(() => Send(capabilities));
        Check(File.ReadAllBytes(slot).SequenceEqual(status.Encode()), "A competing publisher replaced the winner.");
        Until(() => File.Exists(Response(status)), "delayed Status reader");
        var saved = File.ReadAllBytes(Response(status));
        var live = Exchange(capabilities with { Sequence = Next });
        Check(Next == 45 && !File.Exists(Response(request)) && session.State == CaptureState.Writing,
            "Observers failed to complete ahead of publication.");
        CompleteWrite();
        var failed = Receive(request, "failed", "disk_full");
        var delayed = Receive(status);
        foreach (var reply in new[] { delayed, live })
        {
            var result = reply.Body.GetProperty("result");
            var pending = result.GetProperty("pending_operation");
            Check(pending.GetProperty("request_guid").GetGuid() == request.Id && pending.GetProperty("command").GetString() == command &&
                result.GetProperty("recorder_state").GetString() == "writing", "Observer lost the pending publication.");
        }
        Check(Next == 45 && saved.SequenceEqual(delayed.Bytes) && session.State == CaptureState.Frozen &&
            session.Controller == owner && files.Attempts == 1 && files.Published == 0 && writes == 1,
            "Publication failure changed progress or lost ownership.");
        Replay(request, failed, "failed", "disk_full");
        Check(Next == 46 && writes == 1, "Failure replay started another write or consumed another sequence.");
        Reject(New("finish"), "publication_required");
        Console.WriteLine($"  Status 43 and Capabilities 44 completed before {command} 42. Lookup 45 recovered disk_full.");
    }

    /// <summary>Uses read-only exchanges to reach sequence 42 while keeping the recorder revision fixed.</summary>
    private void AdvanceTo42()
    {
        long revision = Revision;
        for (long i = Next; i < 42; i++) Exchange(New("status", observer));
        Check(Next == 42 && Revision == revision, "Observation changed the recorder or lost sequence continuity.");
    }

    /// <summary>Creates a release request with explicit boolean confirmation.</summary>
    private Request Confirmed(string command) => New(command, parameters: new { confirmed = true });

    /// <summary>Arms a named capture and checks that it has the selected mode, owner, and next capture reference.</summary>
    private Guid Arm(string mode = "freeze-on-hitch")
    {
        var reply = Exchange(New("start", parameters: new
        {
            mode, session_name = "Run", name = "Trial", scenario = "Map"
        })).Body.GetProperty("result");
        Check(reply.GetProperty("mode").GetString() == mode && Snapshot.GetProperty("mode").GetString() == mode &&
            reply.GetProperty("scenario").GetString() == "Map", "Start ignored the selected mode or scenario.");
        Check(session.State == CaptureState.Armed && session.Controller == owner && starts == releases + 1 &&
            session.CaptureRef == $"S0001-C{starts:D4}", "Re-arm lost ownership or reused a capture number.");
        return session.CaptureId!.Value;
    }

    /// <summary>Rejects missing or invalid confirmation and checks that confirmation cannot bypass ownership.</summary>
    private void CheckConfirmation(string command)
    {
        Reject(New(command), "invalid_parameters");
        Reject(New(command, parameters: new { confirmed = false }), "invalid_parameters");
        Reject(New(command, parameters: new { confirm = true }), "invalid_parameters");
        Reject(New(command, parameters: new { confirmed = "true" }), "invalid_parameters");
        Reject(Confirmed(command) with { Controller = observer }, "controller_mismatch");
    }

    /// <summary>Checks release evidence, verifies replay, and confirms Idle still belongs to the original session.</summary>
    private Request Release(string command, string? destination = null, string? error = null, bool annotations = false)
    {
        var request = Confirmed(command);
        int queued = writes;
        long start = session.Frozen?.StartTicks ?? session.History!.StartTicks;
        long? cutoff = session.Frozen?.CutoffTicks;
        var released = Exchange(request);
        var result = released.Body.GetProperty("result");
        double duration = ((cutoff ?? session.Clock.ReadTicks()) - start) / (double)session.Clock.Frequency;
        Check(released.Body.GetProperty("recorder_state").GetString() == "idle" &&
            result.GetProperty("capture_guid").GetGuid() == request.Target &&
            result.GetProperty("elapsed_seconds").GetDouble() == duration && duration > 0 &&
            result.GetProperty("publication").GetString() ==
                (destination != null ? "published" : error != null ? "failed" : "unpublished") &&
            result.GetProperty("destination").GetString() == destination &&
            result.GetProperty("export_error").GetString() == error &&
            result.GetProperty("checkpoints_preserved").GetInt32() == 0 &&
            result.GetProperty("ownership_released").GetBoolean() &&
            result.GetProperty("annotations_discarded").GetBoolean() == annotations, released.Body.ToString());
        Replay(request, released);
        Check(session.State == CaptureState.Idle && releases == starts && writes == queued &&
            session.SessionName == "Run" && session.SessionRef == "S0001" && session.Controller == null &&
            session.CaptureId == null && session.CaptureName == null && session.Scenario == null &&
            session.History == null && session.Frozen == null &&
            Snapshot.GetProperty("session_guid").GetGuid() == session.Id &&
            Snapshot.GetProperty("capture_guid").ValueKind == JsonValueKind.Null &&
            Snapshot.GetProperty("owner").ValueKind == JsonValueKind.Null, "Release lost the session or retained capture state.");
        return request;
    }

    /// <summary>Freezes into Tail and verifies replay preserves the original cutoff, optionally after request expiry.</summary>
    private long BeginTail(bool throughExpiry = false)
    {
        var freeze = New("freeze");
        var initiated = Exchange(freeze);
        var history = session.History!;
        long trigger = history.TriggerTicks!.Value;
        long cutoff = trigger + 2 * session.Clock.Frequency;
        var coverage = initiated.Body.GetProperty("result");
        Check(initiated.Body.GetProperty("recorder_state").GetString() == "tail" &&
            coverage.GetProperty("short_prehistory").GetBoolean() && coverage.GetProperty("tail_frame_drops").GetInt64() == 0 &&
            Snapshot.GetProperty("pending_operation").ValueKind == JsonValueKind.Null &&
            history.TailEndTicks == cutoff && session.Controller == owner && writer == null,
            "Freeze held the slot or skipped the two-second Tail.");
        Replay(freeze, initiated);
        Check(history.TriggerTicks == trigger && history.TailEndTicks == cutoff, "Replay extended the Tail.");
        if (throughExpiry)
        {
            Tick(11);
            Replay(freeze, initiated);
            Check(session.Frozen?.CutoffTicks == cutoff && writes == 0, "Late replay changed the frozen capture.");
        }
        return cutoff;
    }

    /// <summary>Checks which actions can end or abandon a Tail and verifies that repeated Freeze preserves its deadline.</summary>
    private void TailActions()
    {
        Tick();
        foreach (var request in new[] { New("freeze"), New("export"), Confirmed("cancel"), Confirmed("discard") })
            Reject(request with { Sequence = Next, Target = Guid.NewGuid() }, "invalid_recorder_state");

        Guid first = Arm();
        Reject(New("export"), "invalid_recorder_state");
        Reject(Confirmed("discard"), "invalid_recorder_state");
        Reject(New("freeze", observer), "controller_mismatch");
        CheckConfirmation("cancel");
        var cancelled = Release("cancel");
        Check(Arm() != first, "Cancel reused a capture GUID.");
        Reject(cancelled, "sequence_mismatch", consume: false);
        Recover(cancelled, "none", "unconfirmed", "insufficient_evidence");
        Reject(Confirmed("cancel") with { Target = first }, "capture_mismatch");

        // Each three-tick exchange takes 375 ms. Intervene before the original two-second deadline.
        long cutoff = BeginTail();
        var history = session.History!;
        long end = session.Clock.ReadTicks();
        Check(history.RecordFrame(end - 75, end), "Expected an additional hitch.");
        Exchange(New("freeze"));
        Exchange(New("mark"));
        Check(history.Trigger == CaptureTrigger.Manual && history.TailEndTicks == cutoff && history.Bookmarks.Count == 1,
            "A hitch, repeated Freeze, or bookmark changed the Tail.");
        Release("cancel");

        Arm();
        cutoff = BeginTail();
        Reject(New("export"), "invalid_recorder_state");
        Reject(Confirmed("discard"), "invalid_recorder_state");
        Check(session.IsSampling && session.History!.TailEndTicks == cutoff, "Rejection changed the Tail.");
        Tick(2);
        var frozen = session.Frozen!;
        Exchange(New("freeze"));
        Check(session.State == CaptureState.Frozen && session.Frozen == frozen && frozen.CutoffTicks == cutoff &&
            frozen.Completion == CaptureCompletion.TailElapsed && session.Controller == owner && writes == 0,
            "Freeze changed the cutoff, lost ownership, or published automatically.");
        Reject(Confirmed("cancel"), "invalid_recorder_state");
        CheckConfirmation("discard");
        var discarded = Release("discard");
        Check(!Directory.Exists(Path.Combine(root, "Sounding", "Captures")), "Cancel or Discard created an export folder.");

        Arm();
        Reject(discarded, "sequence_mismatch", consume: false);
        Recover(discarded, "none", "unconfirmed", "insufficient_evidence");
        cutoff = BeginTail();
        var stop = BeginPublication("stop");
        Check(session.Frozen!.CutoffTicks < cutoff && session.Frozen.Completion == CaptureCompletion.Stopped,
            "Stop waited for the Tail deadline.");
        CompleteWrite();
        Receive(stop, "failed", "disk_full");
        Release("discard", error: "disk_full");
        Check(starts == 4 && releases == 4 && writes == 1 && files.Published == 0, "Unexpected release or export.");
        Console.WriteLine("  Cancel released Armed and Tail. Discard released unpublished and failed captures.");
    }

    /// <summary>Exercises Frozen-only export, retry after failure, recovery after reply loss, and annotation safeguards on release.</summary>
    private void ExplicitExport()
    {
        Tick();
        Guid target = Arm();
        long cutoff = BeginTail(throughExpiry: true);
        var frozen = session.Frozen!;
        Reject(New("export", observer), "controller_mismatch");
        Reject(New("export", parameters: new { destination = "other" }), "invalid_parameters");
        FailedPublication("export");
        var export = BeginPublication("export");
        Recover(export, "active_request", "in_progress", "operation_in_progress");
        foreach (string command in new[] { "freeze", "stop", "export" })
            Reject(New(command), "export_in_progress", outcome: "busy");
        Reject(New("finish"), "invalid_recorder_state");
        Reject(Confirmed("cancel"), "invalid_recorder_state");
        var early = Confirmed("discard");
        var refusal = Reject(early, "invalid_recorder_state");

        Directory.CreateDirectory(Response(export));
        CompleteWrite();
        Tick();
        Check(Directory.Exists(Response(export)) && session.State == CaptureState.Frozen && session.Controller == owner &&
            session.Frozen == frozen && frozen.CutoffTicks == cutoff && frozen.PublishedPath != null && releases == 0,
            "Losing the Export reply released or replaced the recording.");
        Directory.Delete(Response(export));
        Replay(early, refusal, "rejected", "invalid_recorder_state");
        var recovered = Recover(export, "retained_result", "succeeded");
        var published = Exchange(export, consume: false);
        Check(JsonElement.DeepEquals(recovered, published.Body), "Explicit Export recovery lost the saved result.");
        Replay(export, published);
        var result = published.Body.GetProperty("result");
        Check(result.GetProperty("format").GetString() == "zip" && result.GetProperty("checksums_generated").GetBoolean() &&
            result.GetProperty("capture_guid").GetGuid() == target && result.GetProperty("owner").GetString() == "external",
            "Export misreported publication or ownership.");
        string destination = result.GetProperty("destination").GetString()!;
        string path = Path.Combine(root, destination);
        Check(path.EndsWith(".zip", StringComparison.Ordinal), "Expected a compressed publication.");
        var saved = File.ReadAllBytes(path);
        // A controller cannot use the panel to change a draft. Inject one below the
        // gate to exercise the recorder's independent protection against data loss.
        var stale = Confirmed("discard");
        frozen.Annotations.Set("", "note", "Keep this draft");
        Until(() => Snapshot.GetProperty("unsaved_annotations").GetBoolean(), "annotation status");
        Reject(stale, "state_revision_mismatch");
        Reject(New("finish"), "unsaved_annotations");
        Check(session.Frozen == frozen && frozen.Annotations.Dirty && session.External, "Finish lost an external draft.");
        Release("discard", destination, annotations: true);
        Check(Arm() != target, "Discard reused a capture GUID.");
        foreach (var request in new[] { New("freeze"), New("export"), Confirmed("cancel"), Confirmed("discard") })
            Reject(request with { Sequence = Next, Target = target }, "capture_mismatch");
        Check(writes == 2 && files.Attempts == 2 && files.Published == 1 &&
            saved.SequenceEqual(File.ReadAllBytes(path)) &&
            CaptureReader.Open(path).Manifest.CaptureId == target.ToString("N"), "Discard changed published data.");
        Console.WriteLine("  Explicit Export retried once after disk_full. Discard preserved every saved byte.");
    }

    /// <summary>Exercises continuous recording defaults, replay across the command lifecycle, and takeover during Tail.</summary>
    private void ContinuousCommands()
    {
        Tick();
        var capabilities = Snapshot.GetProperty("capabilities");
        Check(capabilities.GetProperty("manual_mode").GetString() == "freeze_on_hitch" &&
            capabilities.GetProperty("external_mode").GetString() == "continuous", "Wrong mode defaults.");
        Reject(New("start", parameters: new { mode = "invalid" }), "invalid_parameters");

        // Omit mode on the wire. The other replay cases deliberately pin freeze-on-hitch.
        var start = New("start", parameters: new { session_name = "Run" });
        var armed = Exchange(start);
        var settings = armed.Body.GetProperty("result");
        Check(settings.GetProperty("mode").GetString() == "continuous" &&
            settings.GetProperty("preset").GetString() == "baseline", "External Control defaulted to a different mode or preset.");
        Tick();
        long end = session.Clock.ReadTicks();
        Check(session.History!.RecordFrame(end - 75, end), "Missing continuous hitch.");
        Tick(3);
        Replay(start, armed);
        var live = Exchange(New("status", observer)).Body.GetProperty("result");
        Check(live.GetProperty("mode").GetString() == "continuous" && live.GetProperty("hitches").GetInt64() == 1 &&
            live.GetProperty("recorder_state").GetString() == "armed" && session.Controller == owner,
            "A hitch or Start replay stopped continuous recording.");
        Reject(New("stop", observer), "controller_mismatch");
        Reject(New("export"), "invalid_recorder_state");
        var mark = New("mark");
        Replay(mark, Exchange(mark));
        Check(session.History!.Bookmarks.Count == 1 && session.History.Bookmarks[0].Origin == "external" &&
            session.History.Automatic.Count == 1, "External Mark altered automatic retention or ran twice.");

        var stop = BeginPublication("stop");
        CompleteWrite();
        Replay(stop, Receive(stop, "failed", "disk_full"), "failed", "disk_full");
        var export = BeginPublication("export");
        Recover(export, "active_request", "in_progress", "operation_in_progress");
        CompleteWrite();
        var published = Receive(export);
        Replay(export, published);
        Check(published.Body.GetProperty("result").GetProperty("mode").GetString() == "continuous" &&
            session.Frozen!.Mode == RecordingMode.Continuous && files.Published == 1 && writes == 2,
            "Explicit retry changed mode or duplicated publication.");
        var finish = New("finish");
        Replay(finish, Exchange(finish));

        Arm("continuous");
        BeginTail();
        Release("cancel");
        Arm("continuous");
        BeginTail();
        Tick(2);
        Release("discard");

        Guid target = Arm("continuous");
        var freeze = New("freeze");
        var initiated = Exchange(freeze);
        long cutoff = session.History!.TailEndTicks!.Value;
        Check(session.TakeManualControl(target), "Continuous Tail takeover failed.");
        Tick(2);
        Replay(freeze, initiated);
        Reject(New("export"), "manual_control_active");
        var manual = Exchange(New("status", observer)).Body.GetProperty("result");
        Check(manual.GetProperty("owner").GetString() == "manual" && manual.GetProperty("mode").GetString() == "continuous" &&
            manual.GetProperty("manual_takeover").GetProperty("previous_controller_guid").GetGuid() == owner &&
            session.Frozen!.CutoffTicks == cutoff && session.Frozen.Automatic.Count == 1 &&
            session.Frozen.Automatic[0].Kind == MarkerKind.ManualTakeover && releases == 3,
            "Takeover changed the cutoff, mode, or original operation.");
        Console.WriteLine("  All seven continuous commands and explicit Export replayed through the shared slot.");
    }

    /// <summary>Checks recovery after restart, slot replacement, observation outages, and a lost Start acknowledgement.</summary>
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
            Tick(.25);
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
        Check(session.State == CaptureState.Frozen && session.CaptureId == target &&
            starts == 1 && writes == 0, "A Start retry interrupted the hitch tail.");
        Replay(start, reply);
        Console.WriteLine("  Original Start remained byte-identical through Tail and Frozen.");
        Check(!Directory.Exists(Path.Combine(root, "Sounding", "Client")), "Lookup created client storage.");
        Console.WriteLine("  Unpublished Start expired at sequence 42, a blocked pending snapshot timed out, and a lost reply recovered.");
    }
}
