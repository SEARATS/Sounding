// -----------------------------------------------------------------------------
// Sounding
// Client request slot and completion ordering fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Exercise the real client against a scripted filesystem peer.
//
// Responsibilities
//   - Check that competing clients refresh only the unpublished sequence.
//   - Hold Export open while live Status and Capabilities consume later sequences.
//   - Check that each caller consumes its own reply and preserves unrelated files.
//
// Design references
//   Sections 52–54, 61, 73–74, 143, and 159 of the development specification.
//
// -----------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Sounding.Client.Tests;

internal static class SlotRaceFixture
{
    /// <summary>Exercises both races in separate mock installations under the supplied directory.</summary>
    internal static async Task RunAsync(string root)
    {
        await CompetingMarksAsync(Fixture.Game(Directory.CreateDirectory(Path.Combine(root, "competition")).FullName));
        await ExportWithObserversAsync(Fixture.Game(Directory.CreateDirectory(Path.Combine(root, "observers")).FullName));
    }

    /// <summary>Lets either Mark win and rejects the remaining Mark against its original target.</summary>
    private static async Task CompetingMarksAsync(Installation installation)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        string snapshotPath = Path.Combine(installation.ControlDirectory, "session.json");
        string slot = Path.Combine(installation.ControlDirectory, "request.json");
        Guid session = Guid.NewGuid(), owner = ControlClient.Open(installation).ControllerId, capture = Guid.NewGuid();
        Guid replacement = Guid.NewGuid();
        var previous = PreviousStatus(session);
        Publish(slot, previous);
        Publish(snapshotPath, Fixture.Snapshot(session, 42, 7, capture, owner, "armed"), replace: true);

        var first = ControlClient.Open(installation);
        var second = ControlClient.Open(installation);
        var firstTarget = await first.ReadSnapshotAsync();
        var secondTarget = await second.ReadSnapshotAsync();
        var firstParameters = JsonSerializer.SerializeToElement(new { label = "First client", note = "Original A" });
        var secondParameters = JsonSerializer.SerializeToElement(new { label = "Second client", note = "Original B" });
        DateTimeOffset firstInvoked = DateTimeOffset.UtcNow;
        var firstWork = first.SendAsync(firstTarget, "mark", firstParameters, cancellationToken: stop.Token);
        DateTimeOffset secondInvoked = DateTimeOffset.UtcNow;
        var secondWork = second.SendAsync(secondTarget, "mark", secondParameters, cancellationToken: stop.Token);
        DateTimeOffset invokedThrough = DateTimeOffset.UtcNow;
        try
        {
            // Distinguish an invocation timestamp from one assigned when the slot becomes available.
            while (DateTimeOffset.UtcNow <= invokedThrough)
            {
                stop.Token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
            Release(slot, previous);

            var winner = await ReadRequestAsync(slot, 42, stop.Token);
            CheckRequest(winner, "mark", 42, session, owner, capture, 7);
            var winnerLabel = winner["parameters"]!["label"]!.GetValue<string>();
            Check(winnerLabel is "First client" or "Second client", "The winning Mark changed its label.");
            bool firstWon = winnerLabel == "First client";
            CheckMark(winner, firstWon ? firstParameters : secondParameters,
                firstWon ? firstInvoked : secondInvoked, firstWon ? secondInvoked : invokedThrough);

            // Advance the shared sequence while the first slot entry is still present. The next
            // snapshot also describes a new capture, which must not become the waiting Mark's target.
            var changed = Fixture.Snapshot(session, 43, 10, replacement, owner, "armed");
            changed["capture_ref"] = changed["session_ref"]!.GetValue<string>() + "-C0042";
            Publish(snapshotPath, changed, replace: true);
            Release(slot, winner);
            var accepted = Fixture.Reply(winner);
            accepted["recorder_state"] = "armed";
            accepted["state_revision"] = 7L;
            PublishReply(installation, winner, accepted);

            var refreshed = await ReadRequestAsync(slot, 43, stop.Token);
            CheckRequest(refreshed, "mark", 43, session, owner, capture, 7);
            CheckMark(refreshed, firstWon ? secondParameters : firstParameters,
                firstWon ? secondInvoked : firstInvoked, firstWon ? invokedThrough : secondInvoked);
            Check(Id(winner) != Id(refreshed), "Two Mark calls reused one request GUID.");

            changed["next_sequence"] = 44L;
            Publish(snapshotPath, changed, replace: true);
            Release(slot, refreshed);
            var rejected = Fixture.Reply(refreshed, "rejected", "state_revision_mismatch");
            rejected["recorder_state"] = "armed";
            rejected["state_revision"] = 10L;
            rejected["result"] = new JsonObject { ["expected_state_revision"] = 7L };
            PublishReply(installation, refreshed, rejected);

            CheckExchange(await (firstWon ? firstWork : secondWork), winner, "succeeded");
            CheckExchange(await (firstWon ? secondWork : firstWork), refreshed, "rejected", "state_revision_mismatch");
            Check(!File.Exists(slot), "A Mark was resubmitted after its reply.");
            Check(!Directory.EnumerateFiles(Responses(installation)).Any(), "A Mark left its validated reply behind.");
        }
        finally
        {
            await stop.CancelAsync();
            await Task.WhenAll((Task)firstWork, secondWork).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Completes Status and Capabilities before publishing Export's original reply.</summary>
    private static async Task ExportWithObserversAsync(Installation installation)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        string snapshotPath = Path.Combine(installation.ControlDirectory, "session.json");
        string slot = Path.Combine(installation.ControlDirectory, "request.json");
        string preservedStage = Path.Combine(installation.ControlDirectory, Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(preservedStage, "Another caller's staged bytes");
        Guid session = Guid.NewGuid(), owner = ControlClient.Open(installation).ControllerId, capture = Guid.NewGuid();
        Guid statusController = Guid.NewGuid(), capabilitiesController = Guid.NewGuid();
        var frozen = Fixture.Snapshot(session, 42, 7, capture, owner, "frozen");
        var previous = PreviousStatus(session);
        var preservedReply = ObserverReply(previous, frozen);
        string preservedPath = ReplyPath(installation, previous);
        Publish(preservedPath, preservedReply);
        Publish(snapshotPath, frozen, replace: true);

        var exporter = ControlClient.Open(installation);
        var statusClient = new ControlClient(installation, statusController);
        var capabilitiesClient = new ControlClient(installation, capabilitiesController);
        var work = new List<Task>();
        try
        {
            var exportWork = exporter.SendAsync(await exporter.ReadSnapshotAsync(), "export", cancellationToken: stop.Token);
            work.Add(exportWork);
            var export = await ReadRequestAsync(slot, 42, stop.Token);
            CheckRequest(export, "export", 42, session, owner, capture, 7);
            Check(export["parameters"]!.AsObject().Count == 0, "Export acquired unexpected parameters.");

            JsonObject PublishWriting(long next)
            {
                var snapshot = Fixture.Snapshot(session, next, 8, capture, owner, "writing");
                snapshot["pending_operation"] = Identity(export);
                Publish(snapshotPath, snapshot, replace: true);
                return snapshot;
            }

            PublishWriting(43);
            Release(slot, export);
            var statusWork = statusClient.SendAsync(await statusClient.ReadSnapshotAsync(), "status", cancellationToken: stop.Token);
            work.Add(statusWork);
            var status = await ReadRequestAsync(slot, 43, stop.Token);
            CheckRequest(status, "status", 43, session, statusController, null, null);
            var statusSnapshot = PublishWriting(44);
            Release(slot, status);

            var capabilitiesWork = capabilitiesClient.SendAsync(await capabilitiesClient.ReadSnapshotAsync(), "capabilities",
                cancellationToken: stop.Token);
            work.Add(capabilitiesWork);
            var capabilities = await ReadRequestAsync(slot, 44, stop.Token);
            CheckRequest(capabilities, "capabilities", 44, session, capabilitiesController, null, null);
            Check(new[] { Id(export), Id(status), Id(capabilities) }.Distinct().Count() == 3,
                "The three overlapping calls did not receive distinct request GUIDs.");
            var capabilitiesSnapshot = PublishWriting(45);
            Release(slot, capabilities);

            PublishReply(installation, status, ObserverReply(status, statusSnapshot));
            PublishReply(installation, capabilities, ObserverReply(capabilities, capabilitiesSnapshot));
            CheckObserver(await statusWork, status, export, 44);
            CheckObserver(await capabilitiesWork, capabilities, export, 45);
            Check(!exportWork.IsCompleted, "An observer reply or a released slot completed Export prematurely.");

            var completed = Fixture.Snapshot(session, 45, 9, capture, owner, "frozen");
            var reply = Fixture.Reply(export);
            reply["recorder_state"] = "frozen";
            reply["state_revision"] = 9L;
            var completion = Identity(export);
            foreach (string field in new[] { "responded_at", "recorder_state", "state_revision", "outcome", "reason_code" })
                completion[field] = reply[field]?.DeepClone();
            completed["last_completion"] = completion;
            Publish(snapshotPath, completed, replace: true);
            PublishReply(installation, export, reply);
            CheckExchange(await exportWork, export, "succeeded");

            Check(JsonNode.DeepEquals(completed, JsonNode.Parse(File.ReadAllText(snapshotPath))) && !File.Exists(slot),
                "Late Export completion changed the sequence or posted another request.");
            Check(Directory.EnumerateFiles(Responses(installation)).SequenceEqual(new[] { preservedPath }) &&
                JsonNode.DeepEquals(preservedReply, JsonNode.Parse(File.ReadAllText(preservedPath))),
                "Reply consumption modified another caller's file or left a reply behind.");
            Check(Directory.EnumerateFiles(installation.ControlDirectory).Count() == 2 &&
                File.ReadAllText(preservedStage) == "Another caller's staged bytes", "Client publication modified an unrelated stage or left temporary files.");
        }
        finally
        {
            await stop.CancelAsync();
            await Task.WhenAll(work).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Builds the already accepted Status that precedes the requests under test.</summary>
    private static JsonObject PreviousStatus(Guid session)
    {
        DateTimeOffset created = DateTimeOffset.UtcNow;
        return JsonSerializer.SerializeToNode(new
        {
            file_type = "sounding.external_control.request", schema_version = "1.0", command = "status",
            request_guid = Guid.NewGuid(), session_guid = session, controller_guid = Guid.NewGuid(), sequence = 41L,
            capture_guid = (Guid?)null, expected_state_revision = (long?)null,
            created_at = created, expires_at = created.AddSeconds(10), parameters = new JsonObject()
        })!.AsObject();
    }

    /// <summary>Checks the command, pinned target, and sequence on the peer's first view of the request.</summary>
    private static void CheckRequest(JsonObject request, string command, long sequence, Guid session, Guid controller,
        Guid? capture, long? revision)
    {
        Check(request["command"]!.GetValue<string>() == command && request["sequence"]!.GetValue<long>() == sequence &&
            request["session_guid"]!.GetValue<Guid>() == session && request["controller_guid"]!.GetValue<Guid>() == controller &&
            request.ContainsKey("capture_guid") && request["capture_guid"]?.GetValue<Guid>() == capture &&
            request.ContainsKey("expected_state_revision") && request["expected_state_revision"]?.GetValue<long>() == revision &&
            Id(request) != Guid.Empty, $"{command} did not publish sequence {sequence} with its pinned target.");
    }

    /// <summary>Checks the exact Mark parameters and the admission deadline assigned at invocation.</summary>
    private static void CheckMark(JsonObject request, JsonElement parameters, DateTimeOffset from, DateTimeOffset through)
    {
        var created = request["created_at"]!.GetValue<DateTimeOffset>();
        var expires = request["expires_at"]!.GetValue<DateTimeOffset>();
        Check(JsonNode.DeepEquals(request["parameters"], JsonNode.Parse(parameters.GetRawText())) &&
            created >= from && created <= through && expires == created.AddSeconds(10),
            "A waiting Mark changed its parameters, creation time, or original admission deadline.");
    }

    /// <summary>Checks that an observer received its own fresh report while Export was pending.</summary>
    private static void CheckObserver(Exchange exchange, JsonObject request, JsonObject export, long next)
    {
        CheckExchange(exchange, request, "succeeded");
        var result = exchange.Response!.Value.GetProperty("result");
        Check(result.GetProperty("next_sequence").GetInt64() == next &&
            result.GetProperty("state_revision").GetInt64() == 8 &&
            result.GetProperty("recorder_state").GetString() == "writing" &&
            result.GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == Id(export),
            "The observer did not receive the current sequence and pending Export identity.");
    }

    /// <summary>Checks that the client reports the outcome for its published request.</summary>
    private static void CheckExchange(Exchange exchange, JsonObject request, string outcome, string? reason = null)
    {
        Check(exchange.Verified && exchange.Outcome == outcome && exchange.ReasonCode == reason &&
            exchange.Request.RequestId == Id(request) && exchange.Request.Sequence == request["sequence"]!.GetValue<long>() &&
            exchange.Request.CreatedAt == request["created_at"]!.GetValue<DateTimeOffset>() &&
            exchange.Request.ExpiresAt == request["expires_at"]!.GetValue<DateTimeOffset>() &&
            JsonNode.DeepEquals(JsonNode.Parse(exchange.Request.Payload.GetRawText()), request) &&
            exchange.Response?.GetProperty("request_guid").GetGuid() == Id(request),
            $"The client did not return the matching {outcome} exchange for sequence {request["sequence"]}.");
    }

    /// <summary>Constructs a live observer reply from the observation captured when its request was accepted.</summary>
    private static JsonObject ObserverReply(JsonObject request, JsonObject snapshot)
    {
        var reply = Fixture.Reply(request);
        reply["recorder_state"] = snapshot["recorder_state"]!.DeepClone();
        reply["state_revision"] = snapshot["state_revision"]!.DeepClone();
        reply["result"] = snapshot;
        return reply;
    }

    /// <summary>Waits for the atomic request publication, then parses its complete wire contents.</summary>
    private static async Task<JsonObject> ReadRequestAsync(string slot, long sequence, CancellationToken stop)
    {
        try
        {
            while (!File.Exists(slot)) await Task.Delay(10, stop);
        }
        catch (OperationCanceledException error)
        {
            throw new InvalidOperationException($"No request reached the slot for sequence {sequence}.", error);
        }
        return JsonNode.Parse(File.ReadAllText(slot))!.AsObject();
    }

    /// <summary>Removes the accepted request after checking that the slot still contains it.</summary>
    private static void Release(string slot, JsonObject request)
    {
        Check(JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(slot)), request), "A client replaced the accepted slot entry.");
        File.Delete(slot);
    }

    /// <summary>Copies the six fields that identify a pending operation or a matched reply.</summary>
    private static JsonObject Identity(JsonObject request)
    {
        var identity = new JsonObject();
        foreach (string field in new[] { "command", "request_guid", "session_guid", "controller_guid", "sequence", "capture_guid" })
            identity[field] = request[field]?.DeepClone();
        return identity;
    }

    /// <summary>Publishes a reply under the accepted request GUID.</summary>
    private static void PublishReply(Installation installation, JsonObject request, JsonObject reply) =>
        Publish(ReplyPath(installation, request), reply);

    /// <summary>Locates the unique response path matching the request.</summary>
    private static string ReplyPath(Installation installation, JsonObject request) =>
        Path.Combine(Responses(installation), Id(request).ToString("D") + ".json");

    /// <summary>Publishes a complete peer file by renaming a sibling stage.</summary>
    private static void Publish(string path, JsonObject json, bool replace = false)
    {
        string stage = Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(stage, json.ToJsonString());
            File.Move(stage, path, overwrite: replace);
        }
        finally { File.Delete(stage); }
    }

    /// <summary>Returns the response directory used by the mock peer and the client.</summary>
    private static string Responses(Installation installation) => Path.Combine(installation.ControlDirectory, "Responses");

    /// <summary>Reads the wire GUID used to name the matching reply.</summary>
    private static Guid Id(JsonObject request) => request["request_guid"]!.GetValue<Guid>();

    /// <summary>Fails with the violated protocol expectation.</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
