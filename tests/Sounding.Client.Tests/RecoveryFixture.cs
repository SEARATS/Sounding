// Sounding · Recovery evidence and exact retries
//
// Purpose
//   Prove that recovering a mutation never causes first execution or duplicates a write.
// Responsibilities
//   Advance both clocks around publication boundaries, inspect saved bytes, and
//   independently control the reply file, progress snapshot, and lookup evidence.
// Design references
//   §§13, 59–60, 64–67, and 144 of the development specification.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Sounding.Client.Tests.Fixture;

namespace Sounding.Client.Tests;

internal sealed class RecoveryFixture : TimeProvider
{
    private readonly Guid session = Guid.NewGuid(), capture = Guid.NewGuid();
    private readonly Installation installation;
    private readonly ControlClient client;
    private readonly ControlFiles files;
    private readonly string slot, folder;
    private TimeSpan elapsed;
    private Action? step, onStaging;

    /// <summary>Opens one persistent workflow and an independent simulated player.</summary>
    internal RecoveryFixture(string root)
    {
        installation = Game(root);
        files = new ControlFiles(installation);
        slot = Path.Combine(installation.ControlDirectory, "request.json");
        folder = Path.Combine(installation.ClientDirectory, "Controllers", "default", "Pending");
        client = ControlClient.Open(installation, "default", this, Advance);
    }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>Measures all waits without sleeping the test process.</summary>
    public override long GetTimestamp() => elapsed.Ticks;

    /// <summary>Keeps admission time independent of the host clock.</summary>
    public override DateTimeOffset GetUtcNow()
    {
        onStaging?.Invoke();
        return DateTimeOffset.UnixEpoch + elapsed;
    }

    /// <summary>Gives the scripted peer one opportunity per wait.</summary>
    private Task Advance(TimeSpan duration, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        elapsed += duration;
        step?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>Publishes the current target and returns a validated snapshot of it.</summary>
    private SessionSnapshot Set(long next, bool idle = false, JsonObject? active = null, JsonObject? last = null,
        string state = "frozen")
    {
        var snapshot = idle ? Snapshot(session, next) :
            Snapshot(session, next, 7, capture, client.ControllerId, active == null ? state : "writing");
        if (snapshot["recorder_state"]!.ToString() == "frozen") snapshot["unsaved_annotations"] = false;
        snapshot["pending_operation"] = active?.DeepClone();
        snapshot["last_completion"] = last?.DeepClone();
        File.WriteAllText(files.SessionPath, snapshot.ToJsonString());
        return Wire.Session(Wire.Parse(File.ReadAllBytes(files.SessionPath)));
    }

    /// <summary>Checks the exact request persisted before the peer can remove the slot.</summary>
    private JsonObject Take(string command)
    {
        var wire = File.ReadAllBytes(slot);
        var request = JsonNode.Parse(wire)!.AsObject();
        Check(request["command"]!.GetValue<string>() == command, "Unexpected execution during recovery.");
        if (command is "discard" or "cancel")
            Check(JsonNode.DeepEquals(request["parameters"], new JsonObject { ["confirmed"] = true }),
                "Release must carry only the recorder's affirmative Boolean.");
        if (command != "recover")
        {
            var saved = Wire.Parse(File.ReadAllBytes(Record(request["request_guid"]!.GetValue<Guid>())));
            Check(saved.GetProperty("request").GetRawText() == Encoding.UTF8.GetString(wire) &&
                saved.GetProperty("publication").GetString() == "published", "Stale pending record.");
        }
        File.Delete(slot);
        return request;
    }

    /// <summary>Locates one immutable request identity across pending record replacements.</summary>
    private string Record(Guid id) => Path.Combine(folder, $"{id:D}.json");

    /// <summary>Simulates a client interruption at a specified point without entering the transport.</summary>
    private RequestInfo Interrupt(string progress, bool accepted = false)
    {
        var target = Set(42);
        var request = new RequestEnvelope(client.ControllerId, target, "discard", GetUtcNow(),
            JsonSerializer.SerializeToElement(new { confirmed = true }), null).Encode(42);
        using var record = PendingRecord.Create(new ControllerStore(installation, "default"), request);
        if (progress != "prepared") record.Save(request, progress, accepted);
        return request;
    }

    /// <summary>Issues an independent reply for the query alone and verifies all five original fields.</summary>
    private void Answer(RequestInfo original, string source, JsonObject? result = null, string? reason = null)
    {
        var query = Take("recover");
        var echo = query["original_request"]!.AsObject();
        Check(echo.Count == 5 && query["request_guid"]!.GetValue<Guid>() != original.RequestId &&
            query["controller_guid"]!.GetValue<Guid>() == client.ControllerId &&
            query["session_guid"]!.GetValue<Guid>() == session && query["parameters"]!.AsObject().Count == 0 &&
            query["expected_state_revision"] == null && query["capture_guid"] == null &&
            query["expires_at"]!.GetValue<DateTimeOffset>() > GetUtcNow(), "Recovery reused the original envelope.");
        foreach (string field in new[] { "command", "request_guid", "sequence", "capture_guid", "expires_at" })
            Check(JsonNode.DeepEquals(echo[field], JsonNode.Parse(original.Payload.GetProperty(field).GetRawText())),
                "Incorrect recovery target.");
        Check(!File.Exists(Record(query["request_guid"]!.GetValue<Guid>())), "Lookup created recovery work.");
        var reply = Reply(query, reason == null ? "succeeded" : "unconfirmed", reason);
        reply["original_request"] = echo.DeepClone();
        reply["original_result"] = result;
        reply["recovery_source"] = source;
        File.WriteAllText(files.Response(query["request_guid"]!.GetValue<Guid>()), reply.ToJsonString());
        step = null;
    }

    /// <summary>Checks all evidence sources, lost acknowledgements, and the independent response budget.</summary>
    internal async Task RunAsync()
    {
        await InterruptedAsync();
        await LostAsync();
        foreach (string action in new[] { "start", "mark", "stop", "finish", "freeze", "discard", "cancel" })
            await ReplayAsync(2000, 2, true, action);
        await ReplayAsync(2000, 2, true);
        await ReplayAsync(2000, 2, false);
        await ReplayAsync(900, 1, false);
        await ReplayAsync(300, 0, false);
        await RefreshAsync();
        await StagingRaceAsync();
    }

    /// <summary>Proves a saved request cannot execute through recovery, even before admission expires.</summary>
    private async Task InterruptedAsync()
    {
        var saved = Interrupt("prepared");
        var contents = File.ReadAllBytes(Record(saved.RequestId));
        step = () => Answer(saved, "none", reason: "insufficient_evidence");
        var unknown = await client.RecoverAsync(saved.RequestId);
        Check(unknown.Outcome == "unconfirmed" && unknown.Source == "none" &&
            contents.SequenceEqual(File.ReadAllBytes(Record(saved.RequestId))), "Premature expiration.");
        elapsed += TimeSpan.FromSeconds(11);
        Set(45);
        step = () => Answer(saved, "none", reason: "conflicting_evidence");
        Check((await client.RecoverAsync(saved.RequestId)).ReasonCode == "conflicting_evidence",
            "An advanced counter established an outcome.");
        File.WriteAllText(files.SessionPath, Snapshot(Guid.NewGuid(), 1).ToJsonString());
        Check((await client.RecoverAsync(saved.RequestId)).ReasonCode == "session_changed" &&
            !File.Exists(slot), "Recovery followed a restart.");

        var response = Reply(JsonNode.Parse(saved.Bytes)!.AsObject(), "rejected", "state_revision_mismatch");
        string path = files.Response(saved.RequestId);
        response["sequence"] = 44;
        File.WriteAllText(path, response.ToJsonString());
        Check((await client.RecoverAsync(saved.RequestId)).ReasonCode == "conflicting_evidence" &&
            File.Exists(path) && File.Exists(Record(saved.RequestId)), "Mismatched file was consumed.");
        response["sequence"] = 42;
        File.WriteAllText(path, response.ToJsonString());
        var retained = await client.RecoverAsync(saved.RequestId);
        Check(retained.Source == "response_file" && retained.Outcome == "rejected" &&
            retained.ReasonCode == "state_revision_mismatch" && !File.Exists(path) && !File.Exists(slot) &&
            (await client.RecoverAsync(saved.RequestId)).NothingPending, "Lost a reply across restart.");

        foreach (bool conflict in new[] { false, true })
        {
            var racing = Interrupt("published");
            string latePath = files.Response(racing.RequestId);
            step = () =>
            {
                var refusal = Reply(JsonNode.Parse(racing.Bytes)!.AsObject(), "rejected", "invalid_recorder_state");
                File.WriteAllText(latePath, refusal.ToJsonString());
                if (conflict) refusal["reason_code"] = "controller_mismatch";
                Answer(racing, "retained_result", refusal);
            };
            var evidence = await client.RecoverAsync(racing.RequestId);
            Check(evidence.Lookup?.Outcome == "succeeded" && File.Exists(latePath) == conflict &&
                File.Exists(Record(racing.RequestId)) == conflict &&
                (conflict ? evidence.ReasonCode == "conflicting_evidence" :
                    evidence.Source == "response_file" && evidence.Outcome == "rejected"),
                "Recovery failed to reconcile a late original response with the lookup.");
        }

        var uncertain = Interrupt("uncertain");
        elapsed += TimeSpan.FromSeconds(11);
        var expired = new JsonObject
        {
            ["outcome"] = "expired", ["reason_code"] = "request_expired", ["message"] = "Unused.",
            ["guidance"] = null, ["result"] = new JsonObject()
        };
        step = () =>
        {
            Answer(uncertain, "sequence_evidence", expired.DeepClone().AsObject());
            Set(43);
        };
        var result = await client.RecoverAsync(uncertain.RequestId);
        Check(result.Outcome == "expired" && result.Source == "sequence_evidence" &&
            result.Lookup!.Request.Sequence == 42 && (await client.ReadSnapshotAsync()).NextSequence == 43 &&
            !File.Exists(Record(uncertain.RequestId)), "Expiry did not use the original sequence.");

        var accepted = Interrupt("published", accepted: true);
        elapsed += TimeSpan.FromSeconds(11);
        step = () => Answer(accepted, "sequence_evidence", expired);
        Check((await client.RecoverAsync(accepted.RequestId)).ReasonCode == "conflicting_evidence" &&
            File.Exists(Record(accepted.RequestId)), "Contradictory acceptance was discarded.");
        File.WriteAllText(Record(accepted.RequestId), "{}");
        Check((await client.RecoverAsync(accepted.RequestId)).ReasonCode == "conflicting_evidence" &&
            !File.Exists(slot), "A damaged record authorized a lookup.");
    }

    /// <summary>Exercises public recording methods under the simulated clock, including destructive confirmation.</summary>
    private Task<Exchange> SubmitAsync(string command, int milliseconds)
    {
        var target = Set(42, command == "start", state: command is "cancel" or "freeze" or "mark" ? "armed" : "frozen");
        var wait = TimeSpan.FromMilliseconds(milliseconds);
        return command switch
        {
            "cancel" => client.CancelAsync(target, true, wait),
            "discard" => client.DiscardAsync(target, true, wait),
            "freeze" => client.FreezeAsync(target, wait),
            "export" => client.ExportAsync(target, wait),
            _ => client.SendAsync(target, command, responseTimeout: wait)
        };
    }

    /// <summary>Separates successful retrieval from the recovered command's own outcome.</summary>
    private async Task LostAsync()
    {
        foreach (string command in new[] { "start", "mark", "stop", "export", "finish", "cancel", "discard", "freeze" })
        {
            JsonObject? request = null;
            step = () =>
            {
                if (request != null) return;
                request = Take(command);
                Set(43, idle: command is "cancel" or "discard" or "finish", active: command == "export" ? request : null);
            };
            var lost = await SubmitAsync(command, 160);
            Check(lost.Outcome == "unconfirmed" && File.Exists(Record(lost.Request.RequestId)),
                "Timeout erased the pending mutation.");
            if (command == "export")
            {
                step = () => Answer(lost.Request, "active_request", new JsonObject
                {
                    ["outcome"] = "in_progress", ["reason_code"] = "operation_in_progress",
                    ["guidance"] = "Wait.", ["message"] = "Writing.", ["result"] = new JsonObject()
                });
                var active = await client.RecoverAsync(lost.Request.RequestId, TimeSpan.FromMilliseconds(200));
                Check(active.Source == "active_request" && active.Outcome == "in_progress" &&
                    !File.Exists(slot) && File.Exists(Record(lost.Request.RequestId)), "Lost active export.");
                Set(44);
            }
            var reply = command == "export" ? Reply(request!, "failed", "disk_full") : Reply(request!);
            if (command == "start") reply["result"]!["capture_guid"] = capture;
            step = () => Answer(lost.Request, "retained_result", reply);
            var result = await ControlClient.Open(installation, "default", this, Advance).RecoverAsync(lost.Request.RequestId);
            Check(result.Source == "retained_result" && result.Lookup!.Outcome == "succeeded" &&
                result.Outcome == (command == "export" ? "failed" : "succeeded") &&
                result.ReasonCode == (command == "export" ? "disk_full" : null) &&
                !File.Exists(Record(lost.Request.RequestId)) && !File.Exists(slot),
                "Lookup repeated a command or lost the original result.");
        }
    }

    /// <summary>Withholds each completed action's acknowledgement and measures identical retries.</summary>
    private async Task ReplayAsync(int wait, int expected, bool deliver, string command = "export")
    {
        var times = new List<TimeSpan>();
        byte[]? first = null;
        JsonObject? completed = null;
        var before = elapsed;
        step = () =>
        {
            if (!File.Exists(slot)) return;
            var bytes = File.ReadAllBytes(slot);
            var request = Take(command);
            times.Add(elapsed);
            if (first == null)
            {
                first = bytes;
                completed = Reply(request);
                Set(43, last: completed);
            }
            else
            {
                Check(first.SequenceEqual(bytes), "Retry changed the published request.");
                if (deliver && times.Count == 3)
                    File.WriteAllText(files.Response(request["request_guid"]!.GetValue<Guid>()), completed!.ToJsonString());
            }
        };
        var result = await SubmitAsync(command, wait);
        Check(result.Replayed == deliver, "The replay observation lost its historical source.");
        step = null;
        Check(times.Count == expected + 1 && result.Verified == deliver &&
            File.Exists(Record(result.Request.RequestId)) != deliver &&
            (deliver || elapsed - before == TimeSpan.FromMilliseconds(wait)), "Retry count, cleanup, or wait changed.");
        // The peer observes each publication on the next 40 ms poll.
        if (expected >= 1) Check((times[1] - times[0]).TotalMilliseconds == 540, "First retry delay.");
        if (expected == 2) Check((times[2] - times[1]).TotalMilliseconds == 1000, "Second retry delay.");
    }

    /// <summary>Advances the cursor after the pending file is flushed but before the request rename.</summary>
    private async Task StagingRaceAsync()
    {
        var target = Set(42);
        onStaging = () =>
        {
            if (!Directory.EnumerateFiles(installation.ControlDirectory, "*.tmp").Any()) return;
            onStaging = null;
            Set(43);
        };
        step = () =>
        {
            if (!File.Exists(slot)) return;
            var mark = Take("mark");
            Check(mark["sequence"]!.GetValue<long>() == 43, "Published a stale staged sequence.");
            File.WriteAllText(files.Response(mark["request_guid"]!.GetValue<Guid>()), Reply(mark).ToJsonString());
            step = null;
        };
        var result = await client.SendAsync(target, "mark");
        Check(onStaging == null && result.Verified && result.Request.Sequence == 43,
            "A second publisher consumed the sequence during staging.");
    }

    /// <summary>Checks the on-disk generation both before slot release and after sequence refresh.</summary>
    private async Task RefreshAsync()
    {
        File.WriteAllText(slot, "occupied");
        JsonObject? first = null;
        step = () =>
        {
            if (first == null)
            {
                var current = Directory.EnumerateFiles(folder, "*.json").Select(File.ReadAllText)
                    .Select(text => JsonNode.Parse(text)!).Single(record => record["publication"]?.GetValue<string>() == "prepared");
                first = current["request"]!.AsObject();
                Check(first["sequence"]!.GetValue<long>() == 42, "Missing first sequence.");
                Set(43);
                File.Delete(slot);
                return;
            }
            var refreshed = Take("mark");
            first["sequence"] = 43;
            Check(JsonNode.DeepEquals(first, refreshed), "Sequence refresh changed the original command.");
            File.WriteAllText(files.Response(refreshed["request_guid"]!.GetValue<Guid>()), Reply(refreshed).ToJsonString());
            step = null;
        };
        var mark = await client.SendAsync(Set(42), "mark", JsonSerializer.SerializeToElement(new { label = "exact" }));
        Check(mark.Verified && mark.Request.Sequence == 43 && !File.Exists(Record(mark.Request.RequestId)),
            "Stale sequence after slot competition.");
    }
}
