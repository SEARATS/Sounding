// Sounding · Client protocol verification
//
// Purpose
//   Exercise the client against a deterministic peer without relying on the game clock.
// Responsibilities
//   Check snapshot integrity, replacement, wire compatibility, evidence, and independent deadlines.
// Design considerations
//   The peer runs at each simulated delay so a 120-second timeout takes no wall-clock sleep.

using System.Text.Json;
using System.Text.Json.Nodes;
using static Sounding.Client.Tests.Fixture;

namespace Sounding.Client.Tests;

internal sealed class ProtocolFixture : TimeProvider
{
    private readonly Guid session = Guid.NewGuid(), controller;
    private readonly Installation game;
    private readonly string directory, handshake, slot;
    private readonly ControlClient client, reader;
    private TimeSpan elapsed;
    private Action? step;

    /// <summary>Gives the fake peer a filesystem shared only with this client.</summary>
    internal ProtocolFixture(string root)
    {
        game = Game(root);
        directory = game.ControlDirectory;
        handshake = Path.Combine(directory, "session.json");
        slot = Path.Combine(directory, "request.json");
        client = ControlClient.Open(game, "default", this, AdvanceAsync);
        controller = client.ControllerId;
        reader = new ControlClient(game, controller);
    }

    /// <summary>Uses the same unit for simulated monotonic and UTC time.</summary>
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>Returns the peer's monotonic progress.</summary>
    public override long GetTimestamp() => elapsed.Ticks;

    /// <summary>Provides a fixed wall-clock epoch for comparing admission windows.</summary>
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + elapsed;

    /// <summary>Runs the peer at the next observable poll.</summary>
    private Task AdvanceAsync(TimeSpan amount, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        elapsed += amount;
        step?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>Replaces the handshake atomically, as the in-game publisher does.</summary>
    private void Publish(JsonObject data)
    {
        File.WriteAllText(handshake + ".new", data.ToJsonString());
        if (!File.Exists(handshake)) File.Move(handshake + ".new", handshake);
        else
        {
            for (int retry = 0; ; retry++)
            {
                try { File.Replace(handshake + ".new", handshake, null); break; }
                catch (IOException e) when ((e.HResult & 0xffff) == 1175 && retry < 2)
                {
                    // Match the recorder's bounded retry for ERROR_UNABLE_TO_REMOVE_REPLACED.
                    Thread.Sleep(500 << retry);
                }
            }
        }
    }

    /// <summary>Runs compatibility, targeting, and timing cases against separate session generations.</summary>
    internal async Task RunAsync()
    {
        await SnapshotsAsync();
        CheckBudgets();
        Console.WriteLine("PASS snapshots, sharing, compatibility, ownership, replacement, and startup");
        await ResponsesAsync();
        Console.WriteLine("PASS six identities, nineteen response fields, seven outcomes, diagnostics, and recovery lookup");
        await DeadlinesAsync();
        Console.WriteLine("PASS slot, admission, ordinary response, export response, interruption, and restart");
    }

    /// <summary>Measures each complete generated name independently in the native and player namespaces.</summary>
    private void CheckBudgets()
    {
        var id = Guid.NewGuid();
        int suffixLength = new ControlFiles(game).Response(id).Length - game.GameDirectory.Length;
        foreach (int length in new[] { 239, 240, 241 })
        {
            // The supplementary character occupies two UTF-16 units even on a UTF-8 filesystem.
            var suffix = Path.DirectorySeparatorChar + "é海e\u0301🌊";
            string native = game.GameDirectory + suffix.PadRight(length - game.GameDirectory.Length, 'n');
            string player = @"S:\é海é🌊".PadRight(length - suffixLength, 'p');
            var mapped = Installation.Open(game.GameDirectory, player);
            foreach (Action verify in new Action[]
            {
                () => Paths.Generated(game, native),
                () => new ControlFiles(mapped).CheckOutput(id)
            })
            {
                try { verify(); }
                catch (ClientException e) when (length == 241 && e.Code == "path_budget_exceeded") { continue; }
                Check(length <= 240, "Overlong generated path.");
            }
        }
    }

    /// <summary>Requires a classified failure and zero request files.</summary>
    private async Task InvalidAsync(string expected)
    {
        try { await client.ReadSnapshotAsync(); }
        catch (ClientException e) when (e.Code == expected && !File.Exists(slot)) { return; }
        throw new InvalidOperationException("Expected " + expected);
    }

    /// <summary>Checks missing, malformed, incompatible, and temporarily inaccessible snapshots.</summary>
    private async Task SnapshotsAsync()
    {
        await InvalidAsync("session_unavailable");
        foreach (string json in new[] { "{", "[]", "{\"session_guid\":1,\"session_guid\":2}" })
        {
            File.WriteAllText(handshake, json);
            await InvalidAsync("invalid_session_data");
        }
        var valid = Snapshot(session, 1);
        foreach (string key in valid.Select(p => p.Key))
        {
            var incomplete = valid.DeepClone().AsObject();
            incomplete.Remove(key);
            Publish(incomplete);
            await InvalidAsync("invalid_session_data");
        }
        foreach (var (key, value) in new (string, JsonNode?)[]
        {
            ("file_type", "sounding.external_control.request"), ("session_guid", Guid.Empty),
            ("controller_guid", controller), ("owner", "manual"), ("capture_guid", Guid.NewGuid()),
            ("recorder_state", "paused"), ("state_revision", 0), ("next_sequence", -1),
            ("pending_operation", new JsonObject()), ("schema_version", "1.1.0"),
            ("observed_at", "2026-01-01T10:00:00"), ("session_ref", "S1")
        })
        {
            var bad = Snapshot(session, 1);
            bad[key] = value;
            Publish(bad);
            await InvalidAsync("invalid_session_data");
        }
        valid["schema_version"] = "2.0";
        Publish(valid);
        await InvalidAsync("protocol_incompatible");
        valid["schema_version"] = "1.10";
        valid["extra"] = "compatible";
        Publish(valid);
        var target = await client.ReadSnapshotAsync();
        Check(target.Data.GetProperty("extra").GetString() == "compatible" && !File.Exists(slot), "Passive discovery wrote a request.");
        foreach (var (flag, reason) in new[] { ("ready", "startup_in_progress"), ("external_control_enabled", "external_control_disabled") })
        {
            var blocked = Snapshot(session, 1);
            blocked[flag] = false;
            Publish(blocked);
            var result = await client.ObserveAsync(target);
            Check(result.ReasonCode == reason && !File.Exists(slot), "Unexpected startup or disabled request.");
        }
        Publish(valid);
        if (OperatingSystem.IsWindows())
        {
            using var blocked = new FileStream(handshake, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var before = elapsed;
            await InvalidAsync("file_in_use");
            Check(elapsed - before == TimeSpan.FromMilliseconds(1500), "Unbounded sharing retries.");
            var denied = await client.SendAsync(target, "start");
            Check(denied.Publication == Publication.Unpublished && denied.ReasonCode == "file_in_use" &&
                !File.Exists(slot), "A blocked snapshot allowed a mutation.");
            step = blocked.Dispose;
            Check((await client.ReadSnapshotAsync()).SessionId == session, "Transient lock prevented the complete read.");
            step = null;
        }


        var writer = Task.Run(() =>
        {
            for (int i = 1; i <= 250; i++) Publish(Snapshot(session, i, i + 6));
        });
        int contention = 0;
        try
        {
            for (int i = 0; i < 250; i++)
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    var seen = await reader.ReadSnapshotAsync(limit.Token);
                    Check(seen.Revision == seen.NextSequence + 6 && seen.SessionId == session, "Torn handshake.");
                }
                catch (ClientException error) when (OperatingSystem.IsWindows() &&
                    error.Code is "file_in_use" or "session_unavailable" && !limit.IsCancellationRequested)
                {
                    // A sustained collision may exhaust both retries. Never accept partial data.
                    contention++;
                    Check(!File.Exists(slot), "A contended read submitted a request.");
                }
            }
        }
        finally { await writer; }
        var final = await reader.ReadSnapshotAsync();
        Check(final.SessionId == session && final.NextSequence == 250 && final.Revision == 256 &&
            !File.Exists(slot), "Failed to read the complete final generation.");
        Console.WriteLine($"  250 overlapping snapshot reads, bounded failures {contention}, final revision {final.Revision}");
    }

    /// <summary>Returns the peer path for exactly one freshly submitted request.</summary>
    private string ResponsePath(JsonObject request) =>
        Path.Combine(directory, "Responses", request["request_guid"]!.GetValue<Guid>() + ".json");

    /// <summary>Runs a single exchange against a programmable response without touching other replies.</summary>
    private async Task<Exchange> RespondAsync(Action<JsonObject, JsonObject> prepare, string command = "start",
        RequestInfo? original = null, bool retained = false)
    {
        long sequence = original?.Sequence + 1 ?? 42;
        var state = Snapshot(session, sequence);
        Publish(state);
        string? reply = null;
        step = () =>
        {
            if (reply != null) return;
            var request = JsonNode.Parse(File.ReadAllText(slot))!.AsObject();
            Check(request.Count == (command == "recover" ? 13 : 12) && request["sequence"]!.GetValue<int>() == sequence &&
                request["command"]!.GetValue<string>() == command && request.ContainsKey("capture_guid") &&
                request["capture_guid"] == null && request["parameters"] is JsonObject, "Request shape.");
            Check(request["session_guid"]!.GetValue<Guid>() == session && request["controller_guid"]!.GetValue<Guid>() == controller &&
                request["expected_state_revision"]?.GetValue<int>() == (command == "start" ? 7 : null), "Wrong target.");
            var response = Reply(request);
            response["result"] = new JsonObject { ["capture_guid"] = Guid.NewGuid() };
            prepare(request, response);
            reply = ResponsePath(request);
            File.Delete(slot);
            File.WriteAllText(reply, response.ToJsonString());
        };
        var exchange = await client.SendAsync(await client.ReadSnapshotAsync(), command,
            responseTimeout: TimeSpan.FromMilliseconds(100), original: original);
        step = null;
        Check(reply != null && File.Exists(reply) == retained && exchange.Verified != retained, "Unexpected response consumption.");
        if (retained) File.Delete(reply!);
        return exchange;
    }

    /// <summary>Exercises identity mismatches, required fields, diagnostic structure, and distinct original outcomes.</summary>
    private async Task ResponsesAsync()
    {
        foreach (var (key, value) in new (string, JsonNode)[]
        {
            ("request_guid", Guid.NewGuid()), ("session_guid", Guid.NewGuid()), ("controller_guid", Guid.NewGuid()),
            ("sequence", 43), ("command", "mark"), ("capture_guid", Guid.NewGuid()), ("exit_code", 0),
            ("errors", new JsonArray(new JsonObject())), ("schema_version", "1.bad"), ("recorder_state", "deleted")
        })
        {
            var invalid = await RespondAsync((_, reply) => reply[key] = value, retained: true);
            Check(invalid.Outcome == "unconfirmed" && invalid.RecoveryRequired, "Bad reply confirmed execution.");
        }
        var success = await RespondAsync((_, reply) =>
        {
            reply["schema_version"] = "1.10";
            reply["future"] = 7;
        });
        var response = success.Response!.Value;
        Check(success.Outcome == "succeeded" && response.GetProperty("future").GetInt32() == 7 &&
            response.GetProperty("result").GetProperty("capture_guid").GetGuid() != Guid.Empty, "Start target was lost.");
        var keys = response.EnumerateObject().Select(p => p.Name).Where(k => k != "future").ToArray();
        Check(keys.Length == 19, "Common reply shape.");
        foreach (string key in keys) await RespondAsync((_, reply) => reply.Remove(key), retained: true);

        foreach (var pair in new[] { ("rejected", "state_revision_mismatch"), ("busy", "operation_in_progress"),
            ("expired", "request_expired"), ("failed", "disk_full"), ("in_progress", "operation_in_progress"),
            ("unconfirmed", "response_timeout") })
        {
            var exchange = await RespondAsync((_, reply) =>
            {
                reply["outcome"] = pair.Item1;
                reply["reason_code"] = pair.Item2;
                reply["recovery_required"] = pair.Item1 == "unconfirmed";
                reply["errors"] = new JsonArray(new JsonObject
                {
                    ["code"] = pair.Item2, ["source"] = "recorder", ["message"] = "Fixture diagnostic.",
                    ["guidance"] = null, ["details"] = new JsonObject { ["native"] = new JsonObject { ["hresult"] = -1 } }
                });
            });
            var wire = exchange.Response!.Value;
            Check(exchange.Outcome == pair.Item1 && exchange.ReasonCode == pair.Item2 &&
                wire.GetProperty("state_revision").GetInt32() == 9 &&
                wire.GetProperty("errors")[0].GetProperty("details").GetProperty("native").GetProperty("hresult").GetInt32() == -1,
                "Lost revision, outcome, or diagnostic.");
        }

        var lookup = await RespondAsync((query, reply) =>
        {
            reply["original_request"] = query["original_request"]!.DeepClone();
            reply["original_result"] = JsonNode.Parse(response.GetRawText());
            reply["recovery_source"] = "retained_result";
        }, "recover", success.Request);
        Check(lookup.Request.RequestId != success.Request.RequestId && lookup.Verified, "Recovery repeated the original request.");
    }

    /// <summary>Separates time spent waiting for a slot from the lifetime of the submitted operation.</summary>
    private async Task DeadlinesAsync()
    {
        Publish(Snapshot(session, 1));
        var target = await client.ReadSnapshotAsync();
        File.WriteAllText(slot, "foreign");
        var before = elapsed;
        var busy = await client.ObserveAsync(target);
        Check(elapsed - before == TimeSpan.FromSeconds(5) && busy.ReasonCode == "request_slot_busy" &&
            busy.Publication == Publication.Unpublished && File.ReadAllText(slot) == "foreign", "Slot policy.");
        File.Delete(slot);

        var clockStart = elapsed;
        step = () =>
        {
            if (elapsed - clockStart < TimeSpan.FromSeconds(11)) return;
            var request = JsonNode.Parse(File.ReadAllText(slot))!.AsObject();
            Check(GetUtcNow() > request["expires_at"]!.GetValue<DateTimeOffset>(), "Early expiration.");
            File.Delete(slot);
            File.WriteAllText(ResponsePath(request), Reply(request, "expired", "request_expired").ToJsonString());
            step = null;
        };
        var expired = await client.SendAsync(target, "start");
        Check(expired.Verified && expired.Outcome == "expired" && expired.ReasonCode == "request_expired",
            "Only a verified expiration proves nonacceptance.");

        foreach (var (command, seconds) in new[] { ("start", 30), ("export", 120) })
        {
            if (command == "export") Publish(Snapshot(session, 42, 9, Guid.NewGuid(), controller, "frozen"));
            target = await client.ReadSnapshotAsync();
            before = elapsed;
            var missing = await client.SendAsync(target, command);
            Check(elapsed - before == TimeSpan.FromSeconds(seconds) && missing.Outcome == "unconfirmed" &&
                missing.ReasonCode == "response_timeout" && missing.RecoveryRequired && missing.Publication == Publication.Published &&
                missing.Request.ExpiresAt - missing.Request.CreatedAt == TimeSpan.FromSeconds(10) &&
                File.ReadAllBytes(slot).SequenceEqual(missing.Request.Bytes), "Response timeout changed the published request.");
            File.Delete(slot);
        }
        using var cancel = new CancellationTokenSource();
        step = cancel.Cancel;
        var stopped = await client.SendAsync(target, "export", cancellationToken: cancel.Token);
        Check(stopped.Outcome == "unconfirmed" && stopped.RecoveryRequired && File.Exists(slot), "Cancellation erased evidence.");
        File.Delete(slot);
        var next = Snapshot(Guid.NewGuid(), 1);
        step = () => Publish(next);
        var replaced = await client.ObserveAsync(target);
        Check(!replaced.Verified && replaced.ReasonCode == "session_changed" && File.Exists(slot), "Session redirected.");
        File.Delete(slot);
        step = null;
        var stale = await client.ObserveAsync(target);
        Check(stale.Publication == Publication.Unpublished && stale.ReasonCode == "session_changed" && !File.Exists(slot),
            "A previous session's request reached the new session.");
    }
}
